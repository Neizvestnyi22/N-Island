using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NIsland.Pages
{
    /// <summary>Короткие помощники, чтобы собирать интерфейс кодом.</summary>
    public static class UI
    {
        public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

        public static Style St(string key) => (Style)Application.Current.Resources[key];
        public static Brush Res(string key) => (Brush)Application.Current.Resources[key];
        public static Brush Dim => Res("DimBrush");
        public static Brush Faint => Res("FaintBrush");
        public static SolidColorBrush Hex(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex);

        public static TextBlock Text(string s = "", double size = 13, bool bold = false, Brush fg = null)
        {
            // мелкие подписи не мельче, чем читается с расстояния руки
            if (size < 12) size = Math.Min(12, size + 0.8);
            var t = new TextBlock
            {
                Text = s,
                FontSize = NIsland.Core.Looks.Px(size),
                FontWeight = bold ? FontWeights.SemiBold : NIsland.Core.Looks.Body,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (fg != null) t.Foreground = fg;
            return t;
        }

        /// <summary>Подпись, которая чуть уменьшается, если не помещается, — вместо многоточия на узкой плитке.</summary>
        public static Viewbox Fit(FrameworkElement el, HorizontalAlignment a = HorizontalAlignment.Left)
        {
            if (el is TextBlock t) t.TextTrimming = TextTrimming.None;
            return new Viewbox { StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, Child = el, HorizontalAlignment = a };
        }

        public static TextBlock Icon(string glyph, double size = 14, Brush fg = null)
        {
            var t = new TextBlock
            {
                Text = glyph,
                FontFamily = Icons,
                FontSize = size,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            if (fg != null) t.Foreground = fg;
            return t;
        }

        public static Button IconBtn(string glyph, Action click, double size = 15, double box = 32, string tip = null)
        {
            var b = new Button { Style = St("IconButton"), Content = glyph, FontSize = size, Width = box, Height = box, ToolTip = tip };
            if (tip != null) System.Windows.Automation.AutomationProperties.SetName(b, NIsland.Core.I18n.T(tip));   // иначе диктор прочтёт код значка
            if (click != null) b.Click += (_, __) => click();
            return b;
        }

        /// <summary>Кнопка для того, что не вернуть: первое нажатие переспрашивает, второе (за 3 секунды) делает.</summary>
        public static Button PillSure(string text, Action click, string tip = null)
        {
            Button b = null;
            bool armed = false;
            b = Pill(text, async () =>
            {
                if (armed) { armed = false; b.Content = NIsland.Core.I18n.T(text); b.ClearValue(Control.ForegroundProperty); click(); return; }
                armed = true;
                b.Content = NIsland.Core.I18n.T("Точно?");
                b.Foreground = Hex("#FF6961");
                await System.Threading.Tasks.Task.Delay(3000);
                if (armed) { armed = false; b.Content = NIsland.Core.I18n.T(text); b.ClearValue(Control.ForegroundProperty); }
            }, false, tip);
            return b;
        }

        public static Button Pill(object content, Action click, bool accent = false, string tip = null)
        {
            var b = new Button { Style = St(accent ? "AccentPill" : "PillButton"), Content = content, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            if (click != null) b.Click += (_, __) => click();
            return b;
        }

        static (string Key, Controls.Glider From, long Tick) _railMoved;

        /// <summary>
        /// Полоса вариантов: стеклянная капсула, внутри которой к выбранному переезжает «капля». Варианты — RadioButton в row;
        /// форма скруглений — как у кнопок («Форма кнопок» в настройках).
        /// </summary>
        public static Border Rail(Panel row, double height = 30, Action<RadioButton> pick = null)
        {
            var back = new Border { Background = Hex("#18FFFFFF"), CornerRadius = new CornerRadius(Core.Looks.ButtonRadius(height)), BorderBrush = Res("SoftRimBrush"), BorderThickness = new Thickness(1) };
            row.Margin = new Thickness(2);
            var glide = new Controls.Glider(row, null, Core.Looks.ButtonRadius(height - 4)) { Margin = new Thickness(0) };
            // не помещается — крутится колесом или мышью; подложка стоит на месте
            var roll = new Controls.SideScroll(glide, Controls.Glider.Room) { Margin = new Thickness(-Controls.Glider.Room) };
            string same = height + "|" + string.Join("|", row.Children.OfType<RadioButton>().Select(r => r.Content as string));
            void Place(bool slide)
            {
                var on = row.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
                glide.MoveTo(on, slide);
                roll.Reveal(on, slide);
            }
            foreach (var rb in row.Children.OfType<RadioButton>())
            {
                rb.Style = St("SegmentIn");
                rb.Checked += (_, __) =>
                {
                    _railMoved = (same, glide, Environment.TickCount64);
                    Place(true);
                    if (pick != null) glide.Then(() => pick(rb));
                };
            }
            row.SizeChanged += (_, __) => Place(false);
            row.Loaded += (_, __) =>
            {
                // выбор часто перестраивает страницу вместе с этой полосой — новая продолжает движение старой
                var (key, from, tick) = _railMoved;
                var on = row.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
                if (on != null && from != null && from != glide && key == same && Environment.TickCount64 - tick < 900) { _railMoved = default; glide.Continue(from, on); }
                else Place(false);
            };
            roll.SizeChanged += (_, __) => roll.Reveal(row.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true), false);
            return new Border { Height = height, HorizontalAlignment = HorizontalAlignment.Left, Child = new Grid().Add(back, roll) };
        }

        /// <summary>Готовый переключатель из пар «ключ — подпись».</summary>
        public static Border Tabs(IEnumerable<(string Key, string Title)> items, string current, Action<string> pick, double height = 28, double font = 11)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (key, title) in items)
            {
                row.Children.Add(new RadioButton { Content = title, IsChecked = key == current, FontSize = font, Tag = key });
            }
            return Rail(row, height, rb => pick((string)rb.Tag));
        }

        /// <summary>Строка списка: под курсором подсвечивается и показывает кнопки tools. pinned видна всегда.</summary>
        public static Border HoverRow(FrameworkElement body, Button pinned, params Button[] tools)
        {
            var hidden = Row(tools);
            hidden.Opacity = 0;
            var row = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 4, 4, 4), Background = Brushes.Transparent, MinHeight = 32 };
            row.Child = Grid("*,a,a").Add(body.VA(VerticalAlignment.Center), hidden.At(0, 1), pinned?.At(0, 2));
            Brush rest = Brushes.Transparent;
            row.MouseEnter += (_, __) => { rest = row.Background; row.Background = Hex("#1AFFFFFF"); Core.Motion.To(hidden, UIElement.OpacityProperty, 1, 140, Core.Motion.Out); };
            row.MouseLeave += (_, __) => { row.Background = rest; Core.Motion.To(hidden, UIElement.OpacityProperty, 0, 200, Core.Motion.Out); };
            return row;
        }

        /// <summary>Плитка-переключатель: значок и подпись; включённая — цветом акцента.</summary>
        public static Border Tile(object glyph, string name, bool on, Action click, string tip = null)
        {
            var t = new Border
            {
                CornerRadius = new CornerRadius(13), Margin = new Thickness(3), Padding = new Thickness(2, 6, 2, 6), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip, MinHeight = 48,
                Background = on ? Res("AccentBrush") : Hex("#12FFFFFF"), BorderBrush = Res("SoftRimBrush"), BorderThickness = new Thickness(1),
                Child = Col(glyph as FrameworkElement ?? Icon((string)glyph, 15), Fit(Text(name, 10.5), HorizontalAlignment.Center).M(2, 4, 2, 0)).VA(VerticalAlignment.Center),
            };
            t.OnAccent(on);
            if (!on) { t.MouseEnter += (_, __) => t.Background = Hex("#24FFFFFF"); t.MouseLeave += (_, __) => t.Background = Hex("#12FFFFFF"); }
            t.MouseLeftButtonUp += (_, e) => { click(); e.Handled = true; };
            return t;
        }

        /// <summary>Компактная кнопка: чипы и кнопки в подписи страницы.</summary>
        /// <summary>Выбранная кнопка — светлее остальных, без цвета.</summary>
        public static Button Chosen(this Button b, bool on)
        {
            if (on) { b.Background = Hex("#46FFFFFF"); b.FontWeight = FontWeights.SemiBold; }
            else { b.ClearValue(Control.BackgroundProperty); b.ClearValue(Control.FontWeightProperty); }
            return b;
        }
        public static Button Small(this Button b) { b.Padding = new Thickness(9, 3, 9, 4); b.FontSize = 11; return b; }
        public static TextBlock Wrap(this TextBlock t) { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        /// <summary>Сделать чуть позже — дать доиграть анимации нажатия.</summary>
        public static void After(int ms, Action act)
        {
            if (ms <= 0 || !Core.Motion.On) { act(); return; }
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, __) => { t.Stop(); act(); };
            t.Start();
        }

        /// <summary>Пустой экран страницы: значок, что здесь будет и что сделать. Одинаковый везде.</summary>
        public static StackPanel Empty(string glyph, string title, string text, UIElement action = null)
        {
            var disc = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = Hex("#16FFFFFF"), BorderBrush = Res("RimBrush"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, Child = Icon(glyph, 17, Hex("#D0FFFFFF")),
            };
            var halo = new NIsland.Controls.LiveArt(NIsland.Controls.LiveKind.Waves, 104, 104) { Value = 1, Energy = 0.05, Opacity = 0.55, Margin = new Thickness(0, -33, 0, -33) }.Tint(Colors.White, Color.FromRgb(0xA8, 0xBC, 0xD8));
            var p = Col(new Grid().Add(halo, disc), Text(title, 14.5, true).HA(HorizontalAlignment.Center).M(0, 6, 0, 0),
                text == null ? null : new TextBlock { Text = text, FontSize = 12, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 430, Margin = new Thickness(0, 2, 0, 0) },
                (action as FrameworkElement)?.HA(HorizontalAlignment.Center).M(0, 7, 0, 0));
            p.HorizontalAlignment = HorizontalAlignment.Center;
            return p;
        }

        /// <summary>Иконка + подпись внутри кнопки.</summary>
        public static StackPanel IconLabel(string glyph, string text, double size = 12)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(Icon(glyph, size));
            sp.Children.Add(Text(text, size).M(6, 0, 0, 0));
            return sp;
        }

        /// <summary>Текст, который вписал человек (задача, событие, привычка): переводчик интерфейса его не трогает.</summary>
        public static T Own<T>(this T e) where T : FrameworkElement { e.Tag = "no-translate"; return e; }

        public static TextBox Box(string hint, double width = double.NaN)
        {
            return new TextBox { Style = St("DarkBox"), Tag = hint, Width = width };
        }

        public static Slider Slider(double max = 1, bool glass = false) =>
            new() { Style = St(glass ? "GlassSlider" : "ThinSlider"), Minimum = 0, Maximum = max, VerticalAlignment = VerticalAlignment.Center };

        public static Grid Grid(string cols = null, string rows = null)
        {
            var g = new Grid();
            if (cols != null)
                foreach (var c in cols.Split(','))
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = Len(c.Trim()) });
            if (rows != null)
                foreach (var r in rows.Split(','))
                    g.RowDefinitions.Add(new RowDefinition { Height = Len(r.Trim()) });
            return g;
        }

        static GridLength Len(string s)
        {
            if (s == "a" || s == "auto") return GridLength.Auto;
            if (s.EndsWith("*")) return new GridLength(s == "*" ? 1 : double.Parse(s[..^1], System.Globalization.CultureInfo.InvariantCulture), GridUnitType.Star);
            return new GridLength(double.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
        }

        public static StackPanel Row(params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var i in items) if (i != null) sp.Children.Add(i);
            return sp;
        }

        public static StackPanel Col(params UIElement[] items)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var i in items) if (i != null) sp.Children.Add(i);
            return sp;
        }

        public static T At<T>(this T el, int row, int col, int colSpan = 1) where T : UIElement
        {
            System.Windows.Controls.Grid.SetRow(el, row);
            System.Windows.Controls.Grid.SetColumn(el, col);
            if (colSpan > 1) System.Windows.Controls.Grid.SetColumnSpan(el, colSpan);
            return el;
        }

        public static T M<T>(this T el, double l, double t, double r, double b) where T : FrameworkElement
        {
            el.Margin = new Thickness(l, t, r, b);
            return el;
        }

        public static T HA<T>(this T el, HorizontalAlignment a) where T : FrameworkElement { el.HorizontalAlignment = a; return el; }
        public static T VA<T>(this T el, VerticalAlignment a) where T : FrameworkElement { el.VerticalAlignment = a; return el; }

        public static Grid Add(this Grid g, params UIElement[] items)
        {
            foreach (var i in items) if (i != null) g.Children.Add(i);
            return g;
        }

        /// <summary>Карточка: ровная подложка и тихая кромка света.</summary>
        public static Border Card(UIElement child, double radius = 14, double pad = 10) =>
            new() { Background = Hex("#10FFFFFF"), BorderBrush = Res("SoftRimBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = new Thickness(pad), Child = child };

        public static TextBlock Tint(this TextBlock t, Brush b) { t.Foreground = b; return t; }
        public static void Show(this UIElement e, bool v) => e.Visibility = v ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>
        /// Автообновление экрана: пока элемент на экране и виден — раз в interval вызывает refresh. Запуски не накладываются,
        /// ошибка одного обновления пишется в журнал и не останавливает следующие, при закрытии экрана таймер останавливается.
        /// </summary>
        public static T Live<T>(this T owner, TimeSpan interval, Func<System.Threading.Tasks.Task> refresh, bool now = false) where T : FrameworkElement
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = interval };
            bool busy = false;
            int fails = 0;
            async void Run()
            {
                if (busy || !owner.IsVisible) return;
                var win = Window.GetWindow(owner);
                if (win != null && win.WindowState == WindowState.Minimized) return;
                busy = true;
                try { await refresh(); fails = 0; }
                catch (Exception e) { if (fails++ == 0) NIsland.Core.Log.Info("auto refresh: " + e.Message); }
                finally { busy = false; }
            }
            t.Tick += (_, __) => Run();
            owner.Loaded += (_, __) => { t.Start(); if (now) Run(); };
            owner.Unloaded += (_, __) => t.Stop();
            owner.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) t.Start(); else t.Stop(); };
            return owner;
        }

        /// <summary>Элемент с акцентным фоном: текст внутри тёмный, если акцент светлый (белый, жёлтый), иначе белый.</summary>
        public static T OnAccent<T>(this T el, bool on = true) where T : FrameworkElement
        {
            if (on) el.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "AccentTextBrush");
            else el.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty);
            return el;
        }
    }
}
