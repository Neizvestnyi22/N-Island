using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NIsland.Core
{
    /// <summary>
    /// Настоящая линза по кромке стекла: у края видно то, что лежит глубже внутри, цвета чуть расходятся в радугу,
    /// а сам край ловит свет сверху-слева. Формула изгиба и блика — из проекта Glisse (Kelvin Zhang, лицензия MIT),
    /// github.com/0kzh/glisse; здесь она считается на процессоре и только в полоске у края.
    /// </summary>
    public static class GlassLens
    {
        /// <param name="shot">Снимок фона под островом.</param>
        /// <param name="area">Где лежит снимок относительно острова (в единицах WPF).</param>
        /// <param name="flatTop">Классическая чёлка: верхний край уходит за экран и не преломляет.</param>
        public static BitmapSource Bend(BitmapSource shot, Rect area, double w, double h, double radius, bool flatTop,
                                        double depth, double bend, double split, double shine, Color tint, double tintA)
        {
            int W = (int)Math.Ceiling(w), H = (int)Math.Ceiling(h);
            if (W < 8 || H < 8 || W > 2400 || H > 1200) return null;
            var conv = shot.Format == PixelFormats.Bgr32 ? shot : new FormatConvertedBitmap(shot, PixelFormats.Bgr32, null, 0);
            int sw = conv.PixelWidth, sh = conv.PixelHeight;
            var src = new int[sw * sh];
            conv.CopyPixels(src, sw * 4, 0);
            var dst = new int[W * H];

            var lens = new Rust.Lens
            {
                X = area.X, Y = area.Y, AreaW = area.Width, AreaH = area.Height, W = w, H = h, Radius = radius, Depth = depth, Bend = bend, Split = split,
                Shine = shine, TintA = tintA, Tint = (uint)(tint.R << 16 | tint.G << 8 | tint.B), FlatTop = flatTop ? 1 : 0,
            };
            if (!Rust.Bend(src, sw, sh, dst, W, H, lens)) Plain(src, sw, sh, dst, W, H, area, w, h, radius, flatTop, depth, bend, split, shine, tint, tintA);
            var res = BitmapSource.Create(W, H, 96, 96, PixelFormats.Pbgra32, null, dst, W * 4);
            res.Freeze();
            return res;
        }

        /// <summary>То же на C# — когда ядра на Rust нет.</summary>
        static void Plain(int[] src, int sw, int sh, int[] dst, int W, int H, Rect area, double w, double h, double radius, bool flatTop,
                          double depth, double bend, double split, double shine, Color tint, double tintA)
        {
            double kx = sw / area.Width, ky = sh / area.Height;
            // у чёлки без верхнего края фигура продолжается вверх — там кромки нет
            double lift = flatTop ? radius * 2 + depth * 2 + 40 : 0;
            double hx = w / 2, hy = (h + lift) / 2, cx = w / 2, cy = h - hy;
            radius = Math.Min(radius, Math.Min(hx, hy));
            double turn = Math.Max(radius, Math.Min(depth, Math.Min(hx, hy)));
            double ta = Math.Clamp(tintA, 0, 1);

            (double R, double G, double B) At(double x, double y)
            {
                double px = Math.Clamp((x - area.X) * kx - 0.5, 0, sw - 1.001), py = Math.Clamp((y - area.Y) * ky - 0.5, 0, sh - 1.001);
                int ix = (int)px, iy = (int)py;
                double fx = px - ix, fy = py - iy;
                int a = src[iy * sw + ix], b = src[iy * sw + Math.Min(ix + 1, sw - 1)], c = src[Math.Min(iy + 1, sh - 1) * sw + ix], d = src[Math.Min(iy + 1, sh - 1) * sw + Math.Min(ix + 1, sw - 1)];
                double L(int s) => (((a >> s) & 255) * (1 - fx) + ((b >> s) & 255) * fx) * (1 - fy) + (((c >> s) & 255) * (1 - fx) + ((d >> s) & 255) * fx) * fy;
                return (L(16), L(8), L(0));
            }

            System.Threading.Tasks.Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    double fx = x + 0.5 - cx, fy = y + 0.5 - cy;
                    double qx = Math.Abs(fx) - hx + radius, qy = Math.Abs(fy) - hy + radius;
                    double edge = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - radius;
                    if (edge > 1 || -edge >= depth) continue;   // середину не трогаем — там обычное матовое стекло

                    double tx = Math.Abs(fx) - hx + turn, ty = Math.Abs(fy) - hy + turn, ox, oy;
                    if (tx > 0 && ty > 0) { double l = Math.Sqrt(tx * tx + ty * ty); ox = Math.Sign(fx) * tx / l; oy = Math.Sign(fy) * ty / l; }
                    else if (tx > ty) { ox = Math.Sign(fx); oy = 0; }
                    else { ox = 0; oy = Math.Sign(fy); }

                    double t = Math.Clamp(-edge / depth, 0, 1);
                    double pull = bend * (1 - Math.Sqrt((2 - t) * t));
                    double bx = x + 0.5 - ox * pull, by = y + 0.5 - oy * pull, s = pull * split;
                    var mid = At(bx, by);
                    double r = mid.R, g = mid.G, b2 = mid.B;
                    if (s > 0.4)
                    {
                        r = (At(bx + ox * s, by + oy * s).R + At(bx + ox * s * 0.5, by + oy * s * 0.5).R) / 2;
                        b2 = (At(bx - ox * s, by - oy * s).B + At(bx - ox * s * 0.5, by - oy * s * 0.5).B) / 2;
                    }
                    r += (tint.R - r) * ta; g += (tint.G - g) * ta; b2 += (tint.B - b2) * ta;

                    // тонкая линия по краю и мягкое свечение внутри: ярче к свету сверху-слева, слабее — отражение снизу-справа
                    double line = Math.Clamp(1 + edge / 1.3, 0, 1), glow = Math.Clamp(1 + edge / 9, 0, 1);
                    double key = Math.Clamp(-(ox + oy) * 0.7071, 0, 1), fill = Math.Clamp((ox + oy) * 0.7071, 0, 1);
                    double lit = shine * (0.3 + 0.7 * Math.Max(key, 0.6 * fill)) * Math.Max(line * line, 0.45 * glow * glow);
                    r += (255 - r) * lit; g += (255 - g) * lit; b2 += (255 - b2) * lit;

                    double al = t < 0.45 ? 1 : 1 - (t - 0.45) / 0.55;
                    al = al * al * (3 - 2 * al) * Math.Clamp(1 - edge, 0, 1);
                    dst[y * W + x] = (int)((uint)(al * 255) << 24 | (uint)(r * al) << 16 | (uint)(g * al) << 8 | (uint)(b2 * al));
                }
            });
        }
    }
}
