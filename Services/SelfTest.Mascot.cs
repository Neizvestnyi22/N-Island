using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Controls;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Кадры всех повадок и танца: по строке на повадку. Файл — PNG, рядом — время кадра.</summary>
        static int MascotFilm(string output)
        {
            const int S = 96, N = 8;
            var only = System.Environment.GetEnvironmentVariable("NI_SKINS")?.Split(',');
            var rows = new List<(string Skin, string Act, int Style, int Part)>();
            // NI_SKINS=dance — только танцы: каждый вид музыки в каждый момент песни
            bool dances = only is { Length: 1 } && only[0] == "dance";
            foreach (var (skin, _) in Mascot.Skins.Where(s => only == null || only.Contains(s.Key)))
                foreach (var a in MascotRig.ActsOf(skin)) rows.Add((skin, a, 1, 1));
            foreach (var c in MascotRig.CommonActs) if (only == null || only[0] == "common") rows.Add(("blob", c, 1, 1));
            for (int i = 0; i < 24; i++) if (dances || only == null && i % 7 == 0) rows.Add((new[] { "blob", "cat", "dragon", "robot", "bunny", "penguin" }[i / 4], null, i / 4, i % 4));
            var watch = Stopwatch.StartNew();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                int cols = 2, high = (rows.Count + cols - 1) / cols;
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(16, 16, 20)), null, new Rect(0, 0, (S * N + 70) * cols, high * S));
                for (int r = 0; r < rows.Count; r++)
                {
                    double x = r / high * (S * N + 70), y = r % high * S;
                    var film = MascotRig.Film(rows[r].Skin, rows[r].Act, N, S, rows[r].Style, rows[r].Part);
                    for (int f = 0; f < N; f++) dc.DrawImage(film[f], new Rect(x + 70 + f * S, y, S, S));
                    dc.DrawText(new FormattedText(rows[r].Skin + "\n" + (rows[r].Act ?? MusicEar.Styles[rows[r].Style] + "\n" + MusicEar.Parts[rows[r].Part]), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, 1), new Point(x + 6, y + 34));
                }
                watch.Stop();
            }
            var size = VisualTreeHelper.GetDescendantBounds(dv);
            var bmp = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(output)) enc.Save(f);
            File.WriteAllText(output + ".txt", $"повадок {rows.Count}, кадр {watch.Elapsed.TotalMilliseconds / rows.Count / N:0.0} мс вместе с шагами движения");
            return 0;
        }
    }
}
