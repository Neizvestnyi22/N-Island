using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Картинка или звук в сообщении. Note — то же словами: его получит модель, которая не видит или не слышит.</summary>
    public sealed record AiPart(string Kind, string Mime, byte[] Data, string Note, string Name = null);

    /// <summary>Модель просит выполнить инструмент. Extra — служебные поля провайдера, которые нужно вернуть как были.</summary>
    /// <param name="Broken">Модель записала вызов с ошибкой, и починить его не вышло: выполнять нечего, но ей нужно об этом сказать.</param>
    public sealed record AiCall(string Id, string Name, string Args, JsonNode Extra = null, bool Broken = false);

    /// <summary>Одно сообщение разговора с моделью: текст, вложения, вызовы инструментов или их результат.</summary>
    public sealed class AiMsg
    {
        public string Role, Text = "", Think, CallId, Tool;
        public List<AiPart> Parts;
        public List<AiCall> Calls;
        public bool Failed;
        /// <summary>Напоминание от приложения, а не слова человека.</summary>
        public bool Service;
        /// <summary>Ответ блоками, как пришёл: рассуждения с подписью нужно вернуть без изменений — но только тому протоколу, который их прислал (RawKind).</summary>
        public JsonArray Raw;
        public string RawKind = "claude";
        public AiMsg(string role, string text) { Role = role; Text = text ?? ""; }
    }

    public sealed class AiReply
    {
        public string Text = "", Think = "", Model;
        public List<AiCall> Calls = new();
        public JsonArray Raw;
        public string RawKind = "claude";
        /// <summary>In — весь вход; Read и Write — его часть, пришедшая из кэша и записанная в него.</summary>
        public int In, Out, Read, Write;
        public double Cost;
        public string Paid;
    }

    /// <summary>Инструмент для модели. Risk: 0 — только смотрит, 1 — обратимое действие, 2 — сначала спросить.</summary>
    public sealed record AiTool(string Name, string Title, string Desc, int Risk, JsonObject Schema, Func<JsonElement, Task<object>> Run);

    public static partial class Ai
    {
        internal static readonly JsonSerializerOptions Raw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        // Что модель не умеет, узнаём по её же ошибке и запоминаем до перезапуска: второй раз время на отказ не тратим
        static readonly ConcurrentDictionary<string, bool> Cant = new();
        static string Feature(AiProvider p, string model, string what) => p.Key + "|" + model + "|" + what;
        static bool Can(AiProvider p, string model, string what)
        {
            if (Cant.ContainsKey(Feature(p, model, what))) return false;
            if (what == "audio") return p.Kind == "openai" && Regex.IsMatch(model, "gemini|audio|omni|voxtral|realtime", RegexOptions.IgnoreCase);
            if (what == "tools") return p.Key is not ("free" or "perplexity") && p.Kind != "agent";
            if (what == "image") return Eyes(p, model) ?? true;
            return true;
        }

        /// <summary>Инструменты принимает сам сервер; иначе — текстом.</summary>
        public static bool NativeTools(AiProvider p) => Can(p, Model(p), "tools");
        public static bool Sees(AiProvider p) => Can(p, Model(p), "image");

        /// <summary>
        /// Один ход разговора с запасным провайдером. onText("") — начать ответ заново (ответил запасной).
        /// onCall приходит сразу, как только модель дописала вызов, не дожидаясь конца ответа, — поэтому действия начинаются мгновенно.
        /// </summary>
        public static async Task<AiReply> Talk(IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct, AiProvider p = null, string model = null)
        {
            Interlocked.Increment(ref _busy);
            BusyChanged?.Invoke();
            try { return await TalkInner(msgs, system, tools, onText, onCall, ct, p, model); }
            catch (Exception e) when (!ct.IsCancellationRequested) { Failed?.Invoke(e.Message); throw; }
            finally { Interlocked.Decrement(ref _busy); BusyChanged?.Invoke(); }
        }

        static async Task<AiReply> TalkInner(IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct, AiProvider p, string model)
        {
            p ??= Current;
            // тот же провайдер, что и основной, — значит, запасные разрешены
            bool alone = p.Key != Current.Key && p.Key != S.SlipProvider, got = false;
            void Text(string d) { if (!string.IsNullOrEmpty(d)) got = true; onText?.Invoke(d); }
            void Call(AiCall c) { got = true; onCall?.Invoke(c); }
            Exception first = null;
            if (!Ready(p, out var why)) first = new InvalidOperationException(why);
            else
            {
                model ??= Model(p);
                // лимит этого провайдера исчерпан — не тратим время на верный отказ
                if (!alone && Resting(p, model, out var rest) && Backups(p).Any()) { first = new InvalidOperationException(rest); Log.Info("ai rest: " + rest); }
                // простую команду быстрее всех выполняет OVH: секунда вместо шести. Не вышло — идём обычным путём
                if (p.Key is "free" or "llm7" && tools?.Count > 0 && Find("ovh") is { } quick && Ready(quick, out _) && !Resting(quick, Model(quick), out _) && Pause(quick) == null && Pack(2, Steady(system, msgs).Msgs, tools, "") != null)
                    try { var ans = await Turn(quick, Model(quick), msgs, system, tools, Text, Call, ct); if (ans.Calls.Count > 0 || ans.Text.Trim() is "—" or "-") { LastAnswered = quick.Name; return ans; } onText?.Invoke(""); got = false; }
                    catch (Exception e) when (!ct.IsCancellationRequested && !got) { Log.Info("ai quick: " + e.Message); }
                for (int t = 0; first == null; t++)
                    try { var ans = await Turn(p, model, msgs, system, tools, Text, Call, ct); LastAnswered = p.Name; return ans; }
                    catch (Exception e) when (!ct.IsCancellationRequested && !got && !alone)
                    {
                        // бесплатная служба иногда сбоит на один запрос — перед запасным пробуем ещё раз
                        if (t == 0 && p.Key == "free" && !e.Message.Contains("Invalid model") && !e.Message.Contains("Free limit") && !Resting(p, model, out _)) { onText?.Invoke(""); await Task.Delay(1200, ct); continue; }
                        first = e;
                    }
            }
            if (alone) throw first;
            foreach (var fb in Backups(p).ToList())
                try
                {
                    Log.Info($"ai {p.Key} failed, fallback {fb.Key}: {first.Message}");
                    onText?.Invoke("");
                    var ans = await Turn(fb, Model(fb), msgs, system, tools, Text, Call, ct);
                    LastAnswered = fb.Name + " (запасной)";
                    return ans;
                }
                catch (Exception e) when (!ct.IsCancellationRequested && !got) { Log.Info("ai fallback " + fb.Key + ": " + e.Message); }
            if (p.Key is "free" or "llm7" or "ovh" && Soonest(p) is var (who, wait) && wait > TimeSpan.Zero)
            {
                if (wait < TimeSpan.FromSeconds(40))
                {
                    Log.Info($"ai wait {who.Key} {wait.TotalSeconds:0} s");
                    await Task.Delay(wait + TimeSpan.FromMilliseconds(400), ct);
                    var ans = await Turn(who, Model(who), msgs, system, tools, Text, Call, ct);
                    LastAnswered = who.Name + " (запасной)";
                    return ans;
                }
                throw new InvalidOperationException($"{I18n.T("Бесплатные ИИ отдыхают ещё")} {Math.Ceiling(wait.TotalMinutes)} {I18n.T("мин")}. {I18n.T("Чтобы не ждать, добавь бесплатный ключ Groq, Gemini или Cerebras в «Настройки → ИИ»: регистрация без карты")}");
            }
            throw p.Key is "free" or "llm7" or "ovh" ? new InvalidOperationException(I18n.T("Бесплатные ИИ сейчас заняты. Попробуй через несколько минут или добавь свой ключ в «Настройки → ИИ» — у Groq и Gemini он бесплатный.")) : first;
        }

        /// <summary>Инструменты уже перечислены в самой просьбе одной строкой.</summary>
        static readonly AsyncLocal<bool> Bare = new();

        static async Task<AiReply> Turn(AiProvider p, string model, IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            // своя модель на слабом ПК думает дольше, а первый раз ещё и просыпается
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(p.Group == "На этом ПК" ? Math.Max(S.AiTimeout, 420) : S.AiTimeout, 10, 900)));
            IDisposable awake = null;
            try
            {
                if (p.Key == "own") awake = await HomeBrain.Use(timeout.Token);
                Afford(p, model);
                if (p.Kind != "agent" && p.Key is not ("free" or "llm7" or "ovh") && !Local(p)) _ = Task.Run(() => RefreshPrices());
                if (!(Seeing = Can(p, model, "image"))) (msgs, tools) = await Blind(msgs, tools, timeout.Token);
                (system, msgs) = Steady(system, msgs);
                Bare.Value = false;
                if (Small(p, model) is > 0 and var small && (small == 2 || tools?.Count > 0))
                {
                    if (Pack(small, msgs, tools, tools?.Count > 0 && small == 1 ? AiAgent.Memory : "") is { } packed) (system, msgs, tools, Bare.Value) = (packed.System, packed.Msgs, packed.Tools, packed.Text);
                    else if (small == 2) throw new InvalidOperationException($"«{p.Name}» принимает только короткие просьбы");
                }
                using var line = await Line(p, timeout.Token);
                var reply = p.Kind == "agent" ? await AgentTurn(p, model, msgs, system, tools, onText, onCall, timeout.Token)
                    : p.Kind == "anthropic"
                    ? await ClaudeChat.Turn(Key(p), model, system, msgs, tools, S.AiMaxTokens, S.AiEffort, Url(p), onText, onCall, timeout.Token, Extra(p))
                    : await OpenAiTurn(p, model, msgs, system, tools, onText, onCall, timeout.Token);
                Settle(p, model, reply);
                if (Bare.Value && reply.Text.Contains("result>")) reply.Text = Regex.Replace(reply.Text, "</?result>", "").Trim();
                return reply;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new InvalidOperationException($"«{p.Name}» не ответил за {S.AiTimeout} с — увеличь тайм-аут в настройках ИИ");
            }
            catch (IOException e) { Log.Info("ai " + p.Key + ": " + e.Message); throw new InvalidOperationException($"«{p.Name}»: связь оборвалась посреди ответа — попробуй ещё раз"); }
            catch (HttpRequestException e) when (e.StatusCode == null)
            {
                var why = Integrations.Reason(e);
                throw new InvalidOperationException(p.Group == "На этом ПК" || Uri.TryCreate(Url(p), UriKind.Absolute, out var at) && Sys.IsLocalNet(at.Host)
                    ? $"Нет связи с «{p.Name}» — программа запущена? Адрес: {Url(p)}"
                    : $"Нет связи с сервером «{p.Name}» ({Url(p)})" + (why == "нет связи с сервером" ? "" : ": " + I18n.T(why)));
            }
            finally { awake?.Dispose(); }
        }

        // ------------------------------------------------------------------
        //  Сообщения в формате OpenAI
        // ------------------------------------------------------------------

        /// <summary>Запрос к тому же серверу с готовым телом (распознавание речи).</summary>
        internal static HttpRequestMessage Raw_(AiProvider p, string path, HttpContent body)
        {
            var req = Request(p, HttpMethod.Post, At(Url(p), path));
            req.Content = body;
            return req;
        }

        static JsonNode Content(AiMsg m, bool images, bool audio)
        {
            if (m.Parts == null || m.Parts.Count == 0) return m.Text;
            var text = m.Text;
            var arr = new JsonArray();
            foreach (var x in m.Parts)
            {
                bool send = x.Data != null && (x.Kind == "image" ? images : audio);
                // запись отправили как звук, но расшифровку всё равно прикладываем: модели так точнее; картинку, которую видно, описывать незачем
                if (!string.IsNullOrEmpty(x.Note) && (!send || x.Kind == "audio")) text += "\n\n" + x.Note;
                if (!send) continue;
                arr.Add(x.Kind == "image"
                    ? new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:" + x.Mime + ";base64," + Convert.ToBase64String(x.Data) } }
                    : new JsonObject { ["type"] = "input_audio", ["input_audio"] = new JsonObject { ["data"] = Convert.ToBase64String(x.Data), ["format"] = "wav" } });
            }
            if (arr.Count == 0) return text;
            arr.Insert(0, new JsonObject { ["type"] = "text", ["text"] = text.Trim() == "" ? "…" : text });
            return arr;
        }

        /// <param name="native">Сервер сам умеет инструменты; иначе вызовы и результаты пишем текстом.</param>
        static JsonArray Messages(AiProvider p, IReadOnlyList<AiMsg> msgs, string system, bool native, bool images, bool audio)
        {
            var res = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
            void Add(string role, JsonNode content)
            {
                // два сообщения одной роли подряд многие модели не принимают — склеиваем
                if (res[^1] is JsonObject last && (string)last["role"] == role && last["tool_calls"] == null && last["content"] is JsonValue a && content is JsonValue b) last["content"] = (string)a + "\n\n" + (string)b;
                else res.Add(new JsonObject { ["role"] = role, ["content"] = content });
            }
            var shots = new List<AiPart>();
            void Flush()
            {
                if (shots.Count == 0) return;
                Add("user", Content(new AiMsg("user", "Вложения к результатам инструментов:") { Parts = shots }, images, audio));
                shots = new();
            }
            foreach (var m in msgs)
            {
                if (m.Role != "tool") Flush();
                if (m.Role == "tool")
                {
                    if (native) res.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = m.CallId, ["content"] = m.Text });
                    else Add("user", $"<result tool=\"{m.Tool}\"{(m.Failed ? " error=\"true\"" : "")}>\n{m.Text}\n</result>");
                    if (m.Parts != null) shots.AddRange(m.Parts);   // сообщение инструмента — только текст, картинки идут следом
                }
                else if (m.Calls?.Count > 0)
                {
                    if (native)
                    {
                        var o = new JsonObject { ["role"] = "assistant", ["content"] = m.Text == "" ? null : m.Text };
                        if (p.Key == "deepseek" && !string.IsNullOrEmpty(m.Think)) o["reasoning_content"] = m.Think;   // без него DeepSeek отклоняет продолжение
                        var calls = new JsonArray();
                        foreach (var c in m.Calls)
                        {
                            var call = new JsonObject { ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args } };
                            if (c.Extra != null) call["extra_content"] = c.Extra.DeepClone();   // подпись рассуждений Gemini
                            calls.Add(call);
                        }
                        o["tool_calls"] = calls;
                        res.Add(o);
                    }
                    else Add("assistant", Written(m));
                }
                else if (m.Role == "assistant" ? m.Text != "" : m.Text != "" || m.Parts?.Count > 0) Add(m.Role, Content(m, images, audio));
            }
            Flush();
            return res;
        }

        /// <summary>Прошлые вызовы текстом — в том же виде, в каком модель должна писать новые.</summary>
        static string Written(AiMsg m) => (m.Text + "\n" + string.Join("\n", m.Calls.Select(c => $"<call>{{\"tool\":\"{c.Name}\",\"args\":{(c.Args == "" ? "{}" : c.Args)}}}</call>"))).Trim();

        /// <summary>Правила вызова инструментов текстом — для моделей и бесплатных серверов без своей поддержки.</summary>
        static string TextTools(IReadOnlyList<AiTool> tools)
        {
            var sb = new StringBuilder("\n\n# Инструменты\nЧтобы выполнить действие, напиши строку ровно в таком виде:\n<call>{\"tool\":\"имя\",\"args\":{\"параметр\":\"значение\"}}</call>\n" +
                "Можно несколько строк подряд. После них остановись: результат придёт следующим сообщением в <result>. Не выдумывай результат и не говори «сделал», пока его нет. Когда всё готово, ответь обычным текстом без <call>.\n");
            foreach (var t in tools)
            {
                var props = t.Schema["properties"] as JsonObject;
                var need = (t.Schema["required"] as JsonArray)?.Select(x => (string)x).ToHashSet() ?? new();
                sb.Append("- ").Append(t.Name).Append('(').Append(string.Join(", ", props?.Select(x => x.Key + (need.Contains(x.Key) ? "" : "?") + (x.Value?["description"] is { } d && (string)d != "" ? ": " + (string)d : "")) ?? Array.Empty<string>())).Append(") — ").Append(t.Desc).Append('\n');
            }
            return sb.ToString();
        }

        static bool Thinks(string model) => Regex.IsMatch(model, @"^(openai/)?(gpt-[5-9]|o\d)|gemini-(2\.5|3)|grok-(3-mini|4)|gpt-oss|deepseek-v4", RegexOptions.IgnoreCase);
        static void Remember(AiProvider p, string model)
        {
            // запомним рабочую модель, чтобы не искать каждый раз
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => SetModel(p, model)));
            Log.Info($"ai {p.Key}: model switched to {model}");
        }

        // Бесплатная служба отвечает только на один запрос за раз и на второй шлёт 429 — свои запросы ставим в очередь сами
        static readonly SemaphoreSlim FreeLine = new(1);
        static async Task<IDisposable> Line(AiProvider p, CancellationToken ct)
        {
            if (p.Key != "free") return null;
            await FreeLine.WaitAsync(ct);
            return new Leave();
        }
        sealed class Leave : IDisposable { public void Dispose() => FreeLine.Release(); }

        /// <summary>
        /// Сколько подождать перед повтором: сервер занят или просит притормозить. Время берём из его ответа («Retry-After», «try again in 7.6s»).
        /// null — ждать бесполезно: кончились деньги или дневной лимит, либо ждать дольше 20 секунд.
        /// </summary>
        internal static TimeSpan? Pause(HttpResponseMessage res, int code, string err, int tries)
        {
            if (code is not (408 or 425 or 429 or 502 or 503 or 504 or 529) || tries >= 3) return null;
            if (Regex.IsMatch(err, @"insufficient_quota|billing|credit|balance|per.?day|daily|\bRPD\b|\bTPD\b|Free limit", RegexOptions.IgnoreCase)) return null;
            double sec = res.Headers.RetryAfter is { } ra ? ra.Delta?.TotalSeconds ?? (ra.Date - DateTimeOffset.UtcNow)?.TotalSeconds ?? 0 : 0;
            if (sec <= 0 && Regex.Match(err, @"(?:try again|retry)[^\d]{0,24}(?:(\d+)m(?!s))?\s*([\d.]+)\s*(ms|s)", RegexOptions.IgnoreCase) is { Success: true } m)
                sec = (m.Groups[1].Success ? 60 * double.Parse(m.Groups[1].Value) : 0) + double.Parse(m.Groups[2].Value.TrimEnd('.'), System.Globalization.CultureInfo.InvariantCulture) / (m.Groups[3].Value.Equals("ms", StringComparison.OrdinalIgnoreCase) ? 1000 : 1);
            if (sec <= 0) sec = 1 + tries * 1.5;
            return sec > 20 ? null : TimeSpan.FromSeconds(sec + 0.2);
        }

        /// <summary>Где токенов в минуту мало, от описания инструмента хватает первого предложения.</summary>
        static string Short(string s, bool cut) => !cut || s.Length < 100 ? s : s.IndexOf(". ", 40, StringComparison.Ordinal) is > 0 and < 160 and var at ? s[..(at + 1)] : s[..100];

        static bool TooLong(int code, string low) => code == 413 || code is 400 or 422 && Regex.IsMatch(low, @"context.{0,20}(length|window|size)|maximum context|too long|too large|reduce the length|exceeds? .{0,30}(token|limit|context)|input length");

        /// <summary>Разговор не поместился в модель: сначала режем старые результаты и снимки, потом старые слова, потом оставляем только последнюю просьбу.</summary>
        internal static IReadOnlyList<AiMsg> Squeeze(IReadOnlyList<AiMsg> msgs, int level)
        {
            if (level <= 0) return msgs;
            int ask = 0;
            for (int i = 0; i < msgs.Count; i++) if (msgs[i].Role == "user") ask = i;
            int most = level == 1 ? 1500 : level == 2 ? 500 : 200;
            var res = new List<AiMsg>();
            for (int i = level >= 3 ? ask : 0; i < msgs.Count; i++)
            {
                var m = msgs[i];
                int cap = i == ask ? Math.Max(most * 6, 2000) : i == msgs.Count - 1 ? most * 4 : most;
                var text = m.Text.Length > cap ? m.Text[..cap] + "\n…(сокращено)" : m.Text;
                var parts = level >= 2 || i < msgs.Count - 2 ? m.Parts?.Select(x => x with { Data = null, Note = x.Note ?? "(снимок убран)" }).ToList() : m.Parts;
                res.Add(new AiMsg(m.Role, text) { Calls = m.Calls, CallId = m.CallId, Tool = m.Tool, Failed = m.Failed, Parts = parts });
            }
            return res;
        }

        /// <summary>Эта модель живёт только в Responses API.</summary>
        sealed class NeedResponses : Exception { }

        /// <summary>Обрыв до первого слова — обычное дело для сети: повторяем один раз. Если слова уже показаны, повтор всё удвоил бы.</summary>
        static async Task<AiReply> OpenAiTurn(AiProvider p, string model, IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct)
        {
            bool spoke = false;
            void Text(string d) { if (!string.IsNullOrEmpty(d)) spoke = true; onText?.Invoke(d); }
            void Call(AiCall c) { spoke = true; onCall?.Invoke(c); }
            for (int t = 0; ; t++)
                try
                {
                    return p.Kind == "responses" || !Can(p, model, "chat")
                        ? await ResponsesTurn(p, model, msgs, system, tools, Text, Call, ct)
                        : await ChatTurn(p, model, msgs, system, tools, Text, Call, ct);
                }
                catch (NeedResponses) { Cant[Feature(p, model, "chat")] = true; }
                catch (Exception e) when (t == 0 && !spoke && !ct.IsCancellationRequested && (e is IOException || e is HttpRequestException { StatusCode: null } h && h.HttpRequestError != HttpRequestError.NameResolutionError || e is InvalidOperationException && e.Message == Empty(p.Name)))
                {
                    Log.Info($"ai {p.Key}: again after «{e.Message}»");
                    await Task.Delay(500, ct);
                }
        }

        static async Task<AiReply> ChatTurn(AiProvider p, string model, IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct)
        {
            bool Has(string kind) => msgs.Any(m => m.Parts?.Any(x => x.Kind == kind && x.Data != null) == true);
            bool images = Can(p, model, "image"), audio = Can(p, model, "audio"), native = tools?.Count > 0 && !Bare.Value && Can(p, model, "tools"), want = tools?.Count > 0;
            var body = new JsonObject { ["model"] = model, ["stream"] = S.AiStream || want };
            if ((bool)body["stream"] && Can(p, model, "usage")) body["stream_options"] = new JsonObject { ["include_usage"] = true };   // без этого поток не сообщает расход
            if (S.AiTemperature >= 0) body["temperature"] = S.AiTemperature / 100.0;
            if (S.AiMaxTokens > 0) body[p.Key == "openai" ? "max_completion_tokens" : "max_tokens"] = S.AiMaxTokens;
            // своя маленькая модель иногда зацикливается и пишет минуту впустую, занимая весь ПК: для действия хватает короткого ответа
            else if (Local(p) && Small(p, model) > 0) body["max_tokens"] = want ? 900 : 3000;
            if (S.AiEffort is "low" or "medium" or "high" && Thinks(model)) body["reasoning_effort"] = S.AiEffort;
            var url = p.Key == "free" ? Url(p) : At(Url(p), "/chat/completions");

            HttpResponseMessage res = null;
            string fixNote = null, written = null;
            int waits = 0, squeeze = 0;
            // сервер может не принять параметр, картинку, звук или инструменты, а модель могли убрать: убираем лишнее по одному и повторяем
            for (int attempt = 0; attempt < 10; attempt++)
            {
                body["messages"] = Messages(p, Squeeze(msgs, squeeze), system + (want && !native && !Bare.Value ? TextTools(tools) : ""), native, images, audio);
                if (native) body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = Short(t.Desc, squeeze > 0 || Room(p, model) > 0), ["parameters"] = t.Schema.DeepClone() } }).ToArray());
                else body.Remove("tools");
                var sent = body.ToJsonString(Raw);
                if (Breath(p, model, Weigh(sent)) is { TotalSeconds: > 0.2 and < 15 } breath) await Task.Delay(breath, ct);   // токены этой минуты вот-вот вернутся
                using var req = Request(p, HttpMethod.Post, url, sent);
                res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                Note(p, model, res);
                if (res.IsSuccessStatusCode) break;
                var err = await res.Content.ReadAsStringAsync(ct);
                int code = (int)res.StatusCode;
                var low = err.ToLowerInvariant();
                var wait = Pause(res, code, err, waits);
                if (wait == null) Tired(p, model, code, err, res);
                res.Dispose();
                res = null;
                if (wait is { } w) { waits++; attempt--; await Task.Delay(w, ct); continue; }
                if (code is 400 or 404 or 422 && low.Contains("v1/responses")) throw new NeedResponses();
                if (TooLong(code, low) && squeeze < 3) { squeeze++; continue; }
                // Groq не принял вызов от собственной модели, но прислал его текстом — разберём сами
                if (native && Parsed(err)?["error"] is JsonObject fg && fg["failed_generation"] is JsonValue fv && fv.TryGetValue<string>(out var lost)) { if (lost.Trim() != "" && lost.Contains('{')) { written = lost; break; } native = false; continue; }
                bool refused = code is 400 or 404 or 415 or 422 or 500 or 501;
                Learn(p, err);
                if (refused && Regex.IsMatch(low, "stream_options|include_usage") && body.Remove("stream_options")) { Cant[Feature(p, model, "usage")] = true; continue; }
                if (code == 400 && low.Contains("max_tokens") && body.Remove("max_tokens")) { body["max_completion_tokens"] = S.AiMaxTokens; continue; }
                if (code == 400 && low.Contains("max_completion_tokens") && body.Remove("max_completion_tokens")) { body["max_tokens"] = S.AiMaxTokens; continue; }
                if (code is 400 or 422 && low.Contains("temperature") && body.Remove("temperature")) continue;
                if (code is 400 or 422 && low.Contains("reasoning") && body.Remove("reasoning_effort")) continue;
                if (refused && audio && Has("audio") && Regex.IsMatch(low, "audio|modalit|multimodal|input_audio|content")) { audio = false; Cant[Feature(p, model, "audio")] = true; continue; }
                if (refused && images && Has("image") && Regex.IsMatch(low, "image|vision|modalit|multimodal|content|variant")) { images = Seeing = false; Cant[Feature(p, model, "image")] = true; Sight(p, model, false); (msgs, tools) = await Blind(msgs, tools, ct); continue; }
                if (refused && native && Regex.IsMatch(low, "tool|function")) { native = false; Cant[Feature(p, model, "tools")] = true; continue; }
                if (code == 400 && low.Contains("stream") && (bool)body["stream"]) { body["stream"] = false; body.Remove("stream_options"); continue; }
                if (S.AiAutoModel && ModelMissing(code, low) && fixNote == null && await PickModel(p, model) is { } better) { body["model"] = fixNote = model = better; continue; }
                throw new InvalidOperationException(Explain(p, code, err));
            }
            if (res == null && written == null) throw new InvalidOperationException($"«{p.Name}» не принял запрос");
            if (fixNote != null) Remember(p, fixNote);

            using var hold = res;
            var reply = new AiReply { Model = model };
            var names = want ? tools.Select(t => t.Name).ToHashSet() : new HashSet<string>();
            var text = new TextCalls(names, onText, c => { reply.Calls.Add(c); onCall?.Invoke(c); });
            var stream = new ToolStream(names, c => { reply.Calls.Add(c); onCall?.Invoke(c); });
            if (written != null)
            {
                text.Add(written.TrimStart().StartsWith('{') || written.Contains('<') || written.Contains("[TOOL") ? written : "<call>" + written + "</call>");
                reply.Text = text.End();
                return reply;
            }
            var media = res.Content.Headers.ContentType?.MediaType ?? "";
            if (!media.Contains("event-stream"))
            {
                var raw = await res.Content.ReadAsStringAsync(ct);
                bool calls = raw.TrimStart().StartsWith('{') && stream.Take(raw, reply);
                stream.End();
                if (!calls || reply.Calls.Count == 0) text.Add(Whole(raw, p.Name));
                else if (Piece(raw).Text is { Length: > 0 } said) text.Add(said);
            }
            else
            {
                using var body2 = await res.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(body2);
                string line;
                while ((line = await reader.ReadLineAsync(ct)) != null)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var data = line[5..].Trim();
                    if (data == "[DONE]") break;
                    if (data.Contains("\"tool_calls\"", StringComparison.Ordinal) || data.Contains("\"usage\"", StringComparison.Ordinal)) stream.Take(data, reply);
                    var (piece, think) = Piece(data);
                    if (!string.IsNullOrEmpty(piece)) text.Add(piece);
                    reply.Think += think;
                }
                stream.End();
            }
            reply.Text = StripThink(text.End());
            if (reply.Text.Trim() == "" && reply.Calls.Count == 0)
            {
                if (reply.Think == "") throw new InvalidOperationException(Empty(p.Name));
                reply.Text = reply.Think;
                onText?.Invoke(reply.Think);
            }
            return reply;
        }

        /// <summary>Вызов, пришедший по правилам протокола, — но имя и параметры всё равно пишет модель, и ошибается она там же.</summary>
        static AiCall Native(string id, string name, string args, JsonNode extra, HashSet<string> names)
        {
            JsonNode a = args.Trim() == "" ? new JsonObject() : Mend(args);
            if (a is JsonValue v && v.TryGetValue<string>(out var inner)) a = Mend(inner);   // JSON, завёрнутый в строку ещё раз
            return new AiCall(string.IsNullOrEmpty(id) ? "call" + Guid.NewGuid().ToString("N")[..5] : id, ToolName(name, names) ?? name, a is JsonObject ? a.ToJsonString(Raw) : "{}", extra, a is not JsonObject);
        }

        static double Num(JsonNode n) => n is JsonValue v ? v.TryGetValue<double>(out var d) ? d : v.TryGetValue<string>(out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0 : 0;

        /// <summary>Расход, как его сообщают разные серверы. Стоимость, присланную сервером, берём как есть: OpenRouter — в долларах, Perplexity — внутри cost, xAI — в долях цента.</summary>
        static void Usage(JsonObject u, AiReply r)
        {
            static JsonObject O(JsonNode n) => n as JsonObject;
            r.In = (int)Num(u["prompt_tokens"] ?? u["input_tokens"]);
            r.Out = (int)Num(u["completion_tokens"] ?? u["output_tokens"]);
            r.Read = (int)Math.Max(Num(O(u["prompt_tokens_details"] ?? u["input_tokens_details"])?["cached_tokens"]), Num(u["prompt_cache_hit_tokens"]));
            r.Write = (int)Num(O(u["prompt_tokens_details"] ?? u["input_tokens_details"])?["cache_write_tokens"]);
            r.Cost = u["cost"] is JsonObject c ? Num(c["total_cost"]) : u["cost_in_usd_ticks"] != null ? Num(u["cost_in_usd_ticks"]) / 1e10 : Num(u["cost"]);
        }

        /// <summary>Собирает вызовы инструментов из кусочков потока. Вызов готов, как только его аргументы — законченный JSON.</summary>
        sealed class ToolStream
        {
            sealed class Part { public string Id, Name = ""; public StringBuilder Args = new(); public JsonNode Extra; public bool Sent; }
            readonly SortedDictionary<int, Part> _parts = new();
            readonly Action<AiCall> _ready;
            readonly HashSet<string> _names;
            public ToolStream(HashSet<string> names, Action<AiCall> ready) { _names = names; _ready = ready; }

            public bool Take(string json, AiReply reply)
            {
                JsonNode root;
                try { root = JsonNode.Parse(json); } catch (JsonException) { return false; }
                if (root is not JsonObject o) return false;
                if (o["usage"] is JsonObject u) Usage(u, reply);
                if (o["choices"] is not JsonArray { Count: > 0 } ch || ch[0] is not JsonObject first) return false;
                if ((first["delta"] ?? first["message"]) is not JsonObject m || m["tool_calls"] is not JsonArray calls) return false;
                int at = 0;
                foreach (var x in calls.OfType<JsonObject>())
                {
                    int i = x["index"] is { } ix ? Int(ix) : at;
                    at++;
                    var f = x["function"] as JsonObject;
                    // некоторые серверы шлют все вызовы с одним номером, но с разными id
                    if (_parts.TryGetValue(i, out var was) && Str(x["id"]) is { Length: > 0 } nid && was.Id != null && was.Id != nid) i = _parts.Keys.Max() + 1;
                    if (!_parts.TryGetValue(i, out var part)) { Finish(all: true); _parts[i] = part = new Part(); }
                    if (Str(x["id"]) is { Length: > 0 } id) part.Id = id;
                    if (Str(f?["name"]) is { Length: > 0 } name && part.Name != name) part.Name += name;
                    if (f?["arguments"] is { } a) part.Args.Append(a is JsonValue v && v.TryGetValue<string>(out var s) ? s : a.ToJsonString(Raw));
                    if (x["extra_content"] is { } extra) part.Extra = extra.DeepClone();
                }
                Finish(all: false);
                return true;
            }
            static int Int(JsonNode n) { try { return n == null ? 0 : (int)n.GetValue<double>(); } catch (Exception e) when (e is InvalidOperationException or FormatException) { return 0; } }
            static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

            void Finish(bool all)
            {
                foreach (var p in _parts.Values.Where(p => !p.Sent && p.Name != ""))
                {
                    var args = p.Args.ToString().Trim();
                    if (!all && (!args.EndsWith('}') || !Whole(args))) continue;
                    p.Sent = true;
                    _ready(Native(p.Id, p.Name, args, p.Extra, _names));
                }
            }
            static bool Whole(string s) { try { using var d = JsonDocument.Parse(s); return d.RootElement.ValueKind == JsonValueKind.Object; } catch (JsonException) { return false; } }
            public void End() => Finish(all: true);
        }
    }
}
