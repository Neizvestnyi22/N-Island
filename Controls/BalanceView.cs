using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>График баланса частот: живой спектр, кривая усиления и восемь точек, которые можно тянуть. Двойной клик — точку в ноль.</summary>
    public sealed class BalanceView : FrameworkElement
    {
        const double Foot = 20;
        readonly float[] _bands = new float[AudioCapture.BandCount], _show = new float[AudioCapture.BandCount];
        readonly DispatcherTimer _tick;
        IDisposable _ear;
        int _drag = -1, _over = -1;
        int[] _tone = SoundBalance.Tone();

        public BalanceView()
        {
            Height = 150;
            Cursor = Cursors.Hand;
            _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Render, (_, __) => Frame(), Dispatcher) { IsEnabled = false };
            IsVisibleChanged += (_, __) => Listen(IsVisible);
            Loaded += (_, __) => Listen(IsVisible);
            Unloaded += (_, __) => Listen(false);
            ToolTip = I18n.T("Тяни точки вверх и вниз. Двойной клик возвращает точку на ноль");
        }

        public void Reload() { _tone = SoundBalance.Tone(); InvalidateVisual(); }

        void Listen(bool on)
        {
            if (on && IsLoaded) { _ear ??= AudioCapture.I.Use(30); _tick.Start(); }
            else { _tick.Stop(); _ear?.Dispose(); _ear = null; }
        }

        void Frame()
        {
            AudioCapture.I.Read(_bands, null, null);
            for (int i = 0; i < _show.Length; i++)
            {
                float v = Math.Min(1, _bands[i] * SoundBalance.GainOf(i));
                _show[i] += (v - _show[i]) * (v > _show[i] ? 0.6f : 0.2f);
            }
            InvalidateVisual();
        }

        double X(int zone) => (zone + 0.5) * ActualWidth / 8;
        double Y(double db) => (ActualHeight - Foot) * (0.5 - db / 28);

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight - Foot;
            if (w < 40 || h < 30) return;
            dc.DrawRoundedRectangle(UI.Hex("#14FFFFFF"), null, new Rect(0, 0, w, h), 10, 10);
            var bar = new SolidColorBrush(Color.FromArgb(0x4C, 0xFF, 0xFF, 0xFF));
            bar.Freeze();
            double step = w / 64;
            for (int i = 0; i < 64; i++)
            {
                double v = Math.Max(1.5, _show[i] * (h - 8));
                dc.DrawRoundedRectangle(bar, null, new Rect(i * step + step * 0.18, h - v, step * 0.64, v), 1.5, 1.5);
            }
            var faint = new Pen(UI.Hex("#22FFFFFF"), 1);
            dc.DrawLine(faint, new Point(0, Y(0)), new Point(w, Y(0)));
            // что в итоге сделано с каждой частотой: автоматика и ручная поправка вместе
            var line = new StreamGeometry();
            using (var g = line.Open())
                for (int i = 0; i < 64; i++)
                {
                    var p = new Point((i + 0.5) * step, Math.Clamp(Y(20 * Math.Log10(Math.Max(0.05, SoundBalance.GainOf(i)))), 3, h - 3));
                    if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true);
                }
            line.Freeze();
            dc.DrawGeometry(null, new Pen(Brushes.White, 1.8) { LineJoin = PenLineJoin.Round }, line);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            for (int z = 0; z < 8; z++)
            {
                var c = new Point(X(z), Y(_tone[z]));
                bool hot = z == _drag || z == _over;
                dc.DrawEllipse(UI.Hex(hot ? "#FFFFFFFF" : "#E0FFFFFF"), new Pen(UI.Hex("#FF17171B"), 2.5), c, hot ? 7 : 5.5, hot ? 7 : 5.5);
                string label = hot ? (_tone[z] > 0 ? "+" : "") + _tone[z] + " " + I18n.T("дБ") : I18n.T(SoundBalance.Zones[z].Name);
                var t = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 10.5, hot ? Brushes.White : UI.Dim, dpi) { MaxTextWidth = Math.Max(20, w / 8), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
                dc.DrawText(t, new Point(X(z) - w / 16, h + 4));
            }
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

        int ZoneAt(Point p) => Math.Clamp((int)(p.X / Math.Max(1, ActualWidth) * 8), 0, 7);

        void Drag(Point p)
        {
            int db = (int)Math.Round((0.5 - p.Y / Math.Max(1, ActualHeight - Foot)) * 28);
            if (Math.Abs(db) <= 1) db = 0;   // у нуля чуть прилипает
            db = Math.Clamp(db, -12, 12);
            if (_tone[_drag] == db) return;
            _tone[_drag] = db;
            SoundBalance.SetTone(_tone);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _drag = ZoneAt(e.GetPosition(this));
            if (e.ClickCount == 2) { _tone[_drag] = 0; SoundBalance.SetTone(_tone); _drag = -1; InvalidateVisual(); }
            else { CaptureMouse(); Drag(e.GetPosition(this)); }
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int z = ZoneAt(e.GetPosition(this));
            if (z != _over) { _over = z; InvalidateVisual(); }
            if (_drag >= 0) { Drag(e.GetPosition(this)); e.Handled = true; }
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _drag = -1; ReleaseMouseCapture(); InvalidateVisual(); e.Handled = true; }
        protected override void OnMouseLeave(MouseEventArgs e) { _over = -1; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            int z = ZoneAt(e.GetPosition(this));
            _tone[z] = Math.Clamp(_tone[z] + Math.Sign(e.Delta), -12, 12);
            SoundBalance.SetTone(_tone);
            InvalidateVisual();
            e.Handled = true;
        }

        // ------------------------------------------------------------------
        //  Вся настройка целиком
        // ------------------------------------------------------------------

        /// <summary>Режим, график, готовые наборы и калибровка — для настроек и окна визуализатора.</summary>
        public static FrameworkElement Card()
        {
            var view = new BalanceView();
            var note = UI.Text("", 11.5, false, UI.Dim).Wrap().M(0, 8, 0, 0);
            var modes = new Border();
            Button listen = null;
            void Note()
            {
                note.Text = I18n.T(Store.Settings.VizBalance switch
                {
                    "auto" => "Подстраивается под каждый трек сам: бас не давит, верха не теряются",
                    "calib" => SoundBalance.Calibrated ? "Работает кривая, замеренная на твоей музыке" : "Замера ещё нет: включи музыку и нажми «Калибровать»",
                    _ => "Частоты как есть, меняются только точками",
                });
            }
            void Modes()
            {
                modes.Child = UI.Tabs(new[] { ("auto", "Само"), ("calib", "По замеру"), ("off", "Как есть") }, Store.Settings.VizBalance, m => { Store.Settings.VizBalance = m; Note(); }).HA(HorizontalAlignment.Left);
            }
            void Step(double k, bool? done)
            {
                listen.Content = done == null ? I18n.T("Слушаю…") + " " + (int)(k * 100) + "%" : I18n.T("Калибровать");
                listen.IsEnabled = done != null;
                if (done == null) return;
                Modes();
                Note();
                if (done == false) note.Text = I18n.T("Музыки не слышно. Включи трек погромче и попробуй ещё раз");
            }
            listen = UI.Pill("Калибровать", SoundBalance.Calibrate, true, "Слушает музыку 10 секунд и запоминает, какие частоты поднять, а какие приглушить");
            var ready = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (name, tone) in SoundBalance.Presets)
                ready.Children.Add(UI.Pill(name, () => { SoundBalance.SetTone(tone); view.Reload(); }).Small().M(0, 0, 6, 6));
            Modes();
            Note();
            var all = UI.Col(UI.Grid("*,a").Add(modes, listen.At(0, 1)).M(0, 0, 0, 10), view, ready, note);
            all.Loaded += (_, __) => { SoundBalance.Calibrating += Step; view.Reload(); if (SoundBalance.Progress >= 0) Step(SoundBalance.Progress, null); };
            all.Unloaded += (_, __) => SoundBalance.Calibrating -= Step;
            return all;
        }
    }
}
