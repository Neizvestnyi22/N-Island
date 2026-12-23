using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  2.6: автоматика из чата.
    //    /macro кино = /vol 30; /brightness 40; /dnd    — цепочка команд под своим именем, запуск: /кино
    //    /every будни 08:00 /weather · /every 30m /status — повторение
    //    /when battery < 20 /saver · /when app steam open /dnd — по событию на ПК
    //    /rules — всё это списком: включить, запустить, удалить
    //  Правила живут в настройках и переживают перезапуск; команды /in и /at теперь тоже.
    //  Каждая команда проходит те же разрешения, что и набранная руками.
    // =====================================================================
    public partial class TelegramHub
    {
        internal sealed class Rule
        {
            public string Id { get; set; }
            /// <summary>every — по часам, when — по событию.</summary>
            public string Kind { get; set; }
            public string Time { get; set; }             // "08:00"
            public int Days { get; set; } = 127;          // бит 0 — понедельник
            public int Minutes { get; set; }              // каждые N минут
            public string Cond { get; set; }              // battery, cpu, ram, idle, power, app, music, net, lock
            public string Op { get; set; }                // < > on off
            public string Val { get; set; }
            public string Line { get; set; }
            public bool On { get; set; } = true;
            public DateTime Last { get; set; }
            [JsonIgnore] public bool? Was;                // чтобы срабатывать на изменение, а не каждые 10 секунд
            [JsonIgnore] public int Hits;
        }

        static readonly object _autoGate = new();
        List<Rule> _rules;
        Dictionary<string, string> _macros;
        static readonly AsyncLocal<int> _macroDepth = new();

        List<Rule> Rules { get { LoadAuto(); return _rules; } }
        Dictionary<string, string> Macros { get { LoadAuto(); return _macros; } }

        void LoadAuto()
        {
            lock (_autoGate)
            {
                if (_rules != null) return;
                _rules = new(); _macros = new(StringComparer.OrdinalIgnoreCase);
                if (TestSink != null) return;   // самопроверка не видит правил хозяина
                try { if (St("rules") is { Length: > 2 } r) _rules = JsonSerializer.Deserialize<List<Rule>>(r) ?? new(); } catch (Exception e) { Log.Info("telegram rules: " + e.Message); }
                try { if (St("macros") is { Length: > 2 } m) foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, string>>(m) ?? new()) _macros[kv.Key] = kv.Value; } catch (Exception e) { Log.Info("telegram macros: " + e.Message); }
            }
        }

        void SaveAuto()
        {
            if (TestSink != null) return;
            string r, m;
            lock (_autoGate) { r = JsonSerializer.Serialize(_rules); m = JsonSerializer.Serialize(_macros); }
            OnUi(() => { SetSt("rules", r); SetSt("macros", m); });
        }

        // ------------------------------------------------------------------
        //  Разбор
        // ------------------------------------------------------------------

        static readonly string[] DayKeys = { "пн", "вт", "ср", "чт", "пт", "сб", "вс" };
        static readonly string[] DayKeysEn = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };

        static int ParseDays(string s)
        {
            s = s.ToLowerInvariant().Trim();
            if (s is "" or "day" or "daily" or "день" or "ежедневно" or "щодня") return 127;
            if (s is "weekdays" or "workdays" or "будни" or "будні") return 31;
            if (s is "weekend" or "weekends" or "выходные" or "вихідні") return 96;
            int mask = 0;
            foreach (var p in s.Split(new[] { ',', '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = Array.FindIndex(DayKeys, d => p.Trim().StartsWith(d)), e = Array.FindIndex(DayKeysEn, d => p.Trim().StartsWith(d));
                if (i < 0) i = e;
                if (i < 0) return 0;
                mask |= 1 << i;
            }
            return mask;
        }

        static string DaysText(int mask) => mask switch
        {
            127 => "каждый день", 31 => "по будням", 96 => "по выходным",
            _ => string.Join(", ", DayKeys.Where((_, i) => (mask >> i & 1) == 1)),
        };

        internal static (Rule Rule, string Error) ParseEvery(string arg)
        {
            const string help = "Примеры:\n• /every 08:00 /weather\n• /every будни 09:00 /status\n• /every пн,пт 18:30 /backup\n• /every 30m /status";
            var iv = Regex.Match(arg, @"^(\d{1,4})\s*(m|min|мин|м|хв|h|ч|час|г|год)\s+(.+)$", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (iv.Success)
            {
                int n = int.Parse(iv.Groups[1].Value);
                if (iv.Groups[2].Value.ToLowerInvariant() is "h" or "ч" or "час" or "г" or "год") n *= 60;
                return n is < 5 or > 10080 ? (null, "Не чаще раза в 5 минут и не реже раза в неделю") : (new Rule { Kind = "every", Minutes = n, Line = iv.Groups[3].Value.Trim(), Last = DateTime.Now }, null);
            }
            var t = Regex.Match(arg, @"^(?:([^\d\s]\S*)\s+)?(\d{1,2})[:.](\d{2})\s+(.+)$", RegexOptions.Singleline);
            if (!t.Success) return (null, help);
            int days = ParseDays(t.Groups[1].Value), h = int.Parse(t.Groups[2].Value), mi = int.Parse(t.Groups[3].Value);
            if (days == 0) return (null, "Не понял дни. Можно: будни, выходные, пн,ср,пт, день");
            if (h > 23 || mi > 59) return (null, "Нет такого времени");
            return (new Rule { Kind = "every", Days = days, Time = $"{h:00}:{mi:00}", Line = t.Groups[4].Value.Trim(), Last = DateTime.Now }, null);
        }

        internal static (Rule Rule, string Error) ParseWhen(string arg)
        {
            const string help = "Примеры:\n• /when battery < 20 /saver\n• /when cpu > 90 /top\n• /when ram > 85 /ram\n• /when idle > 15 /lock\n• /when power off /brightness 40\n• /when app steam open /dnd\n• /when music stop /next\n• /when net on /ip";
            var num = Regex.Match(arg, @"^(battery|bat|батарея|cpu|цп|процессор|ram|память|idle|простой)\s*(<|>|&lt;|&gt;)\s*(\d{1,4})%?\s+(.+)$", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (num.Success)
            {
                var c = num.Groups[1].Value.ToLowerInvariant() switch { "bat" or "батарея" or "battery" => "battery", "cpu" or "цп" or "процессор" => "cpu", "ram" or "память" => "ram", _ => "idle" };
                return (new Rule { Kind = "when", Cond = c, Op = num.Groups[2].Value is "<" or "&lt;" ? "<" : ">", Val = num.Groups[3].Value, Line = num.Groups[4].Value.Trim() }, null);
            }
            var app = Regex.Match(arg, @"^(?:app|программа|процесс)\s+(\S+)\s+(open|start|on|открыта|запуск|close|stop|off|закрыта|выход)\s+(.+)$", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (app.Success)
            {
                bool on = app.Groups[2].Value.ToLowerInvariant() is "open" or "start" or "on" or "открыта" or "запуск";
                var name = app.Groups[1].Value; if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                return (new Rule { Kind = "when", Cond = "app", Val = name, Op = on ? "on" : "off", Line = app.Groups[3].Value.Trim() }, null);
            }
            var sw = Regex.Match(arg, @"^(power|charging|зарядка|питание|music|музыка|net|интернет|сеть)\s+(on|off|play|stop|вкл|выкл|есть|нет)\s+(.+)$", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (sw.Success)
            {
                var c = sw.Groups[1].Value.ToLowerInvariant() switch { "music" or "музыка" => "music", "net" or "интернет" or "сеть" => "net", _ => "power" };
                bool on = sw.Groups[2].Value.ToLowerInvariant() is "on" or "play" or "вкл" or "есть";
                return (new Rule { Kind = "when", Cond = c, Op = on ? "on" : "off", Line = sw.Groups[3].Value.Trim() }, null);
            }
            return (null, help);
        }

        /// <summary>Пора ли выполнить правило по часам: время наступило после последнего запуска, но не больше 15 минут назад
        /// (ПК спал в 08:00 и проснулся в 12:00 — утреннюю команду не догоняем).</summary>
        internal static bool Due(Rule r, DateTime now)
        {
            if (!r.On || r.Kind != "every") return false;
            if (r.Minutes > 0) return (now - r.Last).TotalMinutes >= r.Minutes;
            if (!TimeSpan.TryParseExact(r.Time, @"hh\:mm", CultureInfo.InvariantCulture, out var t)) return false;
            var at = now.Date + t;
            return (r.Days >> (((int)now.DayOfWeek + 6) % 7) & 1) == 1 && now >= at && (now - at).TotalMinutes < 15 && r.Last < at;
        }

        internal static DateTime NextRun(Rule r, DateTime now)
        {
            if (r.Minutes > 0) return r.Last.AddMinutes(r.Minutes) is var n && n > now ? n : now;
            if (!TimeSpan.TryParseExact(r.Time, @"hh\:mm", CultureInfo.InvariantCulture, out var t)) return DateTime.MaxValue;
            for (int d = 0; d < 8; d++)
            {
                var at = now.Date.AddDays(d) + t;
                if (at > now && (r.Days >> (((int)at.DayOfWeek + 6) % 7) & 1) == 1) return at;
            }
            return DateTime.MaxValue;
        }

        static bool? CondNow(Rule r)
        {
            var s = SystemService.I;
            bool Num(double v) => double.TryParse(r.Val, NumberStyles.Any, CultureInfo.InvariantCulture, out var x) && (r.Op == "<" ? v < x : v > x);
            switch (r.Cond)
            {
                case "battery": return s.HasBattery ? Num(s.BatteryPercent) && (r.Op == ">" || !s.Charging) : null;
                case "cpu": return Num(s.CpuPercent());
                case "ram": return Num(s.RamPercent());
                case "idle": return Num(IdleMinutes());
                case "power": return s.HasBattery ? s.Charging == (r.Op == "on") : null;
                case "music": return MediaService.I.IsPlaying == (r.Op == "on");
                case "net": return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable() == (r.Op == "on");
                case "app":
                {
                    var ps = Process.GetProcessesByName(r.Val);
                    foreach (var p in ps) p.Dispose();
                    return ps.Length > 0 == (r.Op == "on");
                }
            }
            return null;
        }

        static double IdleMinutes()
        {
            var li = new LASTINPUTINFO(); li.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(li);
            return GetLastInputInfo(ref li) ? unchecked((uint)Environment.TickCount - li.dwTime) / 60000.0 : 0;
        }

        static string RuleText(Rule r) => r.Kind == "every"
            ? r.Minutes > 0 ? (r.Minutes % 60 == 0 ? $"каждые {r.Minutes / 60} ч" : $"каждые {r.Minutes} мин") : $"{DaysText(r.Days)} в {r.Time}"
            : r.Cond switch
            {
                "battery" => $"заряд {r.Op} {r.Val}%", "cpu" => $"процессор {r.Op} {r.Val}%", "ram" => $"память {r.Op} {r.Val}%", "idle" => $"ПК без дела {r.Op} {r.Val} мин",
                "power" => r.Op == "on" ? "подключили зарядку" : "отключили зарядку", "music" => r.Op == "on" ? "заиграла музыка" : "музыка остановилась",
                "net" => r.Op == "on" ? "появилась сеть" : "пропала сеть", "app" => r.Op == "on" ? $"запустили {r.Val}" : $"закрыли {r.Val}", _ => r.Cond,
            };

        // ------------------------------------------------------------------
        //  Исполнение
        // ------------------------------------------------------------------

        static List<(string Cmd, string Arg)> Steps(string line) =>
            line.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x =>
            {
                x = x.TrimStart('/');
                int sp = x.IndexOf(' ');
                return ((sp > 0 ? x[..sp] : x).ToLowerInvariant(), sp > 0 ? x[(sp + 1)..].Trim() : "");
            }).Where(x => x.Item1 != "").ToList();

        /// <summary>Цепочка команд по очереди: «/vol 30; /wait 5; /lock». Возвращает ответы одним текстом.</summary>
        async Task<string> RunLine(string line)
        {
            if (_macroDepth.Value >= 3) return "⚠️ Макросы вызывают друг друга по кругу";
            _macroDepth.Value++;
            var sb = new StringBuilder();
            foreach (var (cmd, arg) in Steps(line).Take(20))
            {
                if (cmd is "every" or "when" or "macro" or "in" or "at") { sb.Append("\n• /").Append(H(cmd)).Append(" — внутри цепочки не выполняется"); continue; }
                if (cmd is "wait" or "пауза") { await Task.Delay(TimeSpan.FromSeconds(double.TryParse(arg.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 0, 120) : 1)); continue; }
                string res;
                try { res = (await Command(cmd, arg))?.Html; } catch (Exception e) { res = "⚠️ " + H(Cut(e.Message, 200)); }
                if (res == null) continue;   // команда ответила сама: снимок, файл, карточка
                // длинный ответ — целиком, короткий — строкой списка
                sb.Append(res.Contains('\n') || res.Contains('\u0002') ? "\n\n" + res + "\n" : "\n• " + res);
            }
            return sb.ToString().Trim('\n');
        }

        CancellationTokenSource _autoCts;

        void StartAuto(CancellationToken outer)
        {
            _autoCts?.Cancel();
            var cts = _autoCts = CancellationTokenSource.CreateLinkedTokenSource(outer);
            RestoreJobs();
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try { await Task.Delay(10_000, cts.Token); } catch { return; }
                    try { SampleHour(); } catch { }
                    if (!Enabled || !Ready) continue;
                    List<Rule> due;
                    lock (_autoGate) due = Rules.Where(r => r.On).ToList();
                    foreach (var r in due)
                    {
                        try
                        {
                            bool fire = false;
                            if (r.Kind == "every") fire = Due(r, DateTime.Now);
                            else if (CondNow(r) is bool b)
                            {
                                // нагрузка скачет: нужно, чтобы условие держалось полминуты
                                if (b) r.Hits++; else r.Hits = 0;
                                bool now = r.Cond is "cpu" or "ram" ? r.Hits >= 3 : b;
                                fire = now && r.Was == false && (DateTime.Now - r.Last).TotalMinutes >= 2;
                                if (r.Was == null && !now || now || !b) r.Was = now;
                            }
                            if (!fire) continue;
                            r.Last = DateTime.Now;
                            SaveAuto();
                            _ = Task.Run(() => Fire(r));
                        }
                        catch (Exception e) { Log.Info("telegram rule: " + e.Message); }
                    }
                }
            });
        }

        async Task Fire(Rule r)
        {
            try
            {
                Toast("Автоматика из Telegram", RuleText(r) + " → " + Cut(r.Line, 40));
                var res = await RunLine(r.Line);
                await Message($"⚡ <b>{H(Fmt.Cap(T(RuleText(r))))}</b>\n<code>{H(Cut(r.Line, 120))}</code>" + (res == "" ? "" : "\n\n" + res), K(Row(B("⚡ Автоматика", "nav:auto"))), silent: r.Kind == "every");
            }
            catch (Exception e) { Log.Info("telegram rule run: " + e.Message); }
        }

        // ---- /in и /at переживают перезапуск ----

        void SaveJobs()
        {
            if (TestSink != null) return;
            string s;
            lock (Jobs) s = JsonSerializer.Serialize(Jobs.Select(j => new[] { j.At.ToString("o", CultureInfo.InvariantCulture), j.Cmd, j.Arg ?? "" }));
            OnUi(() => SetSt("jobs", s));
        }

        static int _jobsRestored;

        void RestoreJobs()
        {
            if (TestSink != null || Interlocked.Exchange(ref _jobsRestored, 1) == 1) return;
            try
            {
                if (St("jobs") is not { Length: > 2 } s) return;
                var missed = new List<string>();
                foreach (var j in JsonSerializer.Deserialize<List<string[]>>(s) ?? new())
                {
                    if (j.Length < 3 || !DateTime.TryParse(j[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)) continue;
                    if (at < DateTime.Now) { missed.Add($"{at:HH:mm} /{j[1]} {Cut(j[2], 40)}"); continue; }
                    AddJob(j[1], j[2], at);
                }
                SaveJobs();
                // просроченное не выполняем молча: «выключить ПК в 23:00» утром уже не нужно
                if (missed.Count > 0) _ = Message("⏰ <b>Пропущено, пока ПК был выключен</b>\n" + string.Join("\n", missed.Select(x => "• " + H(x))), silent: true);
            }
            catch (Exception e) { Log.Info("telegram jobs: " + e.Message); }
        }

        // ------------------------------------------------------------------
        //  Команды и экраны
        // ------------------------------------------------------------------

        (string, object) AutoMenu()
        {
            List<Rule> rules; List<KeyValuePair<string, string>> macros; int jobs;
            lock (_autoGate) { rules = Rules.ToList(); macros = Macros.ToList(); }
            lock (Jobs) jobs = Jobs.Count;
            var sb = new StringBuilder("⚡ <b>Автоматика</b>\n");
            var rows = new List<object[]>();
            if (rules.Count == 0 && macros.Count == 0) sb.Append("ПК сам выполнит команды — по времени, по событию или одной кнопкой.\n");
            if (rules.Count > 0)
            {
                sb.Append('\n').Append(Tbl(new[] { "", "Когда", "Что" }, rules.Select(r => new[] { r.On ? "🟢" : "⚪️", Fmt.Cap(T(RuleText(r))) + (r.On && r.Kind == "every" && NextRun(r, DateTime.Now) is var n && n < DateTime.MaxValue ? $" · {n:dd.MM HH:mm}" : ""), Cut(r.Line, 60) }))).Append('\n');
                rows.AddRange(Grid(rules.Take(12).Select(r => B((r.On ? "🟢 " : "⚪️ ") + Cut(r.Line, 22), "pc2:rule:" + r.Id)), 2));
            }
            if (macros.Count > 0)
            {
                sb.Append("\n🎬 <b>Мои цепочки</b>\n").Append(string.Join("\n", macros.Select(m => $"<b>{H(m.Key)}</b>: <code>{H(Cut(m.Value, 90))}</code>"))).Append('\n');
                rows.AddRange(Grid(macros.Take(12).Select(m => (object)new { text = "▶️ " + Cut(m.Key, 22), callback_data = "pc2:run:" + Put(m.Key), style = "success" }), 3));
            }
            sb.Append("\n<blockquote expandable>" + T("Повторять по времени") + "\n/every 08:00 /weather\n/every будни 09:00 /status\n/every 30m /status\n\n" + T("По событию") +
                      "\n/when battery &lt; 20 /saver\n/when app steam open /dnd\n/when idle &gt; 15 /lock\n\n" + T("Цепочка под своим именем") + "\n/macro кино = /vol 30; /brightness 40; /dnd\n" + T("Запуск") + ": /кино\n\n" + T("Один раз") + "\n/in 10m /lock · /at 23:30 /sleep</blockquote>");
            rows.Add(Row(B("🎬 Сценарии", "nav:scenes"), B("🗓 По расписанию" + (jobs > 0 ? $" · {jobs}" : ""), "nav:jobs"), B("⭐ Мои кнопки", "nav:my")));
            rows.Add(Row(B("🔄", "nav:auto"), B("⬅️ Назад", "nav:main")));
            return (sb.ToString(), K(rows.ToArray()));
        }

        (string, object) RuleMenu(Rule r) =>
            ($"{(r.On ? "🟢" : "⚪️")} <b>{H(Fmt.Cap(T(RuleText(r))))}</b>\n" +
             $"Команда: <code>{H(r.Line)}</code>\nСостояние: {(r.On ? "включено" : "выключено")}" +
             (r.Last > DateTime.MinValue && r.Kind == "when" ? $"\nСработало: {r.Last:dd.MM HH:mm}" : "") +
             (r.On && r.Kind == "every" ? $"\nСледующий запуск: {NextRun(r, DateTime.Now):dd.MM HH:mm}" : ""),
             K(Row(B(r.On ? "⏸ Выключить" : "▶️ Включить", "pc2:rtog:" + r.Id), B("⚡ Выполнить сейчас", "pc2:rrun:" + r.Id)), Row(new { text = T("🗑 Удалить"), callback_data = "pc2:rdel:" + r.Id, style = "danger" }, B("⬅️ Назад", "nav:auto"))));

        (string, object) AddRule((Rule Rule, string Error) p)
        {
            if (p.Rule == null) return (H(p.Error), null);
            if (Steps(p.Rule.Line).Count == 0) return ("Что выполнить? Добавь команду в конец", null);
            lock (_autoGate)
            {
                if (Rules.Count >= 40) return ("Уже 40 правил — удали лишние: /rules", null);
                p.Rule.Id = Guid.NewGuid().ToString("N")[..6];
                Rules.Add(p.Rule);
            }
            SaveAuto();
            return RuleMenu(p.Rule);
        }

        (string, object) MacroCommand(string arg)
        {
            var m = Regex.Match(arg, @"^([\p{L}\p{N}_\- ]{1,24}?)\s*[=:]\s*(.+)$", RegexOptions.Singleline);
            if (m.Success)
            {
                var name = m.Groups[1].Value.Trim().TrimStart('/').ToLowerInvariant().Replace(' ', '_');
                var steps = Steps(m.Groups[2].Value);
                if (steps.Count is 0 or > 20) return ("В цепочке от 1 до 20 команд через «;»", null);
                if (Commands.Any(c => c.Cmd == name)) return ($"/{H(name)} — это уже команда бота, выбери другое имя", null);
                lock (_autoGate) { if (Macros.Count >= 40 && !Macros.ContainsKey(name)) return ("Уже 40 цепочек — удали лишние", null); Macros[name] = m.Groups[2].Value.Trim(); }
                SaveAuto();
                return MacroMenu(name);
            }
            var del = Regex.Match(arg, @"^(?:del|delete|удалить)\s+(.+)$", RegexOptions.IgnoreCase);
            if (del.Success) { bool ok; lock (_autoGate) ok = Macros.Remove(del.Groups[1].Value.Trim()); SaveAuto(); return (ok ? "🗑 Цепочка удалена" : "Такой цепочки нет", null); }
            var key = arg.Trim().TrimStart('/');
            lock (_autoGate) if (key != "" && Macros.ContainsKey(key)) return MacroMenu(key);
            return AutoMenu();
        }

        (string, object) MacroMenu(string name)
        {
            string line; lock (_autoGate) line = Macros.GetValueOrDefault(name);
            if (line == null) return AutoMenu();
            var st = Steps(line);
            return ($"🎬 <b>{H(name)}</b>\n" + string.Join("\n", st.Select((s, i) => $"{i + 1}. /{H(s.Cmd)} {H(s.Arg)}")) + $"\n\n💡 {T("Запуск")}: /{H(name)} · {T("можно и в")} /every, /when, /my",
                K(Row(new { text = T("▶️ Запустить"), callback_data = "pc2:run:" + Put(name), style = "success" }, B("⭐ В «Моё»", "pc2:fav:" + Put("/" + name))),
                  Row(new { text = T("🗑 Удалить"), callback_data = "pc2:mdel:" + Put(name), style = "danger" }, B("⬅️ Назад", "nav:auto"))));
        }

        /// <summary>Кнопки экранов автоматики. null — не наша кнопка.</summary>
        async Task<string> AutoTap(string op, string arg, long msgId)
        {
            Rule R() { lock (_autoGate) return Rules.FirstOrDefault(x => x.Id == arg); }
            async Task Show((string, object) v) => await Edit(msgId, v.Item1, v.Item2);
            switch (op)
            {
                case "rule": { var r = R(); if (r == null) return Stale; await Show(RuleMenu(r)); return ""; }
                case "rtog": { var r = R(); if (r == null) return Stale; r.On = !r.On; r.Was = null; r.Hits = 0; if (r.On && r.Minutes > 0) r.Last = DateTime.Now; SaveAuto(); await Show(RuleMenu(r)); return r.On ? "Включено" : "Выключено"; }
                case "rrun": { var r = R(); if (r == null) return Stale; _ = Task.Run(() => Fire(r)); return "⚡ Выполняю"; }
                case "rdel": { lock (_autoGate) Rules.RemoveAll(x => x.Id == arg); SaveAuto(); await Show(AutoMenu()); return "Удалено"; }
                case "run":
                {
                    if (Get(arg) is not { } name) return Stale;
                    string line; lock (_autoGate) line = Macros.GetValueOrDefault(name);
                    if (line == null) return Stale;
                    _ = Task.Run(async () => { try { await RunMacro(name, line); } catch (Exception e) { Log.Info("telegram macro: " + e.Message); } });
                    return "▶️ " + name;
                }
                case "mdel": { if (Get(arg) is not { } name) return Stale; lock (_autoGate) Macros.Remove(name); SaveAuto(); await Show(AutoMenu()); return "Удалено"; }
            }
            return null;
        }

        async Task RunMacro(string name, string line)
        {
            var res = await RunLine(line);
            await Message($"🎬 <b>{H(name)}</b>: {T("выполнено")}" + (res == "" ? "" : "\n" + res), K(Row(B("🔁 Ещё раз", "pc2:run:" + Put(name)), B("⚡ Автоматика", "nav:auto"))));
        }

        // самопроверка
        internal static Func<string, (Rule, string)> TestEvery = ParseEvery, TestWhen = ParseWhen;
        internal static List<(string Cmd, string Arg)> TestSteps(string s) => Steps(s);
    }
}
