using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NIsland.Core
{
    /// <summary>
    /// Живой фон тем: складки цветного света, как на обоях под жидким стеклом. Картинка считается один раз (миллисекунды) и дальше
    /// только плавно сдвигается. Описание — «рисунок|тёмный,средний,яркий,блик».
    /// </summary>
    public static class Scenery
    {
        /// <summary>Одна складка: край — волна под углом, от края внутрь цвет меняется, по самому краю идёт свет, снаружи — тень.</summary>
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        internal readonly record struct Sheet(float Angle, float At, float Amp, float Freq, float Phase, float Deep, float From, float To, float Light, float Radius = 0);

        static readonly Dictionary<string, Sheet[]> Kinds = new()
        {
            // широкие диагональные полотна
            ["folds"] = new Sheet[]
            {
                new(-0.55f, -1.15f, 0.1f, 2.2f, 0.4f, 0.46f, 0.7f, 0.2f, 0.35f),
                new(-0.44f, -0.86f, 0.13f, 1.8f, 1.77f, 0.4f, 0.18f, 0.8f, 0.6f),
                new(-0.66f, -0.6f, 0.09f, 2.5f, 3.14f, 0.36f, 0.95f, 0.28f, 0.85f),
                new(-0.4f, -0.34f, 0.12f, 1.6f, 4.51f, 0.42f, 0.1f, 0.62f, 0.45f),
                new(-0.6f, -0.1f, 0.1f, 2.2f, 5.88f, 0.46f, 0.78f, 0.12f, 0.75f),
                new(-0.48f, 0.14f, 0.13f, 1.8f, 7.25f, 0.4f, 0.3f, 0.92f, 0.55f),
                new(-0.68f, 0.4f, 0.09f, 2.5f, 8.62f, 0.36f, 0.88f, 0.18f, 0.9f),
                new(-0.42f, 0.66f, 0.12f, 1.6f, 9.99f, 0.42f, 0.08f, 0.5f, 0.4f),
                new(-0.58f, 0.94f, 0.1f, 2.2f, 11.36f, 0.46f, 0.6f, 0.05f, 0.65f),
            },
            // грани жидкого стекла рисует ядро (native/src/flute.rs): цвета — глубина, сияние, второй оттенок, свет
            ["glass"] = new Sheet[] { new(0, 0, 0, 0, 0, 1, 0.3f, 0.6f, 0.2f, -1) },
            // ряды блестящих волн
            ["silk"] = new Sheet[]
            {
                new(0.42f, -1.2f, 0.085f, 5.2f, 0f, 0.24f, 0.8f, 0.02f, 0.7f),
                new(0.42f, -1f, 0.085f, 5.2f, 0.9f, 0.24f, 0.62f, 0f, 0.95f),
                new(0.42f, -0.8f, 0.085f, 5.2f, 1.8f, 0.24f, 0.9f, 0.03f, 0.8f),
                new(0.42f, -0.6f, 0.085f, 5.2f, 2.7f, 0.24f, 0.7f, 0f, 1f),
                new(0.42f, -0.4f, 0.085f, 5.2f, 3.6f, 0.24f, 0.8f, 0.02f, 0.7f),
                new(0.42f, -0.2f, 0.085f, 5.2f, 4.5f, 0.24f, 0.62f, 0f, 0.95f),
                new(0.42f, 0f, 0.085f, 5.2f, 5.4f, 0.24f, 0.9f, 0.03f, 0.8f),
                new(0.42f, 0.2f, 0.085f, 5.2f, 6.3f, 0.24f, 0.7f, 0f, 1f),
                new(0.42f, 0.4f, 0.085f, 5.2f, 7.2f, 0.24f, 0.8f, 0.02f, 0.7f),
                new(0.42f, 0.6f, 0.085f, 5.2f, 8.1f, 0.24f, 0.62f, 0f, 0.95f),
                new(0.42f, 0.8f, 0.085f, 5.2f, 9f, 0.24f, 0.9f, 0.03f, 0.8f),
                new(0.42f, 1f, 0.085f, 5.2f, 9.9f, 0.24f, 0.7f, 0f, 1f),
                new(0.42f, 1.2f, 0.085f, 5.2f, 10.8f, 0.24f, 0.8f, 0.02f, 0.7f),
            },
            // холмы на закате: светлое небо, тёмные гребни
            ["dunes"] = new Sheet[]
            {
                new(0.10f, -0.12f, 0.09f, 2.4f, 0.6f, 0.60f, 0.90f, 0.55f, 0.35f), new(-0.16f, 0.06f, 0.10f, 2.9f, 2.2f, 0.45f, 0.62f, 0.30f, 0.55f),
                new(0.20f, 0.22f, 0.08f, 3.4f, 4.0f, 0.36f, 0.42f, 0.12f, 0.45f), new(-0.10f, 0.38f, 0.07f, 3.0f, 5.5f, 0.30f, 0.22f, 0.00f, 0.35f),
            },
            // занавесы северного сияния
            ["aurora"] = new Sheet[]
            {
                new(1.32f, -1.75f, 0.1f, 3.4f, 0.3f, 0.36f, 0.85f, 0.05f, 0.6f),
                new(1.44f, -1.31f, 0.12f, 2.8f, 1.8f, 0.44f, 0.55f, 0f, 0.85f),
                new(1.26f, -0.87f, 0.09f, 3.6f, 3.3f, 0.32f, 0.95f, 0.1f, 0.7f),
                new(1.4f, -0.43f, 0.13f, 2.6f, 4.8f, 0.4f, 0.65f, 0f, 0.9f),
                new(1.32f, 0.01f, 0.1f, 3.4f, 6.3f, 0.36f, 0.85f, 0.05f, 0.6f),
                new(1.44f, 0.45f, 0.12f, 2.8f, 7.8f, 0.44f, 0.55f, 0f, 0.85f),
                new(1.26f, 0.89f, 0.09f, 3.6f, 9.3f, 0.32f, 0.95f, 0.1f, 0.7f),
                new(1.4f, 1.33f, 0.13f, 2.6f, 10.8f, 0.4f, 0.65f, 0f, 0.9f),
                new(1.32f, 1.77f, 0.1f, 3.4f, 12.3f, 0.36f, 0.85f, 0.05f, 0.6f),
            },
            // большие шары с яркой кромкой
            ["orbs"] = new Sheet[]
            {
                new(-0.8f, 0.3f, 0f, 0f, 0f, 0.75f, 0.4f, 0.05f, 0.55f, 0.8f),
                new(0.05f, -0.3f, 0f, 0f, 0f, 0.5f, 0.62f, 0.1f, 0.85f, 0.66f),
                new(0.62f, 0.36f, 0f, 0f, 0f, 0.6f, 0.85f, 0.12f, 0.9f, 0.52f),
                new(-0.35f, 0.62f, 0f, 0f, 0f, 0.4f, 0.55f, 0.08f, 0.7f, 0.36f),
                new(1f, -0.42f, 0f, 0f, 0f, 0.6f, 0.35f, 0.03f, 0.6f, 0.58f),
            },
        };

        static readonly float[] Wave = Enumerable.Range(0, 1024).Select(i => (float)Math.Sin(i * Math.PI * 2 / 1024)).ToArray();
        static float Sin(float v) => Wave[(int)(v * 162.97466f) & 1023];

        static readonly Dictionary<string, BitmapSource> Cache = new();

        /// <summary>Картинка сцены. fadeTop — плавное начало сверху: у классической чёлки верх сливается с краем экрана.</summary>
        public static BitmapSource Get(string scene, int w, int h, bool fadeTop = false)
        {
            if (string.IsNullOrEmpty(scene)) return null;
            if (scene == "wall") return Backdrop.Picture() ?? Get("folds|#0A0A0C,#24242A,#4A4A54,#FFFFFF", w, h, fadeTop);
            string key = $"{scene}|{w}x{h}|{fadeTop}";
            if (Cache.TryGetValue(key, out var ready)) return ready;
            if (Cache.Count > 40) Cache.Clear();
            if (scene.StartsWith("glass|", StringComparison.Ordinal)) (w, h) = (w * 3 / 2, h * 3 / 2);   // тонким кромкам нужна чёткость
            if (scene.StartsWith("sky|", StringComparison.Ordinal)) return Cache[key] = Sky.Picture(Sky.Parse(scene), w, h, fadeTop);
            return Cache[key] = Render(scene, w, h, fadeTop);
        }

        /// <summary>Сцена «Своего стиля»: рисунок и два своих цвета, свет — от акцента.</summary>
        public static string Of(string shape, string c1, string c2, string accent)
        {
            if (string.IsNullOrEmpty(shape) || !Kinds.ContainsKey(shape)) return null;
            static string Mix(string a, Color to, double k)
            {
                var c = ColorUtil.Parse(a, Colors.Gray);
                byte M(byte x, byte y) => (byte)(x + (y - x) * k);
                return $"#{M(c.R, to.R):X2}{M(c.G, to.G):X2}{M(c.B, to.B):X2}";
            }
            return $"{shape}|{Mix(c1, Colors.Black, 0.55)},{Mix(c2, ColorUtil.Parse(accent, Colors.White), 0.25)},{Mix(accent, Colors.White, 0.08)},{Mix(accent, Colors.White, 0.78)}";
        }

        /// <summary>Кисть для карточек и панелей.</summary>
        public static Brush Brush(string scene, int w = 200, int h = 110)
        {
            if (scene.StartsWith("glass|", StringComparison.Ordinal)) (w, h) = (Math.Max(w, 260), Math.Max(h, 150));   // в мелкой картинке кромки сливаются
            var pic = Get(scene, w, h);
            TileBrush b = new ImageBrush(pic);
            if (scene.StartsWith("glass|", StringComparison.Ordinal))
            {
                // стекло полупрозрачное — на карточке под него кладём тёмную подложку
                var all = new System.Windows.Rect(0, 0, pic.PixelWidth, pic.PixelHeight);
                b = new DrawingBrush(new DrawingGroup { Children = { new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x17)), null, new RectangleGeometry(all)), new ImageDrawing(pic, all) } });
            }
            b.Stretch = Stretch.UniformToFill;
            b.Freeze();
            return b;
        }

        /// <summary>Все рисунки по одному — для выбора в «Своём стиле».</summary>
        public static readonly (string Key, string Name)[] Shapes = { ("glass", "Грани стекла"), ("folds", "Складки"), ("silk", "Шёлк"), ("dunes", "Холмы"), ("aurora", "Сияние"), ("orbs", "Шары") };

        internal static BitmapSource Render(string scene, int w, int h, bool fadeTop)
        {
            var parts = scene.Split('|');
            var sheets = Kinds.TryGetValue(parts[0], out var k) ? k : Kinds["folds"];
            var colors = parts[^1].Split(',').Select(c => ColorUtil.Parse(c, Colors.Black)).ToArray();
            var px = new int[w * h];
            if (!Rust.Scene(px, w, h, sheets, colors.Select(c => (uint)(c.R << 16 | c.G << 8 | c.B)).ToArray(), fadeTop))
            {
                if (parts[0] == "glass")
                {
                    // преломление считает только ядро; без него — приглушённые складки тех же цветов
                    sheets = Kinds["aurora"];
                    colors = new[] { colors[0], Dim(colors[1], 0.35), Dim(colors[Math.Min(2, colors.Length - 1)], 0.45), Dim(colors[1], 0.8) };
                }
                Draw(px, w, h, sheets, colors, fadeTop);
            }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
            bmp.Freeze();
            return bmp;
        }

        static Color Dim(Color c, double k) => Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

        /// <summary>Запасной вариант без ядра на Rust: тот же рисунок (native/src/scene.rs).</summary>
        static void Draw(int[] px, int w, int h, Sheet[] sheets, Color[] colors, bool fadeTop)
        {
            var ramp = Ramp(colors);
            var glow = colors[^1];
            float aspect = (float)w / h;
            uint noise = 2463534242;
            var cos = sheets.Select(s => (float)Math.Cos(s.Angle)).ToArray();
            var sin = sheets.Select(s => (float)Math.Sin(s.Angle)).ToArray();
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h - 0.5f;
                for (int x = 0; x < w; x++)
                {
                    float u = ((float)x / w - 0.5f) * aspect;
                    // небо: от среднего цвета вверху слева к тёмному
                    var (r, g, b) = At(ramp, 0.26f - 0.26f * v - 0.16f * u / aspect);
                    for (int i = 0; i < sheets.Length; i++)
                    {
                        ref readonly var s = ref sheets[i];
                        float d;
                        if (s.Radius > 0)
                        {
                            float ox = u - s.Angle * aspect * 0.42f, oy = v - s.At;
                            d = s.Radius - MathF.Sqrt(ox * ox + oy * oy);
                        }
                        else
                        {
                            float a = u * cos[i] + v * sin[i], n = -u * sin[i] + v * cos[i];
                            d = n - s.At - s.Amp * (Sin(s.Freq * a + s.Phase) + 0.42f * Sin(s.Freq * 2.1f * a + s.Phase * 1.7f));
                        }
                        if (d < 0)
                        {
                            // тень складки на том, что под ней
                            float sh = 1 - 0.42f / (1 + d * d * 260);
                            if (d > -0.35f) { r *= sh; g *= sh; b *= sh; }
                            continue;
                        }
                        float t = Math.Min(1, d / s.Deep);
                        t = t * t * (3 - 2 * t);
                        var (cr, cg, cb) = At(ramp, s.From + (s.To - s.From) * t);
                        // край сглажен на полтора пикселя, вдоль него — узкий яркий свет и широкий мягкий
                        float edge = Math.Min(1, d * h / 1.5f), lit = s.Light * (0.75f / (1 + d * d * 26000) + 0.22f / (1 + d * d * 420));
                        cr += (glow.R - cr) * lit; cg += (glow.G - cg) * lit; cb += (glow.B - cb) * lit;
                        r += (cr - r) * edge; g += (cg - g) * edge; b += (cb - b) * edge;
                    }
                    noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
                    float j = (noise & 255) / 255f - 0.5f;   // без полос на плавных переходах
                    float al = fadeTop ? Math.Clamp((y - h * 0.02f) / (h * 0.30f), 0, 1) : 1;
                    px[y * w + x] = (int)(al * 255) << 24 | B(r + j, al) << 16 | B(g + j, al) << 8 | B(b + j, al);
                }
            }
        }

        static int B(float v, float a) => (int)(Math.Clamp(v, 0, 255) * a);

        static (float, float, float)[] Ramp(Color[] c)
        {
            var res = new (float, float, float)[256];
            for (int i = 0; i < 256; i++)
            {
                float p = i / 255f * (c.Length - 1);
                int k = Math.Min((int)p, Math.Max(0, c.Length - 2));
                var a = c[k]; var b = c[Math.Min(k + 1, c.Length - 1)];
                p -= k;
                res[i] = (a.R + (b.R - a.R) * p, a.G + (b.G - a.G) * p, a.B + (b.B - a.B) * p);
            }
            return res;
        }

        static (float, float, float) At((float, float, float)[] ramp, float t) => ramp[(int)(Math.Clamp(t, 0, 1) * 255)];
    }
}
