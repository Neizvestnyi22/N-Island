using System;
using System.Linq;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>
    /// Живые привычки: в покое персонаж раз в 7–16 секунд делает что-нибудь своё — кот умывается, дракон пыхает огнём,
    /// сова поворачивает голову назад. Каждая привычка — пара секунд, между ними он почти не тратит процессор.
    /// </summary>
    public sealed partial class MascotRig
    {
        /// <summary>Включены ли привычки (у снимков для списков — нет).</summary>
        public bool Acts;
        /// <summary>Секунд с последнего удара музыки — танец подстраивается под него.</summary>
        public double SinceBeat = 99;
        /// <summary>Идёт привычка — рисовать нужно плавнее обычного покоя.</summary>
        public bool Acting => _act != null;
        internal bool Clean => _bits.Count == 0;

        string _act;
        double _actAt, _nextAct = 5, _beat;
        uint _danceSeed = 1;

        static readonly (string Key, double Sec)[] Common =
            { ("look", 2.6), ("stretch", 2.4), ("hop", 1.1), ("scratch", 1.9), ("tap", 2.2), ("tilt", 2.0), ("wiggle", 1.4), ("hum", 2.6), ("peek", 2.4), ("hug", 2.0),
                ("bow", 2.2), ("flex", 2.6), ("shrug", 1.7), ("balance", 3.0), ("peekaboo", 2.8), ("plane", 3.0), ("clap", 1.8), ("dust", 2.2) };

        static (string Key, double Sec)[] Own(string skin) => skin switch
        {
            "cat" => new[] { ("groom", 2.8), ("wag", 2.0), ("blep", 2.2) },
            "fox" => new[] { ("groom", 2.8), ("wag", 2.0), ("ears", 1.4) },
            "raccoon" => new[] { ("groom", 2.6), ("rub", 2.4), ("wag", 2.0) },
            "hamster" => new[] { ("groom", 2.4), ("chew", 2.6), ("rub", 2.2) },
            "dog" => new[] { ("wag", 2.4), ("blep", 2.4), ("ears", 1.2), ("spinhop", 1.6) },
            "bunny" => new[] { ("ears", 1.6), ("bighop", 1.4), ("chew", 2.0) },
            "koala" => new[] { ("ears", 1.4), ("chew", 3.0), ("doze", 3.4) },
            "sheep" => new[] { ("bighop", 1.4), ("chew", 2.6), ("ears", 1.2) },
            "panda" => new[] { ("chew", 2.8), ("roll", 2.0), ("doze", 3.0) },
            "bear" => new[] { ("roll", 2.0), ("rub", 2.2), ("doze", 3.0) },
            "capybara" => new[] { ("doze", 4.0), ("chew", 3.0), ("blep", 2.4) },
            "dragon" => new[] { ("flame", 2.2), ("fly", 2.8), ("wag", 1.8) },
            "dino" => new[] { ("roar", 1.8), ("wag", 1.8), ("stomp", 1.8) },
            "octopus" => new[] { ("arms", 2.8), ("bubble", 2.6), ("roll", 1.8) },
            "axolotl" => new[] { ("ears", 1.8), ("bubble", 2.6), ("arms", 2.2) },
            "blob" => new[] { ("bubble", 2.4), ("jelly", 1.6), ("roll", 1.8) },
            "bee" => new[] { ("fly", 3.0), ("buzz", 1.6), ("wag", 1.4) },
            "chick" => new[] { ("waddle", 2.4), ("fly", 1.8), ("peck", 1.8) },
            "penguin" => new[] { ("waddle", 2.6), ("fly", 1.4), ("roll", 1.8) },
            "owl" => new[] { ("owlturn", 3.4), ("fly", 1.6), ("slowblink", 2.0) },
            "frog" => new[] { ("bighop", 1.3), ("croak", 1.8), ("blep", 0.9) },
            "robot" => new[] { ("scan", 2.8), ("glitch", 1.0), ("ears", 1.0) },
            "ghost" => new[] { ("boo", 2.6), ("fly", 3.0), ("jelly", 1.6) },
            "alien" => new[] { ("fly", 2.8), ("scan", 2.4), ("ears", 1.6) },
            "unicorn" => new[] { ("sparkle", 2.4), ("bighop", 1.4), ("wag", 1.8) },
            _ => Array.Empty<(string, double)>(),
        };

        /// <summary>Подмешать привычку к спокойной позе.</summary>
        void Habit(string mood, ref Rust.Pose p)
        {
            if (!_forced && (!Acts || mood != "idle")) { _act = null; _nextAct = Math.Max(_nextAct, _t + 3); return; }
            if (_act == null)
            {
                if (_t < _nextAct) return;
                var own = Own(Skin);
                var set = own.Length > 0 && _rnd.NextDouble() < 0.6 ? own : Common;
                var pick = set[_rnd.Next(set.Length)];
                _act = pick.Key; _actAt = _t; _actLen = pick.Sec;
            }
            double u = (_t - _actAt) / _actLen;
            if (u >= 1) { _act = null; _forced = false; _nextAct = _t + 7 + _rnd.NextDouble() * 9; return; }
            var q = p;
            Act(_act, u, _t - _actAt, ref q);
            double edge = Math.Min(0.35, _actLen * 0.25), k = Ease(Math.Clamp(Math.Min(u * _actLen, (1 - u) * _actLen) / edge, 0, 1));
            if (k < 0.5) { q.EyeL = p.EyeL; q.EyeR = p.EyeR; }
            var from = p;
            Rust.Pose.Mix(from, q, F(k), ref p);
        }
        double _actLen;
        bool _forced;

        /// <summary>Показать трюк прямо сейчас: своя привычка облика, а если их нет — любая.</summary>
        public void Trick()
        {
            var set = Own(Skin) is { Length: > 0 } own ? own : Common;
            var pick = set[_rnd.Next(set.Length)];
            if (pick.Key == _act) pick = set[(Array.IndexOf(set, pick) + 1) % set.Length];
            Start(pick.Key, pick.Sec);
        }
        void Start(string act, double sec) { _act = act; _actLen = sec; _actAt = _t; _forced = true; }

        /// <summary>Лента кадров для проверки: привычка или танец, снятые через равные промежутки.</summary>
        internal static System.Windows.Media.Imaging.BitmapSource[] Film(string skin, string act, int frames, int size, int style = 1, int section = 1)
        {
            var rig = new MascotRig(5) { Skin = skin, Hat = "none", Tint = OwnColor(skin), Accent = System.Windows.Media.Color.FromRgb(0x30, 0xD5, 0xFF), Shadow = true, Bpm = 120, Level = 0.7, Style = style, Section = section, Energy = section == 3 ? 0.9 : 0.5, Sing = true };
            rig._blinkAt = 1e9;
            for (int i = 0; i < 20; i++) rig.Step(0.05, act == null ? "dance" : "idle");
            double sec = act == null ? 2.13 * frames : Own(skin).Concat(Common).First(a => a.Key == act).Sec;
            if (act != null) rig.Start(act, sec);
            var r = new System.Windows.Media.Imaging.BitmapSource[frames];
            for (int f = 0; f < frames; f++)
            {
                for (double t = 0; t < sec / (frames + 1); t += 0.04) { rig.Held += 0.04; rig.Step(0.04, act == null ? "dance" : "idle"); }
                var px = new int[size * size];
                rig.Draw(px, size, size, size * 0.27, size * 0.5, size * 0.60, out _);
                r[f] = System.Windows.Media.Imaging.BitmapSource.Create(size, size, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, px, size * 4);
            }
            return r;
        }
        internal static string[] ActsOf(string skin) => Own(skin).Select(a => a.Key).ToArray();
        internal static string[] CommonActs => Common.Select(a => a.Key).ToArray();

        /// <summary>Полный оборот: вторую половину считаем от минус половины, чтобы в конце не раскручиваться обратно.</summary>
        static double Whirl(double u) { double a = Ease(u) * Math.PI * 2; return a > Math.PI ? a - Math.PI * 2 : a; }

        void Act(string act, double u, double s, ref Rust.Pose p)
        {
            double arc = Sin(u * Math.PI);
            switch (act)
            {
                case "look": { double a = Sin(u * Math.PI * 2); p.Yaw += F(a * 0.55); p.LookX = F(a); p.LookY = F(0.2 * arc); Brows(ref p, 0.1, 0.1, 0.5, 0.5); break; }
                case "stretch":
                    p.Squash *= F(1 + arc * 0.13); Hands(ref p, -0.62, 0.30 + arc * 0.55, 0.1, 0.62, 0.30 + arc * 0.55, 0.1);
                    Eyes(ref p, 2); Mouth(ref p, 0.08, 0, 0.7 * arc, 0.3); break;
                case "hop": p.Y += F(Math.Abs(Sin(u * Math.PI * 2)) * 0.13); p.Squash *= F(1 + Math.Cos(u * Math.PI * 4) * -0.04); Mouth(ref p, 0.14, 1, 0.25); break;
                case "scratch": Hands(ref p, -0.88, -0.32, 0.28, 0.56 + Sin(s * 22) * 0.05, 0.60, 0.34); p.Roll += F(0.10); p.LookY = 0.6f; Mouth(ref p, 0.10, 0.2); break;
                case "tap": p.FootR += F(Up(Sin(s * 11)) * 0.09); p.LookX = -0.5f; p.LookY = 0.3f; Mouth(ref p, 0.09, 0.3); break;
                case "tilt": p.Roll += F(Sin(u * Math.PI * 2) * 0.24); p.Eye = 1.08f; Brows(ref p, 0.25, -0.1, 0.5, 0.6); break;
                case "wiggle": p.Roll += F(Sin(s * 16) * 0.09); p.Tail += F(Sin(s * 16) * 1.2); Eyes(ref p, 1); Mouth(ref p, 0.15, 1); p.Blush = 0.4f; break;
                case "hum": p.Roll += F(Sin(s * 3.4) * 0.10); Eyes(ref p, 2); Mouth(ref p, 0.06, 0.2, 0.25); Rise(2, U(Accent), 2, 0.55, 0.14, 0.5, 0.4); break;
                case "peek": p.X += F(arc * 0.22); p.Roll -= F(arc * 0.16); p.Yaw += F(arc * 0.35); p.LookX = 1; p.Eye = 1.1f; Mouth(ref p, 0.06, 0.1, 0.25); break;
                case "hug": Hands(ref p, -0.30, -0.24, 0.84, 0.30, -0.30, 0.86); Eyes(ref p, 1); p.Blush = 0.8f; p.Roll += F(Sin(s * 4) * 0.05); Mouth(ref p, 0.13, 1); break;
                case "bow": { double b = Ease(Math.Min(1, Math.Min(u, 1 - u) * 3.6)); p.Pitch += F(0.42 * b); Hands(ref p, -0.88 + 0.70 * b, -0.32 + 0.12 * b, 0.28 + 0.58 * b, 0.88 + 0.08 * b, -0.32 + 0.30 * b, 0.28 - 0.2 * b); Eyes(ref p, 1); Mouth(ref p, 0.13, 1); break; }
                case "flex":
                {
                    double b = 0.5 + 0.5 * Sin(s * 7); Hands(ref p, -0.82 + 0.10 * b, 0.34 + 0.10 * b, 0.30, 0.82 - 0.10 * b, 0.34 + 0.10 * b, 0.30);
                    p.Squash *= F(1 - 0.03 * b); Brows(ref p, 0.3, 0.3, -0.05); Mouth(ref p, 0.14, 0.7, 0.2, 0, 1); if (u > 0.4) Add(1, Gold, 0.80, 0.66, 0.9, 0.12 * arc, s * 2, arc); break;
                }
                case "shrug": Hands(ref p, -0.98, -0.02 + 0.10 * arc, 0.42, 0.98, -0.02 + 0.10 * arc, 0.42); p.Y += F(0.02 * arc); p.Roll += F(0.13 * arc); p.LookY = 0.5f; Brows(ref p, 0.1, 0.1, 0.5, 0.7); Mouth(ref p, 0.08, -0.4); break;
                case "balance":
                    p.FootR += F(0.20 * arc); p.Roll += F(Sin(s * 5.5) * 0.15 * arc); p.X += F(Sin(s * 5.5 + 1) * 0.04); Hands(ref p, -0.98, 0.10 + Sin(s * 5.5) * 0.20, 0.10, 0.98, 0.10 - Sin(s * 5.5) * 0.20, 0.10);
                    Mouth(ref p, 0.07, 0.1, 0.3); p.Eye = 1.06f; break;
                case "peekaboo":
                {
                    double h = u < 0.55 ? 1 : 1 - Ease((u - 0.55) / 0.10); Hands(ref p, -0.88 + 0.60 * h, -0.32 + 0.50 * h, 0.28 + 0.62 * h, 0.88 - 0.60 * h, -0.32 + 0.50 * h, 0.28 + 0.62 * h);
                    if (h > 0.5) { Eyes(ref p, 2); Mouth(ref p, 0.09, 0.6); } else { p.Eye = 1.14f; Mouth(ref p, 0.17, 1, 0.8, 0.8); p.Y += F(0.10 * Up(Sin((u - 0.55) * 14))); p.Blush = 0.5f; }
                    break;
                }
                case "plane": p.Roll += F(Sin(u * Math.PI * 4) * 0.24); p.X += F(Sin(u * Math.PI * 2) * 0.26); p.Y += F(0.10 * arc); p.Yaw += F(Math.Cos(u * Math.PI * 2) * 0.4 * arc); Hands(ref p, -1.0, 0.04, 0.0, 1.0, 0.04, 0.0); Mouth(ref p, 0.12, 0.9, 0.35); Eyes(ref p, 1); break;
                case "clap": { double b = Math.Pow(Math.Abs(Sin(s * 9)), 2); Hands(ref p, -0.12 - 0.46 * b, 0.0, 0.88 - 0.2 * b, 0.12 + 0.46 * b, 0.0, 0.88 - 0.2 * b); Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.35, 0.6); break; }
                case "dust": { bool r = u > 0.5; double b = Sin(s * 15) * 0.07; if (r) { p.Rx = F(-0.60 + b); p.Ry = 0.06f; p.Rz = 0.72f; } else { p.Lx = F(0.60 + b); p.Ly = 0.06f; p.Lz = 0.72f; } p.Yaw += r ? -0.2f : 0.2f; p.LookX = r ? -0.8f : 0.8f; p.LookY = -0.2f; p.Lid = 0.2f; break; }
                // --- свои повадки
                case "groom":
                    Hands(ref p, -0.88, -0.32, 0.28, 0.46 - 0.10 * Sin(s * 9), -0.04 + 0.16 * Sin(s * 9), 0.74); p.Roll += F(0.10); p.Yaw += 0.15f;
                    Eyes(ref p, 2); Mouth(ref p, 0.09, 0.8, 0.35, 1); break;
                case "rub": { double r = Sin(s * 13) * 0.07; Hands(ref p, -0.14 + r, -0.30 + r, 0.92, 0.14 - r, -0.30 - r, 0.94); p.Lid = 0.35f; p.LidAng = 0.15f; Mouth(ref p, 0.13, 1); break; }
                case "ears": p.EarL += F(0.45 * Up(Sin(s * 15))); p.EarR += F(0.45 * Up(-Sin(s * 15))); p.LookY = 0.5f; break;
                case "wag": p.Tail += F(Sin(s * 13) * 1.7); p.Roll += F(Sin(s * 13) * 0.035); p.Yaw += F(Sin(s * 13) * 0.06); Mouth(ref p, 0.16, 1, 0.45, 0.8); p.Blush = 0.4f; break;
                case "blep": Mouth(ref p, 0.10, 0.8, 0.22, 1); p.Eye = 1.05f; p.LookY = -0.2f; break;
                case "chew": { double c = Sin(s * 11); Mouth(ref p, 0.075 + 0.02 * c, 0.4, 0.10 + 0.08 * Up(c)); p.MouthX = F(0.02 * c); p.Squash *= F(1 + 0.008 * c); p.Lower = 0.25f; break; }
                case "doze": p.Lid = F(0.55 + 0.35 * arc); p.Pitch += F(0.14 * arc); p.Roll += F(0.06 * Sin(s * 1.5)); Mouth(ref p, 0.07, 0.1, 0.10); Rise(3, 0xBFD4FF, 2, 0.45, 0.13, 0.55, 0.2); break;
                case "roll": p.Roll += F(Whirl(u)); p.Y += F(arc * 0.16); Eyes(ref p, 1); Mouth(ref p, 0.15, 1, 0.5); break;
                case "spinhop": p.Yaw += F(Whirl(u)); p.Y += F(arc * 0.24); p.Tail += F(Sin(s * 14)); Mouth(ref p, 0.16, 1, 0.5, 0.8); break;
                case "bighop":
                    p.Y += F(Up(Sin((u * 1.3 - 0.15) * Math.PI)) * 0.55); p.Squash *= F(u < 0.18 ? 0.86 : u > 0.88 ? 0.90 : 1.07);
                    Hands(ref p, -0.92, 0.25 * arc, 0.2, 0.92, 0.25 * arc, 0.2); Mouth(ref p, 0.14, 1, 0.5); break;
                case "flame":
                    p.Pitch -= 0.06f; Brows(ref p, 0.35, 0.35, 0, 0.8); Mouth(ref p, 0.10, 0.1, u < 0.25 ? 0.15 : 0.85); p.Wing = F(0.5 * arc);
                    if (u is > 0.25 and < 0.85)
                        for (int i = 0; i < 12; i++)
                        {
                            double k = (s * 1.9 + i / 12.0) % 1, side = Sin(i * 2.4) * 0.20 * k;
                            Add(5, i % 3 == 0 ? 0xFFE27Au : i % 3 == 1 ? 0xFF9F0Au : 0xFF453Au, 0.06 + side * 0.4 + k * 0.92, -0.20 - k * 0.22 + side, 1.0, 0.13 + 0.26 * k, Math.PI * 0.72, (1 - k) * Math.Min(1, k * 6));
                        }
                    break;
                case "fly":
                    p.Y += F(arc * 0.34 + 0.03 * Sin(s * 6)); p.X += F(Sin(u * Math.PI * 2) * 0.20); p.Roll -= F(Math.Cos(u * Math.PI * 2) * 0.10 * arc);
                    p.Wing = F(Sin(s * (Skin == "bee" ? 46 : 17)) * 0.9); Hands(ref p, -0.94, 0.05 + 0.22 * Sin(s * 17), 0.05, 0.94, 0.05 + 0.22 * Sin(s * 17), 0.05);
                    p.FootL -= 0.04f; p.FootR -= 0.04f; Mouth(ref p, 0.14, 1, 0.3); break;
                case "buzz": p.Wing = F(Sin(s * 50) * 0.7); p.X += F(Sin(s * 38) * 0.012); p.Roll += F(Sin(s * 5) * 0.10); Eyes(ref p, 1); break;
                case "roar":
                    p.Pitch -= F(0.18 * arc); Hands(ref p, -0.80, 0.42, 0.45, 0.80, 0.42, 0.45); Brows(ref p, 0.6, 0.6, -0.2); Mouth(ref p, 0.17, -0.2, arc, 0.6, 1); p.X += F(Sin(s * 40) * 0.012 * arc); break;
                case "stomp": p.FootL += F(Up(Sin(s * 9)) * 0.18); p.FootR += F(Up(-Sin(s * 9)) * 0.18); p.Roll += F(Sin(s * 9) * 0.08); Brows(ref p, 0.4, 0.4, 0); break;
                case "arms":
                    Hands(ref p, -0.92 + 0.06 * Sin(s * 5), 0.10 + 0.34 * Sin(s * 5), 0.3, 0.92 + 0.06 * Sin(s * 5 + 2), 0.10 + 0.34 * Sin(s * 5 + 2), 0.3);
                    p.FootL += F(0.10 * Up(Sin(s * 5))); p.FootR += F(0.10 * Up(Sin(s * 5 + 2))); p.EarL += F(0.2 * Sin(s * 5)); p.EarR -= F(0.2 * Sin(s * 5)); Mouth(ref p, 0.14, 1, 0.2); break;
                case "bubble": Mouth(ref p, 0.05, 0, 0.35); Rise(11, 0x9BE2FF, 4, 0.6, 0.15, 0.1, 0.5, 0.0); p.LookY = 0.5f; break;
                case "jelly": p.Squash *= F(1 + Sin(s * 15) * 0.13 * (1 - u)); Eyes(ref p, 1); Mouth(ref p, 0.13, 1, 0.3); break;
                case "waddle": p.Roll += F(Sin(s * 8) * 0.17); p.FootL += F(Up(Sin(s * 8)) * 0.10); p.FootR += F(Up(-Sin(s * 8)) * 0.10); p.X += F(Sin(u * Math.PI * 2) * 0.16); p.Yaw += F(Math.Cos(u * Math.PI * 2) * 0.35 * arc); break;
                case "peck": p.Pitch += F(0.32 * Up(Sin(s * 10))); p.LookY = -0.8f; break;
                case "owlturn": p.Yaw += F(Ease(Math.Min(1, Math.Min(u, 1 - u) * 3.2)) * 2.7); p.Eye = 1.08f; break;
                case "slowblink": p.OpenL *= F(1 - arc * 0.95); p.OpenR *= F(1 - arc * 0.95); p.Roll += F(0.08 * arc); break;
                case "croak": Mouth(ref p, 0.13, 0.6, 0.55 * Up(Sin(s * 11))); p.Squash *= F(1 + 0.05 * Sin(s * 11)); p.Pitch -= 0.08f; break;
                case "scan": p.Yaw += F(Sin(u * Math.PI * 2) * 0.75); p.LookX = F(Sin(s * 9)); p.Glow = F(0.5 + 0.5 * Sin(s * 9)); p.Lid = 0.25f; Mouth(ref p, 0.10, 0); break;
                case "glitch": p.X += F(Sin(s * 61) * 0.03); p.Yaw += F(Sin(s * 47) * 0.05); p.Glow = F(Up(Sin(s * 33))); Eyes(ref p, Sin(s * 25) > 0 ? 7 : 0); break;
                case "boo": p.Alpha = F(1 - 0.75 * Up(Sin(u * Math.PI * 2))); p.Eye = F(1 + 0.18 * Up(-Sin(u * Math.PI * 2))); Hands(ref p, -0.72, 0.35, 0.55, 0.72, 0.35, 0.55); Mouth(ref p, 0.10, 0, 0.7 * arc); break;
                case "sparkle": Orbit(1, 0xFFE27A, 5, 1.6, 0.13); p.Roll += F(Sin(s * 4) * 0.06); Eyes(ref p, 1); p.Blush = 0.6f; Mouth(ref p, 0.15, 1); break;
            }
        }

        /// <summary>
        /// Счёт ударов. Идёт по темпу трека и каждый раз чуть подтягивается к настоящему удару, поэтому прыжок попадает в бочку,
        /// а не проплывает мимо.
        /// </summary>
        void CountBeats(double dt)
        {
            _beat += dt * (Bpm > 50 ? Bpm : 110) / 60.0;
            if (SinceBeat < 0.08) _beat += (Math.Round(_beat - SinceBeat * Bpm / 60.0) - (_beat - SinceBeat * Bpm / 60.0)) * 0.22;
        }

        /// <summary>Что слышно в музыке: момент песни, её вид, сила, удар, сколько длится момент и поют ли сейчас.</summary>
        public int Section = 1, Style = 1;
        public double Energy = 0.5, Punch, Held;
        public bool Sing;
        int _move = -1, _part = -1;
        bool _half;

        /// <summary>
        /// Танец: движение выбирает и рисует ядро (native/src/dance.rs) — по виду музыки и моменту песни.
        /// Здесь — плавная смена движений, ноты и конфетти на припеве.
        /// </summary>
        void Dance(ref Rust.Pose p)
        {
            // быстрые песни танцуют вполовину: за каждым ударом на 170 BPM никто не успевает
            bool half = _half ? Bpm > 148 : Bpm > 160;
            var s = new Rust.Step
            {
                Beat = F((_beat < 0 ? 0 : _beat) * (half ? 0.5 : 1)), Energy = F(Energy), Punch = F(Punch), Level = F(Math.Clamp(Level, 0, 1)), Held = F(Held),
                Section = Section, Style = Style, Seed = _danceSeed, Skin = p.Skin, Sing = Sing ? 1 : 0,
            };
            int id = Rust.Dance(s, ref p);
            if (id != _move || Section != _part || half != _half)
            {
                if (_any && _move >= 0 && _blend >= 1) { _from = _shown; _blend = 0; }
                if (Section == 3 && _part is >= 0 and < 3 && Style != 0) { Burst(2, 5, U(Accent)); Burst(4, 9); }
                (_move, _part, _half) = (id, Section, half);
            }
            if (Section != 2) Rise(2, U(Accent), Section == 3 ? 4 : 2, Section == 3 ? 0.7 : 0.4, 0.15, 0, 0.95);
        }

        /// <summary>Новая песня — новый порядок движений.</summary>
        public void NewSong(string key) => _danceSeed = (uint)(key ?? "").Aggregate(17, (a, c) => a * 31 + c) | 1;
    }
}
