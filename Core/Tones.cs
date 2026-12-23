using System;
using System.Windows.Media;
using NIsland.Services;

namespace NIsland.Core
{
    /// <summary>
    /// Цвета для музыки: обложка задаёт характер, тема — где этому цвету можно быть. Фон остаётся тёмным фоном темы с лёгким оттенком обложки,
    /// рисунок — узнаваемый цвет обложки, чуть сдвинутый к акценту темы, а текст — почти белый с тем же оттенком.
    /// Яркость рисунка и текста подбирается по контрасту с фоном, поэтому тёмная обложка не прячет ни полосы, ни строку песни.
    /// </summary>
    public readonly record struct Tones(Color Ground, Color Mark, Color Ink, Color Dim)
    {
        /// <summary>Для того, что играет сейчас. Нет обложки — берём акцент.</summary>
        public static Tones Now
        {
            get
            {
                var m = MediaService.I;
                var accent = (System.Windows.Application.Current?.Resources["AccentBrush"] as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
                return Of(m.Art != null ? m.ArtColor : accent, Presets.Current, Store.Settings.VizThemeMix / 100.0);
            }
        }

        /// <param name="mix">Насколько слушаться темы: 0 — только обложка, 1 — сильный сдвиг к теме.</param>
        public static Tones Of(Color cover, StylePreset theme, double mix)
        {
            mix = Math.Clamp(mix, 0, 1);
            Color a = ColorUtil.Parse(theme.Bg1, Colors.Black), b = ColorUtil.Parse(theme.Bg2, Colors.Black), accent = ColorUtil.Parse(theme.Accent, Colors.White);
            a.A = b.A = 255;
            var bg = ColorUtil.Mix(a, b, 0.5);
            ColorUtil.Hsv(cover, out var h, out var s, out var v);
            ColorUtil.Hsv(accent, out var th, out var ts, out _);
            if (ts > 0.15 && s > 0.08)
            {
                // к акценту темы — кратчайшей дугой, но не дальше 40°: обложку должно быть можно узнать
                double arc = ((th - h) % 360 + 540) % 360 - 180;
                h += Math.Clamp(arc * 0.5, -40, 40) * mix;
                s += (Math.Min(s, 0.85) * (0.75 + 0.25 * ts) - s) * mix;
            }
            else if (ts <= 0.15) s *= 1 - 0.22 * mix;   // у чёрно-белой темы и цвет спокойнее

            // фон: тема, в которую капнули цветом обложки
            var ground = ColorUtil.Mix(bg, ColorUtil.Hsv(h, Math.Min(s, 0.8), 0.42), 0.34 - 0.18 * mix);
            for (int i = 0; i < 20 && Light(ground) > 0.045; i++) ground = ColorUtil.Mix(ground, Colors.Black, 0.12);

            var mark = ColorUtil.Hsv(h, Math.Min(s, 0.88), Math.Clamp(v, 0.82, 1));
            for (int i = 0; i < 24 && Contrast(mark, ground) < 5; i++) mark = ColorUtil.Mix(mark, Colors.White, 0.07);
            var ink = ColorUtil.Mix(Colors.White, mark, 0.16);
            for (int i = 0; i < 12 && Contrast(ink, ground) < 12; i++) ink = ColorUtil.Mix(ink, Colors.White, 0.25);
            return new Tones(ground, mark, ink, ColorUtil.Mix(ink, ground, 0.26));
        }

        static double Light(Color c)
        {
            static double L(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
        }

        /// <summary>Контраст по WCAG: 4,5 — читаемый текст, 21 — чёрное на белом.</summary>
        public static double Contrast(Color a, Color b)
        {
            double x = Light(a), y = Light(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
    }
}
