using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Services;

namespace NIsland.Core
{
    /// <summary>Небо из прогноза: что рисовать ядру (native/src/sky.rs) — и живая карточка погоды, и фон острова.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Sky
    {
        public float Time, Sun, At, Moon, Cloud, Rain, Snow, Fog, Storm, Wind, Dpi, Fade;

        /// <summary>Фаза луны 0…1: 0 — новолуние, 0,5 — полнолуние.</summary>
        public static double Phase(DateTime utc)
        {
            double d = (utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays / 29.530588853;
            return d - Math.Floor(d);
        }

        /// <summary>Высота солнца (1 — полдень, 0 — восход и закат, −1 — середина ночи) и доля пройденного дня или ночи.</summary>
        public static (double Height, double Part) SunAt(DateTime now, DateTime? rise, DateTime? set)
        {
            double r = (rise ?? now.Date.AddHours(7)).TimeOfDay.TotalHours, s = (set ?? now.Date.AddHours(19)).TimeOfDay.TotalHours, t = now.TimeOfDay.TotalHours;
            if (s - r < 0.5) (r, s) = (7, 19);
            if (t >= r && t <= s) { double p = (t - r) / (s - r); return (Math.Sin(p * Math.PI), p); }
            double n = ((t - s + 24) % 24) / (24 - (s - r));
            return (-Math.Sin(n * Math.PI), n);
        }

        public static Sky Of(WeatherNow w, double from = 0.12, double to = 0.90) => Of(w.Code, w.Cloud / 100, w.Wind, w.WindDir, SunAt(w.Now, w.Sunrise, w.Sunset), from, to);

        public static Sky Of(int code, double cloud, double wind, double dir, (double Height, double Part) sun, double from = 0.12, double to = 0.90)
        {
            var (least, rain, snow, fog, storm) = code switch
            {
                0 => (0.0, 0.0, 0.0, 0.0, 0.0),
                1 => (0.22, 0, 0, 0, 0),
                2 => (0.45, 0, 0, 0, 0),
                3 => (0.86, 0, 0, 0, 0),
                45 or 48 => (0.45, 0, 0, 0.85, 0),
                51 or 56 or 61 or 66 or 80 => (0.80, 0.35, 0, 0, 0),
                53 or 57 or 63 or 81 => (0.92, 0.65, 0, 0, 0),
                55 or 65 or 67 or 82 => (1.0, 1.0, 0, 0, 0),
                71 or 77 or 85 => (0.85, 0, 0.4, 0, 0),
                73 => (0.92, 0, 0.7, 0, 0),
                75 or 86 => (1.0, 0, 1.0, 0, 0),
                95 => (1.0, 0.7, 0, 0, 1.0),
                96 or 99 => (1.0, 1.0, 0, 0, 1.0),
                _ => (0.3, 0, 0, 0, 0),
            };
            // «ясно» остаётся ясным, даже если модель насчитала дымку
            double most = code switch { 0 => 0.12, 1 => 0.35, 2 => 0.62, _ => 1 };
            return new Sky
            {
                Sun = (float)sun.Height, At = (float)(from + (to - from) * sun.Part), Moon = (float)Phase(DateTime.UtcNow),
                Cloud = (float)Math.Clamp(Math.Max(least, cloud), 0, most), Rain = (float)rain, Snow = (float)snow, Fog = (float)fog, Storm = (float)storm,
                // ветер «с запада» несёт облака на восток, то есть вправо
                Wind = (float)(Math.Clamp(wind, 0, 40) * (Math.Sin(dir * Math.PI / 180) > 0 ? -1 : 1)), Dpi = 1,
            };
        }

        /// <summary>Небо строкой-сценой: округлено, чтобы картина менялась не чаще раза в полчаса.</summary>
        public static string Scene(WeatherNow w)
        {
            var (height, part) = SunAt(w.Now, w.Sunrise, w.Sunset);
            return FormattableString.Invariant($"sky|{w.Code},{Math.Round(w.Cloud / 20) * 20},{Math.Round(w.Wind / 4) * 4},{(Math.Sin(w.WindDir * Math.PI / 180) > 0 ? 90 : 270)},{Math.Round(height, 1)},{Math.Round(part * 24) / 24:0.000}");
        }

        internal static Sky Parse(string scene)
        {
            var v = new double[6];
            var parts = scene[4..].Split(',');
            for (int i = 0; i < v.Length && i < parts.Length; i++) double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
            return Of((int)v[0], v[1] / 100, v[2], v[3], (v[4], v[5]));
        }

        /// <summary>Неподвижная картина для фона острова. Цвета приглушены: поверх лежит текст страниц.</summary>
        public static BitmapSource Picture(Sky sky, int w, int h, bool fadeTop)
        {
            var px = new int[w * h];
            sky.Time = 40; sky.Fade = fadeTop ? 1 : 0; sky.Storm = Math.Min(sky.Storm, 0.04f);
            if (!Rust.Sky(px, w, h, sky)) return null;
            for (int i = 0; i < px.Length; i++)
            {
                int c = px[i];
                int D(int sh) => (int)(((c >> sh) & 255) * 0.92) << sh;
                px[i] = unchecked((int)0xFF000000) | D(16) | D(8) | D(0);
            }
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            b.Freeze();
            return b;
        }
    }

    /// <summary>Живой элемент страницы (native/src/live.rs): вода, циферблат, волны, глобус, шар.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Live
    {
        public int Kind;
        public uint Color, Color2;
        public float Time, Value, Energy, Push, Radius, Dpi;
    }
}
