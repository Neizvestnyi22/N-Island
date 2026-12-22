using System;
using System.Collections.Generic;
using System.Linq;
using NIsland.Controls;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Запись дневника персонажа.</summary>
    public class PetNote
    {
        public DateTime At { get; set; }
        public string Text { get; set; }
    }

    /// <summary>
    /// 2.8: жизнь персонажа — задания на день, награды, дневник, подарок, трюки и мини-игры.
    /// Ничего не отнимает и не торопит: не сделал задание — завтра будут другие. Все методы зовутся из потока интерфейса.
    /// </summary>
    public static partial class Pet
    {
        /// <summary>Хорошая новость: задание выполнено, награда, подарок.</summary>
        public static event Action<string> News;

        // ------------------------------------------------------------------
        //  Счётчики
        // ------------------------------------------------------------------

        /// <summary>Сколько раз такое было за всё время.</summary>
        public static int Total(string what) => State.Total.GetValueOrDefault(what);
        static int Today(string what) => State.Day.Date == DateTime.Today ? State.Today.GetValueOrDefault(what) : 0;

        static void NewDay()
        {
            var st = State;
            if (st.Day.Date == DateTime.Today && st.Quests.Count > 0) return;
            st.Day = DateTime.Today;
            st.Today.Clear(); st.Done.Clear();
            // три разных задания; одни и те же весь день, даже после перезапуска
            var rnd = new Random(DateTime.Today.DayOfYear * 7919 + DateTime.Today.Year);
            st.Quests = AllQuests.Where(q => q.Can()).OrderBy(_ => rnd.Next()).Take(3).Select(q => q.Key).ToList();
        }

        /// <summary>Случилось что-то, что персонаж считает: покормили, выпит стакан воды, закрыт помидор…</summary>
        public static void Did(string what, int n = 1)
        {
            if (n <= 0) return;
            var st = State;
            NewDay();
            st.Total[what] = Math.Min(1_000_000, Total(what) + n);
            st.Today[what] = Math.Min(1_000_000, st.Today.GetValueOrDefault(what) + n);
            if (S.PetCare)
                foreach (var q in Quests())
                    if (q.Have >= q.Goal && !st.Done.Contains(q.Key))
                    {
                        st.Done.Add(q.Key);
                        st.Total["quest"] = Total("quest") + 1;
                        st.Joy = Clamp(st.Joy + 8);
                        Gain(q.Xp);
                        Note($"Задание выполнено: {q.Text}");
                        Cheer($"Задание выполнено! +{q.Xp} опыта");
                        if (st.Done.Count == st.Quests.Count) { Gain(15); Cheer("Все задания на сегодня сделаны! +15 опыта"); }
                    }
            Check();
            Store.SaveData();
            Changed?.Invoke();
        }

        static void Gain(int xp)
        {
            int was = Level;
            State.Xp = Math.Min(1_000_000, State.Xp + xp);
            if (Level > was) LevelUp();
        }

        static void LevelUp()
        {
            Note($"Новый уровень: {Level}");
            Cheer($"Уровень {Level}! Я расту!");
        }

        static void Cheer(string text)
        {
            News?.Invoke(text);
            Reacted?.Invoke("", 0, 1, 12);   // только звёздочки: то, что он сейчас делает, не прерываем
        }

        // ------------------------------------------------------------------
        //  Задания на день
        // ------------------------------------------------------------------

        sealed record QuestDef(string Key, string What, int Goal, int Xp, string Text, Func<bool> Can);

        static readonly QuestDef[] AllQuests =
        {
            new("feed3", "feed", 3, 12, "Покорми меня 3 раза", () => true),
            new("stroke5", "stroke", 5, 10, "Погладь меня 5 раз", () => true),
            new("stars15", "star", 15, 15, "Поймай 15 звёзд", () => true),
            new("win2", "win", 2, 15, "Выиграй у меня 2 раза", () => true),
            new("trick3", "trick", 3, 12, "Посмотри 3 трюка", () => true),
            new("talk3", "talk", 3, 8, "Поболтай со мной 3 раза", () => true),
            new("dress1", "dress", 1, 8, "Переодень меня", () => true),
            new("nap1", "nap", 1, 8, "Уложи меня поспать", () => true),
            new("play3", "play", 3, 12, "Поиграй со мной 3 раза", () => true),
            new("photo1", "photo", 1, 8, "Сфотографируй меня", () => Rust.On && !S.MascotFlat),
            new("water3", "water", 3, 15, "Выпей 3 стакана воды", () => S.PgWater && S.WaterGoal > 0),
            new("pomo1", "pomodoro", 1, 18, "Закончи один помидор", () => S.PgPomodoro),
            new("todo1", "todo", 1, 15, "Закрой одно дело из списка", () => Store.Data.Todos.Any(t => !t.Done)),
            new("song5", "song", 5, 10, "Послушай 5 песен", () => true),
        };

        public static List<(string Key, string Text, int Have, int Goal, int Xp)> Quests()
        {
            NewDay();
            return State.Quests.Select(k => Array.Find(AllQuests, q => q.Key == k)).Where(q => q != null)
                .Select(q => (q.Key, q.Text, Math.Min(q.Goal, Today(q.What)), q.Goal, q.Xp)).ToList();
        }

        // ------------------------------------------------------------------
        //  Награды
        // ------------------------------------------------------------------

        public sealed record Badge(string Key, string Emoji, string Name, string About, Func<int> Have, int Goal);

        public static readonly Badge[] Badges =
        {
            new("feed1", "🍎", "Первый ужин", "Покормить", () => Total("feed"), 1),
            new("feed100", "👨‍🍳", "Шеф-повар", "Покормить 100 раз", () => Total("feed"), 100),
            new("gourmet", "🍕", "Гурман", "Попробовать все блюда", () => Foods.Count(f => Total("ate:" + f.Key) > 0), 6),
            new("stroke100", "🤗", "Сто обнимашек", "Погладить 100 раз", () => Total("stroke"), 100),
            new("star20", "🌟", "Звездочёт", "Поймать 20 звёзд за одну игру", () => State.Best, 20),
            new("star500", "🌌", "Млечный Путь", "Поймать 500 звёзд", () => Total("star"), 500),
            new("rps10", "✊", "Железный кулак", "Выиграть 10 раз в «Камень, ножницы, бумагу»", () => Total("rps"), 10),
            new("paw10", "🪙", "Зоркий глаз", "Угадать монетку 10 раз", () => Total("paw"), 10),
            new("trick30", "🎪", "Циркач", "Посмотреть 30 трюков", () => Total("trick"), 30),
            new("tricks", "🤸", "Полная программа", "Увидеть все трюки", () => Mascot.Tricks.Count(t => Total("did:" + t.Key) > 0), 9),
            new("dress20", "🎩", "Модник", "Переодеть 20 раз", () => Total("dress"), 20),
            new("photo10", "📸", "Звезда экрана", "Сделать 10 снимков", () => Total("photo"), 10),
            new("gift7", "🎁", "Неделя сюрпризов", "Открыть 7 подарков", () => Total("gift"), 7),
            new("quest10", "🎯", "Надёжный друг", "Выполнить 10 заданий", () => Total("quest"), 10),
            new("quest100", "🏆", "Легенда", "Выполнить 100 заданий", () => Total("quest"), 100),
            new("streak7", "🔥", "Неделя заботы", "Заботиться 7 дней подряд", () => State.Streak, 7),
            new("streak30", "💎", "Месяц заботы", "Заботиться 30 дней подряд", () => State.Streak, 30),
            new("level5", "🥉", "Пятый уровень", "Дорасти до 5 уровня", () => Level, 5),
            new("level10", "🥈", "Десятый уровень", "Дорасти до 10 уровня", () => Level, 10),
            new("level20", "🥇", "Двадцатый уровень", "Дорасти до 20 уровня", () => Level, 20),
            new("owl", "🦉", "Полуночник", "Зайти в гости между 2 и 5 часами ночи", () => Total("night"), 1),
            new("year", "🎂", "Год вместе", "Дружить целый год", () => (int)Math.Clamp((DateTime.Now - State.Born).TotalDays, 0, 100000), 365),
        };

        public static bool Has(Badge b) => State.Badges.Contains(b.Key);

        static void Check()
        {
            foreach (var b in Badges)
                if (!Has(b) && b.Have() >= b.Goal)
                {
                    State.Badges.Add(b.Key);
                    Note($"Награда: {b.Name}");
                    Cheer($"Новая награда: {b.Name}!");
                }
        }

        // ------------------------------------------------------------------
        //  Дневник
        // ------------------------------------------------------------------

        const int DiaryMax = 60;

        static void Note(string text)
        {
            var d = State.Diary;
            d.Insert(0, new PetNote { At = DateTime.Now, Text = text });
            if (d.Count > DiaryMax) d.RemoveRange(DiaryMax, d.Count - DiaryMax);
        }

        // ------------------------------------------------------------------
        //  Подарок, трюки, наряд
        // ------------------------------------------------------------------

        public static bool GiftReady => S.PetCare && State.GiftDay.Date != DateTime.Today;

        /// <summary>Подарок дня: немного опыта и доброе предсказание.</summary>
        public static string Gift()
        {
            if (!GiftReady) return "Сегодняшний подарок уже открыт. Завтра приготовлю новый!";
            State.GiftDay = DateTime.Today;
            int xp = Rnd.Next(4) == 0 ? 25 : 10;
            State.Joy = Clamp(State.Joy + 10);
            var wish = Pick(new[]
            {
                "Сегодня всё получится с первого раза.", "Кто-то сегодня тебе улыбнётся.", "Хороший день, чтобы начать то, что откладывал.", "Впереди приятная новость.",
                "Тебя ждёт вкусный ужин.", "Сегодня ты встретишь отличную песню.", "Отдохни вечером — ты это заслужил.", "Маленький шаг сегодня — большой завтра.",
            });
            Note($"Подарок дня: +{xp} опыта");
            Care(xp, "gift", 3.4, 0, 8);
            Did("gift");
            return $"+{xp} опыта! {wish}";
        }

        /// <summary>Показать трюк: названный или случайный.</summary>
        public static string Trick(string key = null)
        {
            if (State.Energy < 6 && S.PetCare) { Care(0, "sleepy", 3); return "На трюки нет сил… дай поспать."; }
            var t = Array.Find(Mascot.Tricks, x => x.Key == key);
            if (t.Key == null)
            {
                // случайный, но не тот же, что в прошлый раз, и охотнее — ещё не показанный
                var rest = Mascot.Tricks.Where(x => x.Key != _lastTrick).ToArray();
                var fresh = rest.Where(x => Total("did:" + x.Key) == 0).ToArray();
                t = fresh.Length > 0 && Rnd.Next(3) > 0 ? fresh[Rnd.Next(fresh.Length)] : rest[Rnd.Next(rest.Length)];
            }
            _lastTrick = t.Key;
            Wake();
            State.Energy = Clamp(State.Energy - 3); State.Joy = Clamp(State.Joy + 6);
            Care(2, t.Key, t.Sec);
            State.Total["did:" + t.Key] = Total("did:" + t.Key) + 1;
            Did("trick");
            return t.Name + "!";
        }
        static string _lastTrick;

        /// <summary>Случайный наряд: шапка, очки, украшение и узор, но не всё сразу.</summary>
        public static string DressUp()
        {
            string Any((string Key, string Name)[] list, int chance, params string[] not)
            {
                if (Rnd.Next(100) >= chance) return "none";
                var a = list.Where(x => x.Key is not ("none" or "auto") && !not.Contains(x.Key)).ToArray();
                return a[Rnd.Next(a.Length)].Key;
            }
            S.MascotHat = Any(Mascot.Hats, 80, S.MascotHat);
            S.MascotGlasses = Any(Mascot.Glasses, 40);
            S.MascotNeck = Any(Mascot.Necks, 55);
            S.MascotPattern = Any(Mascot.Patterns, 60, S.MascotPattern);
            if (S is { MascotHat: "none", MascotGlasses: "none", MascotNeck: "none", MascotPattern: "none" }) S.MascotHat = Any(Mascot.Hats, 100);
            S.MascotPatternColor = "auto";
            Dressed();
            return Pick(new[] { "Как я тебе?", "Вот это образ!", "Чувствую себя звездой!" });
        }

        public static void Dressed() { Care(0, "proud", 2); Did("dress"); }

        /// <summary>Любимое блюдо: у каждого облика своё.</summary>
        public static string Favorite => S.Mascot switch
        {
            "cat" or "penguin" or "unicorn" => "cake", "bunny" or "dino" => "apple", "panda" or "frog" or "axolotl" => "melon", "bear" or "ghost" or "owl" or "dog" or "raccoon" => "cookie", "sheep" or "koala" or "chick" => "apple", "hamster" or "capybara" => "melon", "bee" => "cake", _ => "pizza",
        };

        // ------------------------------------------------------------------
        //  Мини-игры
        // ------------------------------------------------------------------

        public static readonly (string Key, string Name)[] Hands = { ("rock", "Камень"), ("scissors", "Ножницы"), ("paper", "Бумага") };

        /// <summary>«Камень, ножницы, бумага». Итог: 1 — выиграл человек, 0 — ничья, −1 — персонаж.</summary>
        public static (string Mood, string Text, int Win) Rps(int mine)
        {
            mine = Math.Clamp(mine, 0, 2);
            int his = Rnd.Next(3), r = (his - mine + 3) % 3, win = r == 1 ? 1 : r == 2 ? -1 : 0;
            Played(win, "rps", Hands[his].Key, 2.6);
            var h = Hands[his].Name;
            return (Hands[his].Key, win == 0 ? $"{h}! Ничья — ещё раз?" : win > 0 ? $"{h}… Ты победил!" : $"{h}! Я выиграл!", win);
        }

        static int _paw = -1;

        /// <summary>«Угадай лапу»: прячет монетку.</summary>
        public static string PawHide()
        {
            _paw = Rnd.Next(2);
            Wake();
            Reacted?.Invoke("paws", 40, -1, 0);
            return "В какой лапе монетка?";
        }

        public static bool PawWaiting => _paw >= 0;

        /// <summary>Выбрали лапу (слева или справа на экране).</summary>
        public static (string Text, int Win) PawPick(bool left)
        {
            if (_paw < 0) PawHide();
            bool there = _paw == 0, win = left == there;
            _paw = -1;
            Played(win ? 1 : -1, "paw", there ? "coinl" : "coinr", 2.4);
            return (win ? Pick(new[] { "Угадал! Вот она!", "Точно! Как ты узнал?" }) : Pick(new[] { "А вот и нет! Она тут.", "Мимо! Ещё разок?" }), win ? 1 : -1);
        }

        public static void PawStop() { if (_paw < 0) return; _paw = -1; Reacted?.Invoke("happy", 1, -1, 0); }

        static void Played(int win, string game, string mood, double sec)
        {
            Wake();
            State.Energy = Clamp(State.Energy - 1); State.Joy = Clamp(State.Joy + 4);
            Care(win > 0 ? 4 : 2, mood, sec);
            if (win > 0) { Did(game); Did("win"); }
        }

        // ------------------------------------------------------------------
        //  Памятные дни
        // ------------------------------------------------------------------

        static void Dates()
        {
            var st = State;
            var now = DateTime.Now;
            if (st.PartyDay.Date == now.Date || (now - st.Born).TotalDays < 25) return;
            int months = (now.Year - st.Born.Year) * 12 + now.Month - st.Born.Month;
            // 29–31-го числа бывают не в каждом месяце — празднуем в последний день
            if (now.Day != Math.Min(st.Born.Day, DateTime.DaysInMonth(now.Year, now.Month)) || months < 1) return;
            st.PartyDay = now.Date;
            bool year = months % 12 == 0;
            Note(year ? $"День рождения! Лет: {months / 12}" : $"Мы вместе уже месяцев: {months}");
            Reacted?.Invoke(year ? "birthday" : "party", year ? 12 : 5, 4, 20);
            News?.Invoke(year ? "У меня сегодня день рождения!" : $"Мы вместе уже месяцев: {months}. Ура!");
        }

        public static bool Birthday => State.PartyDay.Date == DateTime.Today && State.Born.Month == DateTime.Today.Month && State.Born.Year < DateTime.Today.Year;

        /// <summary>Зашли к нему на страницу.</summary>
        public static void Visit()
        {
            NewDay();
            if (DateTime.Now.Hour is >= 2 and < 5 && Today("night") == 0) Did("night");
            else Check();
        }
    }
}
