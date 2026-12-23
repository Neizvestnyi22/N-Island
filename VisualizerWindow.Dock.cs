using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Плеер внизу окна визуализатора и кнопки окна сверху.</summary>
    public partial class VisualizerWindow
    {
        readonly Border _dock = new()
        {
            CornerRadius = new CornerRadius(22), Padding = new Thickness(16, 10, 16, 10), Background = UI.Hex("#D8121216"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16), MaxWidth = 900, LayoutTransform = new ScaleTransform(),
        };
        readonly Border _top = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(4), Background = UI.Hex("#A8121216"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14) };
        readonly Slider _seek = UI.Slider(), _vol = UI.Slider();
        readonly TextBlock _pos = Clock(HorizontalAlignment.Left), _rem = Clock(HorizontalAlignment.Right);
        readonly TextBlock _styleName = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Width = 132, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Button _play, _shuffle, _repeat, _like, _volBtn, _panelBtn, _pin, _fullBtn, _back, _fwd;
        FrameworkElement _volBox, _sides, _draw;
        readonly StackPanel _extras = new() { Orientation = Orientation.Horizontal };
        readonly WaveBar _wave = new();
        readonly SeekMarks _marks = new();
        /// <summary>Кнопки нижнего ряда: какие из них видны и в каком порядке, решает настройка VizDock.</summary>
        readonly Dictionary<string, Button> _keys = new();
        bool _seeking, _volQuiet;

        FrameworkElement[] Chrome => new FrameworkElement[] { _dock, _top }.Concat(S.VizTrack && !_mini ? new[] { _info } : Array.Empty<FrameworkElement>()).ToArray();

        static TextBlock Clock(HorizontalAlignment side) => new() { FontSize = 11.5, Foreground = UI.Hex("#E0FFFFFF"), MinWidth = 38, HorizontalAlignment = side, TextAlignment = side == HorizontalAlignment.Left ? TextAlignment.Left : TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Tag = "no-translate" };

        static Button B(string glyph, Action click, string tip, double size = 14, double box = 34)
        {
            var b = UI.IconBtn(glyph, click, size, box, tip);
            b.Foreground = Brushes.White;
            return b;
        }

        /// <summary>Перемотка подписана числом: значок «10 секунд» есть не во всех версиях шрифта Windows.</summary>
        static Button Jump(string text, double seconds, string tip)
        {
            var b = B("", () => M.SeekBy(seconds), tip);
            b.Content = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, FontFamily = Looks.Font, Tag = "no-translate" };
            return b;
        }

        void BuildDock()
        {
            _dock.BorderBrush = _top.BorderBrush = UI.Res("SoftRimBrush");
            _top.BorderThickness = new Thickness(1);
            _seek.Foreground = _vol.Foreground = Brushes.White;

            _shuffle = B("\uE8B1", () => M.ToggleShuffle(), "Перемешать", 13);
            _back = Jump("−10", -10, "Назад на 10 секунд (,)");
            _play = B("\uF5B0", () => M.TogglePlay(), "Пауза / воспроизведение (пробел)", 20, 46);
            _fwd = Jump("+10", 10, "Вперёд на 10 секунд (.)");
            _repeat = B("\uE8EE", () => M.CycleRepeat(), "Повтор: выкл → трек → весь список", 13);
            _like = B("\uEB51", () => { bool on = M.ToggleFavorite(); SyncDock(); Flash(on ? "Сохранено" : "Убрано из сохранённого"); }, "Сохранить вместе со ссылкой");
            _volBtn = B("\uE767", () => AudioService.I.ToggleMute(), "Звук (M)");
            _vol.Width = 92;
            _vol.ValueChanged += (_, __) => { if (!_volQuiet) AudioService.I.SetVolume(_vol.Value); };
            _seek.PreviewMouseLeftButtonDown += (_, __) => _seeking = true;
            _seek.PreviewMouseLeftButtonUp += (_, __) => { if (_seeking && M.CanSeek) M.Seek(TimeSpan.FromSeconds(_seek.Value)); _seeking = false; };
            _seek.LostMouseCapture += (_, __) => _seeking = false;
            _seek.ValueChanged += (_, __) => { if (_seeking) _pos.Text = Time(TimeSpan.FromSeconds(_seek.Value)); };

            _panelBtn = B("\uE9E9", () => OpenPanel(_tab == "" ? "styles" : ""), "Рисунки и настройки (G)");

            _sides = UI.Row(_shuffle, _repeat);
            _volBox = UI.Row(_volBtn, _vol.M(4, 0, 6, 0));
            var left = UI.Row(_like, _sides);
            var play = UI.Row(B("\uE892", () => M.Prev(), "Предыдущий трек (P)", 17, 38), _back, _play.M(4, 0, 4, 0), _fwd, B("\uE893", () => M.Next(), "Следующий трек (N)", 17, 38));
            var looks = UI.Row(B("\uE76B", () => Step(-1), "Предыдущий рисунок (←)", 11, 30), _styleName, B("\uE76C", () => Step(1), "Следующий рисунок (→)", 11, 30));
            _wave.Seek += v => { if (M.CanSeek) M.Seek(TimeSpan.FromSeconds(v)); };
            FillKeys();

            var time = UI.Grid("a,*,a").Add(_pos, _seek.At(0, 1).M(10, 0, 10, 0), _wave.At(0, 1).M(10, 0, 10, 0), _marks.At(0, 1).M(10, 0, 10, 0), _rem.At(0, 2));
            var keys = UI.Grid("*,a,*").M(0, 4, 0, 0).Add(left.HA(HorizontalAlignment.Left), play.At(0, 1), UI.Row(_volBox, _panelBtn).At(0, 2).HA(HorizontalAlignment.Right));
            _draw = UI.Grid("a,*").M(0, 6, 0, 0).Add(looks, _extras.At(0, 1).HA(HorizontalAlignment.Right));
            _dock.Child = UI.Col(time, keys, _draw);
            _dock.MouseWheel += (_, e) => { Volume(Math.Sign(e.Delta)); e.Handled = true; };

            _pin = B("\uE718", () => { S.VizTop = !S.VizTop; Flash(S.VizTop ? "Окно поверх остальных" : "Окно как обычное"); }, "Поверх всех окон", 12, 30);
            _fullBtn = B("\uE740", ToggleFull, "Во весь экран (F11)", 12, 30);
            _dock.SizeChanged += (_, e) => { if (e.HeightChanged) Arrange(); };
            _top.Child = UI.Row(_pin, B("\uE73F", ToggleMini, "Маленькое окошко в углу", 12, 30), B("\uE921", () => WindowState = WindowState.Minimized, "Свернуть", 10, 30), _fullBtn, B("\uE8BB", Close, "Закрыть (Esc)", 10, 30));
            // двойной клик и перетаскивание по кнопкам — не для окна
            foreach (var b in new[] { _dock, _top }) { b.MouseLeftButtonDown += (_, e) => e.Handled = true; b.MouseRightButtonUp += (_, e) => e.Handled = true; }
            _root.Children.Add(_dock);
            _root.Children.Add(_top);
        }

        /// <summary>Что помещается в окно такого размера: сперва прячется лишнее, кнопки плеера остаются всегда.</summary>
        void Arrange()
        {
            if (_dock.Child == null) return;
            double w = ActualWidth, h = ActualHeight;
            bool small = w < 720, tiny = _mini || w < 460 || h < 280;
            _volBox.Show(!tiny);
            _sides.Show(w >= 560 && !tiny);
            _like.Show(!tiny);
            _back.Show(!tiny || w >= 360);
            _fwd.Show(!tiny || w >= 360);
            _vol.Show(!small);
            _draw.Show(!tiny && S.VizDockLooks);
            FitKeys(w);
            _dock.Margin = tiny ? new Thickness(8) : new Thickness(16, DockTop ? 104 : 16, 16, 16);   // сверху — ниже названия и кнопок окна
            _dock.Padding = tiny ? new Thickness(12, 6, 12, 6) : new Thickness(16, 10, 16, 10);
            ((ScaleTransform)_dock.LayoutTransform).ScaleX = ((ScaleTransform)_dock.LayoutTransform).ScaleY = tiny ? 1 : Math.Clamp(S.VizDockScale, 70, 140) / 100.0;
            Paint();
            ArrangeLayers(w, h, tiny);
            _info.Show(S.VizTrack && !tiny && (Layout is "scene" or "lyrics"));
            _clock.Show(S.VizClock && !tiny);
            _cover.Show(S.VizCover && M.Art != null && !_mini && Layout == "scene");
            _cover.Set(S.VizCoverShape, Math.Clamp(Math.Min(w, h) * 0.34 * S.VizCoverSize / 100, 60, 700), M.IsPlaying);
            _dock.VerticalAlignment = DockTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            _dock.MaxWidth = Math.Clamp(S.VizDockWidth, 480, 1800);
            PlaceClock(w, h);
            _title.MaxWidth = _artist.MaxWidth = Math.Clamp(w - 420, 120, 520);
            bool middle = S.VizLyricPos == "center" && !S.VizCover;
            _lyric.VerticalAlignment = middle ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            _lyric.Margin = new Thickness(tiny ? 14 : 40, 0, tiny ? 14 : 40, middle ? 0 : tiny ? 92 : DockTop ? 40 : _dock.ActualHeight * _dockScale + 34);
            _shade.VerticalAlignment = _lyric.VerticalAlignment;
            _shade.Margin = new Thickness(0, 0, 0, middle ? 0 : Math.Max(0, _lyric.Margin.Bottom - 70));
            _fullBtn.Content = _full ? "\uE73F" : "\uE740";
            FitPanel();
        }

        void PlaceClock(double w, double h)
        {
            bool center = S.VizClockPos == "center" && Layout == "scene", left = S.VizClockPos == "tl";
            var side = center ? HorizontalAlignment.Center : left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _clock.HorizontalAlignment = _time.HorizontalAlignment = _date.HorizontalAlignment = side;
            _clock.VerticalAlignment = center ? VerticalAlignment.Center : VerticalAlignment.Top;
            double top = (DockTop ? _dock.ActualHeight * _dockScale + 66 : 0) + (left && S.VizTrack ? 96 : 58);
            _clock.Margin = new Thickness(26, center ? 0 : top, 26, 0);
            _time.FontSize = Math.Clamp(Math.Min(46.0 * S.VizClockSize / 100, w * (S.VizClockSec ? 0.18 : 0.26)), 18, 260);
            _date.FontSize = Math.Clamp(_time.FontSize * 0.3, 12, 40);
        }

        static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

        void SyncDock()
        {
            foreach (var c in new[] { _cover, _bigArt }) if (c.IsVisible) c.Set(S.VizCoverShape, c.Width, M.IsPlaying);
            _play.Content = M.IsPlaying ? "\uF8AE" : "\uF5B0";
            Light(_shuffle, M.Shuffle);
            Light(_repeat, M.Repeat != 0);
            _repeat.Content = M.Repeat == 1 ? "\uE8ED" : "\uE8EE";
            _shuffle.IsEnabled = M.CanShuffle;
            _repeat.IsEnabled = M.CanRepeat;
            _like.Content = M.IsFavorite ? "\uEB52" : "\uEB51";
            _back.IsEnabled = _fwd.IsEnabled = M.CanSeek;
            SyncStyle();
            SyncTime();
            if (_vol.Tag == null) { _vol.Tag = "ready"; OnVolume(AudioService.I.Volume, AudioService.I.Muted, false); }
            if (_tab == "player") FillPanel();
        }

        void SyncStyle()
        {
            _styleName.Text = I18n.T(Visualizer.NameOf(_viz.VisualStyle));
            foreach (var (key, b) in _keys) Refresh(key, b);
            Light(_pin, S.VizTop);
            Light(_panelBtn, _tab != "");
        }

        /// <summary>Включённая кнопка — светлая подложка, а не другой цвет значка: видно на любой теме.</summary>
        static void Light(Button b, bool on)
        {
            if (on) b.Background = UI.Hex("#3AFFFFFF"); else b.ClearValue(BackgroundProperty);
        }

        void SyncTime()
        {
            bool has = M.HasTime;
            _seek.Maximum = Math.Max(1, M.Duration.TotalSeconds);
            _seek.IsEnabled = M.CanSeek;
            _seek.Opacity = M.CanSeek ? 1 : 0.5;
            _marks.Set(M.Tracks, M.Duration.TotalSeconds, M.Kind == MediaKind.Video ? null : TrackBook.I.Parts);
            if (_seeking) return;
            if (_wave.Visibility == Visibility.Visible)
            {
                _wave.Wave = TrackBook.I.Now?.Wave;
                _wave.CanSeek = M.CanSeek;
                _wave.Repeat = M.LoopA is TimeSpan a && M.LoopB is TimeSpan b ? (a.TotalSeconds, b.TotalSeconds) : null;
                _wave.Set(has ? M.Position.TotalSeconds : 0, M.Duration.TotalSeconds);
            }
            _seek.Value = has ? Math.Min(M.Position.TotalSeconds, _seek.Maximum) : 0;
            _pos.Text = has ? Time(M.Position) : "";
            _rem.Text = has ? Time(M.Duration) : "";
        }

        void OnVolume(double v, bool muted, bool _)
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnVolume(v, muted, _))); return; }
            _volQuiet = true;
            _vol.Value = muted ? 0 : v;
            _volQuiet = false;
            _volBtn.Content = muted || v <= 0.001 ? "\uE74F" : v < 0.34 ? "\uE993" : v < 0.67 ? "\uE994" : "\uE995";
        }

        void Volume(int dir)
        {
            double v = Math.Clamp(AudioService.I.Volume + dir * 0.05, 0, 1);
            AudioService.I.SetVolume(v);
            Flash(I18n.T("Громкость: ") + Math.Round(v * 100) + "%", 1.2);
        }
    }
}
