using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace NIsland.Services
{
    /// <summary>Что играет: просто музыка, песня с видео или обычное видео.</summary>
    public enum MediaKind { Music, Clip, Video }

    /// <summary>
    /// Отличает музыку от видео по тому, что и так известно: приложение, сайт, название, канал, длительность, нашёлся ли текст песни.
    /// Ни один признак не решает в одиночку — баллы складываются. Ошиблись — человек поправляет один раз, и для этого канала так и останется.
    /// </summary>
    public static class MediaKinds
    {
        public sealed record Signs(string App, string Site, string Title, string Artist, string Album = "", double Seconds = 0, bool? AppSaysVideo = null, bool Lyrics = false, bool Songs = false, bool Picture = true);

        static Regex Rx(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly string[] MusicSites = { "YouTube Music", "SoundCloud", "Spotify", "Яндекс Музыка", "Apple Music", "Deezer", "TIDAL", "Bandcamp" };
        static readonly string[] VideoSites = { "Netflix", "MEGOGO", "Twitch" };
        static readonly Regex MusicApps = Rx(@"spotify|yandex\.?music|applemusic|itunes|deezer|tidal|soundcloud|aimp|foobar|musicbee|winamp|qobuz|amazonmusic|audacious|clementine|strawberry");
        static readonly Regex VideoApps = Rx(@"netflix|megogo|zunevideo|primevideo|disney|kodi|stremio|plex|twitch|kyivstar|sweet\.?tv");

        /// <summary>Это песня с картинкой.</summary>
        static readonly Regex ClipMark = Rx(@"official (music |hd |4k )?video|music video|\bm/?v\b|\bклип\b|кліп|премьера клипа|прем.єра кліпу|official clip|live (at|from|in|session|performance)|\(live\)|концерт|dance practice|караоке|karaoke");
        /// <summary>Это песня, а картинка для вида.</summary>
        static readonly Regex AudioMark = Rx(@"official audio|\baudio\b|lyrics?\b|visuali[sz]er|текст песни|\baudio only|slowed|reverb|sped up|nightcore|bass ?boost|\bremix\b|\bминус\b|instrumental|\bprod\b|премьера (трека|песни)|прем.єра (треку|пісні)");
        /// <summary>Сборник песен.</summary>
        public static readonly Regex MixMark = Rx(@"\b(mega|dj|video|club|party|deep house|house|techno|chill|rock|pop|jazz|summer|winter|workout|gym|phonk|love|dance)?\s*mix\b|mixtape|playlist|compilation|best of|greatest hits|top \d+ (songs|hits|tracks)|\bhits\b|full album|\blo-?fi\b|сборник|збірк|збірник|плейлист|подборка|добірка|хит[ыо]|хіти|лучшие песни|найкращі пісні|полный альбом|музыка для|музика для|music (for|to)|hours? of|dj set|радио|radio");
        static readonly Regex VideoMark = Rx(@"обзор|огляд|\breview\b|серия|серія|\bсезон|\bepisode\b|\bs\d+ ?e\d+\b|\bep\.? ?\d+|подкаст|podcast|трейлер|trailer|teaser|тизер|how to|как (сделать|я|мы|устан|найти|выбрать|правильно)|як (зробити|я|ми|встанов)|tutorial|туториал|\bурок\b|lesson|лекци|лекція|lecture|\bcourse\b|gameplay|прохождени|проходженн|walkthrough|let'?s play|летсплей|стрим|стрім|\bstream\b|vlog|влог|unboxing|распаковк|розпаковк|реакци|реакція|reaction|интервью|інтерв|interview|документальн|documentary|новост|новин|\bnews\b|фильм|фільм|\bmovie\b|мультфильм|мультфільм|explained|почему|чому|топ[- ]?\d+ (фактов|игр|мест|фільм)|vs\.? .+ (fight|match)|highlights|матч|обучени|навчанн|сравнени|порівнянн|minecraft|майнкрафт|roblox|fortnite|cs2|dota|#shorts|\bshorts\b");
        static readonly Regex Asking = Rx(@"^(why|how|what|who|when|can|is|are|do|does|почему|зачем|как|что|кто|чому|навіщо|як|що|хто)\b.*\?");
        static readonly Regex Dash = Rx(@"^.{1,60}\s[-–—]\s.{1,80}$");
        static readonly Regex VideoFile = Rx(@"\.(mkv|mp4|avi|mov|wmv|webm|m4v|ts|flv|mpg)$|\b(1080p|2160p|720p|web-?dl|blu-?ray|bdrip|webrip|hdrip|x26[45]|hevc)\b");
        static readonly Regex AudioFile = Rx(@"\.(mp3|flac|m4a|ogg|opus|wav|aac|wma|ape|alac)$");

        /// <summary>Похоже на сборник: длинная запись, в названии «mix», «плейлист», «best of»…</summary>
        public static bool IsMix(string title, double seconds) => (seconds == 0 || seconds >= 11 * 60) && MixMark.IsMatch(title ?? "");

        public static (MediaKind Kind, int Song) Guess(Signs s)
        {
            string title = s.Title ?? "", artist = s.Artist ?? "", app = s.App ?? "";
            bool browser = MediaService.IsBrowser(app);

            // места, где бывает только одно
            if (s.Site != null && MusicSites.Contains(s.Site) || !browser && MusicApps.IsMatch(app)) return (s.AppSaysVideo == true && !browser ? MediaKind.Clip : MediaKind.Music, 9);
            if (s.Site != null && VideoSites.Contains(s.Site) || !browser && VideoApps.IsMatch(app)) return (MediaKind.Video, -9);
            if (AudioFile.IsMatch(title)) return (MediaKind.Music, 9);

            int song = 0;
            bool topic = artist.EndsWith("- Topic", StringComparison.OrdinalIgnoreCase), vevo = artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase);
            if (topic || vevo) song += 6;
            if (ClipMark.IsMatch(title)) song += 4;
            bool still = AudioMark.IsMatch(title);
            if (still) song += 4;
            bool mix = IsMix(title, s.Seconds);
            if (mix) song += 4;
            if (s.Songs) song += 5;
            if (s.Lyrics) song += 4;
            if (!string.IsNullOrWhiteSpace(s.Album)) song += 3;
            if (Dash.IsMatch(title)) song += 2;
            if (VideoFile.IsMatch(title)) song -= 5;
            if (Asking.IsMatch(title)) song -= 3;
            if (VideoMark.IsMatch(title)) song -= mix ? 2 : 5;
            if (s.Seconds > 0)
            {
                if (s.Seconds is >= 90 and <= 480) song += 1;
                else if (s.Seconds < 60) song -= 1;
                else if (s.Seconds > 720 && !mix && !s.Songs) song -= 3;
            }
            // приложение знает точно, если это плеер, а не браузер: браузеры называют видео всё подряд
            if (s.AppSaysVideo is bool v && !browser) song += v ? -2 : 3;
            if (!browser && s.AppSaysVideo == null && artist != "" && title != "") song += 1;

            if (song < 3) return (MediaKind.Video, song);
            bool picture = browser ? !topic && !still && !mix && !s.Songs && s.Picture : s.AppSaysVideo == true || VideoFile.IsMatch(title);
            // у песни «- Topic» и у сборников на экране обложка, смотреть там нечего
            return (picture || ClipMark.IsMatch(title) && browser ? MediaKind.Clip : MediaKind.Music, song);
        }

        public static string Name(MediaKind k) => k switch { MediaKind.Music => "Музыка", MediaKind.Clip => "Клип", _ => "Видео" };
        public static string Glyph(MediaKind k) => k switch { MediaKind.Music => "\uE8D6", MediaKind.Clip => "\uE786", _ => "\uE714" };
    }
}
