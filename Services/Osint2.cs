using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NIsland.Services
{
    /// <summary>
    /// OSINT 1.7: проверка файла (настоящий тип, подпись, откуда скачан), разбор заголовков письма, проверка почтового адреса,
    /// технологии сайта, открытые порты, производитель устройства по MAC, невидимые символы и подмена букв в тексте.
    /// </summary>
    public static partial class Osint
    {
        /// <summary>Файл из меню Проводника «Проверить в N-Island» — раздел OSINT откроется сразу с ним.</summary>
        public static string PendingFile;

        // ------------------------------------------------------------------
        //  Файл: что это на самом деле
        // ------------------------------------------------------------------

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO { public int cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public int cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public int dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile; public int dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference; public int dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
        }

        /// <summary>Подпись Authenticode: 0 — подписан и подпись верна, иначе код ошибки (не подписан, подделан, отозван).</summary>
        static int VerifySignature(string path)
        {
            var fi = new WINTRUST_FILE_INFO { cbStruct = Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /*без окон*/, fdwRevocationChecks = 0, dwUnionChoice = 1 /*файл*/,
                    pFile = pFile, dwStateAction = 0, dwProvFlags = 0x80 /*кэш отзыва, без сети*/,
                };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");   // WINTRUST_ACTION_GENERIC_VERIFY_V2
                return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            }
            finally { Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile); Marshal.FreeHGlobal(pFile); }
        }

        [DllImport("wintrust.dll", SetLastError = true)] static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr subsystem, [MarshalAs(UnmanagedType.LPWStr)] string hashAlg, IntPtr policy, int flags);
        [DllImport("wintrust.dll", SetLastError = true)] static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, IntPtr file, ref int size, byte[] hash, int flags);
        [DllImport("wintrust.dll", SetLastError = true)] static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin, byte[] hash, int size, int flags, IntPtr prev);
        [DllImport("wintrust.dll")] static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr info, int flags);
        [DllImport("wintrust.dll")] static extern bool CryptCATAdminReleaseContext(IntPtr admin, int flags);

        /// <summary>
        /// Системные файлы Windows подписаны не внутри себя, а в каталоге (.cat) — ищем отпечаток файла в каталогах системы.
        /// </summary>
        static bool InSystemCatalog(string path)
        {
            foreach (var alg in new[] { "SHA256", null })
            {
                if (!CryptCATAdminAcquireContext2(out var admin, IntPtr.Zero, alg, IntPtr.Zero, 0)) continue;
                try
                {
                    using var fs = OpenShared(path);
                    var h = fs.SafeFileHandle.DangerousGetHandle();
                    int size = 0;
                    CryptCATAdminCalcHashFromFileHandle2(admin, h, ref size, null, 0);
                    if (size <= 0 || size > 128) continue;
                    var hash = new byte[size];
                    if (!CryptCATAdminCalcHashFromFileHandle2(admin, h, ref size, hash, 0)) continue;
                    var info = CryptCATAdminEnumCatalogFromHash(admin, hash, size, 0, IntPtr.Zero);
                    if (info != IntPtr.Zero) { CryptCATAdminReleaseCatalogContext(admin, info, 0); return true; }
                }
                catch { }
                finally { CryptCATAdminReleaseContext(admin, 0); }
            }
            return false;
        }

        public record FileReport(List<(string K, string V)> Items, List<(bool Bad, string Text)> Signals, string Sha256);

        /// <summary>
        /// Проверка файла без отправки куда-либо: настоящий тип по первым байтам против расширения, двойное расширение
        /// («отчёт.pdf.exe»), цифровая подпись и издатель, отметка «скачан из интернета» и адрес, откуда скачан.
        /// </summary>
        public static FileReport CheckFile(string path)
        {
            var items = new List<(string, string)>();
            var sig = new List<(bool, string)>();
            var info = new FileInfo(path);
            var name = info.Name;
            var ext = info.Extension.TrimStart('.').ToLowerInvariant();
            items.Add(("Файл", name));
            items.Add(("Размер", Maint.Size(info.Length)));
            items.Add(("Изменён", info.LastWriteTime.ToString("d MMMM yyyy, HH:mm", Core.Fmt.Ru)));

            var real = CheckType(path, ext, items, sig);
            if (DoubleExt(name) is { } two)
                sig.Add((true, $"Двойное расширение «{two}» — классическая уловка: Windows прячет последнее расширение, и программа выглядит как документ."));
            if (name.Any(c => c is '\u202E' or '\u202D' or '\u2066' or '\u2067'))
                sig.Add((true, "В имени спрятан символ разворота текста (RTL) — настоящее расширение показано задом наперёд."));
            if (name.Contains("      ")) sig.Add((true, "В имени длинный ряд пробелов — так расширение уводят за край окна."));
            LookInside(path, ext, real, items, sig);
            if (Dangerous.Contains(ext)) sig.Add((false, $"Тип «.{ext}» может выполнять команды — запускай, только если доверяешь источнику."));

            // цифровая подпись
            if (ext is "exe" or "dll" or "msi" or "sys" or "ps1" or "cab" or "cat" or "appx" or "msix" || real?.Type.StartsWith("программа Windows") == true)
            {
                int hr = VerifySignature(path);
                if (hr == unchecked((int)0x800B0100) && InSystemCatalog(path))
                {
                    items.Add(("Цифровая подпись", "подписан в каталоге Windows ✓ (системный файл)"));
                    sig.Add((false, "Файл есть в каталоге подписей Windows — это оригинальный системный файл."));
                    hr = 1;   // подпись уже описали
                }
                string signer = null;
#pragma warning disable SYSLIB0057   // замены для подписи exe в .NET нет: X509CertificateLoader читает только файлы сертификатов
                try { signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).GetNameInfo(X509NameType.SimpleName, false); } catch { }
#pragma warning restore SYSLIB0057
                string state = hr switch
                {
                    0 => "подписан, подпись верна ✓",
                    unchecked((int)0x800B0100) => "не подписан",
                    unchecked((int)0x80096010) => "ПОДПИСЬ НЕВЕРНА — файл изменён после подписи",
                    unchecked((int)0x800B010C) => "сертификат отозван",
                    unchecked((int)0x800B0101) => "сертификат истёк",
                    unchecked((int)0x800B0109) => "подписан неизвестным (самодельным) сертификатом",
                    _ => "не удалось проверить (0x" + hr.ToString("X8") + ")",
                };
                if (hr != 1) items.Add(("Цифровая подпись", state));
                if (signer != null) items.Add(("Издатель", signer));
                if (hr == 0) sig.Add((false, "Программа подписана" + (signer != null ? " издателем «" + signer + "»" : "") + " — её не меняли после выпуска."));
                else if (hr == 1) { }
                else if (hr == unchecked((int)0x800B0100)) sig.Add((true, "Программа без цифровой подписи. Это не всегда вирус, но от крупных разработчиков такого обычно не бывает."));
                else sig.Add((true, "С подписью проблема: " + state + "."));
            }

            // отметка «из интернета» (Zone.Identifier) — Windows пишет, откуда скачан файл
            try
            {
                var ads = path + ":Zone.Identifier";
                var zone = File.ReadAllLines(ads);
                string Get(string k) => zone.FirstOrDefault(l => l.StartsWith(k + "=", StringComparison.OrdinalIgnoreCase))?[(k.Length + 1)..];
                var z = Get("ZoneId");
                items.Add(("Откуда", z switch { "3" => "скачан из интернета", "4" => "скачан с опасного сайта", "1" => "из локальной сети", "2" => "с доверенного сайта", _ => "зона " + z }));
                if (Get("HostUrl") is { Length: > 0 } host) items.Add(("Скачан по адресу", host));
                if (Get("ReferrerUrl") is { Length: > 0 } refr) items.Add(("Со страницы", refr));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { items.Add(("Откуда", "нет отметки о скачивании (создан на этом ПК, распакован или скопирован)")); }

            string hash = null;
            try { hash = Sha256(path); items.Add(("SHA-256", hash)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return new FileReport(items, sig, hash);
        }

        // ------------------------------------------------------------------
        //  Заголовки письма: откуда оно на самом деле
        // ------------------------------------------------------------------

        /// <summary>Разбор заголовков письма (Gmail: «Показать оригинал»; Outlook: «Просмотреть исходный код»).</summary>
        public static (List<(string K, string V)> Items, List<(bool Bad, string Text)> Signals) EmailHeaders(string raw)
        {
            var items = new List<(string, string)>();
            var sig = new List<(bool, string)>();
            // склеиваем перенесённые строки заголовков
            var unfolded = Regex.Replace((raw ?? "").Replace("\r", "").TrimStart('\n', ' ', '\t'), @"\n[ \t]+", " ");
            // заголовки заканчиваются первой пустой строкой — дальше уже текст письма
            var headers = unfolded.Split('\n').TakeWhile(l => l.Trim().Length > 0)
                .Select(l => { int i = l.IndexOf(':'); return i > 0 ? (l[..i].Trim(), l[(i + 1)..].Trim()) : (null, null); })
                .Where(h => h.Item1 != null).ToList();
            string H(string k) => headers.FirstOrDefault(h => h.Item1.Equals(k, StringComparison.OrdinalIgnoreCase)).Item2;
            IEnumerable<string> All(string k) => headers.Where(h => h.Item1.Equals(k, StringComparison.OrdinalIgnoreCase)).Select(h => h.Item2);
            if (headers.Count < 3) { sig.Add((true, "Это не похоже на заголовки письма. Скопируй «исходный текст» / «оригинал» письма целиком.")); return (items, sig); }

            string Addr(string s) => s == null ? null : Regex.Match(s, @"<([^>]+)>").Success ? Regex.Match(s, @"<([^>]+)>").Groups[1].Value : s.Trim();
            string Dom(string a) => a != null && a.Contains('@') ? a[(a.LastIndexOf('@') + 1)..].ToLowerInvariant().Trim('>', ' ') : null;
            var from = H("From"); var ret = H("Return-Path"); var reply = H("Reply-To");
            items.Add(("От кого", Decode(from) ?? "—"));
            if (H("Subject") is { } subj) items.Add(("Тема", Decode(subj)));
            if (H("Date") is { } date) items.Add(("Дата", date));
            if (ret != null) items.Add(("Ответы о доставке (Return-Path)", ret));
            if (reply != null) items.Add(("Ответ уйдёт на", Decode(reply)));
            string fd = Dom(Addr(from)), rd = Dom(Addr(ret)), rpd = Dom(Addr(reply));
            if (rpd != null && fd != null && Registrable(rpd) != Registrable(fd))
                sig.Add((true, $"Ответ уйдёт на другой домен ({rpd}), чем отправитель ({fd}) — так делают мошенники, чтобы переписка шла им."));
            if (rd != null && fd != null && Registrable(rd) != Registrable(fd))
                sig.Add((false, $"Отправлено через сервис {rd} (рассылки так делают нормально, но проверь, что ты ждёшь письмо от {fd})."));

            // чужой адрес прямо в имени: «support@bank.ua <x@evil.top>» — телефон покажет только имя
            var shown = Regex.Match(Decode(from ?? ""), @"^(.*)<[^<>]*>\s*$").Groups[1].Value;
            if (Regex.Match(shown, @"[\w.+\-]+@([\w\-]+(?:\.[\w\-]+)+)") is { Success: true } inName && fd != null && Registrable(inName.Groups[1].Value.ToLowerInvariant()) != Registrable(fd))
                sig.Add((true, $"В имени отправителя написан чужой адрес ({inName.Value}), а письмо — с {fd}."));
            if (fd != null && Imitation(fd) is { } fake) sig.Add((true, T("Адрес отправителя") + ": " + T(fake.Text)));

            // проверки подлинности: верим верхнему заголовку — его поставил твой почтовый сервер, остальные мог написать кто угодно
            var auth = All("Authentication-Results").FirstOrDefault() ?? All("ARC-Authentication-Results").FirstOrDefault() ?? "";
            foreach (var k in new[] { "spf", "dkim", "dmarc" })
            {
                var m = Regex.Match(auth, @"\b" + k + @"\s*=\s*(\w+)", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var v = m.Groups[1].Value.ToLowerInvariant();
                items.Add((k.ToUpperInvariant(), v));
                if (v is "fail" or "softfail" or "permerror") sig.Add((true, $"{k.ToUpperInvariant()} не прошёл ({v}) — письмо могло быть отправлено не тем, за кого себя выдаёт."));
                else if (v == "pass") sig.Add((false, $"{k.ToUpperInvariant()} пройден"));
            }

            // путь письма: Received снизу вверх
            var received = All("Received").Reverse().ToList();
            var hops = new List<string>();
            DateTime? first = null, last = null;
            string origin = null;
            foreach (var r in received)
            {
                var fromHost = Regex.Match(r, @"from\s+(\S+)").Groups[1].Value;
                var ip = Regex.Match(r, @"\[(?:IPv6:)?(\d{1,3}(?:\.\d{1,3}){3}|[0-9a-f:]{6,}(?:%\w+)?)\]", RegexOptions.IgnoreCase).Groups[1].Value;
                var by = Regex.Match(r, @"by\s+(\S+)").Groups[1].Value.TrimEnd(';', ',');
                if (fromHost.Trim('[', ']') == ip) fromHost = "";
                int semi = r.LastIndexOf(';');
                DateTime? at = null;
                if (semi > 0 && DateTime.TryParse(Regex.Replace(r[(semi + 1)..], @"\s*\(.*\)\s*$", "").Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt)) at = dt;
                first ??= at; if (at != null) last = at;
                if (origin == null && IPAddress.TryParse(ip, out var addr) && !IsPrivate(addr)) origin = ip;
                hops.Add($"{(fromHost != "" ? fromHost + " " : "")}{(ip != "" ? "[" + ip + "]" : fromHost == "" ? "?" : "")} → {(by != "" ? by : "?")}{(at != null ? " · " + at.Value.ToLocalTime().ToString("HH:mm:ss") : "")}");
            }
            if (hops.Count > 0) items.Add(("Путь письма", string.Join("\n", hops)));
            if (Regex.Match(H("X-Originating-IP") ?? "", @"[0-9a-fA-F.:]{7,}") is { Success: true } xo && IPAddress.TryParse(xo.Value, out var xa) && !IsPrivate(xa)) origin = xo.Value;
            if (origin != null) items.Add(("IP отправителя", origin + " — проверь его в разделе «IP-адрес»"));
            if (first != null && last != null) items.Add(("Шло", Math.Max(0, (last.Value - first.Value).TotalSeconds) < 120 ? $"{Math.Max(0, (last.Value - first.Value).TotalSeconds):0} с" : $"{(last.Value - first.Value).TotalMinutes:0} мин"));
            if (H("X-Mailer") is { } mailer) items.Add(("Почтовая программа", mailer));
            return (items, sig);
        }

        static readonly Regex EncodedWord = new(@"=\?([^?\s]+)\?([BbQq])\?([^?]*)\?=(?:\s+(?==\?[^?\s]+\?[BbQq]\?))?");

        /// <summary>
        /// Заголовки в кодировке «=?UTF-8?B?…?=» → обычный текст. Длинный заголовок режут на куски, причём и посреди буквы, —
        /// поэтому соседние куски одной кодировки сначала склеиваем, и только потом читаем.
        /// </summary>
        public static string Decode(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder();
            var bytes = new List<byte>();
            string charset = null;
            int pos = 0;
            void Flush()
            {
                if (bytes.Count == 0) return;
                Encoding enc;
                try { enc = Encoding.GetEncoding(charset); } catch (ArgumentException) { enc = Encoding.UTF8; }
                sb.Append(enc.GetString(bytes.ToArray()));
                bytes.Clear();
            }
            foreach (Match m in EncodedWord.Matches(s))
            {
                if (m.Index > pos) { Flush(); sb.Append(s, pos, m.Index - pos); }
                pos = m.Index + m.Length;
                var cs = m.Groups[1].Value.Split('*')[0];   // «utf-8*ru» — язык после звёздочки
                byte[] data;
                try { data = m.Groups[2].Value is "B" or "b" ? Convert.FromBase64String(Pad(m.Groups[3].Value)) : QDecode(m.Groups[3].Value); }
                catch (FormatException) { Flush(); sb.Append(m.Value); continue; }
                if (!cs.Equals(charset, StringComparison.OrdinalIgnoreCase)) { Flush(); charset = cs; }
                bytes.AddRange(data);
            }
            Flush();
            return sb.Append(s, pos, s.Length - pos).ToString();
        }

        static string Pad(string b64) { b64 = b64.TrimEnd('='); return b64 + new string('=', (4 - b64.Length % 4) % 4); }

        static byte[] QDecode(string s)
        {
            var bytes = new List<byte>();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '_') bytes.Add(32);
                else if (s[i] == '=' && i + 2 < s.Length && byte.TryParse(s.AsSpan(i + 1, 2), NumberStyles.HexNumber, null, out var b)) { bytes.Add(b); i += 2; }
                else bytes.Add((byte)s[i]);
            }
            return bytes.ToArray();
        }

        // ------------------------------------------------------------------
        //  Почтовый адрес: существует ли домен, принимает ли почту, одноразовый ли
        // ------------------------------------------------------------------

        static readonly HashSet<string> Disposable = new(StringComparer.OrdinalIgnoreCase)
        {
            "mailinator.com", "10minutemail.com", "guerrillamail.com", "guerrillamail.net", "sharklasers.com", "temp-mail.org", "tempmail.com", "yopmail.com",
            "trashmail.com", "getnada.com", "dispostable.com", "maildrop.cc", "throwawaymail.com", "fakeinbox.com", "mohmal.com", "emailondeck.com",
            "mintemail.com", "tempr.email", "mail.tm", "moakt.com", "1secmail.com", "spamgourmet.com", "burnermail.io", "tempmailo.com", "emailfake.com",
            "mytemp.email", "inboxkitten.com", "harakirimail.com", "mailnesia.com", "tmpmail.org", "tmail.ws", "linshiyouxiang.net", "dropmail.me",
        };

        public static async Task<List<(string K, string V)>> EmailCheck(string email)
        {
            email = (email ?? "").Trim();
            var res = new List<(string, string)>();
            var m = Regex.Match(email, @"^[^@\s]+@([^@\s]+\.[^@\s]{2,})$");
            if (!m.Success) { res.Add(("Адрес", "написан с ошибкой — должно быть имя@домен.зона")); return res; }
            var dom = HostOf(m.Groups[1].Value);
            var reg = Registrable(dom);
            res.Add(("Домен", dom));
            async Task<List<string>> Q(string name, string type) => (await DnsQuery(name, type)).Data;
            async Task<bool> OneTime()
            {
                if (Disposable.Contains(dom) || Disposable.Contains(reg)) return true;
                // новые одноразовые домены появляются каждый день — спросим открытый список; уходит только домен, без имени ящика
                try { using var doc = await Json("https://open.kickbox.com/v1/disposable/" + Uri.EscapeDataString(dom)); return doc.RootElement.TryGetProperty("disposable", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.True; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { return false; }
            }
            var once = OneTime();
            var (mxT, aT, txtT, dmT) = (Q(dom, "MX"), Q(dom, "A"), Q(dom, "TXT"), Q("_dmarc." + dom, "TXT"));
            await Task.WhenAll(once, mxT, aT, txtT, dmT);
            res.Add(("Одноразовая почта", once.Result ? "ДА — такие ящики живут минуты, ими пользуются для спама и обмана" : "не похоже"));
            // «0 .» — домен прямо говорит: почту не принимаю (RFC 7505); без MX письмо пробуют доставить на сам сервер домена
            var mx = mxT.Result.Select(x => (Order: int.TryParse(x.Split(' ')[0], out var n) ? n : 0, Host: x.Split(' ').Last().TrimEnd('.'))).Where(x => x.Host != "").OrderBy(x => x.Order).ToList();
            res.Add(("Принимает почту (MX)", mx.Count > 0 ? T("да") + ": " + string.Join(", ", mx.Take(3).Select(x => x.Host))
                : mxT.Result.Count > 0 ? "НЕТ — домен прямо указал, что почту не принимает" : aT.Result.Count > 0 ? "возможно: отдельного почтового сервера нет, письма идут на сам сайт" : "НЕТ — на этот адрес письма не дойдут"));
            var spf = txtT.Result.FirstOrDefault(t => t.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase));
            res.Add(("SPF (кто может слать от имени домена)", spf == null ? "нет — от имени домена легко подделать письмо" : Regex.IsMatch(spf, @"(^|\s)\+?all\b") ? T("разрешено всем — от имени домена легко подделать письмо") + $" ({spf})" : spf));
            var dmarc = dmT.Result.FirstOrDefault(t => t.StartsWith("v=DMARC", StringComparison.OrdinalIgnoreCase));
            if (dmarc == null && reg != dom) dmarc = (await Q("_dmarc." + reg, "TXT")).FirstOrDefault(t => t.StartsWith("v=DMARC", StringComparison.OrdinalIgnoreCase));
            var policy = dmarc == null ? "" : Regex.Match(dmarc, @"(?:^|;)\s*p\s*=\s*(\w+)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
            res.Add(("DMARC (что делать с подделками)", dmarc == null ? "нет" : policy == "reject" ? "отклонять ✓" : policy == "quarantine" ? "в спам ✓" : "только наблюдать (p=none)"));
            if (Imitation(dom) is { } fake) res.Add(("Похоже на подделку", T(fake.Text)));
            if (await DomainAge(dom) is double days) res.Add(("Возраст домена", days < 60 ? $"{days:0} дн. — ОЧЕНЬ НОВЫЙ, будь осторожен" : days < 365 ? $"{days:0} дн." : $"{days / 365:0.#} лет"));
            return res;
        }

        // ------------------------------------------------------------------
        //  Сайт: на чём сделан, robots.txt, security.txt
        // ------------------------------------------------------------------

        static readonly (string Name, string Pattern, string Where)[] Tech =
        {
            ("WordPress", "wp-content|wp-includes", "html"), ("Joomla", "/media/jui/|joomla", "html"), ("Drupal", "drupal-settings-json|/sites/default/files", "html"),
            ("1С-Битрикс", "/bitrix/|bx-core", "html"), ("Tilda", "tildacdn|t-records", "html"), ("Wix", "wixstatic|_wixCssImports", "html"),
            ("Shopify", "cdn.shopify.com", "html"), ("Squarespace", "squarespace", "html"), ("Webflow", "webflow", "html"), ("Ghost", "ghost-sdk|content=\"Ghost", "html"),
            ("OpenCart", "catalog/view/theme", "html"), ("PrestaShop", "prestashop", "html"), ("Magento", "Mage.Cookies|/static/version", "html"), ("Horoshop", "horoshop", "html"),
            ("Next.js", "__NEXT_DATA__|/_next/", "html"), ("Nuxt", "__NUXT__|/_nuxt/", "html"), ("Angular", "ng-version", "html"), ("React", "data-reactroot|react-dom", "html"),
            ("Vue", "data-v-[0-9a-f]{6}|vue.runtime", "html"), ("Svelte", "svelte-", "html"), ("Astro", "astro-island|/_astro/", "html"), ("Gatsby", "___gatsby", "html"),
            ("jQuery", "jquery[.-]", "html"), ("Bootstrap", "bootstrap(\\.min)?\\.(css|js)", "html"), ("Tailwind", "tailwind", "html"),
            ("Google Analytics", "googletagmanager.com|google-analytics.com", "html"), ("Яндекс Метрика", "mc.yandex.ru|ym\\(", "html"),
            ("Facebook Pixel", "connect.facebook.net", "html"), ("Hotjar", "hotjar", "html"), ("TikTok Pixel", "analytics.tiktok.com", "html"),
            ("reCAPTCHA", "recaptcha", "html"), ("Cloudflare Turnstile", "challenges.cloudflare.com", "html"), ("Intercom", "intercom", "html"), ("Jivo", "jivosite|code.jivo", "html"),
        };

        public static async Task<List<(string K, string V)>> SiteTech(string input)
        {
            var url = Url(input);
            var res = new List<(string, string)>();
            using var resp = await Http.GetAsync(url);
            var html = CustomHub.Decode(await resp.Content.ReadAsByteArrayAsync(), resp.Content.Headers.ContentType?.CharSet);
            if (html.Length > 600_000) html = html[..600_000];
            // ищем по тегам и скриптам: статья со словом «Webflow» — ещё не сайт на Webflow
            var markup = string.Join("\n", Regex.Matches(html, @"<script\b[^>]*>[\s\S]*?</script>|<[^>]+>", RegexOptions.IgnoreCase).Select(x => x.Value));
            string Hd(string k) => resp.Headers.TryGetValues(k, out var v) ? string.Join(", ", v) : resp.Content.Headers.TryGetValues(k, out var c) ? string.Join(", ", c) : null;
            res.Add(("Адрес после переходов", resp.RequestMessage?.RequestUri?.ToString() ?? url));
            res.Add(("Ответ", (int)resp.StatusCode + " " + resp.ReasonPhrase));
            if (Hd("Server") is { } srv) res.Add(("Сервер", srv));
            if (Hd("X-Powered-By") is { } pb) res.Add(("Работает на", pb));
            var cdn = new List<string>();
            if (Hd("CF-RAY") != null) cdn.Add("Cloudflare");
            if (Hd("X-Amz-Cf-Id") != null) cdn.Add("Amazon CloudFront");
            if (Hd("X-Vercel-Id") != null) cdn.Add("Vercel");
            if (Hd("X-Served-By") is { } sb && sb.Contains("cache")) cdn.Add("Fastly");
            if (Hd("X-Akamai-Transformed") != null || (Hd("Server") ?? "").Contains("Akamai")) cdn.Add("Akamai");
            if (Hd("X-GitHub-Request-Id") != null) cdn.Add("GitHub Pages");
            if (Hd("X-Nf-Request-Id") != null) cdn.Add("Netlify");
            if (cdn.Count > 0) res.Add(("CDN / хостинг", string.Join(", ", cdn)));
            var gen = Regex.Match(html, @"<meta[^>]+name=[""']generator[""'][^>]+content=[""']([^""']+)", RegexOptions.IgnoreCase);
            if (gen.Success) res.Add(("Генератор", WebUtility.HtmlDecode(gen.Groups[1].Value)));
            var found = Tech.Where(t => Regex.IsMatch(markup, t.Pattern, RegexOptions.IgnoreCase)).Select(t => t.Name).Distinct().ToList();
            res.Add(("Технологии", found.Count > 0 ? string.Join(", ", found) : "ничего известного не нашёл"));
            var title = Regex.Match(html, @"<title[^>]*>([^<]{1,200})", RegexOptions.IgnoreCase);
            if (title.Success) res.Add(("Заголовок", WebUtility.HtmlDecode(title.Groups[1].Value.Trim())));

            var baseUri = resp.RequestMessage?.RequestUri ?? new Uri(url);
            async Task<string> Small(string path)
            {
                try
                {
                    using var r = await Http.GetAsync(new Uri(baseUri, path));
                    if (!r.IsSuccessStatusCode) return null;
                    var t = CustomHub.Decode(await r.Content.ReadAsByteArrayAsync(), r.Content.Headers.ContentType?.CharSet);
                    return t.TrimStart().StartsWith("<") ? null : t;   // страница-заглушка вместо файла
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return null; }
            }
            var robots = await Small("/robots.txt");
            if (robots != null)
            {
                var dis = robots.Split('\n').Where(l => l.TrimStart().StartsWith("Disallow:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Split(':', 2)[1].Trim()).Where(x => x != "").Distinct().Take(15).ToList();
                var maps = robots.Split('\n').Where(l => l.TrimStart().StartsWith("Sitemap:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Split(':', 2)[1].Trim()).Take(3).ToList();
                res.Add(("robots.txt — скрыто от поисковиков", dis.Count > 0 ? string.Join("\n", dis) : "ничего"));
                if (maps.Count > 0) res.Add(("Карта сайта", string.Join("\n", maps)));
            }
            else res.Add(("robots.txt", "нет"));
            var sec = await Small("/.well-known/security.txt");
            res.Add(("security.txt (куда сообщать об уязвимостях)", sec != null ? Regex.Match(sec, @"Contact:\s*(\S+)", RegexOptions.IgnoreCase).Groups[1].Value is { Length: > 0 } c ? c : "есть" : "нет"));
            return res;
        }

        // ------------------------------------------------------------------
        //  Открытые порты одного адреса (свой роутер, свой сервер)
        // ------------------------------------------------------------------

        static readonly (int Port, string What, bool Risky)[] CommonPorts =
        {
            (21, "FTP", true), (22, "SSH", false), (23, "Telnet", true), (25, "почта SMTP", false), (53, "DNS", false), (80, "сайт HTTP", false), (110, "почта POP3", false),
            (139, "общие папки Windows (NetBIOS)", true), (143, "почта IMAP", false), (443, "сайт HTTPS", false), (445, "общие папки Windows (SMB)", true),
            (554, "камеры RTSP", true), (1433, "база MS SQL", true), (1900, "UPnP", true), (3306, "база MySQL", true), (3389, "удалённый рабочий стол (RDP)", true),
            (5432, "база PostgreSQL", true), (5900, "удалённый доступ VNC", true), (6379, "Redis", true), (7547, "управление роутером провайдером (TR-069)", true),
            (8080, "веб-панель / прокси", false), (8443, "веб-панель HTTPS", false), (8291, "MikroTik Winbox", true), (9100, "принтер", false), (27017, "MongoDB", true),
        };

        /// <summary>Какие из 25 популярных портов открыты. Подключение — обычное (как браузер), без сканирования сети целиком.</summary>
        public static async Task<List<(string K, string V)>> Ports(string input, Action<string> progress = null)
        {
            var host = HostOf(input);
            if (host == "") host = WifiTools.Gateway()?.ToString() ?? "";
            if (host == "") throw new InvalidOperationException("укажи адрес");
            var addrs = await Dns.GetHostAddressesAsync(host);
            if (addrs.Length == 0) throw new InvalidOperationException("у этого домена нет адреса");
            var ip = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.First();
            int done = 0;
            var tasks = CommonPorts.Select(async p =>
            {
                using var tcp = new TcpClient(ip.AddressFamily);
                bool open;
                try
                {
                    using var limit = new System.Threading.CancellationTokenSource(1800);
                    await tcp.ConnectAsync(ip, p.Port, limit.Token);
                    open = tcp.Connected;
                }
                catch { open = false; }
                progress?.Invoke($"Проверяю порты… {System.Threading.Interlocked.Increment(ref done) * 100 / CommonPorts.Length}%");
                return (p, open);
            }).ToList();
            var results = await Task.WhenAll(tasks);
            var res = new List<(string, string)> { ("Адрес", host == ip.ToString() ? host : $"{host} ({ip})") };
            var open = results.Where(r => r.open).ToList();
            if (open.Count == 0) res.Add(("Открытые порты", "ни одного из популярных — снаружи всё закрыто ✓"));
            foreach (var (p, _) in open)
                res.Add(($"{p.Port}", p.What + (p.Risky ? " — ⚠ если это смотрит в интернет, лучше закрыть или спрятать за VPN" : "")));
            return res;
        }

        // ------------------------------------------------------------------
        //  MAC-адрес → производитель
        // ------------------------------------------------------------------

        public static async Task<string> MacVendor(string mac)
        {
            var clean = Regex.Replace(mac ?? "", "[^0-9A-Fa-f]", "");
            if (clean.Length < 6) throw new InvalidOperationException("MAC-адрес — 12 знаков, например 3C:22:FB:12:34:56");
            int first = Convert.ToInt32(clean[..2], 16);
            if ((first & 2) != 0) return "Случайный (частный) адрес — так телефоны и ноутбуки прячут настоящий MAC в чужих сетях";
            using var r = await Http.GetAsync("https://api.macvendors.com/" + clean[..6]);
            if (r.StatusCode == HttpStatusCode.NotFound) return "Производитель не найден в базе";
            r.EnsureSuccessStatusCode();
            return (await r.Content.ReadAsStringAsync()).Trim();
        }

        // ------------------------------------------------------------------
        //  Невидимые символы и подмена букв
        // ------------------------------------------------------------------

        public record TextReport(string Clean, List<string> Found);

        /// <summary>
        /// Находит невидимые символы (нулевой ширины, разворот текста), латиницу вперемешку с кириллицей в одном слове
        /// («раураl» с латинской a) — так обходят фильтры и подделывают ссылки и логины.
        /// </summary>
        public static TextReport HiddenChars(string text)
        {
            var found = new List<string>();
            var sb = new StringBuilder();
            var secret = new StringBuilder();
            int zw = 0, bidi = 0, nbsp = 0, tags = 0;
            text ??= "";
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    int cp = char.ConvertToUtf32(c, text[i + 1]);
                    // «знаки-метки» U+E0000…: их не видно, но в них прячут целые фразы — например, команды для ИИ. У флагов Англии и Шотландии они законны
                    if (cp is >= 0xE0000 and <= 0xE007F or >= 0xE0100 and <= 0xE01EF && !(tags == 0 && IsFlag(sb)))
                    {
                        tags++;
                        if (cp is >= 0xE0020 and <= 0xE007E) secret.Append((char)(cp - 0xE0000));
                        i++;
                        continue;
                    }
                    sb.Append(c).Append(text[++i]);
                    continue;
                }
                // склейка эмодзи (семья, профессии, флаги) — не трюк: без неё смайлик распадётся на части
                if (c == '\u200D' && i > 0 && i + 1 < text.Length && (char.IsLowSurrogate(text[i - 1]) || text[i - 1] == '\uFE0F') && (char.IsHighSurrogate(text[i + 1]) || text[i + 1] is >= '\u2600' and <= '\u27BF')) { sb.Append(c); continue; }
                if (c is '\u200B' or '\u200C' or '\u200D' or >= '\u2060' and <= '\u2064' or '\uFEFF' or '\u00AD' or '\u180E' or '\u034F' or '\u115F' or '\u1160' or '\u3164' or '\uFFA0') { zw++; continue; }
                if (c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C') { bidi++; continue; }
                if (c is '\u00A0' or '\u202F' or '\u2007' or '\u2009') { nbsp++; sb.Append(' '); continue; }
                sb.Append(c);
            }
            static bool IsFlag(StringBuilder s) { for (int k = s.Length - 1; k > 0; k--) { if (s[k] == '\uDFF4' && s[k - 1] == '\uD83C') return true; if (s[k] != '\uDB40' && !(s[k] >= '\uDC20' && s[k] <= '\uDC7F')) return false; } return false; }
            if (tags > 0) found.Add(secret.Length > 0 ? $"Спрятанный текст (невидимые знаки-метки): «{Short(secret.ToString(), 160)}»" : $"Невидимых знаков-меток: {tags}");
            if (zw > 0) found.Add($"Невидимых символов нулевой ширины: {zw} — ими помечают текст или обходят фильтры");
            if (bidi > 0) found.Add($"Символов разворота текста: {bidi} — ими маскируют расширения файлов и адреса");
            if (nbsp > 0) found.Add($"Неразрывных пробелов: {nbsp} (обычно безвредно)");
            foreach (Match w in Regex.Matches(sb.ToString(), @"[\p{L}]{3,}"))
            {
                bool lat = w.Value.Any(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
                bool cyr = w.Value.Any(ch => ch is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё' or 'і' or 'ї' or 'є' or 'ґ' or 'І' or 'Ї' or 'Є' or 'Ґ');
                if (!cyr) cyr = lat && w.Value.Any(ch => ch is >= '\u0370' and <= '\u03FF' or >= '\u0400' and <= '\u04FF');
                if (lat && cyr) found.Add($"«{w.Value}» — латиница и кириллица в одном слове (подмена букв)");
                if (found.Count > 25) break;
            }
            if (found.Count == 0) found.Add("Ничего подозрительного: невидимых символов и подмены букв нет ✓");
            return new TextReport(sb.ToString(), found);
        }
    }
}
