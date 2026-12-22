using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Каталог lrc.red (почти 30 млн песен, около 40 % — с метками, часто пословными): открыт, без ключа и учётной записи.
    /// Здесь же — выключатели источников, их проверка и поиск песни по словам из неё.
    /// </summary>
    public static partial class LyricsService
    {
        public static readonly (string Key, string Name, string About)[] Sources =
        {
            ("red", "lrc.red", "30 млн песен, часто с подсветкой каждого слова"),
            ("lrclib", "LRCLIB", "Открытая база синхронных текстов"),
            ("netease", "NetEase", "Запасной: большая база, есть пословные тексты"),
            ("kugou", "Kugou", "Запасной: русские и украинские песни"),
            ("ovh", "lyrics.ovh", "Последний шанс: обычный текст без меток времени"),
        };

        static HashSet<string> Off => new((Store.Settings.LyricsOff ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
        public static bool IsOn(string source) => !Off.Contains(source) && (Store.Settings.LyricsFallback || source is not ("netease" or "kugou"));

        public static void Turn(string source, bool on)
        {
            var off = Off;
            if (on) off.Remove(source); else off.Add(source);
            Store.Settings.LyricsOff = string.Join(",", off);
        }

        const string Red = "https://lrc.red/";

        sealed record RedHit(string Isrc, string Title, string Artist, string Album, double Duration, string Line, bool ByModel);

        static async Task<List<RedHit>> RedFind(string text, bool inLyrics = false)
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(Red + "search.json?q=" + Uri.EscapeDataString(text) + (inLyrics ? "&in=lyrics" : "")));
            var list = new List<RedHit>();
            if (doc.RootElement.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
                foreach (var h in hits.EnumerateArray())
                {
                    var id = Str(h, "isrc");
                    if (!Regex.IsMatch(id, "^[A-Za-z0-9]{12}$")) continue;   // код идёт в адрес — только буквы и цифры
                    list.Add(new RedHit(id, Str(h, "title"), Str(h, "artist"), Str(h, "album"), Num(h, "duration"), Str(h, "line"),
                        h.TryGetProperty("byModel", out var m) && m.ValueKind == JsonValueKind.True));
                }
            return list;
        }

        static async Task<LyricsResult> RedText(RedHit h)
        {
            using var resp = await Http.GetAsync(Red + "s/" + h.Isrc + ".lrc");
            if (resp.StatusCode != HttpStatusCode.NotFound)
            {
                resp.EnsureSuccessStatusCode();
                var lines = Tidy(ParseLrc(await resp.Content.ReadAsStringAsync()), h.Title, h.Artist);
                if (lines.Count(l => l.Text != "♪") >= 4) return new LyricsResult { Lines = lines, Synced = true, Source = "lrc.red", Duration = h.Duration };
            }
            // меток времени нет — берём просто слова из исходного файла
            using var ttml = await Http.GetAsync(Red + "s/" + h.Isrc + ".ttml");
            if (!ttml.IsSuccessStatusCode) return null;
            var text = string.Join("\n", Regex.Matches(await ttml.Content.ReadAsStringAsync(), @"<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline, TimeSpan.FromSeconds(2))
                .Select(m => WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")).Trim()));
            return text.Length < 20 ? null : new LyricsResult { Lines = PlainLines(text), Synced = false, Source = "lrc.red", Duration = h.Duration };
        }

        static async Task<List<LyricsCandidate>> RedSearch(string title, string artist, double dur)
        {
            var hits = await RedFind((title + " " + artist).Trim());
            // исполнитель бывает записан иначе («Кино» — «Kino»): тогда ищем по названию, а сверяет их оценка
            if (artist != "" && !hits.Any(h => Rate(h) >= 85)) hits.AddRange(await RedFind(title));
            double Rate(RedHit h) { bool s = true; return Score(title, artist, dur, h.Title, h.Artist, h.Duration, ref s); }
            return hits.GroupBy(h => h.Isrc).Select(g => g.First()).Select(h =>
            {
                bool sync = true;
                double score = Score(title, artist, dur, h.Title, h.Artist, h.Duration, ref sync) - (h.ByModel ? 4 : 0);
                return new LyricsCandidate
                {
                    Track = h.Title, Artist = h.Artist, Album = h.Album, Duration = h.Duration, Synced = true, Source = "lrc.red", Score = score,
                    Load = async () => { var r = await RedText(h); if (r != null && !sync) r.Synced = false; return r; },
                };
            }).Where(c => c.Score > 0).OrderByDescending(c => c.Score).ToList();
        }

        /// <summary>Свободный запрос: сначала по названию, а три слова и больше ищем ещё и в самих текстах («помню только строчку»).</summary>
        static async Task<List<LyricsCandidate>> RedFree(string query)
        {
            var hits = await RedFind(query);
            if (query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3) hits.AddRange(await RedFind(query, inLyrics: true));
            return hits.GroupBy(h => h.Isrc).Select(g => g.First()).Take(8).Select(h => new LyricsCandidate
            {
                Track = h.Title, Artist = h.Artist, Album = h.Album, Duration = h.Duration, Synced = true, Source = "lrc.red", Score = 50, Load = () => RedText(h),
            }).ToList();
        }

        static async Task<List<(LyricsResult, double)>> FromRed(Query q, double dur)
        {
            var res = new List<(LyricsResult, double)>();
            foreach (var v in q.Variants.Take(2))
            {
                foreach (var c in (await RedSearch(v.Title, v.Artist, dur)).Take(3))
                {
                    var r = await c.Load();
                    if (r == null) continue;
                    res.Add((r, c.Score));
                    if (r.HasWords || r.Synced && c.Score >= 90) return res;
                }
                if (res.Count > 0) break;
            }
            return res;
        }

        public sealed record SongHit(string Title, string Artist, string Year, string Line);

        /// <summary>«Помню только строчку»: песни, в тексте которых есть эти слова.</summary>
        public static async Task<List<SongHit>> FindByWords(string words)
        {
            var hits = await RedFind(words.Trim(), inLyrics: true);
            return hits.GroupBy(h => (h.Title + "|" + h.Artist).ToLowerInvariant()).Select(g => g.First()).Take(12)
                       .Select(h => new SongHit(h.Title, h.Artist, h.Album, h.Line)).ToList();
        }

        /// <summary>Живой ли источник: ищет одну известную песню и говорит, за сколько ответил.</summary>
        public static async Task<(bool Ok, string Text)> Check(string source)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                const string t = "One More Time", a = "Daft Punk";
                bool got = source switch
                {
                    "red" => (await RedSearch(t, a, 320)).Count > 0,
                    "lrclib" => (await LrcLibRaw("https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(t) + "&artist_name=" + Uri.EscapeDataString(a))).Count > 0,
                    "netease" => (await NetEaseSearch(t + " " + a, t, a, 320)).Count > 0,
                    "kugou" => (await KugouSearch(t, a, 320)).Count > 0,
                    _ => await LyricsOvh(t, a) != null,
                };
                return (got, got ? I18n.T("работает") + " · " + sw.ElapsedMilliseconds + " " + I18n.T("мс") : I18n.T("отвечает, но песню не нашёл"));
            }
            catch (Exception e) when (e is TaskCanceledException or HttpRequestException or JsonException) { return (false, I18n.T(e is TaskCanceledException ? "не успел ответить" : "не отвечает")); }
        }
    }
}
