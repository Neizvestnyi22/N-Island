using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    // =====================================================================
    //  Центр уведомлений — «шторка»
    // =====================================================================
    public class CenterPage : PageBase
    {
        readonly StackPanel _list = new(), _apps = new() { Orientation = Orientation.Horizontal };
        readonly Button _clear;
        readonly Grid _head;
        string _app;

        public CenterPage()
        {
            _clear = UI.Pill(UI.IconLabel("\uE74D", "Очистить", 11), Clear).Small();
            _head = UI.Grid("*,a").Add(_apps, _clear.At(0, 1));
            var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Content = UI.Grid(null, "a,*").M(8, 0, 8, 2).Add(_head, scroll.At(1, 0));
            NotificationLog.Changed += () => { if (Visible) Render(); };
        }

        public override void OnShown() { NotificationLog.MarkRead(); Render(); }
        public override void OnHidden() => _list.Children.Clear();

        void Clear()
        {
            if (_app == null) NotificationLog.Clear();
            else foreach (var n in NotificationLog.Items.Where(n => n.App == _app).ToList()) NotificationLog.Remove(n);
            _app = null;
            Render();
        }

        void Render()
        {
            var items = NotificationLog.Items;
            _head.Show(items.Count > 0);
            _list.Children.Clear();
            _apps.Children.Clear();
            if (items.Count == 0)
            {
                _list.Children.Add(UI.Empty("\uEA8F", "Тихо", "Сообщения и звонки из всех приложений и сайтов соберутся здесь — даже в режиме «Не беспокоить».").M(0, 8, 0, 0));
                return;
            }
            // шторка по приложениям: самые «разговорчивые» — первыми
            var apps = items.GroupBy(i => i.App).OrderByDescending(g => g.Count()).Take(4).ToList();
            if (_app != null && apps.All(a => a.Key != _app)) _app = null;
            _apps.Children.Add(UI.Pill($"{I18n.T("Все")} {items.Count}", () => { _app = null; Render(); }, _app == null).Small().M(0, 0, 4, 0));
            if (apps.Count > 1)
                foreach (var a in apps)
                    _apps.Children.Add(UI.Pill(new TextBlock { Text = $"{a.Key} {a.Count()}", MaxWidth = 84, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "no-translate" }, () => { _app = a.Key; Render(); }, _app == a.Key).Small().M(0, 0, 4, 0));

            _list.Margin = new Thickness(0, 7, 0, 0);
            foreach (var it in items.Where(i => _app == null || i.App == _app).Take(40)) _list.Children.Add(Row(it));
        }

        static FrameworkElement Row(LogItem it)
        {
            var icon = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = UI.Hex(it.IsCall ? "#3330D158" : "#1EFFFFFF"), VerticalAlignment = VerticalAlignment.Top,
                BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), Child = UI.Icon(it.IsCall ? "\uE717" : "\uE8BD", 13, it.IsCall ? UI.Hex("#30D158") : Brushes.White),
            };
            var text = UI.Col(
                UI.Grid("*,a").Add(UI.Text(it.App, 11, true, UI.Dim), UI.Text(Ago.Of(it.Time), 10.5, false, UI.Faint).At(0, 1)),
                UI.Text(it.Title, 12.5, true),
                string.IsNullOrEmpty(it.Body) ? null : new TextBlock { Text = it.Body, FontSize = 11.5, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, MaxHeight = 32, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = UI.HoverRow(UI.Grid("a,*").Add(icon, text.At(0, 1).M(10, 0, 4, 0)), null, UI.IconBtn("\uE711", () => NotificationLog.Remove(it), 9, 22, "Убрать"));
            row.Background = UI.Hex("#10FFFFFF");
            row.Margin = new Thickness(0, 0, 4, 5);
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, e) => { if (!e.Handled) CallService.OpenApp(it.AppId); };
            return row;
        }
    }

    // =====================================================================
    //  Буфер обмена
    // =====================================================================
    public class ClipboardPage : PageBase
    {
        static readonly Regex Link = new(@"^https?://\S+$", RegexOptions.IgnoreCase), Hex = new(@"^#([0-9a-f]{6}|[0-9a-f]{3})$", RegexOptions.IgnoreCase);
        readonly TextBox _search = UI.Box("Поиск по истории…");
        readonly StackPanel _list = new();
        string _kind = "all";

        public ClipboardPage()
        {
            _search.TextChanged += (_, __) => Render();
            var kinds = UI.Tabs(new[] { ("all", "Всё"), ("pin", "Закреплённые"), ("link", "Ссылки"), ("color", "Цвета") }, _kind, k => { _kind = k; Render(); });
            var head = UI.Grid("*,a,a").Add(_search, kinds.At(0, 1).M(8, 0, 0, 0),
                UI.IconBtn("\uE74D", () => { ClipboardService.I.Clear(); Render(); }, 13, 30, "Очистить (кроме закреплённых)").At(0, 2).M(4, 0, 0, 0));
            var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
            Content = UI.Grid(null, "a,*").M(8, 0, 8, 2).Add(head, scroll.At(1, 0));
            ClipboardService.I.Copied += _ => { if (Visible) Render(); };
        }

        public override void OnShown() => Render();
        public override void OnHidden() => _list.Children.Clear();

        void Render()
        {
            _list.Children.Clear();
            var q = _search.Text.Trim();
            var items = ClipboardService.I.Items.Where(x => (q == "" || x.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                && (_kind switch { "pin" => x.Pinned, "link" => Link.IsMatch(x.Text.Trim()), "color" => Hex.IsMatch(x.Text.Trim()), _ => true })).OrderByDescending(x => x.Pinned).ToList();
            if (!S.ClipWatch)
                _list.Children.Add(UI.Empty("\uE8C8", "История выключена", "Включи её — и всё, что копируешь, будет под рукой.", UI.Pill("Включить", () => { S.ClipWatch = true; Render(); }, true)));
            else if (items.Count == 0)
                _list.Children.Add(q == "" && _kind == "all"
                    ? UI.Empty("\uE8C8", "Пока пусто", "Скопируй любой текст — он появится здесь. Клик по записи скопирует её снова.").M(0, 6, 0, 0)
                    : UI.Text("Ничего не найдено", 12, false, UI.Dim).M(4, 6, 0, 0));
            else foreach (var it in items) _list.Children.Add(Row(it));
        }

        FrameworkElement Row(ClipItem it)
        {
            var text = it.Text.Trim();
            var one = text.Replace("\r", " ").Replace("\n", " ⏎ ");
            if (one.Length > 140) one = one[..140] + "…";
            bool link = Link.IsMatch(text);
            FrameworkElement mark = Hex.IsMatch(text)
                ? new Border { Height = 16, CornerRadius = new CornerRadius(5), Background = UI.Hex(text), BorderBrush = UI.Res("RimBrush"), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center }
                : UI.Icon(link ? "\uE71B" : "\uE8D2", 12, UI.Dim);
            mark.Width = 18;
            var pin = UI.IconBtn(it.Pinned ? "\uE77A" : "\uE718", () => { it.Pinned = !it.Pinned; Store.SaveData(); Render(); }, 11, 24, it.Pinned ? "Открепить" : "Закрепить");
            var row = UI.HoverRow(UI.Grid("a,*,a").Add(mark, UI.Text(one, 12.5, it.Pinned).Own().At(0, 1).M(8, 0, 0, 0), UI.Text(Ago.Of(it.Time), 10.5, false, UI.Faint).At(0, 2).M(8, 0, 4, 0)),
                it.Pinned ? pin : null,
                link ? UI.IconBtn("\uE8A7", () => SystemService.OpenWeb(text), 11, 24, "Открыть в браузере") : null,
                it.Pinned ? null : pin,
                UI.IconBtn("\uE73A", () => { Daily.AddTodo(one); App.Island.Toast("\uE73A", "Добавлено в задачи", null); }, 11, 24, "В задачи"),
                UI.IconBtn("\uE74D", () => { ClipboardService.I.Items.Remove(it); Store.SaveData(); Render(); }, 10, 24, "Удалить"));
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (e.Handled) return;
                ClipboardService.I.CopyBack(it.Text);
                App.Island.Toast("\uE8C8", "Скопировано", one.Length > 50 ? one[..50] + "…" : one);
            };
            return row;
        }
    }
}
