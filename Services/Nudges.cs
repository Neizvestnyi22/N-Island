using System;
using System.Collections.Generic;
using System.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Полезные подсказки острова: каждая включается отдельно и приходит не чаще раза в день (нагрузка — раза в час).</summary>
    public static class Nudges
    {
        public static readonly (string Key, string Name, string Hint)[] All =
        {
            ("habit", "Серия под угрозой", "Вечером, если привычка с серией от трёх дней ещё не отмечена"),
            ("weather", "Завтра другая погода", "Похолодание, жара, сильный ветер или осадки после ясных дней"),
            ("evening", "Итоги дня", "В 21:00: время за ПК, дела, вода и музыка"),
            ("tomorrow", "Что завтра", "Вечером — первое событие завтрашнего дня"),
            ("music", "Музыка за неделю", "По воскресеньям — любимый исполнитель и сколько слушал"),
            ("sunset", "Скоро закат", "За полчаса до захода солнца"),
            ("load", "ПК долго нагружен", "Процессор занят больше 90 % три минуты подряд — и какая программа виновата"),
            ("uptime", "Пора перезагрузить", "ПК работает без перезагрузки больше недели"),
        };

        static Settings S => Store.Settings;
        public static bool On(string key) => (S.Nudges ?? "").Split(',').Contains(key);

        public static void Set(string key, bool on)
        {
            var set = (S.Nudges ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(k => k != key).ToList();
            if (on) set.Add(key);
            S.Nudges = string.Join(',', set);
        }

        static readonly HashSet<string> Told = new();
        static int _minute = -1, _hot;

        /// <summary>Один раз для ключа (обычно «подсказка|дата»).</summary>
        static bool Once(string key)
        {
            if (S.NudgesTold?.Split(',').Contains(key) == true || !Told.Add(key)) return false;
            S.NudgesTold = string.Join(',', (S.NudgesTold ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).TakeLast(24).Append(key));
            return true;
        }

        /// <summary>Вызывается раз в секунду, проверяет раз в минуту. Ничего не делает, пока остров занят или в «Не беспокоить».</summary>
        public static IEnumerable<Activity> Due(DateTime now)
        {
            if (now.Minute == _minute) yield break;
            _minute = now.Minute;
            var day = now.ToString("yyMMdd");
            var sys = SystemService.I;

            if (On("load"))
            {
                _hot = sys.CpuPercent() >= 90 ? _hot + 1 : 0;
                if (_hot >= 3 && Once($"load|{day}{now.Hour}"))
                {
                    var top = PcWatch.Today.Apps.OrderByDescending(a => a.Value).FirstOrDefault().Key;
                    yield return Make("\uE9D9", "#FF9F0A", "ПК долго нагружен", I18n.T("Процессор") + $" {sys.CpuPercent()}%" + (top == null ? "" : " · " + top), "quick");
                }
            }

            if (Modes.Dnd) yield break;

            if (On("uptime") && Maint.Uptime.TotalDays >= 7 && now.Hour is >= 10 and < 22 && Once("uptime|" + now.ToString("yy") + System.Globalization.ISOWeek.GetWeekOfYear(now)))
                yield return Make("\uE777", "#64D2FF", "Пора перезагрузить ПК", I18n.T("Работает без перезагрузки, дней") + ": " + (int)Maint.Uptime.TotalDays, null);

            if (On("sunset") && WeatherService.Cached is { Sunset: { } set } w && (set - w.Now).TotalMinutes is > 0 and <= 30 && Once("sunset|" + day))
                yield return Make("\uE706", "#FF9F0A", "Скоро закат", I18n.T("Солнце сядет в") + " " + set.ToString("H:mm"), "weather");

            if (On("habit") && now.Hour is >= 20 and < 23)
            {
                var risk = Store.Data.Habits.Where(h => !h.DoneOn(now.Date)).Select(h => (h, n: Daily.Streak(h))).Where(x => x.n >= 3).OrderByDescending(x => x.n).FirstOrDefault();
                if (risk.h != null && Once("habit|" + day))
                {
                    var a = Make("\uE735", "#FFD60A", I18n.T("Серия под угрозой") + $" · {risk.n}", risk.h.Name, "habits");
                    a.ActionText = "Отметить"; a.Action = () => Daily.Check(risk.h, DateTime.Today); a.Seconds = 12;
                    yield return a;
                }
            }

            if (On("weather") && now.Hour is >= 18 and < 23 && Shift(WeatherService.Cached) is { } text && Once("weather|" + day))
                yield return Make("\uE9CA", "#64D2FF", "Завтра другая погода", text, "weather");

            if (On("tomorrow") && now.Hour is >= 20 and < 23 && Daily.On(now.Date.AddDays(1)).FirstOrDefault() is { } ev && Once("tomorrow|" + day))
                yield return Make("\uE787", "#FF453A", I18n.T("Завтра") + (ev.At is DateTime t ? " " + I18n.T("в") + " " + t.ToString("H:mm") : ""), ev.Title, "calendar");

            if (On("evening") && now.Hour == 21 && Once("evening|" + day))
            {
                int min = PcWatch.Today.ActiveSec / 60, song = TrackBook.I.Total(1).Seconds / 60, done = Store.Data.Todos.Count(x => x.Done);
                var parts = new List<string> { $"{I18n.T("за ПК")} {min / 60} {I18n.T("ч")} {min % 60} {I18n.T("мин")}" };
                if (done > 0) parts.Add($"{I18n.T("дел")} {done}");
                if (Water.TodayMl > 0) parts.Add($"{I18n.T("вода")} {Water.TodayMl} {I18n.T("мл")}");
                if (song > 0) parts.Add($"{I18n.T("музыка")} {song} {I18n.T("мин")}");
                yield return Make("\uE9D2", "#BF5AF2", "Итоги дня", string.Join(" · ", parts), null);
            }

            if (On("music") && now.DayOfWeek == DayOfWeek.Sunday && now.Hour is >= 12 and < 22 && TrackBook.I.Total(7) is { Seconds: > 1800 } sum && Once("music|" + day))
                yield return Make("\uE8D6", "#FF375F", "Музыка за неделю", $"{sum.Seconds / 3600.0:0.#} {I18n.T("ч")}" + (sum.Artists.Count > 0 ? " · " + sum.Artists[0].Name : ""), "media");
        }

        static Activity Make(string glyph, string color, string title, string sub, string page) =>
            new() { Kind = "nudge", Glyph = glyph, Tint = ColorUtil.Parse(color, System.Windows.Media.Colors.White), Title = title, Sub = sub, Page = page, Seconds = 6, Wide = true };

        /// <summary>Чем завтрашний день заметно отличается от сегодняшнего; null — ничем.</summary>
        internal static string Shift(WeatherNow w)
        {
            if (w == null || w.Days.Count < 2) return null;
            var (a, b) = (w.Days[0], w.Days[1]);
            double d = b.Max - a.Max;
            bool wet = b.Code >= 51, wasWet = a.Code >= 51;
            double gust = w.DayGust.Count > 1 ? w.DayGust[1] : 0;
            if (d <= -6) return $"{I18n.T("Похолодает")}: {Wx.T(a.Max)} → {Wx.T(b.Max)}";
            if (d >= 6) return $"{I18n.T("Потеплеет")}: {Wx.T(a.Max)} → {Wx.T(b.Max)}";
            if (b.Min <= 0 && a.Min > 0) return I18n.T("Ночью первый минус") + ": " + Wx.T(b.Min);
            if (gust >= 17) return I18n.T("Сильный ветер, порывы") + " " + Wx.Wind(gust);
            if (wet && !wasWet) return I18n.T(WeatherService.Describe(b.Code).Text) + ", " + Wx.T(b.Max);
            return null;
        }
    }
}
