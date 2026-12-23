using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    // Настройки → ИИ-агенты: Claude Code, Codex, Gemini CLI и другие на этом ПК
    public partial class SettingsWindow
    {
        UIElement AgentsSec()
        {
            var page = new StackPanel();
            var found = new StackPanel();
            found.Children.Add(Loading("Ищу установленных агентов…"));
            List<AgentFound> agents = new();

            // ---------------- запуск ----------------
            var folder = Field(Agents.Folders.FirstOrDefault() ?? "", 380, null, @"C:\Projects\my-app");
            var recent = new WrapPanel();
            foreach (var f in Agents.Folders.Take(6))
            {
                var ff = f;
                var chip = UI.Pill(System.IO.Path.GetFileName(f.TrimEnd('\\')), () => folder.Text = ff, false, f);
                chip.Padding = new Thickness(8, 2, 8, 2); chip.FontSize = 11; chip.Margin = new Thickness(0, 4, 4, 0);
                recent.Children.Add(chip);
            }
            var browse = UI.Pill("Выбрать…", () =>
            {
                using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = I18n.T("Папка проекта"), UseDescriptionForTitle = true, SelectedPath = folder.Text };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) folder.Text = dlg.SelectedPath;
            });
            var prompt = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, Template = Ago.PlainBox(), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12.5, Tag = I18n.T("Задание (необязательно): например, «найди и исправь падающие тесты»") };
            var agentSeg = new WrapPanel();
            agentSeg.Children.Add(Info(I18n.T("Ищу…")));
            var launchRes = Info("");
            launchRes.Tag = "no-translate";   // здесь и ответ агента: его менять нельзя
            void FillSeg()
            {
                agentSeg.Children.Clear();
                if (agents.Count == 0) agentSeg.Children.Add(Info(I18n.T("Сначала установи агента — список ниже")));
                foreach (var a in agents)
                {
                    var key = a.Kind.Key;
                    var rb = new RadioButton { Style = UI.St("Segment"), Content = a.Kind.Name, GroupName = "agentpick", IsChecked = S.AgentDefault == key || (agents.All(x => x.Kind.Key != S.AgentDefault) && a == agents[0]) };
                    rb.Checked += (_, __) => S.AgentDefault = key;
                    agentSeg.Children.Add(rb);
                }
            }
            AgentFound Picked() => agents.FirstOrDefault(a => a.Kind.Key == S.AgentDefault) ?? agents.FirstOrDefault();
            var launch = UI.Pill("Запустить в терминале", () =>
            {
                var a = Picked();
                if (a == null) { launchRes.Text = I18n.T("Сначала установи агента — список ниже"); return; }
                var err = Agents.Launch(a, folder.Text.Trim(), prompt.Text);
                launchRes.Text = err != null ? I18n.T(err) : I18n.T("Открыт ") + a.Kind.Name + " · " + folder.Text.Trim();
            }, true);
            System.Threading.CancellationTokenSource asking = null;
            Button oneShot = null;
            oneShot = UI.Pill("Выполнить и показать ответ", async () =>
            {
                if (asking != null) { asking.Cancel(); return; }   // агент уже работает — эта же кнопка его останавливает
                var a = Picked();
                if (a == null || string.IsNullOrWhiteSpace(prompt.Text)) { launchRes.Text = I18n.T("Нужны агент и задание"); return; }
                launchRes.Text = I18n.T("Агент работает… (до 10 минут)");
                asking = new();
                oneShot.Content = I18n.T("Остановить");
                try
                {
                    var ans = await Agents.Headless(a, folder.Text.Trim(), prompt.Text.Trim(), TimeSpan.FromMinutes(10), asking.Token);
                    launchRes.Text = ans.Length > 3000 ? ans[..3000] + "…" : ans;
                }
                catch (Exception e) { launchRes.Text = I18n.T("Ошибка: ") + e.Message; }
                finally { asking = null; oneShot.Content = I18n.T("Выполнить и показать ответ"); }
            });

            // ---------------- уведомления ----------------
            var hooks = new StackPanel();
            void FillHooks(List<AgentFound> all)
            {
                hooks.Children.Clear();
                foreach (var k in Agents.Known.Where(k => k.Hooks && (all.Any(a => a.Kind == k) || Agents.Hooked(k.Key))))
                {
                    var key = k.Key;
                    var t = new CheckBox { Style = UI.St("Switch"), IsChecked = Agents.Hooked(key) };
                    t.Click += (_, __) =>
                    {
                        var err = Agents.Hook(key, t.IsChecked == true);
                        if (err != null) App.Island.Toast("\uE7BA", k.Name, err);
                        t.IsChecked = Agents.Hooked(key);
                    };
                    var row = Row(k.Name, key switch { "codex" => "Строка notify в ~/.codex/config.toml: сообщит, когда ход закончен", _ => "Хуки в настройках агента: сообщит, когда ждёт подтверждения и когда закончил" }, t);
                    if (hooks.Children.Count > 0) hooks.Children.Add(Divider(row));
                    hooks.Children.Add(row);
                }
                if (hooks.Children.Count == 0) hooks.Children.Add(Info("Уведомления умеют Claude Code, Codex, Gemini CLI и Qwen Code. Поставь любого — здесь появится переключатель."));
            }

            // ---------------- запущенные ----------------
            var running = new StackPanel();
            async Task<string> Refresh()
            {
                running.Children.Clear();
                running.Children.Add(Loading("Смотрю процессы…"));
                var list = await Agents.Running();
                running.Children.Clear();
                if (list.Count == 0) running.Children.Add(Info("Сейчас ни один агент не запущен"));
                foreach (var p in list)
                {
                    var who = p;
                    running.Children.Add(UI.Grid("*,a").M(14, 4, 14, 4).Add(
                        UI.Col(UI.Text(p.Agent + (p.Started > DateTime.MinValue ? " · " + I18n.T("с ") + p.Started.ToString("HH:mm") : ""), 13, true),
                               new TextBlock { Text = p.CommandLine, FontSize = 10.5, Foreground = UI.Dim, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "no-translate" }),
                        UI.Pill("Остановить", () => { var e = Agents.Stop(who); _ = Refresh(); if (e != null) App.Island.Toast("\uE7BA", "Не остановился", e); }, false, "Завершить процесс агента — несохранённая работа в его окне пропадёт").At(0, 1)));
                }
                var u = await Agents.ClaudeUsageToday();
                if (u.Sessions > 0)
                    running.Children.Add(Info($"Claude Code сегодня: сессий {u.Sessions} · отправлено {Agents.Tokens(u.In)} токенов, получено {Agents.Tokens(u.Out)}, из кэша {Agents.Tokens(u.Cache)}"));
                return null;
            }

            // ---------------- журнал ----------------
            var log = new StackPanel();
            foreach (var ev in (Store.Data.AgentEvents ?? new()).Take(12))
                log.Children.Add(UI.Grid("a,*").M(14, 3, 14, 3).Add(
                    UI.Text(ev.At.ToString("dd.MM HH:mm"), 11, false, UI.Dim).M(0, 0, 10, 0),
                    new TextBlock { Text = $"{ev.Agent}: {ev.Message}" + (string.IsNullOrEmpty(ev.Folder) ? "" : " · " + System.IO.Path.GetFileName(ev.Folder.TrimEnd('\\', '/'))), FontSize = 12, TextWrapping = TextWrapping.Wrap, Tag = "no-translate" }.At(0, 1)));
            if (log.Children.Count == 0) log.Children.Add(Info("Здесь появятся события: агент ждёт подтверждения, закончил задачу."));

            UIElement Line(AgentKind kind, AgentFound a)
            {
                var acts = UI.Row();
                void Add(string text, Action act, string tip = null) => acts.Children.Add(UI.Pill(text, act, false, tip).M(acts.Children.Count > 0 ? 6 : 0, 0, 0, 0));
                if (a?.App != null) Add("Открыть", () => { var err = Agents.OpenApp(a); if (err != null) App.Island.Toast("\uE7BA", kind.Name, err); }, "Окно программы");
                if (a?.Path != null)
                    Add(a.App != null ? "В терминале" : "Открыть", () =>
                    {
                        var err = Agents.Launch(a, string.IsNullOrWhiteSpace(folder.Text) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : folder.Text.Trim(), null);
                        if (err != null) App.Island.Toast("\uE7BA", kind.Name, err);
                    }, "Терминал в папке проекта");
                if (Agents.McpCommand(a ?? new(kind, null, null)) is { } mcp && S.McpOn) Add("Дать инструменты", () => Agents.OpenTerminal(mcp), "Подключить к агенту остров через MCP: музыка, окна, заметки, файлы. Откроется терминал с командой\n" + mcp);
                if (kind.Key == "claude" && a?.Where == "команда" && !a.Path.Contains("Claude-Data", StringComparison.OrdinalIgnoreCase)) Add("Обновить", () => Agents.OpenTerminal($"\"{a.Path}\" update"));
                if (a?.Path == null && kind.Install != null) Add(a == null ? "Установить" : "Поставить команду", () => Agents.OpenTerminal(kind.Install), kind.Install);
                if (a == null) Add("Сайт", () => SystemService.Run(kind.Site));
                string about = a == null ? kind.Install ?? "Установка — на сайте" : a.Version + " · " + I18n.T(a.Where) + (a.Path == null && kind.Command != null ? " · " + I18n.T("для заданий из острова нужна ещё команда") : "");
                var row = Row(kind.Name, about, acts);
                if (a != null && (a.Path ?? a.App) is { } at) ((FrameworkElement)row).ToolTip = at;
                return row;
            }

            async Task Find()
            {
                try
                {
                    var all = await Agents.Look();
                    agents = all.Where(a => a.Path != null).ToList();
                    found.Children.Clear();
                    void Part(string title, IEnumerable<AgentKind> kinds)
                    {
                        var list = kinds.ToList();
                        if (list.Count == 0) return;
                        found.Children.Add(Group(title, list.Select(k => Line(k, all.FirstOrDefault(a => a.Kind == k))).ToArray()));
                    }
                    Part("Есть на этом ПК", Agents.Known.Where(k => all.Any(a => a.Kind == k)));
                    Part("Программы с ИИ", Agents.Programs.Where(k => all.Any(a => a.Kind == k)));
                    var rest = Agents.Known.Where(k => all.All(a => a.Kind != k)).ToList();
                    found.Children.Add(Fold("Можно поставить", $"{rest.Count}", () => Group(null, rest.Select(k => Line(k, null)).ToArray())));
                    FillSeg(); FillHooks(all);
                }
                catch (Exception e) { Log.Error(e); found.Children.Clear(); found.Children.Add(Info(I18n.T("Не удалось проверить программы"))); }
                await Refresh();
            }
            _ = Find();

            page.Children.Add(Group("Запустить агента",
                Wide("Папка проекта", null, UI.Col(UI.Row(folder, browse.M(6, 0, 0, 0)), recent)),
                Wide("Агент", null, agentSeg),
                Wide("Задание", "Пусто — просто открыть агента в этой папке. «Выполнить и показать ответ» — задание без окна (claude -p, codex exec): агент работает с теми разрешениями, что у него настроены", prompt),
                Wide(null, null, UI.Col(UI.Row(launch, oneShot.M(6, 0, 0, 0)), launchRes.M(0, 4, 0, 0)))));
            page.Children.Add(found);
            page.Children.Add(Group("Уведомления от агентов", hooks, Row("Звук", "Сигнал, когда агент ждёт подтверждения", Toggle(nameof(Settings.AgentSound)))));
            page.Children.Add(Note("Всплывашка в острове ведёт к окну агента, то же сообщение приходит в Telegram. Твои хуки остаются на месте, копия настроек — settings.json.nisland-backup."));
            page.Children.Add(Group("Работают сейчас", Item("Обновить", "Сессии агентов на этом ПК и расход токенов Claude Code за сегодня", Safety.Safe, Act("Обновить", Refresh)), running));
            page.Children.Add(Group("Последние события", log));
            page.Children.Add(Note("С телефона: в Telegram-боте /agents — кто работает и последние события, /agent задание — выполнить задание в последней папке (нужно разрешение «Команды Windows»)."));
            return page;
        }
    }
}
