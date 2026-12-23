using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>Содержимое звонка: персонаж слушает и говорит, подписи показывают, что услышано и что звучит.</summary>
    public sealed class CallView : Grid
    {
        const double Wide = 316;
        readonly Mascot _pet = new() { Width = 84, Height = 84, IdleAnims = true };
        readonly Ellipse _near = Ring(0.10), _far = Ring(0.05);
        readonly Grid _face = new();
        readonly TextBlock _state = UI.Text("", 12.5, true).Own(), _time = UI.Text("", 12, false, UI.Dim).Own();
        readonly TextBlock _words = UI.Text("", 14).Own();
        readonly WrapPanel _asks = new() { HorizontalAlignment = HorizontalAlignment.Center };
        readonly Button _mic, _screen, _hush, _fold;
        readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        readonly StackPanel _names, _buttons;
        readonly Button _chat, _end;
        Call _call; double _level; AiStep _asked; string _question; bool _small;

        static Ellipse Ring(double a) => new() { Fill = new SolidColorBrush(Color.FromArgb((byte)(a * 255), 255, 255, 255)), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };

        public CallView()
        {
            _face.Children.Add(_far); _face.Children.Add(_near); _face.Children.Add(_pet);
            _words.Wrap(); _words.LineHeight = 20; _words.MaxHeight = 82; _words.TextTrimming = TextTrimming.CharacterEllipsis; _words.TextAlignment = TextAlignment.Center;
            _mic = Round("\uE720", () => _call?.Mute(), "Выключить микрофон");
            _screen = Round("\uE7F4", Screen, "Показывать открытое окно с каждой фразой");
            _hush = Round("\uE71A", () => _call?.Interrupt(), "Перебить: можно просто заговорить");
            _chat = Round("\uE8BD", () => { if (_call != null) CallWindow.OpenChat(_call); }, "Переписка и текст");
            _end = Round("\uE778", () => _call?.End(), "Завершить звонок"); _end.Background = UI.Hex("#D9453C");
            _fold = UI.IconBtn("\uE73F", () => Small = !Small, 11, 28, "Свернуть в полоску");
            _names = new StackPanel(); _buttons = new StackPanel { Orientation = Orientation.Horizontal };
            _tick.Tick += (_, __) => Move();
            Loaded += (_, __) => { if (_call != null) _tick.Start(); }; Unloaded += (_, __) => _tick.Stop();
            Build();
        }

        static Button Round(string glyph, Action a, string tip) { var b = UI.IconBtn(glyph, a, 14, 40, tip); b.Background = UI.Hex("#1FFFFFFF"); return b; }

        /// <summary>Полоска: лицо, время, микрофон и трубка.</summary>
        public bool Small { get => _small; set { if (_small == value) return; _small = value; Build(); Fill(); } }

        void Build()
        {
            foreach (var p in new Panel[] { this, _names, _buttons }) p.Children.Clear();
            foreach (var e in new FrameworkElement[] { _face, _names, _words, _asks, _buttons, _fold }) (e.Parent as Panel)?.Children.Remove(e);   // из прежнего вида
            RowDefinitions.Clear(); ColumnDefinitions.Clear();
            double face = _small ? 40 : 92;
            _pet.Width = _pet.Height = _small ? 34 : 84; _near.Width = _near.Height = _far.Width = _far.Height = face;
            _face.Width = _small ? 48 : 150; _face.Height = _small ? 46 : 118;
            _fold.Content = _small ? "\uE740" : "\uE73F"; _fold.ToolTip = I18n.T(_small ? "Развернуть" : "Свернуть в полоску");
            _names.Orientation = _small ? Orientation.Vertical : Orientation.Horizontal; _time.Margin = _small ? new Thickness(0) : new Thickness(8, 0, 0, 0);
            _names.Children.Add(_state); _names.Children.Add(_time);
            foreach (var b in _small ? new[] { _mic, _end } : new[] { _mic, _screen, _hush, _chat, _end }) { b.Margin = new Thickness(_buttons.Children.Count == 0 ? 0 : 10, 0, 0, 0); _buttons.Children.Add(b); }
            if (_small)
            {
                Margin = new Thickness(8, 5, 10, 5); Width = double.NaN;
                Children.Add(UI.Row(_face, _names.VA(VerticalAlignment.Center).M(8, 0, 18, 0), _buttons.VA(VerticalAlignment.Center).M(0, 0, 0, 0), _fold.VA(VerticalAlignment.Center).M(6, 0, 0, 0)));
                return;
            }
            Margin = new Thickness(12, 12, 12, 16); Width = Wide;
            Children.Add(UI.Col(_names.HA(HorizontalAlignment.Center).M(0, 4, 0, 0), _face.HA(HorizontalAlignment.Center).M(0, 6, 0, 0), _words.HA(HorizontalAlignment.Center).M(8, 6, 8, 0), _asks.M(0, 8, 0, 0), _buttons.HA(HorizontalAlignment.Center).M(0, 14, 0, 0)));
            Children.Add(_fold.HA(HorizontalAlignment.Right).VA(VerticalAlignment.Top));
        }

        public void Bind(Call c)
        {
            if (_call != null) _call.Changed -= Soon;
            _call = c; _asked = null; _question = null; _asks.Children.Clear();
            if (c == null) { _tick.Stop(); return; }
            c.Changed += Soon; _level = 0; Fill(); _tick.Start();
        }

        void Soon() => Dispatcher.BeginInvoke(new Action(Fill));

        void Screen()
        {
            if (_call == null) return;
            _call.Screen = _call.Screen != null ? null : () => Task.Run(() =>
            {
                var v = Sight.Look() ?? throw new InvalidOperationException(I18n.T("Окно посмотреть не вышло"));
                return Sight.Picture(v, false, out _) is { } jpg ? ChatSession.Picture(jpg, I18n.T("Снимок окна")) : null;
            });
            Fill();
        }

        void Fill()
        {
            if (_call is not { } c) return;
            _state.Text = I18n.T(c.Muted ? "Микрофон выключен" : c.Now switch
            {
                Call.Is.Dialing => "Соединяю…", Call.Is.Hearing => "Слышу тебя", Call.Is.Thinking => "Думаю…", Call.Is.Talking => "Говорю", Call.Is.Asking => "Жду ответа", Call.Is.Ended => "Звонок завершён", _ => "Слушаю",
            });
            _words.Text = c.Error != "" ? c.Error : c.Now is Call.Is.Talking or Call.Is.Asking && c.You == "" ? c.Me : c.You != "" ? c.You : c.Now == Call.Is.Listening ? I18n.T("Просто говори. Перебить можно в любой момент") : "";
            _words.Foreground = c.Error != "" ? UI.Hex("#E8A0A0") : c.You == "" && c.Now == Call.Is.Listening ? UI.Dim : Brushes.White;
            _words.Show(_words.Text != "");
            _pet.Mood = c.Muted ? "sleepy" : c.Now switch { Call.Is.Dialing => "call", Call.Is.Thinking => "think", Call.Is.Talking => "happy", Call.Is.Asking or Call.Is.Hearing => "curious", _ => "idle" };
            Lit(_mic, c.Muted); _mic.Content = c.Muted ? "\uF781" : "\uE720"; _mic.ToolTip = I18n.T(c.Muted ? "Включить микрофон" : "Выключить микрофон");
            Lit(_screen, c.Screen != null);
            _hush.Opacity = c.Now is Call.Is.Talking or Call.Is.Thinking ? 1 : 0.35;
            Asks(c);
        }
        static void Lit(Button b, bool on) { b.Background = on ? Brushes.White : UI.Hex("#1FFFFFFF"); b.Foreground = on ? Brushes.Black : Brushes.White; }

        void Asks(Call c)
        {
            var s = c.Session;
            if (ReferenceEquals(s.Waiting, _asked) && s.Question == _question) return;
            _asked = s.Waiting; _question = s.Question; _asks.Children.Clear();
            if (_asked != null)
            {
                var yes = UI.Pill("Разрешить", () => s.Allow(AiAnswer.Once)); yes.Background = Brushes.White; yes.Foreground = Brushes.Black;
                _asks.Children.Add(yes); _asks.Children.Add(UI.Pill("Нет", () => s.Allow(AiAnswer.No)).M(8, 0, 0, 0));
            }
            else if (_question != null) foreach (var o in s.Options) _asks.Children.Add(UI.Pill(UI.Text(o, 12.5).Own(), () => s.Say(o)).M(3, 0, 3, 6));
            if (_asks.Children.Count > 0) Small = false;   // спрашивает — вопрос должно быть видно
        }

        void Move()
        {
            if (_call is not { } c) return;
            double want = Math.Min(1, c.Level * (c.Now == Call.Is.Talking ? 1 : 2.2));
            _level += (want - _level) * (want > _level ? 0.35 : 0.12);
            _near.RenderTransform = new ScaleTransform(1 + _level * 0.12, 1 + _level * 0.12);
            _far.RenderTransform = new ScaleTransform(1.05 + _level * (_small ? 0.14 : 0.36), 1.05 + _level * (_small ? 0.1 : 0.22));
            _pet.Level = _level;
            var t = DateTime.Now - c.Since;
            _time.Text = c.Now == Call.Is.Dialing ? "" : t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }
    }
}
