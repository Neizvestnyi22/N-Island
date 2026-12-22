using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    // =====================================================================
    //  Таймер, секундомер, будильник, сон для музыки
    // =====================================================================
    public class TimerPage : PageBase
    {
        static TimerService T => TimerService.I;
        readonly LiveArt _ring = new LiveArt(LiveKind.Dial, 138, 138).Tint(Color.FromRgb(0xFF, 0xC1, 0x5E), Color.FromRgb(0xFF, 0x6E, 0x3A));
        readonly TextBlock _time = UI.Text("05:00", 27, true), _ends = UI.Text("", 11, false, UI.Dim);
        readonly TextBlock _sw = UI.Text("00:00.0", 30, true), _laps = UI.Text("", 11, false, UI.Dim);
        readonly Button _start, _swBtn;
        readonly StackPanel _sleep = new(), _alarms = new();
        readonly TextBox _alarm = UI.Box("7:30 подъём");
        readonly FrameworkElement[] _views;
        readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(100) };
        string _tab = "sw";

        public TimerPage()
        {
            _time.HorizontalAlignment = _ends.HorizontalAlignment = HorizontalAlignment.Center;
            _laps.TextWrapping = TextWrapping.Wrap;
            var dial = new Grid { Width = 138, Height = 138, Background = Brushes.Transparent, ToolTip = "Колесом — добавить или убавить минуту" }.Add(_ring, UI.Col(_time, _ends).VA(VerticalAlignment.Center));
            dial.MouseWheel += (_, e) => { T.Add(e.Delta > 0 ? 1 : -1); e.Handled = true; };

            var chips = new WrapPanel { Width = 172 };
            foreach (var m in new[] { 1, 3, 5, 10, 15, 25, 45, 60 })
                chips.Children.Add(UI.Pill(m + "м", () => { T.Reset(); T.SetMinutes(m); T.Start(); }, false, "Запустить сразу").Small().M(0, 0, 4, 5));
            _start = UI.Pill("Старт", T.Toggle, true);
            _start.MinWidth = 84;
            var left = UI.Row(dial, UI.Col(chips, UI.Row(_start, UI.IconBtn("\uE72C", T.Reset, 12, 28, "Сбросить").M(6, 0, 0, 0)).M(0, 7, 0, 0)).VA(VerticalAlignment.Center).M(10, 0, 0, 0));

            _swBtn = UI.Pill("Старт", T.SwToggle);
            var sw = UI.Col(_sw, UI.Row(_swBtn, UI.IconBtn("\uE7C1", T.SwLap, 12, 28, "Круг").M(4, 0, 0, 0), UI.IconBtn("\uE72C", T.SwReset, 12, 28, "Сбросить")).M(0, 2, 0, 5), _laps);
            _alarm.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddAlarm(); };
            _alarm.FontSize = 12;
            var alarm = UI.Grid(null, "a,*").Add(UI.Grid("*,a").Add(_alarm, UI.IconBtn("\uE710", AddAlarm, 12, 28, "Добавить будильник").At(0, 1).M(4, 0, 0, 0)),
                new ScrollViewer { Content = _alarms, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) }.At(1, 0));
            _views = new FrameworkElement[] { sw, alarm, _sleep };
            var pane = new Grid { Margin = new Thickness(0, 10, 0, 0) }.Add(_views);
            var right = UI.Grid(null, "a,*").Add(UI.Tabs(new[] { ("sw", "Секундомер"), ("alarm", "Будильник"), ("sleep", "Сон") }, _tab, k => { _tab = k; Render(); Motion.Enter(pane, 14, 0, 360); }), pane.At(1, 0));

            Content = UI.Grid("a,*").M(8, 0, 8, 0).Add(left.VA(VerticalAlignment.Center), right.At(0, 1).M(18, 2, 0, 0));
            _ui.Tick += (_, __) => Tick();
            T.Changed += () => { if (Visible) Render(); };
        }

        public override void OnShown() => Render();
        public override void OnHidden() => _ui.Stop();

        /// <summary>То, что меняется само: цифры и кольцо.</summary>
        void Tick()
        {
            _time.Text = Fmt.Time(T.Left);
            _ring.Value = T.Active ? T.Progress : 0;
            _ring.Energy = T.Running ? 1 : 0;
            var e = T.SwElapsed;
            _sw.Text = $"{(int)e.TotalMinutes:00}:{e.Seconds:00}.{e.Milliseconds / 100}";
        }

        void Render()
        {
            Tick();
            _ends.Text = T.Running ? "до " + (DateTime.Now + T.Left).ToString("HH:mm") : T.Paused ? "пауза" : "таймер";
            _start.Content = T.Running ? "Пауза" : T.Paused ? "Дальше" : "Старт";
            _swBtn.Content = T.SwRunning ? "Стоп" : T.SwElapsed > TimeSpan.Zero ? "Дальше" : "Старт";
            // «+» — время самого круга, рядом — общее
            _laps.Text = string.Join("\n", T.Laps.Take(3).Select((l, i) => $"{T.Laps.Count - i}.  +{Short(l - (i + 1 < T.Laps.Count ? T.Laps[i + 1] : TimeSpan.Zero))}   {Short(l)}"));
            for (int i = 0; i < _views.Length; i++) _views[i].Show(i == (_tab == "sw" ? 0 : _tab == "alarm" ? 1 : 2));
            if (_tab == "sleep") Sleep();
            if (_tab == "alarm") Alarms();
            // десять раз в секунду — только пока идёт секундомер
            _ui.Interval = TimeSpan.FromMilliseconds(T.SwRunning && _tab == "sw" ? 100 : 500);
            if ((T.Running || T.SwRunning) && Visible) _ui.Start(); else _ui.Stop();
        }

        static string Short(TimeSpan t) => $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 100}";

        void Sleep()
        {
            _sleep.Children.Clear();
            _sleep.Children.Add(UI.Text(T.SleepAt is DateTime s ? $"Музыка стихнет в {s:HH:mm}" : T.SleepAfterTrack ? "Пауза после этой песни" : "Остановить музыку через", 12.5, true).M(0, 0, 0, 8));
            var row = new WrapPanel();
            foreach (var m in new[] { 15, 30, 45, 60, 90 }) row.Children.Add(UI.Pill(m + "м", () => T.SetSleep(m)).Small().M(0, 0, 4, 5));
            row.Children.Add(UI.Pill("После песни", () => T.SetSleepAfterTrack(true)).Small().M(0, 0, 4, 5));
            if (T.SleepAt != null || T.SleepAfterTrack) row.Children.Add(UI.Pill("Отменить", () => T.SetSleep(0), true).Small().M(0, 0, 4, 5));
            _sleep.Children.Add(row);
        }

        void Alarms()
        {
            _alarms.Children.Clear();
            var list = PcWatch.AlarmList().ToList();
            if (list.Count == 0) _alarms.Children.Add(UI.Text("Каждый день в это время. Ноутбук должен быть включён.", 11.5, false, UI.Dim).Wrap());
            foreach (var a in list)
                _alarms.Children.Add(UI.HoverRow(UI.Grid("a,*").Add(UI.Text(a.Item1, 15, true), UI.Text(a.Item2, 12, false, UI.Dim).Own().At(0, 1).M(10, 0, 4, 0)), null,
                    UI.IconBtn("\uE74D", () => { PcWatch.SetAlarms(PcWatch.AlarmList().Where(x => x != a)); Alarms(); }, 11, 24, "Удалить")));
        }

        void AddAlarm()
        {
            var w = When.Parse(_alarm.Text, DateTime.Now);
            if (!w.HasTime) { App.Island.Toast("\uE7BA", "Укажи время", "Например: 7:30 подъём"); return; }
            PcWatch.SetAlarms(PcWatch.AlarmList().Append((w.At.Value.ToString("HH:mm"), w.Text == "" ? I18n.T("Будильник") : w.Text)).OrderBy(a => a.Item1));
            _alarm.Text = "";
            Alarms();
        }
    }

    // =====================================================================
    //  Помодоро и звуки для работы
    // =====================================================================
    public class PomodoroPage : PageBase
    {
        static PomodoroService P => PomodoroService.I;
        readonly LiveArt _ring = new(LiveKind.Dial, 134, 134);
        readonly TextBlock _time = UI.Text("25:00", 27, true), _phase = UI.Text("", 12, false, UI.Dim), _stats = UI.Text("", 12, false, UI.Dim);
        readonly Button _start;
        readonly RadioButton[] _phases;
        readonly StackPanel _rounds = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly UniformGrid _sounds = new() { Columns = 4, Rows = 2 };

        public PomodoroPage()
        {
            _time.HorizontalAlignment = _phase.HorizontalAlignment = HorizontalAlignment.Center;
            var dial = new Grid { Width = 134, Height = 134 }.Add(_ring, UI.Col(_time, _phase).VA(VerticalAlignment.Center));

            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            _phases = new[] { "Фокус", "Перерыв", "Длинный" }.Select((name, i) =>
            {
                var rb = new RadioButton { Content = name, FontSize = 11 };
                rb.Click += (_, __) => P.SetPhase((PomoPhase)i);
                seg.Children.Add(rb);
                return rb;
            }).ToArray();
            _start = UI.Pill("Старт", P.Toggle, true);
            _start.MinWidth = 90;
            var middle = UI.Col(UI.Rail(seg, 28),
                UI.Row(_start, UI.IconBtn("\uE72C", P.Reset, 13, 30, "Сбросить").M(6, 0, 0, 0), UI.IconBtn("\uE893", P.Skip, 13, 30, "Пропустить фазу")).M(0, 12, 0, 0),
                UI.Row(_rounds, _stats.M(8, 0, 0, 0)).M(2, 12, 0, 0)).VA(VerticalAlignment.Center);

            var vol = UI.Slider(100);
            vol.Value = S.AmbienceVolume;
            vol.ValueChanged += (_, __) => { S.AmbienceVolume = (int)vol.Value; Ambience.Apply(); };
            var right = UI.Col(UI.Grid("*,64").Add(UI.Text("Звуки для работы", 11.5, true, UI.Dim), vol.At(0, 1)).M(3, 0, 3, 5), _sounds).VA(VerticalAlignment.Center);
            Content = UI.Grid("a,a,*").M(6, 0, 4, 0).Add(dial, middle.At(0, 1).M(16, 0, 0, 0), right.At(0, 2).M(14, 0, 0, 0));
            P.Changed += () => { if (Visible) Render(); };
            Ambience.Changed += () => { if (Visible) Sounds(); };
        }

        public override void OnShown() { Render(); Sounds(); }

        void Render()
        {
            _time.Text = Fmt.Time(P.Remaining);
            _phase.Text = P.Running ? "до " + (DateTime.Now + P.Remaining).ToString("HH:mm") : P.PhaseName;
            _ring.Value = P.Progress;
            _ring.Energy = P.Running ? 1 : 0;
            if (P.Phase == PomoPhase.Focus) _ring.Tint(Color.FromRgb(0xFF, 0x9A, 0x6B), Color.FromRgb(0xFF, 0x3D, 0x62));
            else _ring.Tint(Color.FromRgb(0x8C, 0xEB, 0xA6), Color.FromRgb(0x2A, 0xC2, 0xB4));
            _start.Content = P.Running ? "Пауза" : P.Remaining < P.Total ? "Продолжить" : "Старт";
            _phases[(int)P.Phase].IsChecked = true;
            int all = Math.Max(1, S.PomoRounds), now = P.Round % all;
            _rounds.Children.Clear();
            for (int i = 0; i < Math.Min(all, 8); i++)
                _rounds.Children.Add(new Border { Width = i == now ? 14 : 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0), Background = i < now ? UI.Hex("#FF453A") : i == now ? Brushes.White : UI.Hex("#38FFFFFF") });
            _stats.Text = $"Сегодня: {PomodoroService.TodayCount}";
        }

        /// <summary>Дождя, волн и ветра в системном шрифте значков нет — рисуем сами.</summary>
        internal static FrameworkElement Sketch(string key)
        {
            if (key == "rain") return new WxGlyph(17, 61);
            var line = key switch
            {
                "waves" => "M1,5 q2.7,-3.4 5.4,0 t5.4,0 t5.2,0 M1,10 q2.7,-3.4 5.4,0 t5.4,0 t5.2,0 M1,15 q2.7,-3.4 5.4,0 t5.4,0 t5.2,0",
                "wind" => "M1,6 H10 a2.6,2.6 0 1 0 -2.6,-2.6 M1,10 H14 a2.6,2.6 0 1 1 -2.6,2.6 M1,14 H7.6 a2,2 0 1 1 -2,2",
                _ => null,
            };
            return line == null ? null : new System.Windows.Shapes.Path { Data = Geometry.Parse(line), Stroke = Brushes.White, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center };
        }

        void Sounds()
        {
            _sounds.Children.Clear();
            foreach (var (key, name, glyph) in Ambience.All)
                _sounds.Children.Add(UI.Tile(Sketch(key) ?? (object)glyph, name, Ambience.On.Contains(key), () => Ambience.Toggle(key)));
        }
    }
}
