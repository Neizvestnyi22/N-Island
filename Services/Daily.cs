using System;
using System.Collections.Generic;
using System.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Привычка: в какие дни отмечена (yyyyMMdd) и сколько дней подряд держится.</summary>
    public class Habit
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "✨";
        public List<string> Days { get; set; } = new();
        /// <summary>Напомнить во столько (ЧЧ:ММ), если за день ещё не отмечена.</summary>
        public string Remind { get; set; }

        public static string Key(DateTime d) => d.ToString("yyyyMMdd");
        public bool DoneOn(DateTime d) => Days.Contains(Key(d));
    }

    /// <summary>Дела на каждый день: сроки и повторы задач, повторяющиеся события, привычки.</summary>
    public static class Daily
    {
        static Settings S => Store.Settings;
        static AppData D => Store.Data;

        public static event Action Changed;

        /// <summary>В первый лист заметок дописали не с самой страницы.</summary>
        public static event Action NoteAdded;

        /// <summary>Дописать строку в заметки — одно место для бота, поиска, буфера и MCP.</summary>
        public static void AddNote(string text)
        {
            text = (text ?? "").Trim();
            if (text == "") return;
            var was = (D.Notes ?? "").TrimEnd();
            D.Notes = was == "" ? text : was + "\n" + text;
            Store.SaveData();
            NoteAdded?.Invoke();
        }
        public static void Notify() { Store.SaveData(); Changed?.Invoke(); }

        // ---------- задачи ----------

        /// <summary>Добавить задачу обычной фразой: срок, время, повтор и важность («!») берутся из текста.</summary>
        public static TodoItem AddTodo(string text)
        {
            text = (text ?? "").Trim();
            if (text == "") return null;
            var w = When.Parse(text, DateTime.Now);
            bool flag = w.Text.StartsWith('!') || w.Text.EndsWith('!') && w.Text.Length > 1;
            var name = w.Text.Trim('!', ' ');
            var t = new TodoItem { Text = name == "" ? text : name, Due = w.At, DueTime = w.HasTime, Repeat = w.Repeat, Flag = flag };
            D.Todos.Insert(0, t);
            Notify();
            return t;
        }

        /// <summary>Отметить или вернуть. Повторяющаяся задача не закрывается, а переезжает на следующий раз.</summary>
        public static void Complete(TodoItem t, bool done)
        {
            if (done && t.Repeat != null && t.Due is DateTime due)
            {
                var now = DateTime.Now;
                t.Due = When.Next(due, t.Repeat, due > now ? due : now);
                t.Notified = false;
            }
            else t.Done = done;
            if (done) { Pet.Did("todo"); Sound.Play(SoundEvent.Done); }
            Notify();
        }

        /// <summary>Порядок списка: невыполненные, важные, ближайший срок.</summary>
        public static IEnumerable<TodoItem> Sorted(IEnumerable<TodoItem> items) =>
            items.OrderBy(t => t.Done).ThenBy(t => t.Overdue ? 0 : 1).ThenByDescending(t => t.Flag).ThenBy(t => t.Due ?? DateTime.MaxValue);

        // ---------- события ----------

        public static CalEvent AddEvent(string text, DateTime day)
        {
            text = (text ?? "").Trim();
            if (text == "") return null;
            var w = When.Parse(text, DateTime.Now);
            // дата в тексте главнее выбранного дня; одно время без даты — на выбранный день
            bool ownDay = w.At != null && !(w.HasTime && w.At.Value.Date <= DateTime.Today.AddDays(1) && !NamesDay(text));
            var date = ownDay ? w.At.Value.Date : day.Date;
            var ev = new CalEvent { Date = date, Time = w.HasTime ? w.At.Value.ToString("HH:mm") : null, Title = w.Text == "" ? text : w.Text, Repeat = w.Repeat };
            if (ev.At is DateTime at && at < DateTime.Now) ev.Notified = true;
            D.Events.Add(ev);
            Notify();
            return ev;
        }

        static bool NamesDay(string text)
        {
            // есть ли в тексте сама дата: разбираем его же «из другого дня» и смотрим, сдвинулся ли ответ
            var a = When.Parse(text, new DateTime(2024, 1, 3, 0, 1, 0)).At?.Date;
            return a != null && a != new DateTime(2024, 1, 3);
        }

        public static IEnumerable<CalEvent> On(DateTime day) =>
            D.Events.Where(e => When.Occurs(e.Date, e.Repeat, day)).OrderBy(e => e.Time ?? "");

        /// <summary>Ближайшие события на ближайшие days дней, с датой конкретного раза.</summary>
        public static IEnumerable<(DateTime Day, CalEvent Ev)> Ahead(int days, int max)
        {
            var now = DateTime.Now;
            return Enumerable.Range(0, days).Select(i => DateTime.Today.AddDays(i))
                .SelectMany(d => On(d).Where(e => e.At is not DateTime at || d + at.TimeOfDay >= now).Select(e => (d, e))).Take(max);
        }

        // ---------- привычки ----------

        public static void Check(Habit h, DateTime day)
        {
            var k = Habit.Key(day);
            if (h.Days.Remove(k)) { Notify(); return; }
            h.Days.Add(k);
            if (h.Days.Count > 800) h.Days.RemoveRange(0, h.Days.Count - 800);
            Pet.Did("todo");
            Sound.Play(SoundEvent.Done);
            Notify();
        }

        /// <summary>Сколько дней подряд. Сегодняшний день ещё не упущен: пока не отмечен, считаем до вчера.</summary>
        public static int Streak(Habit h)
        {
            var set = h.Days.ToHashSet();
            var d = DateTime.Today;
            if (!set.Contains(Habit.Key(d))) d = d.AddDays(-1);
            int n = 0;
            while (set.Contains(Habit.Key(d))) { n++; d = d.AddDays(-1); }
            return n;
        }

        // ---------- раз в секунду из острова ----------

        static DateTime _rolled;
        static readonly HashSet<string> HabitTold = new();

        /// <summary>Повторяющиеся события прошлых дней — на ближайший день; возвращает то, о чём пора напомнить.</summary>
        public static IEnumerable<(string Kind, string Title, string Sub, string Page, Action Done)> Due(DateTime now)
        {
            if (_rolled != now.Date)
            {
                _rolled = now.Date;
                foreach (var e in D.Events.Where(e => e.Repeat != null && e.Date.Date < now.Date).ToList())
                {
                    e.Date = When.Next(e.Date.Date, e.Repeat, now.Date.AddDays(-1));
                    e.Notified = false;
                    Store.SaveData();
                }
                HabitTold.Clear();
            }
            if (S.TodoRemind)
                foreach (var t in D.Todos)
                {
                    if (t.Done || t.Notified || !t.DueTime || t.Due is not DateTime at || now < at || now > at.AddHours(12)) continue;
                    t.Notified = true;
                    Store.SaveData();
                    var item = t;
                    yield return ("event", t.Text, "Задача · " + When.Name(at, true), "todo", () => Complete(item, true));
                }
            foreach (var h in D.Habits)
            {
                if (string.IsNullOrEmpty(h.Remind) || !TimeSpan.TryParse(h.Remind, out var at) || now.TimeOfDay < at || now.TimeOfDay > at + TimeSpan.FromHours(1)) continue;
                if (h.DoneOn(now) || !HabitTold.Add(h.Id)) continue;
                var item = h;
                yield return ("event", $"{h.Icon} {h.Name}", Streak(h) is var n and > 0 ? $"{n} дн. подряд — не прерывай" : "Привычка на сегодня", "habits", () => Check(item, DateTime.Today));
            }
        }
    }
}
