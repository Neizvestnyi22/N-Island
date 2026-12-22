using System.Linq;

namespace NIsland.Core
{
    /// <summary>Стилевой пресет острова.</summary>
    /// <param name="Bg1">Цвет фона сверху-слева.</param>
    /// <param name="Bg2">Цвет фона снизу-справа.</param>
    /// <param name="Tint">Затемнение стекла, %.</param>
    /// <param name="Glass">Матовое стекло в раскрытой чёлке.</param>
    /// <param name="GlassCollapsed">Стекло и в свёрнутой чёлке.</param>
    /// <param name="Rim">Яркость светлого ободка 0..1.</param>
    /// <param name="Sheen">Блик сверху 0..1.</param>
    /// <param name="Scene">Живой фон (см. Scenery): «рисунок|цвета», «wall» — обои рабочего стола, null — ровный цвет.</param>
    public record StylePreset(string Key, string Name, string Bg1, string Bg2, int Tint, bool Glass, bool GlassCollapsed,
                              double Rim, string RimColor, double Sheen, string Accent, string Style, string Scene = null);

    public static class Presets
    {
        public static readonly StylePreset[] All =
        {
            new("liquid",   "Жидкое стекло",  "#0B0B12", "#1C1C2A", 20, true,  true,  0.78, "#FFFFFF", 0.16, "#64D2FF", "floating", "glass|#07090D,#3FB9C9,#FF8A5C,#F4FAFF"),
            new("frosted",  "Матовое стекло", "#000000", "#101014", 38, true,  false, 0.24, "#FFFFFF", 0.08, "#0A84FF", "classic"),
            new("smoke",    "Дымка",          "#2A2A30", "#141418", 48, true,  true,  0.32, "#FFFFFF", 0.10, "#BF5AF2", "floating"),
            new("ice",      "Лёд",            "#22313F", "#0E1820", 24, true,  true,  0.70, "#DDF4FF", 0.20, "#64D2FF", "floating", "glass|#0B1A26,#5FC8F0,#9FB6FF,#FFFFFF"),
            new("iphone",   "iPhone",         "#000000", "#000000", 30, false, false, 0.00, "#FFFFFF", 0.00, "#0A84FF", "classic"),
            new("aurora",   "Аврора",         "#3B1C8C", "#0A4AA8", 45, false,  false, 0.38, "#C9B8FF", 0.12, "#BF5AF2", "floating", "aurora|#090A2E,#2B1E8F,#1FA6B8,#8CF5D2"),
            new("sunset",   "Закат",          "#9C1F4A", "#B8560A", 45, false,  false, 0.38, "#FFD3B0", 0.12, "#FFD60A", "floating", "dunes|#2A0820,#A01E4A,#FF7A2E,#FFD58A"),
            new("ocean",    "Океан",          "#003B5C", "#00616E", 45, false,  false, 0.34, "#9BE7FF", 0.12, "#64D2FF", "floating", "silk|#021018,#07506E,#2FB4D8,#D6F6FF"),
            new("mint",     "Мята",           "#00594F", "#0E5A2A", 45, false,  false, 0.34, "#B6FFE4", 0.12, "#30D158", "floating", "folds|#02201C,#0A6A55,#3FD9A4,#D9FFEF"),
            new("rose",     "Розовое золото", "#6E3640", "#8A5560", 45, false,  false, 0.42, "#FFD9DE", 0.14, "#FFB3C1", "floating", "folds|#2B1016,#8A3F50,#E89AA6,#FFE9EA"),
            new("neon",     "Неон",           "#000000", "#08000A", 30, false, false, 0.95, "#FF2D95", 0.00, "#FF2D95", "floating"),
            new("matrix",   "Матрица",        "#000000", "#001A06", 30, false, false, 0.75, "#30D158", 0.00, "#30D158", "classic"),
            new("graphite", "Графит",         "#1C1C1E", "#2C2C2E", 30, false, false, 0.16, "#FFFFFF", 0.06, "#8E8E93", "classic"),
            new("midnight", "Полночь",        "#0B1026", "#1B2A6B", 30, false, false, 0.26, "#8FA8FF", 0.08, "#5E5CE6", "floating", "orbs|#04061A,#1B2A7A,#4F7CFF,#CFE0FF"),
            // прозрачная линза: почти без затемнения, у краёв фон изгибается и расходится в радугу
            new("lens",     "Линза",          "#0A0A0C", "#121216", 14, true,  true,  0.30, "#FFFFFF", 0.00, "#0A91FF", "floating"),
            new("lavender", "Лаванда",        "#2A2540", "#3A3358", 46, false,  false,  0.26, "#DCD2FF", 0.00, "#B9A7F5", "floating", "dunes|#120E26,#4A3A8C,#A48CF0,#F1E6FF"),
            new("obsidian", "Обсидиан",       "#09090B", "#151519", 30, false, false, 0.14, "#FFFFFF", 0.00, "#E5E5EA", "floating"),
            new("slate",    "Сланец",         "#1E2429", "#2B343B", 30, false, false, 0.14, "#DCE6EC", 0.00, "#9FB4C0", "classic"),
            new("ink",      "Чернила",        "#0B1420", "#132338", 30, false, false, 0.16, "#BFD9F5", 0.00, "#6FA8E8", "floating", "silk|#040A12,#123250,#4C8CC8,#DCEFFF"),
            new("pine",     "Хвоя",           "#0C1712", "#17291F", 30, false, false, 0.16, "#CBE8D8", 0.00, "#7FC8A0", "classic", "dunes|#04100A,#1B4A32,#6FBF8C,#E4F7E6"),
            new("espresso", "Эспрессо",       "#1A1310", "#2B1F18", 30, false, false, 0.16, "#E8D5C0", 0.00, "#E0A96D", "floating", "folds|#120A06,#4A2E1C,#C08A55,#FFE9CC"),
            new("terra",    "Терракота",      "#371B14", "#55291B", 30, false, false, 0.18, "#FFD9C7", 0.00, "#F0A080", "floating", "dunes|#200C08,#7A3420,#E8875A,#FFE2C8"),
            new("cherry",   "Вишня",          "#1D0A10", "#38121F", 30, false, false, 0.18, "#FFC9D6", 0.00, "#F0708A", "classic", "orbs|#14040A,#6A1230,#E8486E,#FFD3DC"),
            // живые сцены: объёмные складки света
            new("ember",    "Янтарь",         "#1E0703", "#3A0E05", 30, false, false, 0.42, "#FFE0B8", 0.06, "#FF9F0A", "floating", "folds|#260603,#A81E08,#FF7A12,#FFE1A0"),
            new("dusk",     "Сумерки",        "#0D0420", "#200A46", 30, false, false, 0.40, "#E6CCFF", 0.06, "#C77DFF", "floating", "folds|#0C041E,#4A1496,#B03CD8,#FFC2F0"),
            new("lagoon",   "Лагуна",         "#021524", "#033B4A", 30, false, false, 0.40, "#C8FFF4", 0.06, "#40D8C0", "floating", "orbs|#03102E,#1440B8,#17A890,#C9FFF0"),
            new("silk",     "Шёлк",           "#06090C", "#141C22", 30, false, false, 0.36, "#FFFFFF", 0.05, "#8FD0E8", "floating", "silk|#040608,#24404C,#7FB4C4,#F4FEFF"),
            new("prism",    "Призма",         "#100818", "#1A1030", 30, false, false, 0.44, "#FFFFFF", 0.06, "#FF6FB5", "floating", "folds|#10104A,#7A2AD0,#FF4F8B,#FFD36B,#E8FFF6"),
            new("polar",    "Полярная ночь",  "#02060E", "#07182A", 30, false, false, 0.34, "#CFFFE8", 0.04, "#5BE3A8", "floating", "aurora|#01040C,#0A2E4A,#1FA878,#C8FFD8"),
            new("wall",     "Мои обои",       "#0A0A0C", "#141416", 30, false, false, 0.38, "#FFFFFF", 0.06, "#0A91FF", "floating", "wall"),
            // чистый чёрный: на OLED-экранах пиксели выключены — экономит заряд и сливается с вырезом камеры
            new("amoled",   "AMOLED",         "#000000", "#000000", 0,  false, false, 0.10, "#3A3A3C", 0.00, "#FFFFFF", "classic"),
        };

        /// <summary>«Свой стиль» — собирается из настроек кастомизации.</summary>
        public static StylePreset Custom
        {
            get
            {
                var s = Store.Settings;
                return new("custom", "Свой стиль", s.CustomBg1, s.CustomBg2, s.GlassTint, s.Glass, s.CustomGlassCollapsed,
                    s.CustomRim / 100.0, s.CustomRimColor, s.CustomSheen / 100.0, s.Accent, s.Style, Scenery.Of(s.CustomScene, s.CustomBg1, s.CustomBg2, s.Accent));
            }
        }

        public static StylePreset Get(string key) => key == "custom" ? Custom : All.FirstOrDefault(p => p.Key == key) ?? All[0];

        public static StylePreset Current => Get(Store.Settings.Preset);

        public static void Apply(StylePreset p)
        {
            var s = Store.Settings;
            s.Glass = p.Glass;
            s.GlassTint = p.Tint;
            s.Accent = p.Accent;
            s.Style = p.Style;
            if (p.Key == "amoled") s.WindowTheme = "amoled";   // окна настроек — тоже чисто чёрные
            if (p.Key == "lens") { s.LiquidGlass = true; s.LiquidRefract = 90; s.LensDispersion = 70; s.LensDepth = 22; s.LensLight = 55; s.BlurRadius = 10; }
            else if (s.Preset == "lens") { s.LiquidRefract = 60; s.LensDispersion = 40; s.LensDepth = 18; s.LensLight = 35; s.BlurRadius = 22; }
            s.Preset = p.Key; // последним — остров перерисуется один раз со всеми полями
        }
    }

    /// <summary>Режимы работы острова.</summary>
    public record IslandMode(string Key, string Name, string Glyph, string Desc);

    public static class Modes
    {
        public static readonly IslandMode[] All =
        {
            new("normal",  "Обычный",        "", "Всё включено"),
            new("dnd",     "Не беспокоить",  "", "Без уведомлений и всплывашек, звонки — показываются"),
            new("focus",   "Фокус",          "", "Не беспокоить + таймер помодоро в чёлке"),
            new("minimal", "Минимум",        "", "Крошечная чёлка без часов"),
            new("night",   "Ночь",           "", "Приглушённая чёлка, без звуков"),
            new("game",    "Игра",           "", "Чёлка спрятана, только важное"),
            new("present", "Презентация",    "", "Полностью невидима, ничего не всплывает"),
        };

        static Settings S => Store.Settings;

        /// <summary>Не показывать обычные уведомления и мелкие всплывашки.</summary>
        public static bool Dnd => S.Mode is "dnd" or "focus" or "game" or "present";
        public static bool Silent => Dnd || S.Mode == "night" || !S.Sounds;
        /// <summary>Чёлка свёрнута до тонкой полоски.</summary>
        public static bool Hidden => S.Hidden || S.Mode is "game" or "present";
        public static IslandMode Current => All.FirstOrDefault(m => m.Key == S.Mode) ?? All[0];
    }
}
