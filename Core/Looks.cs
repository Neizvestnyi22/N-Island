using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace NIsland.Core
{
    /// <summary>Тема окон: фон, боковая панель, карточки.</summary>
    public record WinTheme(string Key, string Name, string Bg, string Side, string Scene = null);

    /// <summary>Общий вид: тема окон, шрифт, форма кнопок, плотность.</summary>
    public static class Looks
    {
        static Settings S => Store.Settings;

        public static readonly WinTheme[] Themes =
        {
            new("glass",  "Стекло",      "#101013", "#1F1F23", "wall"),   // под окном — размытые обои рабочего стола
            new("dark",   "Графит",      "#0E0E10", "#1C1C1F"),
            new("amoled", "AMOLED",      "#000000", "#141416"),
            new("ink",    "Чернила",     "#0B1119", "#172029", "silk|#040A12,#123250,#4C8CC8,#DCEFFF"),
            new("pine",   "Хвоя",        "#0A110D", "#18211C", "dunes|#04100A,#1B4A32,#6FBF8C,#E4F7E6"),
            new("coffee", "Кофе",        "#14100D", "#231D19", "folds|#120A06,#4A2E1C,#C08A55,#FFE9CC"),
            new("plum",   "Слива",       "#120E17", "#211A26", "folds|#0C041E,#4A1496,#B03CD8,#FFC2F0"),
            new("ember",  "Янтарь",      "#150D09", "#261811", "folds|#260603,#A81E08,#FF7A12,#FFE1A0"),
            new("lagoon", "Лагуна",      "#091216", "#14222A", "orbs|#03102E,#1440B8,#17A890,#C9FFF0"),
            new("polar",  "Сияние",      "#081011", "#142021", "aurora|#01040C,#0A2E4A,#1FA878,#C8FFD8"),
            new("rose",   "Роза",        "#150F11", "#251B1E", "folds|#2B1016,#8A3F50,#E89AA6,#FFE9EA"),
            new("night",  "Полночь",     "#0A0C16", "#161A2A", "orbs|#04061A,#1B2A7A,#4F7CFF,#CFE0FF"),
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
            _ => h <= 46 ? h / 2 : 17,   // высокие плитки капсулой не делаем
        };
    }

    /// <summary>Скругление по высоте: капсула остаётся капсулой при любом размере (при «999» WPF рисует сплюснутый эллипс).</summary>
    public sealed class ShapeRadius : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => new CornerRadius(v is double h && h > 0 ? Looks.ButtonRadius(h) : 9);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }
}
