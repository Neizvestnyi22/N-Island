using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NIsland.Services
{
    /// <summary>
    /// QR-код прямо на компьютере (ISO/IEC 18004, байтовый режим, UTF-8): текст, ссылка или пароль Wi-Fi никуда не отправляются.
    /// Размер подбирается сам — от 21×21 до 177×177 модулей; стойкость к повреждениям «M» (15 %), для очень длинного текста — «L».
    /// </summary>
    public static class Qr
    {
        // на версии 1…40: байтов коррекции в блоке и число блоков для уровней L и M
        static readonly int[] EccL = { 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 };
        static readonly int[] EccM = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 };
        static readonly int[] BlocksL = { 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 };
        static readonly int[] BlocksM = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 };

        /// <summary>Сколько байт помещается в самый большой код.</summary>
        public const int MaxBytes = 2953;

        /// <summary>Матрица модулей [строка, столбец]: true — тёмный.</summary>
        public static bool[,] Encode(string text)
        {
            var data = Encoding.UTF8.GetBytes(text ?? "");
            foreach (bool medium in new[] { true, false })
                for (int v = 1; v <= 40; v++)
                {
                    int capacity = DataBytes(v, medium);
                    int bits = 4 + (v < 10 ? 8 : 16) + data.Length * 8;
                    if (bits <= capacity * 8) return Build(data, v, medium, capacity);
                }
            throw new InvalidOperationException($"текст слишком длинный для QR-кода: {data.Length} байт из {MaxBytes}");
        }

        /// <summary>Строка для гостей: наведи камеру — и телефон сам подключится к Wi-Fi.</summary>
        public static string Wifi(string ssid, string password, bool wep = false, bool hidden = false)
        {
            static string E(string s) => string.Concat((s ?? "").Select(c => c is '\\' or ';' or ',' or ':' or '"' ? "\\" + c : c.ToString()));
            return $"WIFI:T:{(string.IsNullOrEmpty(password) ? "nopass" : wep ? "WEP" : "WPA")};S:{E(ssid)};{(string.IsNullOrEmpty(password) ? "" : $"P:{E(password)};")}{(hidden ? "H:true;" : "")};";
        }

        /// <summary>Картинка: чёрное на белом с положенным полем в 4 модуля; размер — целое число точек на модуль, чтобы края были резкими.</summary>
        public static BitmapSource Image(string text, int size = 480)
        {
            var m = Encode(text);
            int n = m.GetLength(0) + 8, scale = Math.Max(1, size / n), w = n * scale;
            var px = new byte[w * w];
            for (int y = 0; y < w; y++)
                for (int x = 0; x < w; x++)
                {
                    int r = y / scale - 4, c = x / scale - 4;
                    px[y * w + x] = r >= 0 && c >= 0 && r < n - 8 && c < n - 8 && m[r, c] ? (byte)0 : (byte)255;
                }
            var img = BitmapSource.Create(w, w, 96, 96, PixelFormats.Gray8, null, px, w);
            img.Freeze();
            return img;
        }

        public static byte[] Png(string text, int size = 720)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Image(text, size)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }

        // ------------------------------------------------------------------

        static int RawBits(int v)
        {
            int res = (16 * v + 128) * v + 64;
            if (v >= 2)
            {
                int align = v / 7 + 2;
                res -= (25 * align - 10) * align - 55;
                if (v >= 7) res -= 36;
            }
            return res;
        }

        static int DataBytes(int v, bool medium) => RawBits(v) / 8 - (medium ? EccM : EccL)[v - 1] * (medium ? BlocksM : BlocksL)[v - 1];

        static bool[,] Build(byte[] data, int v, bool medium, int capacity)
        {
            // режим «байты», длина, данные, завершение и заполнение 0xEC 0x11
            var bits = new List<bool>(capacity * 8);
            void Add(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); }
            Add(4, 4);
            Add(data.Length, v < 10 ? 8 : 16);
            foreach (var b in data) Add(b, 8);
            Add(0, Math.Min(4, capacity * 8 - bits.Count));
            Add(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capacity * 8; pad ^= 0xEC ^ 0x11) Add(pad, 8);
            var words = new byte[capacity];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) words[i >> 3] |= (byte)(0x80 >> (i & 7));

            // блоки с кодами Рида — Соломона, перемешанные по одному байту
            int blocks = (medium ? BlocksM : BlocksL)[v - 1], ecc = (medium ? EccM : EccL)[v - 1];
            int raw = RawBits(v) / 8, shortBlocks = blocks - raw % blocks, shortLen = raw / blocks;
            var gen = Generator(ecc);
            var parts = new List<(byte[] Data, byte[] Ecc)>();
            for (int i = 0, k = 0; i < blocks; i++)
            {
                int len = shortLen - ecc + (i < shortBlocks ? 0 : 1);
                var d = words.AsSpan(k, len).ToArray();
                k += len;
                parts.Add((d, Remainder(d, gen)));
            }
            var all = new List<byte>(raw);
            for (int i = 0; i <= shortLen - ecc; i++) foreach (var p in parts) if (i < p.Data.Length) all.Add(p.Data[i]);
            for (int i = 0; i < ecc; i++) foreach (var p in parts) all.Add(p.Ecc[i]);

            int size = v * 4 + 17;
            var m = new bool[size, size];
            var fixedAt = new bool[size, size];
            void Set(int r, int c, bool dark) { m[r, c] = dark; fixedAt[r, c] = true; }

            for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var (cr, cc) in new[] { (3, 3), (3, size - 4), (size - 4, 3) })
                for (int dr = -4; dr <= 4; dr++)
                    for (int dc = -4; dc <= 4; dc++)
                    {
                        int r = cr + dr, c = cc + dc, dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                        if (r >= 0 && r < size && c >= 0 && c < size) Set(r, c, dist != 2 && dist != 4);
                    }
            var pos = Alignment(v);
            foreach (var r in pos)
                foreach (var c in pos)
                {
                    if (r == 6 && (c == 6 || c == size - 7) || r == size - 7 && c == 6) continue;   // там угловые метки
                    for (int dr = -2; dr <= 2; dr++) for (int dc = -2; dc <= 2; dc++) Set(r + dr, c + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
                }
            if (v >= 7)
            {
                int rem = v;
                for (int i = 0; i < 12; i++) rem = rem << 1 ^ (rem >> 11) * 0x1F25;
                int info = v << 12 | rem;
                for (int i = 0; i < 18; i++) { bool on = (info >> i & 1) != 0; int a = size - 11 + i % 3, b = i / 3; Set(b, a, on); Set(a, b, on); }
            }
            void Format(int mask)
            {
                int d = (medium ? 0 : 1) << 3 | mask, rem = d;
                for (int i = 0; i < 10; i++) rem = rem << 1 ^ (rem >> 9) * 0x537;
                int f = (d << 10 | rem) ^ 0x5412;
                bool Bit(int i) => (f >> i & 1) != 0;
                for (int i = 0; i <= 5; i++) Set(i, 8, Bit(i));
                Set(7, 8, Bit(6)); Set(8, 8, Bit(7)); Set(8, 7, Bit(8));
                for (int i = 9; i < 15; i++) Set(8, 14 - i, Bit(i));
                for (int i = 0; i < 8; i++) Set(8, size - 1 - i, Bit(i));
                for (int i = 8; i < 15; i++) Set(size - 15 + i, 8, Bit(i));
                Set(size - 8, 8, true);
            }
            Format(0);   // занять место до укладки данных

            int at = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int c = right - j, r = (right + 1 & 2) == 0 ? size - 1 - vert : vert;
                        if (fixedAt[r, c] || at >= all.Count * 8) continue;
                        m[r, c] = (all[at >> 3] >> 7 - (at & 7) & 1) != 0;
                        at++;
                    }
            }

            void Mask(int k)
            {
                for (int r = 0; r < size; r++)
                    for (int c = 0; c < size; c++)
                        if (!fixedAt[r, c] && k switch
                        {
                            0 => (r + c) % 2 == 0, 1 => r % 2 == 0, 2 => c % 3 == 0, 3 => (r + c) % 3 == 0, 4 => (r / 2 + c / 3) % 2 == 0,
                            5 => r * c % 2 + r * c % 3 == 0, 6 => (r * c % 2 + r * c % 3) % 2 == 0, _ => ((r + c) % 2 + r * c % 3) % 2 == 0,
                        }) m[r, c] ^= true;
            }
            int best = 0, low = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                Mask(k); Format(k);
                int p = Penalty(m, size);
                if (p < low) { low = p; best = k; }
                Mask(k);   // повторное наложение снимает маску
            }
            Mask(best);
            Format(best);
            return m;
        }

        static int[] Alignment(int v)
        {
            if (v == 1) return Array.Empty<int>();
            int n = v / 7 + 2, step = v == 32 ? 26 : (v * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
            var res = new int[n];
            res[0] = 6;
            for (int i = n - 1, p = v * 4 + 10; i >= 1; i--, p -= step) res[i] = p;
            return res;
        }

        /// <summary>Чем меньше штраф, тем легче код читается камерой: длинные полосы, квадраты 2×2, ложные угловые метки, перевес одного цвета.</summary>
        static int Penalty(bool[,] m, int n)
        {
            int score = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < n; a++)
                {
                    int run = 0, window = 0;
                    bool prev = false;
                    for (int b = 0; b < n; b++)
                    {
                        bool x = pass == 0 ? m[a, b] : m[b, a];
                        if (pass == 0 && x) dark++;
                        if (b > 0 && x == prev) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                        else { run = 1; prev = x; }
                        window = (window << 1 | (x ? 1 : 0)) & 0x7FF;
                        if (b >= 10 && window is 0x5D0 or 0x05D) score += 40;
                    }
                }
            for (int r = 0; r + 1 < n; r++)
                for (int c = 0; c + 1 < n; c++)
                    if (m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c] && m[r, c] == m[r + 1, c + 1]) score += 3;
            return score + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
        }

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (y >> i & 1) * x; }
            return (byte)z;
        }

        static byte[] Generator(int degree)
        {
            var res = new byte[degree];
            res[degree - 1] = 1;
            for (int i = 0, root = 1; i < degree; i++, root = Mul(root, 2))
                for (int j = 0; j < degree; j++)
                {
                    res[j] = Mul(res[j], root);
                    if (j + 1 < degree) res[j] ^= res[j + 1];
                }
            return res;
        }

        static byte[] Remainder(byte[] data, byte[] gen)
        {
            var res = new byte[gen.Length];
            foreach (var b in data)
            {
                int f = b ^ res[0];
                Array.Copy(res, 1, res, 0, res.Length - 1);
                res[^1] = 0;
                for (int i = 0; i < res.Length; i++) res[i] ^= Mul(gen[i], f);
            }
            return res;
        }
    }
}
