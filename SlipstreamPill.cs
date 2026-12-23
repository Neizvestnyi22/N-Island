using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>
    /// Панель Slipstream под островком, в его же оформлении: пока она видна, помощник работает. Одна строка — и для голоса, и для клавиатуры;
    /// под ней ответ, вопрос и меню. Фокус не забирает, пока не щёлкнуть в строку. На снимки экрана не попадает, чтобы модель не видела саму себя.
    /// </summary>
    public sealed partial class SlipstreamPill : Window
    {
        static SlipstreamPill _me;
        static readonly List<Window> Marks = new();
        static bool _wired;
        const double Wide = 460;
        readonly TextBox _say = new()
        {
            Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White, BorderThickness = new Thickness(0), FontSize = 14, Padding = new Thickness(0), MaxLength = 2000,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        };
        readonly TextBlock _heard = UI.Text("", 14), _doing = UI.Text("", 12, false, UI.Dim), _answer = UI.Text("", 13.5);
        readonly WrapPanel _asks = new() { Margin = new Thickness(0, 10, 0, 0) };
        readonly StackPanel _read = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(-7, 4, 0, 0) };
        readonly StackPanel _below = new(), _menu = new() { Visibility = Visibility.Collapsed };
        readonly Border _level = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = UI.Hex("#2AFFFFFF"), RenderTransformOrigin = new Point(0.5, 0.5) };
        readonly Mascot _pet = new() { Width = 28, Height = 28 };
        readonly Button _mic, _more, _stop;
        readonly Border _body;
        readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(60) };
        AiStep _askedFor; string _askText;
        double _size = 0.8;

        [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong64(IntPtr h, int i);
        [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong64(IntPtr h, int i, IntPtr v);
        [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int GetLong32(IntPtr h, int i);
        [DllImport("user32", EntryPoint = "SetWindowLongW")] static extern int SetLong32(IntPtr h, int i, int v);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        new static void Style(IntPtr h, long set, long clear)
        {
            if (IntPtr.Size == 8) SetLong64(h, -20, new IntPtr(GetLong64(h, -20).ToInt64() & ~clear | set)); else SetLong32(h, -20, (int)(GetLong32(h, -20) & ~clear | set));
        }
        /// <summary>Поверх всех, без фокуса и без значка на панели задач; through — клики проходят насквозь.</summary>
        internal static void Ghost(Window w, bool through)
        {
            var h = new WindowInteropHelper(w).Handle;
            Style(h, 0x08000000 | 0x80 | (through ? 0x20 : 0), 0);   // NOACTIVATE | TOOLWINDOW | TRANSPARENT
            // защита игр от читов не любит окон, скрытых от снимка: поверх игры остаёмся видимыми
            SetWindowDisplayAffinity(h, Sight.GameOnTop() != null ? 0u : 0x11u);
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static System.Drawing.Rectangle Where(Window w) => GetWindowRect(new WindowInteropHelper(w).Handle, out var r) ? System.Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B) : default;

        /// <summary>Включить или выключить — из любого места программы.</summary>
        public static async void Toggle()
        {
            Wire();
            if (Slipstream.On) { Slipstream.Stop(); return; }
            if (!Ears.Ready(out var why)) { App.Island?.Toast("\uE720", Slipstream.Name, why); App.ShowSettings("voice"); return; }
            if (await Slipstream.Start() is { } bad) App.Island?.Toast("\uE720", Slipstream.Name, bad);
        }

        internal static void Wire()
        {
            if (_wired) return;
            _wired = true;
            var ui = Application.Current.Dispatcher;
            Slipstream.Changed += () => ui.BeginInvoke(new Action(() =>
            {
                if (Slipstream.On && _me == null) { _me = new SlipstreamPill(); _me.Closed += (_, __) => _me = null; _me.Show(); }
                if (!Slipstream.On && _me != null) _me.Close();
                _me?.Fill();
            }));
            Slipstream.Pointing += m => ui.BeginInvoke(new Action(() => Sketch.Show(m)));
            Slipstream.Numbered += all => ui.BeginInvoke(new Action(() => Plates.Show(all)));
            Sight.Ours = () => ui.Invoke(() => Marks.Append(_me).Where(w => w != null && w is not Plates).Select(Where).ToList());
            Slipstream.Cleared += () => ui.BeginInvoke(new Action(() => { foreach (var m in Marks.ToArray()) m.Close(); }));
        }

        SlipstreamPill()
        {
            Title = Slipstream.Name; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight; Foreground = Brushes.White; UseLayoutRounding = true;
            Looks.Dress(this);
            SourceInitialized += (_, __) => Ghost(this, false);
            foreach (var t in new[] { _heard, _doing, _answer }) t.Own();
            _heard.IsHitTestVisible = false;
            _doing.Wrap().MaxHeight = 52; _answer.Wrap().LineHeight = 19;
            System.Windows.Automation.AutomationProperties.SetName(_say, I18n.T("Просьба"));

            var face = new Grid { Width = 40, Height = 40 };
            face.Children.Add(_level); face.Children.Add(_pet.HA(HorizontalAlignment.Center).VA(VerticalAlignment.Center));
            var field = new Grid { Background = Brushes.Transparent, Cursor = Cursors.IBeam };
            field.Children.Add(_heard.VA(VerticalAlignment.Center).M(2, 0, 0, 0)); field.Children.Add(_say);
            field.PreviewMouseLeftButtonDown += (_, __) => Focus_();
            _say.TextChanged += (_, __) => Fill();
            _say.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; var t = _say.Text.Trim(); _say.Clear(); Leave(); if (t != "") UI.After(80, () => Slipstream.Typed(t)); }
                else if (e.Key == Key.Escape) { e.Handled = true; _say.Clear(); Leave(); }
            };
            Deactivated += (_, __) => Leave(false);
            _mic = UI.IconBtn("\uE720", () => { Slipstream.Mic(); Fill(); }, 14, 32, "Микрофон");
            _more = UI.IconBtn("\uE712", () => { bool open = _menu.Visibility != Visibility.Visible; if (open) Menu_(); _menu.Show(open); }, 14, 32, "Меню");
            _stop = UI.IconBtn("\uE711", () => { if (Slipstream.Now == Slipstream.State.Listening) Slipstream.Stop(); else Slipstream.Halt(); }, 12, 32, null);
            var line = UI.Grid("a,*,a,a,a").Add(face, field.At(0, 1).M(10, 0, 8, 0), _mic.At(0, 2), _more.At(0, 3), _stop.At(0, 4));
            _below.Children.Add(_doing); _below.Children.Add(_answer); _below.Children.Add(_read); _below.Children.Add(_asks);
            var all = UI.Col(line, _below.M(12, 6, 12, 8), _menu.M(3, 6, 3, 5)); all.Width = Wide;
            _body = new Border
            {
                Background = Back, BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26), Padding = new Thickness(6), Margin = new Thickness(12, 4, 12, 16), Child = all,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.4, Direction = 270 },
            };
            Content = _body;
            _body.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase) { DragMove(); _moved = true; } };
            SizeChanged += (_, __) => Place(true);
            _tick.Tick += (_, __) =>
            {
                Place(false);
                double want = Slipstream.Now == Slipstream.State.Listening ? 0.76 + Math.Min(0.4, Slipstream.Level * 1.6) : 0.76;
                if (Math.Abs(want - _size) < 0.004) return;
                _size += (want - _size) * 0.35;
                _level.RenderTransform = new ScaleTransform(_size, _size);
            };
            Loaded += (_, __) => { _tick.Start(); Place(true); _body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))); };
            Closed += (_, __) => { _tick.Stop(); foreach (var m in Marks.ToArray()) m.Close(); };
            Fill();
        }

        /// <summary>Тот же цвет, что у островка сейчас: чёрный, стекло или тема.</summary>
        internal static Brush Back => App.Island?.Island.Background is SolidColorBrush { Color.A: > 200 } or GradientBrush ? App.Island.Island.Background : Brushes.Black;

        // ---- клавиатура: окно берёт фокус только на время ввода и сразу возвращает его туда, где работал человек
        IntPtr _before; bool _typing;
        void Focus_()
        {
            if (_typing) return;
            var me = new WindowInteropHelper(this).Handle;
            _before = GetForegroundWindow();
            _typing = true;
            Style(me, 0, 0x08000000);
            Activate(); SetForegroundWindow(me);
            _say.Focus(); Keyboard.Focus(_say);
        }
        void Leave(bool back = true)
        {
            if (!_typing) return;
            _typing = false;
            Style(new WindowInteropHelper(this).Handle, 0x08000000, 0);
            Keyboard.ClearFocus();
            if (back && _before != IntPtr.Zero) SetForegroundWindow(_before);
        }

        bool _moved; double _top = double.NaN;
        /// <summary>Держится под островком: он раскрылся — панель опускается ниже.</summary>
        void Place(bool now)
        {
            if (_moved) return;
            var a = SystemParameters.WorkArea;
            double x = a.Left + a.Width / 2, y = a.Top;
            if (App.Island is { IsVisible: true } isl)
            {
                var p = isl.Island.TranslatePoint(new Point(isl.Island.ActualWidth / 2, isl.Island.ActualHeight), isl);
                if (isl.Top + p.Y < a.Top + a.Height * 0.6) { x = isl.Left + p.X; y = isl.Top + p.Y; }
            }
            y = Math.Clamp(y + 2, a.Top, Math.Max(a.Top, a.Bottom - ActualHeight));
            _top = now && double.IsNaN(_top) || Math.Abs(y - _top) < 0.6 ? y : double.IsNaN(_top) ? y : _top + (y - _top) * 0.4;
            double left = Math.Clamp(x - ActualWidth / 2, a.Left, Math.Max(a.Left, a.Right - ActualWidth));
            if (double.IsNaN(Left) || Math.Abs(Left - left) > 0.4) Left = left;
            if (double.IsNaN(Top) || Math.Abs(Top - _top) > 0.2) Top = _top;
        }

        void Fill()
        {
            bool ask = Slipstream.Now == Slipstream.State.Asking, idle = Slipstream.Now == Slipstream.State.Listening;
            _heard.Text = _say.Text != "" ? "" : Slipstream.Heard != "" ? Slipstream.Heard : I18n.T(Slipstream.Deaf ? "Напиши, что сделать" : "Говори или пиши…");
            _heard.Foreground = Slipstream.Heard != "" ? Brushes.White : UI.Dim;
            _heard.ToolTip = Slipstream.Heard.Length > 45 ? Slipstream.Heard : null;
            _doing.Text = Slipstream.Now switch
            {
                Slipstream.State.Asking when Slipstream.Lesson != "" => Slipstream.Lesson,
                Slipstream.State.Thinking => Slipstream.Doing != "" ? Slipstream.Doing : I18n.T("Думаю…"),
                Slipstream.State.Asking => I18n.T(Slipstream.Asked != null ? "Скажи «да» или «нет»" : "Скажи ответ или выбери"),
                _ => Slipstream.Doing,
            };
            _doing.Show(_doing.Text != "");
            _answer.Text = ask ? Slipstream.Asking : Slipstream.Answer.Trim();
            _answer.Show(_answer.Text != "");
            // ответы вслух выключены — любой можно прочитать по кнопке
            bool can = !ask && !Store.Settings.SlipVoice && _answer.Text != "" && Slipstream.Now == Slipstream.State.Listening;
            if (can && !Equals(_read.Tag, _answer.Text)) { var said = _read.Tag = _answer.Text; _read.Children.Clear(); _read.Children.Add(UI.IconBtn("\uE767", () => Readout.Toggle(said, (string)said), 12, 28, "Прочитать вслух")); _read.Children.Add(new ReadBar(said, (string)said)); Readout.Prepare((string)said); }
            _read.Show(can);
            _answer.Margin = new Thickness(0, _doing.Text != "" ? 4 : 0, 0, 0);
            _pet.Mood = Slipstream.Now switch { Slipstream.State.Thinking or Slipstream.State.Acting => "think", Slipstream.State.Asking => "wow", _ => Slipstream.Deaf ? "sleep" : "idle" };
            _mic.Content = Slipstream.Deaf ? "\uF781" : "\uE720"; _mic.Opacity = Slipstream.Deaf ? 0.55 : 1;
            _mic.ToolTip = I18n.T(Slipstream.Deaf ? "Включить микрофон" : "Микрофон на паузу");
            _stop.Content = idle ? "\uE711" : "\uE71A"; _stop.ToolTip = I18n.T(idle ? "Выключить (Esc)" : "Остановить (Esc)");
            if (Slipstream.Asked != _askedFor || Slipstream.Asking != _askText)
            {
                _askedFor = Slipstream.Asked; _askText = Slipstream.Asking;
                _asks.Children.Clear();
                if (_askedFor != null || ask && Slipstream.Options.Length == 0 && Slipstream.YesNo)
                {
                    var yes = UI.Pill("Да", () => Slipstream.Reply("yes")); yes.Background = Brushes.White; yes.Foreground = Brushes.Black;
                    _asks.Children.Add(yes); _asks.Children.Add(UI.Pill("Нет", () => Slipstream.Reply("")).M(8, 0, 0, 0));
                }
                else foreach (var o in Slipstream.Options.Take(6)) _asks.Children.Add(UI.Pill(UI.Text(o, 12).Own(), () => Slipstream.Reply(o)).M(0, 0, 6, 6));
            }
            _asks.Show(_asks.Children.Count > 0);
            _below.Show(_doing.Text != "" || _answer.Text != "" || _asks.Children.Count > 0);
        }

        internal void TestMenu() { Menu_(); _menu.Show(true); }
        internal static Window TestMark => Marks.LastOrDefault();

        /// <summary>Меню — те же плитки, что на страницах островка.</summary>
        void Menu_()
        {
            var S = Store.Settings;
            _menu.Children.Clear();
            var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            void T(string glyph, string name, bool on, Action click, string tip) => tiles.Children.Add(UI.Tile(glyph, name, on, () => { click(); Menu_(); }, I18n.T(tip)));
            T("\uE7C9", "Делает сам", S.SlipMode != "show", () => S.SlipMode = S.SlipMode == "show" ? "do" : "show", "Выключено — ничего не нажимает, а показывает на экране, куда нажать");
            T("\uE767", "Отвечает вслух", S.SlipVoice, () => { S.SlipVoice = !S.SlipVoice; if (!S.SlipVoice) Ears.Hush(); }, "Ответы голосом; текстом они видны всегда");
            T("\uE7F4", "Видит окно", S.SlipLook, () => { S.SlipLook = !S.SlipLook; S.SlipKnown = true; }, "Названия кнопок и текст окна уходят модели, когда просьба сложная");
            T("\uE8BD", "По имени", S.SlipCall == "name", () => S.SlipCall = S.SlipCall == "name" ? "all" : "name", "Откликается, только когда начинаешь со слова «остров»");
            T("\uED60", "Стереть рисунки", false, () => { foreach (var m in Marks.ToArray()) m.Close(); }, "Убрать пометки с экрана");
            T("\uE8F2", "Чат", false, () => ChatWindow.Open(), "Открыть чат с ИИ");
            T("\uE8D2", "Голос", false, () => App.ShowSettings("voice"), "Языки и микрофон");
            T("\uE713", "Настройки", false, () => App.ShowSettings("slip"), "Все настройки Slipstream");
            _menu.Children.Add(tiles);
            void Head(string t) => _menu.Children.Add(UI.Text(t, 11.5, true, UI.Dim).M(7, 10, 0, 4));
            if (Store.Data.SlipRoutines.Count > 0)
            {
                Head("Сценарии");
                var row = new WrapPanel { Margin = new Thickness(4, 0, 0, 0) };
                foreach (var r in Store.Data.SlipRoutines.Take(8)) row.Children.Add(UI.Pill(UI.Text(r.Name, 12).Own(), () => { Slipstream.Play(r); _menu.Show(false); }).M(0, 0, 6, 6));
                _menu.Children.Add(row);
            }
            AiStep[] last; lock (Slipstream.Log_) last = Slipstream.Log_.TakeLast(4).Reverse().ToArray();
            if (last.Length == 0) return;
            Head("Последнее");
            foreach (var s in last)
                _menu.Children.Add(UI.Grid("a,*").Add(UI.Icon(s.State == "ok" ? "\uE73E" : "\uE711", 11, UI.Dim).VA(VerticalAlignment.Center), UI.Text(I18n.T(s.Title) + (string.IsNullOrEmpty(s.What) ? "" : ": " + s.What), 12.5).Own().At(0, 1).M(8, 0, 0, 0)).M(7, 2, 7, 2));
        }
    }
}
