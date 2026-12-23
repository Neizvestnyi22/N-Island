using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public partial class SettingsWindow
    {
        string _plugOpen;   // раскрытый плагин переживает перерисовку страницы

        /// <summary>Плагины для чата, агента и Slipstream: добавить, проверить, выбрать инструменты.</summary>
        UIElement PluginsSec()
        {
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                foreach (var p in S.Plugins.ToList()) list.Children.Add(PluginRow(p, Fill));
                if (S.Plugins.Count == 0) list.Children.Add(UI.Text("Пока ничего. Выбери готовый ниже или вставь адрес из инструкции к нужной службе.", 12.5, false, UI.Dim).Wrap().M(14, 10, 14, 10));
            }
            Fill();
            void Again() => Dispatcher.BeginInvoke(new Action(() => { if (_current == "plugins") Fill(); }));
            Plugins.Changed += Again;
            list.Unloaded += (_, __) => Plugins.Changed -= Again;

            // ---- готовые
            var ready = new WrapPanel();
            foreach (var (name, url, about) in Plugins.Known)
            {
                var pill = UI.Pill(name, null); pill.ToolTip = I18n.T(about); pill.Margin = new Thickness(0, 0, 6, 6);
                pill.Click += async (_, __) =>
                {
                    if (S.Plugins.Any(p => p.Url == url)) return;
                    pill.IsEnabled = false;
                    try { await Plugins.Add(name, url, ""); } catch (InvalidOperationException e) { App.Island?.Toast("\uEA86", name, e.Message); }
                    pill.IsEnabled = true;
                };
                ready.Children.Add(pill);
            }

            // ---- свой
            var what = Field("", 460, null, "https://… , команда npx …, папка или настройки mcpServers");
            var title = Field("", 260, null, "Название — необязательно");
            var key = new PasswordBox { Width = 300 };
            var state = UI.Text("", 12, false, UI.Dim).Wrap();
            DataObject.AddPastingHandler(what, (_, e) =>
            {
                // настройки из инструкции занимают много строк, а поле — одно: берём всё целиком
                if (e.DataObject.GetData(DataFormats.UnicodeText) is string s && s.Contains('\n')) { e.CancelCommand(); what.Text = string.Join(' ', s.Split('\n').Select(l => l.Trim())); }
            });
            var add = UI.Pill("Добавить", null, true);
            add.Click += async (_, __) =>
            {
                add.IsEnabled = false;
                state.Text = I18n.T("Подключаюсь… Первый запуск программы может занять минуту.");
                try
                {
                    var made = await Plugins.Add(title.Text.Trim(), what.Text, key.Password);
                    state.Text = string.Join("\n", made.Select(p => p.Error == "" ? $"✓ {p.Name}: {p.Count}" : $"{p.Name}: {I18n.T(p.Error)}"));
                    if (made.All(p => p.Error == "")) { what.Text = ""; title.Text = ""; key.Clear(); }
                }
                catch (Exception e) when (e is InvalidOperationException or UriFormatException) { state.Text = I18n.T(e.Message); }
                add.IsEnabled = true;
            };
            var folder = UI.Pill("Выбрать папку", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = I18n.T("Папка плагина") };
                if (dlg.ShowDialog(this) == true) what.Text = dlg.FolderName;
            });
            var found = UI.Pill("Найти в других программах", null);
            found.Click += async (_, __) =>
            {
                var other = await Task.Run(Plugins.Elsewhere);
                if (other.Count == 0) { state.Text = I18n.T("В Claude, Cursor, VS Code, Windsurf, Gemini CLI и LM Studio новых серверов нет."); return; }
                var menu = new ContextMenu();
                foreach (var (from, p) in other)
                {
                    var one = p;
                    var item = new MenuItem { Header = $"{p.Name} · {from}" };
                    item.Click += async (_, __) => { state.Text = I18n.T("Подключаюсь…"); await Plugins.Take(new[] { one }); state.Text = one.Error == "" ? $"✓ {one.Name}: {one.Count}" : I18n.T(one.Error); };
                    menu.Items.Add(item);
                }
                menu.PlacementTarget = found; menu.IsOpen = true;
            };

            return Panel(
                Group("Подключённые", list),
                Group("Готовые", Wide(null, "Бесплатные, ключ не нужен. Адрес службы открывается, только когда помощник к ней обращается.", ready)),
                Group("Добавить свой",
                    Wide("Что подключить", "Сервер MCP по адресу или командой, папка плагина Claude Code, папка с SKILL.md или plugin.json. Можно вставить кусок настроек «mcpServers» целиком.", UI.Col(what.HA(HorizontalAlignment.Left), UI.Row(folder, found.M(6, 0, 0, 0)).M(0, 8, 0, 0))),
                    Wide("Название", null, title),
                    Wide("Ключ", "Необязательно. Для адреса — токен, для команды — строки ИМЯ=значение. Хранится зашифрованным", key),
                    Wide(null, null, UI.Col(add.HA(HorizontalAlignment.Left), state.M(0, 6, 0, 0)))),
                Group("Поиск и соцсети",
                    Row("Поиск в интернете", "Exa находит по смыслу и сразу даёт нужные куски страниц. Не ответила — ищет DuckDuckGo", UI.Tabs(new[] { ("auto", "Exa"), ("duck", "DuckDuckGo") }, S.WebFinder, k => S.WebFinder = k, 30, 12)),
                    Wide("Ключ Exa", "Необязательно: без ключа тоже работает, с ним лимит больше. Возможна оплата — смотри свой тариф", KeyField(nameof(Settings.ExaKey), "https://dashboard.exa.ai/api-keys")),
                    Wide("Ключ Monid", "Reddit, TikTok, YouTube, Instagram и LinkedIn бесплатно: 50 запросов в час, 200 в день", KeyField(nameof(Settings.MonidKey), "https://app.monid.ai/access/api-keys")),
                    Row("Платные источники Monid", "X, Google Maps, Amazon и ещё тысячи. Перед каждым запуском видна цена и нужен ответ «Да». Здесь — предел расхода за день", UI.Tabs(new[] { ("0", "Выключены"), ("0.5", "$0.5"), ("2", "$2"), ("5", "$5") }, S.MonidDay.ToString(System.Globalization.CultureInfo.InvariantCulture), k => S.MonidDay = double.Parse(k, System.Globalization.CultureInfo.InvariantCulture), 30, 12))),
                Group("Где работают",
                    Row("В обычном чате", "Даже в режиме «Только ответы»: плагины отвечают точнее, а компьютером не управляют", Toggle(nameof(Settings.AiChatPlugins))),
                    Row("В агенте и Slipstream", "Вместе со всеми остальными действиями", AgentGroup("plugins"))),
                Note("Плагин — чужая программа или служба: она видит то, что помощник ей передаёт. Подключай те, которым доверяешь. Команда запускается с твоими правами."));
        }

        /// <summary>Поле ключа: сохраняется зашифрованным, показать его снова нельзя.</summary>
        UIElement KeyField(string prop, string site)
        {
            var at = typeof(Settings).GetProperty(prop);
            bool has = (string)at.GetValue(S) is { Length: > 0 };
            var box = new PasswordBox { Width = 260 };
            var state = UI.Text(has ? "Ключ сохранён" : "", 12, false, UI.Dim).VA(VerticalAlignment.Center);
            var save = UI.Pill(has ? "Заменить" : "Сохранить", () =>
            {
                var k = box.Password.Trim();
                if (k == "") return;
                if (k.Any(ch => ch is > (char)126 or <= ' ')) { state.Text = I18n.T("В ключе лишние знаки — скопируй его ещё раз"); return; }
                at.SetValue(S, Secret.Protect(k)); Store.SaveSettings(); box.Clear(); Open("plugins");
            });
            var row = UI.Row(box, save.M(8, 0, 0, 0), UI.Pill("Где взять", () => SystemService.Run(site)).M(6, 0, 0, 0));
            if (has) row.Children.Add(UI.PillSure("Удалить", () => { at.SetValue(S, ""); Store.SaveSettings(); Open("plugins"); }).M(6, 0, 0, 0));
            row.Children.Add(state.M(10, 0, 0, 0));
            return row;
        }

        static CheckBox AgentGroup(string key)
        {
            var t = new CheckBox { Style = UI.St("Switch"), IsChecked = AiAgent.Enabled(key) };
            t.Click += (_, __) => AiAgent.Switch(key, t.IsChecked == true);
            return t;
        }

        UIElement PluginRow(PluginCfg p, Action fill)
        {
            var on = new CheckBox { Style = UI.St("Switch"), IsChecked = p.On };
            on.Click += (_, __) => Plugins.Update(p, x => x.On = on.IsChecked == true);
            var kind = p.Kind == "http" ? p.Url : p.Kind == "folder" ? p.Dir : p.Command + " " + string.Join(' ', p.Args ?? Array.Empty<string>());
            var say = p.Error != "" ? I18n.T(p.Error) : I18n.T("Инструментов и навыков: ") + p.Count + " · " + kind;
            var more = UI.Pill(_plugOpen == p.Id ? "Свернуть" : "Подробнее", () => { _plugOpen = _plugOpen == p.Id ? null : p.Id; fill(); });
            var head = Row(p.Name, say, UI.Row(more.M(0, 0, 10, 0), on));
            if (_plugOpen != p.Id) return head;

            var trust = new CheckBox { Style = UI.St("Switch"), IsChecked = p.Trust };
            trust.Click += (_, __) => Plugins.Update(p, x => x.Trust = trust.IsChecked == true);
            var rows = new List<UIElement> { head, Row("Доверять", "Обычные действия — без вопросов. Удаление, отправка и оплата спрашивают всегда", trust) };
            var off = (p.Off ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var tools = new WrapPanel();
            foreach (var t in p.Tools ?? new())
            {
                var one = t;
                var chip = UI.Pill(t.Title, null); chip.ToolTip = t.Desc.Length > 400 ? t.Desc[..400] + "…" : t.Desc; chip.Margin = new Thickness(0, 0, 5, 5); chip.FontSize = 11; chip.Opacity = off.Contains(t.Name) ? 0.4 : 1;
                chip.Click += (_, __) => { if (!off.Remove(one.Name)) off.Add(one.Name); chip.Opacity = off.Contains(one.Name) ? 0.4 : 1; p.Off = string.Join('|', off); Store.SaveSettings(); };
                tools.Children.Add(chip);
            }
            if (tools.Children.Count > 0) rows.Add(Wide("Инструменты", "Клик выключает: лишние помощнику не нужны и тратят токены", tools));
            if (p.Kind == "folder") foreach (var s in Plugins.Skills().Where(s => s.P == p)) rows.Add(Row(s.Name, s.Desc, null));
            var again = UI.Pill("Подключить заново", null);
            again.Click += async (_, __) => { again.IsEnabled = false; await Plugins.Refresh(p, CancellationToken.None); };
            rows.Add(Wide(null, null, UI.Row(again, UI.PillSure("Удалить", () => Plugins.Remove(p)).M(6, 0, 0, 0))));
            return UI.Col(rows.ToArray());
        }
    }
}
