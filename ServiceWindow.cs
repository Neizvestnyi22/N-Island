using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland
{
    /// <summary>
    /// Общая рамка отдельных окон: чат, погода, заметки, монитор, защита. Одинаковая шапка, закрепление поверх других окон, размер и место запоминаются.
    /// </summary>
    public class ServiceWindow : Window
    {
        static readonly Dictionary<string, ServiceWindow> Open_ = new();
        readonly string _key;
        readonly Grid _bar;
        readonly Button _pin, _max;
        protected readonly Grid Body = new();
        /// <summary>Место в шапке для кнопок окна.</summary>
        protected readonly StackPanel Tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        protected readonly Grid Head = new() { VerticalAlignment = VerticalAlignment.Center };
        protected static Settings S => Store.Settings;

        public static readonly Brush Back = Frozen("#161617"), Side = Frozen("#1B1B1D"), Card = Frozen("#222225"), Line = Frozen("#2E2E32"), Soft = Frozen("#A9A9B0");
        static Brush Frozen(string hex) { var b = UI.Hex(hex); b.Freeze(); return b; }

        /// <summary>Одно окно каждого вида: повторный вызов выводит его вперёд.</summary>
        public static T Show<T>(string key, Func<T> make) where T : ServiceWindow
        {
            if (Open_.TryGetValue(key, out var was))
            {
                if (was.WindowState == WindowState.Minimized) was.WindowState = WindowState.Normal;
                was.Activate();
                return (T)was;
            }
            var w = make();
            Open_[key] = w;
            w.Closed += (_, __) => Open_.Remove(key);
            w.Show();
            w.Activate();
            return w;
        }

        protected ServiceWindow(string key, string title, string glyph, double width, double height, double minWidth = 420, double minHeight = 360)
        {
            _key = key;
            Title = title;
            Width = width; Height = height; MinWidth = minWidth; MinHeight = minHeight;
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Back;
            Foreground = Brushes.White;
            UseLayoutRounding = true;
            Looks.Dress(this);
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/island.ico")); } catch (Exception) { }
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            SourceInitialized += (_, __) => Native.Corners(new WindowInteropHelper(this).Handle, true);

            Button B(string g, Action a, string tip) { var b = UI.IconBtn(g, a, 11, 30, tip); return b; }
            _pin = B("\uE718", () => { Topmost = !Topmost; Marks(); Keep(); }, "Поверх всех окон");
            _max = B("\uE922", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, "Развернуть");
            var name = UI.IconLabel(glyph, title, 12.5);
            name.VerticalAlignment = VerticalAlignment.Center;
            Head.Children.Add(name);
            _bar = UI.Grid("*,a,a").Add(Head.M(14, 0, 8, 0), Tools.At(0, 1), UI.Row(_pin, B("\uE921", () => WindowState = WindowState.Minimized, "Свернуть"), _max, B("\uE8BB", Close, "Закрыть")).At(0, 2).M(8, 0, 6, 0));
            _bar.Height = 44; _bar.Background = Brushes.Transparent;
            _bar.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2 && ResizeMode == ResizeMode.CanResize) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; return; }
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            var root = UI.Grid(null, "a,*").Add(_bar, Body.At(1, 0));
            Content = new Border { Child = root, BorderBrush = Line, BorderThickness = new Thickness(1) };
            StateChanged += (_, __) =>
            {
                // развёрнутое окно без рамки Windows выносит за край экрана на толщину рамки
                ((Border)Content).Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                Marks();
            };
            Closing += (_, __) => Keep();
            Restore();
            Marks();
        }

        void Marks()
        {
            _pin.Content = Topmost ? "\uE840" : "\uE718";
            _pin.Opacity = Topmost ? 1 : 0.62;
            _max.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        }

        void Restore()
        {
            if (!Store.Data.Windows.TryGetValue(_key, out var s)) return;
            var p = s.Split(';');
            if (p.Length < 5 || !double.TryParse(p[0], System.Globalization.CultureInfo.InvariantCulture, out var x) || !double.TryParse(p[1], System.Globalization.CultureInfo.InvariantCulture, out var y) ||
                !double.TryParse(p[2], System.Globalization.CultureInfo.InvariantCulture, out var w) || !double.TryParse(p[3], System.Globalization.CultureInfo.InvariantCulture, out var h)) return;
            Width = Math.Max(MinWidth, Math.Min(w, SystemParameters.VirtualScreenWidth)); Height = Math.Max(MinHeight, Math.Min(h, SystemParameters.VirtualScreenHeight));
            Topmost = p[4] == "1";
            // монитор могли отключить — тогда по центру
            var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!all.Contains(new Point(x + 60, y + 20)) || !all.Contains(new Point(x + Width - 60, y + 20))) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x; Top = y;
        }

        void Keep()
        {
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            if (r.IsEmpty || r.Width < 50) return;
            Store.Data.Windows[_key] = FormattableString.Invariant($"{r.X:0};{r.Y:0};{r.Width:0};{r.Height:0};{(Topmost ? 1 : 0)}");
            Store.SaveData();
        }

        // ------------------------------------------------------------------
        //  Общие детали
        // ------------------------------------------------------------------

        /// <summary>Выпадающее меню в стиле окна. Пустая строка — разделитель.</summary>
        public static Popup Menu(FrameworkElement at, IEnumerable<(string Glyph, string Text, string Note, Action Act)> items, bool up = false, double width = 250)
        {
            var L = GetWindow(at) is ChatWindow ? ChatLook.Chat : ChatLook.Island;
            var col = new StackPanel { Margin = new Thickness(5) };
            var pop = new Popup { PlacementTarget = at, Placement = up ? PlacementMode.Top : PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, VerticalOffset = up ? -6 : 6 };
            foreach (var (glyph, text, note, act) in items)
            {
                if (string.IsNullOrEmpty(text)) { col.Children.Add(new Border { Height = 1, Background = L.Line, Margin = new Thickness(8, 4, 8, 4) }); continue; }
                if (act == null) { col.Children.Add(UI.Text(text, 11, false, L.Soft).M(10, 6, 10, 3)); continue; }
                var words = UI.Text(text, 12.5).Wrap();
                var body = UI.Grid("26,*").Add(UI.Icon(glyph ?? "", 13, L.Soft).HA(HorizontalAlignment.Left).VA(VerticalAlignment.Center), (string.IsNullOrEmpty(note) ? (FrameworkElement)words : UI.Col(words, UI.Text(note, 11, false, L.Soft).Wrap())).VA(VerticalAlignment.Center).At(0, 1));
                var row = new Border { Child = body, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                row.MouseEnter += (_, __) => row.Background = L.Line;
                row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (_, e) => { e.Handled = true; pop.IsOpen = false; act(); };
                col.Children.Add(row);
            }
            pop.Child = new Border
            {
                Background = L.Card, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Width = width, Margin = new Thickness(10),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.45, Direction = 270 },
                Child = new ScrollViewer { Content = col, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };
            if (at != null) TextElement_(pop, at);
            pop.IsOpen = true;
            return pop;
        }
        static void TextElement_(Popup p, FrameworkElement at) { System.Windows.Documents.TextElement.SetFontFamily(p.Child, System.Windows.Documents.TextElement.GetFontFamily(at)); System.Windows.Documents.TextElement.SetForeground(p.Child, Brushes.White); }

        /// <summary>Карточка раздела.</summary>
        public static Border Panel_(UIElement child, double pad = 14) => new() { Background = Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(pad), Child = child };
    }
}
