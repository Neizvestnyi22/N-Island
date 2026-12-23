using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NIsland.Core
{
    /// <summary>
    /// Цвета чата. Тема — это три цвета: фон, текст и главный; остальное смешивается из них,
    /// поэтому любая тема, в том числе своя, остаётся читаемой. Островок всегда тёмный — у него свой набор.
    /// </summary>
    public sealed class ChatLook
    {
        public sealed record Theme(string Id, string Name, string Back, string Ink, string Main);

        public static readonly Theme[] Themes =
        {
            new("graphite", "Графит", "#161617", "#ECECEE", ""), new("black", "Чёрная", "#000000", "#E6E6E8", ""),
            new("night", "Полночь", "#111620", "#E3E9F3", "#9DB9E8"), new("slate", "Сланец", "#1D2227", "#E6EAEE", "#A9C0CF"),
            new("forest", "Лес", "#121814", "#E4ECE5", "#9CC7A4"), new("coffee", "Кофе", "#1B1613", "#F0E7DE", "#D9B48F"),
            new("plum", "Слива", "#1A151C", "#EFE6F0", "#D0AFD3"), new("brick", "Терракота", "#1D1513", "#F2E6E1", "#E0A48F"),
            new("snow", "Снег", "#FFFFFF", "#1B1B1E", ""), new("paper", "Бумага", "#F6F1E7", "#2C2720", "#7A5432"),
            new("fog", "Туман", "#E9EDF1", "#1C2329", "#335C7D"), new("mint", "Мята", "#EDF3EE", "#1B2620", "#2F6547"),
        };

        /// <summary>Главный цвет: «» — как в теме.</summary>
        public static readonly (string Hex, string Name)[] Mains = { ("", "Как в теме"), ("#7FA8E0", "Синий"), ("#7DB58A", "Зелёный"), ("#D9A65C", "Янтарный"), ("#DB8A78", "Коралловый"), ("#B79AD6", "Сиреневый"), ("#D98BA8", "Розовый") };
        public static readonly (string Id, string Name)[] Backs = { ("none", "Ровный"), ("light", "Мягкий свет"), ("dots", "Точки"), ("lines", "Линейка"), ("picture", "Своя картинка") };
        public static readonly (string Id, string Name)[] Shapes = { ("bubble", "Облачком"), ("card", "Карточками"), ("plain", "Сплошным текстом") };
        public static readonly (string Id, string Name)[] Widths = { ("narrow", "Узкая"), ("normal", "Обычная"), ("wide", "Широкая"), ("full", "Во всё окно") };
        public static readonly (string Id, string Name)[] Fonts = { ("", "Как в приложении"), ("serif", "Книжный"), ("clear", "Разборчивый"), ("mono", "Как в коде") };

        public Brush Back, Side, Card, Line, Soft, Ink, Bubble, Code, Frame, Quote, Mono, Link, Marker, Text, Main, MainInk, Pick, Pill, Good, Bad, Warn, Word, Str, Note, Num;
        public bool Light;
        public Color Paper;

        /// <summary>Чат в островке: полупрозрачный пузырь поверх чёрного, от темы не зависит.</summary>
        public static readonly ChatLook Island = Make(Themes[0], "", true);
        static ChatLook _chat;
        public static ChatLook Chat => _chat ??= Make(Current, Store.Settings.ChatMain);
        /// <summary>Выбрали другую тему, фон, шрифт или ширину.</summary>
        public static event Action Changed;
        public static void Renew() { _chat = null; Changed?.Invoke(); }

        /// <summary>В Windows включено светлое оформление программ.</summary>
        static bool SystemLight { get { try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1; } catch (Exception e) when (e is IOException or System.Security.SecurityException) { return false; } } }

        public static Theme Current
        {
            get
            {
                var id = Store.Settings.ChatTheme;
                if (id == "auto") id = SystemLight ? "snow" : "graphite";
                if (id == "own" && Parse(Store.Settings.ChatOwn) is { } own) return Own(own);
                return Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];
            }
        }

        /// <summary>Своя тема по одному цвету фона: текст берётся тёмный или светлый — какой читается.</summary>
        public static Theme Own(Color c)
        {
            // средняя яркость не даёт контраста ни белому, ни чёрному — такой фон отводится в ближнюю сторону
            for (int i = 0; i < 40 && Math.Max(Contrast(c, Colors.White), Contrast(c, Colors.Black)) < 12.5; i++) c = Mix(c, Lum(c) > 0.18 ? Colors.White : Colors.Black, 0.06);
            bool light = Lum(c) > 0.18;
            return new("own", "Своя", Hex(c), Hex(Mix(light ? Colors.Black : Colors.White, c, 0.06)), "");
        }

        public static ChatLook Make(Theme t, string main, bool island = false)
        {
            Color back = Parse(t.Back)!.Value, ink = Parse(t.Ink)!.Value; bool light = Lum(back) > 0.18;
            Color M(double k) => Mix(back, ink, k);
            Color own = Parse(main) ?? Parse(t.Main) ?? (light ? ink : Colors.White);
            Color Readable(Color c, Color on, double need) { for (int i = 0; i < 40 && Contrast(c, on) < need; i++) c = Mix(c, light ? Colors.Black : Colors.White, 0.07); return c; }
            var code = light ? M(0.045) : Mix(back, Colors.Black, 0.22); var card = M(light ? 0.045 : 0.056);
            Brush Tone(string dark, string day) => F(Readable(Parse(light ? day : dark)!.Value, code, 4.6));
            var link = Readable(Parse(main) ?? Parse(t.Main) ?? Parse(light ? "#1F5FA8" : "#9CC4FF")!.Value, card, 4.8);
            var fill = own; if (Contrast(fill, back) < 2) fill = Readable(fill, back, 2);
            return new ChatLook
            {
                Light = light, Paper = back, Back = F(back), Side = F(M(light ? 0.028 : 0.023)), Card = F(card), Line = F(M(light ? 0.13 : 0.112)), Soft = F(Readable(M(0.69), card, 4.8)), Ink = F(island ? Colors.White : ink),
                Bubble = island ? F(Color.FromArgb(0x26, 255, 255, 255)) : F(Mix(M(0.088), own, Parse(main) != null || t.Main != "" ? 0.10 : 0)), Code = F(code), Frame = F(M(light ? 0.02 : 0.006)), Quote = F(M(0.24)), Mono = F(M(light ? 0.085 : 0.1)),
                Text = F(M(0.91)), Link = F(link), Marker = F(Parse(light ? "#F2DE86" : "#5C5326")!.Value), Main = F(fill), MainInk = F(Contrast(fill, Colors.Black) >= Contrast(fill, Colors.White) ? Colors.Black : Colors.White),
                Pick = F(Mix(back, own, light ? 0.3 : 0.38)), Pill = F(island || !light ? Color.FromArgb(0x24, 255, 255, 255) : Color.FromArgb(0x14, ink.R, ink.G, ink.B)),
                Good = Tone("#7FC796", "#2E7A47"), Bad = Tone("#E08A7A", "#B23B2A"), Warn = Tone("#E0B060", "#8C5F0E"),
                Word = Tone("#C7A6E8", "#7A3EA8"), Str = Tone("#A8C99A", "#3B7027"), Note = F(Readable(M(0.5), code, 4.6)), Num = Tone("#E0B88A", "#96530F"),
            };
        }

        /// <summary>Рисунок под сообщениями. Своя картинка приглушается цветом темы, чтобы текст читался.</summary>
        public Brush Wall()
        {
            var S = Store.Settings; var ink = ((SolidColorBrush)Ink).Color;
            Brush Tile(Drawing d, double w, double h) { var b = new DrawingBrush(d) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, w, h), ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) }; b.Freeze(); return b; }
            Brush faint(double a) => F(Color.FromArgb((byte)(255 * a), ink.R, ink.G, ink.B));
            switch (S.ChatBack)
            {
                case "light":
                    var own = ((SolidColorBrush)Main).Color; Color A(double a) => Color.FromArgb((byte)(255 * a), own.R, own.G, own.B);
                    var glow = new RadialGradientBrush { Center = new Point(0.5, 0), GradientOrigin = new Point(0.5, 0), RadiusX = 0.9, RadiusY = 0.8 };
                    // много ступеней: на тёмном фоне у двухцветного перехода видны кольца
                    for (int i = 0; i <= 12; i++) { double k = 1 - i / 12.0; glow.GradientStops.Add(new GradientStop(A((Light ? 0.13 : 0.10) * k * k), i / 12.0)); }
                    glow.Freeze(); return glow;
                case "dots": return Tile(new GeometryDrawing(faint(Light ? 0.13 : 0.10), null, new EllipseGeometry(new Point(11, 11), 0.9, 0.9)), 22, 22);
                case "lines": return Tile(new GeometryDrawing(faint(Light ? 0.10 : 0.07), null, new RectangleGeometry(new Rect(0, 27, 28, 1))), 28, 28);
                case "picture" when Picture() is { } img:
                    var g = new DrawingGroup(); g.Children.Add(new ImageDrawing(img, new Rect(0, 0, img.PixelWidth, img.PixelHeight)));
                    g.Children.Add(new GeometryDrawing(F(Color.FromArgb((byte)(255 * Veil), Paper.R, Paper.G, Paper.B)), null, new RectangleGeometry(new Rect(0, 0, img.PixelWidth, img.PixelHeight))));
                    var b = new DrawingBrush(g) { Stretch = Stretch.UniformToFill }; b.Freeze(); return b;
                default: return null;
            }
        }

        /// <summary>Насколько картинка закрыта цветом темы. Ниже 0,6 текст поверх пёстрого снимка теряется.</summary>
        public static double Veil => Math.Clamp(Store.Settings.ChatVeil, 60, 95) / 100.0;

        static (string Path, DateTime At, BitmapSource Img) _pic;
        static BitmapSource Picture()
        {
            var path = Store.Settings.ChatPicture;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var at = File.GetLastWriteTimeUtc(path);
                if (_pic.Path == path && _pic.At == at) return _pic.Img;
                var img = new BitmapImage(); using var f = File.OpenRead(path);
                img.BeginInit(); img.StreamSource = f; img.DecodePixelWidth = 1280; img.CacheOption = BitmapCacheOption.OnLoad; img.EndInit(); img.Freeze();
                _pic = (path, at, img); return img;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException) { return null; }
        }

        public static double Wide => Store.Settings.ChatWidth switch { "narrow" => 620, "wide" => 1040, "full" => double.PositiveInfinity, _ => 780 };
        public static FontFamily Font => Store.Settings.ChatFont switch { "serif" => new("Sitka Text, Cambria, Georgia"), "clear" => new("Verdana, Tahoma"), "mono" => new("Cascadia Mono, Consolas"), _ => null };

        // ------------------------------------------------------------------
        static Brush F(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Color? Parse(string hex) { if (string.IsNullOrEmpty(hex)) return null; try { return (Color)ColorConverter.ConvertFromString(hex); } catch (FormatException) { return null; } }
        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        internal static Color Mix(Color a, Color b, double k) { byte C(byte x, byte y) => (byte)Math.Round(x + (y - x) * k); return Color.FromRgb(C(a.R, b.R), C(a.G, b.G), C(a.B, b.B)); }
        internal static double Lum(Color c) { static double L(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B); }
        internal static double Contrast(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
    }
}
