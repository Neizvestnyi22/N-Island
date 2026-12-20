using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland
{
    // 2.6: вид окна настроек — ровный фон, плавающая боковая панель с группами, поле поиска-капсула,
    // переключатели с переезжающим бегунком, слитные «− значение +». Ориентир по пропорциям — Glisse (Kelvin Zhang, MIT).
    public partial class SettingsWindow
    {
        // ------------------------------------------------------------------
        //  Фон, панель, живые настройки вида
        // ------------------------------------------------------------------

        readonly SolidColorBrush _bg = new(Colors.Black), _side = new(Colors.Black);

        void ApplyOpacity()
        {
            byte a = (byte)(255 * Math.Clamp(S.SettingsOpacity / 100.0, 0.5, 1));
            Color With(Color c) => Color.FromArgb(a, c.R, c.G, c.B);
            _bg.Color = With(Looks.Bg);
            _side.Color = With(Looks.Side);
        }

        void OnLook(string name)
        {
            switch (name)
            {
                case nameof(Settings.SettingsOpacity):
                case nameof(Settings.WindowTheme): ApplyOpacity(); break;
                case nameof(Settings.UiFont): FontFamily = Looks.Font; break;
                case nameof(Settings.NavIcons):
                    FillNav();
                    if (_navItems["about"] is { Tag: Section a, Child: Grid g }) { g.Children.RemoveAt(0); g.Children.Insert(0, NavIcon(a)); }
                    Filter(_query); MarkNav();
                    break;
                case nameof(Settings.ButtonShape):
                case nameof(Settings.Density):
                    // форма и отступы берутся при сборке страницы — собираем её заново, когда бегунок переключателя доедет
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
                    t.Tick += (_, __) => { t.Stop(); if (IsLoaded) Open(_current, true); };
                    t.Start();
                    break;
            }
        }

        // ------------------------------------------------------------------
        //  Боковая панель
        // ------------------------------------------------------------------

        static readonly (string Title, string[] Keys)[] MainGroups =
        {
            ("Остров", new[] { "general", "appearance", "modes", "custom", "mascot", "opacity", "display", "ring", "hud", "sounds", "language" }),
            ("Музыка", new[] { "music", "eq", "visual" }),
            ("ИИ", new[] { "ai", "agents", "mcp" }),
            ("Связь", new[] { "calls", "hub", "vpn" }),
            ("Страницы", new[] { "weather", "timer", "pomodoro", "todo", "calendar", "water", "prayer", "clip", "shelf", "launcher", "spotlight" }),
            ("Система", new[] { "maint", "dedupe", "windows" }),
        };

        static readonly (string Title, string[] Keys)[] CenterGroups =
        {
            ("Состояние", new[] { "overview", "health", "system", "activity", "track" }),
            ("Защита", new[] { "av", "privacy", "osint" }),
            ("Порядок", new[] { "clean", "files", "apps" }),
            ("Скорость", new[] { "perf", "optimize", "power" }),
            ("Сеть", new[] { "net", "wifi" }),
            ("Windows", new[] { "tune", "fix", "auto" }),
        };

        readonly TextBlock _noMatch = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 6, 8, 0), Visibility = Visibility.Collapsed };

        void FillNav()
        {
            _nav.Children.Clear();
            var left = _sections.ToList();
            foreach (var (title, keys) in _center ? CenterGroups : MainGroups)
            {
                var items = keys.Select(k => left.FirstOrDefault(s => s.Key == k)).Where(s => s != null).ToList();
                if (items.Count == 0) continue;
                _nav.Children.Add(UI.Text(title, 11.5, false, UI.Dim).M(8, _nav.Children.Count == 0 ? 2 : 14, 8, 4));
                foreach (var s in items) { _nav.Children.Add(NavItem(s)); left.Remove(s); }
            }
            foreach (var s in left) _nav.Children.Add(NavItem(s));   // раздел забыли внести в группу — он всё равно виден
            _noMatch.Text = "Ничего не нашлось. Попробуй другое слово";
            _noMatch.Foreground = UI.Dim;
            _nav.Children.Add(_noMatch);
        }

        static readonly FontFamily SymbolFont = new("Segoe UI Symbol");

        static FrameworkElement NavIcon(Section s)
        {
            bool tile = S.NavIcons == "tile";
            var t = new TextBlock
            {
                Text = s.Glyph, FontFamily = s.Font != null ? SymbolFont : UI.Icons, FontSize = tile ? 12 : 15,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White,
            };
            if (tile) return new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = UI.Hex(s.Color), Child = t };
            if (S.NavIcons == "color") t.Foreground = UI.Hex(s.Color);
            else if (S.NavIcons == "mono") t.Foreground = UI.Hex("#B8FFFFFF");
            else t.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            return new Grid { Width = 20, Height = 20, Children = { t } };
        }

        Border NavItem(Section s)
        {
            var text = UI.Text(s.Title, 13).M(9, 0, 0, 0);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            var b = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 5, 8, 5), Margin = new Thickness(0, 1, 0, 1), MinHeight = 30,
                Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = s,
                Child = UI.Grid("a,*").Add(NavIcon(s), text.At(0, 1)),
            };
            b.MouseEnter += (_, __) => { if (_current != s.Key) b.Background = UI.Hex("#12FFFFFF"); };
            b.MouseLeave += (_, __) => { if (_current != s.Key) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (_, e) => { Open(s.Key); e.Handled = true; };
            _navItems[s.Key] = b;
            return b;
        }

        void MarkNav()
        {
            foreach (var (k, b) in _navItems) b.Background = k == _current ? UI.Hex("#26FFFFFF") : Brushes.Transparent;
        }

        // ------------------------------------------------------------------
        //  Поиск: капсула с лупой, подсказкой клавиши и крестиком
        // ------------------------------------------------------------------

        TextBox _search;

        internal string[] SectionKeys => _sections.Select(s => s.Key).Append("about").Distinct().ToArray();
        internal FrameworkElement PageRoot => _body.Content as FrameworkElement;

        UIElement SearchBox()
        {
            var box = _search = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center, Template = BareBox(), FocusVisualStyle = null,
            };
            box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "AccentBrush");
            var hint = UI.Text("Поиск", 13, false, UI.Hex("#80FFFFFF")).VA(VerticalAlignment.Center).M(2, 0, 0, 0);
            hint.IsHitTestVisible = false;
            var key = new Border
            {
                CornerRadius = new CornerRadius(5), Background = UI.Hex("#16FFFFFF"), BorderBrush = UI.Hex("#24FFFFFF"), BorderThickness = new Thickness(1), Height = 19,
                Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = new TextBlock { Text = "Ctrl F", FontSize = 10.5, Foreground = UI.Hex("#90FFFFFF"), VerticalAlignment = VerticalAlignment.Center },
            };
            var clear = UI.IconBtn("\uE711", () => { box.Text = ""; box.Focus(); }, 9, 20, "Очистить");
            clear.Visibility = Visibility.Collapsed;
            var rail = new Border
            {
                Height = 32, CornerRadius = new CornerRadius(Looks.ButtonRadius(32)), Background = UI.Hex("#16FFFFFF"), BorderThickness = new Thickness(1), BorderBrush = UI.Hex("#10FFFFFF"),
                Padding = new Thickness(11, 0, 7, 0), Margin = new Thickness(0, 0, 0, 10), Cursor = Cursors.IBeam,
                Child = UI.Grid("a,*,a").Add(UI.Icon("\uE721", 13, UI.Hex("#90FFFFFF")).M(0, 0, 8, 0), hint.At(0, 1), box.At(0, 1), key.At(0, 2), clear.At(0, 2)),
            };
            rail.MouseLeftButtonDown += (_, e) => { box.Focus(); e.Handled = true; };
            box.GotKeyboardFocus += (_, __) => rail.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            box.LostKeyboardFocus += (_, __) => rail.BorderBrush = UI.Hex("#10FFFFFF");
            box.TextChanged += (_, __) =>
            {
                bool any = box.Text.Length > 0;
                hint.Show(!any); key.Show(!any); clear.Show(any);
                Filter(box.Text.Trim());
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    var first = _nav.Children.OfType<Border>().FirstOrDefault(b => b.Visibility == Visibility.Visible);
                    if (first?.Tag is Section s) Open(s.Key);
                }
                else if (e.Key == Key.Escape && box.Text != "") { box.Text = ""; e.Handled = true; }
            };
            // Ctrl+F — в любой раскладке, «/» — как на сайтах, если сейчас не вводят текст
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { box.Focus(); box.SelectAll(); e.Handled = true; }
            };
            PreviewTextInput += (_, e) =>
            {
                if (e.Text == "/" && Keyboard.FocusedElement is not TextBoxBase and not PasswordBox) { box.Focus(); e.Handled = true; }
            };
            return rail;
        }

        static ControlTemplate BareBox()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
            host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            t.VisualTree = host;
            return t;
        }

        // ------------------------------------------------------------------
        //  Выбранная карточка
        // ------------------------------------------------------------------

        /// <summary>Рамка выбора цветом акцента: сама меняется вместе с ним.</summary>
        static Border Mark(Border card, bool on, double width = 2)
        {
            card.BorderThickness = new Thickness(width);
            if (on) card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            else card.BorderBrush = UI.Hex("#10FFFFFF");
            return card;
        }

        // ------------------------------------------------------------------
        //  Переключатель из нескольких вариантов
        // ------------------------------------------------------------------

        static UIElement Seg(string prop, params (object Value, string Label)[] opts)
        {
            var p = P(prop);
            string group = prop + Guid.NewGuid().ToString("N");
            // длинный список в одну полосу не помещается — показываем чипами в несколько рядов под названием
            // не влезает рядом с названием, но влезает под ним — полоса на отдельной строке
            double w = opts.Sum(o => I18n.T(o.Label).Length * 7.2 + 25);
            bool many = w > 560, below = w > 330;
            Panel row = many ? new WrapPanel() : new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (val, label) in opts)
            {
                var v = val;
                var rb = new RadioButton { Style = UI.St(many ? "Segment" : "SegmentIn"), Content = label, GroupName = group, IsChecked = Equals(p.GetValue(S), v), Tag = v };
                if (many) { rb.Margin = new Thickness(0, 0, 4, 4); }
                rb.Checked += (_, __) => { if (!Equals(p.GetValue(S), v)) p.SetValue(S, v); };
                row.Children.Add(rb);
            }
            // поменяли из острова или трея — переключатель тоже переедет
            Follow(row, prop, () => { foreach (RadioButton rb in row.Children) rb.IsChecked = Equals(p.GetValue(S), rb.Tag); });
            if (many) { row.Tag = "wide"; return row; }

            var rail = UI.Rail(row);
            if (below) rail.Tag = "wide";
            return rail;
        }

        // ------------------------------------------------------------------
        //  «− значение +»
        // ------------------------------------------------------------------

        static readonly Settings Defaults = new();

        static ControlTemplate HalfTemplate(bool left)
        {
            double r = Looks.ButtonRadius(30);
            var t = new ControlTemplate(typeof(ButtonBase));
            var bd = new FrameworkElementFactory(typeof(Border)) { Name = "bd" };
            bd.SetValue(Border.CornerRadiusProperty, left ? new CornerRadius(r, 3, 3, r) : new CornerRadius(3, r, r, 3));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            t.VisualTree = bd;
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, UI.Hex("#1CFFFFFF"), "bd"));
            var press = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Border.BackgroundProperty, UI.Hex("#34FFFFFF"), "bd"));
            t.Triggers.Add(hover); t.Triggers.Add(press);
            return t;
        }

        /// <summary>Одна капсула: кнопка, значение, кнопка. Удержание кнопки повторяет нажатие.</summary>
        static Border Joined(string leftGlyph, TextBlock label, string rightGlyph, Action back, Action forward, bool repeat = true)
        {
            ButtonBase Half(string glyph, Action act, bool left)
            {
                ButtonBase b = repeat ? new RepeatButton { Delay = 420, Interval = 70 } : new Button();
                b.Template = HalfTemplate(left); b.Width = 30; b.Height = 28; b.Content = UI.Icon(glyph, 10, Brushes.White); b.Cursor = Cursors.Hand; b.Focusable = false;
                b.Click += (_, __) => act();
                return b;
            }
            label.TextAlignment = TextAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(6, 0, 6, 0);
            return new Border
            {
                Background = UI.Hex("#1CFFFFFF"), CornerRadius = new CornerRadius(Looks.ButtonRadius(30)), Padding = new Thickness(1), Height = 30, HorizontalAlignment = HorizontalAlignment.Right,
                Child = UI.Row(Half(leftGlyph, back, true), label, Half(rightGlyph, forward, false)),
            };
        }

        static UIElement Stepper(string prop, int min, int max, int step, Func<int, string> fmt, Action after = null)
        {
            var p = P(prop);
            var label = UI.Text("", 13, true);
            label.MinWidth = 60;
            void Upd() => label.Text = fmt((int)p.GetValue(S));
            void Put(int v)
            {
                v = Math.Clamp(v, min, max);
                if (v == (int)p.GetValue(S)) return;
                p.SetValue(S, v);
                Upd();
                after?.Invoke();
            }
            void Change(int d) => Put((int)p.GetValue(S) + d);
            Upd();
            Follow(label, prop, Upd);   // поменяли из острова — значение в окне тоже обновится
            label.Background = Brushes.Transparent;
            // Колесо меняет значение, только если курсор уже полсекунды стоит на числе: иначе при прокрутке страницы
            // настройки, проезжавшие под курсором, менялись сами.
            var since = DateTime.MaxValue;
            label.MouseEnter += (_, __) => since = DateTime.Now;
            label.MouseWheel += (_, e) =>
            {
                if (DateTime.Now - since < TimeSpan.FromMilliseconds(500)) { since = DateTime.Now; return; }
                Change(e.Delta > 0 ? step : -step); e.Handled = true;
            };
            label.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Put((int)p.GetValue(Defaults)); e.Handled = true; };
            label.Cursor = Cursors.Hand;
            label.ToolTip = I18n.T("Колесо мыши — изменить, двойной щелчок — вернуть исходное");
            return Joined("\uE949", label, "\uE710", () => Change(-step), () => Change(step));
        }

        // ------------------------------------------------------------------
        //  Тема окон
        // ------------------------------------------------------------------

        UIElement ThemePicker()
        {
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -8, 8) };
            foreach (var th in Looks.Themes)
            {
                var theme = th;
                Border Line(double w, double o) => new() { Width = w, Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, Opacity = o, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 5) };
                var pill = new Border { Width = 22, Height = 10, CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Right };
                pill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                var preview = new Border
                {
                    Height = 62, CornerRadius = new CornerRadius(8), Background = UI.Hex(th.Bg), BorderBrush = UI.Hex("#1CFFFFFF"), BorderThickness = new Thickness(1),
                    Child = UI.Grid("44,*").Add(
                        new Border { Margin = new Thickness(5), CornerRadius = new CornerRadius(5), Background = UI.Hex(th.Side), Child = UI.Col(Line(22, 0.5), Line(16, 0.25), Line(20, 0.25)).M(5, 7, 4, 0) },
                        UI.Grid("*,a").M(5, 11, 9, 0).Add(UI.Col(Line(46, 0.6), Line(34, 0.25), Line(40, 0.25)), pill.VA(VerticalAlignment.Top).At(0, 1)).At(0, 1)),
                };
                var card = Mark(new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Background = UI.Hex("#0CFFFFFF"),
                    Child = UI.Col(preview, UI.Text(th.Name, 12.5, true).M(3, 7, 0, 2)),
                }, Looks.Theme == th);
                card.MouseLeftButtonUp += (_, __) =>
                {
                    S.WindowTheme = theme.Key;
                    foreach (Border b in grid.Children) Mark(b, b == card);
                };
                grid.Children.Add(card);
            }
            return grid;
        }
    }
}
