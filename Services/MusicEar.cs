using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Слова к тому, что слышит ядро: названия моментов, вид музыки по названию и альбому, припев по повторам в тексте.
    /// Сам слух — native/src/ear.rs и dance.rs.
    /// </summary>
    public static class MusicEar
    {
        public const int Quiet = 0, Verse = 1, Build = 2, Peak = 3;
        public static readonly string[] Parts = { "Тихое место", "Куплет", "Разгон", "Припев" };
        public static readonly string[] Styles = { "Спокойная", "Поп", "Рок", "Клубная", "Хип-хоп", "Джаз" };
        static readonly string[] Notes = { "До", "До-диез", "Ре", "Ми-бемоль", "Ми", "Фа", "Фа-диез", "Соль", "Ля-бемоль", "Ля", "Си-бемоль", "Си" };

        /// <summary>«Ля минор»; пусто — неизвестна.</summary>
        public static string KeyName(int key) => key is < 0 or > 23 ? "" : I18n.T(Notes[key % 12]) + " " + I18n.T(key < 12 ? "мажор" : "минор");
        /// <summary>Номер на круге диджея: соседние номера сочетаются.</summary>
        public static string Wheel(int key)
        {
            if (key is < 0 or > 23) return "";
            int major = key < 12 ? key : (key - 12 + 3) % 12;
            return (major * 7 + 7) % 12 + 1 + (key < 12 ? "B" : "A");
        }

        static readonly (int Style, Regex Words)[] Hints =
        {
            (0, Words(@"lo-?fi|ambient|sleep|relax|piano|lullaby|acoustic|meditation|chill ?out|колыбельн|спокойн|пианино|акустик|для сна|classical|sonata|nocturne|симфон|ноктюрн")),
            (2, Words(@"rock|metal|punk|grunge|hardcore|рок|метал|панк|metallica|nirvana|rammstein|linkin park|ac/dc|green day|скрябін|океан ельзи|кино")),
            (3, Words(@"house|techno|trance|edm|dubstep|drum ?(and|&|n) ?bass|dnb|hardstyle|club|remix|ремикс|rave|рейв|phonk|фонк|electro|dance mix")),
            (4, Words(@"hip-?hop|rap|trap|drill|рэп|реп|хип-?хоп|freestyle|cypher|eminem|kendrick|21 savage|travis scott")),
            (5, Words(@"jazz|blues|swing|bossa|джаз|блюз|свинг|sinatra|louis armstrong")),
        };
        static Regex Words(string any) => new(@"(?<![\p{L}])(" + any + @")(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Вид музыки, если он назван словами; −1 — решит слух.</summary>
        public static int Genre(params string[] texts)
        {
            var all = string.Join(" · ", texts.Where(t => !string.IsNullOrWhiteSpace(t)));
            foreach (var (style, words) in Hints) if (words.IsMatch(all)) return style;
            return -1;
        }

        /// <summary>Какие строчки — припев: повторяются дальше в песне, а не сразу следом. null — по тексту не понять.</summary>
        public static bool[] Chorus(IReadOnlyList<string> lines)
        {
            if (lines == null || lines.Count < 10) return null;
            var clean = lines.Select(l => Regex.Replace((l ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim()).ToArray();
            var at = new Dictionary<string, List<int>>();
            for (int i = 0; i < clean.Length; i++) if (clean[i].Length >= 6) { if (!at.TryGetValue(clean[i], out var l)) at[clean[i]] = l = new(); l.Add(i); }
            var res = new bool[clean.Length];
            foreach (var l in at.Values) if (l[^1] - l[0] > 6) foreach (var i in l) res[i] = true;
            // одна чужая строка внутри припева — всё ещё припев, одинокая повторившаяся строка — нет
            for (int i = 1; i + 1 < res.Length; i++) if (!res[i] && res[i - 1] && res[i + 1]) res[i] = true;
            for (int i = 0; i < res.Length; i++) if (res[i] && (i == 0 || !res[i - 1]) && (i + 1 == res.Length || !res[i + 1])) res[i] = false;
            int n = res.Count(x => x);
            return n < 4 || n > res.Length * 0.7 ? null : res;
        }

        static List<LyricLine> _lines;
        static bool[] _chorus;

        /// <summary>Подсказать слуху то, что известно без звука. Зовётся из интерфейса несколько раз в секунду.</summary>
        internal static void Tell()
        {
            var m = MediaService.I;
            var a = AudioCapture.I;
            if (!m.IsPlaying || !a.Running) return;
            int hint = -1;
            if (m.LyricsSynced && m.Lyrics is { Count: > 9 } lines)
            {
                if (!ReferenceEquals(lines, _lines)) { _lines = lines; _chorus = Chorus(lines.Select(l => l.Text).ToList()); }
                if (_chorus != null)
                {
                    var at = m.LyricsPosition;
                    int i = lines.FindLastIndex(l => l.Time <= at);
                    if (i >= 0 && i < _chorus.Length) hint = _chorus[i] && (at - lines[i].Time).TotalSeconds < 12 ? 1 : _chorus[i] ? -1 : 0;
                }
            }
            if (hint < 0 && TrackBook.I.PartAt(m.Position.TotalSeconds) is var part && part >= 0) hint = part == Peak ? 1 : 0;
            a.Hint = hint;
        }
    }
}
