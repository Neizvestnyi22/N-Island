using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NIsland.Services
{
    /// <summary>
    /// «завтра в 18:00 забрать посылку», «через 20 минут чай», «по будням 9:00 планёрка», «25.12 подарки» — дата, время и повтор
    /// из обычной фразы на русском, украинском и английском. Общий разбор для задач, календаря и бота.
    /// </summary>
    public static class When
    {
        public readonly record struct Result(DateTime? At, bool HasTime, string Repeat, string Text)
        {
            /// <summary>Понятная подпись: «завтра, 18:00 · каждую неделю».</summary>
            public string Label => At is DateTime at ? Name(at, HasTime) + (Repeat == null ? "" : " · " + RepeatName(Repeat)) : "";
        }

        const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

        static readonly (string Key, Regex Rx)[] Repeats =
        {
            ("workdays", new(@"\b(по будням|каждый будний день|щобудня|по буднях|every weekday)\b", Opt)),
            ("day", new(@"\b(каждый день|ежедневно|щодня|кожного дня|every day|daily)\b", Opt)),
            ("week", new(@"\b(каждую неделю|еженедельно|щотижня|кожного тижня|every week|weekly)\b", Opt)),
            ("month", new(@"\b(каждый месяц|ежемесячно|щомісяця|every month|monthly)\b", Opt)),
            ("year", new(@"\b(каждый год|ежегодно|щороку|every year|yearly)\b", Opt)),
        };
        static readonly Regex In = new(@"\b(?:через|in)\s+(?:(\d{1,3}|полчаса|півгодини)\s*)?(полчаса|півгодини|минут[уы]?|мин|хвилин[уи]?|хв|minutes?|min|час(?:а|ов)?|ч|годин[уи]?|год|hours?|h|дн(?:я|ей|і|ів)|день|days?|недел[юиь]|тиж(?:день|ні|нів)|weeks?)\b", Opt);
        static readonly Regex Day = new(@"\b(сегодня|сьогодні|today|послезавтра|післязавтра|завтра|tomorrow)\b", Opt);
        static readonly Regex Date = new(@"\b(\d{1,2})[./](\d{1,2})(?:[./](\d{4}|\d{2}))?\b(?!:)", Opt);
        static readonly Regex Time = new(@"(?:\b(?:в|во|о|об|на|at)\s+)?\b([01]?\d|2[0-3]):([0-5]\d)\b", Opt);
        static readonly Regex Hour = new(@"\b(?:в|о|об|at)\s+([01]?\d|2[0-3])(?=\s|$|,)(?!\s*(?:шт|кг|раз|%|мин|дн|экз))", Opt);
        static readonly Regex Week = new(@"\b(?:(?:в|во|у|on)\s+|кажд(?:ый|ую|ое)\s+|кожн(?:ий|у|ої)\s+|every\s+)?(понедельник|понеділок|monday|пн|вторник|вівторок|tuesday|вт|сред[ау]|серед[ау]|wednesday|ср|четверг|четвер|thursday|чт|пятниц[ау]|п['’]ятниц[яю]|friday|пт|суббот[ау]|субот[ау]|saturday|сб|воскресенье|неділ[яю]|sunday|вс|нд)\b", Opt);
        static readonly Regex Half = new(@"(\b(?:в|во|о|об|на|к|до|at|by)\s+)(\d{1,2})(?:[:.]([0-5]\d))?(?:\s*(?:час(?:ов|а)?|годин[иі]))?\s*(утра|ранку|вечера|вечора|дня|ночи|ночі|a\.?m\b\.?|p\.?m\b\.?)", Opt);
        static readonly Regex EachWord = new(@"^\s*(кажд|кожн|every)", Opt);

        // начала названий месяцев на трёх языках: «31 декабря», «5 травня», «12 march»
        static readonly string[] Months =
        {
            "янв січ jan", "фев лют feb", "март берез mar", "апр квіт apr", "мая май трав may", "июн черв jun", "июл лип jul", "авг серп aug", "сент верес sep", "окт жовт oct", "нояб листоп nov", "дек груд dec",
        };
        static readonly Regex Named = new(@"(?<!\S)(\d{1,2})(?:-?го|-?е|st|nd|rd|th)?\s+(" + string.Join("|", Months.SelectMany(m => m.Split(' '))) + @")[а-яіїєa-z]*(?:\s+(20\d\d))?(?!\S)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>«Полтора часа», «четверть часа», «два с половиной часа» — в минутах.</summary>
        static readonly Regex Span = new(@"(?<!\S)(?:(?<a>полтора|полутора|півтор[аи]|an hour and a half|one and a half hours?)(?:\s+(?:часа|часов|години|годин))?|(?<b>час с половиной|година з половиною|годину з половиною)|(?<c>(?:без )?(?:четверть часа|чверть години)|a quarter of an hour|quarter of an hour)|(?<e>half an hour|пів ?години)|(?<d>\d{1,2}|два|дві|три|чотири|четыре)\s+(?:с половиной|з половиною|and a half)\s+(?:часа|часов|години|годин|hours))(?!\S)", Opt);

        public static Result Parse(string text, DateTime now)
        {
            text = Span.Replace(text ?? "", m =>
            {
                if (m.Groups["c"].Success) return m.Value.StartsWith("без") ? m.Value : "15 минут";
                if (m.Groups["e"].Success) return "30 минут";
                if (m.Groups["d"].Success) return (int)((int.TryParse(m.Groups["d"].Value, out var h) ? h : m.Groups["d"].Value[0] is 'д' ? 2 : m.Groups["d"].Value[0] is 'т' ? 3 : 4) * 60 + 30) + " минут";
                return "90 минут";
            });
            // «в шесть вечера», «at 6 pm», «о восьмій ранку»: часы без уточнения — утренние
            text = Half.Replace(text ?? "", m =>
            {
                int h = int.Parse(m.Groups[2].Value); var part = m.Groups[4].Value.ToLowerInvariant(); if (h > 12) return m.Groups[1].Value + h + ":" + (m.Groups[3].Success ? m.Groups[3].Value : "00");
                bool late = part[0] is 'в' or 'д' or 'p' || part.StartsWith("ноч") && h is >= 9 and < 12; if (late && h < 12) h += 12; else if (!late && h == 12) h = 0;
                return m.Groups[1].Value + h.ToString("00") + ":" + (m.Groups[3].Success ? m.Groups[3].Value : "00");
            });
            string rest = " " + (text ?? "").Trim() + " ", repeat = null;
            DateTime? date = null;
            TimeSpan? time = null;

            bool Take(Regex rx, Func<Match, bool> use)
            {
                var m = rx.Match(rest);
                if (!m.Success || !use(m)) return false;
                rest = rest.Remove(m.Index, m.Length).Insert(m.Index, " ");
                return true;
            }

            foreach (var (key, rx) in Repeats)
                if (Take(rx, _ => true)) { repeat = key; break; }

            if (Take(In, m =>
            {
                string unit = m.Groups[2].Value.ToLowerInvariant();
                int n = int.TryParse(m.Groups[1].Value, out var v) ? v : 1;
                if (unit is "полчаса" or "півгодини") { date = now.AddMinutes(30); time = date.Value.TimeOfDay; }
                else if (unit.StartsWith("мин") || unit.StartsWith("хв") || unit.StartsWith("min")) { date = now.AddMinutes(n); time = date.Value.TimeOfDay; }
                else if (unit[0] is 'ч' or 'г' or 'h') { date = now.AddHours(n); time = date.Value.TimeOfDay; }
                else if (unit[0] is 'н' or 'т' or 'w') date = now.Date.AddDays(7 * n);
                else date = now.Date.AddDays(n);
                return true;
            }) && time != null) return new(Trim(date.Value), true, repeat, Clean(rest));

            Take(Day, m => { date = now.Date.AddDays(m.Value.ToLowerInvariant() switch { "сегодня" or "сьогодні" or "today" => 0, "завтра" or "tomorrow" => 1, _ => 2 }); return true; });
            if (date == null) Take(Date, m =>
            {
                int d = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value), y = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : now.Year;
                if (y < 100) y += 2000;
                if (mo is < 1 or > 12 || d < 1 || y is < 2000 or > 2200 || d > DateTime.DaysInMonth(y, mo)) return false;
                date = new DateTime(y, mo, d);
                if (!m.Groups[3].Success && date < now.Date) date = date.Value.AddYears(1);
                return true;
            });
            if (date == null) Take(Named, m =>
            {
                int d = int.Parse(m.Groups[1].Value), mo = 1 + Array.FindIndex(Months, set => set.Split(' ').Any(m.Groups[2].Value.ToLowerInvariant().StartsWith));
                if (mo < 1 || d < 1 || d > DateTime.DaysInMonth(2028, mo)) return false;
                int y = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : now.Year;
                if (y is < 2000 or > 2200) return false;
                DateTime In(int year) => new(year, mo, Math.Min(d, DateTime.DaysInMonth(year, mo)));
                date = m.Groups[3].Success || In(y) >= now.Date ? In(y) : In(y + 1);
                return true;
            });
            if (date == null) Take(Week, m =>
            {
                int want = DayOf(m.Groups[1].Value.ToLowerInvariant());
                date = now.Date.AddDays((want - (int)now.DayOfWeek + 7) % 7);
                if (EachWord.IsMatch(m.Value)) repeat ??= "week";
                return true;
            });
            if (!Take(Time, m => { time = new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0); return true; }))
                Take(Hour, m => { time = new TimeSpan(int.Parse(m.Groups[1].Value), 0, 0); return true; });

            if (date == null && time == null && repeat == null) return new(null, false, null, (text ?? "").Trim());
            bool anyDay = date == null;
            var at = (date ?? now.Date) + (time ?? TimeSpan.Zero);
            // «в 9:00», а уже полдень — значит, завтра; то же для дня недели, который совпал с сегодняшним
            if (time != null && at <= now) at = anyDay ? at.AddDays(1) : date == now.Date && Week.IsMatch(text) ? at.AddDays(7) : at;
            if (repeat == "workdays") while (at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) at = at.AddDays(1);
            return new(at, time != null, repeat, Clean(rest));
        }

        static DateTime Trim(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
        static string Clean(string s) => Regex.Replace(s, @"\s{2,}", " ").Trim(' ', ',', '-', '—', ':');

        static int DayOf(string w) =>
            w.StartsWith("понед") || w is "monday" or "пн" ? 1 : w.StartsWith("вт") || w.StartsWith("вів") || w == "tuesday" ? 2 :
            w.StartsWith("ср") || w.StartsWith("серед") || w == "wednesday" ? 3 : w.StartsWith("чет") || w is "thursday" or "чт" ? 4 :
            w.StartsWith("п") || w == "friday" ? 5 : w.StartsWith("с") ? w == "sunday" ? 0 : 6 : 0;

        /// <summary>Следующий раз строго после from.</summary>
        public static DateTime Next(DateTime at, string repeat, DateTime from)
        {
            var next = at;
            for (int i = 1; next <= from && i < 4000; i++)
                next = repeat switch
                {
                    "week" => at.AddDays(7 * i),
                    "month" => at.AddMonths(i),
                    "year" => at.AddYears(i),
                    _ => at.AddDays(i),
                };
            if (repeat == "workdays") while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) next = next.AddDays(1);
            return next;
        }

        /// <summary>Попадает ли повторяющееся событие на этот день.</summary>
        public static bool Occurs(DateTime start, string repeat, DateTime day)
        {
            start = start.Date; day = day.Date;
            if (day == start) return true;
            if (repeat == null || day < start) return false;
            return repeat switch
            {
                "day" => true,
                "workdays" => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
                "week" => (day - start).Days % 7 == 0,
                "month" => day.Day == Math.Min(start.Day, DateTime.DaysInMonth(day.Year, day.Month)),
                "year" => day.Month == start.Month && day.Day == Math.Min(start.Day, DateTime.DaysInMonth(day.Year, day.Month)),
                _ => false,
            };
        }

        public static string RepeatName(string repeat) => repeat switch
        {
            "day" => Core.I18n.T("каждый день"), "workdays" => Core.I18n.T("по будням"), "week" => Core.I18n.T("каждую неделю"),
            "month" => Core.I18n.T("каждый месяц"), "year" => Core.I18n.T("каждый год"), _ => "",
        };

        public static string Name(DateTime at, bool time)
        {
            int days = (at.Date - DateTime.Today).Days;
            string day = days switch
            {
                0 => Core.I18n.T("сегодня"), 1 => Core.I18n.T("завтра"), -1 => Core.I18n.T("вчера"),
                > 1 and < 7 => at.ToString("dddd", Core.Fmt.Ru),
                _ => at.ToString(at.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", Core.Fmt.Ru),
            };
            return time ? day + ", " + at.ToString("HH:mm", CultureInfo.InvariantCulture) : day;
        }
    }
}
