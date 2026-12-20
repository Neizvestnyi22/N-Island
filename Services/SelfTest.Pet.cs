using System;
using System.IO;
using System.Linq;
using System.Text;
using NIsland.Controls;
using NIsland.Core;

namespace NIsland.Services
{
    internal static partial class SelfTest
    {
        /// <summary>Жизнь персонажа: задания, награды, дневник, игры, подарок, наряды, испорченный файл. Данные — только в памяти.</summary>
        static int PetLife(string output)
        {
            var sb = new StringBuilder();
            int bad = 0;
            void Ok(bool ok, string what) { if (!ok) { bad++; sb.AppendLine("PROBLEM: " + what); } }
            Store.Data.Pet = Pet.Fix(new PetState { Fed = 4, Petted = 2, Xp = 10 });
            Ok(Pet.Total("feed") == 4, "старые счётчики не перенесены");
            int news = 0; string said = null;
            Action<string> on = t => { news++; said = t; };
            Pet.News += on;
            var st = Pet.State;

            var q = Pet.Quests();
            Ok(q.Count == 3 && q.Select(x => x.Key).Distinct().Count() == 3, "заданий не три");
            Ok(Pet.Quests().Select(x => x.Key).SequenceEqual(q.Select(x => x.Key)), "задания меняются в течение дня");
            foreach (var f in Pet.Foods) { st.Food = 10; Ok(!string.IsNullOrEmpty(Pet.Feed(f.Key)), "молчит на " + f.Key); }
            Ok(Pet.Has(Pet.Badges.First(b => b.Key == "gourmet")), "«Гурман» не выдан");
            st.Food = 10; Pet.Feed("нет такого");
            int win = 0, draw = 0, lose = 0;
            for (int i = 0; i < 300; i++)
            {
                var (mood, text, w) = Pet.Rps(i % 3);
                int his = Array.FindIndex(Pet.Hands, h => h.Key == mood), want = his == i % 3 ? 0 : (i % 3, his) is (0, 1) or (1, 2) or (2, 0) ? 1 : -1;
                Ok(w == want && text.Length > 0, $"КНБ: {i % 3} против {his} = {w}");
                if (w > 0) win++; else if (w == 0) draw++; else lose++;
            }
            Ok(win > 60 && draw > 60 && lose > 60, $"КНБ нечестная: {win}/{draw}/{lose}");
            Ok(Pet.Rps(99).Win is >= -1 and <= 1, "КНБ: чужой номер");
            int hit = 0;
            for (int i = 0; i < 300; i++) { Pet.PawHide(); Ok(Pet.PawWaiting, "монетка не спрятана"); if (Pet.PawPick(i % 2 == 0).Win > 0) hit++; Ok(!Pet.PawWaiting, "монетка не показана"); }
            Ok(hit is > 100 and < 200, $"монетка нечестная: {hit}");
            Pet.PawStop();
            foreach (var t in Mascot.Tricks) { st.Energy = 50; Ok(Pet.Trick(t.Key).Contains(t.Name), "трюк " + t.Key); Ok(Mascot.MoodNames.Any(m => m.Key == t.Key), "нет настроения " + t.Key); }
            Ok(Pet.Has(Pet.Badges.First(b => b.Key == "tricks")), "«Полная программа» не выдана");
            st.Energy = 1; Pet.Trick(); st.Energy = 60;
            Ok(Pet.GiftReady, "подарок не готов"); int xp = st.Xp; Pet.Gift(); Ok(st.Xp >= xp + 10 && !Pet.GiftReady, "подарок не выдан"); xp = st.Xp; Pet.Gift(); Ok(st.Xp == xp, "подарок выдан дважды");
            foreach (var what in new[] { "stroke", "star", "win", "trick", "talk", "dress", "nap", "play", "photo", "water", "pomodoro", "todo", "song", "feed" }) Pet.Did(what, 20);
            Ok(Pet.Quests().All(x => x.Have >= x.Goal) && st.Done.Count == 3, "задания не засчитаны");
            int was = Pet.Total("quest"); Pet.Did("feed", 50); Ok(Pet.Total("quest") == was, "задание засчитано дважды");
            st.Day = DateTime.Today.AddDays(-1);
            Ok(Pet.Quests().All(x => x.Have == 0) && st.Done.Count == 0, "новый день не начался");
            var s = Store.Settings; var keep = (s.MascotHat, s.MascotGlasses, s.MascotNeck, s.MascotPattern, s.MascotPatternColor);
            for (int i = 0; i < 80; i++)
            {
                Pet.DressUp();
                Ok(s.MascotHat != "none" || s.MascotGlasses != "none" || s.MascotNeck != "none" || s.MascotPattern != "none", "пустой наряд");
                Ok(Mascot.Hats.Any(x => x.Key == s.MascotHat) && Mascot.Glasses.Any(x => x.Key == s.MascotGlasses) && Mascot.Necks.Any(x => x.Key == s.MascotNeck) && Mascot.Patterns.Any(x => x.Key == s.MascotPattern), "наряд не из списка");
            }
            (s.MascotHat, s.MascotGlasses, s.MascotNeck, s.MascotPattern, s.MascotPatternColor) = keep;
            for (int i = 0; i < 200; i++) { var t = Pet.Talk(); Ok(!string.IsNullOrEmpty(t) && Mascot.MoodNames.Any(m => m.Key == Pet.TalkMood(t)), "разговор: " + t); }
            Ok(st.Diary.Count is > 0 and <= 60, $"дневник: {st.Diary.Count}");
            Ok(news > 10 && said != null, "нет новостей");

            // год вместе: день рождения празднуется один раз
            st.Born = DateTime.Now.AddYears(-1); st.PartyDay = default; st.Last = DateTime.Now.AddMinutes(-5); news = 0;
            Pet.Tick(); Ok(Pet.Birthday && news == 1, "день рождения не замечен"); st.Last = DateTime.Now.AddMinutes(-5); Pet.Tick(); Ok(news == 1, "день рождения дважды");

            // данные правили руками или обрезали
            var broken = Pet.Fix(System.Text.Json.JsonSerializer.Deserialize<PetState>("{\"Total\":null,\"Today\":null,\"Quests\":null,\"Done\":null,\"Badges\":null,\"Diary\":[null,{\"Text\":null}],\"Food\":9999,\"Xp\":-5}"));
            Store.Data.Pet = broken;
            Pet.Did("feed"); Pet.Quests(); Pet.Visit();
            Ok(broken.Food <= 100 && broken.Diary.All(n => n?.Text != null), "испорченные данные");
            broken.Quests = new() { "нет такого" }; Ok(Pet.Quests().Count == 0, "неизвестное задание");
            Pet.News -= on;
            sb.AppendLine($"rps {win}/{draw}/{lose} paw {hit}/300 badges {st.Badges.Count}/{Pet.Badges.Length} diary {st.Diary.Count} bad={bad}");
            File.WriteAllText(output, sb.ToString());
            return bad == 0 ? 0 : 1;
        }
    }
}
