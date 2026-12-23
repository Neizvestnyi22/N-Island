using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    internal static partial class SelfTest
    {
        /// <summary>Уроки, чтение экрана и лимиты — с нарисованным экраном и ненастоящими мышью и клавиатурой.</summary>
        static int CoachTest(string output)
        {
            var res = Pump(CoachCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> CoachCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (ok ? "" : "  ← " + extra));
            async Task Part(string name, Func<Task> f) { try { await f(); } catch (Exception e) { res.Add("BAD  " + name + "  ← " + e); } }
            var S = Store.Settings;

            // ---- разбор плана от модели
            static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
            await Part("план", () =>
            {
                Is("план списком", AiAgent.Steps(J("""{"steps":[{"name":"Файл","text":"Открой меню"},{"name":"Сохранить","text":"Нажми","action":"click"}]}""")) is { Count: 2 } a && a[0].Act == "click" && a[1].Name == "Сохранить");
                Is("план строкой", AiAgent.Steps(J("""{"steps":"[{\"name\":\"Файл\",\"text\":\"Открой\"}]"}""")) is { Count: 1 } b && b[0].Name == "Файл");
                Is("один шаг без списка", AiAgent.Steps(J("""{"steps":{"name":"Файл","text":"Открой"}}""")).Count == 1);
                var words = AiAgent.Steps(J("""{"steps":["Нажми «Вставка»","Выбери таблицу"]}"""));
                Is("шаги словами", words.Count == 2 && words[1].Text == "Выбери таблицу", string.Join("|", words));
                return Task.CompletedTask;
            });

            // ---- хватит ли сделанного без второго запроса
            static (string, AiMsg) D(string n, bool bad = false) => (n, new AiMsg("tool", "ok") { Failed = bad });
            Is("громкость — второй запрос не нужен", AiAgent.Enough("сделай тише", new() { D("set_volume") }));
            Is("два дела — одного мало", !AiAgent.Enough("открой блокнот и сделай тише", new() { D("app_open") }));
            Is("ошибка — нужен ответ модели", !AiAgent.Enough("сделай тише", new() { D("set_volume", true) }));
            Is("поиск — нужен ответ модели", !AiAgent.Enough("найди погоду", new() { D("web_search") }));

            // ---- диктовка
            Is("диктовка со знаками", Slipstream.Written("привет запятая как дела вопросительный знак") == "Привет, как дела?", Slipstream.Written("привет запятая как дела вопросительный знак"));
            Is("диктовка с новой строки", Slipstream.Written("первое точка новая строка второе") == "Первое.\nВторое", Slipstream.Written("первое точка новая строка второе"));

            // ---- игры
            Is("игра из Steam", Sight.GameName(@"D:\SteamLibrary\steamapps\common\Stardew Valley\Stardew Valley.exe", "Stardew Valley") == "Stardew Valley");
            Is("Minecraft", Sight.GameName(@"C:\Program Files\Java\bin\javaw.exe", "Minecraft 1.21") != null);
            Is("просто Java — не игра", Sight.GameName(@"C:\Program Files\Java\bin\javaw.exe", "Отчёт") == null);
            Is("браузер — не игра", Sight.GameName(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "Игры") == null);
            Is("Steam сам — не игра", Sight.GameName(@"C:\Program Files (x86)\Steam\steam.exe", "Steam") == null);
            Is("Word — не игра", Sight.GameName(@"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE", "Документ") == null);

            // ---- чтение экрана
            await Part("чтение", () =>
            {
                using var bmp = new Bitmap(1280, 720);
                var want = new (string Text, int X, int Y)[] { ("New Game", 540, 200), ("Load Game", 540, 280), ("Настройки", 540, 360), ("Выход", 540, 440), ("Inventory", 60, 60), ("Quests", 320, 60), ("Здоровье 100", 900, 640) };
                using (var g = Graphics.FromImage(bmp))
                using (var f = new Font("Segoe UI", 24, FontStyle.Bold))
                {
                    g.Clear(Color.FromArgb(34, 48, 40));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    foreach (var w in want) g.DrawString(w.Text, f, Brushes.WhiteSmoke, w.X, w.Y);
                }
                Sight.Read(bmp);   // первый раз Windows загружает словари
                var sw = Stopwatch.StartNew();
                var got = Sight.Read(bmp);
                res.Add($"ok   чтение экрана: {sw.ElapsedMilliseconds} мс, надписей {got.Count}");
                foreach (var w in want)
                {
                    var hit = got.FirstOrDefault(x => Same(x.Text, w.Text));
                    Is("прочитано «" + w.Text + "»", hit.Text != null && hit.Box.Contains(w.X + 30, w.Y + 24), string.Join(" | ", got.Select(x => x.Text + " " + x.Box)));
                }
                static bool Same(string a, string b) => string.Equals(a.Replace(" ", ""), b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
                return Task.CompletedTask;
            });

            // ---- урок
            var (key, at, look, after, ask, wait) = (Coach.Key, Coach.At, Coach.Look, Coach.After, Coach.Ask, Coach.Patience);
            var down = new HashSet<int>(); var mouse = Point.Empty;
            string screen = "main", game = null; TaskCompletionSource<string> say = null;
            var marks = new List<SlipMark>(); int step = 0;
            void Seen(SlipMark m) { lock (marks) { marks.Add(m); if (m.Kind == "step") step++; } }
            Sight.Item It(int id, string n, int x, int y) => new() { Id = id, Name = n, Kind = "кнопка", Box = new(x, y, 120, 30), Enabled = true };
            Sight.View V()
            {
                var v = new Sight.View { Title = "Проба", Process = "test", Box = new(0, 0, 1000, 700), Game = game };
                v.Items.AddRange(screen == "main" ? new[] { It(1, "Файл", 10, 10), It(2, "Вставка", 150, 10), It(3, "Вид", 300, 10) } : new[] { It(1, "Таблица", 40, 80), It(2, "Рисунок", 200, 80), It(3, "Удалить", 360, 80) });
                return v;
            }
            async Task Till(int n) { for (int i = 0; i < 200 && Volatile.Read(ref step) < n; i++) await Task.Delay(20); await Task.Delay(120); }
            async Task Click(int x, int y) { mouse = new(x, y); await Task.Delay(40); lock (down) down.Add(Coach.MouseKey); await Task.Delay(80); lock (down) down.Remove(Coach.MouseKey); }
            async Task Press(params int[] k) { lock (down) foreach (var x in k) down.Add(x); await Task.Delay(90); lock (down) down.Clear(); }
            void Fresh(string s = "main", string g = null) { screen = s; game = g; step = 0; lock (marks) marks.Clear(); }
            static Coach.Step St(string name, string act = "click", string value = "") => new(name, 0, "Шаг: " + name, act, value);
            try
            {
                Coach.Key = k => { lock (down) return down.Contains(k); }; Coach.At = () => mouse; Coach.Look = V; Coach.After = _ => " Готово."; Coach.Patience = 4000;
                Coach.Ask = async (_, _, _, ct) => { var t = say = new(TaskCreationOptions.RunContinuationsAsynchronously); using var r = ct.Register(() => t.TrySetCanceled()); return await t.Task; };
                Slipstream.Pointing += Seen;
                var time = Stopwatch.StartNew();

                await Part("урок мышью", async () =>
                {
                    Fresh(); var t = Coach.Run(new[] { St("Вставка"), St("Таблица") }, default);
                    await Till(1); await Click(200, 20); screen = "insert"; await Till(2); await Click(90, 95);
                    var r = await t.WaitAsync(TimeSpan.FromSeconds(8));
                    Is("урок мышью пройден", r.StartsWith("Урок пройден, шагов: 2"), r);
                    var st = marks.Where(m => m.Kind == "step").ToList();
                    Is("рамка на нужной кнопке", st.Count >= 2 && st[0].Box == new Rectangle(150, 10, 120, 30) && st[^1].Box == new Rectangle(40, 80, 120, 30), string.Join(" ", st.Select(m => m.Box)));
                    Is("в конце рамка убрана", marks[^1].Kind == "over");
                });
                await Part("мимо", async () =>
                {
                    Fresh(); var t = Coach.Run(new[] { St("Вид") }, default);
                    await Till(1); await Click(700, 500); await Task.Delay(150);
                    Is("нажатие мимо не засчитано", !t.IsCompleted);
                    await Click(330, 22); Is("после верного — пройден", (await t.WaitAsync(TimeSpan.FromSeconds(5))).StartsWith("Урок пройден"));
                });
                await Part("клавиши", async () =>
                {
                    Fresh(); var t = Coach.Run(new[] { St("", "key", "ctrl+s") }, default);
                    await Till(0); await Task.Delay(200); await Press(0x11); await Task.Delay(100); Is("один Ctrl — ещё не всё", !t.IsCompleted);
                    await Press(0x11, 'S'); Is("Ctrl+S засчитан", (await t.WaitAsync(TimeSpan.FromSeconds(5))).StartsWith("Урок пройден"));
                });
                await Part("ввод", async () =>
                {
                    Fresh(); var t = Coach.Run(new[] { St("Файл", "type") }, default);
                    await Till(1); await Press(0x0D); Is("ввод и Enter", (await t.WaitAsync(TimeSpan.FromSeconds(5))).StartsWith("Урок пройден"));
                });
                await Part("слова", async () =>
                {
                    Fresh(); var t = Coach.Run(new[] { St("Файл"), St("Вид") }, default);
                    await Till(1); say.TrySetResult("дальше"); await Till(2); say.TrySetResult("назад"); await Till(3);
                    Is("«назад» вернул первый шаг", marks.Last(m => m.Kind == "step").Badge == "1", marks.Last(m => m.Kind == "step").Badge);
                    say.TrySetResult("а зачем это нужно"); var r = await t.WaitAsync(TimeSpan.FromSeconds(5));
                    Is("вопрос уходит модели", r.Contains("а зачем это нужно") && r.Contains("На шаге 1"), r);
                });
                await Part("отказ", async () =>
                {
                    Fresh("insert"); var t = Coach.Run(new[] { St("Удалить") }, default);
                    await Till(1); say.TrySetResult("сделай сам"); var r = await t.WaitAsync(TimeSpan.FromSeconds(5));
                    Is("удаление сам не нажимает", r.Contains("нельзя отменить"), r);
                    Fresh("main", "Проба-игра"); t = Coach.Run(new[] { St("Вид") }, default);
                    await Till(1); say.TrySetResult("сделай сам"); r = await t.WaitAsync(TimeSpan.FromSeconds(5));
                    Is("в игре сам не нажимает", r.Contains("в играх"), r);
                });
                await Part("нет кнопки", async () =>
                {
                    Fresh(); time.Restart(); var t = Coach.Run(new[] { St("Несуществующая кнопка") }, default);
                    var r = await t.WaitAsync(TimeSpan.FromSeconds(12));
                    Is("кнопки нет — урок не врёт", !r.StartsWith("Урок пройден"), r);
                    Is("…и не висит", time.ElapsedMilliseconds < 10_000, time.ElapsedMilliseconds + " мс");
                });
                await Part("ушёл", async () =>
                {
                    Fresh(); Coach.Patience = 500; var r = await Coach.Run(new[] { St("Вид") }, default).WaitAsync(TimeSpan.FromSeconds(8)); Coach.Patience = 4000;
                    Is("человек ушёл", r.Contains("пока ничего не сделал"), r);
                    using var stop = new CancellationTokenSource(); Fresh(); var t = Coach.Run(new[] { St("Вид") }, stop.Token); await Till(1); stop.Cancel();
                    bool off = false; try { await t.WaitAsync(TimeSpan.FromSeconds(3)); } catch (OperationCanceledException) { off = true; }
                    Is("отмена обрывает урок", off && marks[^1].Kind == "over");
                });
            }
            finally { Slipstream.Pointing -= Seen; (Coach.Key, Coach.At, Coach.Look, Coach.After, Coach.Ask, Coach.Patience) = (key, at, look, after, ask, wait); }

            // ---- лимиты
            await Part("лимиты", () =>
            {
                Is("срок «1m30s»", Ai.Reset("1m30s") == TimeSpan.FromSeconds(90), Ai.Reset("1m30s") + "");
                Is("срок «7.66s»", Ai.Reset("7.66s") is { } a && Math.Abs(a.TotalSeconds - 7.66) < 0.01);
                Is("срок «120ms»", Ai.Reset("120ms") is { } b && b.TotalMilliseconds is > 100 and < 140, Ai.Reset("120ms") + "");
                var g = Ai.Find("groq"); var model = Ai.Model(g);
                Ai.ForgetLimits();
                using (var r = new HttpResponseMessage())
                {
                    foreach (var (k, v) in new[] { ("x-ratelimit-limit-tokens", "8000"), ("x-ratelimit-remaining-tokens", "1000"), ("x-ratelimit-reset-tokens", "40s"), ("x-ratelimit-remaining-requests", "10"), ("x-ratelimit-reset-requests", "2m") }) r.Headers.TryAddWithoutValidation(k, v);
                    Ai.Note(g, model, r);
                }
                Is("сколько помещается", Ai.Room(g, model) == 8000, Ai.Room(g, model) + "");
                Is("подождать, пока накопится", Ai.Breath(g, model, 4500) is var w && w.TotalSeconds is > 10 and < 30, Ai.Breath(g, model, 4500) + "");
                Is("хватает — не ждать", Ai.Breath(g, model, 900) == default);
                Is("не исчерпан", !Ai.Resting(g, model, out _));
                Ai.Tired(g, model, 429, "Rate limit reached for model on requests per day (RPD): Limit 1000. Please try again in 30s", null);
                Is("дневной лимит — отдых", Ai.Resting(g, model, out var why) && why.Contains("Groq"), why);
                Ai.ForgetLimits();
                Ai.Tired(g, model, 413, "Request too large: Limit 6000, Requested 11200", null);
                Is("слишком длинный запрос — запомнил размер", Ai.Room(g, model) == 6000 && !Ai.Resting(g, model, out _));
                Ai.ForgetLimits();
                var (fall, keys) = (S.AiFallback, S.AiKeys);
                S.AiFallback = "auto"; S.AiKeys = new(); Ai.SetKey(Ai.Find("openai"), "sk-test-0"); Ai.SetKey(Ai.Find("groq"), "gsk_test0"); Ai.SetKey(Ai.Find("gemini"), "AIzatest0");
                var order = Ai.Backups(Ai.Find("openai")).Select(p => p.Key).ToList();
                Is("запасные: свои бесплатные, потом без ключа", order.Count >= 3 && order.Contains("groq") && order[^1] is "free" or "llm7" && !order.Contains("openai"), string.Join(",", order));
                Is("платный сам не подключается", !Ai.Backups(Ai.Find("groq")).Any(p => p.Key == "openai"));
                S.AiFallback = fall; S.AiKeys = keys;
                return Task.CompletedTask;
            });
            return res;
        }

        /// <summary>Поиск: разбор ответа Exa, бесплатные и платные источники Monid на ненастоящем сервере, потом настоящий интернет без ключей.</summary>
        static int FindTest(string output)
        {
            var res = Pump(FindCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> FindCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (ok ? "" : "  ← " + extra));
            async Task Part(string name, Func<Task> f) { try { await f(); } catch (Exception e) { res.Add("BAD  " + name + "  ← " + e); } }
            async Task<string> Err(Func<Task> f) { try { await f(); return ""; } catch (InvalidOperationException e) { return e.Message; } }
            var S = Store.Settings;
            Store.Data.AiSpend = new(); S.ExaKey = ""; S.MonidKey = ""; S.WebFinder = "auto"; S.MonidDay = 0.5;

            var two = Finders.Blocks("Title: Первая\nURL: https://a.example/1\nPublished: N/A\nAuthor: Кто-то\nHighlights:\n# Заголовок\n\n\n\nТекст <sup>1</sup> тут\n\n---\n\nTitle: Вторая\nURL: https://b.example/2\nPublished: 2026-01-01\nAuthor: N/A\nHighlights:\nЕщё текст");
            Is("разбор ответа Exa", two.Count == 2 && two[0].Title == "Первая" && two[1].Url == "https://b.example/2" && two[0].Text == "# Заголовок\nТекст 1 тут" && two[1].Text == "Ещё текст", string.Join(" ## ", two));
            Is("пустой ответ Exa", Finders.Blocks("No results found").Count == 0);

            Is("действие словами", Finders.Path_("TikTok", "") == "/free/tiktok/search" && Finders.Path_("youtube", "subtitles") == "/free/youtube/transcript" && Finders.Path_("reddit", "posts") == "/free/reddit/subreddit-posts" && Finders.Path_("instagram", "videos") == "/free/instagram/reels");
            static JsonObject P(string s) => (JsonObject)JsonNode.Parse(s);
            var f1 = Finders.Fill(P("""{"query":{"type":"string"},"limit":{"type":"integer","maximum":10},"postedWithin":{"enum":["this-week","this-month"]},"sortBy":{}}"""), new[] { "query" }, "космос", 25, "this-week").ToJsonString(Ai.Raw);
            Is("параметры по описанию", f1 == """{"query":"космос","limit":10,"postedWithin":"this-week"}""", f1);
            var f2 = Finders.Fill(P("""{"url":{},"username":{}}"""), Array.Empty<string>(), "https://www.tiktok.com/@nasa", 5, "").ToJsonString(Ai.Raw);
            Is("ссылка — только ссылкой", f2 == """{"url":"https://www.tiktok.com/@nasa"}""", f2);
            var f3 = Finders.Fill(P("""{"username":{}}"""), new[] { "username" }, "@nasa", 5, "").ToJsonString(Ai.Raw);
            Is("имя без собаки", f3 == """{"username":"nasa"}""", f3);
            var f4 = Finders.Fill(P("""{"videoId":{}}"""), new[] { "videoId" }, "https://www.youtube.com/watch?v=dQw4w9WgXcQ", 5, "").ToJsonString(Ai.Raw);
            Is("номер видео из ссылки", f4 == """{"videoId":"dQw4w9WgXcQ"}""", f4);

            // ---- цены
            static JsonNode N(string s) => JsonNode.Parse(s);
            Is("цена за запуск", Finders.Cost(N("""{"type":"PER_CALL","amount":{"value":0.015}}"""), 20).Most == 0.015);
            Is("цена за результат", Math.Abs(Finders.Cost(N("""{"type":"PER_RESULT","amount":{"value":0.002},"flatFee":{"value":0.01}}"""), 20).Most - 0.05) < 1e-9);
            Is("цена пачками", Math.Abs(Finders.Cost(N("""{"type":"PER_UNIT","amount":{"value":0.004},"per":10,"unit":"result"}"""), 25).Most - 0.012) < 1e-9);
            Is("цена зависит — берём наибольшую", Finders.Cost(N("""{"type":"PER_UNIT_MATRIX","amount":{"value":0.3},"variants":[{"price":{"type":"PER_CALL","amount":{"value":0.3}}},{"price":{"type":"PER_CALL","amount":{"value":0.9}}}]}"""), 1).Most == 0.9);
            Is("цены нет — неизвестна", Finders.Cost(null, 1).Most < 0);

            var (mcp, api, monid, open) = (Finders.ExaMcp, Finders.ExaApi, Finders.MonidApi, Finders.MonidOpen);
            using (var fake = new FakeAi())
            {
                var home = $"http://localhost:{fake.Port}";
                (Finders.ExaMcp, Finders.ExaApi, Finders.MonidApi, Finders.MonidOpen) = (home + "/mcp", home + "/search", home + "/v1", home + "/public");
                int polls = 0, runs = 0; string cost = "0.02"; int code = 200;
                const string js = "application/json";
                fake.Route = (path, body) =>
                {
                    switch (path)
                    {
                        case "/mcp": return (429, js, "{}");
                        case "/search": return (200, js, """{"results":[{"title":"С ключом","url":"https://k.example","highlights":["раз","два"]}]}""");
                        case "/v1/inspect": return (200, js, """{"input":{"body":{"type":"object","properties":{"query":{"type":"string"},"limit":{"type":"integer","maximum":20}},"required":["query"]}}}""");
                        case "/v1/run":
                            runs++;
                            if (code != 200) return (code, js, """{"message":"no"}""");
                            if ((string)body?["endpoint"] == "/free/tiktok/search") return (200, js, """{"runId":"r1","output":[{"caption":"Видео","likes":5,"thumbnailUrl":"https://x","empty":null}],"price":{"actualCost":{"value":0,"unit":"MICRO_DOLLAR"}}}""");
                            return (202, js, """{"runId":"r2","status":"RUNNING"}""");
                        case "/v1/runs/r2": return (200, js, ++polls < 2 ? """{"status":"RUNNING"}""" : """{"status":"COMPLETED","output":{"posts":["один"]},"price":{"actualCost":{"value":12000,"unit":"MICRO_DOLLAR"}}}""");
                        case "/public/endpoints": return (200, js, """{"items":[{"provider":"acme","endpoint":"/x/posts","displayName":"Посты X","displayDescription":"Posts","price":{"type":"PER_CALL","amount":{"value":COST}}}]}""".Replace("COST", cost));
                    }
                    return (404, js, "{}");
                };
                await Part("Exa", async () =>
                {
                    Finders.ForgetRest();
                    Is("Exa исчерпана — обычный поиск", await Finders.Exa("a", 3, default) == null);
                    int was = fake.Got.Count; await Finders.Exa("a", 3, default); Is("…и её не дёргаем", fake.Got.Count == was);
                    Finders.ForgetRest(); S.ExaKey = Secret.Protect("test-key");
                    Is("Exa с ключом", await Finders.Exa("a", 3, default) is { Count: 1 } x && x[0].Text == "раз\nдва"); S.ExaKey = "";
                });
                await Part("Monid", async () =>
                {
                    Is("без ключа — понятный отказ", (await Err(() => Finders.Social("tiktok", "search", "космос", 5, "", default))).Contains("ключ Monid"));
                    S.MonidKey = Secret.Protect("test-key");
                    var got = await Finders.Social("tiktok", "search", "космос", 5, "", default);
                    Is("бесплатные данные", got.Contains("Видео") && !got.Contains("thumbnail") && !got.Contains("empty"), got);
                    Is("отправлено по описанию", fake.Got[^1]?["input"]?.ToJsonString(Ai.Raw) == """{"query":"космос","limit":5}""", fake.Got[^1]?.ToJsonString(Ai.Raw));
                    code = 429; Is("лимит — понятными словами", (await Err(() => Finders.Social("tiktok", "search", "космос", 5, "", default))).Contains("50 запросов")); code = 200;
                    Is("каталог с ценами", (await Finders.Catalog("x posts", default)).Contains("provider=acme endpoint=/x/posts — $0.020 "), await Finders.Catalog("x posts", default));
                });
                await Part("Monid: платное", async () =>
                {
                    string asked = null; string answer = I18n.T("Нет");
                    Task<string> Q(string q, string[] o) { asked = q; return Task.FromResult(answer); }
                    JsonObject In() => new() { ["query"] = "космос" };
                    runs = 0;
                    var about = await Finders.Paid("acme", "/x/posts", null, Q, default);
                    Is("без параметров — только описание", about.Contains("query") && runs == 0 && asked == null, about);
                    var no = await Finders.Paid("acme", "/x/posts", In(), Q, default);
                    Is("перед запуском видна цена", asked != null && asked.Contains("$0.020"), asked);
                    Is("«Нет» — не запущено", runs == 0 && no.Contains("не разрешил") && Ai.SpentBy("monid", 1).Cost == 0);
                    answer = I18n.T("Да"); var yes = await Finders.Paid("acme", "/x/posts", In(), Q, default);
                    Is("«Да» — данные получены", runs == 1 && yes.Contains("один"), yes);
                    Is("записана настоящая цена", Math.Abs(Ai.SpentBy("monid", 1).Cost - 0.012) < 1e-9, Ai.SpentBy("monid", 1).Cost + "");
                    code = 402; Is("нет денег — понятно", (await Err(() => Finders.Paid("acme", "/x/posts", In(), Q, default))).Contains("нет денег"));
                    Is("…и расход не записан", Math.Abs(Ai.SpentBy("monid", 1).Cost - 0.012) < 1e-9); code = 200;
                    cost = "0.6"; asked = null; runs = 0;
                    Is("дороже предела — даже не спрашиваем", (await Err(() => Finders.Paid("acme", "/x/posts", In(), Q, default))).Contains("предел") && asked == null && runs == 0);
                    Is("чужой адрес не запускается", (await Err(() => Finders.Paid("acme", "/x/other", In(), Q, default))).Contains("Такого источника нет"));
                    S.MonidDay = 0; Is("выключено в настройках", (await Err(() => Finders.Paid("acme", "/x/posts", In(), Q, default))).Contains("выключены")); S.MonidDay = 0.5;
                });
                S.MonidKey = "";
            }
            (Finders.ExaMcp, Finders.ExaApi, Finders.MonidApi, Finders.MonidOpen) = (mcp, api, monid, open);

            // ---- настоящий интернет
            Finders.ForgetRest();
            await Part("интернет", async () =>
            {
                var sw = Stopwatch.StartNew();
                var x = await Finders.Exa("как закрепить верхнюю строку в Excel", 4, default);
                res.Add($"ok   настоящая Exa без ключа: {sw.ElapsedMilliseconds} мс, найдено {x?.Count ?? 0}");
                Is("Exa нашла", x is { Count: > 0 } && x[0].Text.Length > 100);
                foreach (var (app, q, need) in new[] { ("Excel", "как закрепить верхнюю строку", "акреп"), ("Stardew Valley", "как поймать легендарную рыбу весной", "") })
                {
                    sw.Restart(); var h = await AiAgent.Help(app, q, default);
                    res.Add($"ok   справка «{app}»: {sw.ElapsedMilliseconds} мс, {h.Length} знаков");
                    Is("справка по делу: " + app, h.Length > 400 && h.Contains(need) && h.Contains("http"), h);
                }
                S.WebFinder = "duck"; sw.Restart(); int found = -1;
                try { found = (await AiAgent.Search("как закрепить строку в Excel", default)).Count; } catch (InvalidOperationException e) { Is("запасной поиск честно говорит, что его не пускают", e.Message.Contains("не пускают"), e.Message); }
                S.WebFinder = "auto"; res.Add($"ok   запасной поиск: {sw.ElapsedMilliseconds} мс, " + (found < 0 ? "сейчас закрыт для этого адреса" : "найдено " + found)); Is("запасной поиск не молчит", found != 0);
                sw.Restart(); var c = await Finders.Catalog("google maps places", default);
                res.Add($"ok   каталог Monid: {sw.ElapsedMilliseconds} мс"); Is("настоящий каталог Monid", c.Contains("provider=") && c.Contains('$'), c);
            });
            return res;
        }
    }
}
