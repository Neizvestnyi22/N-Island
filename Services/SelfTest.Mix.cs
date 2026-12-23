using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Музыка, клип или видео; списки песен; настоящий поиск, если есть сеть.</summary>
        static async Task<int> MixTest(string file)
        {
            var log = new StringBuilder();
            bool ok = true;
            void Is(string what, string got, string want)
            {
                bool good = got == want;
                ok &= good;
                log.AppendLine($"{(good ? "ok " : "BAD")} {what} → {got}{(good ? "" : $"  (ждал {want})")}");
            }

            const string Web = "chrome.exe", Yt = "YouTube";
            foreach (var (want, s) in new (MediaKind, MediaKinds.Signs)[]
            {
                (MediaKind.Clip, new(Web, Yt, "KALUSH - Stefania (Official Video)", "KalushOfficial", "", 190, true)),
                (MediaKind.Clip, new(Web, Yt, "The Weeknd - Blinding Lights (Official Video)", "TheWeekndVEVO", "", 262)),
                (MediaKind.Clip, new(Web, Yt, "Океан Ельзи - Обійми (official video)", "Okean Elzy", "", 243)),
                (MediaKind.Clip, new(Web, Yt, "Rammstein - Deutschland (Official Video)", "Rammstein Official", "", 563)),
                (MediaKind.Clip, new(Web, Yt, "Imagine Dragons - Believer", "ImagineDragonsVEVO", "", 217)),
                (MediaKind.Clip, new(Web, Yt, "Скрябін - Люди як кораблі", "Скрябін", "", 231, true, Lyrics: true)),
                (MediaKind.Clip, new(Web, Yt, "Nirvana - Come As You Are (Live at Reading 1992)", "Nirvana", "", 215)),
                (MediaKind.Music, new(Web, Yt, "Blinding Lights", "The Weeknd - Topic", "After Hours", 200)),
                (MediaKind.Music, new(Web, Yt, "Billie Eilish - bad guy (Lyrics)", "SomeLyrics", "", 194, true)),
                (MediaKind.Music, new(Web, Yt, "The Weeknd - Blinding Lights (Official Audio)", "TheWeekndVEVO", "", 200)),
                (MediaKind.Music, new(Web, Yt, "2000s Rock Anthems | Linkin Park, Green Day, Coldplay & More", "The Pulse Music", "", 5809, true, Songs: true)),
                (MediaKind.Music, new(Web, Yt, "Лучшие песни 2026 | Сборник", "Музыка для души", "", 7200, true)),
                (MediaKind.Music, new(Web, Yt, "lofi hip hop radio - beats to relax/study to", "Lofi Girl", "", 0, true)),
                (MediaKind.Music, new(Web, Yt, "Deep House Mix 2026", "Club", "", 3700)),
                (MediaKind.Music, new(Web, "SoundCloud", "Night drive", "dj someone", "", 340)),
                (MediaKind.Music, new(Web, "Spotify", "Song", "Artist", "", 200)),
                (MediaKind.Music, new("Spotify.exe", null, "How to Save a Life", "The Fray", "How to Save a Life", 262)),
                (MediaKind.Music, new("AIMP.exe", null, "track01.mp3", "")),
                (MediaKind.Music, new("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", null, "Песня", "Группа", "Альбом", 200, false)),
                (MediaKind.Video, new("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", null, "Dune.2021.1080p.BluRay.mkv", "", "", 9300, true)),
                (MediaKind.Video, new("vlc.exe", null, "The.Office.S02E05.720p.mkv", "", "", 1300)),
                (MediaKind.Video, new(Web, Yt, "Обзор iPhone 18 Pro — стоит ли брать?", "Wylsacom", "", 1130, true)),
                (MediaKind.Video, new(Web, Yt, "Як зробити полицю власноруч", "Майстерня", "", 640, true)),
                (MediaKind.Video, new(Web, Yt, "Minecraft - выживание #12", "Игрок", "", 1800, true)),
                (MediaKind.Video, new(Web, Yt, "I Spent 100 Days In A Nuclear Bunker", "MrBeast", "", 1500, true)),
                (MediaKind.Video, new(Web, Yt, "Why do we dream? - Amy Adkins", "TED-Ed", "", 338, true)),
                (MediaKind.Video, new(Web, Yt, "Dune: Part Three | Official Trailer", "Warner Bros.", "", 168, true)),
                (MediaKind.Video, new(Web, "Twitch", "just chatting", "streamer")),
                (MediaKind.Video, new(Web, "Netflix", "Stranger Things", "")),
                (MediaKind.Video, new(Web, null, "Лекция 4. Интегралы", "", "", 5400, true)),
            })
            {
                var (k, score) = MediaKinds.Guess(s);
                Is($"{s.Title} [{s.Artist}] {score}", k.ToString(), want.ToString());
            }

            string Show(System.Collections.Generic.List<MixTrack> l) => string.Join("; ", l.Select(t => $"{t.Start:0}-{t.End:0} {t.Line}"));
            void List(string what, string text, double total, string want)
            {
                var l = Tracklist.Parse(text, total);
                if (Tracklist.Songs(l, true)) Tracklist.Sides(l, "");
                Is(what, Show(l), want);
            }
            List("время слева", "Треклист:\n00:00 Кино - Группа крови\n04:45 Кино - Звезда по имени Солнце\n08:30 ДДТ - Что такое осень\n\nПодписывайся!", 800, "0-285 Кино — Группа крови; 285-510 Кино — Звезда по имени Солнце; 510-800 ДДТ — Что такое осень");
            List("номера и скобки", "1. Muse - Uprising [00:00]\n2. Muse - Hysteria [05:04]\n3. Coldplay - Yellow [1:08:51]", 4400, "0-304 Muse — Uprising; 304-4131 Muse — Hysteria; 4131-4400 Coldplay — Yellow");
            List("песня раньше исполнителя", "Californication — Red Hot Chili Peppers (0:00)\nOtherside — Red Hot Chili Peppers (5:20)\nWith or Without You — U2 (9:40)\nOne — U2 (14:30)", 1100, "0-320 Red Hot Chili Peppers — Californication; 320-580 Red Hot Chili Peppers — Otherside; 580-870 U2 — With or Without You; 870-1100 U2 — One");
            List("начало и конец", "00:00 - 03:10 Song One\n03:10 - 06:40 Song Two\n06:40 - 10:00 Song Three", 600, "0-190 Song One; 190-400 Song Two; 400-600 Song Three");
            List("время отдельной строкой", "0:00\nПервая\n3:20\nВторая\n7:05\nТретья", 600, "0-200 Первая; 200-425 Вторая; 425-600 Третья");
            List("название над временем", "Первая\n0:00\nВторая\n3:20\nТретья\n7:05", 600, "0-200 Первая; 200-425 Вторая; 425-600 Третья");
            Is("мусор", Show(Tracklist.Parse("Стрим сегодня в 19:30, приходите!", 600)), "");
            var topics = Tracklist.Parse("00:00 Вступление\n00:20 Кто мы\n12:00 Производные\n14:00 Примеры\n40:00 Итоги", 3000);
            Is("лекция — не песни", Tracklist.Songs(topics).ToString(), "False");

            foreach (var (url, want) in new[]
            {
                ("youtube.com/watch?v=dQw4w9WgXcQ&list=RDabc&index=3&pp=xyz", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"),
                ("https://youtu.be/dQw4w9WgXcQ?si=abc", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"),
                ("music.youtube.com/watch?v=dQw4w9WgXcQ", "https://music.youtube.com/watch?v=dQw4w9WgXcQ"),
                ("https://soundcloud.com/a/b?utm_source=x", "https://soundcloud.com/a/b"),
                ("https://www.youtube.com/", null), ("open.spotify.com/playlist/1", null), ("file:///C:/a.mp4", null), ("https://user:pass@site.com/v", null),
            }) Is(url, MediaLink.Clean(url), want);

            var shifted = MediaService.Shift(new() { new(TimeSpan.FromSeconds(5), "а"), new(TimeSpan.FromSeconds(50), "б"), new(TimeSpan.FromSeconds(300), "поздно") }, 600, 800);
            Is("сдвиг строк", string.Join(" ", shifted.Select(l => l.Time.TotalSeconds + l.Text)), "605а 650б");

            try
            {
                foreach (var (id, title, who, sec) in new[] { ((string)null, "2000s Rock Anthems \U0001f3b8 | Linkin Park, Green Day, Coldplay & More", "The Pulse Music", 5809.0), ("hK-dNogts54", "Classic Rock Songs 70's 80's 90's Playlist", "EPIC ROCK CLASSICS", 6389.0) })
                {
                    var l = await Tracklist.Find(id, title, who, sec);
                    log.AppendLine($"сеть: {l?.VideoId} песен {l?.Tracks.Count} songs={l?.Songs}  " + string.Join("; ", (l?.Tracks ?? new()).Take(4).Select(t => t.Line)));
                    if (l is not { Songs: true }) continue;
                    foreach (var t in l.Tracks.Skip(1).Take(3))
                    {
                        var r = await LyricsService.Get(t.Title, t.Artist, "", TimeSpan.FromSeconds(t.End - t.Start));
                        log.AppendLine($"   текст «{t.Line}»: {(r == null ? "нет" : $"{r.Lines.Count} строк, синхр. {r.Synced}/{r.Loose}, {r.Source}")}");
                    }
                }
            }
            catch (Exception e) { log.AppendLine("сеть: " + e.Message); }
            File.WriteAllText(file, log.ToString());
            return ok ? 0 : 1;
        }
    }
}
