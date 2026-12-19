using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace NIsland.Core
{
    /// <summary>Тема окон: фон, боковая панель, карточки.</summary>
    public record WinTheme(string Key, string Name, string Bg, string Side);

    /// <summary>Общий вид: тема окон, шрифт, форма кнопок, плотность.</summary>
    public static class Looks
    {
        static Settings S => Store.Settings;

        public static readonly WinTheme[] Themes =
        {
            new("dark",   "Графит",      "#151517", "#202023"),
            new("amoled", "AMOLED",      "#000000", "#0E0E10"),
            new("ink",    "Чернила",     "#0D131B", "#172029"),
            new("pine",   "Хвоя",        "#0E1411", "#18211C"),
            new("coffee", "Кофе",        "#171310", "#231D19"),
            new("plum",   "Слива",       "#151118", "#211A26"),
        };

        public static WinTheme Theme => Themes.FirstOrDefault(t => t.Key == S.WindowTheme) ?? Themes[0];
        public static Color Bg => ColorUtil.Parse(Theme.Bg, Colors.Black);
        public static Color Side => ColorUtil.Parse(Theme.Side, Colors.Black);

        public static readonly (string Key, string Name, string Family)[] Fonts =
        {
            ("system", "Системный", "Segoe UI Variable Text, Segoe UI"), ("tech", "Технический", "Bahnschrift, Segoe UI"),
            ("mono", "Моно", "Cascadia Mono, Consolas"), ("serif", "С засечками", "Cambria, Georgia"),
        };

        public static FontFamily Font => new(Fonts.FirstOrDefault(f => f.Key == S.UiFont).Family ?? Fonts[0].Family);

        /// <summary>Вертикальный отступ строк настроек.</summary>
        public static double RowPad => S.Density == "compact" ? 6 : S.Density == "roomy" ? 13 : 9;

        public static double ButtonRadius(double h) => S.ButtonShape switch
        {
            "sharp" => Math.Min(4, h / 2),
            "round" => Math.Min(9, h / 2),
            _ => Math.Min(17, h / 2),
        };
    }

    /// <summary>Скругление по высоте: капсула остаётся капсулой при любом размере (при «999» WPF рисует сплюснутый эллипс).</summary>
    public sealed class ShapeRadius : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => new CornerRadius(v is double h && h > 0 ? Looks.ButtonRadius(h) : 9);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
}
