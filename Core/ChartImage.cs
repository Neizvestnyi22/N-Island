using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace NIsland.Core
{
    /// <summary>График картинкой (PNG) для чата: линии с подписями осей и столбики. Одна ось Y на график.</summary>
    public static class ChartImage
    {
        public sealed record Series(string Name, Color Color, IReadOnlyList<double> Values);

        static readonly Color Bg = Color.FromArgb(22, 24, 29), Grid = Color.FromArgb(44, 48, 56), Ink = Color.FromArgb(238, 240, 244), Dim = Color.FromArgb(146, 152, 164);
        public static readonly Color Blue = Color.FromArgb(92, 157, 255), Amber = Color.FromArgb(240, 168, 72), Green = Color.FromArgb(86, 196, 128), Rose = Color.FromArgb(236, 106, 126);

        /// <param name="labels">подписи под осью X, равномерно от начала до конца</param>
        /// <param name="max">верх оси; NaN — по данным</param>
        /// <param name="bars">столбики снизу 0…100 (вероятность дождя)</param>
        public static byte[] Render(string title, string sub, IReadOnlyList<Series> series, IReadOnlyList<string> labels, Func<double, string> fmt, double min = 0, double max = double.NaN, IReadOnlyList<double> bars = null, string barName = null)
        {
            const int W = 1120, H = 620, L = 92, R = 36, Top = 138, B = 74;
            var all = series.SelectMany(s => s.Values).Where(v => !double.IsNaN(v)).ToList();
            if (double.IsNaN(min)) min = all.Count > 0 ? all.Min() : 0;
            if (double.IsNaN(max)) max = all.Count > 0 ? all.Max() : 1;
            if (max - min < 1e-9) max = min + 1;
            double step = Nice((max - min) / 4);
            min = Math.Floor(min / step) * step; max = Math.Ceiling(max / step) * step;

            using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Bg);
            using var fT = new Font("Segoe UI Semibold", 24, GraphicsUnit.Pixel); using var fS = new Font("Segoe UI", 17, GraphicsUnit.Pixel); using var fA = new Font("Segoe UI", 16, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Ink); using var dim = new SolidBrush(Dim); using var grid = new Pen(Grid, 1);
            g.DrawString(title, fT, ink, 32, 26);
            if (!string.IsNullOrEmpty(sub)) g.DrawString(sub, fS, dim, 33, 62);

            int pw = W - L - R, ph = H - Top - B;
            float Y(double v) => (float)(Top + ph * (1 - (v - min) / (max - min)));
            for (double v = min; v <= max + step / 2; v += step)
            {
                g.DrawLine(grid, L, Y(v), W - R, Y(v));
                var t = fmt(v); var sz = g.MeasureString(t, fA);
                g.DrawString(t, fA, dim, L - sz.Width - 8, Y(v) - sz.Height / 2);
            }
            for (int i = 0; i < labels.Count; i++)
            {
                float x = L + (labels.Count == 1 ? 0 : pw * i / (float)(labels.Count - 1));
                var sz = g.MeasureString(labels[i], fA);
                g.DrawString(labels[i], fA, dim, Math.Clamp(x - sz.Width / 2, 4, W - sz.Width - 4), H - B + 14);
            }
            if (bars is { Count: > 0 })
            {
                using var br = new SolidBrush(Color.FromArgb(70, Blue));
                float bw = pw / (float)bars.Count;
                for (int i = 0; i < bars.Count; i++)
                    if (bars[i] > 0) { float h = (float)(ph * Math.Min(100, bars[i]) / 100); g.FillRectangle(br, L + i * bw + 2, Top + ph - h, Math.Max(1, bw - 4), h); }
            }
            foreach (var s in series)
            {
                int n = s.Values.Count;
                var pts = new List<PointF>();
                for (int i = 0; i < n; i++)
                {
                    if (double.IsNaN(s.Values[i])) continue;
                    pts.Add(new PointF(L + (n == 1 ? 0 : pw * i / (float)(n - 1)), Y(Math.Clamp(s.Values[i], min, max))));
                }
                if (pts.Count == 0) continue;
                using var pen = new Pen(s.Color, 3.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                if (pts.Count > 1) g.DrawLines(pen, pts.ToArray());
                using var dot = new SolidBrush(s.Color);
                g.FillEllipse(dot, pts[^1].X - 6, pts[^1].Y - 6, 12, 12);
            }
            // легенда — только когда линий больше одной или есть столбики
            float lx = 34;
            if (series.Count > 1 || bars != null)
                foreach (var (name, color) in series.Select(s => (s.Name, s.Color)).Concat(bars != null ? new[] { (barName, Color.FromArgb(150, Blue)) } : Array.Empty<(string, Color)>()))
                {
                    using var b = new SolidBrush(color);
                    g.FillEllipse(b, lx, 99, 12, 12);
                    g.DrawString(name, fA, ink, lx + 18, 94);
                    lx += g.MeasureString(name, fA).Width + 42;
                }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }

        static double Nice(double x)
        {
            if (x <= 0) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(x))), f = x / p;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * p;
        }
    }
}
