using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Что именно играет: музыка, клип или видео; песни внутри сборника; ссылка и «Сохранённое».</summary>
    public sealed partial class MediaService
    {
        bool? _appVideo;
        bool _songFound, _mixSearch;
        string _mixTitle = "", _mixArtist = "";

        public MediaKind Kind { get; private set; }
        /// <summary>Страница записи, если её удалось узнать.</summary>
        public string Url { get; private set; }
        /// <summary>Песни сборника или главы видео; null — их нет.</summary>
        public IReadOnlyList<MixTrack> Tracks { get; private set; }
        public bool TracksAreSongs { get; private set; }
        public int TrackIndex { get; private set; } = -1;
        public MixTrack Track => Tracks != null && TrackIndex >= 0 && TrackIndex < Tracks.Count ? Tracks[TrackIndex] : null;
        MixTrack Song => TracksAreSongs ? Track : null;
        /// <summary>Название всей записи, пока на экране — песня из неё.</summary>
        public string MixTitle => Song == null ? null : _mixTitle;

        void ResetMix()
        {
            Tracks = null; TracksAreSongs = false; TrackIndex = -1; Url = null; _songFound = false; _mixSearch = false; _mixTitle = _mixArtist = "";
        }

        // ---------------- музыка, клип или видео ----------------

        string KindKey => (Site ?? AppName) + "|" + (_rawArtist != "" ? _rawArtist : _rawTitle);
        /// <summary>Человек сам сказал, что это.</summary>
        public bool KindFixed => Store.Data.MediaKinds.ContainsKey(KindKey);

        void Classify()
        {
            var was = Kind;
            Kind = Store.Data.MediaKinds.TryGetValue(KindKey, out var own) && Enum.TryParse<MediaKind>(own, out var k) ? k
                 : MediaKinds.Guess(new(AppId, Site, _rawTitle, _rawArtist, Album, _appDuration.TotalSeconds, _appVideo, _songFound, TracksAreSongs)).Kind;
            if (Kind != was) Changed?.Invoke();
        }

        /// <summary>Поправить: запоминается для этого канала или исполнителя.</summary>
        public void SetKind(MediaKind k)
        {
            var map = Store.Data.MediaKinds;
            map[KindKey] = k.ToString();
            while (map.Count > 400) map.Remove(map.Keys.First());
            Store.SaveData();
            Classify();
            if (Lyrics == null && k != MediaKind.Video) ReloadLyrics();
        }

        /// <summary>Обычное видео: текст песни искать незачем.</summary>
        bool PlainVideo => Kind == MediaKind.Video && (KindFixed || MediaKinds.Guess(new(AppId, Site, _rawTitle, _rawArtist, Album, _appDuration.TotalSeconds, _appVideo)).Song <= -3);

        // ---------------- песни в сборнике ----------------

        async Task FindMix(string key)
        {
            if (!Store.Settings.MixTracks || _demo || SelfTest.Dry) return;
            // название есть сразу, а длительность приходит следом
            for (int i = 0; i < 16 && _appDuration.TotalSeconds < 1; i++) { await Task.Delay(500); if (key != Key) return; }
            double sec = _appDuration.TotalSeconds;
            bool mix = MediaKinds.IsMix(_rawTitle, sec), tube = Site is "YouTube" or null && FromBrowser;
            // короткую песню на куски не режем; у видео на YouTube берём главы, в остальных местах ищем только сборники
            if (!(mix || tube && sec >= 10 * 60)) return;
            if (!FromBrowser && MediaKinds.Guess(new(AppId, null, _rawTitle, _rawArtist)).Song >= 9 && !mix) return;
            _mixSearch = mix;
            try
            {
                Url ??= FromBrowser ? await MediaLink.FromWindow(_rawTitle) : null;
                if (key != Key) return;
                var list = await Tracklist.Find(MediaLink.VideoId(Url), _rawTitle, _rawArtist, sec);
                if (key != Key) return;
                if (list?.VideoId != null && FromBrowser && Site is "YouTube" or null) Url ??= "https://www.youtube.com/watch?v=" + list.VideoId;
                if (list is { Tracks.Count: > 2 })
                {
                    _mixTitle = Title; _mixArtist = Artist;
                    Tracks = list.Tracks; TracksAreSongs = list.Songs;
                    Classify();
                    FollowMix();
                    Changed?.Invoke();
                }
            }
            catch (Exception e) { Log.Info("mix: " + e.Message); }
            finally
            {
                if (key == Key && _mixSearch) { _mixSearch = false; if (Song == null) _ = LoadLyrics(); }
            }
        }

        /// <summary>Какая песня идёт сейчас. Вызывается вместе с проверкой строк, поэтому работает и после перемотки.</summary>
        void FollowMix()
        {
            if (Tracks == null) return;
            double at = Position.TotalSeconds + 0.05;
            int i = TrackIndex;
            if (i < 0 || at < Tracks[i].Start || at >= Tracks[i].End)
                for (i = Tracks.Count - 1; i >= 0 && Tracks[i].Start > at; i--) { }
            if (i != TrackIndex)
            {
                TrackIndex = i;
                if (TracksAreSongs)
                {
                    bool blank = Track == null || Tracklist.Blank(Track);
                    Title = blank ? _mixTitle : Track.Title;
                    Artist = blank ? _mixArtist : Track.Artist != "" ? Track.Artist : _mixArtist;
                    if (!blank && IsPlaying) AddHistory();
                    TrackChanged?.Invoke();
                    _ = LoadLyrics();
                }
                Changed?.Invoke();
            }
            // текст следующей песни готовим заранее: переход в сборнике мгновенный
            if (TracksAreSongs && IsPlaying && i + 1 < Tracks.Count && Tracks[i + 1].Start - at < 25 && _ahead != i + 1) { _ahead = i + 1; _ = SongLyrics(Tracks[i + 1]); }
        }
        int _ahead = -1;

        async Task<LyricsResult> SongLyrics(MixTrack t)
        {
            if (Tracklist.Blank(t)) return null;
            var len = TimeSpan.FromSeconds(Math.Max(0, t.End - t.Start));
            if (t.Artist != "")
            {
                var r = await LyricsService.Get(t.Title, t.Artist, "", len);
                // в этой строке название и исполнитель могли стоять наоборот
                if (r?.Lines is { Count: > 0 }) return r;
                var back = await LyricsService.Get(t.Artist, t.Title, "", len);
                if (back?.Lines is not { Count: > 0 }) return r ?? back;
                (t.Title, t.Artist) = (t.Artist, t.Title);
                if (t == Song) { Title = t.Title; Artist = t.Artist; Changed?.Invoke(); }
                return back;
            }
            var own = await LyricsService.Get(t.Title, _mixArtist, "", len);
            if (own?.Lines is { Count: > 0 }) return own;
            // исполнитель неизвестен: по одному названию нашлась бы чужая песня, верим только совпавшей длительности
            var guess = await LyricsService.Get(t.Title, "", "", len);
            return guess is { Synced: true } ? guess : null;
        }

        /// <summary>Время строк — от начала записи, а не песни: перемотка и заливка работают как обычно.</summary>
        internal static List<LyricLine> Shift(List<LyricLine> lines, double start, double end)
        {
            var by = TimeSpan.FromSeconds(start);
            var res = lines.Where(l => (l.Time + by).TotalSeconds < end || end <= start)
                .Select(l => new LyricLine(l.Time + by, l.Text, l.Words?.Select(w => new LyricWord(w.Start + by, w.End + by, w.Text)).ToList())).ToList();
            return res.Count > 0 ? res : null;
        }

        /// <summary>На песню вперёд или назад внутри записи.</summary>
        public bool StepTrack(int dir)
        {
            if (Tracks == null || !CanSeek) return false;
            // как в плеере: «назад» в середине песни возвращает к её началу
            int i = dir < 0 && Track != null && Position.TotalSeconds - Track.Start > 4 ? TrackIndex : TrackIndex + dir;
            if (i < 0 || i >= Tracks.Count) return false;
            Seek(TimeSpan.FromSeconds(Tracks[i].Start + 0.1));
            return true;
        }

        /// <summary>Для снимков экрана: NISLAND_SHOOT_MUSIC = mix, clip или video.</summary>
        void DemoKind()
        {
            var what = Environment.GetEnvironmentVariable("NISLAND_SHOOT_MUSIC");
            if (what is not ("mix" or "clip" or "video")) return;
            AppId = "chrome.exe"; Site = "YouTube";
            foreach (var (t, a, k, f) in new[] { ("Собираю компьютер с нуля: полный разбор", "Канал о технике", "Video", null), ("Северный ветер", "Тихий океан", "Music", "Лучшие песни для вечера, 2 часа музыки"), ("Маяк", "Полярный день", "Clip", (string)null) })
                Store.Data.Favorites.Add(new PlayedItem { Title = I18n.T(t), Artist = I18n.T(a), Kind = k, From = f == null ? null : I18n.T(f), Site = "YouTube", Url = "https://www.youtube.com/watch?v=00000000000" });
            Kind = what == "mix" ? MediaKind.Music : what == "clip" ? MediaKind.Clip : MediaKind.Video;
            if (what == "clip") { Art = Scenery.Get("silk|#0F1B2E,#2D5A8C,#59B7FF,#C2F0FF", 640, 360); return; }
            string[] names = what == "mix" ? new[] { "Северный ветер", "Ночной трамвай", "Соль на губах", "Вчерашний дождь", "Маяк", "Дорога домой" } : new[] { "Вступление", "Что понадобится", "Собираем корпус", "Первое включение", "Итоги" };
            double len = what == "mix" ? 215 : 190;
            _appDuration = TimeSpan.FromSeconds(names.Length * len);
            Tracks = names.Select((n, i) => new MixTrack { Start = i * len, End = (i + 1) * len, Title = I18n.T(n), Artist = what == "mix" ? I18n.T(i % 2 == 0 ? "Тихий океан" : "Полярный день") : "" }).ToList();
            _mixTitle = Title = I18n.T(what == "mix" ? "Лучшие песни для вечера, 2 часа музыки" : "Собираю компьютер с нуля: полный разбор"); _mixArtist = Artist = I18n.T("Канал о музыке");
            TracksAreSongs = what == "mix";
            TrackIndex = 0;
            if (TracksAreSongs) { Title = Tracks[0].Title; Artist = Tracks[0].Artist; }
            else Art = Scenery.Get("silk|#101418,#2E3A46,#9AA8B5,#F2F5F8", 640, 360);
        }

        // ---------------- ссылка и «Сохранённое» ----------------

        /// <summary>Узнать адрес: из окна браузера, а если вкладка спрятана — по точному совпадению на YouTube.</summary>
        public async Task<string> FindUrl()
        {
            if (Url != null || _demo) return Url;
            string key = Key;
            string url = FromBrowser ? await MediaLink.FromWindow(_rawTitle) : null;
            if (url == null && FromBrowser && Site is "YouTube" or null)
                try { if (await Tracklist.Lookup(_rawTitle, _rawArtist, _appDuration.TotalSeconds) is { } v) url = "https://www.youtube.com/watch?v=" + v.Id; }
                catch (Exception e) { Log.Info("link: " + e.Message); }
            if (key == Key && url != null) { Url = url; Changed?.Invoke(); }
            return url;
        }

        /// <summary>Показать окно, где это играет.</summary>
        public void ShowSource()
        {
            var key = _rawTitle.Length > 24 ? _rawTitle[..24] : _rawTitle;
            var wins = PcControl.ListWindows();
            var w = (key.Length > 2 ? wins.FirstOrDefault(x => (x.Title ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)) : null)
                 ?? (FromBrowser ? Browser.Windows().FirstOrDefault(x => Browser.NameOf(x.Process) == AppName) : wins.FirstOrDefault(x => !string.IsNullOrEmpty(x.Process) && (AppId ?? "").Contains(x.Process, StringComparison.OrdinalIgnoreCase)));
            if (w != null) PcControl.Focus(w.Handle);
        }

        static string ArtDir => Path.Combine(Store.Dir, "saved");
        public static string ArtOf(PlayedItem it) => string.IsNullOrEmpty(it?.Art) ? null : Path.Combine(ArtDir, Path.GetFileName(it.Art));

        async void Remember(PlayedItem it)
        {
            it.Site = SourceName; it.Kind = Kind.ToString(); it.From = MixTitle;
            // видео — с того места, где нажали сердечко: удобно досмотреть потом
            double at = Song?.Start ?? (Kind == MediaKind.Video ? Position.TotalSeconds : 0);
            try
            {
                if (Art is { } art)
                {
                    var name = Guid.NewGuid().ToString("N")[..12] + ".jpg";
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(ArtDir);
                        double k = Math.Min(1, 160.0 / Math.Max(1, art.PixelHeight));
                        var small = new TransformedBitmap(art, new System.Windows.Media.ScaleTransform(k, k));
                        var enc = new JpegBitmapEncoder { QualityLevel = 85, Frames = { BitmapFrame.Create(small) } };
                        using var f = File.Create(Path.Combine(ArtDir, name));
                        enc.Save(f);
                    });
                    it.Art = name;
                }
            }
            catch (Exception e) { Log.Info("saved art: " + e.Message); }
            try { it.Url = MediaLink.At(await FindUrl(), at); } catch (Exception e) { Log.Info("link: " + e.Message); }
            Store.SaveData();
            Changed?.Invoke();
        }

        public static void Forget(PlayedItem it)
        {
            Store.Data.Favorites.Remove(it);
            Store.SaveData();
            try { if (ArtOf(it) is string f && File.Exists(f)) File.Delete(f); } catch { }
        }

        /// <summary>Открыть сохранённое: по ссылке, а без неё — поиском.</summary>
        public static void Open(PlayedItem it) =>
            SystemService.OpenWeb(it.Url ?? "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(it.Line));
    }
}
