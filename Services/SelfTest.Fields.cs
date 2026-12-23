using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Поля ввода, вызовы MCP с плохими данными, события и журналы агентов: NIsland.exe --selftest fields &lt;выход&gt;.</summary>
    internal static partial class SelfTest
    {
        static int FieldsTest(string output)
        {
            var c = new Check();
            Values(c);
            Wait(SavedOnClick(c));
            Wait(McpArguments(c));
            AgentFiles(c);
            Task.Run(() => AgentTasks(c)).GetAwaiter().GetResult();
            return c.Save(output);
        }

        /// <summary>Дождаться задачи, не останавливая поток окон: сами инструменты MCP работают через него.</summary>
        static void Wait(Task t)
        {
            var frame = new DispatcherFrame();
            t.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            t.GetAwaiter().GetResult();
        }

        static void Values(Check c)
        {
            void Ok(string what, (string Value, string Error) r, string want) => c.Is(what, r.Error ?? r.Value, want);
            void Bad(string what, (string Value, string Error) r) => c.True(what + " — отказ", r.Error != null && r.Value == null);
            List<(string Time, string Label)> AlarmsOf(string v) { Store.Settings.Alarms = v; return PcWatch.AlarmList(); }
            Ok("цвет без решётки", Fields.Hex("ff6b35"), "#FF6B35");
            Ok("короткий цвет", Fields.Hex(" #F63 "), "#FF6633");
            Bad("цвет словом", Fields.Hex("красный"));
            Bad("пустой цвет", Fields.Hex(""));
            Ok("время точкой", Fields.Time("7.05"), "07:05");
            Ok("только час", Fields.Time("7"), "07:00");
            Ok("время пустое", Fields.Time(null), "");
            Bad("25 часов", Fields.Time("25:00"));
            Bad("99 минут", Fields.Time("7:99"));
            Ok("будильники", Fields.Alarms("7:30|Подъём; 13:00 обед;7:30|Подъём"), "07:30|Подъём;13:00|обед");
            Ok("будильник без имени", Fields.Alarms("6:00"), "06:00|Будильник");
            Bad("будильник 24:10", Fields.Alarms("24:10|x"));
            Ok("программы", Fields.Processes("Chrome.exe; steam ,, steam"), "Chrome, steam");
            Ok("лимиты", Fields.Limits("chrome.exe = 120, steam:60"), "chrome=120;steam=60");
            Bad("лимит без числа", Fields.Limits("chrome=много"));
            Bad("лимит 0", Fields.Limits("chrome=0"));
            Ok("страна", Fields.Country("ua"), "UA");
            Bad("страна словом", Fields.Country("Украина"));
            Ok("порт", Fields.Port(" 7400 "), "7400");
            Bad("порт 80", Fields.Port("80"));
            Bad("порт словом", Fields.Port("x"));
            Ok("лента", Fields.Url("example.com/rss"), "https://example.com/rss");
            Bad("не лента", Fields.Url("просто слова"));
            Bad("файл вместо сайта", Fields.Url("file:///C:/x.txt"));
            Bad("папка", Fields.Folder(@"C:\нет-такой-папки-12345"));
            Ok("папка в кавычках", Fields.Folder("\"C:\\Windows\""), @"C:\Windows");
            foreach (var (text, want) in new[]
            {
                ("ya.ru", "https://ya.ru"), ("https://a.b/c?d=1", "https://a.b/c?d=1"), ("localhost:3000", "http://localhost:3000"), ("192.168.0.1", "http://192.168.0.1"), ("президент.рф", "https://президент.рф"),
                ("node.js", null), ("отчёт.docx", null), ("привет мир", null), ("3.14", null), ("999.1.1.1", null), ("", null), ("javascript:alert(1)", null),
            }) c.Is("адрес «" + text + "»", Fields.Web(text), want);
            c.True("одинаковая минута — два будильника", AlarmsOf("07:30|Один;07:30|Два").Count() == 2);
            c.Is("будильник с плохим временем не звенит", AlarmsOf("25:99|x;7:05").Count(), 1);
        }

        /// <summary>Вписали значение и нажали кнопку, ушли на другую страницу или закрыли окно — оно сохранено.</summary>
        static async Task SavedOnClick(Check c)
        {
            var s = Store.Settings;
            var w = new SettingsWindow(true) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
            w.Show();
            static IEnumerable<DependencyObject> All(DependencyObject o)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var x = VisualTreeHelper.GetChild(o, i); yield return x; foreach (var y in All(x)) yield return y; }
            }
            async Task<TextBox> Type(string page, string now, string text)
            {
                w.Open(page);
                await Task.Delay(500);
                var box = All(w.PageRoot).OfType<TextBox>().FirstOrDefault(b => b.Text == now && !b.IsReadOnly);
                if (box == null) { c.True("поле на странице " + page, false); return null; }
                FocusManager.SetFocusedElement(w, box);
                box.Text = text;
                return box;
            }
            s.DailyReportTime = "21:00";
            if (await Type("track", "21:00", "8.15") is { } a) { w.CommitField(); c.Is("щелчок мимо поля сохраняет", s.DailyReportTime, "08:15"); c.Is("поле показывает сохранённое", a.Text, "08:15"); }
            if (await Type("track", "08:15", "вечером") is { } b1) { w.CommitField(); c.Is("неверное время не сохраняется", s.DailyReportTime, "08:15"); c.Is("поле вернулось к прежнему", b1.Text, "08:15"); }
            if (await Type("track", "08:15", "22:40") != null) { w.Open("overview"); await Task.Delay(200); c.Is("переход на другую страницу сохраняет", s.DailyReportTime, "22:40"); }
            if (await Type("track", "22:40", "23:10") != null) { w.Close(); c.Is("закрытие окна сохраняет", s.DailyReportTime, "23:10"); }
            else w.Close();
        }

        static async Task McpArguments(Check c)
        {
            var s = Store.Settings;
            async Task<(bool Error, string Text)> Call(string tool, string args)
            {
                var r = JsonNode.Parse(await McpServer.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + args + "}}"));
                if (r["error"] != null) return (true, r["error"]["message"].ToString());
                return (r["result"]["isError"]?.GetValue<bool>() == true, r["result"]["content"][0]["text"]?.ToString() ?? "");
            }
            async Task Refuse(string what, string tool, string args) { var r = await Call(tool, args); c.True($"MCP: {what} — отказ («{r.Text}»)", r.Error); }
            s.McpLevel = 2;
            // каждый инструмент с обязательными полями обязан отказать на пустом вызове, а не сделать что-то по умолчанию
            foreach (var t in McpServer.Tools.Where(t => t.Schema["required"].AsArray().Count > 0)) await Refuse(t.Name + " без параметров", t.Name, "{}");
            await Refuse("громкость словом", "set_volume", "{\"percent\":\"громче\"}");
            await Refuse("громкость без всего", "set_volume", "{}");
            await Refuse("неизвестное действие плеера", "media_control", "{\"action\":\"explode\"}");
            await Refuse("время напоминания словами", "reminder_add", "{\"text\":\"x\",\"at\":\"потом\"}");
            await Refuse("прошедшее время", "reminder_add", "{\"text\":\"x\",\"at\":\"2001-01-01 10:00\"}");
            await Refuse("параметры списком", "note_add", "[1]");
            await Refuse("секретная настройка", "settings_set", "{\"name\":\"McpToken\",\"value\":\"x\"}");
            await Refuse("ширина вне границ", "settings_set", "{\"name\":\"ExpandedWidth\",\"value\":\"99999\"}");
            await Refuse("переключатель словом", "settings_set", "{\"name\":\"LiquidGlass\",\"value\":\"может быть\"}");
            await Refuse("несуществующий стиль", "settings_set", "{\"name\":\"VizStyle\",\"value\":\"nope\"}");
            c.Is("MCP: ширина осталась", s.ExpandedWidth, 640);
            var ok = await Call("settings_set", "{\"name\":\"accent\",\"value\":\"ff375f\"}");
            c.Is("MCP: цвет сохранён в едином виде", s.Accent, "#FF375F");
            c.True("MCP: ответ без ошибки", !ok.Error);
            Store.Data.Notes = "первая";
            await Call("note_add", "{\"text\":\"вторая\"}");
            c.Is("MCP: заметка дописана", Store.Data.Notes, "первая\nвторая");
            int before = Store.Data.Events.Count;
            await Call("reminder_add", "{\"text\":\"чай\",\"minutes\":\"15\"}");
            c.Is("MCP: число строкой понято", Store.Data.Events.Count, before + 1);
            Store.Data.Todos.Clear();
            await Call("todo_add", "{\"text\":\"каждый понедельник планёрка\"}");
            await Call("todo_add", "{\"text\":\"купить чай\"}");
            c.Is("MCP: задачи добавлены", Store.Data.Todos.Count, 2);
            var tea = Store.Data.Todos.First(t => t.Text == "купить чай");
            c.True("MCP: задача отмечена", !(await Call("todo_complete", "{\"id\":\"" + tea.Id + "\"}")).Error && tea.Done);
            c.True("MCP: вторая отметка ничего не ломает", !(await Call("todo_complete", "{\"id\":\"" + tea.Id + "\"}")).Error && tea.Done);
            await Refuse("чужой id задачи", "todo_complete", "{\"id\":\"нет-такой\"}");
            c.True("MCP: список задач", (await Call("todos_list", "{}")).Text.Contains("планёрка"));
            foreach (var (body, code) in new[] { ("{", "-32700"), ("null", "-32600"), ("{\"id\":1,\"method\":5}", "-32601"), ("{\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":7}}", "-32602"), ("{\"id\":1,\"method\":\"tools/call\"}", "-32602") })
                c.True("MCP: испорченный запрос " + body + " получает ответ " + code, (await McpServer.Handle(body))?.Contains(code) == true);
            s.McpLevel = 0;
            c.True("MCP: при «только чтение» управлять нельзя", (await Call("note_add", "{\"text\":\"x\"}")).Error);
            c.Is("MCP: заметка не тронута", Store.Data.Notes, "первая\nвторая");
        }

        /// <summary>Задания агенту от начала до конца — на подставном агенте (.cmd, как ставит npm, и настоящий .exe).</summary>
        static async Task AgentTasks(Check c)
        {
            var dir = Path.Combine(Path.GetTempPath(), "nisland-agent-run-" + Guid.NewGuid().ToString("N")[..6], "Мой проект & co");
            Directory.CreateDirectory(dir);
            var folders = Store.Settings.AgentFolders;
            try
            {
                var fake = Path.Combine(dir, "fake.cmd");
                File.WriteAllText(fake, "@echo off\r\nchcp 65001 >nul\r\nsetlocal EnableDelayedExpansion\r\nset \"A=%~2\"\r\necho папка=!CD!\r\necho [%~1]\r\necho [!A!]\r\n", new System.Text.UTF8Encoding(false));
                var kind = new AgentKind("fake", "Fake", "fake", null, "", "-p", "-i");
                var a = new AgentFound(kind, fake, "1");
                const string evil = "почини \"тест\" & echo x>pwned.txt | %PATH% ; calc\nвторая строка";
                var ans = await Agents.Headless(a, dir, evil, TimeSpan.FromSeconds(20));
                c.True("задание: ключ и текст дошли одним словом — " + ans, ans.Contains("[-p]") && ans.Contains("[почини 'тест' & echo x>pwned.txt | ％PATH％ ; calc вторая строка]"));
                c.True("задание: выполняется в папке проекта", ans.Contains("папка=" + dir));
                c.True("задание: команда из текста не выполнилась", !File.Exists(Path.Combine(dir, "pwned.txt")));
                // настоящая программа получает текст слово в слово: findstr ищет его в файле и печатает строку
                File.WriteAllText(Path.Combine(dir, "t.txt"), "50% \"q\" & x\r\n");
                var exe = new AgentFound(kind with { OneShot = "/c:50% \"q\" & x" }, Path.Combine(Environment.SystemDirectory, "findstr.exe"), "1");
                c.Is("задание: программе — без замен", await Agents.Headless(exe, dir, Path.Combine(dir, "t.txt"), TimeSpan.FromSeconds(20)), "50% \"q\" & x");

                File.WriteAllText(fake, "@echo off\r\necho begin\r\nping -n 40 127.0.0.1 >nul\r\necho end\r\n");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using (var stop = new System.Threading.CancellationTokenSource(1500)) ans = await Agents.Headless(a, dir, "долго", TimeSpan.FromMinutes(1), stop.Token);
                c.True($"задание: «Остановить» работает ({clock.ElapsedMilliseconds} мс) — " + ans, clock.ElapsedMilliseconds < 7000 && ans.StartsWith("⏹") && ans.Contains("begin") && !ans.Contains("end"));
                clock.Restart();
                ans = await Agents.Headless(a, dir, "долго", TimeSpan.FromSeconds(1.5));
                c.True($"задание: лимит времени ({clock.ElapsedMilliseconds} мс) — " + ans, clock.ElapsedMilliseconds < 7000 && ans.StartsWith("⏱"));

                File.WriteAllText(fake, "@echo off\r\necho ошибка входа 1>&2\r\nexit /b 3\r\n", new System.Text.UTF8Encoding(false));
                c.True("задание: ошибка агента видна", (await Agents.Headless(a, dir, "x", TimeSpan.FromSeconds(20))).StartsWith("⚠ "));
                c.Is("задание: папки нет", await Agents.Headless(a, @"C:\нет-такой-12345", "x", TimeSpan.FromSeconds(5)), "Выбери папку проекта");
                c.Is("запуск: папки нет", Agents.Launch(a, "", "x"), "Выбери папку проекта");

                // окно терминала: та же строка, только /c вместо /k — чтобы окно закрылось само
                File.WriteAllText(fake, "@echo off\r\nchcp 65001 >nul\r\nsetlocal EnableDelayedExpansion\r\nset \"A=%~2\"\r\necho [%~1]\r\necho [!A!]\r\n", new System.Text.UTF8Encoding(false));
                var p = Agents.Terminal(Agents.Command(a, evil), dir, "Fake", null);
                var run = new System.Diagnostics.ProcessStartInfo(p.FileName, p.Arguments.Replace("/s /k", "/d /s /c")) { WorkingDirectory = p.WorkingDirectory, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                using (var pr = System.Diagnostics.Process.Start(run)) ans = await pr.StandardOutput.ReadToEndAsync();
                c.True("окно агента: ключ и задание — " + ans.Trim(), ans.Contains("[-i]") && ans.Contains("& echo x>pwned.txt | ％PATH％ ; calc вторая строка]") && !File.Exists(Path.Combine(dir, "pwned.txt")));
                var tab = Agents.Terminal(Agents.Command(a, "раз; два"), dir, "Fake", "wt.exe").Arguments;
                c.True("окно агента: «;» не открывает вторую вкладку", tab.Contains("раз\\; два") && !tab.Replace("\\;", "").Contains(';'));
            }
            finally
            {
                Store.Settings.AgentFolders = folders;
                try { Directory.Delete(Path.GetDirectoryName(dir), true); } catch { }
            }
        }

        static void AgentFiles(Check c)
        {
            c.Is("агент: задание с «-»", Agents.SafePrompt("- почини \"тест\" & calc"), " - почини 'тест' & calc");
            foreach (var (name, cmd, want) in new[]
            {
                ("claude.exe", "claude --resume", "Claude Code"), ("claude.exe", "rg --ant-search-server", null), ("node.exe", @"node c:\u\npm\node_modules\@openai\codex\bin\codex.js", "Codex CLI"),
                ("node.exe", "node c:/u/.claude/plugins/cache/x/server.mjs --agent claude-code", null), ("node.exe", "node c:/u/claude-code-tools/index.js", null),
                ("python.exe", @"python c:\venv\scripts\aider --model x", "Aider"), ("python.exe", @"python c:\games\tombraider\run.py", null),
            }) c.Is("агент: процесс " + cmd, Agents.AgentOf(name, cmd), want);
            c.Is("агент: хвостовая черта", Agents.SafePrompt("папка C:\\x\\"), "папка C:\\x");
            string P(string json, string agent = "claude") { var e = Agents.ParseForTest(agent, json); return e == null ? "" : e.Kind + ": " + e.Message; }
            c.Is("агент: вход в аккаунт — не событие", P("{\"hook_event_name\":\"Notification\",\"notification_type\":\"auth_success\",\"message\":\"ok\"}"), "");
            c.Is("агент: ждёт ответа", P("{\"hook_event_name\":\"Notification\",\"notification_type\":\"idle_prompt\",\"message\":\"x\"}"), "idle: Ждёт твоего ответа");
            c.Is("агент: последний ответ", P("{\"hook_event_name\":\"Stop\",\"last_assistant_message\":\"**Готово**,\\n тесты `прошли`\"}"), "done: Готово, тесты прошли");
            c.Is("агент: старая версия", P("{\"hook_event_name\":\"Stop\"}"), "done: Задача выполнена — проверь результат");
            c.Is("агент: Codex без текста", P("{\"type\":\"agent-turn-complete\"}", "codex"), "done: Задача выполнена");
            c.Is("агент: мусор вместо JSON", P("не json"), "");

            var tmp = Path.Combine(Path.GetTempPath(), "nisland-agents-test-" + Guid.NewGuid().ToString("N")[..6]);
            var log = Path.Combine(tmp, ".claude", "projects", "p");
            Directory.CreateDirectory(log);
            Directory.CreateDirectory(Path.Combine(tmp, ".codex"));
            Agents.HomeOverride = tmp;
            try
            {
                var now = DateTime.UtcNow.ToString("o");
                string Line(string id, int o, string at) => "{\"timestamp\":\"" + at + "\",\"message\":{\"id\":\"" + id + "\",\"usage\":{\"input_tokens\":10,\"output_tokens\":" + o + "}}}\n";
                // один ответ записан тремя строками; строка за прошлый месяц и недописанный хвост не считаются
                File.WriteAllText(Path.Combine(log, "s.jsonl"), Line("m1", 100, now) + Line("m1", 100, now) + Line("m1", 100, now) + Line("m2", 7, now) + Line("m0", 999, DateTime.UtcNow.AddDays(-30).ToString("o")) + "{\"usage\"\n");
                var u = Agents.ClaudeUsageToday().GetAwaiter().GetResult();
                c.Is("агент: токены без повторов", $"{u.In}/{u.Out}/{u.Sessions}", "20/107/1");

                var set = Path.Combine(tmp, ".claude", "settings.json");
                File.WriteAllText(set, "");
                c.Is("агент: пустой файл настроек", Agents.Hook("claude", true) ?? "ok", "ok");
                c.True("агент: хук добавлен", Agents.Hooked("claude"));
                Agents.Hook("claude", true);
                c.Is("агент: повторное подключение не копит хуки", File.ReadAllText(set).Split("--agent claude").Length - 1, 2);
                File.WriteAllText(set, "[1,2]");
                c.True("агент: чужой формат не перезаписан", Agents.Hook("claude", true) != null && File.ReadAllText(set) == "[1,2]");
                var toml = Path.Combine(tmp, ".codex", "config.toml");
                File.WriteAllText(toml, "model = \"x\"\n[tui]\nnotify = true\n");
                c.Is("агент: notify в другом разделе не мешает", Agents.Hook("codex", true) ?? "ok", "ok");
                c.True("агент: строка — до первого раздела", File.ReadAllText(toml).IndexOf("--agent", StringComparison.Ordinal) < File.ReadAllText(toml).IndexOf("[tui]", StringComparison.Ordinal));
                Agents.Hook("codex", false);
            foreach (var (key, done) in new[] { ("gemini", "AfterAgent"), ("qwen", "Stop") })
            {
                var file = Path.Combine(Agents.HomeOverride, "." + key, "settings.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, "{\"theme\":\"x\",\"hooks\":{\"BeforeTool\":[]}}");
                c.Is(key + ": хуки", Agents.Hook(key, true) ?? "ok", "ok");
                c.True(key + ": свои события, чужое цело", Agents.Hooked(key) && File.ReadAllText(file) is var t && t.Contains(done) && t.Contains("Notification") && t.Contains("theme") && t.Contains("BeforeTool"));
                Agents.Hook(key, false);
                c.True(key + ": отключено", !Agents.Hooked(key) && File.ReadAllText(file).Contains("BeforeTool"));
            }
            c.Is("Gemini: закончил", Agents.ParseForTest("gemini", "{\"hook_event_name\":\"AfterAgent\",\"prompt_response\":\"Готово\",\"cwd\":\"C:/p\"}")?.Message, "Готово");
            c.Is("Qwen: ждёт", Agents.ParseForTest("qwen", "{\"hook_event_name\":\"Notification\",\"notification_type\":\"idle_prompt\"}")?.Kind, "idle");
                c.Is("агент: отключение возвращает как было", File.ReadAllText(toml).Replace("\r", ""), "model = \"x\"\n[tui]\nnotify = true\n");
            }
            finally
            {
                Agents.HomeOverride = null;
                try { Directory.Delete(tmp, true); } catch { }
            }
        }
    }
}
