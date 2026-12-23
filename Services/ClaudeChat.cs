using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace NIsland.Services
{
    /// <summary>
    /// Claude через официальный SDK Anthropic. Вынесено в отдельный класс: сборка SDK
    /// загружается в память только когда пользователь выбрал Claude.
    /// </summary>
    static class ClaudeChat
    {
        static AnthropicClient _client;
        static string _clientKey, _clientUrl, _clientExtra;

        static AnthropicClient Client(string apiKey, string baseUrl, IReadOnlyList<(string Name, string Value)> extra)
        {
            Ai.NoPlainKey(baseUrl, apiKey);
            var sig = string.Join("\n", extra.Select(h => h.Name + ":" + h.Value));
            if (_client == null || _clientKey != apiKey || _clientUrl != baseUrl || _clientExtra != sig)
            {
                // заголовки своего прокси: раньше они уходили только по протоколу OpenAI
                var http = new System.Net.Http.HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
                foreach (var (name, value) in extra) http.DefaultRequestHeaders.TryAddWithoutValidation(name, value);
                _client = string.IsNullOrWhiteSpace(baseUrl)
                    ? new AnthropicClient { ApiKey = apiKey, HttpClient = http }
                    : new AnthropicClient { ApiKey = apiKey, BaseUrl = baseUrl, HttpClient = http };
                _clientExtra = sig;
                _clientKey = apiKey;
                _clientUrl = baseUrl;
            }
            return _client;
        }

        // Сообщения собираем обычным JSON из документации Messages API: SDK разбирает его в свои типы и сам занимается отправкой, повторами и ключами
        static JsonArray Content(AiMsg m)
        {
            var arr = new JsonArray();
            var text = m.Text;
            foreach (var x in m.Parts ?? new())
                if (x.Kind == "image" && x.Data != null)
                    arr.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = x.Mime, ["data"] = Convert.ToBase64String(x.Data) } });
                else if (!string.IsNullOrEmpty(x.Note)) text += "\n\n" + x.Note;   // звук Claude получает словами: расшифровка и описание
            if (!string.IsNullOrWhiteSpace(text)) arr.Add(new JsonObject { ["type"] = "text", ["text"] = text });
            return arr;
        }

        internal static JsonArray Messages(IReadOnlyList<AiMsg> msgs)
        {
            var res = new JsonArray();
            void Add(string role, JsonArray content)
            {
                if (content.Count == 0) return;
                if (res.Count > 0 && (string)res[^1]["role"] == role) { foreach (var x in content.ToList()) { content.Remove(x); ((JsonArray)res[^1]["content"]).Add(x); } }
                else res.Add(new JsonObject { ["role"] = role, ["content"] = content });
            }
            foreach (var m in msgs)
                if (m.Role == "tool")
                {
                    var inner = Content(m);
                    if (inner.Count == 0) inner.Add(new JsonObject { ["type"] = "text", ["text"] = "(пусто)" });
                    Add("user", new JsonArray(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = m.CallId, ["content"] = inner, ["is_error"] = m.Failed }));
                }
                else if (m.Raw != null && m.RawKind == "claude") Add("assistant", (JsonArray)m.Raw.DeepClone());
                else
                {
                    var content = Content(m);
                    foreach (var call in m.Calls ?? new()) content.Add(new JsonObject { ["type"] = "tool_use", ["id"] = call.Id, ["name"] = call.Name, ["input"] = JsonNode.Parse(call.Args == "" ? "{}" : call.Args) });
                    Add(m.Role, content);
                }
            return res;
        }

        public static async Task<AiReply> Turn(string apiKey, string model, string system, IReadOnlyList<AiMsg> msgs, IReadOnlyList<AiTool> tools, int maxTokens, string effort, string baseUrl,
                                               Action<string> onText, Action<AiCall> onCall, CancellationToken ct, IReadOnlyList<(string Name, string Value)> extra)
        {
            var client = Client(apiKey, baseUrl, extra);
            bool stream = Store.Settings.AiStream;   // без потока — для прокси, которые его не умеют
            var p = new MessageCreateParams
            {
                Model = model,
                MaxTokens = maxTokens > 0 ? maxTokens : stream ? 64000 : 16000,
                System = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = system, ["cache_control"] = new JsonObject { ["type"] = "ephemeral" } }).Deserialize<List<BetaTextBlockParam>>(),
                // указания, инструменты и уже сказанное читаются из кэша: за них берут в 10–20 раз меньше
                CacheControl = new BetaCacheControlEphemeral(),
                Messages = Messages(msgs).Select(m => m.Deserialize<BetaMessageParam>()).ToList(),
            };
            if (tools?.Count > 0)
                p = p with
                {
                    // eager_input_streaming: аргументы приходят по мере письма, и действие можно начать раньше
                    Tools = tools.Select(t => new JsonObject { ["name"] = t.Name, ["description"] = t.Desc, ["input_schema"] = t.Schema.DeepClone(), ["eager_input_streaming"] = stream }.Deserialize<BetaToolUnion>()).ToList(),
                };
            if (effort is "low" or "medium" or "high" or "xhigh" or "max")
                p = p with { OutputConfig = new BetaOutputConfig { Effort = effort switch { "low" => Effort.Low, "medium" => Effort.Medium, "high" => Effort.High, "xhigh" => Effort.Xhigh, _ => Effort.Max } } };
            // Для Claude Opus 5.x / Fable включаем резервную модель: если запрос
            // отклонит фильтр безопасности, сервер сам продолжит на подходящей модели в том же вызове.
            if (model.StartsWith("claude-opus-5") || model.StartsWith("claude-fable"))
                p = p with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };

            // свой прокси или старая модель могут не знать «усилие» и бета-функции — тогда повторяем без них
            if (string.IsNullOrWhiteSpace(system)) p = p with { System = null };
            for (int attempt = 0; ; attempt++)
            {
                var reply = new AiReply { Model = model, Raw = new JsonArray() };
                bool any = false;
                try
                {
                    JsonObject block = null;
                    var part = new StringBuilder();
                    string stop = null;
                    if (!stream) stop = Whole(JsonSerializer.SerializeToNode(await client.Beta.Messages.Create(p, ct)), reply, onText, onCall);
                    else await foreach (var ev in client.Beta.Messages.CreateStreaming(p, ct))
                    {
                        if (JsonSerializer.SerializeToNode(ev) is not JsonObject e) continue;
                        switch ((string)e["type"])
                        {
                            case "message_start": Used(e["message"]?["usage"], reply); break;
                            case "content_block_start":
                                block = (JsonObject)e["content_block"].DeepClone();
                                part.Clear();
                                if ((string)block["type"] == "text") part.Append((string)block["text"]);
                                break;
                            case "content_block_delta" when block != null:
                                var d = e["delta"];
                                switch ((string)d["type"])
                                {
                                    case "text_delta": any = true; part.Append((string)d["text"]); onText?.Invoke((string)d["text"]); break;
                                    case "input_json_delta": any = true; part.Append((string)d["partial_json"]); break;
                                    case "thinking_delta": part.Append((string)d["thinking"]); break;
                                    case "signature_delta": block["signature"] = (string)d["signature"]; break;
                                }
                                break;
                            case "content_block_stop" when block != null:
                                switch ((string)block["type"])
                                {
                                    case "text": block["text"] = part.ToString(); reply.Text += part; if (part.Length > 0) reply.Raw.Add(block); break;
                                    case "thinking": block["thinking"] = part.ToString(); reply.Think += part; reply.Raw.Add(block); break;
                                    case "tool_use":
                                        JsonNode input;
                                        // аргументы без буфера на сервере могли прийти оборванными — такой вызов не выполняем
                                        try { input = JsonNode.Parse(part.Length == 0 ? "{}" : part.ToString()); } catch (JsonException) { break; }
                                        block["input"] = input;
                                        reply.Raw.Add(block);
                                        var call = new AiCall((string)block["id"], (string)block["name"], input.ToJsonString(Ai.Raw));
                                        reply.Calls.Add(call);
                                        onCall?.Invoke(call);
                                        break;
                                    default: reply.Raw.Add(block); break;
                                }
                                block = null;
                                break;
                            case "message_delta": reply.Out = (int?)e["usage"]?["output_tokens"] ?? reply.Out; stop = (string)e["delta"]?["stop_reason"] ?? stop; break;
                        }
                    }
                    if (stop == "refusal" && reply.Text == "" && reply.Calls.Count == 0) { reply.Text = "Claude отказался отвечать на этот запрос."; onText?.Invoke(reply.Text); }
                    if (reply.Text == "" && reply.Calls.Count == 0) throw new InvalidOperationException("Claude прислал пустой ответ — попробуй ещё раз");
                    return reply;
                }
                catch (Exception e) when (attempt < 2 && !any && !ct.IsCancellationRequested &&
                                          (e.Message.Contains("effort", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("output_config") || e.Message.Contains("eager_input") || e.Message.Contains("cache_control") ||
                                           e.Message.Contains("beta", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("fallback", StringComparison.OrdinalIgnoreCase)))
                {
                    p = p with { OutputConfig = null, Betas = null, Fallbacks = null, CacheControl = null };
                    if (!string.IsNullOrWhiteSpace(system)) p = p with { System = system };
                    if (tools?.Count > 0) p = p with { Tools = tools.Select(t => new JsonObject { ["name"] = t.Name, ["description"] = t.Desc, ["input_schema"] = t.Schema.DeepClone() }.Deserialize<BetaToolUnion>()).ToList() };
                }
            }
        }

        /// <summary>Claude считает прочитанное из кэша и записанное в него отдельно от обычного входа.</summary>
        static void Used(JsonNode u, AiReply r)
        {
            r.Read = (int?)u?["cache_read_input_tokens"] ?? 0; r.Write = (int?)u?["cache_creation_input_tokens"] ?? 0;
            r.In = ((int?)u?["input_tokens"] ?? 0) + r.Read + r.Write;
        }

        /// <summary>Ответ, пришедший целиком: тот же разбор блоков, что и у потока. Возвращает причину остановки.</summary>
        static string Whole(JsonNode msg, AiReply reply, Action<string> onText, Action<AiCall> onCall)
        {
            Used(msg["usage"], reply);
            reply.Out = (int?)msg["usage"]?["output_tokens"] ?? 0;
            foreach (var b in msg["content"] as JsonArray ?? new JsonArray())
            {
                reply.Raw.Add(b.DeepClone());
                switch ((string)b["type"])
                {
                    case "text": reply.Text += (string)b["text"]; onText?.Invoke((string)b["text"]); break;
                    case "thinking": reply.Think += (string)b["thinking"]; break;
                    case "tool_use":
                        var call = new AiCall((string)b["id"], (string)b["name"], b["input"]?.ToJsonString(Ai.Raw) ?? "{}");
                        reply.Calls.Add(call);
                        onCall?.Invoke(call);
                        break;
                }
            }
            return (string)msg["stop_reason"];
        }

        public static async Task<List<string>> Models(string apiKey, string baseUrl, IReadOnlyList<(string Name, string Value)> extra)
        {
            var page = await Client(apiKey, baseUrl, extra).Models.List();
            return page.Items.Select(m => m.ID).ToList();
        }
    }
}
