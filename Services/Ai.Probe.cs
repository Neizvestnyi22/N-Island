using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Что поняли из вставленного куска документации.</summary>
    public sealed record AiRecipe(string Url, string Key, string Model, string Kind, string Headers);
    /// <param name="Mark">ok — работает, no — не умеет (не ошибка), bad — сломано.</param>
    public sealed record AiCheck(string Name, string Mark, string Say);

    public static partial class Ai
    {
        /// <summary>Пример из документации (curl, Python, JavaScript, .env, JSON) → адрес, ключ, модель и протокол. null — адреса в тексте нет.</summary>
        internal static AiRecipe Recipe(string text)
        {
            text ??= "";
            var url = Regex.Matches(text, @"https?://[^\s""'`\\<>|)]+").Select(m => m.Value.TrimEnd(',', ';', '.')).OrderByDescending(u => Regex.IsMatch(u, @"/v\d|/api|/openai|/chat/|/messages|/responses|/inference")).FirstOrDefault();
            if (url == null) return null;
            string Find(params string[] rx) => rx.Select(r => Regex.Match(text, r, RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
            var key = Find(@"Bearer\s+([A-Za-z0-9_\-.:/+=]{8,})", @"(?:x-api-key|api-key)\s*[:=]\s*[""']?([A-Za-z0-9_\-.:/+=]{8,})", @"[\w]*(?:api[_\-]?key|token)[""']?\s*[:=]\s*[""']?([A-Za-z0-9_\-.:/+=]{8,})");
            if (key != null && Regex.IsMatch(key, @"^(your|my|sk-\.|xxx|<|api[_-]?key|os\.|process\.|env)|\.\.\.|YOUR|_KEY$|API_KEY", RegexOptions.None)) key = null;   // «YOUR_API_KEY» — образец, а не ключ
            var model = Find(@"[""']?\bmodel(?:_name)?[""']?\s*[:=]\s*[""']([^""']{2,100})[""']", @"^\s*\w*MODEL\w*\s*=\s*([\w./:\-]+)", @"\bMODEL\w*\s*=\s*([\w./:\-]+)");
            var kind = Regex.IsMatch(url, "/messages$|api\\.anthropic\\.com|/anthropic") || Regex.IsMatch(text, "anthropic-version", RegexOptions.IgnoreCase) ? "anthropic" : Regex.IsMatch(url, "/responses$") || Regex.IsMatch(text, @"\.responses\.create") ? "responses" : null;
            var headers = Regex.IsMatch(text, @"[""'\s]api-key\s*:", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, "x-api-key|Bearer", RegexOptions.IgnoreCase) ? "api-key: {key}" : "";
            return new(url, key, model, kind, headers);
        }

        /// <summary>
        /// Свой сервер: сам находит верный адрес (забытое «/v1»), протокол и модель. Меняет сохранённого провайдера и возвращает, что узнал.
        /// Проверка — по настоящему короткому запросу: список моделей есть не у всех, а протокол по нему не виден.
        /// </summary>
        public static async Task<(bool Ok, string Say)> Detect(string key, CancellationToken ct, bool guess = true)
        {
            var p = Find(key) ?? throw new InvalidOperationException("Провайдера уже нет");
            var c = S.AiCustom.First(x => "c:" + x.Id == key);
            var root = c.BaseUrl;
            var bases = new List<string> { root };
            var path = Uri.TryCreate(root, UriKind.Absolute, out var u) ? u.AbsolutePath.TrimEnd('/') : "";
            if (!Regex.IsMatch(path, @"/v\d+\w*$") && !root.Contains('?')) { bases.Add(At(root, "/v1")); if (path == "") { bases.Add(At(root, "/api/v1")); bases.Add(At(root, "/openai/v1")); } }
            else if (Regex.IsMatch(path, @"/v\d+$") && !root.Contains('?')) bases.Add(Regex.Replace(root, @"/v\d+$", ""));

            // где отвечает список моделей — там почти наверняка и всё остальное; спрашиваем все адреса сразу
            var lists = await Task.WhenAll(bases.Select(async b =>
            {
                try { using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(15_000); return await ListModels(p with { BaseUrl = b, Kind = "openai" }).WaitAsync(t.Token); }
                catch (Exception e) when (!ct.IsCancellationRequested && e is InvalidOperationException or HttpRequestException or OperationCanceledException or JsonException) { return new List<string>(); }
            }));
            int best = Array.FindIndex(lists, l => l.Count > 0);
            if (best > 0) { var b = bases[best]; bases.RemoveAt(best); bases.Insert(0, b); }
            var known = best >= 0 ? lists[best] : new();
            var model = c.Model;
            if (string.IsNullOrWhiteSpace(model) || model == "default" && known.Count > 0 && !known.Contains("default")) model = ForChat(known).FirstOrDefault() ?? known.FirstOrDefault() ?? "default";

            string why = null;
            var kinds = !guess ? new[] { c.Kind } : new[] { c.Kind }.Concat(new[] { "openai", "responses", "anthropic" }).Distinct().ToArray();
            foreach (var b in bases)
                foreach (var kind in kinds)
                {
                    ct.ThrowIfCancellationRequested();
                    var (there, say) = await Knock(p with { BaseUrl = b, Kind = kind }, b, kind, model, ct);
                    if (say != null && (why == null || there)) why = say;
                    if (!there) { if (say == "нет связи") return (false, "Сервер не отвечает — проверь адрес и что он запущен"); continue; }
                    c.BaseUrl = b; c.Kind = kind; c.Model = model;
                    if (known.Count > 0) Ui(() => { Store.Data.AiModelCache[key] = known; Store.Data.AiModelCacheAt[key] = DateTime.Now; Store.SaveData(); });
                    Store.SaveSettings();
                    return (say == null, say);
                }
            c.Model = model;
            Store.SaveSettings();
            return (false, why ?? "По этому адресу нет ни одного известного протокола");
        }

        /// <summary>Есть ли по адресу этот протокол. Отказ по делу (ключ, модель, лимит) — тоже «есть»: сервер понял, о чём речь.</summary>
        static async Task<(bool There, string Say)> Knock(AiProvider p, string at, string kind, string model, CancellationToken ct)
        {
            var body = kind switch
            {
                "responses" => new JsonObject { ["model"] = model, ["input"] = "Ответь: да", ["store"] = false },
                "anthropic" => new JsonObject { ["model"] = model, ["max_tokens"] = 16, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Ответь: да" }) },
                _ => new JsonObject { ["model"] = model, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Ответь: да" }) },
            };
            var url = kind == "anthropic" ? At(Regex.Replace(at, "/v1$", ""), "/v1/messages") : At(at, kind == "responses" ? "/responses" : "/chat/completions");
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(45));
                using var req = Request(p, HttpMethod.Post, url, body.ToJsonString(Raw));
                if (kind == "anthropic") { req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01"); if (Key(p) is { Length: > 0 } key) req.Headers.TryAddWithoutValidation("x-api-key", key); }
                using var res = await Http.SendAsync(req, limit.Token);
                var text = await res.Content.ReadAsStringAsync(limit.Token);
                int code = (int)res.StatusCode;
                var json = Parsed(text);
                if (res.IsSuccessStatusCode) return (json != null && (json["choices"] ?? json["output"] ?? json["content"]) != null || text.Contains("data:"), null);
                bool about = json != null && Regex.IsMatch(text, "model", RegexOptions.IgnoreCase);
                if (code is 404 or 405 or 501) return (about && !Regex.IsMatch(text, "v1/responses|invalid url|unknown (url|path|endpoint)|no route", RegexOptions.IgnoreCase) && code == 404, Explain(p, code, text));
                return (json != null || code is 401 or 403 or 402 or 429, Explain(p, code, text));
            }
            catch (HttpRequestException) { return (false, "нет связи"); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (true, "Сервер принял запрос, но за 45 секунд не ответил"); }
        }

        // ------------------------------------------------------------------
        //  Полная проверка
        // ------------------------------------------------------------------

        const string RedSquare = "iVBORw0KGgoAAAANSUhEUgAAAGAAAABgCAIAAABt+uBvAAAAjklEQVR42u3QMQ0AAAgDsEmZf1VIwQEnV5MqaKblEAWCBAkSJEiQIEEIEiRIkCBBggQhSJAgQYIECRKEIEGCBAkSJEiQIAQJEiRIkCBBghAkSJAgQYIECUKQIEGCBAkSJEgQggQJEiRIkCBBCBIkSJAgQYIEIUiQIEGCBAkSJAhBggQJEiRIkCAECRL0F7QMbIJZSCdIEgAAAABJRU5ErkJggg==";

        /// <summary>Всё, чем пользуются чат, агент и Slipstream, — по одному короткому запросу на умение. Ничего на ПК не делает.</summary>
        public static async Task<List<AiCheck>> Probe(AiProvider p, Action<AiCheck> tell, CancellationToken ct)
        {
            var res = new List<AiCheck>();
            void Add(string name, string mark, string say) { var c = new AiCheck(name, mark, say); res.Add(c); tell?.Invoke(c); }
            double cost = 0; int tokens = 0;
            var tools = new[]
            {
                new AiTool("light_set", "Свет", "Включить или выключить свет в комнате", 1, McpServer.Schema(("room", "string", "комната", true), ("on", "boolean", "включить", true)), null),
                new AiTool("code_get", "Код", "Узнать секретный код по имени двери", 0, McpServer.Schema(("door", "string", "имя двери", true)), null),
            };
            async Task<(AiReply R, double First, double All, int Pieces, List<AiCall> Calls)> Go(List<AiMsg> msgs, bool act)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); double first = 0; int n = 0; var calls = new List<AiCall>();
                var r = await Talk(msgs, "Ты помощник. Отвечай кратко." + (act ? " Для действий вызывай инструменты." : ""), act ? tools : null, d => { if (d == "") return; if (n++ == 0) first = sw.Elapsed.TotalSeconds; }, c => { lock (calls) calls.Add(c); }, ct, p);
                cost += r.Cost; tokens += r.In + r.Out;
                return (r, first == 0 ? sw.Elapsed.TotalSeconds : first, sw.Elapsed.TotalSeconds, n, calls);
            }
            async Task Step(string name, Func<Task> f)
            {
                try { await f(); }
                catch (Exception e) when (!ct.IsCancellationRequested) { Add(name, "bad", I18n.T(e.Message)); }
            }
            static string T(string s) => I18n.T(s);
            await Step("Ответ", async () =>
            {
                var x = await Go(new() { new("user", "Сколько будет 17 + 25? Ответь только числом.") }, false);
                Add("Ответ", x.R.Text.Contains("42") ? "ok" : "bad", x.R.Text.Contains("42") ? $"{T("первое слово через")} {x.First:0.0} {T("с")}, {T("весь ответ")} — {x.All:0.0} {T("с")}" : T("ответила не то: ") + x.R.Text[..Math.Min(80, x.R.Text.Length)]);
            });
            if (res[0].Mark == "bad" && tokens == 0) return res;   // связи нет — остальное скажет то же самое
            await Step("Текст по мере письма", async () =>
            {
                var x = await Go(new() { new("user", "Перечисли словами числа от одного до пятнадцати через запятую.") }, false);
                Add("Текст по мере письма", x.Pieces > 2 ? "ok" : "no", x.Pieces > 2 ? $"{x.Pieces} {T("частей")}" : T("приходит целиком — работает, но выглядит медленнее"));
            });
            await Step("Действия", async () =>
            {
                var msgs = new List<AiMsg> { new("user", "Включи свет на кухне и выключи в спальне. Это два отдельных действия.") };
                var x = await Go(msgs, true);
                var good = x.Calls.Where(c => c.Name == "light_set" && !c.Broken).Select(c => JsonNode.Parse(AiAgent.Shape(tools[0].Schema, c.Args))).ToList();
                bool one = good.Any(a => a["room"]?.ToString() is { Length: > 0 } && a["on"] is JsonValue v && v.TryGetValue<bool>(out var _));
                Add("Действия", one ? "ok" : "bad", one ? T(NativeTools(p) ? "вызывает по правилам протокола" : "вызывает текстом, разбираем сами") : T("не вызвала инструмент — агент и Slipstream с этой моделью работать не будут"));
                if (one) Add("Два действия сразу", good.Count >= 2 ? "ok" : "no", T(good.Count >= 2 ? "да" : "по одному — чуть медленнее, но работает"));
            });
            await Step("Работа с результатом", async () =>
            {
                var call = new AiCall("call00001", "code_get", "{\"door\":\"северная\"}");
                var msgs = new List<AiMsg> { new("user", "Какой код у северной двери?"), new("assistant", "") { Calls = new() { call } }, new("tool", "Код: 7319") { CallId = call.Id, Tool = call.Name } };
                var x = await Go(msgs, true);
                bool ok = x.R.Text.Contains("7319");
                Add("Работа с результатом", ok ? "ok" : "bad", T(ok ? "прочитала результат и ответила" : "не увидела результат инструмента"));
            });
            await Step("Картинки", async () =>
            {
                if (p.Kind == "agent") { Add("Картинки", "no", T("не принимает — экран прочитаем словами")); return; }
                Sight(p, Model(p), true); await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);   // пробуем по-настоящему, что бы ни говорило имя
                var x = await Go(new() { new("user", "Какого цвета квадрат на картинке? Одно слово.") { Parts = new() { new("image", "image/png", Convert.FromBase64String(RedSquare), "(картинка: модель её не получила)") } } }, false);
                bool ok = Sees(p) && Regex.IsMatch(x.R.Text, "красн|червон|алый|red", RegexOptions.IgnoreCase);
                Sight(p, Model(p), ok);
                Add("Картинки", ok ? "ok" : "no", T(ok ? "видит" : "не видит — экран прочитаем словами"));
            });
            var price = Price(p);
            Add("Цена", "ok", T(price.Kind switch { "free" => "бесплатно", "plan" => "по подписке агента", "tier" => "бесплатный лимит, дальше платно", "paid" => "платно", _ => "неизвестна" }) + (price.Known ? $" · ${price.Rates[0]:0.###} / ${price.Rates[1]:0.###} {T("за млн токенов")}" : "") + $" · {T("проверка")}: {tokens:N0} {T("ток.")}" + (cost > 0 ? ", " + Money(cost) : ""));
            return res;
        }
    }
}
