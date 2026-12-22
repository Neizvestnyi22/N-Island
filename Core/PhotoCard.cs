using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NIsland.Services;

namespace NIsland.Core
{
    /// <summary>Картинки для бота: погода под живым небом, итоги музыки, витрина тем, цвета обложки. Фон считает то же ядро, что и остров.</summary>
    public static class PhotoCard
    {
        const int W = 1080;
        static readonly Color Ink = Color.White, Soft = Color.FromArgb(214, 255, 255, 255), Glass = Color.FromArgb(46, 255, 255, 255);

        static Bitmap Canvas(int[] px, int h)
        {
            var b = new Bitmap(W, h, PixelFormat.Format32bppRgb);
            var d = b.LockBits(new Rectangle(0, 0, W, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try { for (int y = 0; y < h; y++) Marshal.Copy(px, y * W, d.Scan0 + y * d.Stride, W); } finally { b.UnlockBits(d); }
            return b;
        }

        static int[] Scene(string scene, int h)
        {
            var px = new int[W * h];
            Scenery.Render(scene, W, h, false).CopyPixels(px, W * 4, 0);
            return px;
        }

        static Graphics Pen(Bitmap b)
        {
            var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            return g;
        }

        static GraphicsPath Round(RectangleF r, float q)
        {
            var p = new GraphicsPath();
            q = Math.Min(q, Math.Min(r.Width, r.Height) / 2) * 2;
            p.AddArc(r.X, r.Y, q, q, 180, 90); p.AddArc(r.Right - q, r.Y, q, q, 270, 90);
            p.AddArc(r.Right - q, r.Bottom - q, q, q, 0, 90); p.AddArc(r.X, r.Bottom - q, q, q, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Fill(Graphics g, RectangleF r, float q, Color c) { using var p = Round(r, q); using var b = new SolidBrush(c); g.FillPath(b, p); }

        /// <summary>Мягкая тень под текстом: сверху вниз от a до b.</summary>
        static void Shade(Graphics g, int h, int a, int b)
        {
            using var br = new LinearGradientBrush(new Rectangle(0, -1, W, h + 2), Color.FromArgb(a, 0, 4, 14), Color.FromArgb(b, 0, 4, 14), 90f);
            g.FillRectangle(br, 0, 0, W, h);
        }

        static float Text(Graphics g, string s, float size, Color c, float x, float y, bool bold = false, int align = 0, float max = 0)
        {
            using var f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size, GraphicsUnit.Pixel);
            using var b = new SolidBrush(c);
            using var sf = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
            float w = g.MeasureString(s, f, 4000, sf).Width;
            if (max > 0) w = Math.Min(w, max);
            float left = align == 0 ? x : align == 1 ? x - w / 2 : x - w;
            g.DrawString(s, f, b, new RectangleF(left, y, w + 3, size * 1.5f), sf);
            return w;
        }

        static byte[] Png(Bitmap b) { using var m = new MemoryStream(); b.Save(m, ImageFormat.Png); return m.ToArray(); }

        /// <summary>Погода: небо как за окном, крупная температура, показатели и шесть ближайших часов или дней.</summary>
        public static byte[] Weather(WeatherNow w, bool days)
        {
            const int H = 620;
            var px = new int[W * H];
            var sky = Sky.Of(w, 0.45, 0.88);
            sky.Time = 40; sky.Dpi = 2;
            if (!Rust.Sky(px, W, H, sky)) px = Scene("folds|#0A1020,#1C3458,#4E82B8,#BFE0FF", H);
            using var b = Canvas(px, H);
            using var g = Pen(b);
            Shade(g, H, 40, 170);
            Text(g, w.City, 40, Ink, 56, 44, true, 0, 620);
            Text(g, w.Now.ToString("dddd, d MMMM · HH:mm", Fmt.Ru), 25, Soft, 58, 100);
            float x = 50 + Text(g, Wx.T(w.Temp), 170, Ink, 50, 124);
            Text(g, I18n.T(WeatherService.Describe(w.Code).Text), 36, Ink, x + 14, 208, true, 0, 460);
            Text(g, I18n.T("ощущается") + " " + Wx.T(w.Feels), 26, Soft, x + 16, 258);

            var facts = new List<(string, string)> { (I18n.T("Ветер"), Wx.Wind(w.Wind)), (I18n.T("Влажность"), Math.Round(w.Humidity) + "%"), (I18n.T("Давление"), w.Pressure > 0 ? Wx.Pressure(w.Pressure) : "—") };
            if (w.Sunrise is { } sr && w.Sunset is { } ss) facts.Add((I18n.T("Солнце"), $"{sr:H:mm}–{ss:H:mm}"));
            if (w.Aqi is int a) facts.Add((I18n.T("Воздух"), I18n.T(WeatherService.AqiText(a).Text)));
            float cw = (W - 112f) / facts.Count;
            for (int i = 0; i < facts.Count; i++)
            {
                Text(g, facts[i].Item1, 21, Soft, 58 + i * cw, 340);
                Text(g, facts[i].Item2, 27, Ink, 58 + i * cw, 367, true, 0, cw - 14);
            }

            Fill(g, new RectangleF(40, 428, W - 80, 156), 34, Glass);
            var cells = days
                ? w.Days.Take(7).Select((d, i) => (Top: i == 0 ? I18n.T("Сегодня") : Fmt.Cap(d.Day.ToString("ddd", Fmt.Ru)), d.Code, Day: true, Low: Wx.T(d.Max), Sub: Wx.T(d.Min))).ToList()
                : w.Hours.Where(h => h.T >= w.Now.AddMinutes(-59)).Where((_, i) => i % 2 == 0).Take(8)
                    .Select((h, i) => (Top: i == 0 ? I18n.T("Сейчас") : h.T.ToString("HH:mm"), h.Code, Day: Sky.SunAt(h.T, w.Sunrise, w.Sunset).Height > 0, Low: Wx.T(h.Temp), Sub: h.Rain >= 20 ? h.Rain + "%" : "")).ToList();
            if (cells.Count > 0)
            {
                float c = (W - 100f) / cells.Count;
                for (int i = 0; i < cells.Count; i++)
                {
                    float m = 50 + c * i + c / 2;
                    Text(g, cells[i].Top, 21, Soft, m, 442, false, 1);
                    Icon(g, cells[i].Code, cells[i].Day, m, 495);
                    Text(g, cells[i].Low, 27, Ink, m, 524, true, 1);
                    if (cells[i].Sub != "") Text(g, cells[i].Sub, 19, days ? Soft : Color.FromArgb(255, 150, 208, 255), m, 556, false, 1);
                }
            }
            return Png(b);
        }

        static void Icon(Graphics g, int code, bool day, float x, float y)
        {
            using var sun = new SolidBrush(Color.FromArgb(255, 255, 206, 92)); using var moon = new SolidBrush(Color.FromArgb(255, 226, 232, 246)); using var cloud = new SolidBrush(Color.FromArgb(255, 240, 244, 250));
            using var drop = new Pen(Color.FromArgb(255, 130, 196, 255), 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            void Cloud(float dx, float dy, float k)
            {
                g.FillEllipse(cloud, x + dx - 20 * k, y + dy - 6 * k, 20 * k, 20 * k); g.FillEllipse(cloud, x + dx - 11 * k, y + dy - 15 * k, 26 * k, 26 * k);
                g.FillEllipse(cloud, x + dx + 3 * k, y + dy - 5 * k, 19 * k, 19 * k); g.FillRectangle(cloud, x + dx - 10 * k, y + dy + 4 * k, 23 * k, 10 * k);
            }
            void Body(float dx, float dy, float r)
            {
                if (day) { g.FillEllipse(sun, x + dx - r, y + dy - r, r * 2, r * 2); return; }
                using var p = new GraphicsPath();
                p.AddArc(x + dx - r, y + dy - r, r * 2, r * 2, 300, 270);
                p.AddArc(x + dx - r * 0.35f, y + dy - r * 1.15f, r * 1.6f, r * 1.6f, 190, -200);
                p.CloseFigure();
                g.FillPath(moon, p);
            }
            if (code == 0) { Body(0, 0, 15); return; }
            if (code is 1 or 2) { Body(9, -9, 11); Cloud(-2, 4, 0.9f); return; }
            Cloud(0, code is 3 or 45 or 48 ? 0 : -5, 1);
            if (code is 71 or 73 or 75 or 77 or 85 or 86) for (int i = -1; i < 2; i++) g.FillEllipse(cloud, x + i * 11 - 2.5f, y + 14 + (i & 1) * 4, 5, 5);
            else if (code >= 51) for (int i = -1; i < 2; i++) g.DrawLine(drop, x + i * 10 + 2, y + 13, x + i * 10 - 2, y + 21);
            if (code >= 95) { using var bolt = new Pen(Color.FromArgb(255, 255, 206, 92), 3.4f) { LineJoin = LineJoin.Round }; g.DrawLines(bolt, new PointF[] { new(x + 3, y + 5), new(x - 4, y + 14), new(x + 4, y + 14), new(x - 3, y + 24) }); }
        }

        /// <summary>Итоги музыки за период.</summary>
        public static byte[] Music(TrackBook.Sum t, string period)
        {
            const int H = 900;
            using var b = Canvas(Scene("silk|#0C0716,#3A1B5E,#9A3E8E,#FFC2A8", H), H);
            using var g = Pen(b);
            Shade(g, H, 96, 176);
            Text(g, I18n.T("Моя музыка"), 48, Ink, 60, 50, true);
            Text(g, period, 26, Soft, 62, 114);
            string time = t.Seconds >= 3600 ? $"{t.Seconds / 3600} {I18n.T("ч")} {t.Seconds / 60 % 60} {I18n.T("мин")}" : $"{t.Seconds / 60} {I18n.T("мин")}";
            var big = new[] { (time, "слушал музыку"), (t.Tracks.ToString(), "песен"), (t.Streak.ToString(), "дней подряд"), (t.BestHour < 0 ? "—" : $"{t.BestHour}:00", "любимый час") };
            float[] at = { 60, 440, 640, 850 };
            for (int i = 0; i < 4; i++) { Text(g, big[i].Item1, 44, Ink, at[i], 178, true); Text(g, I18n.T(big[i].Item2), 21, Soft, at[i] + 2, 236); }

            void Top(string title, List<(string Name, int Sec)> list, float x)
            {
                var box = new RectangleF(x, 296, 466, 400);
                Fill(g, box, 32, Glass);
                Text(g, I18n.T(title), 25, Ink, x + 28, 318, true);
                int max = Math.Max(1, list.Count > 0 ? list[0].Sec : 1);
                for (int i = 0; i < Math.Min(5, list.Count); i++)
                {
                    float y = 366 + i * 64;
                    Text(g, (i + 1).ToString(), 25, i == 0 ? Color.FromArgb(255, 255, 214, 140) : Soft, x + 28, y + 4, true);
                    Text(g, list[i].Name, 24, Ink, x + 62, y, true, 0, 300);
                    Text(g, $"{Math.Max(1, list[i].Sec / 60)} {I18n.T("мин")}", 20, Soft, x + 440, y + 4, false, 2);
                    Fill(g, new RectangleF(x + 62, y + 38, 376, 7), 4, Color.FromArgb(40, 255, 255, 255));
                    Fill(g, new RectangleF(x + 62, y + 38, Math.Max(7, 376f * list[i].Sec / max), 7), 4, Color.FromArgb(235, 255, 196, 168));
                }
                if (list.Count == 0) Text(g, I18n.T("Пока пусто"), 23, Soft, x + 28, 372);
            }
            Top("Исполнители", t.Artists, 60);
            Top("Песни", t.Songs, 554);

            Text(g, I18n.T("Последние семь дней"), 22, Soft, 62, 722);
            int peak = Math.Max(1, t.Week.Max());
            for (int i = 0; i < 7; i++)
            {
                float x = 64 + i * 137f, h = 64f * t.Week[i] / peak;
                Fill(g, new RectangleF(x, 832 - 64, 110, 64), 12, Color.FromArgb(26, 255, 255, 255));
                if (t.Week[i] > 0) Fill(g, new RectangleF(x, 832 - Math.Max(10, h), 110, Math.Max(10, h)), 12, i == 6 ? Color.FromArgb(245, 255, 214, 168) : Color.FromArgb(150, 255, 214, 200));
                Text(g, Fmt.Cap(DateTime.Today.AddDays(i - 6).ToString("ddd", Fmt.Ru)), 20, Soft, x + 55, 842, false, 1);
            }
            return Png(b);
        }

        /// <summary>Витрина: темы острова плитками с названиями. Отмеченная обведена.</summary>
        public static byte[] Themes(IReadOnlyList<StylePreset> list, string current)
        {
            int cols = 3, rows = (list.Count + cols - 1) / cols, h = 40 + rows * 236;
            using var b = new Bitmap(W, h, PixelFormat.Format32bppRgb);
            using var g = Pen(b);
            g.Clear(Color.FromArgb(18, 18, 21));
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                var r = new RectangleF(32 + i % cols * 344, 32 + i / cols * 236, 328, 168);
                using var path = Round(r, 40);
                Bitmap pic = null;
                try
                {
                    if (p.Scene is { } scene && Scenery.Get(scene, 328, 168) is { } src)
                    {
                        var px = new int[src.PixelWidth * src.PixelHeight];
                        src.CopyPixels(px, src.PixelWidth * 4, 0);
                        pic = new Bitmap(src.PixelWidth, src.PixelHeight, PixelFormat.Format32bppRgb);
                        var d = pic.LockBits(new Rectangle(0, 0, pic.Width, pic.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                        for (int y = 0; y < pic.Height; y++) Marshal.Copy(px, y * pic.Width, d.Scan0 + y * d.Stride, pic.Width);
                        pic.UnlockBits(d);
                    }
                    Brush fill;
                    if (pic != null) { var t = new TextureBrush(pic); t.TranslateTransform(r.X, r.Y); t.ScaleTransform(r.Width / pic.Width, r.Height / pic.Height); fill = t; }
                    else fill = new LinearGradientBrush(r, ColorTranslator.FromHtml(p.Bg1), ColorTranslator.FromHtml(p.Bg2), 60f);
                    using (fill) g.FillPath(fill, path);
                }
                finally { pic?.Dispose(); }
                using (var pen = new Pen(p.Key == current ? Color.White : Color.FromArgb(56, 255, 255, 255), p.Key == current ? 5 : 2)) g.DrawPath(pen, path);
                using (var dot = new SolidBrush(ColorTranslator.FromHtml(p.Accent))) g.FillEllipse(dot, r.Right - 46, r.Bottom - 46, 22, 22);
                Text(g, $"{i + 1}. {I18n.T(p.Name)}", 25, Ink, r.X + r.Width / 2, r.Bottom + 12, p.Key == current, 1, 326);
            }
            return Png(b);
        }

        /// <summary>Главные цвета картинки: до шести, непохожих друг на друга, по убыванию площади.</summary>
        public static List<Color> Colors(Bitmap src)
        {
            using var small = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(src, 0, 0, 64, 64); }
            var bins = new Dictionary<int, (long R, long G, long B, int N)>();
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    var c = small.GetPixel(x, y);
                    if (c.A < 128) continue;
                    int k = c.R >> 5 << 6 | c.G >> 5 << 3 | c.B >> 5;
                    var v = bins.GetValueOrDefault(k);
                    bins[k] = (v.R + c.R, v.G + c.G, v.B + c.B, v.N + 1);
                }
            var res = new List<Color>();
            // яркие пятна важнее большого серого фона
            foreach (var v in bins.Values.OrderByDescending(v => v.N * (1 + 2 * Color.FromArgb((int)(v.R / v.N), (int)(v.G / v.N), (int)(v.B / v.N)).GetSaturation())))
            {
                var c = Color.FromArgb((int)(v.R / v.N), (int)(v.G / v.N), (int)(v.B / v.N));
                if (res.Any(o => Math.Abs(o.R - c.R) + Math.Abs(o.G - c.G) + Math.Abs(o.B - c.B) < 84)) continue;
                res.Add(c);
                if (res.Count == 6) break;
            }
            return res;
        }

        public static byte[] Palette(Bitmap src, IReadOnlyList<Color> colors)
        {
            const int H = 420;
            using var b = new Bitmap(W, H, PixelFormat.Format32bppRgb);
            using var g = Pen(b);
            g.Clear(Color.FromArgb(18, 18, 21));
            using (var path = Round(new RectangleF(36, 36, 348, 348), 44))
            {
                g.SetClip(path);
                float k = Math.Max(348f / src.Width, 348f / src.Height);
                g.DrawImage(src, 36 + (348 - src.Width * k) / 2, 36 + (348 - src.Height * k) / 2, src.Width * k, src.Height * k);
                g.ResetClip();
            }
            float cw = (W - 420 - 36f - 14 * (Math.Max(1, colors.Count) - 1)) / Math.Max(1, colors.Count);
            for (int i = 0; i < colors.Count; i++)
            {
                var c = colors[i];
                var r = new RectangleF(420 + i * (cw + 14), 36, cw, 348);
                Fill(g, r, 30, c);
                bool dark = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 < 150;
                Text(g, $"{c.R:X2}{c.G:X2}{c.B:X2}", Math.Min(22, cw / 4.4f), dark ? Color.White : Color.FromArgb(20, 20, 24), r.X + cw / 2, 340, true, 1);
            }
            return Png(b);
        }
    }
}
