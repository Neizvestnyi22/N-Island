using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Календари iCal (.ics): разовые события и повторы DAILY / WEEKLY / MONTHLY / YEARLY с INTERVAL, COUNT, UNTIL, BYDAY («2TU», «-1FR»),
    /// BYMONTHDAY, BYMONTH, BYSETPOS, EXDATE, RDATE и перенесёнными встречами (RECURRENCE-ID). Повторы считаются во времени того пояса,
    /// в котором создано событие, — переход на летнее время ничего не сдвигает.
    /// </summary>
    public static class Ics
    {
        /// <summary>Время события: показания часов + пояс (null — местное) или целый день.</summary>
        readonly record struct When(DateTime Wall, TimeZoneInfo Zone, bool AllDay)
        {
            public DateTime Local => ToLocal(Wall, AllDay ? null : Zone);
        }

        sealed class Ev
        {
            public readonly Dictionary<string, (string Params, string Value)> P = new(StringComparer.OrdinalIgnoreCase);
            public readonly List<When> Ex = new(), Extra = new();
            public string this[string k] => P.TryGetValue(k, out var v) ? v.Value : "";
        }

        static DateTime ToLocal(DateTime wall, TimeZoneInfo zone)
        {
            if (zone == null) return DateTime.SpecifyKind(wall, DateTimeKind.Local);
            wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);   // «несуществующий» час при переводе часов вперёд
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(wall, zone, TimeZoneInfo.Local), DateTimeKind.Local);
        }

        public static List<(DateTime Start, DateTime End, string Title, string Where, bool AllDay)> Parse(string text, DateTime from, DateTime to)
        {
            // склеиваем перенесённые строки (продолжение начинается с пробела или табуляции)
            var lines = Regex.Replace((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), @"\n[ \t]", "").Split('\n');
            var zones = Zones(lines);
            var events = new List<Ev>();
            Ev ev = null;
            int nested = 0;   // внутри события бывает VALARM со своими SUMMARY, DURATION и DESCRIPTION — их не читаем
            foreach (var line in lines)
            {
                if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                {
                    if (ev != null) nested++;
                    else if (line.Trim().Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { ev = new Ev(); nested = 0; }
                    continue;
                }
                if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
                {
                    if (ev == null) continue;
                    if (nested > 0) { nested--; continue; }
                    events.Add(ev);
                    ev = null;
                    continue;
                }
                if (ev == null || nested > 0 || !Split(line, out var name, out var prms, out var value)) continue;
                if (name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase) || name.Equals("RDATE", StringComparison.OrdinalIgnoreCase))
                {
                    var list = name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase) ? ev.Ex : ev.Extra;
                    foreach (var v in value.Split(',')) if (TryDate(prms, v.Split('/')[0], zones, out var d)) list.Add(d);
                    continue;
                }
                ev.P[name] = (prms, value);
            }

            // перенесённые и отменённые встречи серии идут отдельными событиями с тем же UID — исходную дату из серии убираем
            var moved = new Dictionary<string, List<When>>();
            foreach (var e in events)
                if (e["UID"] != "" && e.P.TryGetValue("RECURRENCE-ID", out var rid) && TryDate(rid.Params, rid.Value, zones, out var d))
                {
                    if (!moved.TryGetValue(e["UID"], out var l)) moved[e["UID"]] = l = new();
                    l.Add(d);
                }

            var res = new List<(DateTime, DateTime, string, string, bool)>();
            foreach (var e in events)
            {
                if (!e.P.ContainsKey("RECURRENCE-ID") && moved.TryGetValue(e["UID"], out var l)) e.Ex.AddRange(l);
                try { Expand(e, zones, from, to, res); }
                catch (Exception x) when (x is ArgumentException or OverflowException or FormatException) { }   // одно кривое событие не ломает весь календарь
            }
            return res;
        }

        /// <summary>«ИМЯ;ПАРАМ="a:b":значение» — двоеточие внутри кавычек не считается.</summary>
        static bool Split(string line, out string name, out string prms, out string value)
        {
            name = prms = value = "";
            bool q = false;
            int semi = -1;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') q = !q;
                else if (q) continue;
                else if (c == ';' && semi < 0) semi = i;
                else if (c == ':')
                {
                    if (i == 0) return false;
                    name = semi < 0 ? line[..i] : line[..semi];
                    prms = semi < 0 ? "" : line[(semi + 1)..i];
                    value = line[(i + 1)..];
                    return true;
                }
            }
            return false;
        }

        /// <summary>Свои пояса файла (VTIMEZONE): понадобятся, если Windows не знает такого имени.</summary>
        static Dictionary<string, TimeSpan> Zones(string[] lines)
        {
            var res = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
            string id = null;
            bool std = false;
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l == "BEGIN:VEVENT") { id = null; std = false; }
                else if (l == "BEGIN:VTIMEZONE") id = "";
                else if (l == "END:VTIMEZONE") id = null;
                else if (id == null) continue;
                else if (l.StartsWith("TZID")) id = l[(l.IndexOf(':') + 1)..].Trim('"');
                else if (l == "BEGIN:STANDARD") std = true;
                else if (l == "END:STANDARD") std = false;
                else if (std && id != "" && Regex.Match(l, @"^TZOFFSETTO:([+-])(\d\d)(\d\d)") is { Success: true } m)
                    res[id] = new TimeSpan(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), 0) * (m.Groups[1].Value == "-" ? -1 : 1);
            }
            return res;
        }

        static string Unescape(string s) => Regex.Replace(s ?? "", @"\\(.)", m => m.Groups[1].Value is "n" or "N" ? " " : m.Groups[1].Value).Trim();

        static void Expand(Ev ev, Dictionary<string, TimeSpan> zones, DateTime from, DateTime to, List<(DateTime, DateTime, string, string, bool)> res)
        {
            if (ev["STATUS"].Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) return;
            if (!ev.P.TryGetValue("DTSTART", out var ds) || !TryDate(ds.Params, ds.Value, zones, out var start)) return;
            var len = start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
            if (ev.P.TryGetValue("DTEND", out var de) && TryDate(de.Params, de.Value, zones, out var end)) len = end.Local - start.Local;
            else if (ev.P.TryGetValue("DURATION", out var du)) len = ParseDuration(du.Value);
            else if (!start.AllDay) len = TimeSpan.FromHours(1);
            if (start.AllDay) len = TimeSpan.FromDays(Math.Max(1, Math.Round(len.TotalDays)));   // сутки с переводом часов — 23 или 25 часов
            if (len < TimeSpan.Zero) len = TimeSpan.Zero;
            string title = Unescape(ev["SUMMARY"]) is { Length: > 0 } s ? s : I18n.T("Событие");
            string where = Unescape(ev["LOCATION"]);

            void Add(When w)
            {
                var at = w.Local;
                if (ev.Ex.Any(x => x.AllDay ? x.Wall.Date == w.Wall.Date : Math.Abs((x.Local - at).TotalMinutes) < 1)) return;
                var fin = w.AllDay ? w.Wall.AddDays(len.TotalDays) : at + len;
                if (fin >= from && at <= to) res.Add((at, fin, title, where, w.AllDay));
            }

            foreach (var x in ev.Extra) if (x.Wall != start.Wall) Add(x);
            if (ev["RRULE"] == "") { Add(start); return; }
            foreach (var wall in Repeat(ev["RRULE"], start, zones, to)) Add(start with { Wall = wall });
        }

        /// <summary>Все даты повтора (показания часов в поясе события) по порядку, не позже to.</summary>
        static IEnumerable<DateTime> Repeat(string text, When start, Dictionary<string, TimeSpan> zones, DateTime to)
        {
            var rule = text.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0].Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
            string R(string k) => rule.TryGetValue(k, out var v) ? v : "";
            List<int> Nums(string k) => R(k).Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(x => x != 0).ToList();
            string freq = R("FREQ").ToUpperInvariant();
            int interval = int.TryParse(R("INTERVAL"), out var iv) && iv > 0 ? iv : 1;
            int count = int.TryParse(R("COUNT"), out var cv) ? cv : int.MaxValue;
            When? until = TryDate("", R("UNTIL"), zones, out var ud) ? ud : null;
            var byDay = R("BYDAY").Split(',').Select(x => Regex.Match(x.Trim().ToUpperInvariant(), @"^([+-]?\d+)?(MO|TU|WE|TH|FR|SA|SU)$")).Where(m => m.Success)
                .Select(m => (N: m.Groups[1].Success ? int.Parse(m.Groups[1].Value, NumberStyles.AllowLeadingSign) : 0, Day: Day(m.Groups[2].Value))).ToList();
            List<int> byMonthDay = Nums("BYMONTHDAY"), byMonth = Nums("BYMONTH"), setPos = Nums("BYSETPOS");
            int wkst = (int)(R("WKST") is { Length: 2 } ws ? Day(ws.ToUpperInvariant()) : DayOfWeek.Monday);
            var day0 = start.Wall.Date;
            var time = start.Wall.TimeOfDay;

            bool DayOk(DateTime d) => (byMonth.Count == 0 || byMonth.Contains(d.Month))
                && (byMonthDay.Count == 0 || byMonthDay.Any(n => n > 0 ? d.Day == n : d.Day == DateTime.DaysInMonth(d.Year, d.Month) + 1 + n));

            IEnumerable<DateTime> InMonth(int y, int m)
            {
                int days = DateTime.DaysInMonth(y, m);
                if (byDay.Count == 0 && byMonthDay.Count == 0) return day0.Day <= days ? new[] { new DateTime(y, m, day0.Day) } : Array.Empty<DateTime>();   // 31-го числа в коротком месяце нет — пропускаем
                return Enumerable.Range(1, days).Select(n => new DateTime(y, m, n)).Where(d => DayOk(d)
                    && (byDay.Count == 0 || byDay.Any(b => b.Day == d.DayOfWeek && (b.N == 0 || (b.N > 0 ? (d.Day - 1) / 7 + 1 == b.N : (days - d.Day) / 7 + 1 == -b.N)))));
            }

            int n = 0;
            for (int step = 0; step < 40000; step++)
            {
                DateTime period;
                IEnumerable<DateTime> days;
                switch (freq)
                {
                    case "DAILY":
                        period = day0.AddDays((double)step * interval);
                        days = DayOk(period) && (byDay.Count == 0 || byDay.Any(b => b.Day == period.DayOfWeek)) ? new[] { period } : Array.Empty<DateTime>();
                        break;
                    case "WEEKLY":
                        period = day0.AddDays(-(((int)day0.DayOfWeek - wkst + 7) % 7) + 7.0 * step * interval);
                        var week = period;
                        days = Enumerable.Range(0, 7).Select(d => week.AddDays(d)).Where(d => (byDay.Count == 0 ? d.DayOfWeek == day0.DayOfWeek : byDay.Any(b => b.Day == d.DayOfWeek)) && (byMonth.Count == 0 || byMonth.Contains(d.Month)));
                        break;
                    case "MONTHLY":
                        period = new DateTime(day0.Year, day0.Month, 1).AddMonths(step * interval);
                        days = byMonth.Count == 0 || byMonth.Contains(period.Month) ? InMonth(period.Year, period.Month) : Array.Empty<DateTime>();
                        break;
                    case "YEARLY":
                        period = new DateTime(day0.Year + step * interval, 1, 1);
                        int year = period.Year;
                        days = (byMonth.Count > 0 ? byMonth.Where(m => m is >= 1 and <= 12).OrderBy(m => m) : (IEnumerable<int>)new[] { day0.Month }).SelectMany(m => InMonth(year, m));
                        break;
                    default:
                        yield return start.Wall;
                        yield break;
                }
                if (period > to.AddDays(2)) yield break;
                if (setPos.Count > 0)
                {
                    var all = days.ToList();
                    days = setPos.Select(p => p > 0 ? p - 1 : all.Count + p).Where(i => i >= 0 && i < all.Count).Distinct().OrderBy(i => i).Select(i => all[i]).ToList();
                }
                foreach (var d in days)
                {
                    var w = d + time;
                    if (w < start.Wall) continue;
                    if (until is { } u && (u.AllDay ? d > u.Wall.Date : (start with { Wall = w }).Local > u.Local)) yield break;
                    if (++n > count) yield break;
                    yield return w;
                }
            }
        }

        static DayOfWeek Day(string s) => s switch
        {
            "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
            "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, _ => DayOfWeek.Sunday,
        };

        static TimeSpan ParseDuration(string s)
        {
            var m = Regex.Match(s, @"P(?:(\d{1,6})W)?(?:(\d{1,6})D)?(?:T(?:(\d{1,6})H)?(?:(\d{1,6})M)?(?:(\d{1,6})S)?)?");
            int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
            return m.Success ? new TimeSpan(G(1) * 7 + G(2), G(3), G(4), G(5)) : TimeSpan.FromHours(1);
        }

        /// <summary>20261103 (весь день), 20261103T120000Z (UTC), 20261103T120000 с TZID или местное.</summary>
        static bool TryDate(string prms, string v, Dictionary<string, TimeSpan> zones, out When w)
        {
            w = default;
            v = (v ?? "").Trim();
            bool allDay = v.Length == 8;
            bool utc = v.EndsWith('Z');
            if (!DateTime.TryParseExact(v.TrimEnd('Z'), allDay ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
            TimeZoneInfo zone = utc ? TimeZoneInfo.Utc : null;
            if (!allDay && !utc && Regex.Match(prms ?? "", @"TZID=(?:""([^""]+)""|([^;:""]+))", RegexOptions.IgnoreCase) is { Success: true } tz)
            {
                var id = tz.Groups[1].Success ? tz.Groups[1].Value : tz.Groups[2].Value;
                if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out zone) && zones.TryGetValue(id, out var off))
                    zone = TimeZoneInfo.CreateCustomTimeZone("ics" + off, off, "ics", "ics");
            }
            w = new When(d, zone, allDay);
            return true;
        }
    }

    /// <summary>Запись ленты. Id — постоянный признак записи; Dated — дата взята из ленты, а не придумана.</summary>
    public record RssItem(DateTime At, string Title, string Link, string Feed, string Id, bool Dated);

    /// <summary>Ленты RSS 0.9–2.0, RDF и Atom.</summary>
    public static class Rss
    {
        /// <summary>Из байтов — чтобы сработала кодировка, указанная в самой ленте (windows-1251 и другие).</summary>
        public static List<RssItem> Parse(byte[] data, string url = null)
        {
            int skip = 0;
            while (skip < data.Length && data[skip] is 0x20 or 0x0A or 0x0D or 0x09) skip++;   // пробелы перед <?xml — ошибка в XML, но встречаются
            try { return Read(Load(new MemoryStream(data, skip, data.Length - skip)), url); }
            catch (XmlException)
            {
                var head = Encoding.ASCII.GetString(data, skip, Math.Min(200, data.Length - skip));
                var enc = Encoding.UTF8;
                if (Regex.Match(head, @"encoding=[""']([\w-]+)") is { Success: true } m) try { enc = Encoding.GetEncoding(m.Groups[1].Value); } catch (ArgumentException) { }
                return Parse(enc.GetString(data), url);
            }
        }

        public static List<RssItem> Parse(string xml, string url = null)
        {
            xml = (xml ?? "").TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            // &nbsp;, &laquo; и одинокие «&» — частая ошибка лент: в XML такие знаки нужно объявлять
            xml = Regex.Replace(xml, @"&(?!(?:amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)", "&amp;");
            xml = Regex.Replace(xml, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "");
            return Read(Load(new StringReader(xml)), url);
        }

        static readonly XmlReaderSettings Safe = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        static XDocument Load(Stream s) { using var r = XmlReader.Create(s, Safe); return XDocument.Load(r); }
        static XDocument Load(TextReader s) { using var r = XmlReader.Create(s, Safe); return XDocument.Load(r); }

        static List<RssItem> Read(XDocument doc, string url)
        {
            var root = doc.Root;
            bool atom = root.Name.LocalName == "feed";
            var ch = atom ? root : root.Elements().FirstOrDefault(x => x.Name.LocalName == "channel") ?? root;
            string feed = Clean(One(ch, "title")) is { Length: > 0 } t ? t : atom ? "Atom" : "RSS";
            var res = new List<RssItem>();
            foreach (var e in root.Descendants().Where(x => x.Name.LocalName == (atom ? "entry" : "item")))
            {
                string id = One(e, atom ? "id" : "guid"), link = Link(e);
                if (link == "" && id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) link = id;
                if (link != "" && url != null && Uri.TryCreate(url, UriKind.Absolute, out var b) && Uri.TryCreate(b, link, out var abs)) link = abs.AbsoluteUri;
                string title = Clean(One(e, "title"));
                if (title == "") title = Clean(One(e, "description")) is { Length: > 0 } d ? (d.Length > 120 ? d[..120] + "…" : d) : link;
                bool dated = Date(new[] { "pubDate", "published", "date", "updated" }.Select(k => One(e, k)).FirstOrDefault(x => x != ""), out var at);
                if (!dated) at = DateTime.Today.AddMinutes(-res.Count);
                res.Add(new RssItem(at, title, link, feed, id != "" ? id : link != "" ? link : title, dated));
            }
            return res;
        }

        static string One(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name && x.Value.Trim() != "")?.Value.Trim() ?? "";

        static string Link(XElement e)
        {
            var links = e.Elements().Where(x => x.Name.LocalName == "link").ToList();
            return links.FirstOrDefault(x => x.Attribute("href") == null && x.Value.Trim() != "")?.Value.Trim()
                ?? links.FirstOrDefault(x => (string)x.Attribute("rel") is null or "alternate")?.Attribute("href")?.Value.Trim() ?? "";
        }

        static string Clean(string s) => Regex.Replace(System.Net.WebUtility.HtmlDecode(System.Net.WebUtility.HtmlDecode(s ?? "")), @"<[^>]+>|\s+", " ").Trim();

        static readonly Dictionary<string, string> UsZones = new() { ["EST"] = "-0500", ["EDT"] = "-0400", ["CST"] = "-0600", ["CDT"] = "-0500", ["MST"] = "-0700", ["MDT"] = "-0600", ["PST"] = "-0800", ["PDT"] = "-0700" };

        static bool Date(string s, out DateTime d)
        {
            d = default;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = Regex.Replace(s.Trim(), @"\s(GMT|UT|UTC|Z)$", " +0000");
            s = Regex.Replace(s, @"\s([ECMP][SD]T)$", m => " " + UsZones[m.Groups[1].Value]);
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var o)) { d = o.LocalDateTime; return true; }
            // неизвестный пояс или день недели на другом языке — берём саму дату
            var m2 = Regex.Match(s, @"\d{1,2}\s\w{3}\s\d{4}\s\d{2}:\d{2}(:\d{2})?");
            return m2.Success && DateTime.TryParse(m2.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }
    }
}
