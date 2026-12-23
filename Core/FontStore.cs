using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Media;

namespace NIsland.Core
{
    /// <summary>Шрифт из магазина. Id — имя в каталоге Fontsource, Name — имя семейства внутри файла.</summary>
    public sealed record StoreFont(string Id, string Name, string Group, int[] Weights);

    /// <summary>
    /// Магазин шрифтов: свободные семейства (лицензии OFL и UFL) с кириллицей. Качаем только выбранное, готовыми TTF с jsDelivr;
    /// латиница и кириллица лежат отдельными файлами, WPF собирает из них одну строку. Свои TTF и OTF живут рядом.
    /// Ключ в настройках: store:имя, own:папка, win:семейство.
    /// </summary>
    public static class FontStore
    {
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 12 << 20 };
        static string Root => Path.Combine(Store.Dir, "fonts");
        const string Tail = "Segoe UI Variable Text, Segoe UI, Segoe UI Emoji";
        static readonly string[] Subsets = { "latin", "cyrillic", "latin-ext" };

        public static readonly (string Key, string Name)[] Groups =
            { ("clean", "Простые"), ("round", "Мягкие"), ("tech", "Технические"), ("loud", "Заметные"), ("hand", "От руки"), ("serif", "С засечками"), ("mono", "Моно") };

        static StoreFont F(string group, string name, string weights = "4567", string id = null) =>
            new(id ?? name.ToLowerInvariant().Replace(' ', '-'), name, group, weights.Select(c => (c - '0') * 100).ToArray());

        public static readonly StoreFont[] All =
        {
            F("clean", "Inter"), F("clean", "Manrope"), F("clean", "Onest"), F("clean", "Golos Text"), F("clean", "Montserrat"), F("clean", "Roboto"), F("clean", "Open Sans"),
            F("clean", "Geologica"), F("clean", "Commissioner"), F("clean", "Mulish"), F("clean", "Raleway"), F("clean", "Fira Sans"), F("clean", "IBM Plex Sans"), F("clean", "Noto Sans"),
            F("clean", "Source Sans 3"), F("clean", "PT Sans", "47"), F("clean", "Wix Madefor Text"), F("clean", "Geist"), F("clean", "SN Pro"), F("clean", "Overpass"), F("clean", "Finlandica"), F("clean", "Arsenal", "47"),
            F("round", "Rubik"), F("round", "Nunito"), F("round", "Comfortaa"), F("round", "M PLUS Rounded 1c", "457"), F("round", "Balsamiq Sans", "47"), F("round", "Ubuntu", "457"), F("round", "Shantell Sans"),
            F("tech", "Exo 2"), F("tech", "Jura"), F("tech", "Play", "47"), F("tech", "Tektur"), F("tech", "Sofia Sans"), F("tech", "Advent Pro"), F("tech", "Kelly Slab", "4"), F("tech", "Handjet"), F("tech", "Pixelify Sans"), F("tech", "Press Start 2P", "4"),
            F("loud", "Unbounded"), F("loud", "Russo One", "4"), F("loud", "Days One", "4"), F("loud", "Oswald"), F("loud", "Dela Gothic One", "4"), F("loud", "Rubik Mono One", "4"), F("loud", "Climate Crisis", "4"), F("loud", "Stalinist One", "4"), F("loud", "Yeseva One", "4"), F("loud", "Underdog", "4"),
            F("hand", "Caveat"), F("hand", "Marck Script", "4"), F("hand", "Bad Script", "4"), F("hand", "Neucha", "4"), F("hand", "Pacifico", "4"), F("hand", "Lobster", "4"),
            F("serif", "Lora"), F("serif", "Playfair Display"), F("serif", "Merriweather"), F("serif", "PT Serif", "47"), F("serif", "Literata"), F("serif", "Vollkorn"), F("serif", "Cormorant"), F("serif", "Spectral"), F("serif", "Prata", "4"), F("serif", "Philosopher", "47"), F("serif", "Kurale", "4"),
            F("mono", "JetBrains Mono"), F("mono", "Fira Code"), F("mono", "IBM Plex Mono"), F("mono", "Geist Mono"), F("mono", "Victor Mono"), F("mono", "Cousine", "47"),
        };

        public static StoreFont Find(string id) => All.FirstOrDefault(f => f.Id == id);
        static string DirOf(string id) => Path.Combine(Root, Path.GetFileName(id));
        public static bool Has(string id) => File.Exists(Path.Combine(DirOf(id), "ready"));
        public static IEnumerable<string> Own() => Directory.Exists(Root)
            ? Directory.GetDirectories(Root, "own-*").Where(d => !File.Exists(Path.Combine(d, "remove"))).Select(d => Path.GetFileName(d)) : Array.Empty<string>();

        static readonly Dictionary<string, FontFamily> Made = new();

        /// <summary>Семейство по ключу; null — ключ обычный или файлов уже нет.</summary>
        public static FontFamily Get(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.Contains(':')) return null;
            if (Made.TryGetValue(key, out var done)) return done;
            try
            {
                string kind = key[..key.IndexOf(':')], id = key[(key.IndexOf(':') + 1)..];
                FontFamily f = null;
                if (kind == "win") f = new FontFamily(id + ", " + Tail);
                else if (kind == "store" && Find(id) is { } s && Has(id)) f = Build(DirOf(id), s.Name);
                else if (kind == "own" && Directory.Exists(DirOf(id))) f = new FontFamily(Base(DirOf(id)), "./#" + OwnName(id) + ", " + Tail);
                if (f != null) Made[key] = f;
                return f;
            }
            catch (Exception e) { Log.Info("font: " + e.Message); return null; }
        }

        static Uri Base(string dir) => new(dir.TrimEnd('\\') + "\\");
        static FontFamily Build(string dir, string name) =>
            new(Base(dir), string.Join(", ", Subsets.Where(x => Directory.Exists(Path.Combine(dir, x))).Select(x => $"./{x}/#{name}")) + ", " + Tail);

        static readonly Dictionary<string, string> OwnNames = new();
        /// <summary>Имя семейства в своём файле.</summary>
        public static string OwnName(string id)
        {
            if (OwnNames.TryGetValue(id, out var n)) return n;
            try { n = Fonts.GetFontFamilies(DirOf(id) + "\\").Select(Plain).FirstOrDefault(); }
            catch (Exception e) { Log.Info("font: " + e.Message); }
            return OwnNames[id] = n ?? id.Replace("own-", "");
        }
        static string Plain(FontFamily f) => f.Source[(f.Source.IndexOf('#') + 1)..];

        /// <summary>Как назвать выбранное в настройках.</summary>
        public static string Title(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.Contains(':')) return null;
            var id = key[(key.IndexOf(':') + 1)..];
            return key.StartsWith("store:") ? Find(id)?.Name ?? id : key.StartsWith("own:") ? OwnName(id) : id;
        }

        static bool Looks(byte[] b) => b.Length > 1000 && (b[0] == 0 && b[1] == 1 && b[2] == 0 && b[3] == 0 || b[0] == 'O' && b[1] == 'T' && b[2] == 'T' && b[3] == 'O' || b[0] == 't' && b[1] == 't' && b[2] == 'c' && b[3] == 'f' || b[0] == 't' && b[1] == 'r' && b[2] == 'u' && b[3] == 'e');

        /// <summary>
        /// В каталоге у нарезанных файлов имя семейства — от самого тонкого начертания («Manrope ExtraLight»), и WPF разводит их по разным семействам.
        /// Пишем вместо таблицы имён свою: одно семейство, вес — из запроса.
        /// </summary>
        internal static byte[] Named(byte[] b, string family, int weight)
        {
            static int U16(byte[] x, int i) => x[i] << 8 | x[i + 1];
            static uint U32(byte[] x, int i) => (uint)(x[i] << 24 | x[i + 1] << 16 | x[i + 2] << 8 | x[i + 3]);
            static void P16(byte[] x, int i, int v) { x[i] = (byte)(v >> 8); x[i + 1] = (byte)v; }
            static void P32(byte[] x, int i, uint v) { P16(x, i, (int)(v >> 16)); P16(x, i + 2, (int)(v & 0xFFFF)); }
            int tables = U16(b, 4);
            if (12 + tables * 16 > b.Length) throw new InvalidDataException("файл шрифта повреждён");
            var names = new (int Id, string Text)[] { (1, family), (2, "Regular"), (3, "NI-" + family + weight), (4, family + " " + weight), (6, family.Replace(" ", "") + "-" + weight) };
            var text = names.Select(n => System.Text.Encoding.BigEndianUnicode.GetBytes(n.Text)).ToArray();
            int head = 6 + names.Length * 12;
            var name = new byte[(head + text.Sum(t => t.Length) + 3) / 4 * 4];
            P16(name, 2, names.Length); P16(name, 4, head);
            for (int i = 0, at = 0; i < names.Length; at += text[i].Length, i++)
            {
                int r = 6 + i * 12;
                P16(name, r, 3); P16(name, r + 2, 1); P16(name, r + 4, 0x409); P16(name, r + 6, names[i].Id); P16(name, r + 8, text[i].Length); P16(name, r + 10, at);
                text[i].CopyTo(name, head + at);
            }
            int start = (b.Length + 3) / 4 * 4;
            var res = new byte[start + name.Length];
            b.CopyTo(res, 0); name.CopyTo(res, start);
            for (int i = 0; i < tables; i++)
            {
                int e = 12 + i * 16;
                var tag = System.Text.Encoding.ASCII.GetString(b, e, 4);
                if (tag == "OS/2" && U32(b, e + 8) + 6 <= b.Length) P16(res, (int)U32(b, e + 8) + 4, weight);
                if (tag != "name") continue;
                uint sum = 0;
                for (int k = 0; k < name.Length; k += 4) sum = unchecked(sum + U32(name, k));
                P32(res, e + 4, sum); P32(res, e + 8, (uint)start); P32(res, e + 12, (uint)(head + text.Sum(t => t.Length)));
            }
            return res;
        }

        static async Task<bool> Fetch(string id, string subset, int weight, string to)
        {
            if (File.Exists(to)) return true;
            using var r = await Http.GetAsync($"https://cdn.jsdelivr.net/fontsource/fonts/{id}@latest/{subset}-{weight}-normal.ttf");
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
            r.EnsureSuccessStatusCode();
            var b = await r.Content.ReadAsByteArrayAsync();
            if (!Looks(b)) throw new InvalidDataException("это не шрифт");
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            var tmp = to + "." + Guid.NewGuid().ToString("N")[..6];
            await File.WriteAllBytesAsync(tmp, Named(b, Find(id).Name, weight));
            File.Move(tmp, to, true);
            return true;
        }

        static readonly System.Threading.SemaphoreSlim Lane = new(8);
        /// <summary>Образец для карточки: одно начертание, около 60 КБ. null — нет связи.</summary>
        public static async Task<FontFamily> Preview(StoreFont f)
        {
            if (Has(f.Id)) return Get("store:" + f.Id);
            var dir = Path.Combine(Root, "preview", f.Id);
            await Lane.WaitAsync();
            try
            {
                var got = await Task.WhenAll(new[] { "latin", "cyrillic" }.Select(x => Fetch(f.Id, x, f.Weights[0], Path.Combine(dir, x, "400.ttf"))));
                return got.All(x => x) ? Build(dir, f.Name) : null;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException) { Log.Info("font preview: " + e.Message); return null; }
            finally { Lane.Release(); }
        }

        /// <summary>Скачать семейство целиком. Возвращает ошибку или null.</summary>
        public static async Task<string> Install(StoreFont f)
        {
            var dir = DirOf(f.Id);
            try
            {
                var jobs = from w in f.Weights from x in Subsets select (w, x);
                var got = await Task.WhenAll(jobs.Select(async j => (j.x, Ok: await Fetch(f.Id, j.x, j.w, Path.Combine(dir, j.x, j.w + ".ttf")))));
                if (!got.Any(g => g.Ok && g.x == "latin") || !got.Any(g => g.Ok && g.x == "cyrillic")) return "Каталог не отдал этот шрифт";
                File.Delete(Path.Combine(dir, "remove"));
                File.WriteAllText(Path.Combine(dir, "ready"), f.Name);
                return null;
            }
            catch (Exception e) { Log.Info("font install: " + e.Message); return "Не удалось скачать: " + e.Message; }
        }

        /// <summary>Поставить свой файл TTF, OTF или TTC. Возвращает ключ или ошибку.</summary>
        public static (string Key, string Error, bool Cyrillic) Add(IEnumerable<string> files)
        {
            var list = files.ToList();
            try
            {
                foreach (var p in list)
                {
                    if (new FileInfo(p).Length > 60 << 20) return (null, "Файл больше 60 МБ — это не похоже на шрифт", false);
                    var head = new byte[1001];
                    using (var s = File.OpenRead(p)) { int n = s.Read(head); if (n < head.Length || !Looks(head)) return (null, "Это не шрифт TTF или OTF", false); }
                }
                bool cyr = new GlyphTypeface(new Uri(list[0])).CharacterToGlyphMap is { } map && map.ContainsKey('Ж') && map.ContainsKey('і');
                var id = "own-" + string.Concat(Path.GetFileNameWithoutExtension(list[0]).Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')).ToLowerInvariant();
                if (id.Length > 60) id = id[..60];
                var dir = DirOf(id);
                Directory.CreateDirectory(dir);
                File.Delete(Path.Combine(dir, "remove"));
                foreach (var p in list) { var to = Path.Combine(dir, Path.GetFileName(p)); if (!File.Exists(to)) File.Copy(p, to); }
                OwnNames.Remove(id); Made.Remove("own:" + id);
                return ("own:" + id, null, cyr);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException or ArgumentException or UriFormatException) { return (null, "Шрифт не открылся: " + e.Message, false); }
        }

        /// <summary>Убрать: пока шрифт открыт, Windows держит файлы, поэтому остатки уберём при следующем запуске.</summary>
        public static void Remove(string id)
        {
            var dir = DirOf(id);
            Made.Remove("store:" + id); Made.Remove("own:" + id);
            try { File.Delete(Path.Combine(dir, "ready")); File.WriteAllText(Path.Combine(dir, "remove"), ""); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("font remove: " + e.Message); }
        }

        /// <summary>При запуске: доубрать помеченное.</summary>
        public static void Sweep()
        {
            try { if (Directory.Exists(Root)) foreach (var d in Directory.GetDirectories(Root)) if (File.Exists(Path.Combine(d, "remove"))) Directory.Delete(d, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("font sweep: " + e.Message); }
        }

        /// <summary>Шрифты Windows, в которых есть украинские и русские буквы. Перебор небыстрый — зовём в фоне.</summary>
        public static List<string> Installed()
        {
            var res = new List<string>();
            foreach (var f in Fonts.SystemFontFamilies)
                try
                {
                    var face = f.GetTypefaces().FirstOrDefault(t => t.Style == System.Windows.FontStyles.Normal);
                    if (face != null && face.TryGetGlyphTypeface(out var g) && !g.Symbol && g.CharacterToGlyphMap.ContainsKey('Ж') && g.CharacterToGlyphMap.ContainsKey('і')) res.Add(f.Source);
                }
                catch (Exception e) when (e is IOException or FileFormatException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
            res.Sort(StringComparer.CurrentCultureIgnoreCase);
            return res;
        }
    }
}
