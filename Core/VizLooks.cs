using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace NIsland.Core
{
    /// <summary>
    /// Виды окна визуализатора: готовые и свои. Вид — это все настройки Viz… одним набором; его можно сохранить под именем,
    /// скопировать текстом и вставить на другом компьютере.
    /// </summary>
    public static class VizLooks
    {
        static Settings S => Store.Settings;

        /// <summary>Что в вид не входит: размеры окна, избранное, замер частот и сами виды.</summary>
        static readonly HashSet<string> Skip = new() { nameof(Settings.VizBounds), nameof(Settings.VizFavorites), nameof(Settings.VizCurve), nameof(Settings.VizLooks), nameof(Settings.VizSaver), nameof(Settings.VizStyle), nameof(Settings.VizPalette) };

        static readonly PropertyInfo[] Props = typeof(Settings).GetProperties()
            .Where(p => p.Name.StartsWith("Viz") && p.CanWrite && !Skip.Contains(p.Name) && (p.PropertyType == typeof(int) || p.PropertyType == typeof(bool) || p.PropertyType == typeof(string))).ToArray();

        public static readonly (string Name, Dictionary<string, object> Set)[] Ready =
        {
            ("Проигрыватель", new() { ["VizLayout"] = "cover", ["VizCoverShape"] = "vinyl", ["VizCoverBack"] = 45, ["VizDim"] = 70, ["VizWinStyle"] = "silk", ["VizWinPalette"] = "art", ["VizLyrics"] = false }),
            ("Караоке", new() { ["VizLayout"] = "lyrics", ["VizLyrics"] = true, ["VizLyricSize"] = 120, ["VizDim"] = 60, ["VizWinStyle"] = "aurora", ["VizCoverBack"] = 0 }),
            ("Обложка и текст", new() { ["VizLayout"] = "split", ["VizCoverShape"] = "round", ["VizLyrics"] = true, ["VizCoverBack"] = 60, ["VizDim"] = 65, ["VizWinStyle"] = "nebula", ["VizWinPalette"] = "art" }),
            ("Только рисунок", new() { ["VizLayout"] = "scene", ["VizLyrics"] = false, ["VizTrack"] = false, ["VizClock"] = false, ["VizCover"] = false, ["VizHideSec"] = 1, ["VizCoverBack"] = 0 }),
            ("Часы на столе", new() { ["VizLayout"] = "scene", ["VizClock"] = true, ["VizClockPos"] = "center", ["VizClockSize"] = 260, ["VizLyrics"] = false, ["VizCover"] = false, ["VizWinStyle"] = "stars", ["VizTrack"] = true }),
            ("Дискотека", new() { ["VizLayout"] = "scene", ["VizWinStyle"] = "laser", ["VizWinPalette"] = "neon", ["VizBeatFx"] = 180, ["VizBeatFlash"] = true, ["VizGlow"] = 60, ["VizAuto"] = true, ["VizAutoSec"] = 20, ["VizAutoRandom"] = true }),
        };

        static Dictionary<string, Dictionary<string, JsonElement>> All()
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(S.VizLooks) ?? new(); }
            catch { return new(); }
        }

        public static IEnumerable<string> Names => All().Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase);

        static Dictionary<string, JsonElement> Take() => Props.ToDictionary(p => p.Name, p => JsonSerializer.SerializeToElement(p.GetValue(S)));

        public static void Save(string name)
        {
            var all = All();
            all[name] = Take();
            S.VizLooks = JsonSerializer.Serialize(all);
        }

        public static void Delete(string name)
        {
            var all = All();
            if (all.Remove(name)) S.VizLooks = JsonSerializer.Serialize(all);
        }

        public static void Use(string name) { if (All().TryGetValue(name, out var look)) Apply(look); }

        public static void Use(Dictionary<string, object> look) => Apply(look.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(x.Value)));

        /// <summary>Берём только знакомые настройки и только нужного типа: чужой текст ничего другого поменять не может.</summary>
        static int Apply(Dictionary<string, JsonElement> look)
        {
            int n = 0;
            foreach (var p in Props)
            {
                if (!look.TryGetValue(p.Name, out var v)) continue;
                object value = p.PropertyType == typeof(int) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? Math.Clamp(i, -1000, 5000)
                    : p.PropertyType == typeof(bool) && v.ValueKind is JsonValueKind.True or JsonValueKind.False && p.PropertyType == typeof(bool) ? v.GetBoolean()
                    : p.PropertyType == typeof(string) && v.ValueKind == JsonValueKind.String && v.GetString().Length < 600 ? v.GetString() : null;
                if (value == null) continue;
                p.SetValue(S, value);
                n++;
            }
            return n;
        }

        public static string Export() => JsonSerializer.Serialize(Take());

        /// <summary>Вставить вид из текста. Ноль — это не вид.</summary>
        public static int Import(string text)
        {
            try { return Apply(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text ?? "") ?? new()); }
            catch (JsonException) { return 0; }
        }
    }
}
