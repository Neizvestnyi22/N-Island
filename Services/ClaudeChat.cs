using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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

        public static async Task<string> Ask(string apiKey, string model, string system, IReadOnlyList<AiMessage> history,
                                             int maxTokens, string effort, bool stream, string baseUrl,
                                             Action<string> onDelta, CancellationToken ct, IReadOnlyList<(string Name, string Value)> extra)
        {
            var client = Client(apiKey, baseUrl, extra);
            var messages = new List<BetaMessageParam>();
            foreach (var m in history)
                messages.Add(m.Role == "assistant"
                    ? new BetaMessageParam(new BetaAssistantMessageParam { Content = m.Text })
                    : new BetaMessageParam(new BetaUserMessageParam { Content = m.Text }));

            var p = new MessageCreateParams
            {
                Model = model,
                MaxTokens = maxTokens > 0 ? maxTokens : stream ? 64000 : 16000,
                System = system,
                Messages = messages,
            };
            if (effort is "low" or "medium" or "high" or "xhigh" or "max")
            {
                p = p with
                {
                    OutputConfig = new BetaOutputConfig
                    {
                        Effort = effort switch
                        {
                            "low" => Effort.Low,
                            "medium" => Effort.Medium,
                            "high" => Effort.High,
                            "xhigh" => Effort.Xhigh,
                            _ => Effort.Max,
                        },
                    },
                };
            }
            // Для Claude Opus 5.5 / Opus 5 / Fable включаем резервную модель: если запрос
            // отклонит фильтр безопасности, сервер сам продолжит на подходящей модели в том же вызове.
            if (model.StartsWith("claude-opus-5") || model.StartsWith("claude-fable"))
            {
                p = p with
                {
                    Betas = ["server-side-fallback-2026-07-01"],
                    Fallbacks = new Default(),
                };
            }

            // свой прокси или старая модель могут не знать «усилие» и бета-функции — тогда повторяем без них
            for (int attempt = 0; ; attempt++)
            {
                var sb = new StringBuilder();
                try
                {
                    if (stream)
                    {
                        await foreach (var ev in client.Beta.Messages.CreateStreaming(p, ct))
                        {
                            if (ev.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                            {
                                sb.Append(text.Text);
                                onDelta?.Invoke(text.Text);
                            }
                        }
                    }
                    else
                    {
                        var resp = await client.Beta.Messages.Create(p, ct);
                        foreach (var block in resp.Content)
                            if (block.TryPickText(out var t)) sb.Append(t.Text);
                        if (resp.StopReason == "refusal" && sb.Length == 0) sb.Append("Claude отказался отвечать на этот запрос.");
                        onDelta?.Invoke(sb.ToString());
                    }
                    return sb.ToString();
                }
                catch (Exception e) when (attempt < 2 && sb.Length == 0 && !ct.IsCancellationRequested &&
                                          (e.Message.Contains("effort", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("output_config") ||
                                           e.Message.Contains("beta", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("fallback", StringComparison.OrdinalIgnoreCase)))
                {
                    p = p with { OutputConfig = null, Betas = null, Fallbacks = null };
                }
            }
        }

        public static async Task<List<string>> Models(string apiKey, string baseUrl, IReadOnlyList<(string Name, string Value)> extra)
        {
            var page = await Client(apiKey, baseUrl, extra).Models.List();
            return page.Items.Select(m => m.ID).ToList();
        }
    }
}
