using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>Чёрточки поверх полосы времени: где в записи начинаются песни или главы. Мышь пропускает насквозь.</summary>
    public sealed class SeekMarks : FrameworkElement
    {
        static readonly Brush Ink = Frozen();
        static Brush Frozen() { var b = new SolidColorBrush(Color.FromArgb(0xB4, 255, 255, 255)); b.Freeze(); return b; }

        static readonly Brush Loud = Soft();
        static Brush Soft() { var b = new SolidColorBrush(Color.FromArgb(0x82, 255, 255, 255)); b.Freeze(); return b; }

        IReadOnlyList<MixTrack> _tracks;
        byte[] _parts;
        double _len;

        public SeekMarks() { IsHitTestVisible = false; Height = 30; VerticalAlignment = VerticalAlignment.Center; }

        public void Set(IReadOnlyList<MixTrack> tracks, double len, byte[] parts = null)
        {
            if (ReferenceEquals(tracks, _tracks) && ReferenceEquals(parts, _parts) && System.Math.Abs(len - _len) < 0.5) return;
            (_tracks, _len, _parts) = (tracks, len, parts);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, was = 0;
            // припевы — тонкая черта под полосой
            if (_parts != null && w >= 40)
                for (int i = 0, n = _parts.Length; i < n; i++)
                {
                    if (_parts[i] != 1 + MusicEar.Peak) continue;
                    int from = i;
                    while (i + 1 < n && _parts[i + 1] == _parts[from]) i++;
                    double x = w * from / n;
                    dc.DrawRoundedRectangle(Loud, null, new Rect(x, h - 3.5, System.Math.Max(3, w * (i + 1) / n - x - 1), 2), 1, 1);
                }
            if (_tracks == null || _len <= 0 || w < 40) return;
            foreach (var t in _tracks)
            {
                double x = System.Math.Round(t.Start / _len * w);
                if (x - was < 5 || x > w - 3) continue;   // в сборнике на сто песен сплошной забор не нужен
                was = x;
                dc.DrawRoundedRectangle(Ink, null, new Rect(x - 0.75, h - 5, 1.5, 5), 0.75, 0.75);
            }
        }
    }
}
