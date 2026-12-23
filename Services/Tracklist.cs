using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Кусок длинной записи: песня в сборнике или глава видео.</summary>
    public sealed class MixTrack
    {
        public double Start { get; set; }
        public double End { get; set; }
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public string Line => Artist == "" ? Title : Artist + " — " + Title;
    }

    public sealed class MixList
    {
        public string VideoId { get; set; }
        public List<MixTrack> Tracks { get; set; } = new();
        /// <summary>Это песни, а не темы лекции.</summary>
        public bool Songs { get; set; }
    }

    /// <summary>
    /// Список песен сборника. Берём то, что автор или слушатели уже написали: главы ролика, время в описании, время в комментариях.
    /// Запись ищется на YouTube по названию и длительности, поэтому работает и для SoundCloud, VK или файла с диска.
    /// На сайт уходит только название записи — то же, что ушло бы при поиске руками.
    /// </summary>
    public static class Tracklist
    {
        static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(6) }) { Timeout = TimeSpan.FromSeconds(12) };
        static readonly ConcurrentDictionary<string, MixList> Seen = new();
        static string Dir => Path.Combine(Store.Dir, "mixes");

        public sealed record Video(string Id, string Title, string Channel, double Seconds);

        /// <param name="id">Номер ролика YouTube, если адрес известен.</param>
        public static async Task<MixList> Find(string id, string title, string channel, double seconds)
        {
            id ??= (await Lookup(title, channel, seconds))?.Id;
            if (id == null) return null;
            if (Seen.TryGetValue(id, out var have)) return have;
            var file = Path.Combine(Dir, id + ".json");
            try { if (File.Exists(file) && JsonSerializer.Deserialize<MixList>(File.ReadAllText(file)) is { Tracks.Count: > 1 } saved) return Seen[id] = saved; } catch { }

            using var page = await Ask("next", new { videoId = id });
            var found = new List<List<MixTrack>>();
            var chapters = new List<(double, string)>();
            string text = null, more = null;
            Walk(page.RootElement, o =>
            {
                if (o.TryGetProperty("macroMarkersListItemRenderer", out var m) && Time(Text(m, "timeDescription")) is double at) chapters.Add((at, Text(m, "title")));
                if (text == null && o.TryGetProperty("attributedDescription", out var d) && d.TryGetProperty("content", out var c)) text = c.GetString();
                if (more == null && o.TryGetProperty("sectionIdentifier", out var si) && si.GetString() == "comment-item-section") Walk(o, x => { if (x.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String) more ??= t.GetString(); });
            });
            if (chapters.Count > 1) found.Add(Build(chapters, seconds));
            if (text != null) found.Add(Parse(text, seconds));
            // главы бывают ленивыми («Part 1»), а в описании при этом полный список — берём лучший
            var best = Best(found);
            if ((best == null || !Songs(best)) && more != null && (MediaKinds.IsMix(title, seconds) || best == null && seconds == 0))
            {
                using var talk = await Ask("next", new { continuation = more });
                Walk(talk.RootElement, o =>
                {
                    if (o.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Object && c.TryGetProperty("content", out var t) && t.ValueKind == JsonValueKind.String)
                        found.Add(Parse(t.GetString(), seconds));
                });
                best = Best(found);
            }
            var res = new MixList { VideoId = id, Tracks = best ?? new(), Songs = best != null && Songs(best, MediaKinds.IsMix(title, seconds)) };
            if (res.Songs) Sides(res.Tracks, channel);
            if (Seen.Count > 60) Seen.Clear();
            Seen[id] = res;
            if (res.Tracks.Count > 1)
                try
                {
                    Directory.CreateDirectory(Dir);
                    File.WriteAllText(file, JsonSerializer.Serialize(res));
                    foreach (var old in new DirectoryInfo(Dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTime).Skip(200)) old.Delete();
                }
                catch (Exception e) { Log.Info("mix: " + e.Message); }
            return res;
        }

        /// <summary>Тот же ролик на YouTube: совпасть должны и название, и длительность.</summary>
        public static async Task<Video> Lookup(string title, string channel, double seconds)
        {
            if (string.IsNullOrWhiteSpace(title) || title.Length < 4) return null;
            using var page = await Ask("search", new { query = title.Length > 110 ? title[..110] : title });
            var list = new List<Video>();
            Walk(page.RootElement, o =>
            {
                if (!o.TryGetProperty("videoRenderer", out var v) || !v.TryGetProperty("videoId", out var id)) return;
                list.Add(new Video(id.GetString(), Text(v, "title"), Text(v, "ownerText"), Time(Text(v, "lengthText")) ?? 0));
            });
            return Pick(list, title, channel, seconds);
        }

        internal static Video Pick(List<Video> list, string title, string channel, double seconds)
        {
            string want = Plain(title), who = Plain(channel);
            return list.Select(v =>
            {
                double s = Same(want, Plain(v.Title)) * 10;
                if (seconds > 0 && v.Seconds > 0) s += Math.Abs(v.Seconds - seconds) <= 2.5 ? 6 : Math.Abs(v.Seconds - seconds) <= 12 ? 0 : -12;
                if (who.Length > 2 && Plain(v.Channel) == who) s += 3;
                return (v, s);
            }).Where(x => x.s >= 9.5).OrderByDescending(x => x.s).Select(x => x.v).FirstOrDefault();
        }

        static string Plain(string s) => Regex.Replace((s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormKC), @"[^\p{L}\p{N}]+", " ").Trim();

        /// <summary>Доля общих слов: у сайтов одно и то же название отличается хвостом.</summary>
        static double Same(string a, string b)
        {
            if (a == b) return 1;
            var x = a.Split(' ').Where(w => w != "").ToHashSet();
            var y = b.Split(' ').Where(w => w != "").ToHashSet();
            return x.Count == 0 || y.Count == 0 ? 0 : x.Intersect(y).Count() / (double)Math.Max(x.Count, y.Count);
        }

        // ------------------------------------------------------------------
        //  Разбор строк «00:00 Исполнитель — Песня»
        // ------------------------------------------------------------------

        static readonly Regex Clock = new(@"(?<![\d:.])(?:(\d{1,2}):)?(\d{1,3}):([0-5]\d)(?![\d:])", RegexOptions.Compiled);

        internal static double? Time(string s)
        {
            var m = Clock.Match(s ?? "");
            return m.Success ? (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0) + int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value) : null;
        }

        internal static List<MixTrack> Parse(string text, double total)
        {
            var list = new List<(double, string)>();
            string before = "";
            var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.Trim()).ToArray();
            // время и название на разных строках: под последним временем что-то есть — значит, название идёт следом, а не перед ним
            int last = Array.FindLastIndex(lines, l => l.Length < 12 && Clock.IsMatch(l) && Clock.Replace(l, "").Trim(' ', '-', '–', '[', ']', '(', ')') == "");
            bool after = last >= 0 && last + 1 < lines.Length && lines[last + 1] != "" && !Clock.IsMatch(lines[last + 1]);
            for (int n = 0; n < lines.Length; n++)
            {
                var line = lines[n];
                if (line == "") continue;
                var m = Clock.Match(line);
                if (!m.Success) { before = line; continue; }
                var all = Clock.Matches(line);
                // «00:00 - 03:45 Песня»: первое время — начало, второе — конец
                var name = Clock.Replace(line, " ");
                name = Regex.Replace(name, @"[\(\[【]\s*[-–—~]?\s*[\)\]】]", " ");
                name = Regex.Replace(name, @"^[\s\-–—~|•·►▶➤♪♫🎵🎶✦★*#:.,)\]]+|[\s\-–—~|•·:(\[]+$", "").Trim();
                name = Regex.Replace(name, @"^(?:#\s*)?\d{1,3}\s*[.)\]:]\s*|^\d{1,3}\s+[-–—]\s+", "").Trim();
                name = Regex.Replace(name, @"https?://\S+", "").Trim();
                // время стоит на строке отдельно, а название — на соседней
                if (name.Length < 2 && all.Count == 1) name = !after ? before : n + 1 < lines.Length && !Clock.IsMatch(lines[n + 1]) ? lines[n + 1] : "";
                before = "";
                if (name.Length is >= 2 and <= 160) list.Add((Time(line) ?? 0, name));
            }
            return Build(list, total);
        }

        static List<MixTrack> Build(List<(double At, string Name)> list, double total)
        {
            var res = new List<MixTrack>();
            foreach (var (at, name) in list.Where(x => !string.IsNullOrWhiteSpace(x.Name)).OrderBy(x => x.At))
            {
                if (total > 0 && at >= total - 5) continue;
                if (res.Count > 0 && at - res[^1].Start < 5) continue;   // то же время второй раз: главы приходят из двух мест страницы
                res.Add(new MixTrack { Start = at, Title = name.Trim() });
            }
            for (int i = 0; i < res.Count; i++) res[i].End = i + 1 < res.Count ? res[i + 1].Start : Math.Max(total, res[i].Start + 1);
            return res;
        }

        static List<MixTrack> Best(List<List<MixTrack>> all) =>
            all.Where(l => l.Count >= 3).OrderByDescending(l => (Songs(l) ? 1000 : 0) + Math.Min(l.Count, 200)).FirstOrDefault();

        static readonly Regex Split = new(@"\s+[-–—~|]\s+|\s*[—–]\s*", RegexOptions.Compiled);

        internal static bool Songs(List<MixTrack> l, bool mix = false)
        {
            if (l.Count < 3) return false;
            double mid = l.Select(t => t.End - t.Start).OrderBy(x => x).ElementAt(l.Count / 2);
            if (mid is < 50 or > 720) return false;
            double pairs = l.Count(t => t.Artist != "" || Split.IsMatch(t.Title)) / (double)l.Count;
            return pairs >= 0.6 || mix;
        }

        static readonly Regex Skip = new(@"^(intro|outro|вступление|вступ|начало|конец|кінець|start|end|interlude|реклама)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// «Исполнитель — Песня» или наоборот? В списке это одинаково у всех строк, а исполнители повторяются чаще песен.
        /// Поровну — по обычаю первым стоит исполнитель.
        /// </summary>
        internal static void Sides(List<MixTrack> l, string channel)
        {
            var pairs = l.Select(t => (T: t, P: Split.Split(t.Title, 2))).Where(x => x.P.Length == 2 && x.P[0].Trim() != "" && x.P[1].Trim() != "").ToList();
            int Repeat(int side) => pairs.Count - pairs.Select(x => Plain(Regex.Replace(x.P[side], @"\b(feat|ft)\b.*", "", RegexOptions.IgnoreCase))).Distinct().Count();
            int Feat(int side) => pairs.Count(x => Regex.IsMatch(x.P[side], @",|&|\bfeat\b|\bft\b|\bx\b", RegexOptions.IgnoreCase));
            bool swapped = Repeat(1) > Repeat(0) || Repeat(1) == Repeat(0) && Feat(1) > Feat(0) + 1;
            foreach (var (t, p) in pairs)
            {
                t.Artist = (swapped ? p[1] : p[0]).Trim();
                t.Title = (swapped ? p[0] : p[1]).Trim().Trim('"', '«', '»', '“', '”');
            }
            _ = channel;
        }

        /// <summary>Вставка без песни: заставка, реклама.</summary>
        public static bool Blank(MixTrack t) => t.Artist == "" && Skip.IsMatch(t.Title);

        // ------------------------------------------------------------------
        //  Страница
        // ------------------------------------------------------------------

        static async Task<JsonDocument> Ask(string what, object body)
        {
            var root = JsonSerializer.SerializeToNode(body).AsObject();
            root["context"] = JsonSerializer.SerializeToNode(new { client = new { clientName = "WEB", clientVersion = "2.20250101.00.00", hl = "en" } });
            using var r = await Http.PostAsync($"https://www.youtube.com/youtubei/v1/{what}?prettyPrint=false", new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json"));
            r.EnsureSuccessStatusCode();
            await using var s = await r.Content.ReadAsStreamAsync();
            return await JsonDocument.ParseAsync(s, new JsonDocumentOptions { MaxDepth = 256 });
        }

        static string Text(JsonElement o, string key)
        {
            if (!o.TryGetProperty(key, out var t) || t.ValueKind != JsonValueKind.Object) return "";
            if (t.TryGetProperty("simpleText", out var s)) return s.GetString() ?? "";
            return t.TryGetProperty("runs", out var r) && r.ValueKind == JsonValueKind.Array ? string.Concat(r.EnumerateArray().Select(x => x.TryGetProperty("text", out var y) ? y.GetString() : "")) : "";
        }

        static void Walk(JsonElement e, Action<JsonElement> see)
        {
            if (e.ValueKind == JsonValueKind.Object) { see(e); foreach (var p in e.EnumerateObject()) if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Walk(p.Value, see); }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) if (x.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Walk(x, see);
        }
    }

    /// <summary>Адрес того, что сейчас играет в браузере. Читается из адресной строки окна, на экране у которого эта вкладка.</summary>
    public static class MediaLink
    {
        static readonly Regex Yt = new(@"(?:youtube\.com/(?:watch\?(?:[^#]*&)?v=|shorts/|live/|embed/)|youtu\.be/)([\w-]{11})(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string VideoId(string url) => Yt.Match(url ?? "") is { Success: true } m ? m.Groups[1].Value : null;

        /// <summary>Без хвостов: в них бывают метки слежки, номера сеансов и чужой плейлист.</summary>
        internal static string Clean(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (!url.Contains("://")) url = "https://" + url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.UserInfo != "") return null;
            if (VideoId(url) is string id) return (u.Host.StartsWith("music.", StringComparison.OrdinalIgnoreCase) ? "https://music.youtube.com/watch?v=" : "https://www.youtube.com/watch?v=") + id;
            // страница самого сайта, а не записи: такая ссылка ничего не откроет
            if (u.AbsolutePath.Trim('/') == "" || u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) return null;
            if (u.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) && !u.AbsolutePath.Contains("/track/") && !u.AbsolutePath.Contains("/episode/")) return null;
            return "https://" + u.Host + u.AbsolutePath;
        }

        /// <summary>null — вкладка спрятана или браузер не отдаёт адрес.</summary>
        public static Task<string> FromWindow(string title) => Task.Run(() =>
        {
            var key = (title ?? "").Trim();
            if (key.Length < 3) return null;
            if (key.Length > 24) key = key[..24];
            foreach (var w in Browser.Windows().Where(w => (w.Title ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)).Take(2))
                if (Clean(Browser.CurrentUrl(w, 1500)) is string url) return url;
            return null;
        });

        /// <summary>Со временем: ссылка откроет ту самую песню в сборнике.</summary>
        public static string At(string url, double seconds) => url != null && VideoId(url) != null && seconds >= 5 ? url + "&t=" + (int)seconds + "s" : url;
    }
}
