using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Платное или нет, цена, учёт, лимит, экономия; свой сервер: пример из документации, поиск протокола, полная проверка.</summary>
        static int MoneyTest(string output)
        {
            var res = Pump(MoneyCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        /// <summary>Проверка идёт в фоне, а главный поток тем временем живёт: часть кода меняет настройки только на нём.</summary>
        static T Pump<T>(Func<Task<T>> f)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var t = Task.Run(f);
            t.ContinueWith(_ => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            return t.GetAwaiter().GetResult();
        }
        /// <summary>Дождаться того, что отправлено на главный поток.</summary>
        static Task Settled() => System.Windows.Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background).Task;

        static async Task<List<string>> MoneyCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (ok ? "" : "  ← " + extra));
            async Task Part(string name, Func<Task> f) { try { await f(); } catch (Exception e) { res.Add("BAD  " + name + "  ← " + e); } }
            static string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            static string T(string name, string args, int i = 0) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["id"] = "c" + i, ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args } }) } }) }.ToJsonString();
            static string U(string usage) => "{\"choices\":[],\"usage\":" + usage + "}";

            var S = Store.Settings;
            S.AiFallback = "none"; S.AiMode = "auto"; S.AiAutoModel = false; S.AiSave = true; S.AiDayLimit = 0; S.AiPaid = new(); S.AiRates = new();
            Store.Data.AiSpend = new(); Store.Data.AiProof = new(); Store.Data.AiListPrice = new();
            using var fake = new FakeAi();
            int made = 0;
            AiProvider New(string url = null, string kind = "openai", string model = null) { var c = Ai.AddCustom(new AiCustomProvider { Name = "П" + ++made, BaseUrl = url ?? $"http://localhost:{fake.Port}/v1", Model = model ?? "m" + made, Kind = kind, NeedsKey = false }); return Ai.Find("c:" + c.Id); }

            await Part("каталог", async () =>
            {
                fake.Next.Enqueue((200, "application/json", """
                    {"openai":{"models":{"gpt-4.1-mini":{"cost":{"input":0.4,"output":1.6,"cache_read":0.1}},"tiny":{"cost":{"input":1,"output":2,"cache_read":0.1,"cache_write":1.25,"tiers":[{"input":5,"output":10,"cache_read":0.5,"cache_write":6,"tier":{"type":"context","size":1000}}]}}}},
                     "google":{"models":{"gemini-2.5-flash":{"cost":{"input":0.3,"output":2.5}}}},"zhipuai":{"models":{"glm-4-flash":{"cost":{"input":0,"output":0}}}},
                     "acme":{"api":"https://api.acme.example/v1","models":{"big":{"cost":{"input":3,"output":9}},"gift":{"cost":{"input":0,"output":0}}}},"acme-coding-plan":{"api":"https://plan.acme.example/v1","models":{"big":{"cost":{"input":0,"output":0}}}}}
                    """));
                Ai.PriceSource = $"http://localhost:{fake.Port}/prices";
                await Ai.RefreshPrices(true);
                string K(AiProvider p, string m = null) => Ai.Price(p, m).Kind;
                Is("без ключа — бесплатно", K(Ai.Find("free")) == "free" && K(Ai.Find("llm7")) == "free");
                Is("на этом ПК — бесплатно", K(Ai.Find("ollama")) == "free" && K(New()) == "free" && K(New("http://192.168.1.5:8000/v1")) == "free");
                var gpt = Ai.Price(Ai.Find("openai"), "gpt-4.1-mini-2025-04-14");
                Is("OpenAI — платно, цена с датой в имени", gpt.Kind == "paid" && gpt.Rates[0] == 0.4 && gpt.Rates[2] == 0.1, gpt.ToString());
                Is("другая модель чужую цену не берёт", !Ai.Price(Ai.Find("openai"), "gpt-4.1-mini-tts").Known && K(Ai.Find("openai"), "gpt-4.1-mini-tts") == "paid");
                Is("модель с ценой 0 — бесплатно", K(Ai.Find("glm"), "glm-4-flash") == "free");
                Is("лимит — так и сказано", K(Ai.Find("gemini"), "gemini-2.5-flash") == "tier");
                Ai.Learn(Ai.Find("gemini"), "Quota exceeded for metric: generate_content_free_tier_requests"); await Settled();
                Is("сервер сам сказал: бесплатный лимит", K(Ai.Find("gemini"), "gemini-2.5-flash") == "free");
                Ai.SetKey(Ai.Find("gemini"), "новый-ключ".Replace("новый", "new").Replace("ключ", "key"));
                Is("новый ключ — определяем заново", K(Ai.Find("gemini"), "gemini-2.5-flash") == "tier");
                Ai.SetKey(Ai.Find("gemini"), null);
                Is("свой сервер, известный каталогу", Ai.Price(New("https://api.acme.example/v1", model: "big")) is { Kind: "paid", Known: true } && K(New("https://api.acme.example/v1", model: "gift")) == "free");
                Is("тариф-подписка", K(New("https://plan.acme.example/v1", model: "big")) == "plan");
                var odd = New("https://ai.odd.example/v1");
                Is("неизвестный сервер — не притворяемся, что знаем", K(odd) == "unknown" && Ai.Saves(odd));
                S.AiPaid[odd.Key] = "free"; Is("слово пользователя главнее", K(odd) == "free" && !Ai.Saves(odd)); S.AiPaid.Remove(odd.Key);
                S.AiRates[odd.Key] = "0,5 / 2"; Is("своя цена", Ai.Price(odd) is { Kind: "paid" } o && o.Rates[0] == 0.5 && o.Rates[1] == 2); S.AiRates.Remove(odd.Key);
                S.AiBrains = new() { ["claude"] = Environment.ProcessPath }; Is("агент — подписка", K(Ai.Find("a:claude")) == "plan"); S.AiBrains = new();
                var tiny = Ai.Price(Ai.Find("openai"), "tiny");
                Is("счёт: кэш и длинный разговор", Math.Abs(tiny.Cost(900, 100, 500, 100) - (300 * 1 + 100 * 2 + 500 * 0.1 + 100 * 1.25) / 1e6) < 1e-12 && Math.Abs(tiny.Cost(2000, 100, 0, 0) - (2000 * 5 + 100 * 10) / 1e6) < 1e-12);
            });

            await Part("цены из списка моделей", async () =>
            {
                fake.Next.Enqueue((200, "application/json", """{"data":[{"id":"a/x","pricing":{"prompt":"0.000002","completion":"0.00001","input_cache_read":"0.0000002"}},{"id":"a/x:free","pricing":{"prompt":"0","completion":"0"}},{"id":"auto","pricing":{"prompt":"-1","completion":"-1"}},{"id":"tog","pricing":{"input":0.2,"output":0.6}}]}"""));
                var p = New(model: "a/x");
                await Ai.ListModels(p);
                Is("сервер прислал цены", Ai.Price(p, "a/x") is { Kind: "paid" } a && a.Rates[0] == 2 && a.Rates[1] == 10 && Ai.Price(p, "tog").Rates[1] == 0.6 && Ai.Price(p, "a/x:free").Kind == "free", Ai.Price(p, "a/x").ToString());
            });

            await Part("расход", async () =>
            {
                var p = New(); S.AiRates[p.Key] = "1 10";
                fake.Sse(D("Да"), U("{\"prompt_tokens\":1000,\"completion_tokens\":100,\"prompt_tokens_details\":{\"cached_tokens\":400}}"));
                var r = await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, p);
                Is("стоимость по цене", r.In == 1000 && r.Read == 400 && Math.Abs(r.Cost - 0.002) < 1e-9 && (bool)fake.Got[^1]["stream_options"]["include_usage"], r.Cost.ToString());
                fake.Sse(D("Да"), U("{\"prompt_tokens\":10,\"completion_tokens\":1,\"cost\":0.25}"));
                Is("стоимость от сервера вернее", (await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, p)).Cost == 0.25);
                fake.Sse(D("Да"), U("{\"prompt_tokens\":10,\"completion_tokens\":1,\"cost_in_usd_ticks\":5000000000}"));
                Is("xAI: доли цента", (await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, p)).Cost == 0.5);
                Is("сумма за день", Math.Abs(Ai.Spent() - 0.752) < 1e-9 && Ai.SpentBy(p.Key, 30).Calls == 3, Ai.Spent().ToString());
                S.AiDayLimit = 0.5; string why = ""; int asked = fake.Got.Count;
                try { await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, p); } catch (InvalidOperationException e) { why = e.Message; }
                Is("лимит остановил до запроса", why.Contains("$0.75") && fake.Got.Count == asked, why);
                fake.Sse(D("Бесплатно"));
                Is("бесплатному лимит не мешает", (await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, New())).Text == "Бесплатно");
                S.AiDayLimit = 0;
                var q = New(); fake.Fail(400, "Unknown parameter: stream_options"); fake.Sse(D("Ок"));
                Is("сервер без stream_options", (await Ai.Talk(new[] { new AiMsg("user", "а") }, "с", null, null, null, default, q)).Text == "Ок" && fake.Got[^1]["stream_options"] == null);
            });

            await Part("экономия", async () =>
            {
                var cheap = New(); var dear = New(); S.AiRates[dear.Key] = "1 10";
                async Task<JsonNode> Sent(AiProvider p) { fake.Sse(D("Привет")); await AiAgent.Run(new() { new("user", "сделай музыку потише") }, new AiView(), default, "auto", p); return fake.Got[^1]; }
                var a = await Sent(cheap); var b = await Sent(dear);
                int full = a["tools"].AsArray().Count, few = b["tools"].AsArray().Count, big = a.ToJsonString().Length, small = b.ToJsonString().Length;
                Is($"платному — короткий список: {few} вместо {full}, запрос {small / 1024} КБ вместо {big / 1024} КБ", few <= 22 && full > 30 && small < big * 0.7);
                Is("нужное в нём есть", b["tools"].AsArray().Any(t => (string)t["function"]["name"] == "set_volume") && b["tools"].AsArray().Any(t => (string)t["function"]["name"] == "more_tools"));
                var c = await Sent(dear);
                Is("начало запроса одинаковое", b["messages"][0].ToJsonString() == c["messages"][0].ToJsonString() && b["tools"].ToJsonString() == c["tools"].ToJsonString());
                Is("время — в последнем сообщении", !b["messages"][0]["content"].ToString().Contains(DateTime.Now.ToString("dd.MM.yyyy")) && b["messages"].AsArray()[^1]["content"].ToString().Contains(DateTime.Now.ToString("dd.MM.yyyy")), b["messages"].AsArray()[^1].ToJsonString(Ai.Raw));
                var had = b["tools"].AsArray().Select(t => (string)t["function"]["name"]).ToHashSet();
                var hidden = AiAgent.Tools().First(t => !had.Contains(t.Name) && t.Risk == 0 && t.Schema["required"] is not JsonArray { Count: > 0 });
                fake.Sse(T("more_tools", new JsonObject { ["names"] = hidden.Name }.ToJsonString())); fake.Sse(T(hidden.Name, "{}")); fake.Sse(D("Готово"));
                Store.Data.AiMemory.Clear();
                using (new DryRun((_, _) => "сделано"))
                    await AiAgent.Run(new() { new("user", "сделай музыку потише") }, new AiView(), default, "auto", dear);
                var log = fake.Got[^1]["messages"].ToJsonString(Ai.Raw);
                Is("скрытый инструмент можно позвать", log.Contains("сделано") && !log.Contains("Нет инструмента"), log[^Math.Min(400, log.Length)..]);
            });

            await Part("Claude: кэш", async () =>
            {
                var p = New($"http://localhost:{fake.Port}", "anthropic", "claude-sonnet-5-6"); S.AiRates[p.Key] = "2 10 0.1";
                fake.Next.Enqueue((200, "text/event-stream", string.Concat(new[] {
                    """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"claude-sonnet-5-6","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":100,"output_tokens":1,"cache_read_input_tokens":5000,"cache_creation_input_tokens":200}}}""",
                    """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Да"}}""", """{"type":"content_block_stop","index":0}""",
                    """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":20}}""", """{"type":"message_stop"}""" }.Select(d => "event: " + (string)JsonNode.Parse(d)["type"] + "\ndata: " + d + "\n\n"))));
                Ai.SetKey(p, "test-key-123");
                var r = await Ai.Talk(new[] { new AiMsg("user", "а") }, "Правила" + Ai.Moment("сейчас 12:00"), null, null, null, default, p);
                var body = fake.Got[^1];
                Is("просит кэш, время вынесено", (string)body["cache_control"]?["type"] == "ephemeral" && (string)body["system"][0]["cache_control"]["type"] == "ephemeral" && (string)body["system"][0]["text"] == "Правила" && body["messages"].ToJsonString(Ai.Raw).Contains("12:00"), body.ToJsonString(Ai.Raw));
                Is("расход с кэшем", r.In == 5300 && r.Read == 5000 && r.Out == 20 && Math.Abs(r.Cost - (100 * 2 + 200 * 2 + 5000 * 0.1 + 200) / 1e6) < 1e-9, r.In + " " + r.Cost);
            });

            await Part("пример из документации", () =>
            {
                var c = Ai.Recipe("curl https://api.acme.example/v1/chat/completions \\\n  -H \"Authorization: Bearer sk-abcdef123456\" \\\n  -d '{\"model\": \"acme-large\", \"messages\": []}'");
                Is("curl", c is { Key: "sk-abcdef123456", Model: "acme-large" } && Ai.Normalize(c.Url, "openai") == "https://api.acme.example/v1", c?.ToString());
                c = Ai.Recipe("client = OpenAI(\n  base_url=\"https://api.acme.example/v1\",\n  api_key=\"YOUR_API_KEY\")\nclient.responses.create(model=\"acme-r1\")");
                Is("Python, Responses, ключ-образец не берём", c is { Key: null, Model: "acme-r1", Kind: "responses", Url: "https://api.acme.example/v1" }, c?.ToString());
                c = Ai.Recipe("OPENAI_BASE_URL=https://api.acme.example/v1\nOPENAI_API_KEY=sk-realkey99\nMODEL_NAME=acme-small");
                Is(".env", c is { Key: "sk-realkey99", Model: "acme-small" }, c?.ToString());
                c = Ai.Recipe("curl https://x.acme.example/v1/messages -H 'x-api-key: abc12345678' -H 'anthropic-version: 2023-06-01' -d '{\"model\":\"claude-x\"}'");
                Is("Anthropic", c is { Kind: "anthropic", Key: "abc12345678" }, c?.ToString());
                c = Ai.Recipe("curl \"https://me.openai.azure.com/openai/deployments/g/chat/completions?api-version=2025-01-01\" -H \"api-key: 1234567890ab\" -d '{\"messages\":[]}'");
                Is("Azure", c is { Headers: "api-key: {key}", Key: "1234567890ab" } && Ai.Normalize(c.Url, "openai") == "https://me.openai.azure.com/openai/deployments/g?api-version=2025-01-01", c?.ToString());
                return Task.CompletedTask;
            });

            await Part("свой сервер", async () =>
            {
                const string html = "<html>нет такой страницы</html>", J = "application/json";
                var home = $"http://localhost:{fake.Port}";
                async Task<(bool Ok, string Say, AiCustomProvider C)> Find(string url, Func<string, JsonNode, (int, string, string)?> route, string kind = "openai", string model = "")
                {
                    fake.Route = route;
                    var c = Ai.AddCustom(new AiCustomProvider { Name = "С" + ++made, BaseUrl = url, Kind = kind, Model = model, NeedsKey = false });
                    var (ok, say) = await Ai.Detect("c:" + c.Id, default);
                    fake.Route = null;
                    return (ok, say, c);
                }
                const string chat = "{\"choices\":[{\"message\":{\"content\":\"да\"}}]}";
                var x = await Find(home, (path, b) => path == "/v1/models" ? (200, J, "{\"data\":[{\"id\":\"text-embedding-1\"},{\"id\":\"zed-chat\"}]}") : path == "/v1/chat/completions" && (string)b?["model"] == "zed-chat" ? (200, J, chat) : (404, "text/html", html));
                Is("забытое /v1 и модель нашлись", x.Ok && x.C.BaseUrl == home + "/v1" && x.C.Model == "zed-chat" && x.C.Kind == "openai", x.Say + " " + x.C.BaseUrl + " " + x.C.Model);
                x = await Find(home + "/v1", (path, b) => path == "/v1/responses" ? (200, J, "{\"output\":[]}") : (404, J, "{\"error\":{\"message\":\"Unknown endpoint\"}}"), model: "r");
                Is("только Responses API", x.Ok && x.C.Kind == "responses", x.Say);
                x = await Find(home + "/v1", (path, b) => path == "/v1/messages" ? (200, J, "{\"type\":\"message\",\"content\":[]}") : (404, "text/html", html), model: "c");
                Is("только Anthropic", x.Ok && x.C.Kind == "anthropic", x.Say);
                x = await Find(home + "/v1", (path, b) => (401, J, "{\"error\":{\"message\":\"Invalid API key\"}}"), model: "k");
                Is("ключ не подошёл — сказано про ключ", !x.Ok && x.Say.Contains("ключ"), x.Say);
                x = await Find(home, (path, b) => (200, "text/html", html), model: "k");
                Is("сайт вместо API", !x.Ok, x.Say);
                x = await Find("http://localhost:9", (path, b) => null, model: "k");
                Is("сервер выключен", !x.Ok && x.Say.Contains("не отвечает"), x.Say);
            });

            await Part("полная проверка", async () =>
            {
                var p = New();
                static string S1(params string[] d) => string.Concat(d.Select(x => "data: " + x + "\n\n")) + "data: [DONE]\n\n";
                fake.Route = (path, b) =>
                {
                    var last = b["messages"].AsArray()[^1]; var say = last["content"] is JsonArray parts ? parts[0]["text"].ToString() : last["content"].ToString();
                    if (say.StartsWith("Сколько")) return (200, "text/event-stream", S1(D("42")));
                    if (say.StartsWith("Перечисли")) return (200, "text/event-stream", S1("один два три четыре пять".Split(' ').Select(D).ToArray()));
                    if (say.StartsWith("Включи")) return (200, "text/event-stream", S1(T("light_set", "{\"room\":\"кухня\",\"on\":\"true\"}"), T("light_set", "{\"room\":\"спальня\",\"on\":false}", 1)));
                    if ((string)last["role"] == "tool") return (200, "text/event-stream", S1(D("Код 7319")));
                    if (last["content"] is JsonArray) return (400, "application/json", "{\"error\":{\"message\":\"image input is not supported\"}}");
                    return (200, "text/event-stream", S1(D("Не вижу")));
                };
                var all = await Ai.Probe(p, null, default);
                fake.Route = null;
                Is("умения названы верно", string.Join(" ", all.Select(c => c.Mark)) == "ok ok ok ok ok no ok", string.Join("; ", all.Select(c => c.Name + "=" + c.Mark + " " + c.Say)));
                Is("цена в итоге", all[^1].Say.Contains("бесплатно"), all[^1].Say);
            });
            Ai.PriceSource = "https://models.dev/api.json";
            return res;
        }

        /// <summary>Инструменты только записываются, а не выполняются.</summary>
        sealed class DryRun : IDisposable
        {
            public DryRun(Func<string, string, string> f) => AiAgent.Dry.Value = f;
            public void Dispose() => AiAgent.Dry.Value = null;
        }
    }
}
