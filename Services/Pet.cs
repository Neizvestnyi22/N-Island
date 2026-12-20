using System;
using System.Collections.Generic;
using System.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Что персонаж помнит о себе (data.json).</summary>
    public class PetState
    {
        public double Food { get; set; } = 80;
        public double Energy { get; set; } = 90;
        public double Joy { get; set; } = 80;
        public int Xp { get; set; }
        public DateTime Born { get; set; } = DateTime.Now;
        public DateTime Last { get; set; } = DateTime.Now;
        /// <summary>Уложили спать — до какого времени.</summary>
        public DateTime NapUntil { get; set; }
        public int Fed { get; set; }
        public int Played { get; set; }
        public int Petted { get; set; }
        public int Best { get; set; }
        /// <summary>День последней заботы и сколько дней подряд.</summary>
        public DateTime CareDay { get; set; }
        public int Streak { get; set; }
        // 2.8: счётчики за всё время и за день, задания, награды, дневник, подарок, праздник
        public Dictionary<string, int> Total { get; set; } = new();
        public Dictionary<string, int> Today { get; set; } = new();
        public DateTime Day { get; set; }
        public List<string> Quests { get; set; } = new();
        public List<string> Done { get; set; } = new();
        public List<string> Badges { get; set; } = new();
        public List<PetNote> Diary { get; set; } = new();
        public DateTime GiftDay { get; set; }
        public DateTime PartyDay { get; set; }
    }

    /// <summary>
    /// Забота о персонаже: сытость, бодрость, радость, уровень. Ничего страшного не случается — без внимания он только грустнеет и просит есть.
    /// Плюс «поговорить»: подсказка по делу (заряд, память, погода, задачи, вода), шар-предсказатель, кубик и монетка.
    /// Все методы зовутся из потока интерфейса.
    /// </summary>
    public static partial class Pet
    {
        static Settings S => Store.Settings;
        public static PetState State => Store.Data.Pet;

        public static event Action Changed;
        /// <summary>Настроение, секунды, значок (−1 — без него) и сколько их.</summary>
        public static event Action<string, double, int, int> Reacted;

        static readonly Random Rnd = new();

        public static readonly (string Key, string Emoji, string Name, double Food, double Energy, double Joy)[] Foods =
        {
            ("apple", "🍎", "Яблоко", 18, 2, 3), ("cookie", "🍪", "Печенье", 12, 4, 10), ("coffee", "☕", "Кофе", 3, 22, 5), ("cake", "🍰", "Торт", 26, 5, 14),
            ("pizza", "🍕", "Пицца", 30, 3, 10), ("melon", "🍉", "Арбуз", 14, 6, 8),
        };

        public static bool Napping => State.NapUntil > DateTime.Now;
        public static bool Hungry => S.PetCare && State.Food < 22;
        public static bool Tired => S.PetCare && State.Energy < 15;

        public static int Level => 1 + (int)Math.Floor(Math.Sqrt(Math.Max(0, State.Xp) / 30.0));
        /// <summary>Доля пути до следующего уровня.</summary>
        public static double LevelProgress
        {
            get
            {
                int l = Level;
                double from = (l - 1) * (l - 1) * 30.0, to = l * l * 30.0;
                return Math.Clamp((State.Xp - from) / (to - from), 0, 1);
            }
        }

        public static string Title => Level switch { < 3 => "новичок", < 6 => "приятель", < 10 => "друг", < 15 => "лучший друг", _ => "родная душа" };

        public static string Name => string.IsNullOrWhiteSpace(S.PetName)
            ? I18n.T(NIsland.Controls.Mascot.Skins.FirstOrDefault(k => k.Key == S.Mascot).Name ?? "Капля") : S.PetName.Trim();

        /// <summary>Время идёт: проголодался, устал или выспался. Пока компьютер выключен — вчетверо медленнее и не дольше суток.</summary>
        public static void Tick()
        {
            var st = State;
            var now = DateTime.Now;
            double h = (now - st.Last).TotalHours;
            if (h < 0) { st.Last = now; return; }        // часы перевели назад
            if (h < 1 / 60.0) return;
            st.Last = now;
            if (!S.PetCare) return;
            bool away = h > 0.5;
            if (away) h = Math.Min(h, 24) / 4;
            bool nap = Napping || away;
            st.Food = Clamp(st.Food - h * (nap ? 2 : 4));
            st.Energy = Clamp(st.Energy + h * (nap ? 40 : -3.5));
            st.Joy = Clamp(st.Joy - h * (st.Food < 20 ? 6 : 3));
            Dates();
            Store.SaveData();
            Changed?.Invoke();
        }

        static double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 100) : 50;

        /// <summary>Данные из файла могли быть испорчены руками — приводим в порядок.</summary>
        public static PetState Fix(PetState p)
        {
            p ??= new PetState();
            p.Food = Clamp(p.Food); p.Energy = Clamp(p.Energy); p.Joy = Clamp(p.Joy);
            p.Xp = Math.Clamp(p.Xp, 0, 1_000_000);
            if (p.NapUntil > DateTime.Now.AddHours(12)) p.NapUntil = default;
            p.Total ??= new(); p.Today ??= new(); p.Quests ??= new(); p.Done ??= new(); p.Badges ??= new(); p.Diary ??= new();
            p.Diary.RemoveAll(n => n?.Text == null);
            // до 2.8 считали только это — переносим
            if (p.Total.Count == 0) { p.Total["feed"] = Math.Max(0, p.Fed); p.Total["play"] = Math.Max(0, p.Played); p.Total["stroke"] = Math.Max(0, p.Petted); }
            if (p.Last > DateTime.Now.AddMinutes(5)) p.Last = DateTime.Now;
            return p;
        }

        static void Care(int xp, string mood, double sec, int bit = -1, int count = 0)
        {
            var st = State;
            int was = Level;
            st.Xp += xp;
            var day = DateTime.Today;
            if (st.CareDay.Date != day) { st.Streak = st.CareDay.Date == day.AddDays(-1) ? st.Streak + 1 : 1; st.CareDay = day; }
            Store.SaveData();
            if (Level > was) { mood = "party"; sec = 4; bit = 1; count = 20; LevelUp(); }
            Reacted?.Invoke(mood, sec, bit, count);
            Changed?.Invoke();
        }

        /// <summary>Покормить. Возвращает, что персонаж сказал.</summary>
        public static string Feed(string key = "apple")
        {
            var f = Foods.FirstOrDefault(x => x.Key == key);
            if (f.Key == null) f = Foods[0];
            var st = State;
            bool full = st.Food > 92 && key != "coffee";
            Wake();
            st.Energy = Clamp(st.Energy + f.Energy);
            st.Food = Clamp(st.Food + f.Food);
            bool love = f.Key == Favorite;
            st.Joy = Clamp(st.Joy + (full ? 1 : love ? f.Joy * 2 + 4 : f.Joy));
            st.Fed++;
            if (full) { Care(0, "relieved", 2.6); return "Уф, я уже наелся!"; }
            NIsland.Controls.MascotRig.Meal = f.Key switch { "cookie" => 23, "cake" => 20, "pizza" => 21, "melon" => 22, _ => 12 };
            Care(love ? 5 : 3, key == "coffee" ? "coffee" : "eat", 4.2, love ? 0 : -1, 8);
            st.Total["ate:" + f.Key] = Total("ate:" + f.Key) + 1;
            Did("feed");
            if (love) return Pick(new[] { "Моё любимое!", "О-о-о, обожаю это!" });
            return Pick(key == "coffee" ? new[] { "Вот теперь я проснулся!", "Бодрит!" } : new[] { "Ням! Спасибо!", "Вкуснотища!", "М-м-м, ещё бы!" });
        }

        public static string Play()
        {
            var st = State;
            if (st.Energy < 8) { Care(0, "sleepy", 3); return "Я так устал… дай поспать."; }
            Wake();
            st.Energy = Clamp(st.Energy - 6); st.Food = Clamp(st.Food - 3); st.Joy = Clamp(st.Joy + 16);
            st.Played++;
            Care(5, Pick(new[] { "excited", "balloon", "game", "magic", "workout", "juggle", "bubbles", "flip" }), 3.6, 4, 14);
            Did("play");
            return Pick(new[] { "Ура, играем!", "Ещё! Ещё!", "Смотри, как я умею!" });
        }

        public static string Stroke()
        {
            var st = State;
            st.Joy = Clamp(st.Joy + 6);
            st.Petted++;
            Care(1, "love", 2.6, 0, 8);
            Did("stroke");
            return Pick(new[] { "Мур-р… то есть, приятно!", "Обнимашки!", "Ты лучше всех!" });
        }

        static DateTime _touched;
        /// <summary>Тыкнули в маленького персонажа в островке: ему приятно, но не чаще раза в 20 секунд.</summary>
        public static void Touch()
        {
            if ((DateTime.Now - _touched).TotalSeconds < 20) return;
            _touched = DateTime.Now;
            State.Joy = Clamp(State.Joy + 3); State.Xp++; State.Petted++;
            Did("stroke");
        }

        /// <summary>Уложить спать на полчаса или разбудить.</summary>
        public static string Nap()
        {
            if (Napping) { Wake(); Care(0, "yawn", 2.2); return "А? Что? Я не сплю!"; }
            State.NapUntil = DateTime.Now.AddMinutes(30);
            Care(1, "sleepy", 1.6);
            Did("nap");
            return "Спокойной ночи…";
        }

        static void Wake() => State.NapUntil = default;

        /// <summary>Игра «Лови звёзды» закончилась.</summary>
        public static string Caught(int score)
        {
            var st = State;
            bool best = score > st.Best;
            st.Best = Math.Max(st.Best, score);
            st.Joy = Clamp(st.Joy + Math.Min(20, score)); st.Energy = Clamp(st.Energy - 5); st.Played++;
            if (best && score > 4) Note($"Новый рекорд в «Лови звёзды»: {score}");
            Did("star", score);
            Care(Math.Min(15, score), score == 0 ? "confused" : best ? "party" : "proud", 3.2, 1, Math.Min(20, score));
            return score == 0 ? "Ни одной! Давай ещё раз?" : best ? $"Рекорд: {score}!" : $"Поймано: {score}. Рекорд — {st.Best}";
        }

        // ------------------------------------------------------------------
        //  Поговорить
        // ------------------------------------------------------------------

        static string _lastSaid;

        static string Pick(string[] a)
        {
            for (int i = 0; i < 6; i++)
            {
                var s = a[Rnd.Next(a.Length)];
                if (s != _lastSaid || a.Length == 1) return _lastSaid = s;
            }
            return _lastSaid = a[0];
        }

        /// <summary>Подсказка по делу: сначала важное, иначе случайная.</summary>
        public static string Talk()
        {
            var sys = SystemService.I;
            var now = DateTime.Now;
            var must = new List<string>();
            if (sys.HasBattery && sys.BatteryPercent <= 20 && !sys.Charging) must.Add($"Осталось {sys.BatteryPercent}% заряда. Где зарядка?");
            if (sys.RamPercent() > 90) must.Add($"Память занята на {sys.RamPercent()}%. Закроем лишнее?");
            if (Hungry) must.Add("Я бы чего-нибудь съел…");
            if (S.PgWater && S.WaterGoal > 0 && now.Hour >= 14 && Water.Progress < 0.4) must.Add("Ты сегодня мало пьёшь. Стакан воды?");
            if (must.Count > 0 && Rnd.Next(3) > 0) return Pick(must.ToArray());

            if (GiftReady && Rnd.Next(3) == 0) return "У меня для тебя подарок! Открой его.";

            var say = new List<string>
            {
                now.Hour switch { < 5 => "Уже глубокая ночь. Может, спать?", < 11 => "Доброе утро!", < 17 => "Как проходит день?", < 22 => "Добрый вечер!", _ => "Поздно уже… не засиживайся." },
                "Посмотри вдаль секунд двадцать — глазам станет легче.", "Расправь плечи. Да-да, прямо сейчас.", "Потяни меня мышкой — я покручусь!", "Загадай вопрос и спроси у шара.",
            };
            var left = S.PetCare ? Quests().Where(q => q.Have < q.Goal).ToList() : new();
            if (left.Count > 0) say.Add($"Задание на сегодня: {left[Rnd.Next(left.Count)].Text}");
            if (Foods.FirstOrDefault(f => f.Key == Favorite).Name is { } dish) say.Add($"Моё любимое блюдо: {dish}. Намёк понятен?");
            int todo = Store.Data.Todos.Count(t => !t.Done);
            if (todo > 0) say.Add($"В списке дел осталось: {todo}. Справимся!");
            if (WeatherService.Cached is { } w) say.Add($"За окном {Wx.T(w.Temp)}, {WeatherService.Describe(w.Code).Text?.ToLower()}.");
            if (MediaService.I.IsPlaying && !string.IsNullOrEmpty(MediaService.I.Title)) say.Add("О, я люблю эту песню!");
            if (PomodoroService.TodayCount > 0) say.Add($"Помидоров сегодня: {PomodoroService.TodayCount}. Горжусь!");
            if (State.Streak > 1) say.Add($"Ты заботишься обо мне {State.Streak} дней подряд!");
            int days = (int)(now - State.Born).TotalDays;
            if (days > 1) say.Add($"Мы знакомы уже {days} дней.");
            if (sys.CpuPercent() < 15) say.Add("Компьютер отдыхает, и я тоже.");
            return Pick(say.ToArray());
        }

        public static string TalkMood(string said) =>
            said == null ? "happy" : said.Contains("заряд") || said.Contains("Память") ? "alert" : said.Contains("съел") ? "hungry" : said.Contains("подарок") ? "gift" : said.Contains("блюдо") ? "eat" : said.Contains("спать") || said.Contains("Поздно") ? "sleepy"
            : said.Contains("песню") ? "sing" : said.Contains("воды") ? "coffee" : said.Contains("Горжусь") ? "proud" : "wave";

        /// <summary>Шар-предсказатель.</summary>
        public static string Ball() => Pick(new[]
        {
            "Без сомнений!", "Да.", "Скорее да, чем нет.", "Звёзды говорят: да.", "Можешь на это рассчитывать.", "Спроси позже.", "Туманно… попробуй ещё раз.",
            "Лучше не рассказывать.", "Сомневаюсь.", "Скорее нет.", "Нет.", "Мой ответ — нет.",
        });

        public static string Dice() => $"Выпало {Rnd.Next(1, 7)}";
        public static string Coin() => Rnd.Next(2) == 0 ? "Орёл!" : "Решка!";
    }
}
