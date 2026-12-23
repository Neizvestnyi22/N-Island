using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Что происходит в окне: что изменилось после нажатия, какая часть страницы видна и где искать то, чего не видно.</summary>
    public static partial class Sight
    {
        static readonly Regex Choice = new(@"^(?:ок|ok|да|нет|так|ні|yes|no|отмена|скасувати|cancel|удалить|видалити|delete|сохранить|зберегти|save|не сохранять|не зберігати|don't save|продолжить|продовжити|continue|подтвердить|підтвердити|confirm|закрыть|закрити|close|принять|прийняти|accept|отклонить|відхилити|decline|разрешить|дозволити|allow|понятно|зрозуміло|got it)$", RegexOptions.IgnoreCase);
        static readonly Regex Wrong = new(@"(?<!\p{L})(?:ошибк\p{L}*|помилк\p{L}*|error|не удалось|не вдалося|failed|неверн\p{L}*|невірн\p{L}*|invalid|недопустим\p{L}*|обязательн\p{L}* поле|обов'язков\p{L}* поле|required|нет доступа|немає доступу|access denied|не найден\p{L}*|не знайдено|not found)(?!\p{L})", RegexOptions.IgnoreCase);

        /// <summary>Одним-двумя предложениями: что изменилось между двумя взглядами. Пусто — ничего важного.</summary>
        internal static string Story(View was, View now)
        {
            var said = new List<string>(); now.Asks = null;
            string Cut(string s, int n = 90) => s.Length > n ? s[..n] + "…" : s;
            var old = was.Items.Select(i => i.Kind + i.Name).ToHashSet(); var texts = was.Texts.Select(t => t.Text).ToHashSet();
            var fresh = now.Items.Where(i => i.Name != "" && !old.Contains(i.Kind + i.Name)).ToList(); var words = now.Texts.Where(t => !texts.Contains(t.Text)).ToList();
            var choice = (now.Handle != was.Handle ? now.Items : fresh).Where(i => i.Enabled && i.Kind is "кнопка" or "надпись" && Choice.IsMatch(Keyed.Replace(i.Name, "").Trim())).ToList();
            bool small = now.Handle != was.Handle && (long)now.Box.Width * now.Box.Height < (long)was.Box.Width * was.Box.Height * 6 / 10;
            // окошко с вопросом: своё маленькое окно или слой поверх страницы, где кнопки выбора стоят рядом
            bool near = choice.Count >= 2 && choice.Max(i => i.Box.Y) - choice.Min(i => i.Box.Y) < 90 && choice.Any(i => Regex.IsMatch(i.Name, "^(?:отмен|скас|cancel|нет|ні|no|закры|закри|close|не |don't|отклон|відхил|decline)", RegexOptions.IgnoreCase));
            if (near || small && choice.Count > 0)
            {
                var about = string.Join(" ", (now.Handle != was.Handle ? now.Texts : words).Where(t => t.Text.Length > 3 && t.Box.Bottom <= choice.Max(i => i.Box.Bottom)).OrderByDescending(t => t.Box.Y).Take(3).Reverse().Select(t => t.Text));
                now.Asks = Cut(about != "" ? about : now.Title, 180); said.Add($"Программа спрашивает: «{now.Asks}». Можно выбрать: {string.Join(", ", choice.Take(4).Select(i => i.Name))}.");
            }
            else if (now.Handle != was.Handle) said.Add($"Открылось окно «{Cut(now.Title)}».");
            else if (now.Title != was.Title && now.Title != "") said.Add($"Теперь открыто «{Cut(now.Title)}» (было «{Cut(was.Title, 50)}»).");
            if (words.Select(t => t.Text).Concat(fresh.Select(i => i.Name)).FirstOrDefault(t => t.Length < 200 && Wrong.IsMatch(t)) is { } bad) said.Add($"Похоже на ошибку: «{Cut(bad, 160)}».");
            foreach (var (a, b) in now.Items.Where(i => i.Name != "").Join(was.Items.Where(i => i.Name != ""), i => (i.Kind, i.Name), i => (i.Kind, i.Name), (a, b) => (a, b)).Where(x => x.a.Single(now) && !x.a.Password).Take(400))
            {
                if (said.Count > 5) break;
                if ((a.Value ?? "") != (b.Value ?? "") && !(a.Value ?? "").Contains("://")) said.Add(string.IsNullOrEmpty(a.Value) ? $"«{Cut(a.Name, 40)}» теперь пусто." : $"В «{Cut(a.Name, 40)}» теперь «{Cut(a.Value, 60)}».");
                else if (a.Enabled != b.Enabled) said.Add($"«{Cut(a.Name, 40)}» {(a.Enabled ? "теперь доступна" : "больше не доступна")}.");
            }
            return string.Join(" ", said);
        }
        static bool Single(this Item i, View v) => v.Items.Count(o => o.Kind == i.Kind && o.Name == i.Name) == 1;

        /// <summary>Самая большая прокручиваемая область окна; null — прокручивать нечего.</summary>
        static ScrollPattern Area(View v)
        {
            try
            {
                return AutomationElement.FromHandle(v.Handle).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))).Cast<AutomationElement>().Take(40)
                    .Select(e => (e, r: e.Current.BoundingRectangle)).Where(x => !x.r.IsEmpty && x.r.Width * x.r.Height > v.Box.Width * (double)v.Box.Height / 8).OrderByDescending(x => x.r.Width * x.r.Height)
                    .Select(x => x.e.TryGetCurrentPattern(ScrollPattern.Pattern, out var p) ? (ScrollPattern)p : null).FirstOrDefault(p => p != null && p.Current.VerticallyScrollable);
            }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { return null; }
        }

        /// <summary>«Видно начало, ниже ещё 80 %». Пусто — всё на виду или окно об этом молчит.</summary>
        internal static string Where(View v)
        {
            try
            {
                if (Area(v) is not { } p) return ""; double at = p.Current.VerticalScrollPercent, size = p.Current.VerticalViewSize; if (at < 0 || size >= 99) return "";
                double top = (100 - size) * at / 100, rest = 100 - size - top;
                return rest < 1 ? "Это самый низ, дальше некуда." : at < 1 ? $"Видно начало, ниже ещё {rest:0}%: нужного нет в списке — прокрути." : $"Выше {top:0}%, ниже ещё {rest:0}%.";
            }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { return ""; }
        }

        /// <summary>
        /// Нужного не видно — ищем его дальше на странице и подводим к глазам. Сначала спрашиваем окно (оно знает и то, что ниже), потом листаем и смотрим сами.
        /// </summary>
        internal static Item Hunt(string name, bool any = false, int ms = 7000)
        {
            var v = Last ?? Look(); if (v.Game != null || GameOnTop() != null) throw new InvalidOperationException($"Не вижу «{name}» на экране");
            Refuse(v.Process, v.Title); var sw = Stopwatch.StartNew(); string no = $"Не нашёл «{name}» ни на экране, ни ниже на странице";
            Item Seen(View on)
            {
                if (on.Items.FirstOrDefault(i => (i.Enabled || any) && Alone(i, name)) is { } same) return same;
                if (Find(name, on, 0.86f) is { } it) return it;
                if (Sense.Foreign(name, on.Items.Where(i => i.Enabled)) is { } abroad) return abroad;
                if (!any) return null;
                var t = on.Texts.Select(x => x.Text).ToList(); if (t.Count == 0) return null; var s = Rust.Seek(name, t); int k = Array.IndexOf(s, s.Max());
                return s[k] >= 0.86f && on.Texts[k].Text.Length < name.Length * 3 + 12 ? new Item { Name = t[k], Kind = "надпись", Box = on.Texts[k].Box, Enabled = true } : null;
            }
            // 1. окно само знает, что ниже
            try
            {
                var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; cache.Add(AutomationElement.NameProperty); cache.Add(AutomationElement.ControlTypeProperty);
                var all = new List<(string Name, AutomationElement El)>();
                using (cache.Activate())
                    foreach (AutomationElement e in AutomationElement.FromHandle(v.Handle).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.IsOffscreenProperty, true), new NotCondition(new PropertyCondition(AutomationElement.NameProperty, "")))))
                    { if (all.Count >= 6000 || sw.ElapsedMilliseconds > ms / 2) break; if ((any || Kinds.ContainsKey(e.Cached.ControlType)) && e.Cached.Name is { Length: > 1 and < 160 } n) all.Add((n.Trim(), e)); }
                if (all.Count > 0)
                {
                    var exact = all.Where(x => string.Equals(Keyed.Replace(x.Name, "").Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                    if (exact.Count == 0) { var s = Rust.Seek(name, all.Select(x => x.Name).ToList()); float top = s.Max(); if (top >= 0.86f) exact = all.Where((_, k) => s[k] >= top - 0.01f).ToList(); }
                    foreach (var (n, e) in exact.Take(3))
                        if (e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var p))
                        {
                            ((ScrollItemPattern)p).ScrollIntoView(); Thread.Sleep(280); v = Look();
                            if (Seen(v) is { } it) return it;
                            if (any && e.Current.BoundingRectangle is { IsEmpty: false } r) return new Item { Name = n, Kind = "надпись", Box = Whole(r), Enabled = true, El = e };
                        }
                }
            }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { Log.Info("sight hunt: " + e.Message); }
            // 2. листаем сами
            static string Mark(View x) => string.Join("|", x.Items.Where(i => i.Kind != "вкладка").Select(i => i.Name + i.Box.Y)) + x.Texts.Count; int down = 0; var mark = Mark(v);
            while (sw.ElapsedMilliseconds < ms)
            {
                Scroll("down", 5); down++; Thread.Sleep(240); v = Look();
                if (Seen(v) is { } it) return it;
                var now = Mark(v); if (now == mark) break; mark = now;
            }
            // не нашли — возвращаем страницу, как была
            for (int i = 0; i < down; i++) Scroll("up", 5);
            Thread.Sleep(150); Look(); throw new InvalidOperationException(no);
        }
    }
}
