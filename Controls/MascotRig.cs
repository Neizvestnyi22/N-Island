using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>
    /// «Кукловод» трёхмерного персонажа: настроение → поза (мимика, лапы, прыжки, предметы, значки вокруг).
    /// Сам ничего не рисует на экран: картинку считает ядро на Rust (native/src/mascot.rs).
    /// Одно настроение плавно перетекает в другое: смешиваются две позы целиком, поэтому движения не «прилипают».
    /// </summary>
    public sealed class MascotRig
    {
        public string Skin = "blob", Hat = "auto";
        public Color Tint = Color.FromRgb(0x7A, 0xB8, 0xFF), Accent = Color.FromRgb(0x30, 0xD5, 0xFF);
        public double Bpm, Level, LookX, LookY, Jump, Spin, Turn, Tilt;
        /// <summary>Предметы в лапах (ноутбук, кофе, зонт…).</summary>
        public bool Props = true;
        public bool Shadow;
        /// <summary>Фиксированный праздник для шапки «авто»; null — по календарю.</summary>
        public bool? Winter;

        double _t, _blend = 1, _blinkAt = 2, _lag, _prevY, _earL, _earR;
        string _mood;
        Rust.Pose _from, _shown;
        bool _any;
        readonly Random _rnd;
        readonly List<Rust.Bit> _bits = new();
        readonly List<Flying> _burst = new();
        Rust.Bit[] _buf = new Rust.Bit[Rust.MaxBits];

        struct Flying { public int Kind; public uint Color; public double X, Y, Vx, Vy, Size, Rot, Vr, Life, Age; }

        public MascotRig(int seed = 0) => _rnd = seed == 0 ? new Random() : new Random(seed);

        public double Time => _t;

        static readonly string[] SkinIds = { "blob", "cat", "ghost", "robot", "bunny", "panda", "fox", "dino", "penguin", "alien", "frog", "bear", "unicorn", "axolotl", "owl" };
        static readonly string[] HatIds = { "none", "cap", "crown", "bow", "party", "headphones", "santa", "flower", "wizard", "chef", "grad", "halo", "nightcap", "propeller", "viking", "cowboy", "tophat", "beanie", "sprout" };
        static readonly string[] GlassIds = { "none", "glasses", "shades", "heart", "3d", "monocle" }, NeckIds = { "none", "bowtie", "medal", "bell", "cape" };
        static readonly string[] PatternIds = { "none", "spots", "stripes", "stars", "gradient", "galaxy", "rainbow", "hearts", "belly" };

        /// <summary>Во что одет: очки, украшение на шее, узор и его цвет. Шапка — отдельно, она бывает «авто».</summary>
        public Outfit Wear = new();
        /// <summary>Что в лапах, когда ест: номер предмета.</summary>
        public static int Meal = 12;
        double _since;   // сколько длится нынешнее настроение

        /// <summary>Родной цвет облика — для настройки «Свой».</summary>
        public static Color OwnColor(string skin) => ColorUtil.Parse(skin switch
        {
            "cat" => "#FFB057", "ghost" => "#C9B8FF", "robot" => "#8FA3C8", "bunny" => "#FFC4DC", "panda" => "#B8C4D8",
            "fox" => "#FF8A3C", "dino" => "#66D17A", "penguin" => "#5A82C0", "alien" => "#A8E05F",
            "frog" => "#7ED957", "bear" => "#C98F5A", "unicorn" => "#C6A4FF", "axolotl" => "#FFB0C4", "owl" => "#B98F6A", _ => "#7AB8FF",
        }, Color.FromRgb(0x7A, 0xB8, 0xFF));

        static uint U(Color c) => (uint)(c.R << 16 | c.G << 8 | c.B);
        static Color Mix(Color a, uint b, double t) => Color.FromRgb((byte)(a.R + ((b >> 16 & 255) - a.R) * t), (byte)(a.G + ((b >> 8 & 255) - a.G) * t), (byte)(a.B + ((b & 255) - a.B) * t));
        static float F(double v) => (float)v;
        static double Sin(double v) => Math.Sin(v);
        static double Up(double v) => Math.Max(0, v);
        static double Frac(double v) => v - Math.Floor(v);
        static double Ease(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
        static double Hash(double n) => Frac(Math.Sin(n * 127.1 + 11.7) * 43758.5453);

        /// <summary>Разлетающиеся значки: 0 сердце, 1 звезда, 2 нота, 4 конфетти, 5 капля, 6 искра…</summary>
        public void Burst(int kind, int count, uint color = 0)
        {
            uint[] gay = { 0xFF375F, 0xFFD60A, 0x30D158, 0x0A84FF, 0xBF5AF2, 0xFF9F0A };
            for (int i = 0; i < count && _burst.Count < 28; i++)
            {
                double a = Math.PI * (0.1 + 0.8 * _rnd.NextDouble()), v = 1.3 + _rnd.NextDouble() * 1.3;
                _burst.Add(new Flying
                {
                    Kind = kind, Color = color != 0 ? color : gay[_rnd.Next(gay.Length)], X = Math.Cos(a) * 0.4, Y = 0.3, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v + 0.5,
                    Size = 0.09 + _rnd.NextDouble() * 0.06, Rot = _rnd.NextDouble() * 6, Vr = (_rnd.NextDouble() - 0.5) * 9, Life = 0.9 + _rnd.NextDouble() * 0.5,
                });
            }
        }

        /// <summary>Сдвинуть время и посчитать позу.</summary>
        public void Step(double dt, string mood)
        {
            _t += dt;
            _since += dt;
            mood ??= "idle";
            if (mood != _mood)
            {
                _since = 0;
                if (_any) { _from = _shown; _blend = 0; }
                _mood = mood;
            }
            _blend = Math.Min(1, _blend + dt * 3.6);
            _bits.Clear();
            var p = Base();
            Target(mood, ref p);
            double k = Ease(_blend);

            // моргание — только открытыми глазами
            if (_t > _blinkAt + 0.18) _blinkAt = _t + 2 + _rnd.NextDouble() * 4;
            if (_t > _blinkAt)
            {
                float b = F(Math.Abs((_t - _blinkAt) / 0.09 - 1));
                if (p.EyeL is 0 or 9) p.OpenL *= b;
                if (p.EyeR is 0 or 9) p.OpenR *= b;
            }

            if (_blend < 1 && _any)
            {
                bool eyes = _from.EyeL != p.EyeL || _from.EyeR != p.EyeR;
                var to = p;
                Rust.Pose.Mix(_from, to, F(k), ref p);
                // сменилась форма глаз — прячем подмену за быстрым «морганием»
                if (eyes)
                {
                    if (k < 0.5) { p.EyeL = _from.EyeL; p.EyeR = _from.EyeR; }
                    float s = F(0.35 + 0.65 * Math.Abs(k * 2 - 1));
                    p.OpenL *= s; p.OpenR *= s;
                    if (p.EyeL is not (0 or 9)) p.Eye *= F(0.75 + 0.25 * Math.Abs(k * 2 - 1));
                }
            }
            _shown = p;
            _any = true;

            // подпрыжка: присел, взлетел, приземлился
            if (Jump > 0)
            {
                double u = 1 - Jump;
                p.Y += F(0.42 * 4 * u * (1 - u));
                p.Squash *= F(1 + 0.13 * Sin(u * Math.PI * 3 - Math.PI / 2) * (1 - u * 0.4));
                p.FootL += F(0.10 * Sin(u * Math.PI)); p.FootR += F(0.06 * Sin(u * Math.PI));
            }
            if (Spin > 0) p.Yaw += F(Ease(1 - Spin) * Math.PI * 2);
            p.Yaw += F(Turn); p.Pitch += F(Tilt);

            // уши, шапка и хвост запаздывают за телом
            double vy = dt > 0 ? (p.Y - _prevY) / dt : 0;
            _prevY = p.Y;
            double q = Math.Min(1, dt * 12);
            _lag += (Math.Clamp(vy, -4, 4) - _lag) * q;
            _earL += (Math.Clamp(_lag * 0.16, -0.3, 0.5) - _earL) * q;
            _earR += (Math.Clamp(_lag * 0.13, -0.3, 0.5) - _earR) * q * 0.85;
            p.EarL += F(_earL); p.EarR += F(_earR);
            p.HatY = F(Math.Clamp(-_lag * 0.04, 0, 0.14));

            for (int i = _burst.Count - 1; i >= 0; i--)
            {
                var b = _burst[i];
                b.Age += dt; b.X += b.Vx * dt; b.Y += b.Vy * dt; b.Vy -= 2.6 * dt; b.Rot += b.Vr * dt;
                if (b.Age > b.Life) { _burst.RemoveAt(i); continue; }
                _burst[i] = b;
                Add(b.Kind, b.Color, b.X, b.Y, 0.9, b.Size, b.Rot, 1 - Ease(b.Age / b.Life));
            }
            _pose = p;
        }

        Rust.Pose _pose, _drawn;
        bool _clean;   // последний кадр был без летающих значков

        /// <summary>Нарисовать в буфер BGRA (Pbgra32): scale — пикселей на единицу модели, (cx, cy) — центр тела.</summary>
        /// <param name="same">На картинке уже то же самое — буфер не тронут.</param>
        public bool Draw(int[] px, int w, int h, double scale, double cx, double cy, out bool same)
        {
            var p = _pose;
            p.Scale = F(scale); p.Cx = F(cx); p.Cy = F(cy);
            p.Shadow = Shadow ? 1 : 0;
            int n = Math.Min(_bits.Count, _buf.Length);
            same = n == 0 && _clean && Rust.MascotSame(_drawn, p);
            if (same) return true;
            _drawn = p;
            _clean = n == 0;
            for (int i = 0; i < n; i++) _buf[i] = _bits[i];
            return Rust.Mascot(px, w, h, p, _buf, n);
        }

        // ------------------------------------------------------------------
        //  Позы
        // ------------------------------------------------------------------

        Rust.Pose Base()
        {
            double sway = Sin(_t * 1.1);
            var p = new Rust.Pose
            {
                Time = F(_t % 3600), Skin = Math.Max(0, Array.IndexOf(SkinIds, Skin)), Tint = U(Tint), Accent = U(Accent), Alpha = 1,
                Yaw = F(LookX * 0.34), Pitch = F(-LookY * 0.16), Squash = F(1 + Sin(_t * 2.2) * 0.018), OpenL = 1, OpenR = 1, Eye = 1, LookX = F(LookX), LookY = F(LookY),
                Pattern = Math.Max(0, Array.IndexOf(PatternIds, Wear.Pattern)), Neck = Math.Max(0, Array.IndexOf(NeckIds, Wear.Neck)), Tint2 = U(Wear.Second(Tint, Accent)),
                MouthW = 0.125f, MouthC = 0.75f, Roll = F(sway * 0.015), Tail = F(sway * 0.5),
            };
            Hands(ref p, -0.88, -0.32 + sway * 0.015, 0.28, 0.88, -0.32 - sway * 0.015, 0.28);
            return p;
        }

        static void Hands(ref Rust.Pose p, double lx, double ly, double lz, double rx, double ry, double rz)
        { p.Lx = F(lx); p.Ly = F(ly); p.Lz = F(lz); p.Rx = F(rx); p.Ry = F(ry); p.Rz = F(rz); }
        static void Eyes(ref Rust.Pose p, int kind) => p.EyeL = p.EyeR = kind;
        static void Mouth(ref Rust.Pose p, double w, double curve, double open = 0, double tongue = 0, double teeth = 0)
        { p.MouthW = F(w); p.MouthC = F(curve); p.MouthO = F(open); p.Tongue = F(tongue); p.Teeth = F(teeth); }
        static void Brows(ref Rust.Pose p, double l, double r, double y = 0, double show = 1) { p.Brow = F(show); p.BrowL = F(l); p.BrowR = F(r); p.BrowY = F(y); }

        void Add(int kind, uint col, double x, double y, double z, double size, double rot, double alpha)
        {
            if (_bits.Count < Rust.MaxBits && alpha > 0.01) _bits.Add(new Rust.Bit { Kind = kind, Color = col, X = F(x), Y = F(y), Z = F(z), Size = F(size), Rot = F(rot), Alpha = F(alpha) });
        }

        /// <summary>Значки, всплывающие вверх от точки.</summary>
        void Rise(int kind, uint col, int n, double rate, double size, double x, double spread, double y = 0.55, double height = 0.75)
        {
            for (int i = 0; i < n; i++)
            {
                double f = _t * rate + (double)i / n, ph = Frac(f), id = Math.Floor(f) * 7 + i;
                Add(kind, col, x + (Hash(id) - 0.5) * 2 * spread + Sin(ph * 6 + i) * 0.06, y + ph * height, 0.5, size * (0.6 + 0.4 * Ease(ph * 4)), Sin(ph * 5 + id) * 0.35, Math.Min(1, Sin(ph * Math.PI) * 1.8) * Ease(_blend));
            }
        }

        /// <summary>Падают сверху: дождь, снег, конфетти.</summary>
        void Fall(int kind, uint[] cols, int n, double rate, double size, double spin, double z = -0.6, double bottom = -0.85)
        {
            for (int i = 0; i < n; i++)
            {
                double f = _t * rate * (0.8 + 0.4 * Hash(i)) + (double)i / n, ph = Frac(f), id = Math.Floor(f) * 13 + i;
                Add(kind, cols[(int)(Hash(id + 3) * cols.Length) % cols.Length], (Hash(id) - 0.5) * 2.9, 1.45 + (bottom - 1.45) * ph, i % 2 == 0 ? z : 0.9, size, spin * (_t + id), Math.Min(1, Sin(ph * Math.PI) * 2.5) * Ease(_blend));
            }
        }

        /// <summary>Кружатся вокруг головы.</summary>
        void Orbit(int kind, uint col, int n, double speed, double size, double y = 0.82)
        {
            for (int i = 0; i < n; i++)
            {
                double a = _t * speed + i * Math.PI * 2 / n;
                Add(kind, col, Math.Cos(a) * 0.82, y + Sin(a * 2) * 0.04, Sin(a) * 0.8, size, 0, Ease(_blend));
            }
        }

        static readonly uint[] Confetti = { 0xFF375F, 0xFFD60A, 0x30D158, 0x0A84FF, 0xBF5AF2, 0xFF9F0A }, Water = { 0x6CC4FF }, Snow = { 0xE8F4FF };
        const uint Red = 0xFF375F, Gold = 0xFFD60A, Blue = 0x7CCBFF, Pale = 0xDDE6F2;

        int Item(int id) => Props ? id : 0;

        void Target(string mood, ref Rust.Pose p)
        {
            double t = _t;
            string hat = Hat ?? "auto", auto = null;
            switch (mood)
            {
                case "dance":
                {
                    double beat = (Bpm > 50 ? Bpm : 110) / 60.0, ph = t * beat * Math.PI * 2, half = ph / 2, lv = Math.Clamp(Level, 0, 1);
                    p.Y = F(Math.Abs(Sin(half)) * (0.10 + lv * 0.20));
                    p.Squash = F(1 + Math.Cos(ph) * 0.06 * (0.5 + lv));
                    p.Roll = F(Sin(half) * 0.13);
                    p.FootL = F(Up(Sin(half)) * 0.16); p.FootR = F(Up(-Sin(half)) * 0.16);
                    p.Tail = F(Sin(half) * 1.2);
                    // каждые восемь ударов — новое движение
                    switch ((int)(t * beat / 8) % 4)
                    {
                        case 0: Hands(ref p, -0.95, -0.05 + Sin(half) * 0.38, 0.35, 0.95, -0.05 - Sin(half) * 0.38, 0.35); p.Yaw += F(Sin(half) * 0.30); break;
                        case 1: Hands(ref p, -0.78 + Sin(half) * 0.16, 0.62, 0.25, 0.78 + Sin(half) * 0.16, 0.62, 0.25); break;
                        case 2: { double s = Sin(half / 2); Hands(ref p, -0.55, -0.15 + Sin(ph) * 0.10, 0.78, 0.55, -0.15 - Sin(ph) * 0.10, 0.78); p.Yaw += F(s * 0.85); break; }
                        default: { bool right = Sin(half / 2) > 0; Hands(ref p, right ? -0.7 : -0.98, right ? -0.4 : 0.60, 0.4, right ? 0.98 : 0.7, right ? 0.60 : -0.4, 0.4); p.Yaw += right ? 0.25f : -0.25f; break; }
                    }
                    Eyes(ref p, 1); Mouth(ref p, 0.15, 0.9, 0.35 + lv * 0.5, 0.7); p.Blush = 0.5f; p.Glow = F(lv * 0.7);
                    Rise(2, U(Accent), 3, 0.5, 0.15, 0, 0.95);
                    auto = "headphones";
                    break;
                }
                case "party":
                    p.Y = F(Math.Abs(Sin(t * 7)) * 0.26); p.Roll = F(Sin(t * 7) * 0.14); p.Squash = F(1 + Math.Cos(t * 14) * 0.05);
                    Hands(ref p, -0.86, 0.60 + Sin(t * 14) * 0.08, 0.2, 0.86, 0.60 - Sin(t * 14) * 0.08, 0.2);
                    Eyes(ref p, 1); Mouth(ref p, 0.17, 1, 0.9, 0.8, 0.5); p.Blush = 0.6f;
                    Fall(4, Confetti, 14, 0.55, 0.075, 4);
                    auto = "party";
                    break;
                case "happy":
                    p.Y = F(Math.Abs(Sin(t * 5)) * 0.07); p.Squash = F(1 + Math.Cos(t * 10) * 0.025); p.Roll = F(Sin(t * 5) * 0.05);
                    Hands(ref p, -0.90, -0.08 + Sin(t * 10) * 0.05, 0.36, 0.90, -0.08 + Sin(t * 10) * 0.05, 0.36);
                    Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.5, 0.7); p.Blush = 0.55f; p.Tail = F(Sin(t * 10));
                    break;
                case "sleep":
                {
                    double br = Sin(t * 1.5);
                    p.Squash = F(0.97 + br * 0.035); p.Roll = 0.10f; p.Pitch = 0.13f; p.Yaw = 0.12f;
                    Eyes(ref p, 2); Mouth(ref p, 0.035, 0, 0.10 + br * 0.05); p.Blush = 0.3f; p.EarL = p.EarR = 0.45f;
                    Hands(ref p, -0.42, -0.50, 0.66, 0.42, -0.50, 0.66);
                    // пузырь у носа растёт с дыханием и буквы z
                    Add(11, 0xCFE8FF, 0.30, -0.06, 1.0, 0.10 + 0.09 * (br * 0.5 + 0.5), 0, Ease(_blend));
                    for (int i = 0; i < 3; i++)
                    {
                        double ph = Frac(t * 0.32 + i / 3.0);
                        Add(3, 0xBFD0FF, 0.55 + ph * 0.45 + Sin(ph * 7) * 0.07, 0.55 + ph * 0.75, 0.4, 0.07 + ph * 0.09, -0.15 + Sin(ph * 5) * 0.2, Sin(ph * Math.PI) * Ease(_blend));
                    }
                    auto = "nightcap";
                    break;
                }
                case "sleepy":
                {
                    double nod = Up(Sin(t * 1.3));
                    p.Lid = F(0.50 + nod * 0.28); p.Pitch = F(0.06 + nod * 0.20); p.Roll = F(Sin(t * 0.65) * 0.08);
                    Mouth(ref p, 0.06, 0.2, 0.12); p.EarL = p.EarR = 0.35f; p.Blush = 0.2f;
                    Hands(ref p, -0.84, -0.42, 0.3, 0.84, -0.42, 0.3);
                    Rise(3, 0xBFD0FF, 1, 0.35, 0.09, 0.65, 0.1);
                    auto = "nightcap";
                    break;
                }
                case "surprised":
                    p.OpenL = p.OpenR = 1.18f; p.Eye = 1.08f; Mouth(ref p, 0.06, 0, 0.55); Brows(ref p, 0.1, 0.1, 0.5); p.Y = 0.05f; p.Squash = 1.05f;
                    Hands(ref p, -0.92, 0.05, 0.42, 0.92, 0.05, 0.42);
                    Add(8, Gold, 0.82, 0.92 + Sin(t * 8) * 0.03, 0.6, 0.17, -0.2, Ease(_blend));
                    break;
                case "alert":
                    p.X = F(Sin(t * 40) * 0.022); Eyes(ref p, 9); p.Eye = 1.18f; Mouth(ref p, 0.08, -0.3, 0.5); Brows(ref p, -0.5, -0.5, 0.6);
                    Hands(ref p, -0.56, -0.20, 0.70, 0.56, -0.20, 0.70); p.EarL = p.EarR = -0.2f;
                    for (int i = -1; i <= 1; i += 2) Add(8, 0xFF453A, i * 0.85, 0.95 + Sin(t * 10 + i) * 0.04, 0.6, 0.17, i * -0.25, Ease(_blend));
                    break;
                case "scared":
                    p.X = F(Sin(t * 47) * 0.028); p.Squash = 0.90f; Eyes(ref p, 9); p.Eye = 1.28f; Mouth(ref p, 0.13, -0.2, 0.08); p.MouthWave = 1; Brows(ref p, -0.7, -0.7, 0.55);
                    Hands(ref p, -0.30, -0.36, 0.84, 0.30, -0.36, 0.84); p.EarL = p.EarR = 0.7f;
                    Rise(5, Blue, 2, 0.9, 0.09, 0, 0.85, 0.35, 0.5);
                    break;
                case "sad":
                    Sad(ref p); p.Squash = F(0.97 + Sin(t * 1.5) * 0.015);
                    Hands(ref p, -0.84, -0.46, 0.22, 0.84, -0.46, 0.22);
                    break;
                case "cry":
                    Sad(ref p); Eyes(ref p, 2); Mouth(ref p, 0.12, -0.8, 0.42 + 0.12 * Sin(t * 9), 0.5); p.Y = F(Math.Abs(Sin(t * 9)) * 0.02);
                    Hands(ref p, -0.60, -0.12, 0.72, 0.60, -0.12, 0.72);
                    for (int i = 0; i < 6; i++)
                    {
                        double ph = Frac(t * 1.3 + i / 6.0), s = i % 2 * 2 - 1;
                        Add(5, 0x5AB8FF, s * (0.38 + ph * 0.42), 0.02 + ph * 0.30 - ph * ph * 1.05, 1.0, 0.10, s * ph * 1.2, (1 - ph) * 1.5 * Ease(_blend));
                    }
                    break;
                case "love":
                    Eyes(ref p, 3); p.Eye = F(1.10 + 0.13 * Math.Abs(Sin(t * 4))); Mouth(ref p, 0.14, 1, 0.45, 0.7); p.Blush = 1;
                    p.Roll = F(Sin(t * 2.4) * 0.12); p.Y = F(0.04 + Sin(t * 4) * 0.03);
                    Hands(ref p, -0.24, -0.36, 0.84, 0.24, -0.36, 0.84); p.Tail = F(Sin(t * 7));
                    Rise(0, Red, 5, 0.55, 0.15, 0, 0.95, 0.35, 1.0);
                    break;
                case "kiss":
                {
                    double ph = Frac(t * 0.6), go = Ease((ph - 0.25) * 3);
                    p.EyeL = 1; Mouth(ref p, 0.042, 0, 0.14); p.Blush = 1; p.Roll = 0.12f; p.Lid = 0.15f;
                    Hands(ref p, -0.82, -0.36, 0.3, 0.16 + go * 0.62, -0.24 + go * 0.22, 0.88 - go * 0.2);
                    Add(0, Red, 0.25 + ph * 0.85, -0.05 + ph * 0.95, 1.1, 0.10 + ph * 0.13, Sin(ph * 8) * 0.3, Sin(ph * Math.PI) * 1.6 * Ease(_blend));
                    Rise(0, 0xFF7AA8, 2, 0.5, 0.09, 0.6, 0.35);
                    break;
                }
                case "focus":
                    p.Lid = 0.22f; p.LidAng = 0.35f; Mouth(ref p, 0.05, 0.1); p.MouthX = 0.2f; Brows(ref p, 0.28, 0.28, -0.35); p.LookY = -0.35f; p.Pitch += 0.06f;
                    Hands(ref p, -0.40, -0.48, 0.70, 0.24, -0.34, 0.84);
                    break;
                case "work":
                    p.Lid = 0.18f; p.LookX = F(Sin(t * 0.9) * 0.4); p.LookY = -0.55f; p.Pitch = 0.09f; p.Yaw = -0.22f; Mouth(ref p, 0.06, 0.5); Brows(ref p, 0.18, 0.18, -0.2, 0.8);
                    Hands(ref p, -0.30, -0.42 + Up(Sin(t * 15)) * 0.05, 0.74, 0.30, -0.42 + Up(Sin(t * 15 + 2)) * 0.05, 0.74);
                    p.Prop = Item(1);
                    break;
                case "read":
                    p.LookX = F(Frac(t * 0.45) * 1.4 - 0.7); p.LookY = -0.75f; p.Pitch = 0.10f; p.Lid = 0.12f; Mouth(ref p, 0.07, 0.7); p.Glasses = 1;
                    Hands(ref p, -0.42, -0.50, 0.84, 0.42, -0.50, 0.84);
                    p.Prop = Item(4);
                    break;
                case "game":
                    p.X = F(Sin(t * 3.1) * 0.03); p.Roll = F(Sin(t * 2.3) * 0.12); p.LookY = -0.4f; p.LookX = F(Sin(t * 4) * 0.5); p.Lid = 0.12f; p.LidAng = 0.3f;
                    Brows(ref p, 0.35, 0.35, -0.2); Mouth(ref p, 0.09, 0.8, 0.22, 1); p.MouthX = 0.3f;
                    Hands(ref p, -0.40, -0.48 + Up(Sin(t * 17)) * 0.03, 0.82, 0.40, -0.48 + Up(Sin(t * 13)) * 0.03, 0.82);
                    p.Prop = Item(3);
                    break;
                case "coffee":
                {
                    double c = Frac(t * 0.24), sip = Ease(c * 5) * (1 - Ease((c - 0.45) * 5));
                    Hands(ref p, -0.82, -0.38, 0.3, 0.50 - sip * 0.42, -0.38 + sip * 0.02, 0.66 + sip * 0.10);
                    if (sip > 0.6) Eyes(ref p, 1); else p.Lid = 0.1f;
                    p.Pitch = F(-0.12 * sip); Mouth(ref p, 0.10, 0.9); p.Blush = 0.4f;
                    p.Prop = Item(2);
                    if (Props) for (int i = 0; i < 3; i++) { double ph = Frac(t * 0.5 + i / 3.0); Add(13, 0xFFFFFF, p.Rx + 0.02 + Sin(ph * 6 + i) * 0.05, p.Ry + 0.30 + ph * 0.45, 1.0, 0.05 + ph * 0.06, 0, Sin(ph * Math.PI) * 0.45 * Ease(_blend)); }
                    break;
                }
                case "eat":
                {
                    double c = Frac(t * 0.7), bite = Ease(c * 4) * (1 - Ease((c - 0.4) * 4));
                    Hands(ref p, -0.40, -0.46, 0.72, 0.52 - bite * 0.36, -0.44 + bite * 0.06, 0.68 + bite * 0.12);
                    if (bite > 0.5) Eyes(ref p, 1);
                    Mouth(ref p, 0.10, 0.8, bite > 0.5 ? 0.5 : 0.10 + 0.14 * Math.Abs(Sin(t * 11)), 0.4); p.Blush = 0.55f;
                    p.Squash = F(1 + Sin(t * 11) * 0.015);
                    p.Prop = Item(Meal);
                    for (int i = 0; i < 4; i++) { double ph = Frac(t * 1.4 + i / 4.0); Add(6, 0xFFE0A8, 0.18 + (Hash(i + Math.Floor(t * 1.4)) - 0.5) * 0.5 * ph, -0.28 - ph * 0.45, 1.1, 0.026, 0, (1 - ph) * Ease(_blend)); }
                    break;
                }
                case "hungry":
                    Sad(ref p, 0.6); p.LookY = 0.3f; Mouth(ref p, 0.10, -0.2, 0.28, 0.9); p.Squash = F(0.97 + Sin(t * 5) * 0.02);
                    Hands(ref p, -0.26, -0.48, 0.78, 0.26, -0.48, 0.78);
                    Add(5, Blue, 0.16, -0.36 - Frac(t * 0.5) * 0.35, 1.0, 0.055, 0, Sin(Frac(t * 0.5) * Math.PI) * Ease(_blend));
                    break;
                case "sing":
                {
                    double lv = Math.Max(Math.Clamp(Level, 0, 1), 0.35 + 0.35 * Math.Abs(Sin(t * 5.5) * Sin(t * 2.1)));
                    p.Roll = F(Sin(t * 2.2) * 0.13); p.Pitch = F(-0.10 - lv * 0.06); Eyes(ref p, Frac(t * 0.17) < 0.55 ? 1 : 2);
                    Mouth(ref p, 0.10, 0.3, 0.2 + lv * 0.8, 0.6); p.Blush = 0.4f;
                    Hands(ref p, -0.94, 0.14 + Sin(t * 2.2) * 0.22, 0.4, 0.34, -0.42, 0.74);
                    p.Prop = Item(5);
                    Rise(2, U(Accent), 3, 0.55, 0.15, -0.2, 0.9);
                    break;
                }
                case "listen":
                    p.Roll = F(0.13 + Sin(t * 1.7) * 0.02); p.LookX = 0.6f; p.LookY = 0.35f; Mouth(ref p, 0.07, 0.6); Brows(ref p, 0, 0.2, 0.25, 0.8);
                    Hands(ref p, -0.82, -0.40, 0.3, 0.84, 0.16, 0.36);
                    Rise(2, U(Accent), 2, 0.4, 0.12, 0.95, 0.15, 0.2, 0.9);
                    break;
                case "call":
                    p.Roll = F(0.10 + Sin(t * 1.9) * 0.03); Mouth(ref p, 0.09, 0.6, 0.15 + 0.35 * Math.Abs(Sin(t * 6.5) * Sin(t * 1.3)), 0.4); p.LookX = 0.3f;
                    Hands(ref p, -0.70, -0.14 + Sin(t * 3) * 0.12, 0.60, 0.88, 0.02, 0.36);
                    p.Prop = Item(14);
                    break;
                case "think":
                {
                    p.LookX = 0.6f; p.LookY = 0.8f; p.Roll = 0.09f; Mouth(ref p, 0.05, -0.1); p.MouthX = 0.9f; Brows(ref p, -0.1, 0.35, 0.2);
                    Hands(ref p, -0.46, -0.50, 0.66, 0.20, -0.38, 0.84);
                    int dots = (int)(t * 2.4) % 4;
                    for (int i = 0; i < 3; i++) Add(6, U(Accent), 0.62 + i * 0.22, 0.98 + (i == dots ? 0.06 : 0), 0.4, 0.07, 0, (i < dots || dots == 3 ? 1 : 0.3) * Ease(_blend));
                    break;
                }
                case "curious":
                    p.Roll = 0.18f; p.OpenL = 1.1f; p.OpenR = 1.1f; Brows(ref p, 0, 0.35, 0.45); Mouth(ref p, 0.06, 0.4, 0.10); p.Yaw += F(Sin(t * 1.6) * 0.22); p.Y = 0.03f;
                    Add(7, U(Accent), 0.82, 0.95 + Sin(t * 3) * 0.04, 0.5, 0.18, -0.15 + Sin(t * 3) * 0.1, Ease(_blend));
                    break;
                case "confused":
                    p.OpenL = 1.22f; p.OpenR = 0.62f; Brows(ref p, 0.1, 0.5, 0.35); p.Roll = F(Sin(t * 2.4) * 0.15); Mouth(ref p, 0.07, -0.2); p.MouthWave = 0.6f; p.MouthX = 0.4f;
                    Hands(ref p, -0.84, -0.40, 0.3, 0.64, 0.52 + Sin(t * 12) * 0.03, 0.40);
                    Add(7, Gold, -0.80, 0.95 + Sin(t * 3) * 0.04, 0.5, 0.17, 0.2, Ease(_blend));
                    break;
                case "search":
                    Hands(ref p, -0.82, -0.40, 0.3, 0.20 + Sin(t * 1.2) * 0.14, -0.18, 0.74); p.LookX = F(Sin(t * 1.2)); p.LookY = -0.1f; p.Yaw = F(Sin(t * 1.2) * 0.28);
                    p.Lid = 0.1f; Brows(ref p, 0.2, 0.2, 0); Mouth(ref p, 0.06, 0.3); p.Prop = Item(6);
                    break;
                case "wink":
                    p.EyeR = 1; Mouth(ref p, 0.13, 1, 0.12); p.MouthX = 0.3f; p.Blush = 0.5f; p.Roll = -0.10f; p.Yaw += 0.14f;
                    Hands(ref p, -0.84, -0.38, 0.3, 0.78, 0.02, 0.58);
                    { double ph = Frac(t * 1.1); Add(1, Gold, 0.72 + ph * 0.16, 0.36 + ph * 0.2, 1.0, 0.13 * Sin(ph * Math.PI), ph * 2, Ease(_blend)); }
                    break;
                case "wave":
                    Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.45, 0.7); p.Blush = 0.45f; p.Roll = -0.07f; p.Y = F(Math.Abs(Sin(t * 4)) * 0.04);
                    Hands(ref p, -0.86, -0.34, 0.28, 0.98 + Sin(t * 12) * 0.14, 0.56 + Math.Cos(t * 12) * 0.03, 0.26);
                    break;
                case "yawn":
                {
                    double o = Up(Sin(t * 1.9 + 0.3));
                    p.Squash = F(1 + o * 0.09); p.Pitch = F(-o * 0.16); if (o > 0.35) Eyes(ref p, 2); else p.Lid = 0.45f;
                    Mouth(ref p, 0.06 + o * 0.05, 0, 0.12 + o * 0.85, 0.6); Hands(ref p, -0.84, -0.40, 0.3, 0.50 - o * 0.16, -0.36 + o * 0.04, 0.74); p.EarL = p.EarR = F(0.2 + o * 0.2);
                    if (o > 0.6) Add(5, Blue, 0.58, -0.02, 1.0, 0.06, 0, (o - 0.6) * 2.5);
                    break;
                }
                case "hot":
                    p.Tint = U(Mix(Tint, 0xFF5A3C, 0.42)); p.Lid = 0.35f; p.LidAng = -0.3f; p.Squash = F(1 + Sin(t * 8) * 0.03); Mouth(ref p, 0.11, 0.5, 0.45 + 0.1 * Sin(t * 8), 1.2); p.Blush = 0.9f;
                    Hands(ref p, -0.86, -0.40, 0.3, 0.72 + Sin(t * 14) * 0.10, 0.02, 0.60);
                    for (int i = 0; i < 4; i++) { double ph = Frac(t * 0.7 + i / 4.0), s = i % 2 * 2 - 1; Add(5, Blue, s * (0.62 + 0.1 * Hash(i)), 0.48 - ph * 0.8, 0.9, 0.085, 0, Sin(ph * Math.PI) * 1.4 * Ease(_blend)); }
                    break;
                case "cold":
                    p.Tint = U(Mix(Tint, 0x9FD8FF, 0.5)); p.X = F(Sin(t * 42) * 0.02); p.Lid = 0.25f; Brows(ref p, -0.45, -0.45, 0); Mouth(ref p, 0.11, 0, 0.12, 0, 1); p.MouthWave = 0.8f; p.Blush = 0.7f;
                    Hands(ref p, -0.40, -0.34, 0.78, 0.40, -0.34, 0.78); p.Scarf = 1;
                    Fall(10, Snow, 9, 0.22, 0.085, 0.8);
                    break;
                case "rain":
                    Hands(ref p, -0.82, -0.40, 0.3, 0.56, -0.12, 0.50); p.LookY = 0.6f; p.LookX = F(Sin(t * 0.8) * 0.5); Mouth(ref p, 0.08, 0.5); p.Roll = F(Sin(t * 1.5) * 0.04); p.Prop = Item(7);
                    Fall(5, Water, 12, 1.1, 0.07, 0, -0.9);
                    break;
                case "dizzy":
                    Eyes(ref p, 5); p.Eye = 1.12f; p.Roll = F(Sin(t * 4.5) * 0.22); p.Pitch = F(Math.Cos(t * 4.5) * 0.12); p.X = F(Sin(t * 4.5) * 0.06); Mouth(ref p, 0.12, -0.1, 0.12); p.MouthWave = 1;
                    Hands(ref p, -0.94, 0.02 + Sin(t * 4.5) * 0.2, 0.3, 0.94, 0.02 - Sin(t * 4.5) * 0.2, 0.3);
                    Orbit(1, Gold, 4, 4.2, 0.12);
                    break;
                case "cool":
                    p.Glasses = 2; Mouth(ref p, 0.12, 0.9); p.MouthX = 0.5f; p.Roll = F(-0.07 + Sin(t * 2) * 0.03); p.Pitch = -0.06f; Brows(ref p, 0.15, 0.35, 0.75);
                    Hands(ref p, -0.82, -0.36, 0.40, 0.66, -0.02, 0.66);
                    { double ph = Frac(t * 0.45); Add(1, 0xFFFFFF, 0.50, 0.26, 1.2, 0.16 * Up(Sin(ph * Math.PI * 4)) * (ph < 0.25 ? 1 : 0), ph * 4, Ease(_blend)); }
                    break;
                case "charging":
                    Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.45, 0.6); p.Accent = 0x30D158; p.Glow = F(0.55 + 0.35 * Sin(t * 5)); p.Y = F(0.05 + Sin(t * 5) * 0.03);
                    Hands(ref p, -0.84, 0.44, 0.35, 0.84, 0.44, 0.35);
                    Rise(9, 0x5BF07F, 4, 0.8, 0.16, 0, 1.05, -0.2, 1.1);
                    break;
                case "angry":
                    p.Tint = U(Mix(Tint, 0xFF3030, 0.50)); p.Roll = F(Sin(t * 26) * 0.03); p.Lid = 0.30f; p.LidAng = 0.85f; Brows(ref p, 0.75, 0.75, -0.55); Mouth(ref p, 0.11, -0.8, 0.12, 0, 1);
                    Hands(ref p, -0.80, -0.30, 0.46, 0.80, -0.30, 0.46); p.FootR = F(Up(Sin(t * 11)) * 0.12);
                    Add(12, 0xFF2D2D, 0.62, 0.66, 0.9, 0.17 + Sin(t * 9) * 0.02, 0.2, Ease(_blend));
                    for (int i = 0; i < 4; i++) { double ph = Frac(t * 1.1 + i / 4.0), s = i % 2 * 2 - 1; Add(13, Pale, s * (0.88 + ph * 0.40), 0.40 + ph * 0.30, 0.3, 0.07 + ph * 0.08, 0, (1 - ph) * 0.8 * Ease(_blend)); }
                    break;
                case "grumpy":
                    p.Yaw = F(0.50 + Sin(t * 0.9) * 0.05); p.Lid = 0.35f; p.LidAng = 0.45f; p.LookX = -0.7f; Brows(ref p, 0.45, 0.45, -0.35); Mouth(ref p, 0.055, -0.9); p.Blush = 0.7f; p.Squash = 0.97f;
                    Hands(ref p, -0.26, -0.38, 0.80, 0.22, -0.46, 0.84);
                    { double ph = Frac(t * 0.6); Add(13, Pale, 0.30 + ph * 0.5, -0.22 + ph * 0.15, 1.1, 0.05 + ph * 0.10, 0, Sin(ph * Math.PI) * 0.8 * Ease(_blend)); }
                    break;
                case "laugh":
                    Eyes(ref p, 6); Mouth(ref p, 0.17, 1, 0.75 + 0.25 * Math.Abs(Sin(t * 14)), 0.8, 0.5); p.Blush = 0.6f; p.Y = F(Math.Abs(Sin(t * 14)) * 0.07); p.Squash = F(1 + Sin(t * 28) * 0.03);
                    p.Roll = F(Sin(t * 4) * 0.10); p.Pitch = F(-0.08 + Sin(t * 14) * 0.04); Hands(ref p, -0.40, -0.44, 0.76, 0.40, -0.44, 0.76);
                    for (int i = 0; i < 2; i++) { double ph = Frac(t * 1.2 + i / 2.0), s = i * 2 - 1; Add(5, Blue, s * (0.55 + ph * 0.45), 0.14 + ph * 0.30 - ph * ph * 0.7, 1.0, 0.08, s, (1 - ph) * Ease(_blend)); }
                    break;
                case "bored":
                    p.Lid = 0.52f; p.LookX = F(Sin(t * 0.5) * 0.8); p.Roll = F(0.15 + Sin(t * 0.9) * 0.03); Mouth(ref p, 0.07, -0.15); p.MouthX = 0.3f; p.EarL = p.EarR = 0.3f; p.Squash = F(0.97 + Sin(t * 1.4) * 0.02);
                    Hands(ref p, -0.84, -0.44, 0.25, 0.54, -0.18, 0.70);
                    { double ph = Frac(t * 0.35); Add(13, Pale, 0.10 + ph * 0.5, -0.30 + ph * 0.05, 1.1, 0.04 + ph * 0.10, 0, ph < 0.5 ? Sin(ph * 2 * Math.PI) * 0.7 * Ease(_blend) : 0); }
                    break;
                case "proud":
                    Eyes(ref p, 2); Mouth(ref p, 0.14, 1); p.Pitch = -0.17f; p.Y = 0.05f; p.Squash = F(1.04 + Sin(t * 2) * 0.015); p.Blush = 0.35f; Brows(ref p, 0.1, 0.1, 0.45, 0.7);
                    Hands(ref p, -0.82, -0.22, 0.44, 0.82, -0.22, 0.44);
                    for (int i = 0; i < 3; i++) { double ph = Frac(t * 0.7 + i / 3.0); Add(1, Gold, (i - 1) * 0.92, 0.55 + (i == 1 ? 0.45 : 0.1), 0.6, 0.14 * Sin(ph * Math.PI), ph * 2, Ease(_blend)); }
                    break;
                case "shy":
                    p.LookX = -0.7f; p.LookY = -0.7f; p.Blush = 1; p.Roll = F(0.14 + Sin(t * 2) * 0.03); p.Yaw = -0.22f; p.Pitch = 0.10f; Mouth(ref p, 0.06, 0.7); Brows(ref p, -0.35, -0.35, 0.1, 0.8); p.Lid = 0.1f;
                    Hands(ref p, -0.15, -0.44 + Sin(t * 4) * 0.02, 0.86, 0.15, -0.44 - Sin(t * 4) * 0.02, 0.86); p.FootR = F(Up(Sin(t * 3)) * 0.06); p.EarL = p.EarR = 0.5f;
                    break;
                case "sick":
                    p.Tint = U(Mix(Tint, 0x9CD06A, 0.52)); p.Lid = 0.50f; p.LidAng = -0.4f; Brows(ref p, -0.5, -0.5, 0); Mouth(ref p, 0.12, -0.35, 0.06); p.MouthWave = 1; p.Roll = F(Sin(t * 1.3) * 0.11); p.EarL = p.EarR = 0.7f;
                    Hands(ref p, -0.30, -0.46, 0.78, 0.30, -0.46, 0.78);
                    Rise(11, 0xA8E05F, 3, 0.45, 0.09, 0, 0.7);
                    break;
                case "excited":
                    Eyes(ref p, 4); p.Eye = F(1.1 + 0.08 * Sin(t * 12)); Mouth(ref p, 0.17, 1, 0.95, 0.8, 0.4); p.Y = F(Math.Abs(Sin(t * 10)) * 0.22); p.Squash = F(1 + Math.Cos(t * 20) * 0.05); p.Blush = 0.6f;
                    Hands(ref p, -0.84, 0.52 + Sin(t * 20) * 0.09, 0.3, 0.84, 0.52 - Sin(t * 20) * 0.09, 0.3); p.Tail = F(Sin(t * 14));
                    Rise(1, Gold, 4, 0.8, 0.11, 0, 1.0, 0.2, 1.0);
                    break;
                case "amazed":
                    Eyes(ref p, 4); p.Eye = F(1.22 + 0.05 * Sin(t * 6)); Mouth(ref p, 0.075, 0, 0.75); p.Y = F(0.10 + Sin(t * 5) * 0.03); p.Squash = 1.05f; Brows(ref p, 0.1, 0.1, 0.9);
                    Hands(ref p, -0.58, -0.22, 0.68, 0.58, -0.22, 0.68);
                    Orbit(1, Gold, 3, 2.2, 0.10, 0.95);
                    break;
                case "headbang":
                {
                    double beat = (Bpm > 50 ? Bpm : 120) / 60.0, ph = t * beat * Math.PI * 2;
                    p.Pitch = F(0.05 + Sin(ph) * 0.45); p.Roll = F(Sin(ph / 2) * 0.10); p.Y = F(Math.Abs(Sin(ph)) * 0.08); Eyes(ref p, 6); Mouth(ref p, 0.14, 0.4, 0.55, 0.9, 1);
                    Hands(ref p, -0.90, 0.48 + Sin(ph) * 0.12, 0.3, 0.90, 0.48 + Sin(ph) * 0.12, 0.3); p.Glow = F(0.3 + Level * 0.6);
                    Rise(2, U(Accent), 3, 0.7, 0.15, 0, 1.0);
                    auto = "headphones";
                    break;
                }
                case "sneeze":
                {
                    double ph = Frac(t * 1.1);
                    if (ph < 0.68) { double a = ph / 0.68; p.Pitch = F(-0.26 * a); p.Squash = F(1 + a * 0.10); p.Lid = F(0.3 + a * 0.35); Mouth(ref p, 0.05 + a * 0.03, 0, 0.15 + a * 0.4); Brows(ref p, -0.4, -0.4, a); Hands(ref p, -0.86, -0.2 + a * 0.2, 0.3, 0.86, -0.2 + a * 0.2, 0.3); }
                    else
                    {
                        double a = (ph - 0.68) / 0.32;
                        p.Pitch = F(0.38 * (1 - a)); p.Squash = F(0.84 + a * 0.16); Eyes(ref p, 6); Mouth(ref p, 0.12, -0.2, 0.6 * (1 - a) + 0.05); Hands(ref p, -0.5, -0.3, 0.7, 0.5, -0.3, 0.7);
                        for (int i = 0; i < 8; i++) { double an = (i - 3.5) * 0.32; Add(5, Blue, Sin(an) * (0.2 + a * 1.1), -0.25 - Math.Cos(an) * a * 0.55, 1.2, 0.055, an, 1 - a); }
                    }
                    break;
                }
                case "spin":
                    Eyes(ref p, 1); Mouth(ref p, 0.16, 1, 0.7, 0.8); p.Blush = 0.5f; Hands(ref p, -1.02, 0.02, 0.1, 1.02, 0.02, 0.1); p.Y = 0.06f;
                    break;
                case "workout":
                {
                    double up = Sin(t * 3.2) * 0.5 + 0.5;
                    Hands(ref p, -0.84, -0.30, 0.4, 0.86, -0.22 + up * 0.78, 0.40); p.Lid = 0.2f; p.LidAng = 0.5f; Brows(ref p, 0.5, 0.5, -0.4); Mouth(ref p, 0.11, 0.2, 0.22, 0, 1);
                    p.Squash = F(1 + (up - 0.5) * 0.06); p.Blush = 0.8f; p.Roll = F(-0.06 + up * 0.08); p.Prop = Item(9);
                    Rise(5, Blue, 2, 0.8, 0.07, -0.5, 0.35, 0.45, 0.5);
                    break;
                }
                case "photo":
                {
                    double ph = Frac(t * 0.5);
                    Hands(ref p, -0.34, -0.40, 0.82, 0.34, -0.40, 0.82); p.EyeR = ph > 0.42 && ph < 0.62 ? 1 : 0; Mouth(ref p, 0.12, 1, 0.1); p.Prop = Item(10);
                    double f = ph > 0.5 ? Up(1 - (ph - 0.5) * 7) : 0;
                    p.Accent = 0xFFFFFF; p.Glow = F(f);
                    if (f > 0) Add(1, 0xFFFFFF, 0.02, -0.40, 1.4, 0.20 + f * 0.35, t, f);
                    break;
                }
                case "gift":
                    Hands(ref p, -0.34, -0.48, 0.80, 0.34, -0.48, 0.80); Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.4, 0.6); p.Blush = 0.7f; p.Y = F(Math.Abs(Sin(t * 4)) * 0.05); p.Prop = Item(8);
                    Rise(0, Red, 3, 0.5, 0.12, 0, 0.9);
                    break;
                case "guard":
                    Hands(ref p, -0.42, -0.36, 0.76, 0.82, -0.26, 0.42); p.Lid = 0.12f; p.LidAng = 0.4f; Brows(ref p, 0.45, 0.45, -0.2); Mouth(ref p, 0.08, 0.15); p.Squash = 1.03f; p.Accent = 0x30D158; p.Prop = Item(11);
                    p.Yaw += F(Sin(t * 0.9) * 0.25); p.Glow = F(0.25 + 0.15 * Sin(t * 3));
                    break;
                case "mischief":
                    p.Lid = 0.30f; p.LidAng = 0.5f; p.LookX = 0.5f; Mouth(ref p, 0.16, 1, 0.12, 0, 1); p.MouthX = 0.4f; Brows(ref p, 0.45, 0.45, 0.1 + Up(Sin(t * 5)) * 0.35); p.Pitch = 0.07f; p.Roll = -0.05f;
                    Hands(ref p, -0.14 + Sin(t * 9) * 0.05, -0.42, 0.86, 0.14 + Sin(t * 9) * 0.05, -0.38, 0.86); p.Tail = F(Sin(t * 5));
                    break;
                case "relieved":
                {
                    double ph = Frac(t * 0.5);
                    Eyes(ref p, 2); Mouth(ref p, 0.08, 0.8, ph < 0.4 ? 0.2 : 0); p.Squash = F(1.03 - Ease(ph * 2) * 0.06); p.Blush = 0.4f;
                    Hands(ref p, -0.84, -0.40, 0.3, 0.14, -0.46, 0.84);
                    Add(13, Pale, 0.12 + ph * 0.6, -0.26 + ph * 0.08, 1.1, 0.05 + ph * 0.12, 0, ph < 0.6 ? Sin(ph / 0.6 * Math.PI) * 0.8 * Ease(_blend) : 0);
                    break;
                }
                case "facepalm":
                    p.EyeL = 2; p.EyeR = 2; Mouth(ref p, 0.09, -0.45); p.Pitch = 0.16f; p.Roll = F(0.06 + Sin(t * 5) * 0.03); Brows(ref p, -0.3, -0.3, 0); p.EarL = p.EarR = 0.4f;
                    Hands(ref p, -0.84, -0.44, 0.28, 0.32, 0.12, 0.84);
                    break;
                case "magic":
                    Hands(ref p, -0.86, -0.30, 0.3, 0.90, 0.52 + Sin(t * 3) * 0.10, 0.36); Mouth(ref p, 0.14, 1, 0.3, 0.3); Brows(ref p, 0.2, 0.2, 0.5); p.Glow = F(0.35 + 0.25 * Sin(t * 4)); p.Y = F(0.08 + Sin(t * 2) * 0.04);
                    Orbit(1, U(Accent), 5, 2.6, 0.11, 0.35);
                    for (int i = 0; i < 4; i++) { double ph = Frac(t * 1.2 + i / 4.0), an = Hash(i + Math.Floor(t * 1.2)) * 6.3; Add(6, Gold, 0.92 + Math.Cos(an) * ph * 0.35, 0.72 + Sin(an) * ph * 0.35, 1.0, 0.045, 0, (1 - ph) * Ease(_blend)); }
                    auto = "wizard";
                    break;
                case "flip":
                {
                    // сальто назад: присел, крутанулся в воздухе, приземлился; потом гордая стойка
                    double ph = _since / 1.0, u = Math.Clamp((ph - 0.22) / 0.62, 0, 1);
                    if (u is > 0 and < 1) { p.Y = F(0.62 * 4 * u * (1 - u)); p.Pitch = F(-Ease(u) * Math.PI * 2); }
                    p.Squash *= F(ph < 0.22 ? 1 - 0.16 * Sin(ph / 0.22 * Math.PI) : ph is > 0.84 and < 1.15 ? 1 - 0.14 * Sin((ph - 0.84) / 0.31 * Math.PI) : 1);
                    double h = ph < 0.84 ? 0.45 : 0.62;
                    Hands(ref p, -0.86, h, 0.3, 0.86, h, 0.3); Mouth(ref p, 0.15, 1, 0.45, 0.6); Brows(ref p, 0.2, 0.2, 0.5); p.Blush = 0.5f;
                    if (ph > 1) Rise(1, Gold, 3, 0.8, 0.10, 0, 1.0);
                    break;
                }
                case "handstand":
                {
                    double sway2 = Sin(t * 2.4) * 0.09;
                    p.Roll = F(Math.PI * Ease(_since * 1.8) + sway2); p.Y = 0.16f;
                    Hands(ref p, -0.42, 0.92, 0.10, 0.42, 0.92, 0.10); p.FootL = F(0.06 + Sin(t * 5) * 0.06); p.FootR = F(0.06 - Sin(t * 5) * 0.06);
                    Mouth(ref p, 0.12, 0.9, 0.25, 0, 1); p.Blush = 0.9f; p.EarL = p.EarR = 0.8f; hat = "none"; auto = null;
                    break;
                }
                case "juggle":
                {
                    Hands(ref p, -0.50, -0.20 + Sin(t * 8) * 0.10, 0.70, 0.50, -0.20 - Sin(t * 8) * 0.10, 0.70); p.LookY = 0.9f; p.Pitch = -0.10f; Mouth(ref p, 0.11, 0.9, 0.2);
                    for (int i = 0; i < 4; i++)
                    {
                        double ph = Frac(t * 0.8 + i / 4.0), x = (ph < 0.5 ? ph * 4 - 1 : 3 - ph * 4) * 0.52;
                        Add(6, Confetti[i], x, 0.02 + (ph < 0.5 ? 1.15 : 1.35) * 4 * Frac(ph * 2) * (1 - Frac(ph * 2)), 1.0, 0.11, 0, Ease(_blend));
                    }
                    break;
                }
                case "meditate":
                    Eyes(ref p, 2); Mouth(ref p, 0.10, 0.8); p.Y = F(0.22 + Sin(t * 1.3) * 0.05); p.FootL = p.FootR = 0.10f; p.Glow = F(0.35 + 0.2 * Sin(t * 1.3)); p.Squash = F(1 + Sin(t * 1.3) * 0.025); p.Roll = 0;
                    Hands(ref p, -0.74, -0.42, 0.56, 0.74, -0.42, 0.56);
                    Orbit(6, U(Accent), 6, 0.9, 0.05, 0.15);
                    break;
                case "bubbles":
                    Hands(ref p, -0.82, -0.40, 0.3, 0.30, -0.22, 0.86); Mouth(ref p, 0.045, 0, 0.32); p.LookY = 0.35f; p.LookX = 0.3f; p.Blush = 0.4f; p.Squash = F(1 + Sin(t * 2.5) * 0.02);
                    for (int i = 0; i < 6; i++)
                    {
                        double ph = Frac(t * 0.28 + i / 6.0), n = i + Math.Floor(t * 0.28 + i / 6.0);
                        Add(11, i % 2 == 0 ? 0x9FE0FFu : 0xE6C8FFu, 0.16 + ph * (0.3 + Hash(n) * 0.7) + Sin(t * 2 + i) * 0.05, -0.16 + ph * 1.25, 1.1, 0.04 + Math.Min(1, ph * 4) * (0.06 + Hash(n + 3) * 0.06), 0, (ph > 0.9 ? (1 - ph) * 10 : 1) * 0.9 * Ease(_blend));
                    }
                    break;
                case "paws":
                    // два кулачка вперёд: угадай, где монетка
                    Hands(ref p, -0.46, -0.16 + Sin(t * 5) * 0.03, 0.98, 0.46, -0.16 - Sin(t * 5) * 0.03, 0.98); p.LookX = F(Sin(t * 1.4) * 0.6); Mouth(ref p, 0.13, 1, 0, 0, 0); p.MouthX = 0.3f; Brows(ref p, 0.2, 0.2, 0.45 + Sin(t * 4) * 0.15); p.Roll = F(Sin(t * 2.5) * 0.04);
                    break;
                case "coinl":
                case "coinr":
                {
                    bool left = mood == "coinl";
                    Hands(ref p, left ? -0.62 : -0.84, left ? 0.10 : -0.40, left ? 0.80 : 0.3, left ? 0.84 : 0.62, left ? -0.40 : 0.10, left ? 0.3 : 0.80);
                    p.LookX = left ? -0.8f : 0.8f; p.LookY = 0.2f; Mouth(ref p, 0.14, 1, 0.35, 0.5); p.Prop = left ? 19 : 18; p.Blush = 0.4f;
                    break;
                }
                case "rock":
                case "scissors":
                case "paper":
                {
                    double shake = _since < 0.9 ? Math.Abs(Sin(_since * 10.5)) * 0.22 : 0;
                    Hands(ref p, -0.84, -0.36, 0.3, 0.58, -0.12 + shake, 0.80); p.LookX = 0.3f; Mouth(ref p, 0.13, 0.9, 0.15); Brows(ref p, 0.3, 0.3, 0.2);
                    p.Prop = _since < 0.9 ? 0 : mood == "rock" ? 15 : mood == "scissors" ? 16 : 17;
                    break;
                }
                case "birthday":
                    Hands(ref p, -0.40, -0.52, 0.80, 0.40, -0.52, 0.80); p.Prop = Item(20); Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.45, 0.6); p.Blush = 0.7f; p.Y = F(Math.Abs(Sin(t * 3)) * 0.05); p.Roll = F(Sin(t * 3) * 0.05);
                    Rise(4, Confetti[(int)(t * 3) % 6], 5, 0.5, 0.06, 0, 1.6, 0.9, 0.6);
                    auto = "party";
                    break;
                case "balloon":
                    p.Y = F(0.16 + Sin(t * 1.6) * 0.06); p.Roll = F(Sin(t * 1.1) * 0.08); p.FootL = F(-0.05 + Sin(t * 3) * 0.05); p.FootR = F(-0.05 - Sin(t * 3) * 0.05); Eyes(ref p, 1); Mouth(ref p, 0.14, 1, 0.5, 0.7); p.Blush = 0.5f;
                    Hands(ref p, -0.94, -0.02, 0.3, 0.66, 0.30, 0.40); p.Prop = Item(13);
                    break;
            }

            // очки по настроению (читает, крутой) важнее выбранных
            if (p.Glasses == 0) p.Glasses = Math.Max(0, Array.IndexOf(GlassIds, Wear.Glasses));

            // головной убор: выбранный вручную или по случаю
            if (hat == "auto")
            {
                var d = DateTime.Now;
                bool winter = Winter ?? ((d.Month == 12 && d.Day >= 15) || (d.Month == 1 && d.Day <= 10));
                hat = auto ?? (winter ? "santa" : "none");
            }
            if (hat is "glasses" or "shades") { p.Glasses = hat == "glasses" ? 1 : 2; hat = "none"; }
            p.Hat = Math.Max(0, Array.IndexOf(HatIds, hat));
        }

        void Sad(ref Rust.Pose p, double k = 1)
        {
            p.Lid = F(0.22 * k); p.LidAng = F(-0.75 * k); Brows(ref p, -0.75 * k, -0.75 * k, 0.15); Mouth(ref p, 0.11, -0.75 * k); p.EarL = p.EarR = F(0.85 * k);
            p.LookY = -0.5f; p.Pitch = F(0.11 * k); p.Tail = -0.6f;
        }

        // ------------------------------------------------------------------
        //  Готовая картинка (для Telegram и самопроверки)
        // ------------------------------------------------------------------

        /// <summary>Портрет в PNG: персонаж на мягком фоне в тон. Можно звать из любого потока; null — ядра нет.</summary>
        public static byte[] Portrait(string skin, string hat, string mood, Color tint, Color accent, int size, Outfit wear = null)
        {
            var shot = Shot(skin, hat, mood, tint, accent, size, wear: wear);
            if (shot == null) return null;
            var px = new int[size * size];
            shot.CopyPixels(px, size * 4, 0);
            Span<double> glow = stackalloc double[] { 34 + accent.R * 0.16 + tint.R * 0.10, 34 + accent.G * 0.16 + tint.G * 0.10, 42 + accent.B * 0.16 + tint.B * 0.10 }, dark = stackalloc double[] { 15, 16, 22 };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    double dx = x / (double)size - 0.5, dy = y / (double)size - 0.52, f = Math.Clamp(1 - Math.Sqrt(dx * dx + dy * dy) / 0.72, 0, 1);
                    f = f * f * (3 - 2 * f);
                    uint p = unchecked((uint)px[y * size + x]);
                    double free = 1 - (p >> 24) / 255.0;   // снимок уже умножен на прозрачность
                    uint Mix(int sh, double g, double d) => (uint)Math.Min(255, ((p >> sh) & 255) + (d + (g - d) * f) * free) << sh;
                    px[y * size + x] = unchecked((int)(0xFF000000u | Mix(16, glow[0], dark[0]) | Mix(8, glow[1], dark[1]) | Mix(0, glow[2], dark[2])));
                }
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, px, size * 4);
            bmp.Freeze();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new System.IO.MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }

        /// <summary>Снимок персонажа нужного размера с прозрачным фоном; null — ядра нет.</summary>
        public static BitmapSource Shot(string skin, string hat, string mood, Color tint, Color accent, int size, double at = 1.1, int seed = 7, bool? winter = null, Outfit wear = null)
        {
            var rig = new MascotRig(seed) { Skin = skin, Hat = hat, Tint = tint, Accent = accent, Shadow = true, Winter = winter, Level = 0.5, Wear = wear ?? new Outfit() };
            // дойти до нужного момента мелкими шагами, чтобы уши и шапка легли на место; моргание снимку ни к чему
            rig._blinkAt = 1e9;
            for (double t = 0; t < at; t += 0.05) rig.Step(0.05, mood);
            var px = new int[size * size];
            if (!rig.Draw(px, size, size, size * 0.27, size * 0.5, size * 0.60, out _)) return null;
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, px, size * 4);
            bmp.Freeze();
            return bmp;
        }
    }
}
