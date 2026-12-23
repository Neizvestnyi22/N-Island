using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Голос из интернета — по желанию: звучит живее, чем на ПК, но текст ответа уходит выбранному сервису. Gemini — его Interactions API,
    /// остальные — /audio/speech, как у OpenAI (так же говорят и локальные серверы голоса). Не ответил — говорит голос с ПК.
    /// </summary>
    static partial class Tongue
    {
        static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };
        static long _rest;

        static AiProvider Cloud => S.VoiceCloud is { Length: > 0 } k && Ai.Find(k) is { Kind: not "agent" } p && Ai.Ready(p, out _) ? p : null;
        static bool Google(AiProvider p) => p.Key == "gemini";
        internal static string CloudModel(AiProvider p) => S.VoiceModel is { Length: > 0 } m ? m : Google(p) ? "gemini-3.8-flash-lite-tts" : "gpt-4o-mini-tts";
        internal static string CloudVoice(AiProvider p) => S.VoiceName is { Length: > 0 } v ? v : Google(p) ? "Kore" : "coral";

        /// <summary>Есть чем говорить: голос на ПК или выбранный сервис.</summary>
        public static bool Any => On || Cloud != null;

        /// <summary>Речь лучшим из доступных голосов; null — пусть скажет Windows.</summary>
        public static async Task<Voice> Best(string text, double rate, CancellationToken ct)
        {
            if (Cloud is { } p && Environment.TickCount64 > _rest)
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(20));
                    return await Fetch(p, text, rate, cts.Token);
                }
                catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or IOException)
                {
                    Log.Info("voice cloud: " + e.Message); _rest = Environment.TickCount64 + 60_000;
                }
            ct.ThrowIfCancellationRequested();
            return On ? await Task.Run(() => Say(text, rate), ct) : null;
        }

        /// <summary>Можно готовить речь заранее: на ПК это бесплатно, в сервис ничего без просьбы не отправляем.</summary>
        internal static bool Ahead => On && Cloud == null;

        internal static async Task<Voice> Fetch(AiProvider p, string text, double rate, CancellationToken ct)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            JsonObject body; string url;
            var pace = rate > 1.25 ? "живо и быстро" : rate < 0.9 ? "спокойно, не торопясь" : "живо и дружелюбно, как в разговоре";
            if (Google(p))
            {
                url = "https://generativelanguage.googleapis.com/v1beta/interactions";
                body = new JsonObject
                {
                    ["model"] = CloudModel(p), ["store"] = false,   // разговор на их серверах не храним
                    ["input"] = new JsonArray(new JsonObject { ["type"] = "user_input", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["annotations"] = new JsonArray(new JsonObject { ["type"] = "speech_metadata", ["style"] = pace }) }) }),
                    ["response_format"] = new JsonObject { ["type"] = "audio" },
                    ["generation_config"] = new JsonObject { ["speech_config"] = new JsonArray(new JsonObject { ["voice"] = CloudVoice(p) }) },
                };
            }
            else
            {
                url = Ai.Url(p).TrimEnd('/') + "/audio/speech";
                body = new JsonObject { ["model"] = CloudModel(p), ["voice"] = CloudVoice(p), ["input"] = text, ["response_format"] = "wav" };
                if (CloudModel(p).StartsWith("gpt-")) body["instructions"] = "Говори " + pace; else if (Math.Abs(rate - 1) > 0.04) body["speed"] = Math.Round(Math.Clamp(rate, 0.5, 2), 2);
            }
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(Ai.Raw), Encoding.UTF8, "application/json") };
            if (Ai.Key(p) is { Length: > 0 } key) { if (Google(p)) req.Headers.TryAddWithoutValidation("x-goog-api-key", key); else req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key); }
            using var res = await Web.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            using var from = await res.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream(); var buf = new byte[1 << 16];
            for (int n; (n = await from.ReadAsync(buf, ct)) > 0;) { ms.Write(buf, 0, n); if (ms.Length > 40 << 20) throw new InvalidDataException("слишком большой ответ"); }
            var data = ms.ToArray();
            if (!res.IsSuccessStatusCode) throw new HttpRequestException((int)res.StatusCode + " " + Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 300)));
            if (Google(p)) data = Audio(data);
            double sec = Speaker.Seconds(data);
            if (sec <= 0) throw new InvalidDataException("в ответе нет звука");
            return new Voice(data, sec, (int)sw.ElapsedMilliseconds, 0);
        }

        /// <summary>Звук из ответа Gemini: steps[].content[].data.</summary>
        internal static byte[] Audio(byte[] json)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
                foreach (var s in steps.EnumerateArray().Reverse())
                    if (s.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Array)
                        foreach (var x in c.EnumerateArray())
                            if (x.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String && d.TryGetBytesFromBase64(out var b))
                            {
                                if (b.Length > 12 && b[0] == 'R' && b[1] == 'I') return b;
                                var pcm = new short[b.Length / 2]; Buffer.BlockCopy(b, 0, pcm, 0, pcm.Length * 2); return Speaker.Pcm(pcm, 24000);
                            }
            throw new InvalidDataException("в ответе нет звука");
        }
    }
}
