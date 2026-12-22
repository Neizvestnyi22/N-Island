using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>
    /// Полоса перемотки в форме самого трека: столбики — громкость, которую остров запомнил, пока трек играл.
    /// Ещё не слышанное место — короткие штрихи. Перерисовывается, только когда сдвинулся столбик.
    /// </summary>
    public sealed class WaveBar : FrameworkElement
    {
        double _pos, _len = 1, _hover = -1;
        int _drawn = -1;
        bool _drag;
        Brush _done = Brushes.White;
        static readonly Brush Rest = Frozen(0x4A), Unknown = Frozen(0x2C), Loop = Frozen(0x1E);

        static Brush Frozen(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }

        public byte[] Wave { get; set; }
        public bool CanSeek { get; set; }
        /// <summary>Отрезок повтора A–B в секундах.</summary>
        public (double A, double B)? Repeat { get; set; }
        /// <summary>Отпустили мышь — перемотать на эту секунду.</summary>
        public event Action<double> Seek;
        /// <summary>Мышь над секундой трека (−1 — ушла).</summary>
        public event Action<double> Peek;

        public WaveBar()
        {
            Height = 28;
            Cursor = Cursors.Hand;
            SnapsToDevicePixels = true;
        }

        public Color Tint { set { var b = new SolidColorBrush(value); b.Freeze(); _done = b; _drawn = -1; } }

        public void Set(double pos, double len)
        {
            _len = Math.Max(1, len);
            if (!_drag) _pos = Math.Clamp(pos, 0, _len);
            int px = (int)(_pos / _len * Math.Max(1, ActualWidth));
            if (px == _drawn) return;
            _drawn = px;
            InvalidateVisual();
        }

        public void Redraw() { _drawn = -1; InvalidateVisual(); }

        double At(MouseEventArgs e) => Math.Clamp(e.GetPosition(this).X / Math.Max(1, ActualWidth), 0, 1) * _len;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _hover = At(e);
            if (_drag) _pos = _hover;
            Peek?.Invoke(_hover);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e) { if (_drag) return; _hover = -1; Peek?.Invoke(-1); InvalidateVisual(); }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!CanSeek) return;
            _drag = CaptureMouse();
            _pos = At(e);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!_drag) return;
            _drag = false;
            ReleaseMouseCapture();
            Seek?.Invoke(_pos);
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { _drag = false; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 8) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (Repeat is { } r) dc.DrawRoundedRectangle(Loop, null, new Rect(r.A / _len * w, 0, Math.Max(2, (r.B - r.A) / _len * w), h), 5, 5);

            const double step = 4, bar = 2.4;
            int n = (int)(w / step);
            int max = 1;
            if (Wave != null) foreach (var v in Wave) if (v > max) max = v;
            double edge = _pos / _len * w, over = _hover >= 0 ? _hover / _len * w : -1;
            var done = new StreamGeometry(); var rest = new StreamGeometry(); var dim = new StreamGeometry();
            using (var d = done.Open()) using (var s = rest.Open()) using (var u = dim.Open())
                for (int i = 0; i < n; i++)
                {
                    double x = i * step + step / 2, v = Level(i, n, max);
                    // столбики под мышью подрастают — видно, куда попадёт щелчок
                    double lift = over >= 0 ? Math.Max(0, 1 - Math.Abs(x - over) / 22) * 0.22 : 0;
                    double tall = Math.Clamp((v < 0 ? 0.12 : 0.14 + 0.86 * Math.Pow(v, 1.5)) + lift, 0.12, 1) * (h - bar);
                    var g = x <= edge ? d : v < 0 ? u : s;
                    g.BeginFigure(new Point(x, (h - tall) / 2), false, false);
                    g.LineTo(new Point(x, (h + tall) / 2), true, false);
                }
            Pen P(Brush b) { var p = new Pen(b, bar) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
            done.Freeze(); rest.Freeze(); dim.Freeze();
            dc.DrawGeometry(null, P(Unknown), dim);
            dc.DrawGeometry(null, P(Rest), rest);
            dc.DrawGeometry(null, P(_done), done);
        }

        /// <summary>Громкость столбика 0…1 или −1, если это место ещё не слышали.</summary>
        double Level(int i, int n, int max)
        {
            if (Wave == null) return -1;
            int a = i * Wave.Length / n, b = Math.Max(a + 1, (i + 1) * Wave.Length / n);
            int sum = 0, cnt = 0;
            for (int k = a; k < b && k < Wave.Length; k++) if (Wave[k] > 0) { sum += Wave[k]; cnt++; }
            return cnt == 0 ? -1 : sum / (double)cnt / max;
        }
    }
}
