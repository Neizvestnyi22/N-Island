using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using NIsland.Core;

namespace NIsland.Services
{
    public static partial class Osint
    {
        /// <summary>0 — подписан и подпись верна; 1 — системный файл из каталога Windows; иначе код ошибки WinVerifyTrust.</summary>
        public static (int Hr, string Signer) Signature(string path)
        {
            int hr = VerifySignature(path);
            if (hr == unchecked((int)0x800B0100) && InSystemCatalog(path)) return (1, "Microsoft Windows");
            string signer = null;
            if (hr == 0)
#pragma warning disable SYSLIB0057   // замены для подписи exe в .NET нет: X509CertificateLoader читает только файлы сертификатов
                try { signer = new System.Security.Cryptography.X509Certificates.X509Certificate2(System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path)).GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false); } catch { }
#pragma warning restore SYSLIB0057
            return (hr, signer);
        }
    }

    /// <summary>
    /// Безопасность Windows: проверка настроек и слежение за автозагрузкой. Файлы приложение на вирусы не проверяет —
    /// этим занимается Защитник Windows.
    /// </summary>
    public static class WinSafety
    {
        /// <summary>Путь к программе из строки автозапуска: «"C:\a b\x.exe" -arg» → C:\a b\x.exe.</summary>
        public static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); return e > 1 ? cmd[1..e] : null; }
            var m = Regex.Match(cmd, @"^(.+?\.(exe|com|bat|cmd|vbs|js|ps1|scr|dll))\b", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : cmd.Split(' ')[0];
        }

        static bool InSystemDirs(string path)
        {
            var p = path.ToLowerInvariant();
            return p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant() + "\\")
                || p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).ToLowerInvariant() + "\\")
                || p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).ToLowerInvariant() + "\\");
        }

        public static Task<List<(int Level, string Title, string Advice)>> Audit() => Task.Run(() =>
        {
            var r = new List<(int, string, string)>();
            try
            {
                using var mos = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureAge, IsTamperProtected FROM MSFT_MpComputerStatus");
                foreach (System.Management.ManagementObject o in mos.Get())
                {
                    if (o["AntivirusEnabled"] is false) r.Add((1, "Защитник Windows выключен", "Похоже, работает другой антивирус. Если его нет — включи Защитник в «Безопасности Windows»"));
                    else if (o["RealTimeProtectionEnabled"] is false) r.Add((2, "Защита в реальном времени Защитника выключена", "Включи её в «Безопасность Windows → Защита от вирусов и угроз»"));
                    else r.Add((0, "Защитник Windows работает ✓", null));
                    if (o["AntivirusSignatureAge"] is uint age && age > 7) r.Add((1, $"Базы Защитника не обновлялись {age} дн.", "Открой «Безопасность Windows» и нажми «Проверить наличие обновлений»"));
                    if (o["IsTamperProtected"] is false) r.Add((1, "Защита от подделки выключена", "Включи её — иначе вирус может отключить Защитник"));
                }
            }
            catch { r.Add((1, "Не удалось узнать состояние Защитника Windows", null)); }
            try
            {
                // прямо из реестра: ответ netsh переведён на язык Windows, и «выключен» там не угадать
                var off = new List<string>();
                int seen = 0;
                foreach (var (profile, name) in new[] { ("DomainProfile", "рабочая"), ("StandardProfile", "домашняя"), ("PublicProfile", "общественная") })
                {
                    using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile);
                    if (k?.GetValue("EnableFirewall") is not int on) continue;
                    seen++;
                    if (on == 0) off.Add(name);
                }
                if (off.Count > 0) r.Add((2, "Брандмауэр выключен хотя бы для одной сети", "Включи брандмауэр Windows для всех профилей"));
                else if (seen > 0) r.Add((0, "Брандмауэр включён ✓", null));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
                if (k?.GetValue("EnableLUA") is int lua && lua == 0) r.Add((2, "Контроль учётных записей (UAC) выключен", "Любая программа получает права администратора без спроса. Включи UAC"));
                else if (k?.GetValue("ConsentPromptBehaviorAdmin") is int cp && cp == 0) r.Add((1, "UAC не спрашивает подтверждения", "Подними ползунок UAC хотя бы на уровень по умолчанию"));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer");
                if ((k?.GetValue("SmartScreenEnabled") as string)?.Equals("Off", StringComparison.OrdinalIgnoreCase) == true) r.Add((1, "SmartScreen выключен", "Он предупреждает о скачанных неизвестных программах — включи его"));
            }
            catch { }
            try
            {
                var hosts = File.ReadAllLines(Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts"));
                var guard = new[] { "microsoft.com", "windowsupdate", "update.microsoft", "defender", "virustotal", "kaspersky", "eset", "malwarebytes", "google.com", "bank", "privat24", "monobank", "paypal" };
                var bad = hosts.Select(l => l.Split('#')[0].Trim()).Where(l => l != "").Select(l => Regex.Split(l, @"\s+")).Where(p => p.Length >= 2)
                    .Where(p => guard.Any(g => p[1].Contains(g, StringComparison.OrdinalIgnoreCase))).Select(p => p[1] + " → " + p[0]).ToList();
                if (bad.Count > 0) r.Add((2, "В файле hosts перенаправлены важные сайты", "Так вирусы блокируют антивирусы или подменяют банки: " + string.Join(", ", bad.Take(4))));
            }
            catch { }
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
                if (k?.GetValue("AutoConfigURL") is string pac && pac != "") r.Add((1, "Включён прокси по скрипту (PAC)", "Весь трафик идёт через " + pac + ". Если ты это не ставил — выключи в Параметрах → Сеть → Прокси"));
                else if (k?.GetValue("ProxyEnable") is int pe && pe == 1) r.Add((1, "Включён прокси-сервер: " + k.GetValue("ProxyServer"), "Если это не твой VPN или работа — выключи его"));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server");
                if (k?.GetValue("fDenyTSConnections") is int deny && deny == 0) r.Add((1, "Включён удалённый рабочий стол (RDP)", "Если ты не подключаешься к этому ПК удалённо — выключи: это частая цель атак"));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
                if (k?.GetValue("UEFISecureBootEnabled") is int sb) r.Add(sb == 1 ? (0, "Безопасная загрузка включена ✓", null) : (1, "Безопасная загрузка (Secure Boot) выключена", "Она не даёт вирусу запуститься раньше Windows. Включается в настройках BIOS/UEFI"));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
                if (k?.GetValue("AutoAdminLogon")?.ToString() == "1" && k.GetValueNames().Contains("DefaultPassword")) r.Add((2, "Пароль от Windows лежит в реестре открытым текстом", "Так работает автоматический вход. Выключи его: Win+R → netplwiz"));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters");
                if (k?.GetValue("SMB1") is int smb && smb == 1) r.Add((2, "Включён старый протокол общих папок SMB 1", "Через него расходился WannaCry. Выключи: «Включение компонентов Windows» → SMB 1.0"));
            }
            catch { }
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                if (k?.GetValue("HideFileExt") is int hide && hide == 1) r.Add((1, "Расширения файлов скрыты", "«отчёт.pdf.exe» выглядит как «отчёт.pdf». Включи показ расширений: Проводник → Вид → Показать → Расширения имён файлов"));
            }
            catch { }
            try
            {
                using var mos = new System.Management.ManagementObjectSearcher("SELECT InstalledOn FROM Win32_QuickFixEngineering");
                var last = DateTime.MinValue;
                foreach (System.Management.ManagementObject o in mos.Get())
                    if (DateTime.TryParse(o["InstalledOn"] as string, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) && at > last) last = at;
                if (last > DateTime.MinValue && (DateTime.Now - last).TotalDays is > 60 and var days) r.Add((1, $"Windows не обновлялась {days:0} дн.", "Обновления закрывают дыры, через которые заражают без единого нажатия. Параметры → Центр обновления Windows"));
                else if (last > DateTime.MinValue) r.Add((0, "Обновления Windows свежие ✓", null));
            }
            catch { }
            int unsigned = Maint.Startup().Select(s => ExeFromCommand(s.Command)).Where(p => p != null && File.Exists(p) && !InSystemDirs(p)).Count(p => Osint.Signature(p).Hr is not (0 or 1));
            if (unsigned > 0) r.Add((1, $"В автозагрузке программ без подписи: {unsigned}", "Открой «Автозагрузку» и отключи то, чего не знаешь"));
            return r.OrderByDescending(x => x.Item1).ToList();
        });

        static System.Windows.Threading.DispatcherTimer _watch;
        static HashSet<string> _known;
        public static Action<string, string> OnNewAutorun;

        /// <summary>Сообщить, когда программа пропишет себя в автозапуск.</summary>
        public static void Watch()
        {
            _watch?.Stop(); _watch = null; _known = null;
            if (!Store.Settings.AvWatchStartup) return;
            _watch = new() { Interval = TimeSpan.FromSeconds(45) };
            bool busy = false;
            async void Look()
            {
                if (busy) return;
                busy = true;
                try
                {
                    var now = await Task.Run(() => Maint.Startup());   // реестр и папки читаем в стороне
                    var known = _known;
                    _known = now.Select(s => s.Name + "|" + s.Command).ToHashSet();
                    if (known != null) foreach (var s in now.Where(s => !known.Contains(s.Name + "|" + s.Command))) OnNewAutorun?.Invoke(s.Name, s.Command);
                }
                catch (Exception e) { Log.Info("startup watch: " + e.Message); }
                finally { busy = false; }
            }
            _watch.Tick += (_, __) => Look();
            _watch.Start();
            Look();
        }
    }

    /// <summary>
    /// До 3.1 в приложении был свой карантин. Файлы, которые в нём остались, можно вернуть или удалить; новых здесь не появится.
    /// </summary>
    public static class OldQuarantine
    {
        public record Item(string Id, string Original, string Reason, DateTime At, long Size);

        static readonly byte[] Key = Encoding.ASCII.GetBytes("N-Island quarantine: not executable");
        internal static string Root = Path.Combine(Store.Dir, "av");
        static string Dir => Path.Combine(Root, "quarantine");
        static string Body(string id) => Path.Combine(Dir, id + ".q");
        static string Card(string id) => Path.Combine(Dir, id + ".json");

        public static List<Item> All()
        {
            var res = new List<Item>();
            if (!Directory.Exists(Dir)) return res;
            void Read(string f, bool many)
            {
                try
                {
                    var text = File.ReadAllText(f);
                    res.AddRange((many ? JsonSerializer.Deserialize<List<Item>>(text) : new() { JsonSerializer.Deserialize<Item>(text) }).Where(x => x?.Id is { Length: > 0 } id && id.All(char.IsLetterOrDigit) && File.Exists(Body(id)) && res.All(y => y.Id != id)));
                }
                catch (Exception e) { Log.Info("old quarantine: " + e.Message); }
            }
            foreach (var f in Directory.EnumerateFiles(Dir, "*.json").Where(f => Path.GetFileName(f) != "index.json").ToList()) Read(f, false);
            if (File.Exists(Path.Combine(Dir, "index.json"))) Read(Path.Combine(Dir, "index.json"), true);
            return res.OrderByDescending(x => x.At).ToList();
        }

        /// <summary>Вернуть файл на место; если там уже лежит другой — рядом. null — получилось.</summary>
        public static string Restore(string id)
        {
            if (All().FirstOrDefault(x => x.Id == id) is not { } it) return "Нет такой записи";
            try
            {
                var target = it.Original;
                for (int n = 1; File.Exists(target); n++) target = Path.Combine(Path.GetDirectoryName(it.Original), Path.GetFileNameWithoutExtension(it.Original) + $" ({n})" + Path.GetExtension(it.Original));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var from = File.OpenRead(Body(id)))
                using (var to = new FileStream(target, FileMode.CreateNew))
                {
                    var buf = new byte[Key.Length * 4096];
                    for (int n; (n = from.ReadAtLeast(buf, buf.Length, false)) > 0;) { for (int i = 0; i < n; i++) buf[i] ^= Key[i % Key.Length]; to.Write(buf, 0, n); }
                }
                Delete(id);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return e.Message; }
        }

        public static void Delete(string id) { foreach (var f in new[] { Body(id), Card(id) }) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("old quarantine: " + e.Message); } }

        /// <summary>База хешей и список проверенных файлов больше не нужны — освобождаем место.</summary>
        public static void Tidy()
        {
            try
            {
                if (!Directory.Exists(Root)) return;
                foreach (var f in Directory.EnumerateFiles(Root).ToList()) File.Delete(f);
                if (All().Count == 0 && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("old av data: " + e.Message); }
        }
    }
}
