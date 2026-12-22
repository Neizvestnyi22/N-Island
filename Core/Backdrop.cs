using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NIsland.Core
{
    /// <summary>
    /// Матовая подложка окон темы «Стекло»: обои рабочего стола, уменьшенные до 72 точек и размытые. Картинка занимает около 15 КБ,
    /// считается один раз при открытии окна и ничего не стоит потом — в отличие от живого размытия.
    /// </summary>
    public static class Backdrop
    {
        const int Side = 72;

        /// <summary>Кисть с размытыми обоями или null, если обои — просто цвет или файл не читается.</summary>
        public static BitmapSource Picture()
        {
            try
            {
                var file = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
                // Windows хранит и свою копию текущих обоев — она есть и тогда, когда исходный файл удалили
                if (string.IsNullOrEmpty(file) || !File.Exists(file))
                    file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (!File.Exists(file)) return null;
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(file);
                img.DecodePixelWidth = Side;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                img.EndInit();
                var src = new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight;
                if (w < 4 || h < 4) return null;
                var px = new int[w * h];
                src.CopyPixels(px, w * 4, 0);
                var tmp = new int[px.Length];
                for (int pass = 0; pass < 3; pass++) { Blur(px, tmp, w, h, 1, w); Blur(tmp, px, h, w, w, 1); }
                for (int i = 0; i < px.Length; i++) px[i] = Vivid(px[i]);
                var res = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
                res.Freeze();
                return res;
            }
            catch (Exception e) { Log.Info("backdrop: " + e.Message); return null; }
        }

        /// <summary>Цвет насыщеннее: под тёмным стеклом обычный цвет обоев выглядел бы серым.</summary>
        static int Vivid(int c)
        {
            double r = c >> 16 & 255, g = c >> 8 & 255, b = c & 255, l = r * 0.3 + g * 0.59 + b * 0.11;
            static int V(double v, double l) => (int)Math.Clamp(l + (v - l) * 1.55, 0, 255);
            return V(r, l) << 16 | V(g, l) << 8 | V(b, l);
        }

        /// <summary>Среднее по соседям вдоль строки (step — шаг к соседу, line — шаг к следующей строке).</summary>
        static void Blur(int[] from, int[] to, int len, int lines, int step, int line)
        {
            const int R = 3;
            for (int y = 0; y < lines; y++)
                for (int x = 0; x < len; x++)
                {
                    int r = 0, g = 0, b = 0;
                    for (int k = -R; k <= R; k++)
                    {
                        int p = from[y * line + Math.Clamp(x + k, 0, len - 1) * step];
                        r += p >> 16 & 255; g += p >> 8 & 255; b += p & 255;
                    }
                    const int n = 2 * R + 1;
                    to[y * line + x * step] = r / n << 16 | g / n << 8 | b / n;
                }
        }
    }
}
