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
        /// <summary>Как разные службы и модели записывают один и тот же ответ. Имя, вид API, как собрать ответ: слова и вызовы → события сервера.</summary>
        static IEnumerable<(string Name, string Kind, Action<FakeAi, string, (string Name, string Args)[]> Send)> Dialects()
        {
            int n = 0;
            static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json);
            static string Delta(JsonObject d) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = d }) }.ToJsonString();
            static Action<FakeAi, string, (string Name, string Args)[]> Words(Func<(string Name, string Args), string> how) => (f, say, calls) => f.Sse(Delta(new() { ["content"] = say + string.Concat(calls.Select(how)) }));
            yield return ("Chat: вызов целиком", "openai", (f, say, calls) => f.Sse(Delta(new() { ["content"] = say, ["tool_calls"] = new JsonArray(calls.Select((c, i) => (JsonNode)new JsonObject { ["index"] = i, ["id"] = "c" + ++n, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args } }).ToArray()) })));
            yield return ("Chat: вызов по буквам", "openai", (f, say, calls) =>
            {
                var all = new List<string>(); if (say != "") all.AddRange(say.Select(x => Delta(new() { ["content"] = x.ToString() })));
                for (int i = 0; i < calls.Length; i++)
                {
                    all.Add(Delta(new() { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["id"] = "c" + ++n, ["function"] = new JsonObject { ["name"] = calls[i].Name, ["arguments"] = "" } }) }));
                    foreach (var part in calls[i].Args.Chunk(5)) all.Add(Delta(new() { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["function"] = new JsonObject { ["arguments"] = new string(part) } }) }));
                }
                f.Sse(all.ToArray());
            });
            yield return ("Chat: без потока", "openai", (f, say, calls) =>
            {
                var m = new JsonObject { ["role"] = "assistant", ["content"] = say }; if (calls.Length > 0) m["tool_calls"] = new JsonArray(calls.Select(c => (JsonNode)new JsonObject { ["id"] = "c" + ++n, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args } }).ToArray());
                f.Next.Enqueue((200, "application/json", new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = m }) }.ToJsonString()));
            });
            yield return ("Chat: с рассуждениями", "openai", (f, say, calls) => f.Sse(Delta(new() { ["reasoning_content"] = "Нужно нажать… или нет?" }), Delta(new() { ["content"] = say, ["tool_calls"] = new JsonArray(calls.Select((c, i) => (JsonNode)new JsonObject { ["index"] = i, ["id"] = "c" + ++n, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args } }).ToArray()) })));
            yield return ("Responses API", "responses", (f, say, calls) =>
            {
                var all = new List<string>(); if (say != "") all.Add(new JsonObject { ["type"] = "response.output_text.delta", ["item_id"] = "m1", ["delta"] = say }.ToJsonString());
                foreach (var c in calls) all.Add(new JsonObject { ["type"] = "response.output_item.done", ["item"] = new JsonObject { ["type"] = "function_call", ["id"] = "fc" + ++n, ["call_id"] = "c" + n, ["name"] = c.Name, ["arguments"] = c.Args } }.ToJsonString());
                all.Add("{\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":9,\"output_tokens\":3}}}"); f.Events(all.ToArray());
            });
            yield return ("Claude API", "anthropic", (f, say, calls) =>
            {
                var all = new List<string> { "{\"type\":\"message_start\",\"message\":{\"id\":\"m\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-opus-5-6\",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":9,\"output_tokens\":1}}}" }; int at = 0;
                if (say != "") { all.Add(O("{\"type\":\"content_block_start\",\"index\":" + at + ",\"content_block\":{\"type\":\"text\",\"text\":\"\"}}").ToJsonString()); all.Add(new JsonObject { ["type"] = "content_block_delta", ["index"] = at, ["delta"] = new JsonObject { ["type"] = "text_delta", ["text"] = say } }.ToJsonString()); all.Add("{\"type\":\"content_block_stop\",\"index\":" + at++ + "}"); }
                foreach (var c in calls)
                {
                    all.Add(new JsonObject { ["type"] = "content_block_start", ["index"] = at, ["content_block"] = new JsonObject { ["type"] = "tool_use", ["id"] = "toolu_" + ++n, ["name"] = c.Name, ["input"] = new JsonObject() } }.ToJsonString());
                    foreach (var part in c.Args.Chunk(9)) all.Add(new JsonObject { ["type"] = "content_block_delta", ["index"] = at, ["delta"] = new JsonObject { ["type"] = "input_json_delta", ["partial_json"] = new string(part) } }.ToJsonString());
                    all.Add("{\"type\":\"content_block_stop\",\"index\":" + at++ + "}");
                }
                all.Add("{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"" + (calls.Length > 0 ? "tool_use" : "end_turn") + "\",\"stop_sequence\":null},\"usage\":{\"output_tokens\":7}}"); all.Add("{\"type\":\"message_stop\"}"); f.Events(all.ToArray());
            });
            yield return ("словами: Qwen, Hermes", "openai", Words(c => $"\n<tool_call>\n{{\"name\": \"{c.Name}\", \"arguments\": {c.Args}}}\n</tool_call>"));
            yield return ("словами: DeepSeek DSML", "openai", Words(c => $"<｜DSML｜function_calls><｜DSML｜invoke name=\"{c.Name}\">" + string.Concat(O(c.Args).Select(x => $"<｜DSML｜parameter name=\"{x.Key}\" string=\"{(x.Value.GetValueKind() == System.Text.Json.JsonValueKind.String ? "true" : "false")}\">{x.Value}</｜DSML｜parameter>")) + "</｜DSML｜invoke></｜DSML｜function_calls>"));
            yield return ("словами: GLM", "openai", Words(c => $"<tool_call>{c.Name}\n" + string.Concat(O(c.Args).Select(x => $"<arg_key>{x.Key}</arg_key>\n<arg_value>{x.Value}</arg_value>\n")) + "</tool_call>"));
            yield return ("словами: Mistral", "openai", (f, say, calls) => f.Sse(Delta(new() { ["content"] = say + (calls.Length == 0 ? "" : "[TOOL_CALLS][" + string.Join(",", calls.Select(c => $"{{\"name\":\"{c.Name}\",\"arguments\":{c.Args}}}")) + "]") })));
        }

        /// <summary>Одни и те же дела через каждый вид API: нажать, напечатать, записать найденное, доделать забытое, честно ответить.</summary>
        static int MatrixTest(string output)
        {
            var res = new List<string>(); void Is(string n, bool ok, object got = null) => res.Add((ok ? "ok   " : "BAD  ") + n + (got == null || ok ? "" : "  ← " + got));
            try
            {
                Pump(async () =>
                {
                    using var ai = new FakeAi(); var S = Store.Settings; S.AiFallback = "none"; S.AiLore = false; S.AiReadAloud = false; AiAgent.NoQuick = true; var view = CrowdView(); int made = 0;
                    foreach (var (name, kind, send) in Dialects())
                    {
                        var c = Ai.AddCustom(new AiCustomProvider { Name = "М" + ++made, BaseUrl = $"http://localhost:{ai.Port}/v1", Model = "big-120b-" + made, Kind = kind, NeedsKey = false }); S.AiProvider = "c:" + c.Id;
                        var none = Array.Empty<(string, string)>(); int Id(string b, string who) => view.Items.First(i => i.Name == b && Sight.Place(view, i).Contains(who)).Id;
                        async Task Do(string what, string ask, Sight.View on, Func<List<string>, string, bool> good, params (string Say, (string, string)[] Calls)[] replies)
                        {
                            lock (ai.Got) { ai.Got.Clear(); ai.Next.Clear(); } foreach (var (say, calls) in replies) send(ai, say, calls);
                            var did = new List<string>(); AiAgent.Dry.Value = (t, a) => { lock (did) did.Add(t + a); return Pretend(t, a, ask); }; string text;
                            try { using var ct = new CancellationTokenSource(20_000); text = await Slipstream.TestAsk(ask, ct.Token, on); } catch (Exception e) { text = "ошибка: " + e.Message; }
                            Is(name + " — " + what, !text.StartsWith("ошибка") && !text.Contains("tool") && !text.Contains("DSML") && good(did, text), string.Join("; ", did) + " | " + text);
                        }
                        await Do("нажать в верной строке", "удали Мороз Лев", view, (d, t) => d.Count == 1 && d[0].Contains(Id("Удалить", "Мороз Лев").ToString()), ("", new[] { ("screen_click", $"{{\"id\":{Id("Удалить", "Морозова")}}}") }), ("Удалено.", none));
                        await Do("напечатать и сохранить", "напиши «Итого, за год» и сохрани", view, (d, t) => d.Count == 2 && d[0].Contains("Итого, за год") && d[1].Contains("ctrl+s"), ("", new[] { ("screen_type", "{\"text\":\"Итого, за год\"}") }), ("Готово.", none), ("", new[] { ("screen_keys", "{\"keys\":\"ctrl+s\"}") }), ("Сохранено.", none));
                        await Do("найти и записать", "найди дешёвый билет до львова и запиши в заметки", null, (d, t) => d.Count == 2 && d[1].Contains("390"), ("", new[] { ("web_search", "{\"query\":\"билет львов\"}"), ("note_add", "{\"text\":\"билет\"}") }), ("", new[] { ("note_add", "{\"text\":\"Поезд 091К — 390 грн\"}") }), ("Записано.", none));
                        await Do("три дела", "сделай звук 30, включи музыку и напомни через полтора часа размяться", null, (d, t) => d.Count == 3 && d[2].Contains("90"), ("", new[] { ("set_volume", "{\"percent\":30}"), ("media_control", "{\"action\":\"play\"}") }), ("Готово.", none), ("", new[] { ("reminder_add", "{\"text\":\"размяться\",\"minutes\":60}") }), ("Всё.", none));
                        await Do("просто ответить", "какая столица австралии", null, (d, t) => d.Count == 0 && t == "Канберра." && ai.Got.Count == 1, ("Канберра.", none));
                        await Do("двое подходят — спросить", "удали петренко", view, (d, t) => d.Count == 0 && t.Contains("Олег") && t.Contains("Ольга"), ("", new[] { ("screen_click", $"{{\"id\":{Id("Удалить", "Петренко Олег")}}}") }), ("Удалено.", none));
                    }
                    AiAgent.NoQuick = false; AiAgent.Dry.Value = null; return 0;
                });
            }
            catch (Exception e) { res.Add("BAD  " + (e.InnerException ?? e)); }
            File.WriteAllLines(output, res); return res.Any(x => x.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
