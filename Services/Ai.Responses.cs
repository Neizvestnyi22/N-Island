using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    public static partial class Ai
    {
        /// <summary>
        /// Сообщения в формате Responses API (OpenAI, Azure, xAI, LM Studio, vLLM, OpenRouter). Свои прошлые ответы возвращаем блоками, как пришли:
        /// в них зашифрованные рассуждения, без которых модель теряет нить между вызовами. На сервере ничего не храним (store: false).
        /// </summary>
        static JsonArray Input(IReadOnlyList<AiMsg> msgs, bool native, bool images, bool think)
        {
            var res = new JsonArray();
            void Text(string role, string text) { if (!string.IsNullOrWhiteSpace(text)) res.Add(new JsonObject { ["role"] = role, ["content"] = text }); }
            void Parts(string text, List<AiPart> parts)
            {
                var arr = new JsonArray();
                foreach (var x in parts ?? new())
                    if (x.Kind == "image" && x.Data != null && images) arr.Add(new JsonObject { ["type"] = "input_image", ["image_url"] = "data:" + x.Mime + ";base64," + Convert.ToBase64String(x.Data) });
                    else if (!string.IsNullOrEmpty(x.Note)) text += "\n\n" + x.Note;
                if (arr.Count == 0) { Text("user", text); return; }
                arr.Insert(0, new JsonObject { ["type"] = "input_text", ["text"] = text.Trim() == "" ? "…" : text });
                res.Add(new JsonObject { ["role"] = "user", ["content"] = arr });
            }
            var shots = new List<AiPart>();
            void Flush() { if (shots.Count == 0) return; Parts("Вложения к результатам инструментов:", shots); shots = new(); }
            foreach (var m in msgs)
            {
                if (m.Role != "tool") Flush();
                if (m.Role == "tool")
                {
                    if (native) res.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = m.CallId, ["output"] = m.Text == "" ? "(пусто)" : m.Text });
                    else Text("user", $"<result tool=\"{m.Tool}\"{(m.Failed ? " error=\"true\"" : "")}>\n{m.Text}\n</result>");
                    if (m.Parts != null) shots.AddRange(m.Parts);
                }
                else if (m.Raw != null && m.RawKind == "responses" && native)
                {
                    foreach (var x in m.Raw) if (think || (string)x["type"] != "reasoning") res.Add(x.DeepClone());
                }
                else if (m.Role == "assistant")
                {
                    if (native || !(m.Calls?.Count > 0))
                    {
                        Text("assistant", m.Text);
                        foreach (var c in m.Calls ?? new()) res.Add(new JsonObject { ["type"] = "function_call", ["call_id"] = c.Id, ["name"] = c.Name, ["arguments"] = c.Args });
                    }
                    else Text("assistant", Written(m));
                }
                else Parts(m.Text, m.Parts);
            }
            Flush();
            return res;
        }

        static async Task<AiReply> ResponsesTurn(AiProvider p, string model, IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct)
        {
            bool want = tools?.Count > 0, native = want && Can(p, model, "tools"), images = Can(p, model, "image"), think = Can(p, model, "think");
            var body = new JsonObject { ["model"] = model, ["stream"] = S.AiStream || want, ["store"] = false };
            if (S.AiTemperature >= 0) body["temperature"] = S.AiTemperature / 100.0;
            if (S.AiMaxTokens > 0) body["max_output_tokens"] = Math.Max(16, S.AiMaxTokens);
            if (S.AiEffort is "low" or "medium" or "high" && Thinks(model)) body["reasoning"] = new JsonObject { ["effort"] = S.AiEffort };
            HttpResponseMessage res = null;
            string fix = null;
            int waits = 0, squeeze = 0;
            for (int attempt = 0; attempt < 9 && res == null; attempt++)
            {
                body["instructions"] = system + (want && !native ? TextTools(tools) : "");
                body["input"] = Input(Squeeze(msgs, squeeze), native, images, think);
                if (think) body["include"] = new JsonArray("reasoning.encrypted_content"); else body.Remove("include");
                if (native) body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject { ["type"] = "function", ["name"] = t.Name, ["description"] = Short(t.Desc, squeeze > 0 || Room(p, model) > 0), ["parameters"] = t.Schema.DeepClone(), ["strict"] = false }).ToArray());
                else body.Remove("tools");
                using var req = Request(p, HttpMethod.Post, At(Url(p), "/responses"), body.ToJsonString(Raw));
                var got = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                Note(p, model, got);
                if (got.IsSuccessStatusCode) { res = got; break; }
                using var bad = got;
                var err = await got.Content.ReadAsStringAsync(ct);
                int code = (int)got.StatusCode;
                var low = err.ToLowerInvariant();
                if (Pause(got, code, err, waits) is { } wait) { waits++; attempt--; await Task.Delay(wait, ct); continue; }
                Tired(p, model, code, err, got);
                Learn(p, err);
                bool refused = code is 400 or 404 or 415 or 422 or 500 or 501;
                if (TooLong(code, low) && squeeze < 3) { squeeze++; continue; }
                if (refused && think && Regex.IsMatch(low, "encrypted|include|reasoning")) { think = false; Cant[Feature(p, model, "think")] = true; continue; }
                if (refused && low.Contains("reasoning") && body.Remove("reasoning")) continue;
                if (refused && low.Contains("temperature") && body.Remove("temperature")) continue;
                if (refused && low.Contains("max_output_tokens") && body.Remove("max_output_tokens")) continue;
                if (refused && images && msgs.Any(m => m.Parts?.Any(x => x.Kind == "image" && x.Data != null) == true) && Regex.IsMatch(low, "image|vision|modalit|content")) { images = Seeing = false; Cant[Feature(p, model, "image")] = true; Sight(p, model, false); (msgs, tools) = await Blind(msgs, tools, ct); continue; }
                if (refused && native && Regex.IsMatch(low, "tool|function")) { native = false; Cant[Feature(p, model, "tools")] = true; continue; }
                if (refused && low.Contains("stream") && (bool)body["stream"]) { body["stream"] = false; continue; }
                if (S.AiAutoModel && ModelMissing(code, low) && fix == null && await PickModel(p, model) is { } better) { body["model"] = fix = model = better; continue; }
                throw new InvalidOperationException(Explain(p, code, err));
            }
            if (res == null) throw new InvalidOperationException($"«{p.Name}» не принял запрос");
            if (fix != null) Remember(p, fix);

            using var hold = res;
            var reply = new AiReply { Model = model, Raw = new JsonArray(), RawKind = "responses" };
            var names = want ? tools.Select(t => t.Name).ToHashSet() : new HashSet<string>();
            var text = new TextCalls(names, onText, c => { reply.Calls.Add(c); onCall?.Invoke(c); });
            var spoken = new HashSet<string>();   // блоки, текст которых уже пришёл по кусочкам
            void Item(JsonObject it)
            {
                var type = (string)it["type"];
                if (type is not ("reasoning" or "message" or "function_call")) return;   // поиск и прочее серверное: возвращать не нужно
                var keep = (JsonObject)it.DeepClone();
                keep.Remove("status");
                reply.Raw.Add(keep);
                if (type == "message" && !spoken.Contains((string)it["id"] ?? "")) foreach (var c in it["content"] as JsonArray ?? new()) text.Add(Say(c["text"]) ?? Say(c["refusal"]) ?? "");
                if (type == "function_call")
                {
                    var call = Native((string)it["call_id"] ?? (string)it["id"], (string)it["name"], Say(it["arguments"]) ?? "", null, names);
                    keep["arguments"] = call.Args; keep["name"] = call.Name; keep["call_id"] = call.Id;
                    reply.Calls.Add(call);
                    onCall?.Invoke(call);
                }
            }
            static string Say(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            void End(JsonObject r)
            {
                if (r?["usage"] is JsonObject u) Usage(u, reply);
                if (r?["error"] is JsonObject e) throw new InvalidOperationException($"«{p.Name}»: " + ((string)e["message"] ?? e.ToJsonString()));
            }
            if (!(res.Content.Headers.ContentType?.MediaType ?? "").Contains("event-stream"))
            {
                var raw = await res.Content.ReadAsStringAsync(ct);
                if (Parsed(raw) is not { } root || root["output"] is not JsonArray output) { reply.Raw = null; text.Add(Whole(raw, p.Name)); }
                else { End(root); foreach (var it in output.OfType<JsonObject>()) Item(it); }
            }
            else
            {
                using var from = await res.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(from);
                string line;
                while ((line = await reader.ReadLineAsync(ct)) != null)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var data = line[5..].Trim();
                    if (data == "[DONE]") break;
                    if (Parsed(data) is not { } e) continue;
                    switch ((string)e["type"])
                    {
                        case "response.output_text.delta" or "response.refusal.delta": spoken.Add((string)e["item_id"] ?? ""); text.Add(Say(e["delta"]) ?? ""); break;
                        case "response.reasoning_summary_text.delta" or "response.reasoning_text.delta": reply.Think += Say(e["delta"]); break;
                        case "response.output_item.done" when e["item"] is JsonObject it: Item(it); break;
                        case "response.completed" or "response.incomplete" or "response.failed": End(e["response"] as JsonObject); break;
                        case "error": throw new InvalidOperationException($"«{p.Name}»: " + ((string)e["message"] ?? Short(data)));
                    }
                }
            }
            reply.Text = StripThink(text.End());
            if (reply.Calls.Any(c => !reply.Raw.Any(x => (string)x["call_id"] == c.Id))) reply.Raw = null;   // вызов был написан текстом: блоками его не вернуть
            if (reply.Raw?.Count == 0) reply.Raw = null;
            if (reply.Text == "" && reply.Calls.Count == 0) { if (reply.Think == "") throw new InvalidOperationException(Empty(p.Name)); reply.Text = reply.Think; onText?.Invoke(reply.Think); }
            return reply;
        }

        static JsonObject Parsed(string s) { try { return JsonNode.Parse(s) as JsonObject; } catch (JsonException) { return null; } }
    }
}
