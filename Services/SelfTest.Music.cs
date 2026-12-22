using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NIsland.Services
{
    /// <summary>Самопроверка музыки: названия с разных сайтов, узнавание сайта, живость источников текста.</summary>
    static partial class SelfTest
    {
        static async Task<int> SyncTest(string file)
        {
            var log = new StringBuilder();
            bool ok = true;
            void Is(string what, string got, string want)
            {
                bool good = got == want;
                ok &= good;
                log.AppendLine($"{(good ? "ok  " : "BAD ")} {what} → {got ?? "нет"}{(good ? "" : $"   (ждали {want ?? "нет"})")}");
            }

            foreach (var (t, a, sure, want) in new[]
            {
                ("KALUSH - Stefania (Official Video)", "KalushOfficial", false, "KALUSH / Stefania"),
                ("Blinding Lights", "The Weeknd - Topic", false, "The Weeknd / Blinding Lights"),
                ("The Weeknd - Blinding Lights (Official Audio)", "TheWeekndVEVO", false, "The Weeknd / Blinding Lights"),
                ("Обзор ноутбука - вторая часть", "Техника", false, "Техника / Обзор ноутбука - вторая часть"),
                ("Скриптонит - Вечеринка", "Musica36", true, "Скриптонит / Вечеринка"),
                ("Как приготовить борщ", "Кухня", false, "Кухня / Как приготовить борщ"),
            })
            {
                var n = LyricsService.Nice(t, a, sure);
                Is(t, n.Artist + " / " + n.Title, want);
            }

            foreach (var (w, t, want) in new[]
            {
                ("(3) KALUSH - Stefania (Official Video) - YouTube - Google Chrome", "KALUSH - Stefania (Official Video)", "YouTube"),
                ("Stefania - YouTube Music", "Stefania", "YouTube Music"),
                ("Как YouTube изменил мир — Rutube - Opera", "Как YouTube изменил мир", "RUTUBE"),
                ("Stream Night by Someone | Listen on SoundCloud — Mozilla Firefox", "Night", "SoundCloud"),
                ("Песня — Яндекс Музыка", "Песня", "Яндекс Музыка"),
                ("Новости дня - Google Chrome", "Новости дня", null),
            }) Is(w, MediaSites.FromWindow(w, t), want);

            var checks = await Task.WhenAll(LyricsService.Sources.Select(async s => (s.Name, Res: await LyricsService.Check(s.Key))));
            foreach (var (name, res) in checks) log.AppendLine($"{(res.Ok ? "ok  " : "нет ")} источник {name}: {res.Text}");
            var found = await LyricsService.FindByWords("перемен требуют наши сердца");
            ok &= found.Count > 0;
            log.AppendLine("по словам: " + string.Join("; ", found.Take(3).Select(f => f.Artist + " — " + f.Title)));
            File.WriteAllText(file, (ok ? "OK\n" : "ЕСТЬ ОШИБКИ\n") + log);
            return ok ? 0 : 1;
        }
    }
}
