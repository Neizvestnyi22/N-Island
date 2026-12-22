using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Что остров запомнил о треке: форму громкости, темп и место, где остановились.</summary>
    public sealed class TrackNote
    {
        /// <summary>Громкость по ходу трека: <see cref="TrackBook.Bins"/> чисел 0…255 (0 — этот кусок ещё не слышали).</summary>
        public byte[] Wave { get; set; }
        public int Bpm { get; set; }
        /// <summary>Секунда, на которой бросили длинную запись (подкаст, микс, фильм).</summary>
        public int Pos { get; set; }
        public DateTime Seen { get; set; }
    }

    /// <summary>Сколько и чего слушали за день.</summary>
    public sealed class ListenDay
    {
        public string Day { get; set; }
        public int Seconds { get; set; }
        public int Tracks { get; set; }
        public Dictionary<string, int> Artists { get; set; } = new();
        public Dictionary<string, int> Songs { get; set; } = new();
        /// <summary>Секунды по часам суток.</summary>
        public int[] Hours { get; set; } = new int[24];
    }

    /// <summary>
    /// Память о музыке. Живёт в своём файле music.json: общий файл данных от неё не распухает и не переписывается каждую минуту.
    /// Ничего не слушает сам — берёт уровень звука, который остров и так измеряет.
    /// </summary>
    public sealed class TrackBook
    {
        public static TrackBook I { get; } = new();

        public const int Bins = 140, KeepTracks = 400, KeepDays = 366;
        const int LongTrack = 20 * 60;

        sealed class Box
        {
            public Dictionary<string, TrackNote> Tracks { get; set; } = new();
            public List<ListenDay> Days { get; set; } = new();
        }

        Box _box = new();
        string _key;
        TrackNote _now;
        IDisposable _ear;           // слушаем ритм, только пока не узнали темп трека
        DateTime _earFrom, _saved = DateTime.Now, _last;
        double _bpmSum; int _bpmN;
        bool _dirty, _started;

        static string FilePath => Path.Combine(Store.Dir, "music.json");
        static MediaService M => MediaService.I;

        /// <summary>Новые данные о текущем треке: полоса или темп.</summary>
        public event Action Changed;
        public TrackNote Now => _now;
        public IReadOnlyList<ListenDay> Days => _box.Days;

        public void Start()
        {
            if (_started) return;
            _started = true;
            try { if (File.Exists(FilePath)) _box = JsonSerializer.Deserialize<Box>(File.ReadAllText(FilePath)) ?? new(); }
            catch (Exception e) { Log.Error(e); }
            _box.Tracks ??= new(); _box.Days ??= new();
            foreach (var d in _box.Days) { d.Artists ??= new(); d.Songs ??= new(); if (d.Hours?.Length != 24) d.Hours = new int[24]; }
            M.Changed += Turn;
            M.Tick += Listen;
            M.PlaybackChanged += () => { if (!M.IsPlaying) { Hush(); Save(); } };
            Turn();
        }

        void Turn()
        {
            if (string.IsNullOrWhiteSpace(M.Title)) { _key = null; _now = null; Hush(); return; }
            var key = M.Key;
            if (key == _key) return;
            _key = key;
            Hush();
            _bpmSum = _bpmN = 0;
            if (!_box.Tracks.TryGetValue(key, out _now)) _box.Tracks[key] = _now = new TrackNote();
            _now.Seen = DateTime.Now;
            if (_now.Wave?.Length != Bins) _now.Wave = new byte[Bins];
            if (_box.Tracks.Count > KeepTracks + 40)
                foreach (var old in _box.Tracks.OrderBy(t => t.Value.Seen).Take(_box.Tracks.Count - KeepTracks).Select(t => t.Key).ToList()) _box.Tracks.Remove(old);
            _dirty = true;
            OfferResume();
            Changed?.Invoke();
        }

        /// <summary>Длинную запись открыли с начала, а в прошлый раз остановились посередине — предложить продолжить.</summary>
        async void OfferResume()
        {
            if (!Store.Settings.ResumeLong || _now.Pos < 60) return;
            var note = _now; int pos = note.Pos;
            await Task.Delay(2500);   // дать приложению сообщить длительность и время
            if (note != _now || !M.CanSeek || M.Duration.TotalSeconds < LongTrack || M.Position.TotalSeconds > 45 || pos > M.Duration.TotalSeconds - 60) return;
            App.Island?.ShowActivity(new Activity
            {
                Kind = "resume", Glyph = "\uE81C", Tint = M.ArtColor, Title = I18n.T("Продолжить с") + " " + Fmt.Time(TimeSpan.FromSeconds(pos)), Sub = M.Title,
                ActionText = "Продолжить", Action = () => M.Seek(TimeSpan.FromSeconds(pos)), Seconds = 9, Wide = true,
            });
        }

        /// <summary>Правдоподобные данные для снимков.</summary>
        internal void Demo()
        {
            if (_now == null) return;
            var r = new Random(7);
            for (int i = 0; i < Bins * 0.8; i++) _now.Wave[i] = (byte)(40 + 150 * Math.Abs(Math.Sin(i / 9.0) * Math.Cos(i / 23.0)) + r.Next(60));
            _now.Bpm = 118;
            string[] who = { "Полярная станция", "Мираж", "Lo-Fi Club", "Кассета", "Daft Punk" };
            for (int d = 6; d >= 0; d--)
            {
                var day = new ListenDay { Day = DateTime.Today.AddDays(-d).ToString("yyyy-MM-dd"), Seconds = 1500 + r.Next(9000), Tracks = 8 + r.Next(30) };
                for (int i = 0; i < 5; i++) { day.Artists[who[i]] = 300 + r.Next(3000 - i * 500); day.Songs[who[i] + " — №" + (i + 1)] = 200 + r.Next(1500 - i * 200); }
                day.Hours[21] = 900;
                _box.Days.Add(day);
            }
            Changed?.Invoke();
        }

        void Hush() { _ear?.Dispose(); _ear = null; }

        void Listen()
        {
            if (_now == null || !M.IsPlaying) return;
            var now = DateTime.Now;
            bool second = (now - _last).TotalSeconds >= 1;
            if (second) { if ((now - _last).TotalSeconds < 3) Count(now); _last = now; }

            double len = M.Duration.TotalSeconds, at = M.Position.TotalSeconds;
            if (len > 20 && !AudioService.I.Muted)
            {
                int i = (int)(at / len * Bins);
                // уровень с поправкой на громкость Windows: тихо играет — форма та же
                if (i >= 0 && i < Bins)
                {
                    byte v = (byte)Math.Clamp(1 + AudioService.I.Peak * 254, 1, 255);
                    byte was = _now.Wave[i];
                    byte next = was == 0 ? v : (byte)Math.Max(was - 1, (was * 3 + v + 2) / 4);
                    if (next != was) { _now.Wave[i] = next; _dirty = true; if (was == 0) Changed?.Invoke(); }
                }
            }
            if (second)
            {
                if (len >= LongTrack && M.CanSeek) { _now.Pos = at < len - 60 ? (int)at : 0; _dirty = true; }
                Tempo(now);
                if (_dirty && (now - _saved).TotalSeconds > 60) Save();
            }
        }

        /// <summary>Темп узнаём один раз на трек: послушали до 25 секунд, записали и перестали.</summary>
        void Tempo(DateTime now)
        {
            if (_now.Bpm != 0 || !Store.Settings.PlayerBpm || Store.Settings.LiteMode) { Hush(); return; }
            var a = AudioCapture.I;
            if (_ear == null) { _ear = a.Use(20); _earFrom = now; return; }
            double heard = (now - _earFrom).TotalSeconds;
            if (heard > 8 && a.Bpm is > 50 and < 210) { _bpmSum += a.Bpm; _bpmN++; }
            if (heard < 25) return;
            _now.Bpm = _bpmN >= 5 ? (int)Math.Round(_bpmSum / _bpmN) : -1;   // −1 — ритма нет (речь, тишина), больше не ищем
            _dirty = true;
            Hush();
            Changed?.Invoke();
        }

        // ---------------- учёт ----------------

        ListenDay Day(DateTime t)
        {
            var id = t.ToString("yyyy-MM-dd");
            var d = _box.Days.Count > 0 && _box.Days[^1].Day == id ? _box.Days[^1] : null;
            if (d != null) return d;
            _box.Days.Add(d = new ListenDay { Day = id });
            if (_box.Days.Count > KeepDays) _box.Days.RemoveRange(0, _box.Days.Count - KeepDays);
            return d;
        }

        void Count(DateTime now)
        {
            if (!Store.Settings.MusicStats || string.IsNullOrWhiteSpace(M.Artist)) return;
            var d = Day(now);
            d.Seconds++;
            d.Hours[now.Hour]++;
            d.Artists[M.Artist] = d.Artists.GetValueOrDefault(M.Artist) + 1;
            var song = M.Artist + " — " + M.Title;
            int s = d.Songs[song] = d.Songs.GetValueOrDefault(song) + 1;
            if (s == 30) d.Tracks++;   // послушали полминуты — трек засчитан
            _dirty = true;
        }

        public sealed record Sum(int Seconds, int Tracks, int Streak, int[] Week, int BestHour, List<(string Name, int Sec)> Artists, List<(string Name, int Sec)> Songs);

        /// <summary>Итоги за последние дни; Week — минуты за семь дней, сегодня последний.</summary>
        public Sum Total(int days) => Total(_box.Days, days, DateTime.Today);

        internal static Sum Total(IReadOnlyList<ListenDay> all, int days, DateTime today)
        {
            var from = today.AddDays(1 - days).ToString("yyyy-MM-dd");
            var part = all.Where(d => string.CompareOrdinal(d.Day, from) >= 0).ToList();
            static List<(string, int)> Top(IEnumerable<Dictionary<string, int>> maps) =>
                maps.SelectMany(m => m).GroupBy(p => p.Key).Select(g => (g.Key, g.Sum(x => x.Value))).OrderByDescending(x => x.Item2).Take(10).ToList();
            var by = all.GroupBy(d => d.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.Seconds));
            int Sec(int back) => by.GetValueOrDefault(today.AddDays(-back).ToString("yyyy-MM-dd"));
            int streak = 0, start = Sec(0) >= 300 ? 0 : 1;      // сегодня ещё не слушали — серия не сгорела
            while (Sec(start + streak) >= 300) streak++;
            var hours = new int[24];
            foreach (var d in part) for (int h = 0; h < 24; h++) hours[h] += d.Hours[h];
            int best = hours.Max() == 0 ? -1 : Array.IndexOf(hours, hours.Max());
            return new Sum(part.Sum(d => d.Seconds), part.Sum(d => d.Tracks), streak, Enumerable.Range(0, 7).Select(i => Sec(6 - i) / 60).ToArray(), best,
                Top(part.Select(d => d.Artists)), Top(part.Select(d => d.Songs)));
        }

        public void Forget() { _box.Days.Clear(); _dirty = true; Save(); }

        public void Save()
        {
            _saved = DateTime.Now;
            if (!_dirty) return;
            _dirty = false;
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_box));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e) { Log.Error(e); }
        }
    }

    /// <summary>Справка о песне из открытого каталога Deezer (без ключа): альбом, год, темп, хиты исполнителя и похожие.</summary>
    public static class SongInfo
    {
        public sealed record Card(string Album, string Year, int Bpm, string Artist, long Fans, List<string> Top, List<string> Similar);

        static readonly Dictionary<string, Card> Seen = new();

        public static async Task<Card> Find(string title, string artist)
        {
            var key = title + "|" + artist;
            if (Seen.TryGetValue(key, out var have)) return have;
            string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "[\"()\\[\\]]", " ").Trim();
            async Task<JsonDocument> Get(string path) => await Integrations.GetJson("https://api.deezer.com/" + path);

            var q = $"artist:\"{Clean(artist)}\" track:\"{Clean(title)}\"";
            JsonElement hit = default;
            foreach (var ask in new[] { q, Clean(artist) + " " + Clean(title) })
            {
                using var found = await Get("search?limit=1&q=" + Uri.EscapeDataString(ask));
                if (found.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0) { hit = data[0].Clone(); break; }
            }
            Card card = null;
            if (hit.ValueKind == JsonValueKind.Object)
            {
                long id = hit.GetProperty("id").GetInt64(), who = hit.GetProperty("artist").GetProperty("id").GetInt64();
                var track = Get("track/" + id); var man = Get("artist/" + who); var top = Get($"artist/{who}/top?limit=5"); var near = Get($"artist/{who}/related?limit=6");
                await Task.WhenAll(track, man, top, near);
                using var t = track.Result; using var a = man.Result; using var h = top.Result; using var r = near.Result;
                static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                static List<string> Names(JsonElement e, string n) => e.TryGetProperty("data", out var d) ? d.EnumerateArray().Select(x => S(x, n)).Where(x => x != "").ToList() : new();
                var date = S(t.RootElement, "release_date");
                card = new Card(t.RootElement.TryGetProperty("album", out var al) ? S(al, "title") : "", date.Length >= 4 ? date[..4] : "",
                    t.RootElement.TryGetProperty("bpm", out var b) && b.ValueKind == JsonValueKind.Number ? (int)Math.Round(b.GetDouble()) : 0,
                    S(a.RootElement, "name"), a.RootElement.TryGetProperty("nb_fan", out var f) && f.ValueKind == JsonValueKind.Number ? f.GetInt64() : 0,
                    Names(h.RootElement, "title"), Names(r.RootElement, "name"));
            }
            if (Seen.Count > 60) Seen.Clear();
            return Seen[key] = card;
        }
    }
}
