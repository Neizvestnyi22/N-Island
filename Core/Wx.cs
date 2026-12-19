using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace NIsland.Core
{
    /// <summary>Погода в выбранных единицах: °C/°F, м/с · км/ч · mph, мм рт. ст. · гПа.</summary>
    public static class Wx
    {
        static Settings S => Store.Settings;
        public static string T(double c) => Math.Round(S.TempUnit == "f" ? c * 9 / 5 + 32 : c).ToString("0", CultureInfo.InvariantCulture) + "°";
        public static double WindNum(double ms) => Math.Round(S.WindUnit switch { "kmh" => ms * 3.6, "mph" => ms * 2.23694, _ => ms });
        public static string WindName => I18n.T(S.WindUnit switch { "kmh" => "км/ч", "mph" => "mph", _ => "м/с" });
        public static string Wind(double ms) => WindNum(ms) + " " + WindName;
        public static string Pressure(double mmHg) => S.PressureUnit == "hpa" ? Math.Round(mmHg / 0.750062) + " " + I18n.T("гПа") : Math.Round(mmHg) + " " + I18n.T("мм");

        static readonly string[] Dirs = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };
        public static string Dir(double deg) => I18n.T(Dirs[(int)Math.Round(((deg % 360) + 360) % 360 / 45) % 8]);

        /// <summary>Цвет температуры — шкала от синего мороза до красной жары (как на метеокартах).</summary>
        public static Color TempColor(double c)
        {
            (double At, byte R, byte G, byte B)[] k = { (-20, 0x7A, 0x8C, 0xF0), (-5, 0x6B, 0xB7, 0xF2), (5, 0x6F, 0xCF, 0xC4), (15, 0x9B, 0xD0, 0x7A), (24, 0xF0, 0xC4, 0x5A), (32, 0xEE, 0x85, 0x4A), (40, 0xE0, 0x50, 0x50) };
            if (c <= k[0].At) return Color.FromRgb(k[0].R, k[0].G, k[0].B);
            for (int i = 1; i < k.Length; i++)
                if (c <= k[i].At)
                {
                    double t = (c - k[i - 1].At) / (k[i].At - k[i - 1].At);
                    byte L(byte a, byte b) => (byte)(a + (b - a) * t);
                    return Color.FromRgb(L(k[i - 1].R, k[i].R), L(k[i - 1].G, k[i].G), L(k[i - 1].B, k[i].B));
                }
            return Color.FromRgb(k[^1].R, k[^1].G, k[^1].B);
        }

        // ------------------------------------------------------------------
        //  Значки погоды: рисуем сами одной толщиной линии, без эмодзи и картинок
        // ------------------------------------------------------------------

        static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        static readonly Brush White = B(0xF2, 0xF2, 0xF4), Sun = B(0xF6, 0xC1, 0x4E), Rain = B(0x6B, 0xB2, 0xF2), Moon = B(0xD5, 0xDB, 0xF0), Grey = B(0x9A, 0x9C, 0xA4);
        static readonly Geometry CloudG = Parse("M6.6,18 A4.1,4.1 0 0 1 6.9,9.8 A5.6,5.6 0 0 1 17.6,10.9 A3.6,3.6 0 0 1 17.6,18 Z");
        static readonly Geometry SmallCloud = Parse("M8.6,19 A3.5,3.5 0 0 1 8.9,12 A4.7,4.7 0 0 1 17.9,13 A3,3 0 0 1 17.9,19 Z");
        static readonly Geometry MoonG = Parse("M19,14.6 A8,8 0 1 1 10.4,4.6 A6.4,6.4 0 0 0 19,14.6 Z");
        static readonly Geometry BoltG = Parse("M12.6,14.6 L9.8,18.6 L12.4,18.6 L11.2,22.4 L15,17.2 L12.3,17.2 L13.6,14.6 Z");
        static Geometry Parse(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }

        static Pen P(Brush b, double w = 1.5) { var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }
        static readonly Pen CloudP = P(White), SunP = P(Sun), RainP = P(Rain), MoonP = P(Moon), FogP = P(Grey), SnowP = P(White, 2.2);

        /// <summary>Нарисовать значок погоды в квадрате size×size.</summary>
        public static void Draw(DrawingContext dc, Point at, double size, int code, bool day = true)
        {
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.PushTransform(new ScaleTransform(size / 24, size / 24));
            void Line(Pen p, double x1, double y1, double x2, double y2) => dc.DrawLine(p, new Point(x1, y1), new Point(x2, y2));
            void SunAt(double x, double y, double r, int from = 0, int to = 8)
            {
                dc.DrawEllipse(null, SunP, new Point(x, y), r, r);
                for (int i = from; i < to; i++)
                {
                    double a = i * Math.PI / 4, c = Math.Cos(a), s = Math.Sin(a);
                    Line(SunP, x + c * (r + 2.2), y + s * (r + 2.2), x + c * (r + 4), y + s * (r + 4));
                }
            }
            void Cloud(double dy) { dc.PushTransform(new TranslateTransform(0, dy)); dc.DrawGeometry(null, CloudP, CloudG); dc.Pop(); }
            switch (code)
            {
                case 0: if (day) SunAt(12, 12, 4.4); else dc.DrawGeometry(null, MoonP, MoonG); break;
                case 1: case 2:
                    if (day) SunAt(8.4, 8.4, 3.1, 3, 8);
                    else { dc.PushTransform(new TranslateTransform(-1.5, -1)); dc.PushTransform(new ScaleTransform(0.6, 0.6)); dc.DrawGeometry(null, P(Moon, 2.4), MoonG); dc.Pop(); dc.Pop(); }
                    dc.DrawGeometry(null, CloudP, SmallCloud); break;
                case 3: Cloud(-0.6); break;
                case 45: case 48: Cloud(-4); Line(FogP, 5, 17.4, 19, 17.4); Line(FogP, 7.5, 20.6, 16.5, 20.6); break;
                case 51: case 53: case 55: case 56: case 57: Cloud(-3.4); Line(RainP, 9, 18, 8.5, 19.2); Line(RainP, 12.6, 20, 12.1, 21.2); Line(RainP, 16, 18, 15.5, 19.2); break;
                case >= 61 and <= 67: case 80: case 81: case 82:
                    Cloud(-3.4); Line(RainP, 8.6, 17.6, 7.3, 21); Line(RainP, 12.4, 17.6, 11.1, 21); Line(RainP, 16.2, 17.6, 14.9, 21); break;
                case >= 71 and <= 77: case 85: case 86:
                    Cloud(-3.4); foreach (var (x, y) in new[] { (8.2, 18.2), (12, 20.4), (15.8, 18.2) }) Line(SnowP, x, y, x, y + 0.01); break;
                case 95: case 96: case 99: Cloud(-3.4); dc.DrawGeometry(Sun, null, BoltG); break;
                default: dc.DrawEllipse(null, FogP, new Point(12, 12), 5, 5); break;
            }
            dc.Pop(); dc.Pop();
        }
    }

    /// <summary>Значок погоды как элемент интерфейса.</summary>
    public sealed class WxGlyph : FrameworkElement
    {
        int _code = -1; bool _day = true;
        public WxGlyph(double size, int code = -1, bool day = true) { Width = Height = size; _code = code; _day = day; VerticalAlignment = VerticalAlignment.Center; HorizontalAlignment = HorizontalAlignment.Center; }
        public void Set(int code, bool day) { if (code == _code && day == _day) return; _code = code; _day = day; InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc) { if (_code >= 0) Wx.Draw(dc, new Point(), Math.Min(ActualWidth, ActualHeight), _code, _day); }
    }
}
