using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;
using WinForms = System.Windows.Forms;

namespace NIsland
{
    /// <summary>Настройки в стиле macOS: слева разделы с цветными иконками, справа карточки.</summary>
    public partial class SettingsWindow : Window
    {
        static Settings S => Store.Settings;

        record Section(string Key, string Title, string Glyph, string Color, Func<UIElement> Build, string Font = null);

        readonly List<Section> _sections;
        readonly StackPanel _nav = new();
        readonly ContentControl _body = new();
        readonly ScrollViewer _scroll;
        readonly Dictionary<string, Border> _navItems = new();
        string _current;
        /// <param name="only">Отдельное окно с несколькими разделами центра, например «Защита».</param>
        public SettingsWindow(bool center = false, string title = null, params string[] only)
        {
            _center = center;
            ApplyOpacity();
            System.ComponentModel.PropertyChangedEventHandler h = (_, e) =>
            {
                Dispatcher.BeginInvoke(new Action(() => OnLook(e.PropertyName)));
            };
            S.PropertyChanged += h;
            Closed += (_, __) => { _gone = true; S.PropertyChanged -= h; };
            // поле ввода фиксирует значение при потере фокуса — уводим фокус перед закрытием, чтобы ничего не потерялось
            Closing += (_, __) => CommitField();
            // кнопки намеренно не забирают фокус, поэтому сами поля о клике мимо не узнают — сообщаем им
            PreviewMouseLeftButtonDown += (_, e) => CommitField(e.OriginalSource as DependencyObject);
            Title = title ?? (center ? "N-Island — центр управления ноутбуком" : "N-Island — настройки");
            Width = center ? 960 : 860;
            Height = center ? 700 : 650;
            WindowStyle = WindowStyle.None;
            // не AllowsTransparency: такое окно Windows копирует целиком на каждый кадр, и анимации в нём дёргаются
            Background = Brushes.Transparent;
            SourceInitialized += (_, __) => Native.GlassSheet(this);
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Foreground = Brushes.White;
            Looks.Dress(this);
            UseLayoutRounding = true;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/island.ico")); } catch { }

            _sections = center ? CenterSections() : new List<Section>
            {
                new("general", "Основные", "", "#8E8E93", General),
                new("ai", "ИИ", "", "#BF5AF2", AiSec),
                new("voice", "Голос и агент", "\uE720", "#8E8E93", VoiceSec),
                new("agents", "ИИ-агенты", "", "#D97757", AgentsSec),
                new("plugins", "Плагины", "\uEA86", "#30B0C7", PluginsSec),
                new("linux", "Компьютер агента", "\uE977", "#5E8C6A", LinuxSec),
                new("mcp", "MCP для агентов", "", "#7D5BED", McpSec),
                new("modes", "Режимы и стиль", "", "#5E5CE6", ModesSec),
                new("appearance", "Внешний вид", "", "#636366", Appearance),
                new("custom", "Кастомизация", "\uE70F", "#FF375F", CustomSec),
                new("mascot", "Персонаж", "\uE76E", "#FFB020", MascotSec),
                new("fonts", "Шрифты и текст", "\uE8D2", "#FF9F0A", FontsSec),
                new("opacity", "Прозрачность", "", "#64D2FF", OpacitySec),
                new("maint", "Обслуживание", "", "#30D158", MaintSec),
                new("ring", "Кольцо статуса", "◎", "#30D158", Ring, "Segoe UI Symbol"),
                new("display", "Экран", "", "#0A84FF", Display),
                new("music", "Музыка и тексты", "", "#FF375F", Music),
                new("eq", "Эквалайзер", "\uE9E9", "#FF9F0A", EqSec),
                new("visual", "Визуализатор", "\uE9D9", "#BF5AF2", VizSec),
                new("calls", "Звонки и уведомления", "", "#30D158", Calls),
                new("clip", "Буфер и заметки", "", "#5E5CE6", ClipSec),
                new("weather", "Погода и часы", "", "#0A84FF", WeatherSec),
                new("timer", "Таймер и здоровье", "", "#FF9F0A", TimerSec),
                new("launcher", "Запуск", "\uE71D", "#FF375F", LauncherSec),
                new("todo", "Задачи", "", "#34C759", Todo),
                new("calendar", "Календарь", "", "#FF453A", Calendar),
                new("pomodoro", "Помодоро", "", "#FF6B35", Pomodoro),
                new("water", "Вода", "\uEB42", "#0A84FF", WaterSec),
                new("prayer", "Намаз", "", "#2EC4B6", Prayer),
                new("shelf", "Полка", "", "#FFB800", Shelf),
                new("sounds", "Звуки", "\uEA8F", "#FF9F0A", SoundsSec),
                new("hub", "Интеграции", "", "#32ADE6", HubSec),
                new("vpn", "VPN", "", "#30B0C7", VpnSec),
                new("spotlight", "Быстрый поиск", "", "#AF52DE", SpotlightSec),
                new("dedupe", "Без дублей", "", "#FF9500", DedupeSec),
                new("windows", "Windows", "\uE770", "#0078D4", WindowsSec),
                new("language", "Язык", "", "#0A84FF", LanguageSec),
                new("hud", "HUD и клавиатура","", "#64D2FF", Hud),
            };
            if (only is { Length: > 0 }) _sections = only.Select(k => _sections.First(x => x.Key == k)).ToList();

            // каркас
            var root = new Border { CornerRadius = new CornerRadius(20), Background = _bg, BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), Margin = new Thickness(14) };
            var grid = UI.Grid("244,*");

            var side = new Border { Background = _side, CornerRadius = new CornerRadius(14), Margin = new Thickness(8, 8, 4, 8), BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1) };
            Grid.SetColumnSpan(_wall, 2);
            grid.Children.Add(_wall);
            var sideDock = new DockPanel { Margin = new Thickness(10, 10, 5, 8) };
            var lights = UI.Row(Light("#FF5F57", Close, "Закрыть"), Light("#FEBC2E", () => WindowState = WindowState.Minimized, "Свернуть").M(2, 0, 0, 0));
            lights.Margin = new Thickness(0, 0, 0, 9);
            DockPanel.SetDock(lights, Dock.Top);
            var about = center ? NavItem(new Section("about", "Как пользоваться", "", "#8E8E93", CenterHelp))
                               : NavItem(new Section("about", "О программе","", "#8E8E93", About));
            DockPanel.SetDock(about, Dock.Bottom);
            sideDock.Children.Add(lights);
            var search = SearchBox();
            DockPanel.SetDock(search, Dock.Top);
            ((FrameworkElement)search).Margin = new Thickness(0, 0, 4, 8);
            about.Margin = new Thickness(0, 6, 4, 0);
            sideDock.Children.Add(search);
            sideDock.Children.Add(about);
            // «капля» под выбранным разделом лежит под списком и прокручивается вместе с ним
            sideDock.Children.Add(new ScrollViewer { Content = new Border { Margin = new Thickness(0, 0, 4, 0), Child = _drop = new Controls.Glider(_nav, null, 9, 0.15) { Eager = true } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            FillNav();
            _nav.SizeChanged += (_, __) => MarkNav(false);
            side.Child = sideDock;
            side.MouseLeftButtonDown += Drag;

            _scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 6, 12) };
            var right = new Grid { Background = Brushes.Transparent }.Add(_scroll);
            right.MouseLeftButtonDown += Drag;
            grid.Add(side, right.At(0, 1));
            root.Child = grid;
            // Тень — отдельным неподвижным слоем ПОД содержимым, а не эффектом на нём: окно прозрачное (layered) и рисуется
            // программно, и эффект на корне заставлял пересчитывать размытие всего окна на любую мелочь внутри —
            // это давало 25–35 % ядра, пока окно открыто и играет музыка.
            var shadow = new Border
            {
                CornerRadius = new CornerRadius(20), Margin = new Thickness(14), Background = Brushes.Black, IsHitTestVisible = false,
                Effect = S.LiteMode ? null : new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.45, RenderingBias = RenderingBias.Performance },
                CacheMode = new BitmapCache(),
            };
            // тень видна только снаружи окна: иначе чёрная подложка просвечивала бы сквозь полупрозрачный фон
            shadow.SizeChanged += (_, e) =>
            {
                var inner = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 20, 20);
                var outer = new RectangleGeometry(new Rect(-60, -60, e.NewSize.Width + 120, e.NewSize.Height + 120));
                var clip = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
                clip.Freeze();
                shadow.Clip = clip;
            };
            var frame = new Grid();
            frame.Children.Add(shadow);
            frame.Children.Add(root);
            Content = frame;

            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            // открываемся там, где закрыли в прошлый раз
            var last = center ? S.LastCenterSection : S.LastSettingsSection;
            Open(!string.IsNullOrEmpty(last) && _sections.Any(x => x.Key == last) ? last : center ? "overview" : "appearance");
            Closed += (_, __) => _live?.Stop();
        }

        void Drag(object s, MouseButtonEventArgs e)
        {
            if (e.Handled || e.ButtonState != MouseButtonState.Pressed || IsInteractive(e.OriginalSource as DependencyObject)) return;
            try { DragMove(); } catch { }
        }

        /// <summary>Нажали на кнопку, поле, переключатель или карточку — окно не тащим, чтобы клик дошёл.</summary>
        static bool IsInteractive(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase
                    or System.Windows.Controls.Primitives.Thumb or System.Windows.Controls.Primitives.ScrollBar) return true;
                if (d is FrameworkElement fe && fe.Cursor == Cursors.Hand) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        /// <summary>«Светофор» как в macOS. Клик ловим на нажатии и гасим событие —
        /// иначе его перехватывает перетаскивание окна (DragMove), и кнопка не срабатывает.</summary>
        static FrameworkElement Light(string color, Action click, string tip)
        {
            var dot = new Ellipse { Width = 13, Height = 13, Fill = UI.Hex(color) };
            var hit = new Grid { Width = 22, Height = 22, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip };
            hit.Children.Add(dot);
            hit.MouseEnter += (_, __) => dot.Opacity = 0.75;
            hit.MouseLeave += (_, __) => dot.Opacity = 1;
            hit.PreviewMouseLeftButtonDown += (_, a) => { a.Handled = true; click(); };
            return hit;
        }

        public string CurrentSection => _current;

        /// <summary>Щелчок по разделу: капля трогается сразу, страница строится, пока она едет.</summary>
        internal void Pick(string key)
        {
            _current = key;
            MarkNav();
            if (_drop == null) Open(key); else _drop.Then(() => { if (!_gone) Open(key); });
        }
        bool _gone;

        public void Open(string key, bool stay = false)
        {
            // чат ведёт сразу на нужную вкладку
            if (!_center && key is "slip" or "aiagent" or "aimem") { _voiceTab = key switch { "slip" => "slip", "aiagent" => "agent", _ => "memory" }; key = "voice"; }
            CommitField();   // недописанное поле прежней страницы сохраняется, а не пропадает
            double at = stay ? _scroll.VerticalOffset : 0;
            var s = _sections.FirstOrDefault(x => x.Key == key) ?? (key == "about" ? (Section)_navItems["about"].Tag : _sections[0]);
            _current = s.Key;
            if (s.Key != "about") { if (_center) S.LastCenterSection = s.Key; else S.LastSettingsSection = s.Key; }
            MarkNav();
            var page = new StackPanel { Margin = new Thickness(26, 8, 22, 26) };
            var title = UI.Text(s.Title, 28, true).M(1, 4, 0, 0);
            title.FontFamily = (FontFamily)Application.Current.Resources["DisplayFont"];
            page.Children.Add(title);
            var lead = Leads.GetValueOrDefault((_center ? "center." : "") + s.Key);
            if (lead != null) page.Children.Add(new TextBlock { Text = lead, FontSize = 13.5, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 3, 30, 0) });
            var build = s.Build();
            page.Children.Add(new Border { Child = build, Margin = new Thickness(0, 18, 0, 0) });
            _body.Content = page;
            if (stay) { _scroll.ScrollToVerticalOffset(at); return; }
            _scroll.ScrollToTop();
            RevealMatch();
            // страница проявляется целиком: очередь из десятка полупрозрачных карточек отнимала бы кадры у капли
            Motion.Enter(page, 0, 12, 320);
        }

        // ------------------------------------------------------------------
        //  Помощники: карточки, строки, контролы с привязкой к настройкам
        // ------------------------------------------------------------------

        static StackPanel Panel(params UIElement[] items) => UI.Col(items);

        /// <summary>Свёрнутая часть страницы: строится, только когда её открыли.</summary>
        static UIElement Fold(string title, string count, Func<UIElement> make)
        {
            var box = new StackPanel();
            var arrow = UI.Icon("\uE70D", 11).Tint(UI.Dim);
            var head = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(4, 8, 4, 8), Child = UI.Row(UI.Text(title, 13, true), UI.Own(UI.Text(count, 12).Tint(UI.Dim)).M(8, 0, 8, 0), arrow) };
            head.MouseLeftButtonUp += (_, __) =>
            {
                if (box.Children.Count == 0) { box.Children.Add(make()); arrow.Text = "\uE70E"; }
                else { box.Children.Clear(); arrow.Text = "\uE70D"; }
            };
            return UI.Col(head, box);
        }

        static UIElement Group(string label, params UIElement[] rows)
        {
            rows = rows.Where(r => r != null).ToArray();   // необязательные строки (зависят от состояния) передаются как null
            var list = new StackPanel();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) list.Children.Add(Divider(rows[i]));
                list.Children.Add(rows[i]);
            }
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
            if (label != null) sp.Children.Add(Label(label));
            sp.Children.Add(UI.Card(list, 16, 0));
            return sp;
        }

        static TextBlock Label(string text) => UI.Text(text, 12, true, UI.Dim).M(14, 0, 0, 7);

        /// <summary>Линия над строкой. Пока строка пустая (результат проверки ещё не появился) — линии тоже нет.</summary>
        static Border Divider(UIElement below)
        {
            var line = new Border { Height = 1, Background = UI.Hex("#0FFFFFFF"), Margin = new Thickness(14, 0, 14, 0) };
            if (below is FrameworkElement fe)
            {
                void Upd() => line.Visibility = fe.Visibility == Visibility.Visible && !(fe is Panel { Children.Count: 0 }) && !(fe.IsLoaded && fe.ActualHeight < 2) ? Visibility.Visible : Visibility.Collapsed;
                Upd();
                fe.SizeChanged += (_, __) => Upd();
                fe.IsVisibleChanged += (_, __) => Upd();
            }
            return line;
        }

        internal static UIElement Row(string title, string desc, UIElement control)
        {
            if (control is FrameworkElement { Tag: "wide" }) return Wide(title, desc, control);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, FontSize = Looks.Px(13.5), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(desc))
                text.Children.Add(new TextBlock { Text = desc, FontSize = Looks.Px(12), Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            var g = UI.Grid("*,a").M(14, Looks.RowPad, 14, Looks.RowPad).Add(text);
            if (control is FrameworkElement fe)
            {
                fe.VerticalAlignment = VerticalAlignment.Center;
                fe.Margin = new Thickness(16, 0, 0, 0);
                g.Add(fe.At(0, 1));
            }
            return g;
        }

        static TextBlock Note(string text) => new TextBlock
        {
            Text = text, FontSize = Looks.Px(12), Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, -8, 4, 16),
        };

        static PropertyInfo P(string name) => typeof(Settings).GetProperty(name);

        internal static CheckBox Toggle(string prop)
        {
            var c = new CheckBox { Style = UI.St("Switch") };
            c.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(prop) { Source = S, Mode = BindingMode.TwoWay });
            return c;
        }

        /// <summary>Поле, в котором печатали, теряет фокус — и этим сохраняет значение. clicked — куда нажали: в само поле и в прокрутку не считается.</summary>
        internal void CommitField(DependencyObject clicked = null)
        {
            if (FocusManager.GetFocusedElement(this) is not FrameworkElement at || at is not (TextBox or PasswordBox) || at == _search) return;
            for (var d = clicked; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d == at || d is System.Windows.Controls.Primitives.ScrollBar) return;
            FocusManager.SetFocusedElement(this, this);
        }

        /// <summary>Поле с проверкой: понятное значение сохраняется в едином виде, непонятное возвращается к прежнему — с объяснением почему.</summary>
        internal static TextBox Checked(string prop, double width, Func<string, (string Value, string Error)> fix, string hint = "", Action after = null)
        {
            var p = P(prop);
            string Now() => (string)p.GetValue(S) ?? "";
            TextBox t = null;
            t = Field(Now(), width, v =>
            {
                if (v.Trim() == Now().Trim()) return;
                var (ok, error) = fix(v);
                if (error != null)
                {
                    t.Text = Now();
                    App.Island?.Toast("\uE7BA", "Не сохранено", error);
                    return;
                }
                t.Text = ok;
                if (ok == Now()) return;
                p.SetValue(S, ok);
                after?.Invoke();
            }, hint);
            Follow(t, prop, () => { if (!t.IsKeyboardFocused) t.Text = Now(); });
            return t;
        }

        static TextBox Input(string prop, double width = 180, Action after = null)
        {
            var t = UI.Box("", width);
            t.SetBinding(TextBox.TextProperty, new Binding(prop) { Source = S, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { t.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); after?.Invoke(); } };
            t.LostFocus += (_, __) => after?.Invoke();
            return t;
        }

        /// <summary>Многострочное поле, привязанное к настройке.</summary>
        static TextBox InputMulti(string prop, double height = 90, string hint = "")
        {
            var t = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12.5, Template = Ago.PlainBox(), Tag = hint,
            };
            t.SetBinding(TextBox.TextProperty, new Binding(prop) { Source = S, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            return t;
        }

        static TextBox Field(string value, double width = 220, Action<string> commit = null, string hint = "")
        {
            var t = UI.Box(hint, width);
            t.Text = value ?? "";
            if (commit != null)
            {
                t.LostFocus += (_, __) => commit(t.Text);
                t.KeyDown += (_, e) => { if (e.Key == Key.Enter) commit(t.Text); };
            }
            return t;
        }

        /// <summary>Город вписали — сразу говорим, что нашлось: опечатку видно здесь, а не завтра по чужой погоде.</summary>
        static async System.Threading.Tasks.Task CityCheck()
        {
            var w = await WeatherService.Get(true);
            if (w != null && WeatherService.LastError == null) App.Island?.Toast("\uE753", w.City, Wx.T(w.Temp) + " · " + I18n.T(WeatherService.Describe(w.Code).Text));
            else App.Island?.Toast("\uE7BA", "Погода не загрузилась", WeatherService.LastError ?? "Проверь название города");
        }

        internal static UIElement Wide(string title, string desc, UIElement control)
        {
            var sp = new StackPanel { Margin = new Thickness(14, Looks.RowPad, 14, Looks.RowPad) };
            if (!string.IsNullOrEmpty(title)) sp.Children.Add(new TextBlock { Text = title, FontSize = Looks.Px(13.5), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(desc)) sp.Children.Add(new TextBlock { Text = desc, FontSize = Looks.Px(12), Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (control == null) return sp;
            if (control is FrameworkElement fe) { fe.Margin = new Thickness(0, sp.Children.Count > 0 ? 8 : 0, 0, 0); Lead(fe); }
            sp.Children.Add(control);
            return sp;
        }

        /// <summary>Содержимое широкой строки — от левого края; поля без заданной ширины занимают всю строку.</summary>
        static void Lead(FrameworkElement fe)
        {
            if (fe is StackPanel { Orientation: Orientation.Vertical } col)
            {
                col.HorizontalAlignment = HorizontalAlignment.Stretch;
                foreach (var c in col.Children.OfType<FrameworkElement>()) Lead(c);
            }
            else if (fe is TextBlock or ScrollViewer or WrapPanel or Grid or DockPanel || (fe is TextBox && double.IsNaN(fe.Width))) fe.HorizontalAlignment = HorizontalAlignment.Stretch;
            else fe.HorizontalAlignment = HorizontalAlignment.Left;
        }

        // ------------------------------------------------------------------
        //  Разделы
        // ------------------------------------------------------------------

        UIElement General() => Panel(
            Group(null,
                Row("Запуск вместе с Windows", "Чёлка появляется сразу после входа в систему", Toggle(nameof(Settings.StartWithWindows))),
                Row("Состояние автозагрузки", AutoStart.Status(), UI.Pill("Проверить", () => { AutoStart.Apply(S.StartWithWindows); Open("general"); }, false,
                    "Перезаписать запись автозагрузки и включить её, если Windows её отключила")),
                Row("Горячие клавиши", "Ctrl+Alt+N — чёлка, A — ИИ, L — центр управления, H — скрыть, D — не беспокоить, C — пипетка, V — буфер, T — перевод", Toggle(nameof(Settings.Hotkey))),
                Row("Центр управления ноутбуком", "Глубокая очистка, защита от слежки, питание, сеть, программы и исправления — с объяснениями для новичков",
                    UI.Pill("Открыть", () => App.ShowCenter(), true)),
                Row("Звуки", "Короткий сигнал для напоминаний и таймера", Toggle(nameof(Settings.Sounds))),
                Row("Экономия памяти", "Чистить память, пока чёлка свёрнута. Обычно 25–60 МБ вместо 120+", Toggle(nameof(Settings.LowMemory))),
                Row("Лёгкий режим для слабых ПК", "Без стеклянного размытия, эквалайзера и теней — меньше нагрузки на процессор и видеокарту. " +
                    "Включается сам на ноутбуках с 4 ГБ памяти или без видеоускорения", Toggle(nameof(Settings.LiteMode)))),
            Group("Отдельные окна",
                Wide(null, "Те же данные, что в чёлке, но крупнее и с большим числом действий", UI.Row(
                    UI.Pill("Чат", () => ChatWindow.Open()).M(0, 0, 8, 0), UI.Pill("Погода", WeatherWindow.Open).M(0, 0, 8, 0), UI.Pill("Заметки и дела", NotesWindow.Open).M(0, 0, 8, 0),
                    UI.Pill("Монитор ПК", MonitorWindow.Open).M(0, 0, 8, 0), UI.Pill("Защита", App.ShowGuard)))),
            Group("Страницы чёлки",
                Row("Музыка", "Плеер для любого приложения и сайта", Toggle(nameof(Settings.PgMedia))),
                Row("ИИ", "Чат с нейросетью прямо в чёлке", Toggle(nameof(Settings.PgAi))),
                Row("Звук", "Громкость, устройство вывода и громкость каждого приложения", Toggle(nameof(Settings.PgSound))),
                Row("Уведомления", "Центр уведомлений — как шторка на iPhone", Toggle(nameof(Settings.PgCenter))),
                Row("Обслуживание", "Очистка, память, автозагрузка, батарея, диски", Toggle(nameof(Settings.PgMaint))),
                Row("Инструменты", "Скорость интернета, IP, QR, Википедия, крипта и др.", Toggle(nameof(Settings.PgTools))),
                Row("Режимы и стиль", "Быстрое переключение режимов и пресетов", Toggle(nameof(Settings.PgModes))),
                Row("Таймер", "Таймер, секундомер, сон для музыки", Toggle(nameof(Settings.PgTimer))),
                Row("Погода", "Погода на 5 дней и мировые часы", Toggle(nameof(Settings.PgWeather))),
                Row("Буфер обмена", "История скопированного текста", Toggle(nameof(Settings.PgClipboard))),
                Row("Заметки", "Быстрый блокнот, сохраняется сам", Toggle(nameof(Settings.PgNotes))),
                Row("Перевод", "Переводчик на 8 языков, язык оригинала определяется сам", Toggle(nameof(Settings.PgTranslate))),
                Row("Запуск", "Избранные программы, поиск, калькулятор, пипетка", Toggle(nameof(Settings.PgLauncher))),
                Row("Календарь", "Месяц и свои события с напоминаниями", Toggle(nameof(Settings.PgCalendar))),
                Row("Задачи", "Быстрый список дел", Toggle(nameof(Settings.PgTodo))),
                Row("Привычки", "Отметки по дням и серии", Toggle(nameof(Settings.PgHabits))),
                Row("Помодоро", "Таймер фокуса и перерывов", Toggle(nameof(Settings.PgPomodoro))),
                Row("Вода", "Трекер воды с напоминаниями", Toggle(nameof(Settings.PgWater))),
                Row("Персонаж", "Крупно: покрутить, покормить, поиграть, поговорить, переодеть", Toggle(nameof(Settings.PgPet))),
                Row("Намаз", "Время молитв по городу", Toggle(nameof(Settings.PgPrayer))),
                Row("Полка", "Временное место для файлов", Toggle(nameof(Settings.PgShelf))),
                Row("Пульт", "Громкость, яркость, быстрые действия", Toggle(nameof(Settings.PgQuick))),
                Row("Эквалайзер", "Кривая с живым спектром и пресеты для всего звука Windows", Toggle(nameof(Settings.PgEq))),
                Row("Wi-Fi", "Сигнал вживую, качество связи, сети рядом и устройства в сети", Toggle(nameof(Settings.PgWifi))),
                Row("VPN", "Включать и выключать установленные VPN, IP и страна", Toggle(nameof(Settings.PgVpn))),
                Row("Сервисы", "Home Assistant, Todoist, календарь, новости, курсы, посылки и другие интеграции", Toggle(nameof(Settings.PgHub)))),
            Group("Запоминать",
                Row("Последнюю страницу чёлки", "Чёлка открывается там, где ты был в прошлый раз — даже после перезапуска", Toggle(nameof(Settings.RememberPage))),
                Row("Закрепление чёлки", "Закрепил открытой — останется закреплённой после перезапуска", Toggle(nameof(Settings.RememberPin)))),
            BackupGroup());

        UIElement Ring() => Panel(
            Group(null,
                Row("Что показывает кольцо", "Слева в свёрнутой чёлке и в шапке",
                    Seg(nameof(Settings.RingSource), ("auto", "Авто"), ("battery", "Батарея"), ("water", "Вода"), ("pomodoro", "Таймер"), ("media", "Трек"), ("none", "Нет"))),
                Row("Кольцо в шапке", "Показывать рядом с датой в раскрытой чёлке", Toggle(nameof(Settings.RingInHeader))),
                Row("Заряд батареи", "Процент справа в чёлке", Toggle(nameof(Settings.ShowBattery)))),
            Note("«Авто»: идёт помодоро — красное кольцо таймера; иначе — прогресс воды за день; если вода выключена — батарея."));

        UIElement Display()
        {
            int n = WinForms.Screen.AllScreens.Length;
            return Panel(
                Group(null,
                    Row("Монитор", n > 1 ? $"Подключено мониторов: {n}" : "Основной монитор",
                        Stepper(nameof(Settings.Monitor), 0, Math.Max(0, n), 1, v => v == 0 ? "Основной" : "№ " + v)),
                    Row("Сдвиг по горизонтали", "Если чёлка мешает чему-то в центре", Stepper(nameof(Settings.OffsetX), -600, 600, 20, v => v + " px")),
                    Row("Прятать в полноэкранном режиме", "Игры, видео на весь экран, презентации", Toggle(nameof(Settings.HideInFullscreen)))),
                Group("Размер",
                    Row("Ширина свёрнутой чёлки", null, Stepper(nameof(Settings.NotchWidth), 140, 320, 10, v => v + " px")),
                    Row("Ширина раскрытой чёлки", null, Stepper(nameof(Settings.ExpandedWidth), 560, 860, 20, v => v + " px"))));
        }

        UIElement Appearance()
        {
            var cards = new UniformGrid2(2);
            cards.Add(StyleCard("classic", "Классика", "Сливается с верхним краем"));
            cards.Add(StyleCard("floating", "Парящая", "Висит чуть ниже края"));

            var colors = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in new[] { "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF375F", "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#64D2FF", "#AC8E68", "#8E8E93", "#FFFFFF" })
            {
                var col = c;
                var dot = new Ellipse { Width = 15, Height = 15, Fill = UI.Hex(c), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var ring = new Border
                {
                    Width = 23, Height = 23, CornerRadius = new CornerRadius(11.5), Margin = new Thickness(1), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = dot,
                    BorderThickness = new Thickness(2), BorderBrush = string.Equals(S.Accent, c, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent,
                };
                ring.MouseLeftButtonUp += (_, __) =>
                {
                    S.Accent = col;
                    foreach (Border e in colors.Children) e.BorderBrush = e == ring ? Brushes.White : Brushes.Transparent;
                };
                colors.Children.Add(ring);
            }

            return Panel(
                GlassStage(),
                Label("Форма чёлки"),
                cards.Panel.M(0, 0, 0, 16),
                Group(null,
                    Row("Стекло", "Матовое размытие под чёлкой", Toggle(nameof(Settings.Glass))),
                    Row("Живое стекло", "Обновлять размытый фон каждые 2–3 секунды", Toggle(nameof(Settings.LiveGlass))),
                    Row("Затемнение стекла", "Чем больше — тем темнее и читабельнее", Stepper(nameof(Settings.GlassTint), 0, 100, 5, v => v + "%")),
                    Row("Жидкое стекло", "Фон под стеклом чётче и ярче, а края его преломляют, как линза", Toggle(nameof(Settings.LiquidGlass))),
                    Row("Преломление по краям", "Насколько сильно кромка изгибает то, что под ней", Stepper(nameof(Settings.LiquidRefract), 0, 100, 10, v => v == 0 ? "нет" : v.ToString())),
                    Row("Ширина кромки", null, Stepper(nameof(Settings.LensDepth), 6, 40, 2, v => v + " px")),
                    Row("Радуга на кромке", "Цвета у самого края чуть расходятся, как в настоящем стекле", Stepper(nameof(Settings.LensDispersion), 0, 100, 10, v => v == 0 ? "нет" : v + "%")),
                    Row("Свет на кромке", "Край ловит свет сверху-слева", Stepper(nameof(Settings.LensLight), 0, 100, 5, v => v == 0 ? "нет" : v + "%")),
                    Row("Яркость цветов под стеклом", null, Stepper(nameof(Settings.GlassVibrancy), 50, 220, 10, v => v + "%"))),
                Group("Живой фон",
                    Row("Фон плывёт", "Складки света под стеклом — у стилей с живым фоном", Seg(nameof(Settings.SceneMotion), ("open", "Когда раскрыт"), ("always", "Всегда"), ("off", "Стоит"))),
                    Row("Фон в свёрнутом острове", "Выключи — и маленькая чёлка останется просто тёмной", Toggle(nameof(Settings.SceneCollapsed))),
                    Row("Яркость фона", "В раскрытом острове: темнее — текст читается легче", Stepper(nameof(Settings.SceneLight), 15, 100, 5, v => v + "%")),
                    Row("Затемнение за текстом", "Мягкая тень под содержимым: на живом фоне и на стекле", Stepper(nameof(Settings.TextShade), 0, 100, 5, v => v + "%")),
                    Row("Под музыку", "Фон вспыхивает на ударах", Toggle(nameof(Settings.ThemeBeat))),
                    Row("Капля-линза", "Выбранная вкладка переливается жидким стеклом и преломляет то, над чем проезжает", Toggle(nameof(Settings.LensMotion)))),
                Group("Живой остров",
                    Row("Блик за курсором", "Свет на стекле следует за мышью по всей панели", Toggle(nameof(Settings.IslandGlint))),
                    Row("Размер блика", null, Stepper(nameof(Settings.GlintSize), 40, 250, 10, v => v + "%")),
                    Row("Яркость блика", null, Stepper(nameof(Settings.GlintStrength), 10, 150, 10, v => v + "%")),
                    Row("Цвет блика", null, Seg(nameof(Settings.GlintColor), ("white", "Белый"), ("accent", "Акцент"), ("art", "Обложка"))),
                    Row("Подрастает под курсором", "Свёрнутая чёлка чуть увеличивается, когда наводишь мышь", Toggle(nameof(Settings.IslandHoverGrow))),
                    Row("Тень под островом", "Мягкая тень — остров виднее на светлом фоне (чуть больше нагрузка)", Toggle(nameof(Settings.IslandShadow))),
                    Row("Ободок в такт музыке", "Край острова светится сильнее на громких местах", Toggle(nameof(Settings.BeatRim))),
                    Row("Отблеск на событиях", "По острову пробегает свет, когда приходит уведомление", Toggle(nameof(Settings.IslandShimmer)))),
                Group("Чёлка",
                    Row("Открывать чёлку", null, Seg(nameof(Settings.OpenMode), ("hover", "Наведением"), ("click", "Кликом"))),
                    Row("Кнопки сбоку", "Пузырёк рядом с чёлкой: скрыть, закрепить, не беспокоить, режимы", Toggle(nameof(Settings.SideBubble))),
                    Row("Иконки страниц", "Показывать иконки при наведении на точки страниц", Toggle(nameof(Settings.PageIcons)))),
                Group("Движение",
                    Row("Анимация", "«Обычная» — стандартная пружина iOS", Seg(nameof(Settings.AnimSpeed), ("smooth", "Мягкая"), ("normal", "Обычная"), ("fast", "Быстрая"))),
                    Row("Движения", "«Пружинные» — с отскоком и появлением по очереди; «Спокойные» — без отскоков", Seg(nameof(Settings.Motion), ("full", "Пружинные"), ("calm", "Спокойные"), ("off", "Нет")))),
                Group("Цвет",
                    Row("Акцент", null, colors),
                    Row("Свой акцент", "HEX, например #FF6B35", Checked(nameof(Settings.Accent), 110, Fields.Hex, "#0A84FF")),
                    Row("Цвет обложки", "Подсветка плеера и полосок под цвет альбома", Toggle(nameof(Settings.ArtColors)))),
                Label("Тема окон"),
                ThemePicker(),
                Group("Шрифт и кнопки",
                    Row("Шрифт и размер текста", "Больше 60 бесплатных шрифтов, свой файл, чёткость и яркость надписей", UI.Pill("Открыть", () => Open("fonts"))),
                    Row("Форма кнопок", null, Seg(nameof(Settings.ButtonShape), ("capsule", "Капсула"), ("round", "Скруглённые"), ("sharp", "Строгие"))),
                    Row("Плотность строк", null, Seg(nameof(Settings.Density), ("compact", "Плотно"), ("normal", "Обычно"), ("roomy", "Свободно"))),
                    Row("Значки разделов", null, Seg(nameof(Settings.NavIcons), ("accent", "Акцент"), ("mono", "Серые"), ("color", "Цветные"), ("tile", "Плитки"))),
                    Row("Индикатор страниц", "Внизу раскрытой чёлки", Seg(nameof(Settings.PageMarks), ("tabs", "Стекло"), ("dots", "Точки"), ("line", "Полоса"), ("none", "Нет"))),
                    Row("Заголовок цветом акцента", "Название страницы в раскрытой чёлке", Toggle(nameof(Settings.TitleAccent)))));
        }

        UIElement StyleCard(string value, string title, string desc)
        {
            bool sel = S.Style == value;
            var preview = new Grid { Height = 64, ClipToBounds = true };
            preview.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = UI.Hex("#4A5A68"),
            });
            var notch = new Border
            {
                Width = 86, Height = 18, Background = Brushes.Black, VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = value == "classic" ? new CornerRadius(0, 0, 9, 9) : new CornerRadius(9),
                Margin = new Thickness(0, value == "classic" ? 0 : 6, 0, 0),
                Child = UI.Grid("a,*").M(6, 0, 8, 0).Add(
                    new Ellipse { Width = 8, Height = 8, Stroke = UI.Hex("#30D158"), StrokeThickness = 2 },
                    UI.Text("10:08", 9, true).At(0, 1).HA(HorizontalAlignment.Right)),
            };
            if (value == "classic") preview.Add(new Border { Height = 2, Background = Brushes.Black, VerticalAlignment = VerticalAlignment.Top });
            preview.Add(notch);

            var check = UI.Icon("", 11, Brushes.White);
            var checkBox = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Child = check, Visibility = sel ? Visibility.Visible : Visibility.Hidden };
            checkBox.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            check.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            var card = new Border
            {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(8), Margin = new Thickness(0, 0, 10, 0), Cursor = Cursors.Hand, Background = UI.Hex("#10FFFFFF"),
                Child = UI.Col(preview,
                    UI.Grid("*,a").M(2, 8, 2, 0).Add(UI.Col(UI.Text(title, 13.5, true), UI.Text(desc, 11.5, false, UI.Dim)), checkBox.At(0, 1))),
            };
            card.MouseLeftButtonUp += (_, __) => { S.Style = value; Open("appearance", true); };
            return Mark(card, sel);
        }

        /// <summary>Выбор анимации появления строки: чипы в несколько рядов (вариантов больше, чем влезает в одну полосу).</summary>
        static UIElement LyricsAnimPick()
        {
            var wrap = new WrapPanel();
            foreach (var (key, name) in NIsland.Pages.LyricsAnim.Kinds)
            {
                var k = key;
                var rb = new RadioButton { Style = UI.St("Segment"), Content = name, GroupName = "lyranim", IsChecked = (S.LyricsAnim ?? "rise") == k, Margin = new Thickness(0, 0, 4, 4) };
                rb.Checked += (_, __) => S.LyricsAnim = k;
                wrap.Children.Add(rb);
            }
            return wrap;
        }

        UIElement Music() => Panel(
            Group(null,
                Row("Живой текст в чёлке", "Текущая строчка песни прямо в свёрнутой чёлке", Toggle(nameof(Settings.LiveLyrics))),
                Row("Колонка с текстом", "Показывать текст песни справа от плеера", Toggle(nameof(Settings.LyricsOn))),
                Row("Всплывашка при смене трека", "Обложка и название на пару секунд", Toggle(nameof(Settings.TrackPopup))),
                Row("Обложка в чёлке", "Маленькая обложка слева, пока играет музыка", Toggle(nameof(Settings.ArtInNotch))),
                Row("Полоски в чёлке", "Пляшут справа, пока играет музыка", Toggle(nameof(Settings.Visualizer))),
                Row("Полоски слушают звук", "Двигаются под настоящую музыку, а не случайно", Toggle(nameof(Settings.LiveBars))),
                Row("Эквалайзер и визуализатор", "Кривая эквалайзера для всего звука Windows и 78 стилей визуализатора", UI.Pill("Открыть", () => Open("eq")))),
            Group("Пауза сама",
                Row("Вынули наушники", "Музыка встаёт на паузу и не заиграет на весь дом из колонок", Toggle(nameof(Settings.PauseOnUnplug))),
                Row("Заблокировали компьютер", "Win+L или крышка ноутбука", Toggle(nameof(Settings.PauseOnLock))),
                Row("Начался звонок", "Пауза на время разговора, после него музыка продолжится", Toggle(nameof(Settings.PauseOnCall))),
                Wide("Пропускать треки со словами", "Через запятую — в названии или исполнителе: remix, live, реклама", Input(nameof(Settings.SkipWords), 420))),
            Group("Плеер",
                Row("Размер обложки", null, Stepper(nameof(Settings.PlayerArtSize), 40, 80, 4, v => v + " px")),
                Row("Подсветка под цвет обложки", "Мягкое свечение снизу плеера", Toggle(nameof(Settings.PlayerGlow))),
                Row("Полоса прогресса цвета обложки", null, Toggle(nameof(Settings.ProgressArtColor))),
                Row("Кнопки перемотки", "Быстрая перемотка назад и вперёд", Toggle(nameof(Settings.PlayerSeekButtons))),
                Row("Шаг перемотки", "Кнопки плеера, Telegram-бот, виджет и MCP", Stepper(nameof(Settings.PlayerSeekStep), 5, 60, 5, v => v + " с")),
                Row("Повтор фрагмента A–B", "Кнопка в плеере: отметь начало и конец — кусок будет играть по кругу", Toggle(nameof(Settings.PlayerAbButton))),
                Row("Полоса перемотки", "Волна повторяет громкость трека: рисуется, пока он играет, и запоминается", Seg(nameof(Settings.PlayerSeekStyle), ("wave", "Волна"), ("line", "Линия"))),
                Row("Обложка", "Пластинка крутится, пока играет музыка", Seg(nameof(Settings.PlayerArtStyle), ("round", "Квадрат"), ("circle", "Круг"), ("vinyl", "Пластинка"))),
                Row("Фон острова из обложки", "Пока играет музыка, живой фон берёт её цвета", Toggle(nameof(Settings.SceneFromArt))),
                Row("Песни внутри сборников", "Узнаёт, какая песня идёт в длинной записи, и берёт текст для неё. Список — с YouTube по названию записи", Toggle(nameof(Settings.MixTracks))),
                Row("Темп трека", "Слушает ритм до 25 секунд и показывает BPM — один раз на песню", Toggle(nameof(Settings.PlayerBpm))),
                Row("Карта песни", "Пока песня играет целиком, остров запоминает, где припев: черта под полосой и кнопка «К припеву»", Toggle(nameof(Settings.SongMap))),
                Row("Итоги прослушивания", "Время, любимые песни и исполнители. Хранится только на этом ПК", Toggle(nameof(Settings.MusicStats))),
                Row("Продолжать длинные записи", "Подкаст или микс от 20 минут — предложит место, где остановились", Toggle(nameof(Settings.ResumeLong))),
                Row("Сколько раз слушал", "«×5» рядом с исполнителем — по истории прослушиваний", Toggle(nameof(Settings.PlayerPlayCount))),
                Row("Показывать альбом", null, Toggle(nameof(Settings.PlayerShowAlbum))),
                Row("Оставшееся время", "Иначе — общая длительность трека", Toggle(nameof(Settings.ShowRemaining))),
                Row("Размер текста песни", null, Stepper(nameof(Settings.LyricsFontSize), 10, 24, 1, v => v + " pt")),
                Row("Полоска прогресса в чёлке", "Тонкая линия внизу свёрнутой чёлки показывает, сколько песни прошло", Toggle(nameof(Settings.NotchProgress))),
                Row("История прослушиваний", "Сколько последних треков помнить", Stepper(nameof(Settings.HistoryKeep), 20, 300, 20, v => v + " шт."))),
            Group("Как выглядит текст",
                Row("Стиль", "Apple — дальние строки бледнеют; классика — ровный список; неон — строка светится; минимал — только текущая и соседние; прыжок — строка упруго подпрыгивает",
                    Seg(nameof(Settings.LyricsStyle), ("apple", "Apple"), ("classic", "Классика"), ("neon", "Неон"), ("minimal", "Минимал"), ("bounce", "Прыжок"))),
                Row("Цвет текущей строки", null, Seg(nameof(Settings.LyricsColor), ("white", "Белый"), ("accent", "Акцент"), ("art", "Обложка"))),
                Row("Шрифт", null, Seg(nameof(Settings.LyricsFont), ("default", "Обычный"), ("light", "Тонкий"), ("serif", "С засечками"), ("mono", "Моно"), ("script", "Рукописный"))),
                Row("Другой шрифт для песен", "Любой из магазина", UI.Pill("Выбрать", () => { _fontFor = "lyrics"; Open("fonts"); })),
                Row("Выравнивание", null, Seg(nameof(Settings.LyricsAlign), ("left", "Слева"), ("center", "По центру"))),
                Row("Латиницей", "Под строкой — то же латинскими буквами: для песен на кириллице, греческом и корейском", Toggle(nameof(Settings.LyricsRoman))),
                Wide("Появление строки", "Как загорается новая строка — в плеере и в тексте на рабочем столе. Быстро сменить: правый клик по кнопке стиля в плеере", LyricsAnimPick()),
                Row("Скорость анимации", null, Stepper(nameof(Settings.LyricsAnimMs), 150, 1500, 50, v => v + " мс")),
                Row("Лесенкой при смене песни", "Строки нового текста въезжают по очереди", Toggle(nameof(Settings.LyricsCascade))),
                Row("Размер текущей строки", "Насколько она крупнее остальных (у «Классики» и «Минимала» — без увеличения)", Stepper(nameof(Settings.LyricsActiveScale), 100, 130, 5, v => v + "%")),
                Row("Расстояние между строками", null, Stepper(nameof(Settings.LyricsLineGap), 0, 24, 2, v => v + " px")),
                Row("Заглавными буквами", null, Toggle(nameof(Settings.LyricsUpper))),
                Row("Тень под текущей строкой", "Строка читается на любом фоне, даже при прозрачном острове", Toggle(nameof(Settings.LyricsShadow))),
                Row("Скопировать или сохранить", "Кнопки в заголовке текста: копировать (правый клик — сохранить .lrc в «Музыка\\Lyrics»)", null)),
            Group("Откуда берутся тексты",
                Wide("Источники", "Спрашиваются одновременно, побеждает самый точный по названию, исполнителю и длине. Туда уходят только название и исполнитель", LyricSources())),
            Group("Сдвиг по сайтам и приложениям",
                Wide(null, "Подвинул текст в YouTube — новые песни из YouTube пойдут с этой поправкой, а Spotify останется как был", LyricShifts())),
            Group("Текст на рабочем столе",
                Row("Показывать", "Текущая строка крупно поверх всех окон, с караоке-заливкой", ToggleAct(nameof(Settings.DesktopLyrics), v => { S.DesktopLyrics = v; DesktopLyricsWindow.Apply(); })),
                Row("Закрепить", "Строка пропускает клики насквозь. Сними, чтобы перетащить её в другое место", ToggleAct(nameof(Settings.DeskLyricsLock), v => DesktopLyricsWindow.SetLocked(v))),
                Row("Размер", null, Stepper(nameof(Settings.DeskLyricsSize), 16, 72, 2, v => v + " pt", DesktopLyricsWindow.Apply)),
                Row("Следующая строка", "Под текущей — следующая, бледнее", ToggleAct(nameof(Settings.DeskLyricsNext), v => { S.DeskLyricsNext = v; DesktopLyricsWindow.Apply(); })),
                Row("Непрозрачность", null, Stepper(nameof(Settings.DeskLyricsOpacity), 20, 100, 10, v => v + "%", DesktopLyricsWindow.Apply)),
                Row("Прятать в играх и фильмах", "Когда окно открыто на весь экран", Toggle(nameof(Settings.DeskLyricsHideFull))),
                Row("Положение", "Вернуть строку вниз по центру экрана", UI.Pill("Сбросить", () => { S.DeskLyricsPos = ""; S.DesktopLyrics = false; DesktopLyricsWindow.Apply(); S.DesktopLyrics = true; DesktopLyricsWindow.Apply(); }))),
            Group("Текст песни",
                Row("Караоке", "Текущая строчка заливается цветом в такт песне", Toggle(nameof(Settings.LyricsKaraoke))),
                Row("Режим фокуса", "Текст крупно на всю чёлку вместо колонки", Toggle(nameof(Settings.LyricsFocus))),
                Row("Подсветка по словам", "Если у песни есть пословная синхронизация — каждое слово загорается, когда его поют", Toggle(nameof(Settings.LyricsWords))),
                Row("Сдвиг текста", "Если строчки спешат или опаздывают для всех песен. Для одной песни — кнопки ±0,5 с прямо в чёлке",
                    Stepper(nameof(Settings.LyricsOffsetMs), -5000, 5000, 250, v => (v > 0 ? "+" : "") + (v / 1000.0).ToString("0.##") + " с", () => MediaService.I.Resync())),
                Row("Опережение строки", "Насколько раньше подсвечивать строку, чтобы успеть её прочитать до того, как её споют",
                    Stepper(nameof(Settings.LyricsLeadMs), 0, 1000, 50, v => v == 0 ? "нет" : (v / 1000.0).ToString("0.##") + " с", () => MediaService.I.Resync())),
                Row("Задержка звука устройства", "Звук доходит до ушей позже, чем его сообщает плеер: у Bluetooth-наушников и колонок на 0,15–0,25 с. «Авто» учитывает 0,2 с, когда звук идёт по Bluetooth",
                    Stepper(nameof(Settings.LyricsLatencyMs), -50, 600, 50, v => v < 0 ? "авто" : v == 0 ? "нет" : (v / 1000.0).ToString("0.##") + " с", () => MediaService.I.Resync())),
                Row("Сдвиг для приложения", "Подвинул текст пару раз в Chrome — новые песни из Chrome сразу идут с этой поправкой", Toggle(nameof(Settings.LyricsAppOffset))),
                Row("Ловить начало трека по звуку", "Для приложений, которые не сообщают время (Firefox и др.): отсчёт начинается, когда после тишины пошёл звук", Toggle(nameof(Settings.LyricsAutoAlign))),
                Row("Перевод строчек", "Под каждой строкой — перевод (Google, MyMemory или ИИ острова). Язык — правый клик по кнопке перевода в плеере", Toggle(nameof(Settings.LyricsTranslate))),
                Row("Язык перевода", null, Seg(nameof(Settings.LyricsTranslateTo), ("ru", "RU"), ("uk", "UA"), ("en", "EN"), ("de", "DE"), ("es", "ES"), ("tr", "TR"))),
                Row("Хранить тексты на диске", "Знакомые песни открываются мгновенно и без интернета", Toggle(nameof(Settings.LyricsCache))),
                Row("Чистые названия с сайтов", "«Исполнитель - Песня (Official Video)» от канала → «Песня» и исполнитель", Toggle(nameof(Settings.CleanTitles))),
                Row("Кэш текстов", LyricsService.CacheInfo() is var ci ? $"{ci.Files} песен · {Maint.Size(ci.Bytes)}" : null,
                    UI.Pill("Очистить", () => { LyricsService.ClearCache(); Open("music"); }))),
            Note("Перемешивание, повтор и скорость появляются, если приложение-источник их поддерживает (Spotify, медиаплеер Windows, браузеры)."),
            Note("Работает с любым приложением, которое показывает музыку в системном регуляторе громкости Windows: Spotify, Яндекс Музыка, " +
                 "VK, YouTube и YouTube Music в Chrome/Edge/Firefox/Opera, Apple Music, Telegram, AIMP, foobar2000, медиаплеер Windows и др. " +
                 "Если играет сразу несколько — переключай источник кнопкой с названием приложения. Тексты песен — из открытой базы LRCLIB " +
                 "(запасные — NetEase и Kugou); если строчки идут не в такт, подвинь их кнопками ±0,5 с — сдвиг запомнится для этой песни. " +
                 "Если приложение не сообщает время трека (Firefox, часть плееров), N-Island считает его сам, а длительность берёт из каталога — она помечена «≈»."));

        UIElement Calls() => Panel(
            Group(null,
                Row("Ловить звонки", "Telegram, WhatsApp, Discord, Teams, Zoom, Skype, звонки на сайтах в браузере и «Связь с телефоном»", Toggle(nameof(Settings.CallDetect))),
                Row("Уведомления в чёлке", "Сообщения из любых приложений появляются в чёлке", Toggle(nameof(Settings.Notifications))),
                Row("Уведомления с сайтов", "Из Chrome, Edge, Firefox и других браузеров", Toggle(nameof(Settings.NotifyBrowsers))),
                Row("Только звонки", "Не показывать обычные уведомления", Toggle(nameof(Settings.NotifyOnlyCalls))),
                Row("Сколько показывать", null, Stepper(nameof(Settings.NotifySeconds), 2, 15, 1, v => v + " с"))),
            Group("Умные уведомления",
                Row("Коды подтверждения", "Нашёл код из SMS или 2FA — кнопка «Копировать» прямо в уведомлении", Toggle(nameof(Settings.NotifyCodes))),
                Row("Счётчик непрочитанных", "● 3 в свёрнутой чёлке, пока не откроешь центр уведомлений", Toggle(nameof(Settings.NotifyBadge))),
                Row("Скрывать текст", "Показывать только название приложения — для приватности", Toggle(nameof(Settings.NotifyHideText))),
                Row("Звук", "Короткий сигнал при уведомлении", Toggle(nameof(Settings.NotifySound))),
                Wide("Важные слова", "Уведомления с этими словами пробиваются даже через «Не беспокоить» и висят дольше. Через запятую.",
                    Input(nameof(Settings.NotifyKeywords), 420)),
                Wide("Чёрный список", "Приложения и сайты, которые не всплывают (остаются в центре уведомлений). Через запятую: Discord, vk.com…",
                    Input(nameof(Settings.NotifyBlock), 420))),
            NotifyLook(),
            NotifyQuiet(),
            NudgesGroup(),
            Note("Идущий звонок определяется по тому, какое приложение или сайт сейчас использует микрофон или камеру: в чёлке появляется " +
                 "зелёный индикатор с таймером, а в раскрытой чёлке — кнопка возврата к звонку. Входящие звонки и сообщения берутся из " +
                 "системных уведомлений Windows, поэтому уведомления у нужных приложений и сайтов должны быть включены."),
            Group("Микрофон",
                Row("Выключить / включить микрофон", "Системный mute микрофона по умолчанию",
                    UI.Pill("Переключить", () => AudioService.I.ToggleMicMute()))));

        UIElement Todo() => Panel(
            Group(null,
                Row("Прятать выполненные", "Показывать только то, что осталось сделать", Toggle(nameof(Settings.TodoHideDone))),
                Row("Очистить список", "Удалить все задачи", UI.PillSure("Очистить", () => { Store.Data.Todos.Clear(); Daily.Notify(); })),
                Row("Напоминать о сроке", "Всплывашка, когда подошло время задачи", Toggle(nameof(Settings.TodoRemind)))));

        UIElement Calendar() => Panel(
            Group(null,
                Row("Неделя с понедельника", null, Toggle(nameof(Settings.CalMondayFirst))),
                Row("Напоминания о событиях", "Всплывашка в чёлке перед событием", Toggle(nameof(Settings.CalRemind))),
                Row("Напоминать заранее", null, Stepper(nameof(Settings.CalRemindBefore), 0, 120, 5, v => v == 0 ? "в момент" : v + " мин"))));

        UIElement Pomodoro() => Panel(
            Group(null,
                Row("Фокус", null, Stepper(nameof(Settings.PomoWork), 5, 120, 5, v => v + " мин")),
                Row("Короткий перерыв", null, Stepper(nameof(Settings.PomoShort), 1, 30, 1, v => v + " мин")),
                Row("Длинный перерыв", null, Stepper(nameof(Settings.PomoLong), 5, 60, 5, v => v + " мин")),
                Row("Раундов до длинного перерыва", null, Stepper(nameof(Settings.PomoRounds), 2, 8, 1, v => v.ToString())),
                Row("Автостарт следующей фазы", null, Toggle(nameof(Settings.PomoAuto)))),
            Group("Фоновые звуки",
                Wide("Включать во время фокуса", "Дождь, волны или шум: на перерыве и паузе смолкают сами", FocusSoundPicker()),
                Row("Громкость звуков", null, Stepper(nameof(Settings.AmbienceVolume), 5, 100, 5, v => v + "%"))));

        static UIElement LyricSources()
        {
            var list = new StackPanel();
            foreach (var (key, name, about) in LyricsService.Sources)
            {
                var state = UI.Text(I18n.T(about), 11.5);
                state.Foreground = UI.Dim;
                state.TextTrimming = TextTrimming.CharacterEllipsis;
                var sw = new CheckBox { Style = UI.St("Switch"), IsChecked = LyricsService.IsOn(key), VerticalAlignment = VerticalAlignment.Center };
                sw.Click += (_, _) => { if (sw.IsChecked == true && key is "netease" or "kugou") S.LyricsFallback = true; LyricsService.Turn(key, sw.IsChecked == true); };
                var test = UI.Pill("Проверить", async () =>
                {
                    state.Text = I18n.T("Проверяю…");
                    var (ok, text) = await LyricsService.Check(key);
                    state.Text = text;
                    state.Foreground = ok ? UI.Hex("#5CCB7A") : UI.Hex("#FF9F0A");
                });
                test.Margin = new Thickness(8, 0, 12, 0);
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                DockPanel.SetDock(sw, Dock.Right); DockPanel.SetDock(test, Dock.Right);
                row.Children.Add(sw); row.Children.Add(test);
                row.Children.Add(UI.Col(UI.Text(name, 13), state));
                list.Children.Add(row);
            }
            return list;
        }

        static UIElement LyricShifts()
        {
            var list = new WrapPanel();
            void Draw()
            {
                list.Children.Clear();
                foreach (var (app, sec) in Store.Data.AppLyricOffsets.Where(x => Math.Abs(x.Value) > 0.01).ToList())
                    list.Children.Add(UI.Pill($"{app}  {(sec > 0 ? "+" : "−")}{Math.Abs(sec):0.0#} {I18n.T("с")}  ×", () =>
                    {
                        Store.Data.AppLyricOffsets.Remove(app);
                        Store.SaveData();
                        MediaService.I.Resync();
                        Draw();
                    }));
                if (list.Children.Count == 0) { var none = UI.Text(I18n.T("Пока пусто: сдвиг запомнится, когда поправишь текст в плеере"), 12); none.Foreground = UI.Dim; list.Children.Add(none); }
            }
            Draw();
            return list;
        }

        UIElement FocusSoundPicker()
        {
            var row = new WrapPanel();
            void Draw()
            {
                row.Children.Clear();
                var on = (S.FocusSounds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                foreach (var (key, name, _) in Ambience.All)
                    row.Children.Add(UI.Pill(name, () => { if (!on.Remove(key)) on.Add(key); S.FocusSounds = string.Join(",", on); Draw(); }, on.Contains(key)).M(0, 0, 6, 6));
            }
            Draw();
            return row;
        }

        UIElement WaterSec() => Panel(
            Group(null,
                Row("Цель на день", null, Stepper(nameof(Settings.WaterGoal), 500, 5000, 250, v => Fmt.Liters(v) + " л")),
                Row("Стакан", "Сколько добавляет кнопка «Выпить»", Stepper(nameof(Settings.WaterCup), 50, 1000, 50, v => v + " мл"))),
            Group("Напоминания",
                Row("Напоминать пить воду", null, Toggle(nameof(Settings.WaterRemind))),
                Row("Каждые", null, Stepper(nameof(Settings.WaterInterval), 15, 240, 15, v => v + " мин")),
                Row("Начало", null, Stepper(nameof(Settings.WaterFrom), 0, 23, 1, v => v + ":00")),
                Row("До", null, Stepper(nameof(Settings.WaterTo), 1, 24, 1, v => v + ":00"))));

        UIElement Prayer() => Panel(
            Group(null,
                Row("Город", "Латиницей, например Kazan, Almaty, Istanbul", Input(nameof(Settings.PrayerCity))),
                Row("Страна", "Например Russia, Kazakhstan, Turkey", Input(nameof(Settings.PrayerCountry))),
                Row("Метод расчёта", null, Stepper(nameof(Settings.PrayerMethod), 0, 14, 1, PrayerService.MethodName)),
                Row("Напоминать о намазе", null, Toggle(nameof(Settings.PrayerRemind)))),
            Note("Время берётся с aladhan.com. Не забудь включить страницу «Намаз» в разделе «Основные»."));

        UIElement Shelf() => Panel(
            Group(null,
                Row("Открывать полку при перетаскивании", "Тащи файл к чёлке — она сама раскроется на полке", Toggle(nameof(Settings.ShelfAutoOpen))),
                Row("Очистить полку", null, UI.PillSure("Очистить", () => { Store.Data.Shelf.Clear(); Store.SaveData(); }))),
            Note("На полке хранятся только ссылки на файлы — сами файлы никуда не копируются."));

        UIElement Hud() => Panel(
            Group(null,
                Row("Громкость", "Показывать изменение громкости в чёлке", Toggle(nameof(Settings.HudVolume))),
                Row("Яркость", "Для ноутбуков", Toggle(nameof(Settings.HudBrightness))),
                Row("Зарядка", "Подключение и отключение зарядки", Toggle(nameof(Settings.HudBattery))),
                Row("Низкий заряд", "Предупреждать на 20% и 10%", Toggle(nameof(Settings.HudLowBattery))),
                Row("Длительность HUD", null, Stepper(nameof(Settings.HudSeconds), 1, 6, 1, v => v + " с"))),
            Group("Устройства",
                Row("Наушники и колонки", "Показывать смену устройства вывода звука", Toggle(nameof(Settings.HudOutput))),
                Row("Флешки", "Показывать подключение флешки с кнопкой «Открыть»", Toggle(nameof(Settings.HudUsb))),
                Row("Приоритет подключения", "Одна всплывашка о подключении — без дублей от Windows («Автозапуск», «Устройство подключено»), и её не перебивают обычные уведомления", Toggle(nameof(Settings.DevicePriority)))),
            Group("Клавиатура и сеть",
                Row("Раскладка", "Показывать смену языка ввода (RU ⇄ EN)", Toggle(nameof(Settings.HudKeyboard))),
                Row("Caps Lock", "Показывать включение Caps Lock", Toggle(nameof(Settings.HudCaps))),
                Row("Скорость сети в чёлке", "Скорость загрузки справа вместо заряда", Toggle(nameof(Settings.NetInNotch)))));

        UIElement ModesSec()
        {
            var modes = new StackPanel();
            foreach (var m in Modes.All)
            {
                var mode = m;
                bool on = S.Mode == m.Key;
                var row = new Border
                {
                    CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
                    Background = UI.Hex(on ? "#22FFFFFF" : "#0EFFFFFF"),
                    Child = UI.Grid("a,*").Add(UI.Icon(m.Glyph, 16).M(0, 0, 12, 0),
                        UI.Col(UI.Text(m.Name, 13.5, true), UI.Text(m.Desc, 12, false, UI.Dim)).At(0, 1)),
                };
                Mark(row, on, 1.5);
                row.MouseLeftButtonUp += (_, __) => { App.Island.SetMode(mode.Key); Open("modes", true); };
                modes.Children.Add(row);
            }

            var gallery = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            foreach (var p in Presets.All)
            {
                var preset = p;
                bool on = S.Preset == p.Key;
                var preview = new Grid { Height = 56 };
                preview.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = p.Scene != null ? Scenery.Brush(p.Scene) : new LinearGradientBrush(Color.FromRgb(0x3A, 0x4A, 0x58), Color.FromRgb(0x86, 0x78, 0x6C), 20),
                });
                var c1 = ColorUtil.Parse(p.Bg1, Colors.Black);
                var c2 = ColorUtil.Parse(p.Bg2, Colors.Black);
                double a = p.Scene != null ? 0.55 : p.Glass ? Math.Clamp(0.06 + 0.9 * p.Tint / 100.0, 0.05, 1) : 1;
                var pill = new Border
                {
                    Width = 92, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0),
                    Background = new LinearGradientBrush(ColorUtil.WithAlpha(c1, a), ColorUtil.WithAlpha(c2, a), 45),
                    BorderBrush = new SolidColorBrush(ColorUtil.WithAlpha(ColorUtil.Parse(p.RimColor, Colors.White), p.Rim)),
                    BorderThickness = new Thickness(p.Rim > 0 ? 1.2 : 0),
                    Child = UI.Grid("a,*").M(7, 0, 9, 0).Add(
                        new Ellipse { Width = 9, Height = 9, Stroke = new SolidColorBrush(ColorUtil.Parse(p.Accent, Colors.White)), StrokeThickness = 2 },
                        UI.Text("10:08", 9.5, true).At(0, 1).HA(HorizontalAlignment.Right)),
                };
                if (p.Glass) preview.Add(new Border { Width = 92, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0), Background = UI.Hex("#30FFFFFF") });
                preview.Add(pill);
                var card = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
                    Background = UI.Hex("#0EFFFFFF"),
                    Child = UI.Col(preview, UI.Text(p.Name, 12, true).M(2, 6, 0, 0), UI.Text(p.Glass ? (p.GlassCollapsed ? "стекло везде" : "стекло") : p.Scene != null ? "живой фон" : "сплошной", 10.5, false, UI.Dim).M(2, 0, 0, 0)),
                };
                Mark(card, on);
                card.MouseLeftButtonUp += (_, __) => { Presets.Apply(preset); Open("modes", true); };
                gallery.Children.Add(card);
            }

            return Panel(
                UI.Text("Режим", 12, false, UI.Dim).M(14, 0, 0, 6),
                modes.M(0, 0, 0, 14),
                Group("Расписание",
                    Row("Включать сам по вечерам", "В заданные часы режим включится автоматически, а утром выключится", Toggle(nameof(Settings.AutoNight))),
                    Row("Какой режим", null, Seg(nameof(Settings.AutoNightMode), ("night", "Ночь"), ("dnd", "Не беспокоить"))),
                    Row("Начало", null, Stepper(nameof(Settings.NightFrom), 0, 23, 1, v => v + ":00")),
                    Row("До", null, Stepper(nameof(Settings.NightTo), 0, 23, 1, v => v + ":00"))),
                UI.Text("Пресеты стиля", 12, false, UI.Dim).M(14, 0, 0, 6),
                gallery,
                Note("Пресет задаёт цвета, стекло, ободок, блик, форму и акцент. После выбора их можно подстроить в «Внешний вид»."));
        }

        UIElement ClipSec() => Panel(
            Group("Буфер обмена",
                Row("История буфера", "Запоминать скопированный текст (до 40 записей)", Toggle(nameof(Settings.ClipWatch))),
                Row("Хранить на диске", "Иначе история живёт только до выхода из программы", Toggle(nameof(Settings.ClipSave))),
                Row("Всплывашка «Скопировано»", null, Toggle(nameof(Settings.ClipHud))),
                Row("Очистить историю", "Закреплённые записи останутся", UI.Pill("Очистить", () => ClipboardService.I.Clear()))),
            Note("Пароли из менеджеров паролей (KeePass, Bitwarden, 1Password, браузеры) в историю не попадают. Другой секретный текст — попадает: не включай «Хранить на диске», если копируешь его."),
            Group("Заметки",
                Row("Очистить заметки", null, UI.Pill("Очистить", () => { Store.Data.Notes = ""; Store.SaveData(); }))));

        UIElement WeatherSec() => Panel(
            Group("Погода",
                Row("Город", $"Пусто — по часовому поясу ({WeatherService.DefaultCity()})", Checked(nameof(Settings.WeatherCity), 180, v => (v.Trim(), null), "", () => _ = CityCheck())),
                Row("Погода в чёлке", "Температура справа в свёрнутой чёлке", Toggle(nameof(Settings.WeatherInNotch))),
                Row("Предупреждать о дожде", "За 15–45 минут до дождя или снега — всплывашка «возьми зонт» (по прогнозу осадков на каждые 15 минут)", Toggle(nameof(Settings.WeatherRainAlert))),
                Row("Утренняя сводка", "Первый раз после 7 утра: погода на день и совет, что надеть", Toggle(nameof(Settings.WeatherMorning))),
                Row("Опасная погода", "Гроза в ближайшие 3 часа, штормовой ветер, ночной заморозок, жара, очень высокий УФ — всплывашка и сообщение на телефон", Toggle(nameof(Settings.WeatherAlerts))),
                Row("Другие города", "Через запятую: на странице погоды — их температура; клик — сделать основным", Input(nameof(Settings.WeatherCities), 260)),
                Row("Вид страницы погоды", null, Seg(nameof(Settings.WeatherView), ("hours", "По часам"), ("days", "По дням"), ("more", "Подробно"))),
                Row("Небо за окном — фон острова", "Вместо рисунка темы: солнце, облака, дождь или снег по прогнозу", Toggle(nameof(Settings.SceneWeather))),
                Row("Живые страницы", "Небо, вода, циферблаты, глобус и шар ИИ двигаются. Выключи — будут неподвижной картинкой", Toggle(nameof(Settings.LivePages)))),
            Group("Единицы",
                Row("Температура", null, Seg(nameof(Settings.TempUnit), ("c", "°C"), ("f", "°F"))),
                Row("Ветер", null, Seg(nameof(Settings.WindUnit), ("ms", "м/с"), ("kmh", "км/ч"), ("mph", "mph"))),
                Row("Давление", null, Seg(nameof(Settings.PressureUnit), ("mm", "мм рт. ст."), ("hpa", "гПа")))),
            Group("Мировые часы",
                Row("Города", "Формат: Europe/Moscow|Москва;Asia/Tokyo|Токио", Checked(nameof(Settings.WorldClocks), 300, Fields.Zones))),
            Note("Погода, осадки по 15 минутам и качество воздуха — open-meteo.com, без ключей и регистрации."));

        UIElement TimerSec() => Panel(
            Group("Здоровье",
                Row("Отдых для глаз", "Правило 20-20-20: напоминание посмотреть вдаль", Toggle(nameof(Settings.EyeCare))),
                Row("Каждые", null, Stepper(nameof(Settings.EyeInterval), 10, 90, 5, v => v + " мин")),
                Row("Размяться", "Напоминание встать и подвигаться", Toggle(nameof(Settings.StandUp))),
                Row("Каждые", null, Stepper(nameof(Settings.StandInterval), 20, 180, 10, v => v + " мин"))),
            Group("Сон для музыки",
                Row("Плавно убавлять звук", "Последние секунды громкость мягко уходит в ноль, потом музыка встаёт на паузу, а громкость возвращается", Toggle(nameof(Settings.SleepFade)))),
            Note("Таймер, секундомер и «сон» для музыки — на странице «Таймер» в чёлке. Пока таймер идёт, оставшееся время видно справа в свёрнутой чёлке."));

        UIElement LauncherSec() => Panel(
            Group(null,
                Row("Поисковик", null, Seg(nameof(Settings.SearchEngine), ("google", "Google"), ("yandex", "Яндекс"), ("bing", "Bing"))),
                Row("Сбросить избранное", "Вернуть стандартный набор значков", UI.Pill("Сбросить", () => { Store.Data.Launch = Store.DefaultLaunch(); Store.SaveData(); }))),
            Note("В строке «Запуск» можно считать примеры (12*(3+4), 2^10, 15%4), открывать сайты и искать в интернете. " +
                 "Перетащи программу или папку на открытую страницу «Запуск», чтобы добавить; правый клик по значку — убрать."));

        // ------------------------------------------------------------------
        //  ИИ — провайдеры, ключи, модели, параметры, свои провайдеры
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        //  Кастомизация
        // ------------------------------------------------------------------

        UIElement CustomSec()
        {
            void Mine() { if (S.Preset != "custom") S.Preset = "custom"; }

            var order = new StackPanel();
            void RenderOrder()
            {
                order.Children.Clear();
                var pages = App.Island?.PageList() ?? new();
                for (int i = 0; i < pages.Count; i++)
                {
                    int idx = i;
                    var (key, title, on) = pages[i];
                    void Move(int d)
                    {
                        var keys = App.Island.PageList().Select(x => x.Key).ToList();
                        int j = Math.Clamp(idx + d, 0, keys.Count - 1);
                        (keys[idx], keys[j]) = (keys[j], keys[idx]);
                        S.PageOrder = string.Join(",", keys);
                        RenderOrder();
                    }
                    order.Children.Add(UI.Grid("*,a,a").M(14, 2, 10, 2).Add(
                        UI.Text((i + 1) + ". " + I18n.T(title) + (on ? "" : "  (" + I18n.T("выключена") + ")"), 12.5, on, on ? Brushes.White : UI.Faint),
                        UI.IconBtn("", () => Move(-1), 10, 24, "Выше").At(0, 1),
                        UI.IconBtn("", () => Move(1), 10, 24, "Ниже").At(0, 2)));
                }
            }
            RenderOrder();

            return Panel(
                Group("Свой стиль",
                    Row("Использовать свой стиль", S.Preset == "custom" ? "Включён ✓" : "Сейчас: " + Presets.Current.Name,
                        UI.Pill("Включить", () => { S.Preset = "custom"; Open("custom"); }, S.Preset != "custom")),
                    Row("Цвет 1", "HEX, например #121220", Checked(nameof(Settings.CustomBg1), 120, Fields.Hex, "", Mine)),
                    Row("Цвет 2", "Градиент ко второму цвету", Checked(nameof(Settings.CustomBg2), 120, Fields.Hex, "", Mine)),
                    Row("Живой фон", "Рисунок из этих цветов и акцента", Seg(nameof(Settings.CustomScene), new (object, string)[] { ("", "Нет") }.Concat(Scenery.Shapes.Select(x => ((object)x.Key, x.Name))).ToArray())),
                    Row("Ободок", "Яркость светлой кромки", Stepper(nameof(Settings.CustomRim), 0, 100, 5, v => v + "%", Mine)),
                    Row("Цвет ободка", null, Checked(nameof(Settings.CustomRimColor), 120, Fields.Hex, "", Mine)),
                    Row("Блик", "Светлый отблеск сверху", Stepper(nameof(Settings.CustomSheen), 0, 60, 2, v => v + "%", Mine)),
                    Row("Стекло и в свёрнутой чёлке", null, Toggle(nameof(Settings.CustomGlassCollapsed)))),
                Group("Форма",
                    Row("Высота свёрнутой чёлки", null, Stepper(nameof(Settings.NotchHeight), 24, 44, 1, v => v + " px")),
                    Row("Скругление", "Максимальный радиус углов", Stepper(nameof(Settings.MaxRadius), 6, 40, 1, v => v + " px")),
                    Row("Размытие стекла", null, Stepper(nameof(Settings.BlurRadius), 0, 60, 2, v => v + " px"))),
                Group("Поведение",
                    Row("Задержка открытия", "Сколько держать курсор на чёлке", Stepper(nameof(Settings.HoverDelay), 0, 1500, 50, v => v + " мс")),
                    Row("Задержка закрытия", "Через сколько закрыться, когда курсор ушёл", Stepper(nameof(Settings.CloseDelay), 100, 3000, 100, v => v + " мс"))),
                Group("Часы",
                    Row("Секунды", null, Toggle(nameof(Settings.ClockSeconds))),
                    Row("12-часовой формат", "1:45 PM вместо 13:45", Toggle(nameof(Settings.Clock12h))),
                    Row("Дата в шапке", null, Toggle(nameof(Settings.HeaderDate)))),
                Group("Свёрнутая чёлка",
                    Row("Слева", null, Seg(nameof(Settings.LeftSlot), ("auto", "Авто"), ("ring", "Кольцо"), ("none", "Ничего"))),
                    Row("Справа", "Звонок и таймер всегда в приоритете",
                        Seg(nameof(Settings.RightSlot), ("auto", "Авто"), ("battery", "Заряд"), ("weather", "Погода"), ("net", "Сеть"), ("date", "Дата"), ("ram", "ОЗУ"), ("none", "Ничего")))),
                Group("Порядок страниц", order));
        }

        UIElement OpacitySec() => Panel(
            Group("Остров",
                Row("Прозрачность острова", "Вся чёлка целиком", Stepper(nameof(Settings.IslandOpacity), 20, 100, 5, v => v + "%")),
                Row("В покое", "Когда чёлка свёрнута и курсор не на ней — при наведении снова 100%", Stepper(nameof(Settings.IdleOpacity), 10, 100, 5, v => v + "%")),
                Row("Фон без стекла", "Для сплошных стилей (iPhone, Неон, Графит…)", Stepper(nameof(Settings.BgOpacity), 10, 100, 5, v => v + "%")),
                Row("Затемнение стекла", "Для стеклянных стилей: меньше — прозрачнее", Stepper(nameof(Settings.GlassTint), 0, 100, 5, v => v + "%"))),
            Group("Окна",
                Row("Окно настроек", null, Stepper(nameof(Settings.SettingsOpacity), 50, 100, 5, v => v + "%")),
                Row("Тема окон", "Шесть цветов фона, AMOLED — чистый чёрный", UI.Pill("Выбрать", () => Open("appearance")))),
            Note("Чем прозрачнее чёлка, тем хуже читается текст на светлом фоне — для стекла подбирай затемнение 15–35%."));

        UIElement MaintSec() => Panel(
            Group("Обслуживание",
                Row("Временные файлы старше", "Что считать мусором при очистке", Stepper(nameof(Settings.TempAgeDays), 0, 30, 1, v => v == 0 ? "любые" : v + " дн."))),
            Note("Страница «Обслуживание» в чёлке: очистка временных файлов и корзины (с подтверждением), ускорение ОЗУ, сброс DNS, " +
                 "автозагрузка (как в Диспетчере задач), процессы, схемы питания, износ батареи, диски и их здоровье, Wi-Fi и сведения о системе."),
            Group("Инструменты",
                Row("Криптовалюты", "id монет CoinGecko через запятую", Input(nameof(Settings.Crypto), 300)),
                Row("Страна для праздников", "Код страны (UA, RU, KZ…). Пусто — из настроек Windows", Checked(nameof(Settings.HolidayCountry), 80, Fields.Country)),
                Wide("Лента новостей", "Адрес RSS-ленты для инструмента «Новости». Пусто — новости на языке приложения", Checked(nameof(Settings.NewsFeed), 420, Fields.Url))),
            Group("Центр управления ноутбуком",
                Row("Открыть центр", "Очистка со строгой проверкой, защита от слежки, питание, сеть, программы, исправления. Ctrl+Alt+L",
                    UI.Pill("Открыть", () => App.ShowCenter(), true))),
            Note("Все инструменты работают без ключей: Cloudflare, ipwho.is, CoinGecko, Википедия, QR Server, is.gd, Nager.Date, Open-Meteo."));

        UIElement LanguageSec()
        {
            var status = new TextBlock { FontSize = 12.5, Foreground = UI.Hex("#9FD0FF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 12) };
            var restart = UI.Pill("Перезапустить сейчас", () => App.Restart("--settings language"), true);
            restart.Visibility = Visibility.Collapsed;
            restart.HorizontalAlignment = HorizontalAlignment.Left;
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 12) };
            var options = new[] { ("auto", "Как в Windows") }.Concat(I18n.Available).ToList();
            foreach (var (code, name) in options)
            {
                var c = code;
                bool active = (S.Language ?? "auto") == code;
                var card = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
                    Background = UI.Hex("#0EFFFFFF"),
                    Child = UI.Col(new TextBlock { Text = code == "auto" ? I18n.T(name) : name, FontSize = 14, FontWeight = FontWeights.SemiBold, Tag = "no-translate" },
                                   UI.Text(code == "auto" ? I18n.Resolve("auto").ToUpperInvariant() : code.ToUpperInvariant(), 11, false, UI.Dim)),
                };
                Mark(card, active);
                card.MouseLeftButtonUp += (_, __) =>
                {
                    if (S.Language == c) return;
                    S.Language = c;
                    status.Text = I18n.Resolve(c) == I18n.Current ? "Язык уже такой ✓" : "Язык применится после перезапуска N-Island";
                    restart.Visibility = I18n.Resolve(c) == I18n.Current ? Visibility.Collapsed : Visibility.Visible;
                    foreach (Border b in grid.Children) Mark(b, b == card);
                };
                grid.Children.Add(card);
            }
            return Panel(grid, status, restart,
                Note("Переводы встроены в программу и работают без интернета. Ответы ИИ приходят на языке, на котором ты пишешь. " +
                     "Нашёл неточный перевод? Поправь его в Assets/i18n на GitHub — ссылка в «О программе»."));
        }

        UIElement About()
        {
            long mb;
            using (var p = Process.GetCurrentProcess()) mb = p.WorkingSet64 / (1024 * 1024);
            Image logo = null;
            try
            {
                // из .ico берём самый крупный кадр — иначе WPF растянет маленький и логотип будет мыльным
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/island.ico"),
                    System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                logo = new Image { Source = dec.Frames.OrderByDescending(f => f.PixelWidth).First(), Width = 64, Height = 64 };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            }
            catch { }
            var hero = UI.Card(UI.Grid("a,*").Add(logo,
                    UI.Col(UI.Text("N-Island", 26, true), UI.Text("Версия " + AppInfo.DisplayVersion + " · Dynamic Island для Windows", 12.5, false, UI.Dim),
                           UI.Text(AppInfo.Credits, 13).M(0, 8, 0, 0))
                      .M(18, 0, 0, 0).At(0, 1)), 18, 18).M(0, 0, 0, 16);
            var update = new TextBlock { FontSize = 12.5, Foreground = UI.Hex("#9FD0FF"), TextWrapping = TextWrapping.Wrap };
            var install = UI.Pill("Обновить", () => _updateGo?.Invoke(), true);
            var full = UI.Pill("Поставить полную версию", () => _updateFull?.Invoke());
            install.Visibility = full.Visibility = Visibility.Collapsed;
            var notes = new TextBlock { FontSize = 12, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            _ = CheckUpdates(update, install, full, notes);   // при открытии «О программе» сразу узнаём, есть ли новая версия
            return Panel(
                hero,
                Group("Что это",
                    Wide("Чёлка как на iPhone, только для Windows",
                         "Музыка из любых приложений и сайтов с синхронным текстом песен, звонки и уведомления, ИИ-чат, таймеры, задачи, календарь, " +
                         "погода, перевод, буфер обмена и полка для файлов. Плюс «Центр управления ноутбуком»: глубокая очистка со строгой проверкой, " +
                         "защита от слежки, тонкая оптимизация Windows, журнал активности приложений и сайтов, питание, сеть и исправления — " +
                         "всё с объяснениями для новичков и откатом изменений.", null),
                    Row("Сделано", "Идея, дизайн и тесты — @Ne1zvestny1i в Telegram. Код написан вместе с Claude (Anthropic). " +
                                   "WPF и .NET 10, без рекламы и телеметрии, данные хранятся только на этом компьютере.",
                        UI.Pill("Telegram", () => SystemService.Run(AppInfo.Telegram)))),
                CopiesPanel(),
                Group("Версия и обновления",
                    Row("Версия", $"{AppInfo.DisplayVersion} · {(Updater.IsLite ? "lite" : "полная")} {Updater.Arch} · .NET {Environment.Version} · {Maint.WindowsVersion}",
                        UI.Pill("Проверить", () => _ = CheckUpdates(update, install, full, notes))),
                    UpdatePanel(update, install, full, notes),
                    Row("Проверять обновления сами", "Раз в сутки спрашивать GitHub и показывать уведомление в чёлке. Ставится только по твоей кнопке",
                        Toggle(nameof(Settings.AutoUpdate))),
                    Row("Исходный код и скачивание", AppInfo.RepoUrl, UI.Pill("GitHub", () => SystemService.Run(AppInfo.RepoUrl)))),
                Group(null,
                    Row("Память сейчас", mb + " МБ", UI.Pill("Освободить", () => { MemoryTrim.Now(true); Open("about"); })),
                    Row("Папка с данными", Store.Dir, UI.Pill("Открыть", () => SystemService.Run(Store.Dir))),
                    Row("Выход", "Закрыть N-Island полностью", UI.Pill("Выйти", App.Quit))),
                Note("Подсказки: правый клик по чёлке — настройки; колесо мыши над раскрытой чёлкой — листать страницы; Esc — закрыть; " +
                     "перетащи файл на чёлку — он попадёт на полку."));
        }

        static UIElement UpdatePanel(TextBlock status, Button install, Button full, TextBlock notes)
        {
            var sp = new StackPanel { Margin = new Thickness(14, 0, 14, 10) };
            install.Margin = new Thickness(0, 8, 8, 0);
            full.Margin = new Thickness(0, 8, 0, 0);
            var buttons = new WrapPanel();
            buttons.Children.Add(install);
            buttons.Children.Add(full);
            sp.Children.Add(status);
            sp.Children.Add(buttons);
            sp.Children.Add(notes);
            return sp;
        }

        Action _updateGo, _updateFull;   // что сейчас делают кнопки под строкой обновления

        /// <summary>Спросить GitHub о последнем релизе и показать кнопку «Обновить до …», если он новее.</summary>
        async Task CheckUpdates(TextBlock status, Button install, Button full, TextBlock notes)
        {
            status.Text = "Проверяю GitHub…";
            install.Visibility = full.Visibility = Visibility.Collapsed;
            var (state, info, err) = await Updater.Check();
            S.LastUpdateCheck = DateTime.Now;
            switch (state)
            {
                case UpdateState.UpToDate: status.Text = $"У тебя последняя версия ✓ (на GitHub — {info.Version})"; return;
                case UpdateState.NoReleases: status.Text = "На GitHub пока нет опубликованных версий"; return;
                case UpdateState.Error: status.Text = "Не удалось проверить обновления: " + err; return;
            }
            status.Text = $"Вышла версия {info.Version}" + (info.AssetUrl != null ? $" · {Maint.Size(info.Size)} · ставится за минуту, настройки сохранятся"
                                                                                 : " · для этой сборки файла нет — открою страницу загрузки");
            install.Content = info.AssetUrl != null ? $"Обновить до {info.Version}" : "Открыть страницу релиза";
            _updateGo = () => _ = Go(info);
            // lite: новой версии нужен .NET, которого на ПК нет — объясняем и даём два пути, exe не трогаем
            if (Updater.MissingNet(info) is > 0 and var net)
            {
                status.Text = $"Вышла версия {info.Version}. Ей нужен бесплатный .NET {net} от Microsoft, а на этом ПК его нет. " +
                              "Пока ничего не меняю: твоя версия работает как раньше." + "\n• " +
                              $"Скачай и установи .NET {net}, вернись сюда и нажми «Проверить»." +
                              (info.Full == null ? "" : "\n• " + $"Или поставь полную версию ({Maint.Size(info.Full.Size)}): в ней всё внутри, настройки сохранятся.");
                install.Content = $"Скачать .NET {net}";
                _updateGo = () => SystemService.Run(Updater.NetDownloadUrl(net));
                _updateFull = () => _ = Go(info.Full);
                full.Visibility = info.Full == null ? Visibility.Collapsed : Visibility.Visible;
            }
            install.Visibility = Visibility.Visible;
            var text = System.Text.RegularExpressions.Regex.Replace(info.Notes ?? "", @"[#*`|>]|\[(.*?)\]\(.*?\)", "$1").Trim();
            notes.Text = text.Length > 700 ? text[..700] + "…" : text;
            notes.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            async Task Go(UpdateInfo u)
            {
                if (u?.AssetUrl == null) { SystemService.Run(u?.PageUrl ?? AppInfo.ReleasesUrl); return; }
                install.IsEnabled = full.IsEnabled = false;
                status.Text = "Скачиваю…";
                var error = await Updater.Install(u, p => Dispatcher.BeginInvoke(new Action(() => status.Text = $"Скачиваю обновление… {p * 100:0}%")));
                if (error == null) { status.Text = "Готово ✓ Перезапускаю N-Island…"; return; }
                status.Text = error;
                install.IsEnabled = full.IsEnabled = true;
            }
        }

        /// <summary>Простая сетка карточек в ряд.</summary>
        class UniformGrid2
        {
            public readonly System.Windows.Controls.Primitives.UniformGrid Panel;
            public UniformGrid2(int cols) => Panel = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols };
            public void Add(UIElement e) => Panel.Children.Add(e);
        }
    }
}
