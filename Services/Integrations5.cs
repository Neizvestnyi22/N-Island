using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  1.8: игры, наука, разработка — всё без ключей
    // =====================================================================

    /// <summary>Бесплатные игры: раздачи Epic, Steam, GOG и других (GamerPower).</summary>
    public class FreeGamesHub : Integration
    {
        public override string Key => "games";
        public override string Name => "Бесплатные игры";
        public override string Glyph => "";
        public override string Color => "#7C4DFF";
        public override string Desc => "Раздачи игр в Epic Games, Steam, GOG и других магазинах: всплывашка о новой бесплатной игре. Без регистрации";
        public override string HelpUrl => "https://www.gamerpower.com";
        public override HubField[] Fields => new[]
        {
            new HubField("platforms", "Магазины", "epic-games-store, steam, gog — через запятую; пусто — все для ПК", Required: false),
        };
        public override int PollSeconds => 3600;

        public override async Task Poll()
        {
            var plats = Lines("platforms").ToList();
            var url = "https://www.gamerpower.com/api/" + (plats.Count > 0 ? "filter?platform=" + Esc(string.Join(".", plats)) + "&type=game" : "giveaways?platform=pc&type=game");
            using var doc = await Integrations.GetJson(url);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { Rows = new(); Status = "Сейчас раздач нет"; return; }
            var items = doc.RootElement.EnumerateArray().Take(15).Select(g => (
                Id: Integrations.S(g, "id"), Title: Integrations.S(g, "title").Replace(" Giveaways", "").Replace(" Giveaway", ""),
                Worth: Integrations.S(g, "worth"), End: Integrations.S(g, "end_date"), Url: Integrations.S(g, "open_giveaway_url"), Where: Integrations.S(g, "platforms"))).ToList();
            var seen = (St("seen") ?? "").Split(',').ToHashSet();
            if (St("seen") != null)
                foreach (var g in items.Where(g => !seen.Contains(g.Id)).Take(2))
                    Notify("Бесплатно: " + g.Title, (g.Worth is "" or "N/A" ? "" : "обычно " + g.Worth + " · ") + g.Where, g.Url, important: false);
            SetSt("seen", string.Join(",", items.Select(g => g.Id).Concat(seen.Where(x => x != "")).Distinct().Take(300)));
            Rows = items.Select(g => new HubRow
            {
                Title = g.Title,
                Sub = string.Join(" · ", new[] { g.Where, g.Worth is "" or "N/A" ? null : g.Worth, g.End is "" or "N/A" ? null : T("до") + " " + ShortDate(g.End) }.Where(x => !string.IsNullOrEmpty(x))),
                Url = g.Url, ActionText = "Забрать", Action = () => { SystemService.OpenWeb(g.Url); return Task.FromResult<string>(null); },
            }).ToList();
            Status = items.Count == 0 ? "Сейчас раздач нет" : $"Раздач: {items.Count}";
        }

        static string ShortDate(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("d MMM", Fmt.Ru) : s;
    }

    /// <summary>Скидки на игры (CheapShark: Steam, GOG, Humble и др.).</summary>
    public class GameDealsHub : Integration
    {
        public override string Key => "deals";
        public override string Name => "Скидки на игры";
        public override string Glyph => "";
        public override string Color => "#00B894";
        public override string Desc => "Лучшие скидки в Steam, GOG, Humble и других магазинах; можно следить за конкретными играми. Без регистрации";
        public override string HelpUrl => "https://www.cheapshark.com";
        public override HubField[] Fields => new[]
        {
            new HubField("max", "Цена до, $", "5", Required: false, Default: "10"),
            new HubField("watch", "Следить за играми", "названия через запятую — всплывашка, когда на них скидка от 50%", Required: false),
        };
        public override int PollSeconds => 3 * 3600;

        public override async Task Poll()
        {
            var max = Math.Clamp(Integrations.Num(V("max"), 10), 0.5, 60);
            using var doc = await Integrations.GetJson($"https://www.cheapshark.com/api/1.0/deals?upperPrice={max.ToString(CultureInfo.InvariantCulture)}&pageSize=40&sortBy=DealRating&onSale=1");
            var rows = new List<HubRow>();
            // одну игру продают сразу несколько магазинов — показываем самое дешёвое предложение
            foreach (var d in doc.RootElement.EnumerateArray().GroupBy(x => Integrations.S(x, "gameID")).Select(g => g.MinBy(x => Integrations.Num(Integrations.S(x, "salePrice")))).Take(15))
            {
                var id = Integrations.S(d, "dealID");
                rows.Add(new HubRow
                {
                    Title = Integrations.S(d, "title"),
                    Sub = $"${Integrations.S(d, "salePrice")} {T("вместо")} ${Integrations.S(d, "normalPrice")} · −{Math.Round(Integrations.Num(Integrations.S(d, "savings")))}%",
                    Url = "https://www.cheapshark.com/redirect?dealID=" + id,
                });
            }
            // слежка за играми
            var seen = Seen("seen", '|');
            var told = new List<string>();
            foreach (var game in Lines("watch").Distinct().Take(8))
            {
                try
                {
                    using var g = await Integrations.GetJson("https://www.cheapshark.com/api/1.0/deals?title=" + Esc(game) + "&pageSize=10&onSale=1&sortBy=Savings");
                    foreach (var d in g.RootElement.EnumerateArray())
                    {
                        double save = Integrations.Num(Integrations.S(d, "savings"));
                        // номер предложения магазин меняет — запоминаем игру и цену, иначе о той же скидке напомнит снова
                        var key = Integrations.S(d, "gameID") + ":" + Integrations.S(d, "salePrice");
                        if (save < 50) continue;
                        if (seen.Contains(key) || told.Contains(key)) { told.Add(key); break; }
                        told.Add(key);
                        Notify($"Скидка −{Math.Round(save)}%: {Integrations.S(d, "title")}", $"${Integrations.S(d, "salePrice")} вместо ${Integrations.S(d, "normalPrice")}", "https://www.cheapshark.com/redirect?dealID=" + Integrations.S(d, "dealID"));
                        break;
                    }
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { }   // не ответили по одной игре — спросим в следующий раз
            }
            Remember("seen", told, 200, '|');
            Rows = rows;
            Status = $"Скидок: {rows.Count}";
        }
    }

    /// <summary>Землетрясения рядом и сильные в мире (USGS).</summary>
    public class QuakesHub : Integration
    {
        public override string Key => "quakes";
        public override string Name => "Землетрясения";
        public override string Glyph => "";
        public override string Color => "#E17055";
        public override string Desc => "Землетрясения рядом с тобой (город из погоды) и сильные по всему миру — от Геологической службы США. Без регистрации";
        public override HubField[] Fields => new[]
        {
            new HubField("radius", "Рядом — в радиусе, км", "1000", Required: false, Default: "1000"),
            new HubField("mag", "Сообщать от магнитуды", "4.5", Required: false, Default: "4.5"),
            new HubField("world", "Сильные в мире (от 6.5)", "", "bool", Required: false, Default: "1"),
        };
        public override int PollSeconds => 600;

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson");
            var w = await WeatherService.Get();
            double radius = Integrations.Num(V("radius"), 1000), minMag = Integrations.Num(V("mag"), 4.5);
            var list = new List<(string Id, double Mag, string Place, DateTime At, double Km, string Url)>();
            foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
            {
                var p = f.GetProperty("properties");
                if (!p.TryGetProperty("mag", out var me) || me.ValueKind != JsonValueKind.Number) continue;
                var c = f.GetProperty("geometry").GetProperty("coordinates");
                double lon = c[0].GetDouble(), lat = c[1].GetDouble();
                double km = w != null ? Distance(w.Lat, w.Lon, lat, lon) : double.MaxValue;
                list.Add((f.GetProperty("id").GetString(), me.GetDouble(), Integrations.S(p, "place"),
                    DateTimeOffset.FromUnixTimeMilliseconds(p.GetProperty("time").GetInt64()).LocalDateTime, km, Integrations.S(p, "url")));
            }
            var near = list.Where(q => q.Km <= radius).OrderByDescending(q => q.At).ToList();
            var big = list.Where(q => q.Mag >= 6.5).OrderByDescending(q => q.At).ToList();
            var seen = (St("seen") ?? "").Split(',').ToHashSet();
            if (St("seen") != null)
            {
                foreach (var q in near.Where(q => q.Mag >= minMag && !seen.Contains(q.Id)).Take(2))
                    Notify($"Землетрясение M{q.Mag:0.0} в {Math.Round(q.Km)} км", q.Place + " · " + q.At.ToString("HH:mm"), q.Url, important: q.Km < 300 && q.Mag >= 5);
                if (Flag("world"))
                    foreach (var q in big.Where(q => !seen.Contains(q.Id) && q.Km > radius).Take(1))
                        Notify($"Сильное землетрясение M{q.Mag:0.0}", q.Place + " · " + q.At.ToString("HH:mm"), q.Url);
            }
            SetSt("seen", string.Join(",", list.Select(q => q.Id).Concat(seen.Where(x => x != "")).Distinct().Take(400)));
            Rows = near.Take(6).Concat(big.Take(4)).Distinct().Select(q => new HubRow
            {
                Title = $"M{q.Mag:0.0} · {q.Place}", Sub = (q.Km < 20000 ? $"{Math.Round(q.Km)} " + T("км от тебя") + " · " : "") + q.At.ToString("d MMM, HH:mm", Fmt.Ru), Url = q.Url,
            }).ToList();
            Status = near.Count == 0 ? "Рядом спокойно" : $"Рядом за сутки: {near.Count}";
        }

        static double Distance(double lat1, double lon1, double lat2, double lon2)
        {
            double R = 6371, dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
    }

    /// <summary>Магнитные бури и шанс северного сияния (NOAA, индекс Kp).</summary>
    public class SpaceWeatherHub : Integration
    {
        public override string Key => "kp";
        public override string Name => "Магнитные бури";
        public override string Glyph => "";
        public override string Color => "#00CEC9";
        public override string Desc => "Индекс Kp от NOAA: всплывашка о магнитной буре (Kp от 5) и о шансе увидеть северное сияние. Без регистрации";
        public override HubField[] Fields => new[] { new HubField("kp", "Сообщать от Kp", "5", Required: false, Default: "5") };
        public override int PollSeconds => 1800;

        static string Level(double kp) => kp >= 8 ? "очень сильная буря (G4–G5)" : kp >= 7 ? "сильная буря (G3)" : kp >= 6 ? "умеренная буря (G2)" : kp >= 5 ? "слабая буря (G1)" : kp >= 4 ? "возмущённо" : "спокойно";

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json");
            var pts = new List<(DateTime T, double Kp)>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("Kp", out var k) && DateTime.TryParse(Integrations.S(e, "time_tag"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t))
                    pts.Add((t.ToLocalTime(), k.GetDouble()));
                else if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() > 1 && double.TryParse(e[1].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var k2)
                         && DateTime.TryParse(e[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t2))
                    pts.Add((t2.ToLocalTime(), k2));
            }
            if (pts.Count == 0) throw new InvalidOperationException("NOAA не вернула данные");
            var last = pts[^1];
            double max24 = pts.Where(p => p.T > DateTime.Now.AddHours(-24)).Select(p => p.Kp).DefaultIfEmpty(last.Kp).Max();
            double notify = Math.Max(1, Integrations.Num(V("kp"), 5));
            // сообщаем, когда буря началась и когда усилилась на целый балл, а не каждые три часа, пока она идёт
            int told = int.TryParse(St("told"), out var tl) ? tl : 0, level = (int)Math.Floor(last.Kp);
            if (last.Kp < notify) SetSt("told", null);
            else if (level > told)
            {
                SetSt("told", level.ToString());
                if (DateTime.Now - last.T < TimeSpan.FromHours(6))
                    Notify($"Магнитная буря: Kp {last.Kp:0.#}", Level(last.Kp) + (last.Kp >= 7 ? " · возможно северное сияние в средних широтах" : ""), "https://www.swpc.noaa.gov/products/planetary-k-index", important: last.Kp >= 7);
            }
            SetSt("last", null);
            Rows = new List<HubRow>
            {
                new() { Title = T("Сейчас") + $" Kp {last.Kp:0.#} — {T(Level(last.Kp))}", Sub = T("за период с") + " " + last.T.ToString("HH:mm"), Url = "https://www.swpc.noaa.gov/products/planetary-k-index" },
                new() { Title = T("Максимум за сутки") + $": Kp {max24:0.#}", Sub = string.Join("  ", pts.TakeLast(8).Select(p => p.Kp.ToString("0", CultureInfo.InvariantCulture))) },
            };
            try
            {
                using var fc = await Integrations.GetJson("https://services.swpc.noaa.gov/products/noaa-planetary-k-index-forecast.json");
                var days = fc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Integrations.S(e, "observed") == "predicted")
                    .Select(e => (T: DateTime.TryParse(Integrations.S(e, "time_tag"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue, Kp: Integrations.Num(Integrations.S(e, "kp"))))
                    .Where(e => e.T > DateTime.Now.AddHours(-3)).GroupBy(e => e.T.Date).OrderBy(g => g.Key).Take(3).ToList();
                if (days.Count > 0)
                    Rows.Add(new HubRow { Title = T("Прогноз") + ": " + string.Join(" · ", days.Select(g => g.Key.ToString("d MMM", Fmt.Ru) + $" — Kp {g.Max(x => x.Kp):0.#}")), Sub = T(Level(days.Max(g => g.Max(x => x.Kp)))) });
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { }   // прогноз — дополнение, без него обойдёмся
            Status = $"Kp {last.Kp:0.#} · {Level(last.Kp)}";
        }
    }

    /// <summary>Картинка дня NASA (APOD).</summary>
    public class ApodHub : Integration
    {
        public override string Key => "apod";
        public override string Name => "NASA: фото дня";
        public override string Glyph => "";
        public override string Color => "#0B3D91";
        public override string Desc => "Астрономическая картинка дня от NASA: открыть, поставить обоями. Работает с общим ключом; свой бесплатный ключ — больше запросов";
        public override string HelpUrl => "https://api.nasa.gov";
        public override HubField[] Fields => new[]
        {
            new HubField("key", "Ключ NASA API", "необязательно — без него DEMO_KEY", "secret", Required: false),
            new HubField("wall", "Каждый день — обоями рабочего стола", "", "bool", Required: false, Default: "0"),
        };
        public override int PollSeconds => 6 * 3600;

        public override async Task Poll()
        {
            var key = V("key") is { Length: > 0 } k ? k : "DEMO_KEY";
            using var doc = await Integrations.GetJson("https://api.nasa.gov/planetary/apod?api_key=" + Esc(key));
            var r = doc.RootElement;
            string title = Integrations.S(r, "title"), date = Integrations.S(r, "date"), url = Integrations.S(r, "url"), hd = Integrations.S(r, "hdurl"), type = Integrations.S(r, "media_type");
            var page = "https://apod.nasa.gov/apod/ap" + (DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyMMdd", CultureInfo.InvariantCulture) : "") + ".html";
            bool image = type == "image";
            if (St("date") != date)
            {
                SetSt("date", date);
                if (St("first") != null) Notify("NASA: фото дня", title, page);
                SetSt("first", "1");
                if (image && Flag("wall")) _ = SetWallpaper(hd != "" ? hd : url);
            }
            Rows = new List<HubRow>
            {
                new()
                {
                    Title = title, Sub = date + (image ? "" : " · " + T("видео")), Url = page,
                    ActionText = image ? "Обоями" : null,
                    Action = image ? async () => await SetWallpaper(hd != "" ? hd : url) : null,
                },
            };
            Status = "Обновлено " + DateTime.Now.ToString("HH:mm");
        }

        static async Task<string> SetWallpaper(string url)
        {
            try
            {
                var bytes = await Integrations.Http.GetByteArrayAsync(url);
                var err = PcControl.SetWallpaper(bytes, System.IO.Path.GetExtension(new Uri(url).AbsolutePath) is { Length: > 1 } e ? e : ".jpg");
                return err ?? "Обои изменены";
            }
            catch (Exception e) { return "Не удалось: " + Integrations.Reason(e); }
        }
    }

    /// <summary>Новые версии программ на GitHub.</summary>
    public class ReleasesHub : Integration
    {
        public override string Key => "releases";
        public override string Name => "Новые версии (GitHub)";
        public override string Glyph => "";
        public override string Color => "#24292E";
        public override string Desc => "Следит за выходом новых версий программ на GitHub: всплывашка со ссылкой на скачивание. Без регистрации";
        public override HubField[] Fields => new[]
        {
            new HubField("repos", "Репозитории", "владелец/проект по строке, например: obsproject/obs-studio", "multi"),
        };
        public override int PollSeconds => 3 * 3600;

        public override async Task Poll()
        {
            using var gate = new System.Threading.SemaphoreSlim(4);
            var got = await Task.WhenAll(Lines("repos").Select(RepoName).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).Select(async name =>
            {
                await gate.WaitAsync();
                try { return (Row: await One(name), Error: (Exception)null); }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
                {
                    var why = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } ? "нет такого репозитория" : e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden } ? "GitHub просит подождать — слишком много запросов за час" : Integrations.Reason(e);
                    return (Row: new HubRow { Title = name, Sub = T("Ошибка: ") + T(why) }, Error: e);
                }
                finally { gate.Release(); }
            }));
            if (got.Length > 0 && got.All(g => g.Error != null && Integrations.Temporary(g.Error))) throw got[0].Error;   // нет связи — старый список полезнее списка ошибок
            Rows = got.Select(g => g.Row).ToList();
            Status = $"Слежу за {got.Count(g => g.Error == null)}";
        }

        /// <summary>Ссылка на любую страницу проекта или «владелец/проект» → «владелец/проект».</summary>
        internal static string RepoName(string s) =>
            Regex.Match(s.Trim(), @"^(?:https?://)?(?:www\.)?(?:github\.com/)?([\w.-]+/[\w.-]+?)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : s.Trim();

        async Task<HubRow> One(string name)
        {
            JsonDocument doc = null;
            try { doc = await Integrations.GetJson($"https://api.github.com/repos/{name}/releases/latest"); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }
            // «последнего» выпуска нет, если все помечены как предварительные
            using var list = doc ?? await Integrations.GetJson($"https://api.github.com/repos/{name}/releases?per_page=1");
            var r = list.RootElement;
            if (r.ValueKind == JsonValueKind.Array)
            {
                if (r.GetArrayLength() == 0) return new HubRow { Title = name.Split('/')[^1], Sub = name + " · " + T("выпусков ещё нет"), Url = "https://github.com/" + name };
                r = r[0];
            }
            string tag = Integrations.S(r, "tag_name"), url = Integrations.S(r, "html_url"), key = "v:" + name, was = St(key);
            if (was != null && was != tag) Notify($"Вышла {name.Split('/')[^1]} {tag}", Integrations.S(r, "name"), url, important: false);
            SetSt(key, tag);
            return new HubRow { Title = $"{name.Split('/')[^1]} {tag}", Sub = name + (DateTime.TryParse(Integrations.S(r, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? " · " + d.ToString("d MMM yyyy", Fmt.Ru) : ""), Url = url };
        }
    }

    /// <summary>Этот день в истории (Википедия).</summary>
    public class OnThisDayHub : Integration
    {
        public override string Key => "onthisday";
        public override string Name => "Этот день в истории";
        public override string Glyph => "";
        public override string Color => "#636E72";
        public override string Desc => "События этого дня из Википедии на языке интерфейса. Без регистрации";
        public override HubField[] Fields => new[] { new HubField("morning", "Утром — всплывашка с фактом дня", "", "bool", Required: false, Default: "0") };
        public override int PollSeconds => 3 * 3600;

        public override async Task Poll()
        {
            var lang = I18n.Current is "uk" or "en" ? I18n.Current : "ru";
            var now = DateTime.Now;
            List<(string Year, string Text, string Url)> items = new();
            foreach (var kind in new[] { "selected", "events" })   // избранное есть не на каждый день и не на каждом языке
            {
                using var doc = await Integrations.GetJson($"https://api.wikimedia.org/feed/v1/wikipedia/{lang}/onthisday/{kind}/{now:MM}/{now:dd}");
                if (doc.RootElement.TryGetProperty(kind, out var sel)) items = sel.EnumerateArray().Take(12).Select(e => (
                    Integrations.S(e, "year"), Integrations.S(e, "text"),
                    e.TryGetProperty("pages", out var pg) && pg.GetArrayLength() > 0 && pg[0].TryGetProperty("content_urls", out var cu)
                        && cu.TryGetProperty("desktop", out var dk) ? Integrations.S(dk, "page") : null)).ToList();
                if (items.Count > 0) break;
            }
            if (Flag("morning") && St("day") != now.ToString("yyyyMMdd") && now.Hour is >= 7 and < 13 && items.Count > 0)
            {
                SetSt("day", now.ToString("yyyyMMdd"));
                var it = items[new Random().Next(items.Count)];
                Notify("Этот день: " + it.Year, it.Text, it.Url);
            }
            Rows = items.Select(i => new HubRow { Title = i.Year + " — " + i.Text, Sub = T("Википедия"), Url = i.Url }).ToList();
            Status = now.ToString("d MMMM", Fmt.Ru);
        }
    }
}
