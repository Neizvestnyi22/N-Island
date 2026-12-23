using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Программа целиком: все её процессы вместе. Cpu — процент всего процессора, Disk — байт в секунду.</summary>
    public record AppLoad(string Name, string Title, string Path, int Count, double Cpu, long Memory, long Disk, int Threads, int[] Pids)
    {
        /// <summary>Без неё Windows не работает: закрывать и блокировать не предлагаем.</summary>
        public bool Vital => Procs.IsVital(Name) || Pids.Contains(Environment.ProcessId);
    }

    /// <summary>
    /// Кто чем занят. Данные приходят из ядра одним запросом к Windows (native/src/procs.rs), нагрузка — разница между двумя замерами.
    /// </summary>
    public static class Procs
    {
        record struct Raw(int Pid, long Cpu, long Memory, int Threads, long Io, long Start, string Name);

        static List<Raw> Read()
        {
            var list = new List<Raw>(256);
            var text = Rust.Procs(0);
            if (text != null)
            {
                foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split('\t', 9);
                    if (p.Length == 9 && int.TryParse(p[0], out int pid) && long.TryParse(p[2], out long cpu) && long.TryParse(p[3], out long mem))
                        list.Add(new Raw(pid, cpu, mem, int.Parse(p[4]), long.Parse(p[5]), long.Parse(p[6]), p[8].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[8][..^4] : p[8]));
                }
                return list;
            }
            foreach (var p in Process.GetProcesses())
                using (p)
                    try
                    {
                        long cpu = 0, start = 0;
                        try { cpu = p.TotalProcessorTime.Ticks; start = p.StartTime.Ticks; } catch { }
                        if (p.Id != 0) list.Add(new Raw(p.Id, cpu, p.PrivateMemorySize64, p.Threads.Count, 0, start, p.ProcessName));
                    }
                    catch { }
            return list;
        }

        /// <summary>Замер: помнит прошлый раз и считает нагрузку за время между ними. У каждой страницы свой.</summary>
        public sealed class Meter
        {
            readonly Dictionary<int, Raw> _last = new();
            long _at;

            public List<AppLoad> Next()
            {
                var now = Read();
                long at = Stopwatch.GetTimestamp();
                double sec = _at == 0 ? 0 : (at - _at) / (double)Stopwatch.Frequency;
                _at = at;
                var res = new List<AppLoad>();
                foreach (var g in now.Where(p => p.Name is not ("System" or "Idle" or "Registry" or "Memory Compression" or "Secure System" or "")).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    long cpu = 0, io = 0;
                    foreach (var p in g)
                        // тот же номер мог достаться уже другому процессу — сверяем время запуска
                        if (sec > 0 && _last.TryGetValue(p.Pid, out var old) && old.Start == p.Start) { cpu += Math.Max(0, p.Cpu - old.Cpu); io += Math.Max(0, p.Io - old.Io); }
                    var (path, title) = About(g.Key, g.First().Pid);
                    res.Add(new AppLoad(g.Key, title, path, g.Count(), sec > 0 ? Math.Min(100, cpu / 1e7 / sec / Environment.ProcessorCount * 100) : 0,
                        g.Sum(p => p.Memory), sec > 0 ? (long)(io / sec) : 0, g.Sum(p => p.Threads), g.Select(p => p.Pid).ToArray()));
                }
                _last.Clear();
                foreach (var p in now) _last[p.Pid] = p;
                return res;
            }
        }

        /// <summary>Один замер с короткой паузой — когда нужна нагрузка прямо сейчас.</summary>
        public static async Task<List<AppLoad>> Once(int ms = 700)
        {
            var m = new Meter();
            await Task.Run(m.Next);
            await Task.Delay(ms);
            return await Task.Run(m.Next);
        }

        // ------------------------------------------------------------------
        //  Что это за программа
        // ------------------------------------------------------------------

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);

        /// <summary>Путь к программе. Прав нужно меньше, чем для MainModule, поэтому видны и программы от администратора.</summary>
        public static string PathOf(int pid)
        {
            var h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        static readonly ConcurrentDictionary<string, (string Path, string Title)> _about = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Свои у Windows имена, по которым ничего не понять. Описание из файла здесь не помогает: путь к ним закрыт.</summary>
        static readonly Dictionary<string, string> Plain = new(StringComparer.OrdinalIgnoreCase)
        {
            ["svchost"] = "Службы Windows", ["MsMpEng"] = "Защитник Windows", ["MpCmdRun"] = "Защитник Windows: проверка", ["NisSrv"] = "Защитник Windows: сеть", ["MpDefenderCoreService"] = "Защитник Windows: ядро",
            ["dwm"] = "Окна и анимации Windows", ["lsass"] = "Вход и пароли Windows", ["services"] = "Диспетчер служб", ["csrss"] = "Основа Windows", ["WmiPrvSE"] = "Сведения о системе (WMI)",
            ["SearchIndexer"] = "Поиск Windows", ["TiWorker"] = "Обновление Windows", ["TrustedInstaller"] = "Обновление Windows: установщик", ["audiodg"] = "Звук Windows", ["spoolsv"] = "Печать", ["vmmemWSL"] = "Linux (WSL)",
            ["winlogon"] = "Экран входа", ["fontdrvhost"] = "Шрифты Windows", ["WUDFHost"] = "Драйверы устройств", ["wininit"] = "Запуск Windows", ["smss"] = "Сеансы Windows",
        };

        static (string Path, string Title) About(string name, int pid)
        {
            if (Plain.TryGetValue(name, out var plain)) return (null, I18n.T(plain));
            if (_about.TryGetValue(name, out var a)) return a;
            var path = PathOf(pid);
            string title = null;
            try { if (path != null) title = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { }
            a = (path, string.IsNullOrWhiteSpace(title) || title.Length > 60 ? name : title);
            if (_about.Count > 600) _about.Clear();
            return path == null ? a : _about[name] = a;
        }

        // ------------------------------------------------------------------
        //  Закрыть
        // ------------------------------------------------------------------

        static readonly HashSet<string> Core_ = new(StringComparer.OrdinalIgnoreCase)
        {
            "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "smss", "svchost", "dwm", "fontdrvhost", "System", "Registry", "Memory Compression", "Secure System",
            "sihost", "ctfmon", "conhost", "audiodg", "spoolsv", "MsMpEng", "NisSrv", "SecurityHealthService", "WUDFHost", "dllhost", "taskhostw", "RuntimeBroker", "vmmem", "vmmemWSL", "TrustedInstaller", "TiWorker",
            "WmiPrvSE", "MpCmdRun", "MpDefenderCoreService", "SgrmBroker", "LsaIso", "winlogon", "SearchIndexer", "ShellExperienceHost", "StartMenuExperienceHost",
        };
        public static bool IsVital(string name) => Core_.Contains(name);

        /// <summary>Сначала просим закрыться, как крестиком: программа успеет сохранить своё. Не ответила за три секунды — завершаем.</summary>
        public static async Task<int> Close(string name)
        {
            if (IsVital(name) || SelfTest.Dry) return 0;
            var list = Process.GetProcessesByName(name).Where(p => p.Id != Environment.ProcessId).ToList();
            int n = 0;
            try
            {
                bool asked = false;
                foreach (var p in list) try { asked |= p.CloseMainWindow(); } catch { }
                for (int i = 0; asked && i < 15 && list.Any(Alive); i++) await Task.Delay(200);
                foreach (var p in list) try { if (Alive(p)) p.Kill(); n++; } catch { }
                return n;
            }
            finally { foreach (var p in list) p.Dispose(); }

            static bool Alive(Process p) { try { return !p.HasExited; } catch { return true; } }
        }

        // ------------------------------------------------------------------
        //  Кто в интернете
        // ------------------------------------------------------------------

        public record Online(string Name, string Title, string Path, int Links, string[] Hosts, bool Vital);

        public static List<Online> Links()
        {
            var text = Rust.Procs(1);
            if (text == null) return new();
            var names = Read().ToDictionary(p => p.Pid, p => p.Name);
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t'))
                .Where(p => p.Length == 3 && int.TryParse(p[0], out _))
                .Select(p => (Pid: int.Parse(p[0]), Host: p[1], Name: names.GetValueOrDefault(int.Parse(p[0]))))
                .Where(x => !string.IsNullOrEmpty(x.Name))
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => { var (path, title) = About(g.Key, g.First().Pid); return new Online(g.Key, title, path, g.Count(), g.Select(x => x.Host).Distinct().ToArray(), IsVital(g.Key) || g.Any(x => x.Pid == Environment.ProcessId)); })
                .OrderByDescending(o => o.Links).ToList();
        }

        static readonly ConcurrentDictionary<string, string> _hosts = new();
        /// <summary>Имя сервера по адресу. Спрашиваем DNS один раз и не дольше секунды; своя сеть — так и пишем.</summary>
        public static async Task<string> HostName(string ip)
        {
            if (_hosts.TryGetValue(ip, out var h)) return h;
            string name = ip;
            try
            {
                var a = IPAddress.Parse(ip);
                var entry = await Dns.GetHostEntryAsync(a).WaitAsync(TimeSpan.FromSeconds(1.2));
                if (!string.IsNullOrEmpty(entry.HostName)) name = entry.HostName;
            }
            catch { }
            if (_hosts.Count > 2000) _hosts.Clear();
            return _hosts[ip] = name;
        }

        // ------------------------------------------------------------------
        //  Без интернета: правила брандмауэра Windows
        // ------------------------------------------------------------------

        const string Rule = "N-Island block: ";

        /// <summary>Каким программам закрыли интернет мы сами. Чужие правила не трогаем и не показываем.</summary>
        public static Dictionary<string, string> Blocked()
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules");
                foreach (var v in k?.GetValueNames() ?? Array.Empty<string>())
                {
                    if (k.GetValue(v) is not string s || !s.Contains("|Name=" + Rule, StringComparison.Ordinal)) continue;
                    var parts = s.Split('|');
                    var name = parts.First(p => p.StartsWith("Name=", StringComparison.Ordinal))[(5 + Rule.Length)..];
                    res[name] = parts.FirstOrDefault(p => p.StartsWith("App=", StringComparison.Ordinal))?[4..];
                }
            }
            catch (Exception e) { Log.Info("firewall: " + e.Message); }
            return res;
        }

        /// <summary>Закрыть или вернуть программе интернет. Нужно разрешение администратора. null — получилось.</summary>
        public static async Task<string> Block(string name, string path, bool on)
        {
            // имя и путь попадут в командную строку: ничего, кроме обычных знаков, туда не пускаем
            if (string.IsNullOrEmpty(name) || name.IndexOfAny("\"%&|<>^\r\n".ToCharArray()) >= 0) return "У программы необычное имя";
            if (on && (string.IsNullOrEmpty(path) || path.IndexOfAny("\"%&|<>^\r\n".ToCharArray()) >= 0 || !System.IO.File.Exists(path))) return "Не вижу файл этой программы";
            var lines = new List<string> { $"netsh advfirewall firewall delete rule name=\"{Rule}{name}\" >nul 2>&1" };
            if (on) foreach (var dir in new[] { "out", "in" }) lines.Add($"netsh advfirewall firewall add rule name=\"{Rule}{name}\" dir={dir} action=block program=\"{path}\" enable=yes");
            int code = await Elevated.Script("firewall", lines);
            if (code < 0) return "Не дано разрешение администратора";
            return await Task.Run(() => Blocked().ContainsKey(name)) == on ? null : "Брандмауэр Windows не принял правило";
        }
    }
}
