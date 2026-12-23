using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland
{
    /// <summary>Оформление чата: панель справа, каждая правка видна сразу.</summary>
    public sealed partial class ChatWindow
    {
        // цвета окна — из темы чата, а не общие для всех окон
        new static Brush Side => ChatLook.Chat.Side;
        new static Brush Card => ChatLook.Chat.Card;
        new static Brush Line => ChatLook.Chat.Line;
        new static Brush Soft => ChatLook.Chat.Soft;

        readonly Border _look = new() { Width = 292, Visibility = Visibility.Collapsed };
        TextBlock _foot;

        /// <summary>Перекрасить окно по текущей теме.</summary>
        void Dress()
        {
            var L = ChatLook.Chat;
            Resources["InkBrush"] = L.Ink; Resources["PillBrush"] = L.Pill; Resources["BoxBrush"] = L.Pill; Resources["DimBrush"] = L.Text; Resources["FaintBrush"] = L.Soft; Resources["LineBrush"] = L.Line; Resources["ScrollBrush"] = Resources["TrackBrush"] = L.Quote;
            Background = L.Back; Foreground = L.Ink;
            if (Content is Border edge) edge.BorderBrush = L.Line;
            _side.Background = L.Side; _look.Background = L.Side; _foot.Foreground = L.Soft;
            foreach (var b in new[] { _model, _mode, _persona }) b.Foreground = L.Soft;
            _say.MaxWidth = ChatLook.Wide; _say.Dress(); _feed.Dress();
            if (_doc != null) { List(); Marks(); }
        }

        public static void OpenLook() { Open(); Application.Current.Windows.OfType<ChatWindow>().FirstOrDefault()?.ShowLook(true); }

        public void ShowLook(bool? on = null)
        {
            bool show = on ?? _look.Visibility != Visibility.Visible;
            if (show) { _look.Child = Panel(); if (ActualWidth < 760) _side.Show(false); }
            _look.Show(show); if (!show) Fit();
        }

        void Restyle(Action change) { change(); ChatLook.Renew(); }

        UIElement Panel()
        {
            var S = Store.Settings; var L = ChatLook.Chat; var main = ((SolidColorBrush)L.Main).Color;
            var col = new StackPanel { Margin = new Thickness(16, 4, 14, 18) };
            void Again() { double at = (_look.Child as Grid)?.Children.OfType<ScrollViewer>().FirstOrDefault()?.VerticalOffset ?? 0; _look.Child = Panel(); (_look.Child as Grid)?.Children.OfType<ScrollViewer>().First().ScrollToVerticalOffset(at); }
            void Pick(Action change) { Restyle(change); Again(); }
            void Head_(string t) => col.Children.Add(UI.Text(t, 12, true).M(0, 18, 0, 8));

            FrameworkElement Tile(ChatLook.Theme t, string id, string name)
            {
                var k = ChatLook.Make(t, ""); bool on = S.ChatTheme == id;
                var art = new Grid { Height = 52 };
                art.Children.Add(new Border { Background = k.Back, CornerRadius = new CornerRadius(8) });
                art.Children.Add(new Border { Background = k.Bubble, Width = 34, Height = 11, CornerRadius = new CornerRadius(5.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 8, 0) });
                foreach (var (w, y) in new[] { (44.0, 26.0), (30.0, 33.0) }) art.Children.Add(new Border { Background = k.Ink, Opacity = 0.75, Width = w, Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9, y, 0, 0) });
                art.Children.Add(new Ellipse { Fill = k.Main, Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 9, 8) });
                var box = new Border { Child = art, BorderThickness = new Thickness(on ? 2 : 1), BorderBrush = on ? L.Main : L.Line, CornerRadius = new CornerRadius(10), Padding = new Thickness(on ? 0 : 1) };
                var b = Click(UI.Col(box, UI.Text(name, 11, on, on ? L.Ink : L.Soft).HA(HorizontalAlignment.Center).M(0, 4, 0, 8)), name, () => Pick(() => S.ChatTheme = id));
                b.Width = 82; b.Margin = new Thickness(0, 0, 4, 0); return b;
            }
            FrameworkElement Click(UIElement child, string name, Action act)
            {
                var b = new Button { Content = child, Template = Bare, Cursor = Cursors.Hand, Focusable = false }; System.Windows.Automation.AutomationProperties.SetName(b, I18n.T(name)); b.Click += (_, __) => act(); return b;
            }
            void Chips((string Id, string Name)[] items, string now, Action<string> set)
            {
                var row = new WrapPanel();
                foreach (var (id, name) in items)
                {
                    var b = UI.Pill(name, () => Pick(() => set(id))).Small(); b.Margin = new Thickness(0, 0, 6, 6);
                    if (id == now) { b.Background = L.Main; b.Foreground = L.MainInk; }
                    row.Children.Add(b);
                }
                col.Children.Add(row);
            }
            void Slide(string name, double from, double to, double at, Action<double> set)
            {
                var s = UI.Slider(to - from); s.Value = at - from; s.Width = 150; s.Foreground = L.Main;
                var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                wait.Tick += (_, __) => { wait.Stop(); Restyle(() => set(s.Value + from)); };
                s.ValueChanged += (_, __) => { wait.Stop(); wait.Start(); };   // лента перерисовывается, когда палец замер, а не на каждый пиксель
                System.Windows.Automation.AutomationProperties.SetName(s, I18n.T(name));
                col.Children.Add(UI.Grid("*,a").Add(UI.Text(name, 12, false, L.Soft), s.At(0, 1)).M(0, 2, 0, 6));
            }

            Head_("Тема");
            var tiles = new WrapPanel { Margin = new Thickness(0, 0, -6, 0) };
            foreach (var t in ChatLook.Themes) tiles.Children.Add(Tile(t, t.Id, t.Name));
            tiles.Children.Add(Tile(ChatLook.Own(ChatLook.Parse(S.ChatOwn) ?? Color.FromRgb(0x24, 0x2A, 0x33)), "own", "Своя"));
            col.Children.Add(tiles);
            var auto = UI.Pill("Как в Windows: днём светлая, ночью тёмная", () => Pick(() => S.ChatTheme = "auto")).Small(); auto.HorizontalAlignment = HorizontalAlignment.Left;
            if (S.ChatTheme == "auto") { auto.Background = L.Main; auto.Foreground = L.MainInk; }
            auto.Content = "Как в Windows"; auto.ToolTip = I18n.T("Светлая или тёмная — вслед за оформлением Windows"); col.Children.Add(auto);
            if (S.ChatTheme == "own")
            {
                var (h, l) = Tone(ChatLook.Parse(S.ChatOwn) ?? Color.FromRgb(0x24, 0x2A, 0x33));
                col.Children.Add(new Border { Height = 10 });
                Slide("Оттенок", 0, 360, h, v => { h = v; S.ChatOwn = ChatLook.Hex(FromTone(h, l)); });
                Slide("Светлота", 0, 100, l * 100, v => { l = v / 100; S.ChatOwn = ChatLook.Hex(FromTone(h, l)); });
            }

            Head_("Главный цвет");
            var dots = new WrapPanel();
            foreach (var (hex, name) in ChatLook.Mains)
            {
                bool on = (S.ChatMain ?? "") == hex; var fill = ChatLook.Make(ChatLook.Current, hex).Main;
                var g = new Grid { Width = 30, Height = 30 };
                g.Children.Add(new Ellipse { Stroke = on ? L.Ink : Brushes.Transparent, StrokeThickness = 1.6 });
                g.Children.Add(new Ellipse { Fill = fill, Margin = new Thickness(4) });
                var b = Click(g, name, () => Pick(() => S.ChatMain = hex)); b.ToolTip = I18n.T(name); b.Margin = new Thickness(-2, 0, 6, 0); dots.Children.Add(b);
            }
            col.Children.Add(dots);

            Head_("Фон");
            Chips(ChatLook.Backs, S.ChatBack, id =>
            {
                if (id == "picture")
                {
                    var d = new Microsoft.Win32.OpenFileDialog { Title = I18n.T("Картинка для фона"), Filter = I18n.T("Картинки") + "|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
                    if (d.ShowDialog(this) == true) S.ChatPicture = d.FileName; else if (string.IsNullOrEmpty(S.ChatPicture)) return;
                }
                S.ChatBack = id;
            });
            if (S.ChatBack == "picture") Slide("Приглушить", 60, 95, Math.Clamp(S.ChatVeil, 60, 95), v => S.ChatVeil = (int)v);

            Head_("Сообщения"); Chips(ChatLook.Shapes, S.ChatShape, id => S.ChatShape = id);
            Head_("Ширина"); Chips(ChatLook.Widths, S.ChatWidth, id => S.ChatWidth = id);
            Head_("Шрифт"); Chips(ChatLook.Fonts, S.ChatFont, id => S.ChatFont = id);
            col.Children.Add(UI.Grid("*,a,a,a").Add(UI.Text("Размер текста", 12, false, L.Soft), UI.IconBtn("\uE738", () => { Bigger(-1); Again(); }, 10, 28, "Мельче").At(0, 1), UI.Text(S.AiFontSize.ToString(), 12.5).HA(HorizontalAlignment.Center).M(6, 0, 6, 0).At(0, 2), UI.IconBtn("\uE710", () => { Bigger(1); Again(); }, 10, 28, "Крупнее").At(0, 3)).M(0, 4, 0, 0));
            var clean = UI.Pill("Вернуть обычный вид", () => Pick(() => { S.ChatTheme = "graphite"; S.ChatMain = S.ChatFont = ""; S.ChatBack = "none"; S.ChatShape = "bubble"; S.ChatWidth = "normal"; S.AiFontSize = 12; })).Small();
            col.Children.Add(clean.HA(HorizontalAlignment.Left).M(0, 20, 0, 0));

            var top = UI.Grid("*,a").Add(UI.Text("Оформление", 14, true).M(16, 6, 0, 0), UI.IconBtn("\uE711", () => ShowLook(false), 11, 28, "Закрыть").M(0, 2, 8, 0).At(0, 1));
            return UI.Grid(null, "a,*").Add(top, new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(1, 0));
        }

        static readonly ControlTemplate Bare = new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

        /// <summary>Свой фон задаётся оттенком и светлотой; насыщенность небольшая — глаза от такого фона не устают.</summary>
        internal static Color FromTone(double hue, double light)
        {
            double s = 0.24, c = (1 - Math.Abs(2 * light - 1)) * s, h = ((hue % 360) + 360) % 360 / 60, x = c * (1 - Math.Abs(h % 2 - 1)), m = light - c / 2;
            var (r, g, b) = h < 1 ? (c, x, 0.0) : h < 2 ? (x, c, 0.0) : h < 3 ? (0.0, c, x) : h < 4 ? (0.0, x, c) : h < 5 ? (x, 0.0, c) : (c, 0.0, x);
            byte B(double v) => (byte)Math.Round(Math.Clamp(v + m, 0, 1) * 255);
            return Color.FromRgb(B(r), B(g), B(b));
        }
        internal static (double Hue, double Light) Tone(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)), d = hi - lo;
            double h = d < 1e-6 ? 215 : hi == r ? 60 * (((g - b) / d + 6) % 6) : hi == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            return (h, (hi + lo) / 2);
        }
    }
}
