using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>
    /// Весь текст песни стеной: текущая строка крупнее и ярче, остальные гаснут к краям, список плавно едет за песней.
    /// Клик по строке — перемотка к ней; колесо листает вручную, через четыре секунды стена сама вернётся к песне.
    /// </summary>
    public sealed class LyricsWall : Grid
    {
        static MediaService M => MediaService.I;
        readonly StackPanel _list = new() { VerticalAlignment = VerticalAlignment.Top };
        readonly TranslateTransform _shift = new();
        readonly List<(Border Row, TextBlock Text, TextBlock Second)> _lines = new();
        readonly StackPanel _none;
        double _size = 14;
        int _now = -2;
        DateTime _manual;

        public bool Centered { get; init; }

        /// <summary>Размер обычной строки; текущая рисуется чуть крупнее за счёт масштаба, без пересчёта переносов.</summary>
        public double Size
        {
            get => _size;
            set
            {
                if (Math.Abs(_size - value) < 0.5) return;
                _size = value;
                foreach (var l in _lines) { l.Text.FontSize = value; l.Second.FontSize = value * 0.68; }
                _now = -2;
                Dispatcher.BeginInvoke(new Action(Follow), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        public LyricsWall()
        {
            ClipToBounds = true;
            Background = Brushes.Transparent;
            _list.RenderTransform = _shift;
            _none = UI.Empty("\uE8D2", "Текста пока нет", "Он ищется сам, когда начинается песня");
            _none.VerticalAlignment = VerticalAlignment.Center;
            // Canvas не ограничивает список по высоте, поэтому строки не обрезаются под размер окна
            var room = new Canvas();
            room.Children.Add(_list);
            room.SizeChanged += (_, e) => { _list.Width = e.NewSize.Width; _now = -2; Follow(); };
            Children.Add(room);
            Children.Add(_none);
            OpacityMask = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.White, 0.12), new GradientStop(Colors.White, 0.86), new GradientStop(Colors.Transparent, 1) },
            };
            MouseWheel += (_, e) =>
            {
                if (_lines.Count == 0) return;
                double y = Math.Clamp(_shift.Y + e.Delta / 2.0, Math.Min(0, ActualHeight * 0.5 - _list.ActualHeight), ActualHeight * 0.5);
                _shift.BeginAnimation(TranslateTransform.YProperty, null);
                _shift.Y = y;
                _manual = DateTime.Now.AddSeconds(4);
                e.Handled = true;
            };
            Loaded += (_, __) =>
            {
                M.LyricsChanged -= Fill; M.LyricsChanged += Fill;
                M.LyricIndexChanged -= Follow; M.LyricIndexChanged += Follow;
                Fill();
            };
            Unloaded += (_, __) => { M.LyricsChanged -= Fill; M.LyricIndexChanged -= Follow; };
        }

        void Fill()
        {
            _list.Children.Clear();
            _lines.Clear();
            _now = -2;
            var text = M.Lyrics;
            _none.Show(text == null || text.Count == 0);
            if (text == null) return;
            var side = Centered ? TextAlignment.Center : TextAlignment.Left;
            for (int i = 0; i < text.Count; i++)
            {
                int line = i;
                var t = UI.Text(text[i].Text.Length > 0 ? text[i].Text : "♪", _size, true, Brushes.White).Own().Wrap();
                var second = UI.Text(M.Translation != null && i < M.Translation.Count ? M.Translation[i] : "", _size * 0.68, false, UI.Hex("#D0FFFFFF")).Own().Wrap();
                second.Show(second.Text.Length > 0);
                t.TextAlignment = second.TextAlignment = side;
                var row = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(12, _size * 0.26, 12, _size * 0.30), Background = Brushes.Transparent, Opacity = 0.5,
                    Child = UI.Col(t, second), RenderTransformOrigin = new Point(Centered ? 0.5 : 0, 0.5), RenderTransform = new ScaleTransform(0.94, 0.94),
                };
                if (M.LyricsSynced && M.CanSeek)
                {
                    row.Cursor = Cursors.Hand;
                    row.MouseEnter += (_, __) => row.Background = UI.Hex("#1CFFFFFF");
                    row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
                    row.MouseLeftButtonUp += (_, e) =>
                    {
                        if (line < (M.Lyrics?.Count ?? 0)) M.Seek(M.Lyrics[line].Time - TimeSpan.FromSeconds(M.LyricsOffset));
                        _manual = default;
                        e.Handled = true;
                    };
                }
                _lines.Add((row, t, second));
                _list.Children.Add(row);
            }
            Dispatcher.BeginInvoke(new Action(Follow), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        void Follow()
        {
            if (_lines.Count == 0 || ActualHeight < 20 || !IsLoaded) return;
            int now = M.LyricsSynced ? Math.Clamp(M.LyricIndex, -1, _lines.Count - 1) : -1;
            bool jump = _now == -2;
            if (now == _now) return;
            _now = now;
            for (int i = 0; i < _lines.Count; i++)
            {
                double far = Math.Abs(i - now), to = !M.LyricsSynced ? 0.92 : i == now ? 1 : Math.Max(0.30, 0.62 - far * 0.07);
                var row = _lines[i].Row;
                if (Math.Abs(row.Opacity - to) > 0.01) Move(row, OpacityProperty, to, jump);
                double k = i == now || !M.LyricsSynced ? 1 : 0.94;
                var s = (ScaleTransform)row.RenderTransform;
                if (Math.Abs(s.ScaleX - k) > 0.001) { Move(s, ScaleTransform.ScaleXProperty, k, jump); Move(s, ScaleTransform.ScaleYProperty, k, jump); }
            }
            if (DateTime.Now < _manual) return;
            if (!M.LyricsSynced) { Move(_shift, TranslateTransform.YProperty, ActualHeight * 0.12, true); return; }
            var at = _lines[Math.Max(0, now)].Row;
            double y = 0;
            foreach (var l in _lines) { if (l.Row == at) break; y += l.Row.ActualHeight; }
            Move(_shift, TranslateTransform.YProperty, ActualHeight * 0.42 - y - at.ActualHeight / 2, jump);
        }

        static void Move(IAnimatable what, DependencyProperty p, double to, bool jump) =>
            what.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(jump ? 1 : 520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
