using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Чат, агент и Slipstream без интернета: вместо провайдера — свой маленький сервер, который отвечает как настоящий.</summary>
        static int ChatTest(string output)
        {
            var job = Task.Run(ChatCheck);
            job.Wait();
            File.WriteAllLines(output, job.Result);
            return job.Result.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        /// <summary>Отвечает по очереди заготовленными ответами и помнит запросы.</summary>
        sealed class FakeAi : IDisposable
        {
            readonly HttpListener _l = new();
            public readonly int Port;
            public readonly Queue<(int Code, string Type, string Body)> Next = new();
            public readonly List<JsonNode> Got = new();
            /// <summary>Ответ по адресу запроса; null — брать из очереди.</summary>
            public Func<string, JsonNode, (int, string, string)?> Route;
            public FakeAi()
            {
                using (var s = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { s.Start(); Port = ((IPEndPoint)s.LocalEndpoint).Port; }
                _l.Prefixes.Add($"http://localhost:{Port}/");
                _l.Start();
                _ = Task.Run(async () =>
                {
                    while (_l.IsListening)
                    {
                        HttpListenerContext c;
                        try { c = await _l.GetContextAsync(); } catch (Exception) { return; }
                        using var r = new StreamReader(c.Request.InputStream, Encoding.UTF8);
                        var text = await r.ReadToEndAsync();
                        (int, string, string) a;
                        lock (Got) { try { Got.Add(JsonNode.Parse(text)); } catch (JsonException) { Got.Add(null); } a = Route?.Invoke(c.Request.Url.AbsolutePath, Got[^1]) is { } hit ? hit : Next.Count > 0 ? Next.Dequeue() : (500, "application/json", "{\"error\":{\"message\":\"пусто\"}}"); }
                        c.Response.StatusCode = a.Item1; c.Response.ContentType = a.Item2;
                        // кусками по 7 байт: буквы и метки рвутся посередине, как в настоящей сети
                        var bytes = Encoding.UTF8.GetBytes(a.Item3);
                        try { for (int i = 0; i < bytes.Length; i += 7) { c.Response.OutputStream.Write(bytes, i, Math.Min(7, bytes.Length - i)); if (i % 70 == 0) c.Response.OutputStream.Flush(); } c.Response.Close(); } catch (HttpListenerException) { }
                    }
                });
            }
            public void Sse(params string[] data) => Next.Enqueue((200, "text/event-stream", string.Concat(data.Select(d => "data: " + d + "\n\n")) + "data: [DONE]\n\n"));
            public void Events(params string[] data) => Next.Enqueue((200, "text/event-stream", string.Concat(data.Select(d => "event: " + (string)JsonNode.Parse(d)["type"] + "\ndata: " + d + "\n\n"))));
            public void Fail(int code, string why) => Next.Enqueue((code, "application/json", new JsonObject { ["error"] = new JsonObject { ["message"] = why } }.ToJsonString()));
            public void Dispose() => _l.Abort();
        }

        static async Task<List<string>> ChatCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (ok ? "" : "  ← " + extra));
            async Task Part(string name, Func<Task> f) { try { await f(); } catch (Exception e) { res.Add("BAD  " + name + "  ← " + e); } }
            static string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            static string T(int i, string id, string name, string args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["id"] = id, ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args } }) } }) }.ToJsonString();

            Store.Settings.AiFallback = "none";
            Store.Settings.AiMode = "auto";
            using var fake = new FakeAi();
            var own = Ai.AddCustom(new AiCustomProvider { Name = "Проверка", BaseUrl = $"http://localhost:{fake.Port}/v1", Model = "m1", NeedsKey = false });
            var p = Ai.Find("c:" + own.Id);

            var schema = McpServer.Schema(("x", "string", "что", true));
            var done = new ConcurrentQueue<string>();
            AiTool Tool(string name, int risk, int ms) => new(name, name, "проверка " + name, risk, schema, async a => { done.Enqueue("+" + name); await Task.Delay(ms); done.Enqueue("-" + name); return "результат " + a.GetProperty("x").GetString(); });

            await Part("потоковые вызовы", async () =>
            {
                fake.Sse(D("Смо"), D("трю"), T(0, "c1", "look", "{\"x\":"), T(0, null, null, "\"раз\"}"), T(1, "c2", "act", "{\"x\":\"два\"}"));
                string text = ""; var calls = new List<string>();
                var r = await Ai.Talk(new[] { new AiMsg("user", "привет") }, "правила", new[] { Tool("look", 0, 1), Tool("act", 1, 1) }, d => text += d, c => calls.Add(c.Name + c.Args), default, p);
                Is("вызовы собраны из кусочков", calls.SequenceEqual(new[] { "look{\"x\":\"раз\"}", "act{\"x\":\"два\"}" }), string.Join(" | ", calls));
                Is("текст ответа", text == "Смотрю" && r.Text == "Смотрю", text);
                Is("инструменты ушли в запрос", fake.Got[^1]["tools"]?.AsArray().Count == 2 && (string)fake.Got[^1]["messages"][0]["role"] == "system");
            });

            await Part("отказы сервера", async () =>
            {
                fake.Fail(400, "This model does not support image input");
                fake.Fail(400, "tools is not supported");
                fake.Sse(D("Делаю <ca"), D("ll>{\"tool\":\"look\",\"args\":{\"x\":\"три\"}}</ca"), D("ll> готово"));
                string text = ""; var calls = new List<string>();
                var pic = new AiPart("image", "image/png", new byte[] { 1, 2, 3 }, "(на снимке кот)");
                var r = await Ai.Talk(new[] { new AiMsg("user", "что тут") { Parts = new() { pic } } }, "правила", new[] { Tool("look", 0, 1) }, d => text += d, c => calls.Add(c.Args), default, p);
                Is("вызов найден в тексте", calls.Count == 1 && calls[0].Contains("три"), string.Join("|", calls));
                Is("разметка вызова не видна", !text.Contains('<') && text.Contains("готово"), text);
                var last = fake.Got[^1];
                Is("картинка заменена словами", last["messages"][1]["content"].ToJsonString().Contains("image_url") == false && ((string)last["messages"][1]["content"]).Contains("кот"));
                Is("инструменты описаны текстом", last["tools"] == null && ((string)last["messages"][0]["content"]).Contains("<call>"));
                Is("отказ запомнен", !Ai.Sees(p) && !Ai.NativeTools(p));
            });

            await Part("агент", async () =>
            {
                var b = Ai.AddCustom(new AiCustomProvider { Name = "Проверка 2", BaseUrl = $"http://localhost:{fake.Port}/v1", Model = "m2", NeedsKey = false });
                var q = Ai.Find("c:" + b.Id);
                var dir = Path.Combine(Store.Dir, "..", "agent-test"); Directory.CreateDirectory(dir);
                var file = Path.GetFullPath(Path.Combine(dir, "заметка.txt")); File.WriteAllText(file, "внутри лежит слово якорь", new UTF8Encoding(false));
                string J(object o) => JsonSerializer.Serialize(o, Ai.Raw);
                fake.Sse(D("Читаю."), T(0, "a", "file_read", J(new { path = file })), T(1, "b", "file_read", "{}"), T(2, "c", "no_such", "{}"));
                fake.Sse(T(0, "d", "file_write", J(new { path = file, text = "новое" })));
                fake.Sse(D("В файле слово «якорь».\n<next>Измени файл|Удали его</next>"));
                var steps = new List<string>(); int asked = 0;
                var view = new AiView { Step = s => { lock (steps) steps.Add(s.Tool + ":" + s.State); }, Approve = s => { if (s.Tool == "file_read") return Task.FromResult(AiAnswer.Once); asked++; return Task.FromResult(AiAnswer.No); } };
                var msgs = new List<AiMsg> { new("user", "что в файле") };
                var r = await AiAgent.Run(msgs, view, default, "auto", q, next: true);
                var results = msgs.Where(m => m.Role == "tool").ToList();
                Is("файл прочитан", results[0].Text.Contains("якорь"), results[0].Text);
                Is("пропущенный параметр назван", results[1].Failed && results[1].Text.Contains("path"), results[1].Text);
                Is("чужое имя отвергнуто", results[2].Failed);
                Is("запись без разрешения не сделана", asked >= 1 && results[3].Failed && File.ReadAllText(file).Contains("якорь"), "спросили " + asked);
                var (shown, next) = AiAgent.SplitNext(r.Text);
                Is("продолжения отделены", next.Length == 2 && !shown.Contains("<next") && shown.StartsWith("Читаю."), r.Text);
                var sent = fake.Got[^1]["messages"].AsArray();
                Is("история вызовов в запросе", sent.Any(m => (string)m["role"] == "tool" && (string)m["tool_call_id"] == "d") && sent.Any(m => m["tool_calls"] != null));
                File.Delete(file);
            });

            await Part("порядок действий", async () =>
            {
                var order = new ConcurrentQueue<string>();
                fake.Sse(T(0, "1", "remember", "{\"text\":\"любит чай\"}"), T(1, "2", "forget", "{\"text\":\"любит чай\"}"), T(2, "3", "remember", "{\"text\":\"мой пароль 123\"}"));
                fake.Sse(D("Готово"));
                Store.Data.AiMemory.Clear();
                var b = Ai.Find("c:" + Store.Settings.AiCustom[^1].Id);
                var msgs = new List<AiMsg> { new("user", "запомни") };
                await AiAgent.Run(msgs, new AiView { Step = s => { if (s.State is "ok" or "bad") order.Enqueue(s.Tool); } }, default, "auto", b);
                Is("действия по очереди", order.SequenceEqual(new[] { "remember", "forget", "remember" }) && Store.Data.AiMemory.Count == 0, string.Join(",", order));
                Is("пароль не запомнен", msgs.Last(m => m.Role == "tool").Failed);
            });

            await Part("Claude", async () =>
            {
                var c = Ai.AddCustom(new AiCustomProvider { Name = "Проверка 3", BaseUrl = $"http://localhost:{fake.Port}", Model = "claude-opus-5-6", Kind = "anthropic" });
                var q = Ai.Find("c:" + c.Id);
                Ai.SetKey(q, "test-key");
                string start = "{\"type\":\"message_start\",\"message\":{\"id\":\"m\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-opus-5-6\",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":11,\"output_tokens\":1}}}";
                string End(string why) => "{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"" + why + "\",\"stop_sequence\":null},\"usage\":{\"output_tokens\":7}}";
                fake.Events(start,
                    "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"\"}}", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"думаю\"}}", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"signature_delta\",\"signature\":\"SIG\"}}", "{\"type\":\"content_block_stop\",\"index\":0}",
                    "{\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}", "{\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"Смотрю\"}}", "{\"type\":\"content_block_stop\",\"index\":1}",
                    "{\"type\":\"content_block_start\",\"index\":2,\"content_block\":{\"type\":\"tool_use\",\"id\":\"tu\",\"name\":\"chat_search\",\"input\":{}}}", "{\"type\":\"content_block_delta\",\"index\":2,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"query\\\":\"}}", "{\"type\":\"content_block_delta\",\"index\":2,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"\\\"чай\\\"}\"}}", "{\"type\":\"content_block_stop\",\"index\":2}",
                    End("tool_use"), "{\"type\":\"message_stop\"}");
                fake.Events(start, "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Нет такого\"}}", "{\"type\":\"content_block_stop\",\"index\":0}", End("end_turn"), "{\"type\":\"message_stop\"}");
                var msgs = new List<AiMsg> { new("user", "найди") { Parts = new() { new("image", "image/png", new byte[] { 1, 2, 3 }, null) } } };
                var r = await AiAgent.Run(msgs, new AiView(), default, "auto", q);
                Is("ответ после инструмента", r.Text.Contains("Нет такого") && r.In == 22, r.Text);
                var body = fake.Got[^1];
                var turn = body["messages"][1]["content"].AsArray();
                Is("рассуждения вернулись без изменений", (string)turn[0]["type"] == "thinking" && (string)turn[0]["signature"] == "SIG" && (string)turn[0]["thinking"] == "думаю", turn.ToJsonString());
                Is("результат с номером вызова", (string)body["messages"][2]["content"][0]["type"] == "tool_result" && (string)body["messages"][2]["content"][0]["tool_use_id"] == "tu");
                Is("картинка в формате Claude", (string)body["messages"][0]["content"][0]["source"]["media_type"] == "image/png");
                Is("схема инструмента на месте", body["tools"].AsArray().Any(t => (string)t["name"] == "chat_search" && t["input_schema"]["properties"]["query"] != null));
            });

            await Part("рефлексы", () =>
            {
                var apps = new[] { "Google Chrome", "Discord", "Telegram", "Spotify", "Калькулятор", "Visual Studio Code", "Блокнот", "Steam", "Настройки" }.Select(n => new AppIndex.App(n, n, null)).ToList();
                string Go(string words, bool final = true)
                {
                    var parts = words.Split(' '); int at = 0; var got = new List<string>();
                    while (at < parts.Length && Reflex.Parse(string.Join(' ', parts.Skip(at)), apps, final) is { } a) { at += Math.Max(1, a.Words); got.Add(a.Tool + (a.Args.Count > 0 ? "(" + string.Join(",", a.Args.Select(x => x.Value.ToString())) + ")" : "")); }
                    return string.Join(" ", got) + (at < parts.Length ? " ИИ[" + string.Join(' ', parts.Skip(at)) + "]" : "");
                }
                foreach (var (said, want) in new[]
                {
                    ("открой хром", "app_open(Google Chrome)"), ("слушай открой пожалуйста дискорд", "app_open(Discord)"), ("открой дискорт и включи музыку", "app_open(Discord) media_control(play)"), ("відкрий телеграм", "app_open(Telegram)"), ("open spotify", "app_open(Spotify)"),
                    ("запусти калькулятор а потом прокрути вниз", "app_open(Калькулятор) screen_scroll(down,6)"), ("открой ютуб", "open(https://www.youtube.com)"), ("загугли рецепт борща и пампушек", "browser_open(рецепт борща и пампушек)"),
                    ("поставь таймер на пятнадцать минут", "timer_start(15)"), ("поставь таймер на полчаса", "timer_start(30)"), ("постав таймер на дві години", "timer_start(120)"), ("постав таймер на пів години", "timer_start(30)"), ("громкость тридцать пять", "set_volume(35)"), ("сделай звук на сорок процентов", "set_volume(40)"),
                    ("нажми сохранить", "screen_click(сохранить)"), ("натисни на надіслати", "screen_click(надіслати)"), ("следующая песня", "media_control(next)"), ("пауза", "media_control(pause)"), ("новая вкладка", "screen_keys(ctrl+t)"),
                    ("найди там самое дешёвое", " ИИ[найди там самое дешёвое]"), ("нажми на вторую ссылку", " ИИ[нажми на вторую ссылку]"), ("открой его", " ИИ[открой его]"), ("объясни что на экране", " ИИ[объясни что на экране]"), ("включи свет в комнате", " ИИ[включи свет в комнате]"),
                    ("открой хром и найди там котиков", "app_open(Google Chrome) ИИ[и найди там котиков]"), ("напиши маме что я опаздываю", " ИИ[напиши маме что я опаздываю]"),
                })
                {
                    var got = Go(said);
                    if (want != null) Is("«" + said + "»", got == want, got);
                }
                Is("«открой» ждёт названия", Reflex.Parse("открой", apps, false) == null);
                Is("«включи» ждёт продолжения", Reflex.Parse("включи", apps, false) == null);
                Is("«открой хром» ещё может дописаться", Reflex.Parse("открой хром", apps, false) is { Whole: false });
                Is("запомнить сценарий", Reflex.SaveAs("запомни это как утро") == "утро" && Reflex.Stop("всё хватит") && Reflex.Yes("да давай") && !Reflex.Yes("дальше"));
                return Task.CompletedTask;
            });

            await Part("границы", () =>
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                foreach (var bad in new[] { home + @"\.ssh\id_rsa", home + @"\AppData\Roaming\Telegram Desktop\tdata\x", home + @"\AppData\Local\Google\Chrome\User Data\Default\Login Data", home + @"\Documents\base.kdbx", home + @"\project\.env", Path.Combine(Store.Dir, "settings.json"), @"\\evil\share\x" })
                { bool no = false; try { AiAgent.Full(bad); } catch (InvalidOperationException) { no = true; } Is("закрыто: " + Path.GetFileName(bad), no); }
                Is("рабочий стол по имени", AiAgent.Full("Рабочий стол/a.txt") == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "a.txt"), AiAgent.Full("Рабочий стол/a.txt"));
                Is("банк закрыт", Sight.Closed("chrome", "ПриватБанк — Приват24") && Sight.Closed("KeePassXC", "") && !Sight.Closed("chrome", "Новости"));
                Is("серьёзные кнопки", new[] { "Отправить", "Видалити", "Pay now", "Оформить заказ", "Send" }.All(Sight.Serious) && !new[] { "Поиск", "Назад", "Settings" }.Any(Sight.Serious));
                Is("выдумки распознавания", Ears.Ghost("Субтитры сделал DimaTorzok") && Ears.Ghost("Продолжение следует...") && !Ears.Ghost("включи музыку"));
                Is("выдача поиска", AiAgent.Duck("<a rel=\"nofollow\" class=\"result__a\" href=\"//duckduckgo.com/l/?uddg=https%3A%2F%2Fa.b%2Fc&amp;rut=1\">За<b>г</b>оловок</a> x <a class=\"result__snippet\" href=\"y\">Кусок &amp; текст</a>") is { Count: 1 } d && d[0].Url == "https://a.b/c" && d[0].Title == "Заголовок" && d[0].Text == "Кусок & текст");
                var wav = Mic.Wav(new short[16000]);
                Is("WAV", wav.Length == 32044 && Encoding.ASCII.GetString(wav, 0, 4) == "RIFF");
                return Task.CompletedTask;
            });

            await Part("разговоры", () =>
            {
                Store.Settings.AiKeepChat = true;
                var d = Chats.New(); d.Messages.Add(new AiMessage("user", "Как приготовить борщ с пампушками?") { At = DateTime.Now }); d.Messages.Add(new AiMessage("assistant", "Возьми свёклу") { Steps = new() { new AiStep { Tool = "web_search", Title = "Поиск", State = "ok" } } });
                Chats.Save(d);
                var path = Path.Combine(Store.Dir, "chats", d.Id + ".json");
                var back = JsonSerializer.Deserialize<ChatDoc>(File.ReadAllText(path));
                Is("разговор сохранён", back.Messages.Count == 2 && back.Messages[1].Steps[0].Title == "Поиск" && d.Title.StartsWith("Как приготовить"), d.Title);
                Is("поиск с другим окончанием", Chats.Search("борща").Any(h => h.Chat == d));
                var b = Chats.Branch(d, 1);
                Is("ветка", b.Messages.Count == 1 && b.Id != d.Id);
                Is("выгрузка", Chats.Export(d, true).Contains("свёклу") && Chats.Export(d, false).StartsWith("# "));
                return Task.CompletedTask;
            });
            return res;
        }
    }
}
