using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Учит пользоваться программами и играми: находит инструкцию, ведёт по шагам, подписывает экран.</summary>
    public static partial class AiAgent
    {
        static JsonObject Many(string name, string desc, params (string Name, string Desc)[] props)
        {
            var p = new JsonObject();
            foreach (var (n, d) in props) p[n] = new JsonObject { ["type"] = n == "id" ? "integer" : "string", ["description"] = d };
            return new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { [name] = new JsonObject { ["type"] = "array", ["description"] = desc, ["items"] = new JsonObject { ["type"] = "object", ["properties"] = p } } }, ["required"] = new JsonArray(name) };
        }

        static void InitHelp()
        {
            Add("screen", "guide", "Урок на экране", "Показывает человеку, как что-то сделать в программе или игре: обводит, куда нажать, ждёт, пока он нажмёт сам, и ведёт дальше. Дай сразу все шаги по порядку. name — надпись на кнопке точно как в программе.", 0,
                Many("steps", "шаги урока", ("name", "надпись на кнопке или поле"), ("text", "что сделать, до 8 слов"), ("action", "click — нажать, type — напечатать, key — нажать клавиши, look — просто показать"), ("value", "что напечатать или какие клавиши: ctrl+s"), ("id", "номер элемента, если он уже виден")),
                async a =>
                {
                    var steps = Steps(a);
                    if (steps.Count == 0) throw new InvalidOperationException("Нужны шаги: steps=[{\"name\":\"Вставка\",\"text\":\"Открой вкладку «Вставка»\",\"action\":\"click\"}]");
                    foreach (var s in steps.Where(s => s.Act == "key")) if (PcControl.Keys(s.Value) == null) throw new InvalidOperationException("Не знаю клавиши «" + s.Value + "»");
                    return await Coach.Run(steps, Asking.Token);
                });
            Add("screen", "screen_tour", "Подписать экран", "Подписывает сразу несколько мест на экране: что где находится. До девяти.", 0, Many("items", "что подписать", ("id", "номер элемента"), ("name", "или его название"), ("text", "короткая подпись")),
                a => Off(() =>
                {
                    int n = 0; var miss = new List<string>();
                    Slipstream.Wipe();
                    foreach (var x in List(a, "items").Take(9))
                        try { var (box, it) = Spot(x); Slipstream.Mark(new SlipMark(box, "box", Str(x, "text"), null, (++n).ToString(), Owner: Sight.Last?.Handle ?? default, Style: Store.Settings.MarkStyle, Live: Sight.Watch(box, it))); }
                        catch (InvalidOperationException) { miss.Add(Str(x, "name", Str(x, "id"))); }
                    return n == 0 ? throw new InvalidOperationException("Ничего из этого на экране нет") : $"Подписано мест: {n}" + (miss.Count > 0 ? ". Не найдено: " + string.Join(", ", miss) : "");
                }));
            Add("web", "app_help", "Инструкция из интернета", "Находит в интернете, как что-то сделать в программе или игре, и возвращает нужные куски инструкций. Вызывай, если не уверен, где это в этой версии.", 0,
                P(("question", "string", "что нужно сделать", true), ("app", "string", "программа или игра; пусто — та, что открыта", false)),
                async a =>
                {
                    var app = Str(a, "app").Trim();
                    if (app == "") app = await Task.Run(AppName);
                    return await Help(app, Str(a, "question"), Asking.Token) is { Length: > 0 } s ? Data + s : "В интернете ничего подходящего не нашлось. Опирайся на то, что видно на экране.";
                });
        }

        static void InitSocial() => Add("web", "social", "Соцсети", "Ищет и читает Reddit, TikTok, YouTube, Instagram, LinkedIn: посты, видео, комментарии, текст видео, профили. Только открытые данные.", 0,
            P(("site", "string", "reddit, tiktok, youtube, instagram, linkedin", true), ("action", "string", "search, posts, post, comments, video, videos, transcript, profile", true), ("what", "string", "запрос, имя автора, раздел или ссылка", true), ("count", "integer", "сколько, до 25", false), ("period", "string", "today, this-week, this-month, this-year", false)),
            async a => Data + await Finders.Social(Str(a, "site"), Str(a, "action"), Str(a, "what"), (int)Num(a, "count", 10), Str(a, "period"), Asking.Token));

        static void InitPaid()
        {
            Add("web", "monid_find", "Поиск источника данных", "Каталог из тысяч источников Monid: X (Twitter), Google Maps, Amazon, карты, компании, погода, распознавание и другие. Возвращает адреса и цены. Сначала попробуй бесплатное: web_search и social.", 0, P(("query", "string", "какие данные нужны, по-английски", true)),
                async a => Data + await Finders.Catalog(Str(a, "query"), Asking.Token));
            Add("web", "monid_run", "Платный источник", "Запускает источник из monid_find. Стоит денег: приложение само покажет цену и спросит человека. input — параметры источника; без них вернутся только их описания.", 0,
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["provider"] = new JsonObject { ["type"] = "string" }, ["endpoint"] = new JsonObject { ["type"] = "string" }, ["input"] = new JsonObject { ["type"] = "object", ["description"] = "параметры" } }, ["required"] = new JsonArray("provider", "endpoint") },
                async a => Data + await Finders.Paid(Str(a, "provider").Trim(), Str(a, "endpoint").Trim(), a.TryGetProperty("input", out var i) && i.ValueKind == JsonValueKind.Object ? JsonNode.Parse(i.GetRawText()) as JsonObject : null, Asking.Ask, Asking.Token));
        }

        /// <summary>Слабые модели присылают список строкой, одним объектом или под другим именем.</summary>
        internal static List<JsonElement> List(JsonElement a, string name)
        {
            JsonElement v = a;
            if (a.ValueKind == JsonValueKind.Object && !a.TryGetProperty(name, out v)) v = a.EnumerateObject().Select(p => p.Value).FirstOrDefault(x => x.ValueKind == JsonValueKind.Array) is { ValueKind: JsonValueKind.Array } any ? any : a;
            if (v.ValueKind == JsonValueKind.String) try { v = JsonDocument.Parse(v.GetString()).RootElement.Clone(); } catch (JsonException) { return new(); }
            return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : v.ValueKind == JsonValueKind.Object ? new() { v } : new();
        }

        internal static List<Coach.Step> Steps(JsonElement a)
        {
            var res = new List<Coach.Step>();
            foreach (var x in List(a, "steps").Take(15))
            {
                if (x.ValueKind == JsonValueKind.String) { var t = x.GetString(); res.Add(new(Regex.Match(t, "[«\"]([^»\"]+)[»\"]").Groups[1].Value, 0, t, t.Contains('«') || t.Contains('"') ? "click" : "look", "")); continue; }
                string name = Str(x, "name", Str(x, "target", Str(x, "button"))).Trim(), text = Str(x, "text", Str(x, "description", Str(x, "instruction"))).Trim(), value = Str(x, "value", Str(x, "keys")).Trim();
                var act = Str(x, "action", Str(x, "act")).Trim().ToLowerInvariant();
                int id = (int)Num(x, "id", 0);
                act = act switch { "type" or "input" or "fill" or "write" => "type", "key" or "keys" or "press" or "hotkey" or "shortcut" => "key", "look" or "show" or "read" or "wait" => "look", _ => name == "" && id == 0 ? value != "" && PcControl.Keys(value) != null ? "key" : "look" : "click" };
                if (act == "press" || act == "key" && PcControl.Keys(value) == null && name != "") act = "click";   // «press the button»
                if (text == "") text = act switch { "type" => value != "" ? $"Напиши «{value}»" : $"Заполни «{name}»", "key" => $"Нажми {value}", _ => name != "" ? $"Нажми «{name}»" : "" };
                if (text == "" && name == "" && id == 0) continue;
                res.Add(new(name, id, text.Length > 160 ? text[..160] + "…" : text, act, value));
            }
            return res;
        }

        /// <summary>Как называется то, что открыто: у сайта — сайт, у программы — имя и версия из её файла.</summary>
        static string AppName()
        {
            var v = Sight.Last ?? Sight.Look();
            if (v.Game != null) return v.Game;
            if (Regex.IsMatch(v.Process ?? "", "^(chrome|msedge|firefox|opera|brave|vivaldi|browser)$", RegexOptions.IgnoreCase)) return Regex.Replace(v.Title ?? "", @"\s+[-–—]\s+(Google Chrome|Microsoft.? Edge|Mozilla Firefox|Opera|Brave|Vivaldi).*$", "").Split(new[] { " - ", " — ", " | ", " · " }, StringSplitOptions.None)[^1].Trim();
            try
            {
                if (v.Path is { Length: > 0 } path && FileVersionInfo.GetVersionInfo(path) is { } i)
                {
                    var name = (i.ProductName is { Length: > 1 } p && !p.Contains("Operating System") ? p : i.FileDescription) ?? "";
                    if (name.Length > 1) return Regex.Replace(name, "[®™©]", "").Trim() + (i.ProductMajorPart > 0 ? " " + i.ProductMajorPart : "");
                }
            }
            catch (FileNotFoundException) { }
            return v.Process;
        }

        /// <summary>Поиск, затем три лучшие страницы одновременно: в ответ идут только абзацы по делу. Модели не нужно читать страницы по одной.</summary>
        internal static async Task<string> Help(string app, string question, CancellationToken ct)
        {
            var line = (question.Contains(app, StringComparison.OrdinalIgnoreCase) ? "" : app + " ") + question;
            var words = Terms(app + " " + question);
            // Exa сразу присылает нужные куски страниц — открывать их не нужно
            if (await Finders.Exa(line, 5, ct) is { Count: > 0 } exa) return string.Join("\n\n", exa.Where(f => !Regex.IsMatch(f.Url, @"youtu\.?be|tiktok|instagram", RegexOptions.IgnoreCase)).Take(3).Select(f => $"{f.Title}\n{f.Url}\n{(f.Text.Length <= 1700 ? f.Text : Pick(f.Text, words, 1600) is { Length: > 200 } best ? best : f.Text[..1600])}"));
            var found = await Search(line, ct);
            var good = found.Where(f => !Regex.IsMatch(f.Url, @"youtube\.|youtu\.be|tiktok|instagram|facebook|pinterest|vk\.com|x\.com/|twitter|\.pdf($|\?)", RegexOptions.IgnoreCase)).Take(4).ToList();
            using var brake = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var jobs = good.Select(async f =>
            {
                try { return (f, Text: await Browser.PageText(f.Url, 40_000, Net) is { } p ? Pick(p.Text, words, 1500) : ""); }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { return (f, Text: ""); }
            }).ToList();
            // хватает двух хороших страниц; медленные сайты не ждём
            var end = Task.Delay(7000, brake.Token);
            var got = new List<(Found F, string Text)>();
            while (jobs.Count > 0 && got.Count(g => g.Text != "") < 2)
            {
                var one = await Task.WhenAny(jobs.Cast<Task>().Append(end));
                if (one == end) break;
                var j = (Task<(Found, string)>)one; jobs.Remove((Task<(Found f, string Text)>)one); got.Add(await j);
            }
            ct.ThrowIfCancellationRequested(); brake.Cancel();
            var full = got.Where(g => g.Text != "").Select(g => $"{g.F.Title}\n{g.F.Url}\n{g.Text}").ToList();
            full.AddRange(found.Where(f => f.Text != "" && !got.Any(g => g.F == f && g.Text != "")).Take(4).Select(f => $"{f.Title}\n{f.Url}\n{f.Text}"));
            return string.Join("\n\n", full);
        }

        static readonly HashSet<string> Stop = new("как что где это для при или чтобы можно нужно сделать the how and with what where into from".Split(' '));
        static string[] Terms(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\d]{3,}").Select(m => m.Value).Where(w => !Stop.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w).Distinct().ToArray();

        /// <summary>Куски страницы, где больше всего слов вопроса; порядок — как на странице.</summary>
        internal static string Pick(string text, string[] terms, int most)
        {
            var parts = new List<string>();
            foreach (var p in text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 2))
                if (parts.Count > 0 && parts[^1].Length + p.Length < 420) parts[^1] += "\n" + p; else parts.Add(p.Length > 900 ? p[..900] + "…" : p);
            if (parts.Count == 0) return "";
            double Score(int i)
            {
                var s = parts[i].ToLowerInvariant();
                return terms.Count(s.Contains) + (Regex.IsMatch(s, @"нажм|выбер|откро|перейд|натисн|вибер|відкр|click|select|press|choose|open|→|>") ? 1.2 : 0) + (i > 0 && terms.Any(parts[i - 1].ToLowerInvariant().Contains) ? 0.3 : 0);
            }
            var keep = new SortedSet<int>(); int size = 0;
            foreach (var i in Enumerable.Range(0, parts.Count).OrderByDescending(Score))
            {
                if (Score(i) < 2 || size > 0 && size + parts[i].Length > most) break;
                keep.Add(i); size += parts[i].Length;
            }
            return string.Join("\n", keep.Select(i => parts[i]));
        }
    }
}
