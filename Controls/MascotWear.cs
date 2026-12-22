using System;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>Наряд персонажа, кроме шапки: узор шёрстки и его цвет, очки, украшение на шее.</summary>
    public sealed class Outfit
    {
        public string Pattern = "none", PatternColor = "auto", Glasses = "none", Neck = "none", Coat = "soft";

        public static Outfit Of(Settings s) => new() { Pattern = s.MascotPattern, PatternColor = s.MascotPatternColor, Glasses = s.MascotGlasses, Neck = s.MascotNeck, Coat = s.MascotCoat };

        /// <summary>Второй цвет для узора: выбранный или подходящий к самому узору.</summary>
        public Color Second(Color tint, Color accent)
        {
            if (PatternColor is { Length: > 0 } c && c != "auto") return c == "accent" ? accent : ColorUtil.Parse(c, accent);
            static Color To(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
            return Pattern switch
            {
                "stars" => Color.FromRgb(0xFF, 0xE0, 0x66), "hearts" => Color.FromRgb(0xFF, 0x4D, 0x7E), "belly" => To(tint, Colors.White, 0.78), "galaxy" => Color.FromRgb(0x8A, 0x4D, 0xFF),
                // переход в соседний оттенок: каналы по кругу
                "gradient" => To(Color.FromRgb(tint.B, tint.R, tint.G), Colors.White, 0.15),
                _ => To(tint, Color.FromRgb(0x20, 0x14, 0x28), 0.55),
            };
        }
    }

    public partial class Mascot
    {
        public static readonly (string Key, string Name)[] Glasses =
        {
            ("none", "Без очков"), ("glasses", "Очки"), ("shades", "Тёмные очки"), ("heart", "Очки-сердечки"), ("3d", "Очки для 3D"), ("monocle", "Монокль"),
        };

        public static readonly (string Key, string Name)[] Necks =
        {
            ("none", "Без украшений"), ("bowtie", "Бабочка"), ("medal", "Медаль"), ("bell", "Ошейник с бубенчиком"), ("cape", "Плащ героя"),
        };

        public static readonly (string Key, string Name)[] Patterns =
        {
            ("none", "Без узора"), ("spots", "Пятнышки"), ("stripes", "Полоски"), ("stars", "Звёздочки"), ("gradient", "Переход цвета"), ("galaxy", "Космос"), ("rainbow", "Радуга"), ("hearts", "Сердечки"), ("belly", "Светлое пузико"),
        };

        /// <summary>Трюки: ключ настроения, название, сколько секунд.</summary>
        public static readonly (string Key, string Name, double Sec)[] Tricks =
        {
            ("flip", "Сальто", 2.4), ("handstand", "Стойка на лапах", 4), ("juggle", "Жонглирование", 5), ("bubbles", "Мыльные пузыри", 5), ("meditate", "Левитация", 5),
            ("magic", "Фокус", 3.5), ("balloon", "Полёт на шарике", 4.5), ("headbang", "Рок-концерт", 3), ("spin", "Волчок", 1.1),
        };

        public static readonly (string Key, string Name)[] Natures =
        {
            ("auto", "Обычный"), ("playful", "Игривый"), ("calm", "Спокойный"), ("sleepy", "Соня"), ("clever", "Умник"),
        };

        /// <summary>Характер: чем занимается в покое.</summary>
        public string Nature { get; set; } = "auto";
        public Outfit Wear { get => _rig.Wear; set => _rig.Wear = value ?? new Outfit(); }

        string[] IdlePicks(int hour)
        {
            if (hour >= 22 || hour < 7) return new[] { "yawn", "sleepy", "wink", "curious", "bored", "read", "meditate" };
            return Nature switch
            {
                "playful" => new[] { "wink", "wave", "happy", "flip", "juggle", "bubbles", "handstand", "mischief", "balloon", "magic", "excited", "spin" },
                "calm" => new[] { "wink", "wave", "curious", "coffee", "read", "meditate", "relieved", "happy", "shy" },
                "sleepy" => new[] { "yawn", "sleepy", "relieved", "bored", "coffee", "yawn", "wink", "meditate" },
                "clever" => new[] { "read", "search", "think", "work", "curious", "coffee", "proud", "photo" },
                _ => new[] { "wink", "wave", "curious", "happy", "yawn", "bored", "proud", "shy", "sneeze", "confused", "coffee", "read", "mischief", "balloon", "magic", "workout", "relieved", "bubbles", "juggle", "meditate", "flip" },
            };
        }

        static double IdleSeconds(string mood) => mood switch
        {
            "coffee" or "read" or "balloon" or "workout" or "juggle" or "bubbles" or "meditate" or "work" or "search" => 4.2,
            "flip" => 2.4, "handstand" => 3.4, "spin" => 1.1, _ => 1.8,
        };

        // ---- курсор рядом трясут — голова кругом; пронёсся мимо — испугался ----

        double _curX = double.NaN, _curDir, _curRun;
        int _shakes;
        DateTime _shakeAt, _shookAt;

        /// <summary>Курсор у персонажа: где он (в точках экрана) и далеко ли. Зовётся с каждым кадром.</summary>
        void Watch(double x, double far, double dt)
        {
            if (double.IsNaN(_curX) || dt <= 0) { _curX = x; return; }
            double dx = x - _curX;
            _curX = x;
            if (far > 1.6) { _shakes = 0; return; }
            var now = DateTime.Now;
            if (Math.Abs(dx) > 12)
            {
                double dir = Math.Sign(dx);
                if (dir == _curDir) _curRun += Math.Abs(dx);
                else
                {
                    if (_curRun > 70) { _shakes = (now - _shakeAt).TotalSeconds < 0.7 ? _shakes + 1 : 1; _shakeAt = now; }
                    _curDir = dir; _curRun = Math.Abs(dx);
                }
            }
            if ((now - _shookAt).TotalSeconds < 7 || Current is "sleep" or "dizzy") return;
            if (_shakes >= 5) { _shakes = 0; _shookAt = now; Flash("dizzy", 2.2, jump: false); }
            else if (far < 0.5 && Math.Abs(dx) / dt > 5200 && Current == "idle") { _shookAt = now; Flash("surprised", 1.2); }
        }
    }
}
