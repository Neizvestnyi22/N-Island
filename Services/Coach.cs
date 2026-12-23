using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Пометка поверх чужого окна.</summary>
    public sealed record SlipMark(Rectangle Box, string Kind, string Text = "", string Color = null, string Badge = "", Rectangle To = default, bool Lesson = false, IntPtr Owner = default, string Style = null, Func<Rectangle> Live = null);

    /// <summary>
    /// Урок поверх чужой программы или игры: показывает, куда нажать, ждёт, пока человек сделает это сам, и переходит дальше.
    /// Модель даёт весь план одним ответом, а шаги ведёт приложение — между нажатиями никто не ждёт сервера.
    /// </summary>
    public static class Coach
    {
        public sealed record Step(string Name, int Id, string Text, string Act, string Value, Rectangle At = default);

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32")] static extern int GetSystemMetrics(int i);

        /// <summary>Нажата ли клавиша и где курсор; в самопроверке приходит из теста.</summary>
        internal static Func<int, bool> Key = vk => (GetAsyncKeyState(vk) & 0x8000) != 0;
        internal static Func<Point> At = () => { GetCursorPos(out var p); return new Point(p.X, p.Y); };
        internal static Func<Sight.View> Look = () => Sight.Look(ms: 1100);
        internal static Func<Sight.View, string> After = v => Sight.After(v);
        internal static Func<string, string, string[], CancellationToken, Task<string>> Ask = Slipstream.Teach;
        internal static int Patience = 180_000;

        static readonly Regex Next = new(@"^(?:дальше|далі|готово|готов|сделал\w*|нажал\w*|есть|окей|ок|зробив\w*|зробила|натиснув|натиснула|следующ\w*|наступн\w*|next|done|да|так|угу|ага)\b", RegexOptions.IgnoreCase);
        static readonly Regex Self = new(@"(?:сделай|нажми|зроби|натисни|введи|do|click)\s+(?:это\s+|це\s+)?(?:сам|за меня|за мене|it)|^сам\b|^сделай сам", RegexOptions.IgnoreCase);
        static readonly Regex Back = new(@"^(?:назад|предыдущ\w*|попередн\w*|вернись|back)\b", RegexOptions.IgnoreCase);
        static readonly Regex Again = new(@"^(?:повтори\w*|ещё раз|еще раз|ще раз|не понял\w*|не зрозумі\w*|again|repeat)\b", RegexOptions.IgnoreCase);

        public static async Task<string> Run(IReadOnlyList<Step> steps, CancellationToken ct)
        {
            if (steps.Count == 0) throw new InvalidOperationException("В уроке нет шагов");
            var view = Sight.Last;
            string did = "";
            try
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var s = steps[i];
                    bool aimed = s.Name != "" || s.Id > 0;
                    Sight.Item it = null;
                    if (aimed)
                    {
                        (it, view) = await Task.Run(() => Locate(s, i == 0, view, ct), ct);
                        if (it == null && s.Act != "look" && s.At.IsEmpty)
                            return $"Пройдено {i} из {steps.Count}. Для шага «{s.Text}» на экране нет «{s.Name}». Продолжи урок с этого места: вызови guide ещё раз с тем, что видно сейчас.\n{AiAgent.Data}{(view == null ? "" : Sight.Describe(view, 80))}";
                    }
                    var (what, words) = await One(s, it, it?.Box ?? s.At, view, i + 1, steps.Count, ct);
                    if (what == "stop") return "Человек остановил урок.";
                    if (what == "away") return $"Шаг {i + 1} «{s.Text}»: человек пока ничего не сделал. Спроси, нужна ли помощь.";
                    if (what == "words") return $"На шаге {i + 1} из {steps.Count} («{s.Text}») человек сказал: «{words}». Ответь ему и, если урок ещё нужен, продолжи guide с этого шага.";
                    if (what == "back") { i = Math.Max(-1, i - 2); continue; }
                    if (what == "refused") return $"На шаге {i + 1} человек просит нажать за него, но {words}";
                    did = what;
                }
            }
            finally { Slipstream.LessonOver(); }
            return $"Урок пройден, шагов: {steps.Count}." + (view == null ? "" : await Task.Run(() => After(view), ct));
        }

        /// <summary>После нажатия окно открывается не сразу: ищем нужное до четырёх секунд.</summary>
        static (Sight.Item, Sight.View) Locate(Step s, bool first, Sight.View v, CancellationToken ct)
        {
            if (first && s.Id > 0 && v?.Items.FirstOrDefault(i => i.Id == s.Id) is { } known) return (known, v);
            var sw = Stopwatch.StartNew();
            do
            {
                ct.ThrowIfCancellationRequested();
                try { v = Look(); } catch (InvalidOperationException) { v = null; }
                if (v != null && s.Name != "" && Sight.Find(s.Name, v, 0.62f) is { } it) return (it, v);
                if (ct.WaitHandle.WaitOne(300)) break;
            } while (sw.ElapsedMilliseconds < 4000);
            return (null, v);
        }

        static async Task<(string What, string Words)> One(Step s, Sight.Item it, Rectangle box, Sight.View v, int no, int of, CancellationToken ct)
        {
            var head = of > 1 ? $"{I18n.T("Шаг")} {no} {I18n.T("из")} {of}" : I18n.T("Подсказка");
            bool game = v?.Game != null;
            void Show() { if (!box.IsEmpty) Slipstream.Mark(new SlipMark(box, "step", s.Text, null, of > 1 ? no.ToString() : "", Lesson: true, Owner: v?.Handle ?? default, Style: Store.Settings.MarkStyle, Live: it?.El == null ? null : () => Sight.Seen(it))); else Slipstream.LessonMark(); }
            Show();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var buttons = new List<string> { I18n.T("Дальше") };
            if (s.Act != "look" && !game) buttons.Add(I18n.T("Сделай сам"));
            if (no > 1) buttons.Add(I18n.T("Назад"));
            var said = Ask(head, s.Text, buttons.ToArray(), stop.Token);
            var keys = s.Act == "key" ? PcControl.Keys(s.Value) : null;
            var typed = s.Act == "type" ? Sight.Value(it) : null;
            long changed = 0; string last = typed;
            var sw = Stopwatch.StartNew();
            bool was = Key(MouseKey), wasEnter = Key(0x0D), held = false; int miss = 0; bool acted = false;
            Task<Rectangle?> where = null; long asked = 0;
            Rectangle shown = box, moving = box;
            try
            {
                while (true)
                {
                    await Task.Delay(25, ct);
                    if (said.IsCompleted)
                    {
                        var w = said.IsCanceled || said.IsFaulted ? null : said.Result;
                        if (w == null) return ("stop", null);
                        w = w.Trim();
                        if (w == buttons[0] || Next.IsMatch(w)) return ("ok", null);
                        if (Back.IsMatch(w) || w == I18n.T("Назад")) return ("back", null);
                        if (Again.IsMatch(w)) { Show(); said = Ask(head, s.Text, buttons.ToArray(), stop.Token); continue; }
                        if (Self.IsMatch(w) || w == I18n.T("Сделай сам"))
                        {
                            if (game) return ("refused", "в играх этого делать нельзя: защита от читов может посчитать это нечестной игрой. Объясни словами.");
                            if (it != null && Sight.Serious(it.Name)) return ("refused", "это действие нельзя отменить: сделай его обычным screen_click — он спросит разрешение.");
                            await Task.Run(() => Do(s, it), ct);
                            return ("ok", null);
                        }
                        return ("words", w);
                    }
                    long now = sw.ElapsedMilliseconds;
                    // ---- нажатие мышью
                    bool down = Key(MouseKey);
                    if (down && !was)
                    {
                        acted = true;
                        var aim = shown; aim.Inflate(8, 8);
                        if (s.Act == "click" && !box.IsEmpty) { if (aim.Contains(At())) held = true; else if (++miss == 2) { Slipstream.Tip(I18n.T("Не туда: смотри на рамку")); Show(); } }
                    }
                    if (!down && was && held) { await Task.Delay(120, ct); return ("ok", null); }
                    was = down;
                    // ---- клавиши
                    if (keys != null && keys.All(k => Key(k))) { while (keys.Any(k => Key(k)) && sw.ElapsedMilliseconds < now + 3000) await Task.Delay(20, ct); return ("ok", null); }
                    bool enter = Key(0x0D);
                    if (enter && !wasEnter) { acted = true; if (s.Act == "type") { await Task.Delay(150, ct); return ("ok", null); } }
                    wasEnter = enter;
                    if (s.Act == "look" && now > Math.Max(6000, s.Text.Length * 90) && !Ears.Talking) return ("ok", null);
                    if (now > Patience) return ("away", null);
                    // ---- раз в полсекунды: не сдвинулась ли кнопка, что в поле, не сменился ли экран
                    if (now - asked < 500 || where is { IsCompleted: false }) continue;
                    asked = now;
                    if (where is { IsCompletedSuccessfully: true } done && done.Result is { } r)
                    {
                        if (r.IsEmpty && acted) return ("ok", null);   // нажато, и кнопки уже нет
                        // ждём, пока перестанет двигаться, иначе рамка дёргается во время прокрутки
                        if (!r.IsEmpty && r == moving && Far(r, shown)) { shown = box = r; Show(); }
                        moving = r;
                    }
                    if (it?.El != null) where = Task.Run(() => Sight.Place(it));
                    if (s.Act == "type" && it != null)
                    {
                        var val = await Task.Run(() => Sight.Value(it), ct);
                        if (val != last) { last = val; changed = now; }
                        if (val != null && val != typed && (s.Value != "" && val.Contains(s.Value, StringComparison.OrdinalIgnoreCase) || s.Value == "" && changed > 0 && now - changed > 2000)) return ("ok", null);
                    }
                }
            }
            finally { stop.Cancel(); _ = said.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); Slipstream.Taught(); }
        }

        /// <summary>Левша мог поменять кнопки местами.</summary>
        internal static int MouseKey => GetSystemMetrics(23) != 0 ? 2 : 1;
        static bool Far(Rectangle a, Rectangle b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height) > 6;

        static void Do(Step s, Sight.Item it)
        {
            if (s.Act == "key") { if (PcControl.Hotkey(s.Value) is { } why) throw new InvalidOperationException(why); }
            else if (s.Act == "type" && s.Value != "") Sight.Type(it, s.Value, false, false);
            else if (it != null) Sight.Click(it);
        }
    }
}
