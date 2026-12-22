using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  Почта по IMAP: Gmail, Outlook, ukr.net, i.ua, Яндекс…
    // =====================================================================

    public class MailHub : Integration
    {
        public override string Key => "mail";
        public override string Name => "Почта (Gmail, iCloud, ukr.net)";
        public override string Glyph => "";
        public override string Color => "#0A84FF";
        public override string Desc => "Непрочитанные письма в острове и всплывашка о новых — от кого и тема. Письма только читаются заголовками и не помечаются прочитанными";
        public override string Help => "Gmail: включи двухэтапную проверку и создай «Пароль приложения» (myaccount.google.com/apppasswords) — обычный пароль Google не подойдёт. " +
                                       "iCloud: imap.mail.me.com и пароль приложения с account.apple.com. ukr.net: imap.ukr.net (включи IMAP в настройках ящика и создай пароль для программ). " +
                                       "Outlook и Hotmail не подключатся: Microsoft отключила вход по паролю для почтовых программ. Пароль хранится зашифрованным";
        public override string HelpUrl => "https://myaccount.google.com/apppasswords";
        public override HubField[] Fields => new[]
        {
            new HubField("host", "Сервер IMAP", "imap.gmail.com", Default: "imap.gmail.com"),
            new HubField("user", "Логин (почта)", "name@gmail.com"),
            new HubField("password", "Пароль приложения", "", "secret"),
            new HubField("notify", "Сообщать о новых письмах", "", "bool", Required: false, Default: "1"),
            new HubField("folder", "Папка", "INBOX", Required: false, Default: "INBOX"),
        };
        public override string[] DefaultSend => new[] { "mail" };
        public override int PollSeconds => 120;

        string WebUrl => V("host").ToLowerInvariant() switch
        {
            var h when h.Contains("gmail") => "https://mail.google.com/",
            var h when h.Contains("outlook") || h.Contains("office365") || h.Contains("hotmail") => "https://outlook.live.com/mail/",
            var h when h.Contains("me.com") || h.Contains("icloud") => "https://www.icloud.com/mail",
            var h when h.Contains("ukr.net") => "https://mail.ukr.net/",
            var h when h.Contains("i.ua") => "https://mail.i.ua/",
            var h when h.Contains("yandex") => "https://mail.yandex.ru/",
            var h when h.Contains("proton") => "https://mail.proton.me/",
            _ => null,
        };

        public override async Task<string> Test()
        {
            await Poll();
            return "Работает ✓ " + Status;
        }

        public override async Task Poll()
        {
            var host = V("host").Trim();
            int port = 993;
            if (host.Contains(':') && int.TryParse(host[(host.LastIndexOf(':') + 1)..], out var p)) { port = p; host = host[..host.LastIndexOf(':')]; }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            using var imap = await Imap.Connect(host, port, cts.Token);
            // Google показывает пароль приложения с пробелами — так его и копируют
            var pass = host.Contains("gmail") || host.Contains("google") ? Regex.Replace(V("password"), @"\s", "") : V("password");
            await imap.Cmd($"LOGIN {Imap.Q(V("user"))} {Imap.Q(pass)}", cts.Token, Regex.IsMatch(host, "outlook|office365|hotmail|live\\.com")
                ? "Microsoft отключила вход по паролю для почтовых программ — Outlook и Hotmail так не подключить" : "неверный логин или пароль приложения");
            var box = await imap.Cmd("EXAMINE " + Imap.Q(Imap.Folder(V("folder") == "" ? "INBOX" : V("folder"))), cts.Token, "нет такой папки");   // только чтение: письма не становятся прочитанными
            var validity = box.Select(l => Regex.Match(l, @"UIDVALIDITY (\d+)")).FirstOrDefault(m => m.Success)?.Groups[1].Value ?? "0";
            var search = await imap.Cmd("UID SEARCH UNSEEN", cts.Token);
            var uids = search.SelectMany(l => l.StartsWith("* SEARCH") ? l[8..].Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>())
                             .Select(x => uint.TryParse(x, out var u) ? u : 0).Where(u => u > 0).OrderByDescending(u => u).ToList();
            var mails = new List<(uint Uid, string From, string Subject, DateTime? Date)>();
            if (uids.Count > 0) mails = Parse(await imap.Cmd($"UID FETCH {string.Join(",", uids.Take(10))} (UID BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)])", cts.Token)).OrderByDescending(m => m.Uid).ToList();
            try { await imap.Cmd("LOGOUT", cts.Token); } catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException) { }

            // номера писем в ящике только растут: новое — всё, что больше уже виденного. Сменился ящик или его нумерация — начинаем заново, без всплывашек
            var boxId = Integrations.Md5(host + "|" + V("user") + "|" + V("folder"))[..8] + ":" + validity;
            var top = (St("top") ?? "").Split('|');
            bool known = top.Length == 2 && top[0] == boxId;
            uint last = known && uint.TryParse(top[1], out var t) ? t : 0;
            if (known && Flag("notify"))
            {
                int count = uids.Count(u => u > last);
                var fresh = mails.Where(x => x.Uid > last).ToList();
                if (count == 1 && fresh.Count == 1) { Notify("✉ " + fresh[0].From, fresh[0].Subject, WebUrl); Integrations.Publish("mail", "Письмо от " + fresh[0].From, fresh[0].Subject); }
                else if (count > 0) { Notify($"Новых писем: {count}", string.Join(" · ", fresh.Take(3).Select(x => x.From)), WebUrl); Integrations.Publish("mail", $"Новых писем: {count}", string.Join("\n", fresh.Take(5).Select(x => x.From + ": " + x.Subject))); }
            }
            SetSt("top", boxId + "|" + Math.Max(last, uids.Count > 0 ? uids[0] : 0));
            SetSt("seen", null);
            Rows = mails.Select(x => new HubRow { Title = x.Subject, Sub = x.From + (x.Date is DateTime dt ? " · " + (dt.Date == DateTime.Today ? dt.ToString("HH:mm") : dt.ToString("d MMM", Fmt.Ru)) : ""), Url = WebUrl }).ToList();
            Status = uids.Count == 0 ? "Всё прочитано ✓" : "Непрочитанных: " + uids.Count;
        }

        /// <summary>Ответ FETCH → письма. Номер письма сервер вправе прислать и до заголовков, и после них.</summary>
        internal static List<(uint Uid, string From, string Subject, DateTime? Date)> Parse(List<string> lines)
        {
            var res = new List<(uint, string, string, DateTime?)>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (!Regex.IsMatch(lines[i], @"^\* \d+ FETCH", RegexOptions.IgnoreCase)) continue;
                int next = i + 1;
                while (next < lines.Count && !Regex.IsMatch(lines[next], @"^\* \d+ ")) next++;
                bool lit = Regex.IsMatch(lines[i], @"\{\d+\}$") && i + 1 < next;
                var meta = lines[i] + " " + string.Join(" ", lines.Skip(i + (lit ? 2 : 1)).Take(next - i - (lit ? 2 : 1)));
                var uid = Regex.Match(meta, @"\bUID (\d+)", RegexOptions.IgnoreCase);
                if (!lit || !uid.Success) continue;
                var headers = Regex.Replace(lines[i + 1], @"\r?\n[ \t]+", " ").Split('\n');
                string H(string k) => headers.FirstOrDefault(h => h.StartsWith(k + ":", StringComparison.OrdinalIgnoreCase))?[(k.Length + 1)..].Trim();
                var raw = H("From") ?? "";
                var name = Osint.Decode(Regex.Match(raw, @"^\s*""?(.*?)""?\s*<[^<>]*>\s*$").Groups[1].Value).Trim(' ', '"');
                var subject = Osint.Decode(H("Subject") ?? "");
                DateTime? date = DateTime.TryParse(Regex.Replace(H("Date") ?? "", @"\s*\(.*\)\s*$", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
                res.Add((uint.Parse(uid.Groups[1].Value), name != "" ? name : Osint.Decode(raw).Trim('<', '>', ' '), subject != "" ? subject : "(" + T("без темы") + ")", date));
                i = next - 1;
            }
            return res;
        }

        /// <summary>Минимальный IMAP-клиент: TLS, команды с метками, литералы {n}.</summary>
        internal sealed class Imap : IDisposable
        {
            readonly TcpClient _tcp;
            readonly SslStream _ssl;
            readonly byte[] _buf = new byte[8192];
            int _len, _pos, _tag;

            Imap(TcpClient tcp, SslStream ssl) { _tcp = tcp; _ssl = ssl; }

            public static async Task<Imap> Connect(string host, int port, CancellationToken ct)
            {
                var tcp = new TcpClient();
                SslStream ssl = null;
                try
                {
                    await tcp.ConnectAsync(host, port, ct);
                    ssl = new SslStream(tcp.GetStream());
                    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct);
                    var im = new Imap(tcp, ssl);
                    var greet = await im.Line(ct);
                    if (!greet.StartsWith("* OK")) throw new InvalidOperationException("сервер не похож на IMAP: " + Integrations.Snip(greet));
                    return im;
                }
                catch { ssl?.Dispose(); tcp.Dispose(); throw; }
            }

            // перевод строки внутри значения превратился бы во вторую команду серверу
            public static string Q(string s) => "\"" + Regex.Replace(s ?? "", @"[\r\n\0]", "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

            /// <summary>Имя папки кириллицей → «modified UTF-7», как требует IMAP: «Работа» → «&BCAEMAQxBD4EQgQw-».</summary>
            public static string Folder(string s)
            {
                if (Regex.IsMatch(s, @"^[\x20-\x7e]*&[A-Za-z0-9+,]+-[\x20-\x7e]*$")) return s;   // уже закодировано
                return Regex.Replace(s.Replace("&", "&-"), @"[^\x20-\x7e]+", m => "&" + Convert.ToBase64String(Encoding.BigEndianUnicode.GetBytes(m.Value)).TrimEnd('=').Replace('/', ',') + "-");
            }

            async Task<int> Fill(CancellationToken ct)
            {
                _len = await _ssl.ReadAsync(_buf, ct);
                _pos = 0;
                if (_len == 0) throw new IOException("сервер закрыл соединение");
                return _len;
            }

            async Task<string> Line(CancellationToken ct)
            {
                var ms = new MemoryStream();
                while (true)
                {
                    if (_pos >= _len) await Fill(ct);
                    byte b = _buf[_pos++];
                    if (b == '\n') break;
                    if (b != '\r') ms.WriteByte(b);
                    if (ms.Length > 256 * 1024) throw new IOException("слишком длинный ответ сервера");
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }

            async Task<string> Exact(int n, CancellationToken ct)
            {
                if (n > 1024 * 1024) throw new IOException("слишком длинный ответ сервера");
                var data = new byte[n];
                int got = 0;
                while (got < n)
                {
                    if (_pos >= _len) await Fill(ct);
                    int take = Math.Min(n - got, _len - _pos);
                    Array.Copy(_buf, _pos, data, got, take);
                    _pos += take; got += take;
                }
                return Encoding.UTF8.GetString(data);
            }

            /// <summary>Команда → все строки ответа; литерал {n} возвращается отдельной строкой целиком.</summary>
            public async Task<List<string>> Cmd(string cmd, CancellationToken ct, string onNo = null)
            {
                var tag = "a" + (++_tag);
                var bytes = Encoding.UTF8.GetBytes(tag + " " + cmd + "\r\n");
                await _ssl.WriteAsync(bytes, ct);
                var res = new List<string>();
                while (true)
                {
                    var line = await Line(ct);
                    var lit = Regex.Match(line, @"\{(\d+)\}$");
                    if (lit.Success)
                    {
                        res.Add(line);
                        res.Add(await Exact(int.TryParse(lit.Groups[1].Value, out var n) ? n : int.MaxValue, ct));
                        continue;
                    }
                    if (line.StartsWith(tag + " "))
                    {
                        if (!line.StartsWith(tag + " OK")) throw new InvalidOperationException(onNo ?? Integrations.Snip(line[(tag.Length + 1)..]));
                        return res;
                    }
                    res.Add(line);
                }
            }

            public void Dispose() { try { _ssl.Dispose(); _tcp.Dispose(); } catch { } }
        }
    }

    // =====================================================================
    //  Slack и Gotify: события острова наружу (Gotify — и обратно)
    // =====================================================================

    public class GotifyHub : Integration
    {
        public override string Key => "gotify";
        public override string Name => "Gotify (свой сервер пушей)";
        public override string Glyph => "";
        public override string Color => "#64D2FF";
        public override string Desc => "Свой сервер уведомлений: события острова уходят на телефон, а сообщения от скриптов и умного дома приходят в остров";
        public override string Help => "В Gotify создай приложение (его токен — для отправки) и клиента (его токен — чтобы читать сообщения)";
        public override string HelpUrl => "https://gotify.net/";
        public override HubField[] Fields => new[]
        {
            new HubField("server", "Адрес сервера", "https://push.example.com"),
            new HubField("app", "Токен приложения", "для отправки", "secret"),
            new HubField("client", "Токен клиента", "чтобы получать сообщения (необязательно)", "secret", Required: false),
        };
        public override string[] CanSend => Integrations.EventKinds.Select(e => e.Key).ToArray();
        public override int PollSeconds => 30;

        string Base => Integrations.BaseUrl(V("server"));

        public override async Task<string> Test()
        {
            await Send(new HubEvent("test", "N-Island подключён ✓", "Проверка связи с островом"));
            if (V("client") != "") await Poll();
            return "Работает ✓ Тестовое сообщение отправлено";
        }

        public override async Task Send(HubEvent e)
        {
            using var doc = await Integrations.PostJson(Base + "/message", new { title = e.Title, message = e.Text == "" ? e.Title : e.Text, priority = e.Kind is "alert" or "call" ? 8 : 5 },
                r => r.Headers.TryAddWithoutValidation("X-Gotify-Key", V("app")));   // ключ в заголовке, а не в адресе: адреса остаются в журналах сервера
            Remember("mine", new[] { Integrations.S(doc.RootElement, "id") }, 40, ',');
            Status = "Отправлено " + Clock;
        }

        public override async Task Poll()
        {
            if (V("client") == "") return;
            using var doc = await Integrations.GetJson(Base + "/message?limit=20", r => r.Headers.TryAddWithoutValidation("X-Gotify-Key", V("client")));
            bool first = !long.TryParse(St("last"), out var last);
            var mine = Seen("mine", ',');
            long max = last;
            var rows = new List<HubRow>();
            var fresh = new List<(string Title, string Text, bool Important)>();
            foreach (var m in doc.RootElement.GetProperty("messages").EnumerateArray())
            {
                long id = m.GetProperty("id").GetInt64();
                max = Math.Max(max, id);
                var title = Integrations.S(m, "title"); var msg = Integrations.S(m, "message");
                var at = DateTime.TryParse(Integrations.S(m, "date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (d.Date == DateTime.Today ? d.ToString("HH:mm") : d.ToString("d MMM", Fmt.Ru)) : "";
                rows.Add(new HubRow { Title = title != "" ? title : msg, Sub = string.Join(" · ", new[] { title != "" ? msg : "", at }.Where(x => x != "")) });
                if (!first && id > last && !mine.Contains(id.ToString())) fresh.Add((title != "" ? title : "Gotify", msg, m.TryGetProperty("priority", out var p) && p.ValueKind == JsonValueKind.Number && p.GetInt32() >= 8));
            }
            Rows = rows.Take(10).ToList();
            SetSt("last", max.ToString());
            foreach (var x in Enumerable.Reverse(fresh).TakeLast(4)) Notify(x.Title, x.Text, null, x.Important);   // сервер отдаёт новые первыми — показываем по порядку
            Status = "Обновлено " + Clock;
        }
    }

    // =====================================================================
    //  Работа: Toggl Track (таймер в острове) и WakaTime (время в коде)
    // =====================================================================

    public class TogglHub : Integration
    {
        public override string Key => "toggl";
        public override string Name => "Toggl Track";
        public override string Glyph => "";
        public override string Color => "#E57CD8";
        public override string Desc => "Учёт рабочего времени: идущий таймер в острове, старт и стоп одной кнопкой, сколько отработано сегодня. Может запускаться вместе с помодоро";
        public override string Help => "Toggl Track → Profile settings → API Token";
        public override string HelpUrl => "https://track.toggl.com/profile";
        public override HubField[] Fields => new[]
        {
            new HubField("token", "API-токен", "", "secret"),
            new HubField("desc", "Название для новых записей", "Работа", Required: false, Default: "Работа"),
            new HubField("pomodoro", "Вместе с помодоро", "фокус запускает таймер, перерыв — останавливает", "bool", Required: false, Default: "0"),
        };
        public override int PollSeconds => 180;   // бесплатно Toggl отвечает 30 раз в час

        const string Api = "https://api.track.toggl.com/api/v9";
        void Auth(HttpRequestMessage r) => r.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(V("token") + ":api_token")));
        static bool _hooked;

        public override async Task<string> Test()
        {
            using var me = await Integrations.GetJson(Api + "/me", Auth);
            SetSt("ws", Integrations.S(me.RootElement, "default_workspace_id"));
            await Poll();
            return "Работает ✓ " + Integrations.S(me.RootElement, "fullname") + " · " + Status;
        }

        async Task<string> Workspace()
        {
            if (St("ws") is { Length: > 0 } ws) return ws;
            using var me = await Integrations.GetJson(Api + "/me", Auth);
            ws = Integrations.S(me.RootElement, "default_workspace_id");
            SetSt("ws", ws);
            return ws;
        }

        public async Task<string> Start(string desc = null)
        {
            var ws = await Workspace();
            using var _ = await Integrations.PostJson($"{Api}/workspaces/{ws}/time_entries",
                new { description = string.IsNullOrWhiteSpace(desc) ? V("desc") : desc.Trim(), created_with = "N-Island", start = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), duration = -1, workspace_id = long.Parse(ws) }, Auth);
            await Poll();
            return "Таймер запущен";
        }

        public async Task<string> Stop(string id = null)
        {
            var ws = await Workspace();
            id ??= St("running");
            if (string.IsNullOrEmpty(id)) return "Таймер не идёт";
            var req = new HttpRequestMessage(HttpMethod.Patch, $"{Api}/workspaces/{ws}/time_entries/{id}/stop");
            Auth(req);
            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode != System.Net.HttpStatusCode.Conflict) resp.EnsureSuccessStatusCode();   // 409 — его уже остановили в другом месте
            await Poll();
            return "Таймер остановлен";
        }

        public override async Task Poll()
        {
            HookPomodoro();
            // одним запросом и идущий таймер, и всё отработанное сегодня; сутки с запасом — таймер мог начаться вчера вечером
            JsonDocument doc;
            string Iso(DateTime d) => Esc(d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"));
            try { doc = await Integrations.GetJson($"{Api}/me/time_entries?start_date={Iso(DateTime.Today.AddDays(-1))}&end_date={Iso(DateTime.Now.AddMinutes(5))}", Auth); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.PaymentRequired) { throw new InvalidOperationException("бесплатный лимит Toggl — 30 запросов в час, подожду"); }
            using (doc)
            {
                double secs = 0;
                HubRow row = null;
                string running = "";
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (!DateTime.TryParse(Integrations.S(e, "start"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)) continue;
                    bool now = e.GetProperty("duration").GetInt64() < 0;
                    var stop = now ? DateTime.Now : DateTime.TryParse(Integrations.S(e, "stop"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var s) ? s : start;
                    var from = start < DateTime.Today ? DateTime.Today : start;   // работа через полночь: считаем только сегодняшнюю часть
                    if (stop > from) secs += (stop - from).TotalSeconds;
                    if (!now || row != null) continue;
                    var id = running = Integrations.S(e, "id");
                    var dur = DateTime.Now - start;
                    row = new HubRow { Title = "▶ " + (Integrations.S(e, "description") is { Length: > 0 } d ? d : T("без названия")), Sub = T("идёт") + $" {(int)dur.TotalHours}:{dur.Minutes:00}", ActionText = "Стоп", Action = () => Stop(id) };
                }
                SetSt("running", running);
                Rows = new() { row ?? new HubRow { Title = T("Таймер не запущен"), Sub = V("desc"), ActionText = "Старт", Action = () => Start() } };
                Status = $"Сегодня {(int)(secs / 3600)} ч {(int)(secs % 3600 / 60)} мин";
            }
        }

        void HookPomodoro()
        {
            if (_hooked) return;
            _hooked = true;
            bool lastFocus = false;
            PomodoroService.I.Changed += () =>
            {
                var p = PomodoroService.I;
                bool focus = p.Running && p.Phase == PomoPhase.Focus;
                if (focus == lastFocus) return;   // Changed приходит каждую секунду — реагируем только на смену фазы
                lastFocus = focus;
                if (!Enabled || !Ready || !Flag("pomodoro")) return;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (focus) { await Poll(); if (string.IsNullOrEmpty(St("running"))) { await Start(); SetSt("pomo", St("running")); } }
                        else if (St("pomo") is { Length: > 0 } own) { SetSt("pomo", null); await Stop(own); }   // останавливаем только то, что запустили сами
                    }
                    catch (Exception e) { Status = "Ошибка: " + Integrations.Reason(e); }
                });
            };
        }
    }

    public class WakaTimeHub : Integration
    {
        public override string Key => "wakatime";
        public override string Name => "WakaTime";
        public override string Glyph => "";
        public override string Color => "#2DD4BF";
        public override string Desc => "Сколько ты сегодня программировал: всего, по языкам и проектам — из плагина WakaTime в редакторе";
        public override string Help => "wakatime.com/settings/api-key → скопируй Secret API Key";
        public override string HelpUrl => "https://wakatime.com/settings/api-key";
        public override HubField[] Fields => new[]
        {
            new HubField("key", "Secret API Key", "waka_…", "secret"),
            new HubField("goal", "Цель на день, ч", "0 — без цели", Required: false, Default: "0"),
        };
        public override int PollSeconds => 600;

        void Auth(HttpRequestMessage r) => r.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(V("key"))));

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://wakatime.com/api/v1/users/current/summaries?range=Today", Auth);
            var data = doc.RootElement.GetProperty("data");
            if (data.GetArrayLength() == 0) { Rows = new(); Status = "Сегодня ещё нет данных"; return; }
            var day = data[0];
            var total = day.GetProperty("grand_total");
            double secs = total.GetProperty("total_seconds").GetDouble();
            string Top(string k) => day.TryGetProperty(k, out var arr) ? string.Join(", ", arr.EnumerateArray().Take(3).Select(x => Integrations.S(x, "name") + " " + Integrations.S(x, "text"))) : "";
            var rows = new List<HubRow> { new() { Title = T($"Сегодня: {(int)(secs / 3600)} ч {(int)(secs % 3600 / 60)} мин"), Sub = T("в редакторе"), Url = "https://wakatime.com/dashboard" } };
            if (Top("languages") is { Length: > 0 } langs) rows.Add(new HubRow { Title = T("Языки"), Sub = langs });
            if (Top("projects") is { Length: > 0 } projs) rows.Add(new HubRow { Title = T("Проекты"), Sub = projs });
            if (Integrations.Num(V("goal")) is > 0 and var goal)
            {
                if (secs >= goal * 3600 && St("goal") != DateTime.Today.ToString("yyyyMMdd"))
                {
                    SetSt("goal", DateTime.Today.ToString("yyyyMMdd"));
                    Notify("Цель на день выполнена 🎉", $"{goal:0.#} ч кода");
                }
                rows[0].Sub = T($"цель {goal:0.#} ч") + $" · {Math.Min(100, secs / 36 / goal):0}%";
            }
            Rows = rows;
            Status = $"Сегодня: {(int)(secs / 3600)} ч {(int)(secs % 3600 / 60)} мин";
        }
    }
}
