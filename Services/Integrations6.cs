using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  2.6: видео, космос, гонки, праздники, рынок, сбои сервисов — всё без ключей
    // =====================================================================

    /// <summary>Новые видео на выбранных каналах YouTube (открытая лента канала, без ключа).</summary>
    public class YouTubeHub : Integration
    {
        public override string Key => "youtube";
        public override string Name => "YouTube: новые видео";
        public override string Glyph => "\uE714";
        public override string Color => "#FF3B30";
        public override string Desc => "Всплывашка, когда на выбранных каналах выходит видео. Без входа в аккаунт и без ключа";
        public override HubField[] Fields => new[]
        {
            new HubField("channels", "Каналы", "@имя или ссылка на канал — каждый с новой строки", "multi"),
            new HubField("shorts", "Сообщать и о Shorts", "", "bool", Required: false, Default: "0"),
        };
        public override int PollSeconds => 900;

        static readonly XNamespace A = "http://www.w3.org/2005/Atom", Yt = "http://www.youtube.com/xml/schemas/2015";

        /// <summary>«@имя», ссылка или готовый идентификатор → идентификатор канала. Найденное запоминается.</summary>
        async Task<string> ChannelId(string raw)
        {
            var m = Regex.Match(raw, @"UC[\w-]{22}");
            if (m.Success) return m.Value;
            m = Regex.Match(raw, @"@([\w.\-·]{2,60})");
            var name = m.Success ? m.Groups[1].Value : raw.Trim().TrimStart('@');
            if (!Regex.IsMatch(name, @"^[\w.\-·]{2,60}$")) throw new InvalidOperationException("Не похоже на канал YouTube");
            var key = "id:" + name.ToLowerInvariant();
            if (St(key) is { Length: > 0 } known) return known;
            var page = await Http.GetStringAsync("https://www.youtube.com/@" + Esc(name));
            m = Regex.Match(page, "\"externalId\":\"(UC[\\w-]{22})\"");
            if (!m.Success) m = Regex.Match(page, @"youtube\.com/channel/(UC[\w-]{22})");
            if (!m.Success) throw new InvalidOperationException("Канал не найден");
            SetSt(key, m.Groups[1].Value);
            return m.Groups[1].Value;
        }

        public override async Task Poll()
        {
            var rows = new List<(DateTime At, HubRow Row)>();
            int good = 0;
            string lastError = null;
            foreach (var raw in Lines("channels").Take(25))
            {
                try
                {
                    var id = await ChannelId(raw);
                    var x = XDocument.Parse(await Http.GetStringAsync("https://www.youtube.com/feeds/videos.xml?channel_id=" + id));
                    good++;
                    var channel = x.Root?.Element(A + "title")?.Value ?? raw;
                    var list = x.Root.Elements(A + "entry").Select(e => (
                        Id: (string)e.Element(Yt + "videoId"), Title: (string)e.Element(A + "title") ?? "",
                        Url: (string)e.Elements(A + "link").FirstOrDefault()?.Attribute("href") ?? "",
                        At: DateTime.TryParse((string)e.Element(A + "published"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue))
                        .Where(v => v.Url.StartsWith("https://www.youtube.com/", StringComparison.Ordinal) && (Flag("shorts") || !v.Url.Contains("/shorts/")))
                        .OrderByDescending(v => v.At).ToList();
                    var stamp = "last:" + id;
                    var before = long.TryParse(St(stamp), out var t) ? t : 0;
                    if (before > 0)
                        foreach (var v in list.Where(v => v.At.Ticks > before).OrderBy(v => v.At).TakeLast(2))
                            Notify(channel, v.Title, v.Url);
                    if (list.Count > 0 && list[0].At.Ticks > before) SetSt(stamp, list[0].At.Ticks.ToString());
                    rows.AddRange(list.Take(4).Select(v => (v.At, new HubRow { Title = v.Title, Sub = channel + " · " + v.At.ToString("d MMM, HH:mm", Fmt.Ru), Url = v.Url })));
                }
                catch (Exception e)
                {
                    lastError = Integrations.Reason(e);
                    rows.Add((DateTime.MinValue, new HubRow { Title = raw, Sub = "Ошибка: " + lastError }));
                }
            }
            if (good == 0 && lastError != null) throw new InvalidOperationException(lastError);
            Rows = rows.OrderByDescending(r => r.At).Take(20).Select(r => r.Row).ToList();
            Status = $"Каналов: {good}";
        }
    }

    /// <summary>Ближайшие пуски ракет (The Space Devs).</summary>
    public class LaunchesHub : Integration
    {
        public override string Key => "launches";
        public override string Name => "Пуски ракет";
        public override string Glyph => "\uE945";
        public override string Color => "#5E5CE6";
        public override string Desc => "Ближайшие космические пуски: ракета, космодром и время по твоим часам, напоминание перед стартом. Без регистрации";
        public override string HelpUrl => "https://thespacedevs.com";
        public override HubField[] Fields => new[]
        {
            new HubField("before", "Напомнить за, минут", "15; 0 — не напоминать", Required: false, Default: "15"),
            new HubField("only", "Только эти", "например: SpaceX, Starship, Союз — пусто: все", Required: false),
        };
        // у сервиса лимит 15 запросов в час с одного адреса — спрашиваем раз в 20 минут, а напоминание считаем по времени
        public override int PollSeconds => 300;

        List<(string Id, string Name, string Where, string Company, string State, DateTime At, bool Exact)> _list = new();
        DateTime _loaded;

        public override async Task Poll()
        {
            if ((DateTime.Now - _loaded).TotalMinutes >= 20 || _list.Count == 0)
            {
                using var doc = await Integrations.GetJson("https://ll.thespacedevs.com/2.3.0/launches/upcoming/?limit=20&mode=normal");
                var list = new List<(string, string, string, string, string, DateTime, bool)>();
                foreach (var l in doc.RootElement.GetProperty("results").EnumerateArray())
                {
                    if (!DateTime.TryParse(Integrations.S(l, "net"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) continue;
                    string where = l.TryGetProperty("pad", out var pad) && pad.ValueKind == JsonValueKind.Object && pad.TryGetProperty("location", out var loc) ? Integrations.S(loc, "name") : "";
                    string company = l.TryGetProperty("launch_service_provider", out var sp) ? Integrations.S(sp, "name") : "";
                    string state = l.TryGetProperty("status", out var st) ? Integrations.S(st, "abbrev") : "";
                    string precision = l.TryGetProperty("net_precision", out var np) ? Integrations.S(np, "abbrev") : "";
                    list.Add((Integrations.S(l, "id"), Integrations.S(l, "name"), where, company, state, at.ToLocalTime(), precision is "SEC" or "MIN" or "HR"));
                }
                _list = list;
                _loaded = DateTime.Now;
            }
            var only = Lines("only").ToList();
            var items = _list.Where(x => x.At > DateTime.Now.AddMinutes(-30) && x.State is not ("Success" or "Failure" or "Partial Failure"))
                             .Where(x => only.Count == 0 || only.Any(o => (x.Name + " " + x.Company + " " + x.Where).Contains(o, StringComparison.OrdinalIgnoreCase)))
                             .OrderBy(x => x.At).Take(12).ToList();
            int before = int.TryParse(V("before"), out var b) ? Math.Clamp(b, 0, 600) : 15;
            var told = (St("told") ?? "").Split(',').Where(x => x != "").ToList();
            foreach (var x in items.Where(x => x.Exact && before > 0))
            {
                double left = (x.At - DateTime.Now).TotalMinutes;
                if (left <= 0 || left > before || told.Contains(x.Id)) continue;
                told.Add(x.Id);
                SetSt("told", string.Join(",", told.TakeLast(60)));
                Notify($"Пуск через {Math.Max(1, (int)Math.Round(left))} мин", x.Name, "https://spacelaunchnow.me/launch/" + x.Id);
            }
            Rows = items.Select(x => new HubRow
            {
                Title = x.Name.Replace(" | ", " — "),
                Sub = string.Join(" · ", new[] { x.Exact ? x.At.ToString("d MMM, HH:mm", Fmt.Ru) : x.At.ToString("d MMM", Fmt.Ru) + ", время уточняется", x.Where }.Where(s => s != "")),
                Url = "https://spacelaunchnow.me/launch/" + x.Id,
            }).ToList();
            Status = items.Count == 0 ? "Пусков не найдено" : "Ближайший: " + items[0].At.ToString("d MMM, HH:mm", Fmt.Ru);
        }
    }

    /// <summary>Формула-1: календарь гонок, сессии и таблица пилотов (Jolpica, продолжение Ergast).</summary>
    public class Formula1Hub : Integration
    {
        public override string Key => "f1";
        public override string Name => "Формула-1";
        public override string Glyph => "\uE7C1";
        public override string Color => "#E10600";
        public override string Desc => "Ближайшая гонка и квалификация по твоему времени, напоминание перед стартом, первые места чемпионата. Без регистрации";
        public override HubField[] Fields => new[] { new HubField("before", "Напомнить за, минут", "30; 0 — не напоминать", Required: false, Default: "30") };
        public override int PollSeconds => 300;

        readonly List<(string Race, string Kind, DateTime At, string Url)> _sessions = new();
        List<HubRow> _table = new();
        DateTime _loaded;

        static readonly (string Json, string Name)[] Kinds =
            { ("SprintQualifying", "квалификация к спринту"), ("Sprint", "спринт"), ("Qualifying", "квалификация") };

        static DateTime? When(JsonElement e)
        {
            var date = Integrations.S(e, "date"); var time = Integrations.S(e, "time");
            return time != "" && DateTime.TryParse(date + "T" + time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime() : null;
        }

        async Task Load()
        {
            _sessions.Clear();
            // зимой новый сезон уже открыт, но календарь ещё пуст — это не ошибка
            using (var doc = await Integrations.GetJson("https://api.jolpi.ca/ergast/f1/current.json?limit=40"))
                foreach (var r in doc.RootElement.GetProperty("MRData").GetProperty("RaceTable").GetProperty("Races").EnumerateArray())
                {
                    string name = Integrations.S(r, "raceName"), url = Integrations.S(r, "url");
                    foreach (var (json, kind) in Kinds)
                        if (r.TryGetProperty(json, out var s) && When(s) is { } at) _sessions.Add((name, kind, at, url));
                    if (When(r) is { } race) _sessions.Add((name, "гонка", race, url));
                }
            using (var doc = await Integrations.GetJson("https://api.jolpi.ca/ergast/f1/current/driverStandings.json?limit=5"))
            {
                var lists = doc.RootElement.GetProperty("MRData").GetProperty("StandingsTable").GetProperty("StandingsLists");
                _table = lists.GetArrayLength() == 0 ? new() : lists[0].GetProperty("DriverStandings").EnumerateArray().Take(5).Select(d =>
                {
                    var p = d.GetProperty("Driver");
                    var team = d.TryGetProperty("Constructors", out var c) && c.GetArrayLength() > 0 ? Integrations.S(c[c.GetArrayLength() - 1], "name") : "";
                    return new HubRow { Title = $"{Integrations.S(d, "position")}. {Integrations.S(p, "givenName")} {Integrations.S(p, "familyName")}", Sub = $"{Integrations.S(d, "points")} очк. · побед: {Integrations.S(d, "wins")} · {team}", Url = Integrations.S(p, "url") };
                }).ToList();
            }
            _loaded = DateTime.Now;
        }

        public override async Task Poll()
        {
            if ((DateTime.Now - _loaded).TotalHours >= 6) await Load();
            var next = _sessions.Where(s => s.At > DateTime.Now.AddHours(-2)).OrderBy(s => s.At).Take(5).ToList();
            int before = int.TryParse(V("before"), out var b) ? Math.Clamp(b, 0, 600) : 30;
            foreach (var s in next)
            {
                double left = (s.At - DateTime.Now).TotalMinutes;
                var mark = s.Race + s.Kind + s.At.ToString("yyyyMMdd");
                if (before == 0 || left <= 0 || left > before || St("told") == mark) continue;
                SetSt("told", mark);
                Notify($"Формула-1: {s.Kind} через {Math.Max(1, (int)Math.Round(left))} мин", s.Race, s.Url);
            }
            Rows = next.Select(s => new HubRow { Title = $"{s.Race} — {s.Kind}", Sub = s.At.ToString("ddd, d MMM, HH:mm", Fmt.Ru), Url = s.Url }).Concat(_table).ToList();
            Status = next.Count > 0 ? $"{Fmt.Cap(next[0].Kind)}: {next[0].At.ToString("d MMM, HH:mm", Fmt.Ru)}" : "Календарь нового сезона ещё не опубликован";
        }
    }

    /// <summary>Государственные праздники (Nager.Date).</summary>
    public class HolidaysHub : Integration
    {
        public override string Key => "holidays";
        public override string Name => "Праздники и выходные";
        public override string Glyph => "\uE734";
        public override string Color => "#FF9F0A";
        public override string Desc => "Ближайшие государственные праздники твоей страны и напоминание накануне. Без регистрации";
        public override HubField[] Fields => new[]
        {
            new HubField("country", "Страна", "код из двух букв: UA, PL, DE; пусто — из «Обслуживания» или Windows", Required: false),
            new HubField("eve", "Напомнить накануне вечером", "", "bool", Required: false, Default: "1"),
        };
        public override int PollSeconds => 1800;

        List<(DateTime Day, string Name, string En)> _list = new();
        string _for = "";
        DateTime _loaded;

        public override async Task Poll()
        {
            var country = V("country").Trim().ToUpperInvariant();
            if (country == "") country = (Store.Settings.HolidayCountry ?? "").Trim().ToUpperInvariant();
            if (country == "") country = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            if (!Regex.IsMatch(country, "^[A-Z]{2}$")) throw new InvalidOperationException("Код страны — две латинские буквы, например UA");
            if (_for != country || (DateTime.Now - _loaded).TotalHours >= 12)
            {
                using var doc = await Integrations.GetJson("https://date.nager.at/api/v3/NextPublicHolidays/" + country);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("Для этой страны данных нет");
                _list = doc.RootElement.EnumerateArray()
                    .Select(h => (Day: DateTime.TryParseExact(Integrations.S(h, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue, Name: Integrations.S(h, "localName"), En: Integrations.S(h, "name")))
                    .Where(h => h.Day >= DateTime.Today).ToList();
                _for = country;
                _loaded = DateTime.Now;
            }
            var next = _list.Where(h => h.Day >= DateTime.Today).OrderBy(h => h.Day).Take(10).ToList();
            var eve = next.FirstOrDefault(h => h.Day == DateTime.Today.AddDays(1));
            if (eve.Name != null && Flag("eve") && DateTime.Now.Hour >= 18 && St("told") != eve.Day.ToString("yyyyMMdd"))
            {
                SetSt("told", eve.Day.ToString("yyyyMMdd"));
                Notify("Завтра " + eve.Name, eve.Day.ToString("dddd, d MMMM", Fmt.Ru));
            }
            Rows = next.Select(h =>
            {
                int days = (h.Day - DateTime.Today).Days;
                return new HubRow { Title = h.Name, Sub = h.Day.ToString("dddd, d MMMM", Fmt.Ru) + " · " + (days == 0 ? "сегодня" : days == 1 ? "завтра" : $"через {days} дн.") };
            }).ToList();
            Status = next.Count == 0 ? "Праздников не найдено" : $"{next[0].Name} — {next[0].Day.ToString("d MMMM", Fmt.Ru)}";
        }
    }

    /// <summary>Индекс страха и жадности крипторынка (alternative.me).</summary>
    public class FearGreedHub : Integration
    {
        public override string Key => "feargreed";
        public override string Name => "Настроение крипторынка";
        public override string Glyph => "\uE9D9";
        public override string Color => "#F7931A";
        public override string Desc => "Индекс страха и жадности от 0 до 100: сегодня, вчера и за неделю. Это справка, а не совет покупать или продавать";
        public override HubField[] Fields => new[] { new HubField("edge", "Сообщать о крайних значениях", "ниже 15 или выше 85", "bool", Required: false, Default: "0") };
        public override int PollSeconds => 3600;

        static string Word(int v) => v < 25 ? "сильный страх" : v < 45 ? "страх" : v <= 55 ? "спокойно" : v <= 75 ? "жадность" : "сильная жадность";

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://api.alternative.me/fng/?limit=8");
            var pts = doc.RootElement.GetProperty("data").EnumerateArray()
                .Select(d => (V: int.TryParse(Integrations.S(d, "value"), out var v) ? v : -1, At: DateTimeOffset.FromUnixTimeSeconds(long.TryParse(Integrations.S(d, "timestamp"), out var t) ? t : 0).LocalDateTime))
                .Where(p => p.V >= 0).ToList();
            if (pts.Count == 0) throw new InvalidOperationException("Сервис не вернул данные");
            var now = pts[0];
            var day = now.At.ToString("yyyyMMdd");
            if (Flag("edge") && (now.V is < 15 or > 85) && St("told") != day)
            {
                SetSt("told", day);
                Notify($"Крипторынок: {now.V} из 100", Word(now.V), "https://alternative.me/crypto/fear-and-greed-index/");
            }
            Rows = new List<HubRow>
            {
                new() { Title = $"{now.V} из 100 — {Word(now.V)}", Sub = pts.Count > 1 ? $"вчера было {pts[1].V}" : "", Url = "https://alternative.me/crypto/fear-and-greed-index/" },
                new() { Title = "За неделю: " + string.Join(" → ", pts.AsEnumerable().Reverse().Select(p => p.V)), Sub = "слева — старое, справа — сегодня" },
            };
            Status = $"{now.V} · {Word(now.V)}";
        }
    }

    /// <summary>Сбои популярных сервисов: страницы состояния на движке Statuspage.</summary>
    public class StatusHub : Integration
    {
        public override string Key => "status";
        public override string Name => "Сбои сервисов";
        public override string Glyph => "\uE9D2";
        public override string Color => "#30D158";
        public override string Desc => "Discord, GitHub, Cloudflare, Claude, ChatGPT и другие: всплывашка, когда у них сбой и когда всё починили. Без регистрации";
        public override HubField[] Fields => new[]
        {
            new HubField("pages", "Что проверять", "discord, github, cloudflare, claude, openai, reddit, zoom или адрес страницы состояния", "multi", Required: false, Default: "discord\ngithub\ncloudflare\nclaude\nopenai"),
            new HubField("minor", "Сообщать и о мелких сбоях", "", "bool", Required: false, Default: "0"),
        };
        public override int PollSeconds => 300;

        static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["discord"] = "https://discordstatus.com", ["github"] = "https://www.githubstatus.com", ["cloudflare"] = "https://www.cloudflarestatus.com",
            ["claude"] = "https://status.claude.com", ["openai"] = "https://status.openai.com", ["chatgpt"] = "https://status.openai.com",
            ["reddit"] = "https://www.redditstatus.com", ["zoom"] = "https://www.zoomstatus.com", ["dropbox"] = "https://status.dropbox.com", ["figma"] = "https://status.figma.com",
        };

        static int Level(string ind) => ind switch { "none" => 0, "minor" or "maintenance" => 1, "major" => 2, "critical" => 3, _ => 0 };

        public override async Task Poll()
        {
            var rows = new List<(int Level, HubRow Row)>();
            var asked = Lines("pages").Take(12).ToList();
            var got = await Task.WhenAll(asked.Select(async raw =>
            {
                var url = Known.TryGetValue(raw, out var k) ? k : raw.Contains("://") ? raw : "https://" + raw;
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") throw new InvalidOperationException("Нужен адрес https");
                    using var doc = await Integrations.GetJson($"https://{u.Authority}/api/v2/status.json");
                    var st = doc.RootElement.GetProperty("status");
                    var name = doc.RootElement.TryGetProperty("page", out var p) ? Integrations.S(p, "name") : raw;
                    return (raw, url, name: name == "" ? raw : name, level: Level(Integrations.S(st, "indicator")), text: Integrations.S(st, "description"), error: (string)null);
                }
                catch (Exception e) { return (raw, url, name: raw, level: -1, text: "", error: e is KeyNotFoundException or JsonException ? "Это не страница состояния Statuspage" : Integrations.Reason(e)); }
            }));
            foreach (var r in got)
            {
                if (r.error != null) { rows.Add((-1, new HubRow { Title = r.raw, Sub = "Ошибка: " + r.error, Url = r.url })); continue; }
                var key = "s:" + r.raw.ToLowerInvariant();
                int was = int.TryParse(St(key), out var w) ? w : -1, min = Flag("minor") ? 1 : 2;
                if (was != r.level)
                {
                    if (was >= 0 && r.level >= min && r.level > was) Notify($"Сбой: {r.name}", r.text, r.url);
                    else if (was >= min && r.level == 0) Notify($"{r.name} снова работает", r.text, r.url);
                    SetSt(key, r.level.ToString());
                }
                rows.Add((r.level, new HubRow { Title = (r.level == 0 ? "✓ " : "⚠ ") + r.name, Sub = r.level == 0 ? "работает" : r.text, Url = r.url }));
            }
            if (got.Length > 0 && got.All(g => g.error != null)) throw new InvalidOperationException(got[0].error);
            Rows = rows.OrderByDescending(r => r.Level).Select(r => r.Row).ToList();
            int bad = rows.Count(r => r.Level > 0);
            Status = bad == 0 ? "Всё работает" : $"Сбои: {bad}";
        }
    }
}
