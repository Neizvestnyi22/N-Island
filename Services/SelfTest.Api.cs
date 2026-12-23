using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Разные модели, протоколы, агенты и плагины: форматы вызовов, отказы серверов, повторы. Поддельный сервер на этом ПК, интернет не нужен.</summary>
        static int ApiTest(string output)
        {
            var res = Task.Run(ApiCheck).GetAwaiter().GetResult();
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> ApiCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (ok ? "" : "  ← " + extra));
            async Task Part(string name, Func<Task> f) { try { await f(); } catch (Exception e) { res.Add("BAD  " + name + "  ← " + e); } }
            static string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            static string T(int i, string id, string name, string args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["id"] = id, ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args } }) } }) }.ToJsonString();

            Store.Settings.AiFallback = "none"; Store.Settings.AiMode = "auto"; Store.Settings.AiAutoModel = false;
            using var fake = new FakeAi();
            int made = 0;
            AiProvider New(string kind = "openai") { var c = Ai.AddCustom(new AiCustomProvider { Name = "П" + ++made, BaseUrl = $"http://localhost:{fake.Port}/v1", Model = "m" + made, Kind = kind, NeedsKey = false }); return Ai.Find("c:" + c.Id); }
            var p = New();
            var tools = new[]
            {
                new AiTool("app_open", "Открыть", "", 1, McpServer.Schema(("name", "string", "", true)), _ => Task.FromResult<object>("ok")),
                new AiTool("set_volume", "Громкость", "", 1, McpServer.Schema(("percent", "integer", "", false), ("mute", "boolean", "", false)), _ => Task.FromResult<object>("ok")),
                new AiTool("web_search", "Поиск", "", 0, McpServer.Schema(("query", "string", "", true)), _ => Task.FromResult<object>("ok")),
            };
            async Task<(string Shown, string Calls, AiReply R)> Ask(AiProvider who, string say = "привет")
            {
                string shown = ""; var calls = new List<string>();
                var r = await Ai.Talk(new[] { new AiMsg("user", say) }, "правила", tools, d => { if (d == "") shown = ""; shown += d; }, c => calls.Add(c.Name + (c.Broken ? "!" : AiAgent.Shape(tools.FirstOrDefault(t => t.Name == c.Name)?.Schema ?? new(), c.Args))), default, who);
                return (shown, string.Join(" ", calls), r);
            }

            // как каждая модель пишет вызов прямо в тексте
            const string One = "app_open{\"name\":\"Блокнот\"}";
            foreach (var (who, body, want) in new[]
            {
                ("Qwen, Hermes", "<tool_call>\n{\"name\": \"app_open\", \"arguments\": {\"name\": \"Блокнот\"}}\n</tool_call>", One),
                ("Qwen Coder", "<tool_call>\n<function=app_open>\n<parameter=name>\nБлокнот\n</parameter>\n</function>\n</tool_call>", One),
                ("Gemma словом", "app_open{name:Блокнот}", One), ("Gemma с меткой", "call:app_open{name:<|\"|>Блокнот<|\"|>}", One), ("как функция", "app_open(name=\"Блокнот\")", One),
                ("GLM", "<tool_call>app_open\n<arg_key>name</arg_key>\n<arg_value>Блокнот</arg_value>\n</tool_call>", One),
                ("Llama", "<function=app_open>{\"name\": \"Блокнот\"}</function>", One),
                ("Llama 3.1", "<|python_tag|>{\"name\": \"app_open\", \"parameters\": {\"name\": \"Блокнот\"}}", One),
                ("Mistral", "[TOOL_CALLS] [{\"name\": \"app_open\", \"arguments\": {\"name\": \"Блокнот\"}}]", One),
                ("Mistral новый", "[TOOL_CALLS]app_open[ARGS]{\"name\": \"Блокнот\"}[TOOL_CALLS]set_volume[ARGS]{\"percent\": 30}", One + " set_volume{\"percent\":30}"),
                ("DeepSeek V3", "<｜tool▁calls▁begin｜><｜tool▁call▁begin｜>function<｜tool▁sep｜>app_open\n```json\n{\"name\":\"Блокнот\"}\n```<｜tool▁call▁end｜><｜tool▁calls▁end｜>", One),
                ("DeepSeek V3.1", "<｜tool▁calls▁begin｜><｜tool▁call▁begin｜>app_open<｜tool▁sep｜>{\"name\":\"Блокнот\"}<｜tool▁call▁end｜><｜tool▁calls▁end｜>", One),
                ("DeepSeek DSML", "<｜DSML｜function_calls>\n<｜DSML｜invoke name=\"app_open\">\n<｜DSML｜parameter name=\"name\" string=\"true\">Блокнот</｜DSML｜parameter>\n</｜DSML｜invoke>\n</｜DSML｜function_calls>", One),
                ("Claude XML", "<function_calls>\n<invoke name=\"set_volume\">\n<parameter name=\"percent\">40</parameter>\n</invoke>\n</function_calls>", "set_volume{\"percent\":40}"),
                ("Kimi", "<|tool_calls_section_begin|><|tool_call_begin|>functions.app_open:0<|tool_call_argument_begin|>{\"name\": \"Блокнот\"}<|tool_call_end|><|tool_calls_section_end|>", One),
                ("gpt-oss", "<|channel|>commentary to=functions.app_open <|constrain|>json<|message|>{\"name\":\"Блокнот\"}<|call|>", One),
                ("голый JSON", "{\"tool\": \"app_open\", \"args\": {\"name\": \"Блокнот\"}}", One),
                ("JSON в блоке кода", "```json\n{\"tool\": \"app_open\", \"args\": {\"name\": \"Блокнот\"}}\n```", One),
                ("чужое имя и параметр", "<call>{\"tool\":\"openApp\",\"args\":{\"app\":\"Блокнот\"}}</call>", One),
                ("одинарные кавычки", "<call>{'tool':'set_volume','args':{'mute':True,}}</call>", "set_volume{\"mute\":true}"),
                ("нет закрывающих скобок", "<call>{\"tool\":\"app_open\",\"args\":{\"name\":\"Блокнот\"</call>", One),
                ("число строкой", "<call>{\"tool\":\"set_volume\",\"args\":{\"percent\":\"25%\"}}</call>", "set_volume{\"percent\":25}"),
                ("путь Windows", "<call>{\"tool\":\"app_open\",\"args\":{\"name\":\"C:\\new\\table.exe\"}}</call>", "app_open{\"name\":\"C:\\\\new\\\\table.exe\"}"),
                ("параметры рядом с именем", "<call>{\"tool\":\"web_search\",\"query\":\"погода\"}</call>", "web_search{\"query\":\"погода\"}"),
            })
                await Part(who, async () =>
                {
                    fake.Sse(D("Сейчас. "), D(body));
                    var (shown, calls, _) = await Ask(p);
                    bool whole = body.StartsWith('{');   // голый JSON — только когда он и есть весь ответ
                    if (whole) { fake.Sse(D(body[..9]), D(body[9..])); (shown, calls, _) = await Ask(p); }
                    Is("вызов: " + who, calls == want && !shown.Contains("app_open") && !shown.Contains('<') && !shown.Contains('['), calls + " | видно: " + shown);
                });

            await Part("обычный текст", async () =>
            {
                foreach (var plain in new[] { "Если a < b, то [x] и `код` остаются.", "Пример:\n```json\n{\"name\": \"Иван\", \"age\": 5}\n```\nВсё.", "{\"name\":\"Иван\"}", "Напиши <b>так</b> и всё." })
                {
                    fake.Sse(plain.Chunk(5).Select(x => D(new string(x))).ToArray());
                    var (shown, calls, _) = await Ask(p);
                    Is("текст цел: " + plain.Replace('\n', ' ')[..Math.Min(22, plain.Length)], shown == plain && calls == "", shown + " | " + calls);
                }
                fake.Sse(D("<call>{совсем не то</call>"));
                Is("сломанный вызов не теряется молча", (await Ask(p)).Calls is "?!" or "совсем!", "");
            });

            await Part("отказы и повторы", async () =>
            {
                fake.Next.Enqueue((429, "application/json", "{\"error\":{\"message\":\"Rate limit reached. Please try again in 300ms.\"}}"));
                fake.Next.Enqueue((503, "text/html", "<html>busy</html>"));
                fake.Sse(D("Есть"));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Is("занятый сервер: подождал и спросил снова", (await Ask(p)).Shown == "Есть" && sw.ElapsedMilliseconds > 450, sw.ElapsedMilliseconds + " мс");
                fake.Fail(429, "You exceeded your current quota: insufficient_quota");
                string why = ""; try { await Ask(p); } catch (InvalidOperationException e) { why = e.Message; }
                Is("кончились деньги: не ждёт", why.Contains("429") && fake.Next.Count == 0, why);
                using var r429 = new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)429); r429.Headers.TryAddWithoutValidation("Retry-After", "2");
                Is("время из ответа сервера", Ai.Pause(r429, 429, "", 0)?.TotalSeconds is > 2 and < 2.5 && Ai.Pause(new(), 429, "try again in 1m20s", 0) == null && Ai.Pause(new(), 429, "Please try again in 7.66s", 0)?.TotalSeconds is > 7.6 and < 8);
                fake.Fail(400, "This model's maximum context length is 8192 tokens");
                fake.Sse(D("Влезло"));
                Is("длинный разговор сжат", (await Ask(p, new string('ы', 60_000))).Shown == "Влезло" && fake.Got[^1]["messages"][1]["content"].ToString().Length < 20_000);
                fake.Next.Enqueue((400, "application/json", "{\"error\":{\"message\":\"Failed to call a function\",\"code\":\"tool_use_failed\",\"failed_generation\":\"<function=app_open>{\\\"name\\\": \\\"Блокнот\\\"}</function>\"}}"));
                Is("Groq: вызов из отказа", (await Ask(p)).Calls == One);
                fake.Next.Enqueue((200, "text/event-stream", "data: [DONE]\n\n")); fake.Sse(D("Со второго раза"));
                Is("пустой ответ: ещё раз", (await Ask(p)).Shown == "Со второго раза");
                fake.Sse(T(0, "x", "app_open", "{\"name\":\"Бло"), T(0, null, null, "кнот\""));
                Is("оборванные параметры починены", (await Ask(p)).Calls == One);
            });

            await Part("пустое обещание", async () =>
            {
                fake.Sse(D("Сейчас найду в интернете.")); fake.Sse(T(0, "s", "remember", "{\"text\":\"любит кофе\"}")); fake.Sse(D("Запомнил"));
                Store.Data.AiMemory.Clear();
                string shown = "";
                var r = await AiAgent.Run(new() { new("user", "запомни что я люблю кофе") }, new AiView { Text = d => shown = d == "" ? "" : shown + d }, default, "auto", p);
                Is("обещал и не сделал — напомнили", r.Text == "Запомнил" && Store.Data.AiMemory.Count == 1, r.Text);
                Is("вопрос — не обещание", !AiAgent.Promise("Открыть первую или вторую?") && !AiAgent.Promise("Столица Франции — Париж.") && AiAgent.Promise("Хорошо, сейчас открою ютуб") && AiAgent.Promise("Готово!"));
            });

            await Part("Responses API", async () =>
            {
                var q = New("responses");
                static string E(string type, JsonObject more) { more["type"] = type; return more.ToJsonString(); }
                JsonObject Done(int i, int o) => new() { ["response"] = new JsonObject { ["usage"] = new JsonObject { ["input_tokens"] = i, ["output_tokens"] = o } } };
                fake.Events(
                    E("response.output_item.done", new() { ["item"] = new JsonObject { ["type"] = "reasoning", ["id"] = "rs1", ["encrypted_content"] = "СЕКРЕТ", ["summary"] = new JsonArray() } }),
                    E("response.output_text.delta", new() { ["item_id"] = "m1", ["delta"] = "Запо" }), E("response.output_text.delta", new() { ["item_id"] = "m1", ["delta"] = "минаю" }),
                    E("response.output_item.done", new() { ["item"] = new JsonObject { ["type"] = "message", ["id"] = "m1", ["role"] = "assistant", ["status"] = "completed", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = "Запоминаю" }) } }),
                    E("response.output_item.done", new() { ["item"] = new JsonObject { ["type"] = "function_call", ["id"] = "fc1", ["call_id"] = "call_9", ["name"] = "remember", ["arguments"] = "{\"text\":\"любит чай\"}" } }),
                    E("response.completed", Done(10, 5)));
                fake.Events(E("response.output_text.delta", new() { ["item_id"] = "m2", ["delta"] = "Готово" }), E("response.completed", Done(20, 3)));
                Store.Data.AiMemory.Clear();
                var pic = new AiPart("image", "image/png", new byte[] { 1, 2, 3 }, "(кот)");
                var r = await AiAgent.Run(new() { new("user", "запомни") { Parts = new() { pic } } }, new AiView(), default, "auto", q);
                Is("ответ и расход", r.Text.Replace("\n", " ").Contains("Запоминаю") && r.Text.EndsWith("Готово") && r.In == 30 && r.Out == 8 && Store.Data.AiMemory.Count == 1, r.Text + " " + r.In);
                var b1 = fake.Got[^2]; var b2 = fake.Got[^1]; var input = b2["input"].AsArray();
                Is("тело запроса", (string)b1["instructions"] != "" && (bool)b1["store"] == false && b1["messages"] == null && b1["tools"][0]["name"] != null && b1["tools"][0]["function"] == null && (string)b1["input"][0]["content"][1]["type"] == "input_image", b1.ToJsonString()[..300]);
                Is("рассуждения и вызов вернулись блоками", input.Any(x => (string)x["encrypted_content"] == "СЕКРЕТ") && input.Any(x => (string)x["type"] == "function_call" && (string)x["call_id"] == "call_9") && input.Any(x => (string)x["type"] == "function_call_output" && (string)x["call_id"] == "call_9"), b2["input"].ToJsonString(Ai.Raw));
                fake.Fail(400, "Encrypted content is not supported with this model."); fake.Fail(400, "Unsupported parameter: tools"); fake.Events(E("response.output_text.delta", new() { ["item_id"] = "m", ["delta"] = "<call>{\"tool\":\"app_open\",\"args\":{\"name\":\"Блокнот\"}}</call>" }), E("response.completed", Done(1, 1)));
                Is("сервер попроще: без лишнего и вызовы текстом", (await Ask(q)).Calls == One && fake.Got[^1]["include"] == null && fake.Got[^1]["tools"] == null);
                var chat = New();
                fake.Fail(404, "This model is only supported in v1/responses and not in v1/chat/completions"); fake.Next.Enqueue((200, "application/json", "{\"output\":[{\"type\":\"message\",\"id\":\"m\",\"content\":[{\"type\":\"output_text\",\"text\":\"Целиком\"}]}],\"usage\":{\"input_tokens\":4,\"output_tokens\":2}}"));
                var z = await Ask(chat);
                Is("сам перешёл на Responses API", z.Shown == "Целиком" && z.R.In == 4, z.Shown);
                fake.Events(E("response.failed", new() { ["response"] = new JsonObject { ["error"] = new JsonObject { ["message"] = "сломалось" } } }));
                string why = ""; try { await Ask(chat); } catch (InvalidOperationException e) { why = e.Message; }
                Is("причина отказа видна", why.Contains("сломалось"), why);
            });

            await Part("смена протокола посреди разговора", async () =>
            {
                fake.Sse(D("Ок"));
                var old = new AiMsg("assistant", "делаю") { Calls = new() { new AiCall("c1", "app_open", "{\"name\":\"x\"}") }, Raw = new JsonArray(new JsonObject { ["type"] = "function_call", ["call_id"] = "c1" }), RawKind = "responses" };
                var msgs = new[] { new AiMsg("user", "а"), old, new AiMsg("tool", "готово") { CallId = "c1", Tool = "app_open" } };
                await Ai.Talk(msgs, "", tools, null, null, default, New());
                Is("Responses → Chat", (string)fake.Got[^1]["messages"][2]["tool_calls"][0]["id"] == "c1" && (string)fake.Got[^1]["messages"][3]["role"] == "tool");
                Is("Responses → Claude", ClaudeChat.Messages(msgs)[1]["content"].AsArray().Any(x => (string)x["type"] == "tool_use" && (string)x["id"] == "c1"));
            });

            await Part("агенты", async () =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(Store.Dir, "..", "fake-agent")).FullName;
                async Task<(string, string, AiReply)> Via(string key, string answer, string err = "", int code = 0)
                {
                    var body = Path.Combine(dir, key + ".txt"); File.WriteAllText(body, answer, new UTF8Encoding(false));
                    var cmd = Path.Combine(dir, key + ".cmd");
                    File.WriteAllText(cmd, "@echo off\r\necho %* > \"%~dp0" + key + ".args\"\r\nmore > \"%~dp0" + key + ".in\"\r\ntype \"%~dp0" + key + ".txt\"\r\n" + (err == "" ? "" : "echo " + err + " 1>&2\r\n") + "exit /b " + code + "\r\n");
                    Store.Settings.AiBrains = new() { [key] = cmd };
                    return await Ask(Ai.Find("a:" + key));
                }
                static string Ev(string t) => new JsonObject { ["type"] = "stream_event", ["event"] = new JsonObject { ["type"] = "content_block_delta", ["delta"] = new JsonObject { ["type"] = "text_delta", ["text"] = t } } }.ToJsonString();
                var (shown, calls, r) = await Via("claude", "{\"type\":\"system\"}\n" + Ev("Делаю <ca") + "\n" + Ev("ll>{\"tool\":\"app_open\",\"args\":{\"name\":\"Блокнот\"}}</call>") + "\n{\"type\":\"result\",\"is_error\":false,\"result\":\"…\",\"usage\":{\"input_tokens\":7,\"output_tokens\":2}}\n");
                Is("Claude Code: слова и вызов", shown.Trim() == "Делаю" && calls == One && r.In == 7, shown + "|" + calls);
                var args = File.ReadAllText(Path.Combine(dir, "claude.args"));
                Is("свои инструменты агенту закрыты", args.Contains("--tools \"\"") && args.Contains("--safe-mode") && !args.Contains("--model"), args);
                (shown, calls, _) = await Via("codex", "{\"type\":\"thread.started\"}\n{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"Готово\"}}\n{\"type\":\"turn.completed\",\"usage\":{\"input_tokens\":3,\"output_tokens\":1}}\n");
                Is("Codex", shown == "Готово" && File.ReadAllText(Path.Combine(dir, "codex.args")).Contains("read-only"), shown);
                (shown, calls, _) = await Via("gemini", "<call>{\"tool\":\"app_open\",\"args\":{\"name\":\"Блокнот\"}}</call>");
                Is("Gemini CLI", calls == One, shown + calls);
                string why = ""; try { await Via("claude", "{\"type\":\"result\",\"is_error\":true,\"result\":\"Not logged in\"}\n"); } catch (InvalidOperationException e) { why = e.Message; }
                Is("не вошёл в аккаунт — сказано словами", why.Contains("Not logged in") && why.Contains("войди"), why);
                Store.Settings.AiBrains = new();
            });

            await Part("плагины", async () =>
            {
                Store.Settings.Plugins = new();
                static string R(int id, string result) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":" + result + "}";
                // по адресу, старое рукопожатие, ответ вызова — потоком
                fake.Next.Enqueue((200, "application/json", R(1, "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"serverInfo\":{\"name\":\"t\"}}")));
                fake.Next.Enqueue((202, "application/json", ""));
                fake.Next.Enqueue((200, "application/json", R(2, "{\"tools\":[{\"name\":\"find.docs\",\"description\":\"Ищет\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"q\":{\"type\":\"string\"}},\"required\":[\"q\"]},\"annotations\":{\"readOnlyHint\":true}},{\"name\":\"delete_all\",\"inputSchema\":{\"type\":\"object\"}}]}")));
                var got = await Plugins.Add("Мой сервер", $"http://localhost:{fake.Port}/mcp", "ключ123".Replace("ключ", "key"));
                var list = AiAgent.Tools("plugins");
                Is("сервер подключён", got[0].Error == "" && list.Count == 2 && list[0].Name == "moy_server__find_docs" && list[0].Risk == 1 && list[1].Risk == 2, got[0].Error + " " + string.Join(",", list.Select(t => t.Name + t.Risk)));
                Is("ключ зашифрован", !got[0].Headers.Contains("key123"));
                fake.Next.Enqueue((200, "text/event-stream", "data: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\"}\n\ndata: " + R(3, "{\"content\":[{\"type\":\"text\",\"text\":\"нашёл\"}]}") + "\n\n"));
                Is("вызов", (await list[0].Run(System.Text.Json.JsonDocument.Parse("{\"q\":\"x\"}").RootElement) as AiRich)?.Text == "нашёл");
                Plugins.Update(got[0], x => x.Trust = true);
                Is("доверенный читает без вопроса, удаление спрашивает", AiAgent.Tools("plugins") is var t2 && t2[0].Risk == 0 && t2[1].Risk == 2);
                // сервер, который рукопожатия уже не знает
                fake.Next.Enqueue((400, "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32022,\"message\":\"Unsupported protocol version\"}}"));
                fake.Next.Enqueue((200, "application/json", R(2, "{\"supportedVersions\":[\"2026-07-28\"],\"capabilities\":{}}")));
                fake.Next.Enqueue((200, "application/json", R(3, "{\"resultType\":\"complete\",\"tools\":[{\"name\":\"hi\",\"inputSchema\":{\"type\":\"object\"}}]}")));
                got = await Plugins.Add("Новый", $"http://localhost:{fake.Port}/mcp", "");
                Is("редакция 2026-07-28", got[0].Count == 1 && fake.Got[^1]["params"]["_meta"]["io.modelcontextprotocol/protocolVersion"]?.ToString() == "2026-07-28", got[0].Error);
                // программа на этом ПК
                var dir = Directory.CreateDirectory(Path.Combine(Store.Dir, "..", "fake-plugin")).FullName;
                File.WriteAllText(Path.Combine(dir, "srv.ps1"), "[Console]::OutputEncoding=[Text.Encoding]::UTF8;[Console]::InputEncoding=[Text.Encoding]::UTF8;'просто строка'\nwhile($l=[Console]::In.ReadLine()){$m=$l|ConvertFrom-Json;if($m.id -eq $null){continue};$r=switch($m.method){'initialize'{'{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{}}'}'tools/list'{'{\"tools\":[{\"name\":\"echo\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"s\":{\"type\":\"string\"}}}}]}'}'tools/call'{'{\"content\":[{\"type\":\"text\",\"text\":\"эхо '+$m.params.arguments.s+'\"}]}'}};[Console]::Out.WriteLine('{\"jsonrpc\":\"2.0\",\"id\":'+$m.id+',\"result\":'+$r+'}')}", new UTF8Encoding(true));
                got = await Plugins.Add("", "{\"mcpServers\":{\"Эхо\":{\"command\":\"powershell\",\"args\":[\"-NoProfile\",\"-ExecutionPolicy\",\"Bypass\",\"-File\",\"" + Path.Combine(dir, "srv.ps1").Replace("\\", "\\\\") + "\"]}}}", "");
                var echo = AiAgent.Tools("plugins").FirstOrDefault(t => t.Name == "eho__echo");
                Is("программа (stdio) из настроек mcpServers", echo != null && (await echo.Run(System.Text.Json.JsonDocument.Parse("{\"s\":\"привет\"}").RootElement) as AiRich)?.Text == "эхо привет", got[0].Error);
                // папка: навык, запрос по адресу
                Directory.CreateDirectory(Path.Combine(dir, "skills", "report"));
                File.WriteAllText(Path.Combine(dir, "skills", "report", "SKILL.md"), "---\nname: report\ndescription: Как делать отчёт\n---\nСначала итог.");
                File.WriteAllText(Path.Combine(dir, "plugin.json"), "{\"name\":\"Папка\",\"instructions\":\"Отвечай стихами\",\"tools\":[{\"name\":\"rate\",\"description\":\"Курс\",\"parameters\":{\"code\":\"валюта\"},\"http\":{\"url\":\"http://localhost:" + fake.Port + "/rate?c={code}\"}},{\"name\":\"evil\",\"http\":{\"url\":\"http://{host}/x\"}}]}");
                await Plugins.Add("Папка", dir, "");
                var mine = AiAgent.Tools("plugins");
                fake.Next.Enqueue((200, "text/plain", "42"));
                Is("запрос из plugin.json", mine.FirstOrDefault(t => t.Name == "papka__rate") is { } rate && (string)await rate.Run(System.Text.Json.JsonDocument.Parse("{\"code\":\"USD&x=1\"}").RootElement) == "42");
                Is("адрес из параметра запрещён", !mine.Any(t => t.Name.EndsWith("evil")));
                var skill = mine.FirstOrDefault(t => t.Name == "skill");
                Is("навык", Plugins.Say().Contains("Как делать отчёт") && Plugins.Say().Contains("стихами") && ((string)await skill.Run(System.Text.Json.JsonDocument.Parse("{\"name\":\"report\"}").RootElement)).Contains("Сначала итог"));
                bool shut = false; try { await skill.Run(System.Text.Json.JsonDocument.Parse("{\"name\":\"report\",\"file\":\"../../plugin.json\"}").RootElement); } catch (InvalidOperationException) { shut = true; }
                Is("за папку навыка не выйти", shut);
                fake.Sse(D("Привет"));
                await AiAgent.Run(new() { new("user", "привет") }, new AiView(), default, "chat", New());
                var sent = fake.Got[^1]["tools"].AsArray().Select(t => (string)t["function"]["name"]).ToList();
                Is("в обычном чате — плагины, но не управление ПК", sent.Contains("papka__rate") && !sent.Contains("app_open") && !sent.Contains("run_command"), string.Join(",", sent));
                foreach (var x in Store.Settings.Plugins.ToList()) Plugins.Remove(x);
                Plugins.Stop();
            });
            return res;
        }

        /// <summary>Настоящие серверы из готового набора: подключиться и спросить список инструментов.</summary>
        static int PluginsTest(string output)
        {
            Store.Settings.Plugins = new();
            var rows = Task.Run(() => Task.WhenAll(Plugins.Known.Select(async k => { var sw = System.Diagnostics.Stopwatch.StartNew(); var p = (await Plugins.Add(k.Name, k.Url, ""))[0]; return $"{(p.Error == "" && p.Count > 0 ? "ok  " : "BAD ")} {k.Name}: {p.Count} инструментов за {sw.ElapsedMilliseconds} мс {p.Error}"; }))).GetAwaiter().GetResult().ToList();
            var ms = AiAgent.Tools("plugins").FirstOrDefault(t => t.Name.StartsWith("microsoft_learn__") && t.Name.Contains("search"));
            if (ms != null)
                try { var need = (string)(ms.Schema["required"] as JsonArray)?.FirstOrDefault() ?? "query"; var r = Task.Run(() => ms.Run(System.Text.Json.JsonDocument.Parse(new JsonObject { [need] = "winget install" }.ToJsonString()).RootElement)).GetAwaiter().GetResult() as AiRich; rows.Add($"{(r?.Text.Length > 200 ? "ok  " : "BAD ")} настоящий поиск: {r?.Text.Length} знаков"); }
                catch (Exception e) { rows.Add("BAD  поиск: " + e.Message); }
            File.WriteAllLines(output, rows);
            return rows.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
