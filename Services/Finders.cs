using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    /// <summary>Поиск для помощника: Exa (сразу отдаёт нужные куски страниц) и бесплатные данные соцсетей Monid.</summary>
    public static partial class Finders
    {
        static Settings S => Store.Settings;
        static readonly HttpClient Net = new(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
        internal static string ExaMcp = "https://mcp.exa.ai/mcp", ExaApi = "https://api.exa.ai/search", MonidApi = "https://api.monid.ai/v1";

        static string Key(string saved) => string.IsNullOrEmpty(saved) ? "" : Secret.Unprotect(saved) ?? "";
        public static bool HasSocial => !string.IsNullOrEmpty(S.MonidKey);

        static async Task<(int Code, JsonNode Body)> Post(string url, JsonObject body, (string Name, string Value)[] headers, CancellationToken ct, HttpMethod how = null)
        {
            using var req = new HttpRequestMessage(how ?? HttpMethod.Post, url);
            if (body != null) req.Content = new StringContent(body.ToJsonString(Ai.Raw), Encoding.UTF8, "application/json");
            req.Headers.Accept.ParseAdd("application/json"); req.Headers.Accept.ParseAdd("text/event-stream");
            foreach (var (n, v) in headers) if (!string.IsNullOrEmpty(v)) req.Headers.TryAddWithoutValidation(n, v);
            using var res = await Net.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (text.Contains("data:") && !text.TrimStart().StartsWith('{')) text = text.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l[5..].Trim()).LastOrDefault(l => l.StartsWith('{')) ?? "";
            JsonNode node = null; try { node = JsonNode.Parse(text); } catch (JsonException) { }
            return ((int)res.StatusCode, node);
        }

        // ---- Exa

        static DateTime _exaRest;
        internal static void ForgetRest() => _exaRest = default;

        /// <summary>Без ключа Exa отвечает с ограничением по частоте; исчерпали — четверть часа ищем обычным поиском. null — Exa сейчас не поможет.</summary>
        internal static async Task<List<AiAgent.Found>> Exa(string query, int count, CancellationToken ct)
        {
            if (S.WebFinder == "duck" || DateTime.UtcNow < _exaRest) return null;
            using var brake = CancellationTokenSource.CreateLinkedTokenSource(ct); brake.CancelAfter(9000);
            try
            {
                var key = Key(S.ExaKey);
                if (key != "")
                {
                    var (code, x) = await Post(ExaApi, new JsonObject { ["query"] = query, ["type"] = "auto", ["numResults"] = count, ["contents"] = new JsonObject { ["highlights"] = true } }, new[] { ("x-api-key", key) }, brake.Token);
                    if (code == 200 && x?["results"] is JsonArray all) return all.OfType<JsonObject>().Select(r => new AiAgent.Found((string)r["title"] ?? "", (string)r["url"] ?? "", string.Join("\n", (r["highlights"] as JsonArray)?.Select(h => (string)h) ?? Array.Empty<string>()))).Where(f => f.Url != "").ToList();
                    Log.Info("exa: " + code);
                }
                var (c, y) = await Post(ExaMcp, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "web_search_exa", ["arguments"] = new JsonObject { ["query"] = query, ["objective"] = query, ["numResults"] = count } } }, Array.Empty<(string, string)>(), brake.Token);
                var text = c == 200 && y?["result"] is JsonObject ok && (bool?)ok["isError"] != true ? string.Join("\n", (ok["content"] as JsonArray)?.Select(p => (string)p["text"]) ?? Array.Empty<string>()) : "";
                if (Blocks(text) is { Count: > 0 } res) return res;
                if (c != 200 || text == "") { Log.Info("exa: " + c); _exaRest = DateTime.UtcNow.AddMinutes(15); }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException && !ct.IsCancellationRequested) { ct.ThrowIfCancellationRequested(); Log.Info("exa: " + e.Message); _exaRest = DateTime.UtcNow.AddMinutes(3); }
            return null;
        }

        /// <summary>Ответ Exa — текст: «Title: … URL: … Highlights: …».</summary>
        internal static List<AiAgent.Found> Blocks(string text) => Regex.Matches(text ?? "", @"(?:^|\n)Title: ([^\n]*)\nURL: (\S+)\n(.*?)(?=\n+(?:-{3,}\n+)?Title: [^\n]*\nURL: |\s*$)", RegexOptions.Singleline)
            .Select(m => new AiAgent.Found(m.Groups[1].Value.Split('\n')[0].Trim(), m.Groups[2].Value, Tidy(Regex.Replace(m.Groups[3].Value, @"^(?:(?:Published|Author|Score): [^\n]*\n?)*(?:Highlights:|Text:)?\s*", "")))).ToList();

        static string Tidy(string s) => Regex.Replace(Regex.Replace(Regex.Replace(s, @"<[^>\n]{1,80}>", ""), @"[ \t]+", " "), @"\s*\n\s*(?:\n\s*)+", "\n").Trim();

        // ---- Monid: только бесплатные адреса

        static readonly Dictionary<string, string[]> Paths = new()
        {
            ["reddit"] = new[] { "search", "subreddit-posts", "post", "comments", "user" }, ["tiktok"] = new[] { "search", "profile", "videos", "video", "comments", "transcript" },
            ["youtube"] = new[] { "search", "video", "transcript", "comments", "channel", "channel-videos" }, ["instagram"] = new[] { "profile", "posts", "reels", "comments" }, ["linkedin"] = new[] { "search", "enrich" },
        };
        static readonly ConcurrentDictionary<string, JsonObject> Inputs = new();

        /// <summary>Действие словами модели → адрес.</summary>
        internal static string Path_(string site, string action)
        {
            site = (site ?? "").Trim().ToLowerInvariant(); action = (action ?? "").Trim().ToLowerInvariant().Replace('_', '-').Replace(' ', '-');
            if (!Paths.TryGetValue(site, out var all)) throw new InvalidOperationException("Есть: " + string.Join(", ", Paths.Keys));
            var a = all.Contains(action) ? action : action switch
            {
                "posts" or "feed" or "subreddit" => all.FirstOrDefault(x => x is "subreddit-posts" or "posts" or "videos" or "channel-videos"),
                "videos" => all.FirstOrDefault(x => x is "videos" or "channel-videos" or "reels"),
                "profile" or "user" or "channel" or "about" => all.FirstOrDefault(x => x is "profile" or "user" or "channel" or "enrich"),
                "subtitles" or "text" or "captions" => all.FirstOrDefault(x => x == "transcript"),
                "post" or "video" or "info" => all.FirstOrDefault(x => x is "post" or "video"),
                "" or "find" => all[0], _ => null,
            };
            return a == null ? throw new InvalidOperationException($"Для {site} есть: {string.Join(", ", all)}") : $"/free/{site}/{a}";
        }

        /// <summary>Параметры — по описанию, которое прислал сам Monid, а не по догадке.</summary>
        internal static JsonObject Fill(JsonObject props, IEnumerable<string> need, string what, int count, string period)
        {
            var o = new JsonObject();
            bool link = what.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            var name = Regex.Replace(link ? what.TrimEnd('/').Split('/')[^1] : what.Trim(), @"^(?:@|/?r/|/?u/)", "");
            foreach (var (k, v) in props)
            {
                var low = k.ToLowerInvariant();
                if (low is "query" or "q" or "keyword" or "keywords" or "search") o[k] = what;
                else if (low is "limit" or "count" or "maxresults") o[k] = Math.Clamp(count, 1, (int?)Number(v?["maximum"]) ?? 25);
                else if (low is "postedwithin" or "period") { if (period != "" && v?["enum"] is JsonArray e && e.Any(x => x?.ToString() == period)) o[k] = period; }
                else if (low.Contains("url") || low == "link") { if (link) o[k] = what; }
                else if (Regex.IsMatch(low, "username|handle|profile|channel|subreddit|^user$|author")) o[k] = Regex.IsMatch(low, "username|handle|subreddit") || !link ? name : what;
            }
            foreach (var k in need) if (!o.ContainsKey(k)) o[k] = Regex.IsMatch(k, "id$", RegexOptions.IgnoreCase) ? Regex.Match(what, @"(?:v=|/video/|/comments/|youtu\.be/|/shorts/)([\w-]+)") is { Success: true } m ? m.Groups[1].Value : name : what;
            // ссылка и имя одного и того же — достаточно ссылки, если имя не требуют
            if (o.Count > 1 && link && o.Any(x => x.Key.Contains("url", StringComparison.OrdinalIgnoreCase))) foreach (var k in o.Select(x => x.Key).Where(k => Regex.IsMatch(k, "username|handle|profile|channel$", RegexOptions.IgnoreCase) && !k.Contains("url", StringComparison.OrdinalIgnoreCase) && !need.Contains(k)).ToList()) o.Remove(k);
            return o;
        }
        static double? Number(JsonNode n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

        static JsonObject Schema(JsonNode n)
        {
            if (n is JsonArray list) return list.Select(Schema).FirstOrDefault(x => x != null);
            if (n is not JsonObject o) return null;
            // «body: {properties: …}» — внутри описание настоящих параметров
            if (o["properties"] is JsonObject p) return p.Select(x => x.Value).OfType<JsonObject>().Where(x => x["properties"] is JsonObject).Select(Schema).FirstOrDefault() ?? o;
            return new[] { "input", "inputSchema", "body", "schema" }.Select(k => Schema(o[k])).FirstOrDefault(x => x != null) ?? o.Where(x => x.Key is not ("output" or "outputSchema")).Select(x => Schema(x.Value)).FirstOrDefault(x => x != null);
        }

        public static async Task<string> Social(string site, string action, string what, int count, string period, CancellationToken ct)
        {
            var key = Key(S.MonidKey);
            if (key == "") throw new InvalidOperationException("Нужен бесплатный ключ Monid: «Настройки → Плагины → Поиск и соцсети»");
            if (what.Trim() == "") throw new InvalidOperationException("Что искать?");
            var path = Path_(site, action);
            var auth = new[] { ("Authorization", "Bearer " + key) };
            var ask = new JsonObject { ["provider"] = "sft", ["endpoint"] = path };
            if (!Inputs.TryGetValue(path, out var schema))
            {
                var (c, about) = await Post(MonidApi + "/inspect", (JsonObject)ask.DeepClone(), auth, ct);
                Refused(c, about);
                schema = Schema(about) ?? new JsonObject { ["properties"] = new JsonObject { [path.EndsWith("/search") ? "query" : "url"] = new JsonObject() } };
                Inputs[path] = schema;
            }
            ask["input"] = Fill((JsonObject)schema["properties"], (schema["required"] as JsonArray)?.Select(x => (string)x).ToList() ?? new List<string>(), what.Trim(), count, period);
            return await Launch(ask, auth, ct) ?? "Ничего не нашлось: попробуй другие слова или больший период.";
        }

        /// <summary>Запуск и ожидание: одни службы отвечают сразу, другие — через несколько секунд. null — пусто.</summary>
        static async Task<string> Launch(JsonObject ask, (string, string)[] auth, CancellationToken ct, Action<double> cost = null)
        {
            var (code, got) = await Post(MonidApi + "/run", ask, auth, ct);
            for (int i = 0; code == 202 && i < 20 && (string)got?["runId"] is { } id; i++)
            {
                await Task.Delay(1500, ct);
                (var c2, got) = await Post(MonidApi + "/runs/" + Uri.EscapeDataString(id), null, auth, ct, HttpMethod.Get);
                if (got?["runId"] == null && got is JsonObject g) g["runId"] = id;
                if ((string)got?["status"] is "COMPLETED") { code = 200; break; }
                if ((string)got?["status"] is "FAILED" or "BLOCKED" or "STOPPED" or "TIMED_OUT") throw new InvalidOperationException("Monid не смог получить данные: " + ((string)got["reason"] ?? "попробуй позже"));
            }
            if (got?["price"]?["actualCost"] is JsonObject real && Number(real["value"]) is { } micro) cost?.Invoke((string)real["unit"] == "MICRO_DOLLAR" ? micro / 1e6 : micro);
            else if (code is 400 or 401 or 402 or 403 or 429) cost?.Invoke(0);   // не запускали — и не платили
            if (code == 404) return null;
            Refused(code, got);
            var text = (Lean(got?["output"] ?? got) ?? new JsonObject()).ToJsonString(Ai.Raw);
            return text.Length > 9000 ? text[..9000] + "…" : text;
        }

        static void Refused(int code, JsonNode body)
        {
            if (code is >= 200 and < 300) return;
            var why = (string)body?["message"] ?? "";
            throw new InvalidOperationException(code switch
            {
                401 or 403 => "Monid не принял ключ — проверь его в «Настройки → Плагины»",
                429 or 402 => "Лимит Monid исчерпан или на счету нет денег. Бесплатно — 50 запросов в час и 200 в день",
                _ => $"Monid ответил {code}" + (why == "" ? "" : ": " + (why.Length > 200 ? why[..200] : why)),
            });
        }

        /// <summary>Картинки, пустые поля и служебные номера модели не нужны — только токены тратят.</summary>
        static JsonNode Lean(JsonNode n) => n switch
        {
            JsonObject o => new JsonObject(o.Where(x => x.Value != null && !Regex.IsMatch(x.Key, "thumbnail|avatar|cover|image|cursor", RegexOptions.IgnoreCase)).Select(x => KeyValuePair.Create(x.Key, Lean(x.Value)))),
            JsonArray a => new JsonArray(a.Select(Lean).ToArray()),
            JsonValue v when v.TryGetValue<string>(out var s) && s.Length > 700 => JsonValue.Create(s[..700] + "…"),
            _ => n?.DeepClone(),
        };
    }
}
