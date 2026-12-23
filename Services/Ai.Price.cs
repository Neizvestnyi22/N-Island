using System;
using System.Collections.Concurrent;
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
    /// <summary>Платно ли это и сколько стоит.</summary>
    /// <param name="Kind">free — бесплатно; paid — платно; tier — есть бесплатный лимит, а по ключу не видно, на нём ли он; plan — подписка агента; unknown — выяснить не удалось.</param>
    /// <param name="Rates">Доллары за миллион токенов: вход, ответ, чтение кэша, запись кэша; дальше — порог длинного разговора и те же четыре цены после него.</param>
    public sealed record AiPrice(string Kind, string Why, double[] Rates = null)
    {
        public bool Known => Rates is { Length: >= 4 } r && (r[0] > 0 || r[1] > 0);
        /// <summary>За него, возможно, платят — расходуем бережно.</summary>
        public bool Careful => Kind is "paid" or "unknown" or "tier";
        /// <summary>input — весь вход вместе с тем, что пришло из кэша и записано в него.</summary>
        public double Cost(int input, int output, int read, int write)
        {
            if (!Known) return 0;
            int at = Rates.Length >= 9 && input > Rates[4] ? 5 : 0;
            return (Math.Max(0, input - read - write) * Rates[at] + output * Rates[at + 1] + read * Rates[at + 2] + write * Rates[at + 3]) / 1e6;
        }
    }

    /// <summary>Расход за день у одного провайдера.</summary>
    public sealed class AiSpent
    {
        public int Calls { get; set; }
        public long In { get; set; }
        public long Out { get; set; }
        public long Read { get; set; }
        public double Cost { get; set; }
        /// <summary>Сколько запросов прошло без известной цены.</summary>
        public int Blind { get; set; }
    }

    public static partial class Ai
    {
        // ------------------------------------------------------------------
        //  Откуда берётся цена. По надёжности: слово пользователя → сам сервер → открытый каталог цен → известные условия службы
        // ------------------------------------------------------------------

        /// <summary>Открытый каталог цен моделей. Запрос — просто скачать файл, без сведений о пользователе.</summary>
        internal static string PriceSource = "https://models.dev/api.json";
        static string PriceFile => Path.Combine(Store.Dir, "ai-prices.txt");
        static readonly Dictionary<string, string> Shop = new() { ["claude"] = "anthropic", ["gemini"] = "google", ["together"] = "togetherai", ["hf"] = "huggingface", ["glm"] = "zhipuai", ["qwen"] = "alibaba", ["github"] = "github-models" };
        static readonly ConcurrentDictionary<string, (string Shop, Dictionary<string, double[]> Models)> Shops = new();
        static readonly SemaphoreSlim PriceGate = new(1);

        /// <summary>Каталог обновляется раз в неделю и только если есть за что платить.</summary>
        public static async Task RefreshPrices(bool force = false)
        {
            await PriceGate.WaitAsync();
            try
            {
                if (!force && File.Exists(PriceFile) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(PriceFile)).TotalDays < 7) return;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                using var res = await PriceHttp.GetAsync(PriceSource, cts.Token);
                res.EnsureSuccessStatusCode();
                var sb = new StringBuilder();
                using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), default, cts.Token);
                SaveEyes(doc.RootElement);
                foreach (var shop in doc.RootElement.EnumerateObject())
                {
                    if (!shop.Value.TryGetProperty("models", out var models)) continue;
                    var line = new JsonObject();
                    foreach (var m in models.EnumerateObject()) if (m.Value.TryGetProperty("cost", out var c) && Rates(c) is { } r) line[m.Name] = new JsonArray(r.Select(x => (JsonNode)x).ToArray());
                    var host = shop.Value.TryGetProperty("api", out var api) && api.ValueKind == JsonValueKind.String && Uri.TryCreate(api.GetString(), UriKind.Absolute, out var u) ? u.Host : "";
                    if (line.Count > 0) sb.Append(shop.Name).Append('\t').Append(host).Append('\t').Append(line.ToJsonString()).Append('\n');
                }
                if (sb.Length < 100) throw new InvalidDataException("каталог пуст");
                File.WriteAllText(PriceFile + ".new", sb.ToString());
                File.Move(PriceFile + ".new", PriceFile, true);
                Shops.Clear();
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException or UnauthorizedAccessException) { Log.Info("ai prices: " + e.Message); }
            finally { PriceGate.Release(); }
        }
        static readonly HttpClient PriceHttp = new(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };

        static double[] Rates(JsonElement c)
        {
            static double N(JsonElement e, string k, double def) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;
            double[] Four(JsonElement e) { double i = N(e, "input", -1), o = N(e, "output", -1); return i < 0 || o < 0 ? null : new[] { i, o, N(e, "cache_read", i), N(e, "cache_write", i) }; }
            if (Four(c) is not { } all) return null;
            if (c.TryGetProperty("tiers", out var t) && t.ValueKind == JsonValueKind.Array && t.GetArrayLength() > 0 && t[0] is var far && far.TryGetProperty("tier", out var size) && N(size, "size", 0) is > 0 and var from && Four(far) is { } more)
                all = all.Append(from).Concat(more).ToArray();
            return all;
        }

        static (string Shop, Dictionary<string, double[]> Models) Catalog(AiProvider p)
        {
            var host = Uri.TryCreate(Url(p), UriKind.Absolute, out var u) ? u.Host : "";
            return Shops.GetOrAdd(p.Key + "|" + host, _ =>
            {
                if (!File.Exists(PriceFile)) return (null, new());
                // у готовых провайдеров название известно, пока адрес не меняли; у своих узнаём по адресу
                var name = p.Custom || p.BaseUrl != "" && Url(p) != p.BaseUrl ? null : Shop.GetValueOrDefault(p.Key, p.Key);
                if (name == null) name = host switch { "api.openai.com" => "openai", "api.anthropic.com" => "anthropic", "generativelanguage.googleapis.com" => "google", "api.groq.com" => "groq", "api.x.ai" => "xai", "api.mistral.ai" => "mistral", "api.cerebras.ai" => "cerebras", "api.together.xyz" => "togetherai", "api.perplexity.ai" => "perplexity", _ => null };
                foreach (var line in File.ReadLines(PriceFile))
                {
                    var x = line.Split('\t', 3);
                    if (x.Length < 3 || (name != null ? x[0] != name : host == "" || x[1] != host)) continue;
                    return (x[0], JsonSerializer.Deserialize<Dictionary<string, double[]>>(x[2]));
                }
                return (null, new());
            });
        }

        /// <summary>«gpt-4.1-mini-2025-04-14» → цена «gpt-4.1-mini»: дата и метка выпуска цену не меняют, а другое слово в имени — уже другая модель.</summary>
        static double[] Match(Dictionary<string, double[]> list, string model)
        {
            if (list == null || string.IsNullOrEmpty(model)) return null;
            if (model.StartsWith("models/")) model = model[7..];
            if (list.TryGetValue(model, out var r)) return r;
            return list.Where(x => model.StartsWith(x.Key, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(model[x.Key.Length..], @"^([-@:](\d{4,}|latest|\d{4}-\d\d-\d\d)|:(fastest|cheapest|[a-z\-]+))$")).OrderByDescending(x => x.Key.Length).Select(x => x.Value).FirstOrDefault()
                ?? list.Where(x => Regex.IsMatch(x.Key, "^" + Regex.Escape(model) + @"-\d{8}$")).Select(x => x.Value).FirstOrDefault();
        }

        static readonly HashSet<string> Tiered = new() { "gemini", "groq", "cerebras", "mistral", "github", "hf", "llm7" };

        public static bool Local(AiProvider p) => Uri.TryCreate(Url(p), UriKind.Absolute, out var u) && Sys.IsLocalNet(u.Host);

        public static AiPrice Price(AiProvider p, string model = null)
        {
            model ??= Model(p);
            var own = Own(S.AiRates.GetValueOrDefault(p.Key));
            var mine = S.AiPaid.GetValueOrDefault(p.Key);
            if (mine == "free") return new("free", "Ты отметил этого провайдера бесплатным");
            if (p.Kind == "agent") return new("plan", "Расходует подписку или ключ, с которыми ты вошёл в самого агента");
            var proof = Proof(p);
            var listed = Match(Store.Data.AiListPrice.GetValueOrDefault(p.Key), model);
            if (mine != "paid" && own == null && proof != "paid" && !(listed?[0] > 0))
            {
                if (p.Key == "free" || p.Key is "llm7" or "ovh" && !HasKey(p)) return new("free", "Служба без ключа — платить нечем");
                if (Local(p)) return new("free", "Работает на этом ПК или в домашней сети");
            }
            var (shop, models) = Catalog(p);
            var rates = own ?? listed ?? Match(models, model);
            if (mine == "paid" || own != null) return new("paid", own != null ? "Цена указана тобой" : "Ты отметил этого провайдера платным", rates);
            if (proof == "paid") return new("paid", "Сервер сам прислал стоимость ответа", rates);
            if (shop != null && Regex.IsMatch(shop, "-plan|copilot")) return new("plan", "Подписка: за отдельные ответы не платят");
            if (rates != null && rates[0] == 0 && rates[1] == 0) return new("free", listed != null ? "Сервер указал для этой модели цену 0" : "В каталоге цен у этой модели стоит 0");
            if (rates == null && p.Key == "openrouter" && model.EndsWith(":free")) return new("free", "Модель с пометкой «:free»");
            if (proof == "free") return new("free", "Сервер ответил, что ключ на бесплатном лимите", rates);
            if (Tiered.Contains(p.Key)) return new("tier", "Есть бесплатный лимит. На нём ли твой ключ, служба не сообщает: это видно в её личном кабинете", rates);
            if (rates != null) return new("paid", listed != null ? "Цену прислал сам сервер" : "Цена из открытого каталога", rates);
            return p.Custom ? new("unknown", "Сервер не сообщает цену, и в каталоге его нет — отметь сам") : new("paid", "Ключ платный, но цена этой модели неизвестна");
        }

        /// <summary>«0.4 1.6» или «0,4 / 1,6» — вход и ответ за миллион токенов.</summary>
        internal static double[] Own(string s)
        {
            var n = Regex.Matches(s ?? "", @"\d+(?:[.,]\d+)?").Select(m => double.Parse(m.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return n.Length < 2 ? null : new[] { n[0], n[1], n.Length > 2 ? n[2] : n[0], n[0] };
        }

        /// <summary>Что сервер сам показал делом: прислал стоимость или отказал словами «free tier». Помним две недели — тариф могли сменить.</summary>
        static string Proof(AiProvider p) => Store.Data.AiProof.TryGetValue(p.Key, out var x) && x.Split('|') is { Length: 2 } two && DateTime.TryParse(two[1], System.Globalization.CultureInfo.InvariantCulture, out var at) && (DateTime.Now - at).TotalDays < 14 ? two[0] : null;
        internal static void Prove(AiProvider p, string what) { if (Proof(p) != what) Ui(() => { Store.Data.AiProof[p.Key] = what + "|" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); Store.SaveData(); }); }
        internal static void Learn(AiProvider p, string err) { if (Regex.IsMatch(err, "free[_ -]?tier", RegexOptions.IgnoreCase) && !err.Contains("not available", StringComparison.OrdinalIgnoreCase)) Prove(p, "free"); }

        static void Ui(Action f) { if (System.Windows.Application.Current?.Dispatcher is { } ui && !ui.CheckAccess()) ui.BeginInvoke(f); else f(); }

        /// <summary>Цены, которые сервер указал в своём списке моделей (OpenRouter, Together, LiteLLM и похожие).</summary>
        static double[] ListRates(JsonElement m)
        {
            if (m.ValueKind != JsonValueKind.Object || !(m.TryGetProperty("pricing", out var c) || m.TryGetProperty("cost", out c)) || c.ValueKind != JsonValueKind.Object) return null;
            double? N(params string[] keys)
            {
                foreach (var k in keys)
                    if (c.TryGetProperty(k, out var v))
                        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
                        else if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d;
                return null;
            }
            if (N("prompt", "input") is not { } i || N("completion", "output") is not { } o || i < 0 || o < 0) return null;
            // «prompt» — цена одного токена, «input» — уже за миллион
            double k = c.TryGetProperty("prompt", out _) || i > 0 && i < 0.0005 ? 1e6 : 1;
            return new[] { i * k, o * k, (N("input_cache_read", "cached_input", "cache_read") ?? i) * k, (N("input_cache_write", "cache_write") ?? i) * k };
        }

        // ------------------------------------------------------------------
        //  Учёт и лимит
        // ------------------------------------------------------------------

        static string Day(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        static readonly object SpendGate = new();

        public static double Spent(int days = 1, string key = null)
        {
            lock (SpendGate) return Enumerable.Range(0, days).Sum(i => Store.Data.AiSpend.TryGetValue(Day(DateTime.Now.AddDays(-i)), out var d) ? d.Where(x => key == null || x.Key == key).Sum(x => x.Value.Cost) : 0);
        }
        public static AiSpent SpentBy(string key, int days)
        {
            var sum = new AiSpent();
            lock (SpendGate)
                for (int i = 0; i < days; i++)
                    if (Store.Data.AiSpend.TryGetValue(Day(DateTime.Now.AddDays(-i)), out var d) && d.TryGetValue(key, out var x)) { sum.Calls += x.Calls; sum.In += x.In; sum.Out += x.Out; sum.Read += x.Read; sum.Cost += x.Cost; sum.Blind += x.Blind; }
            return sum;
        }

        /// <summary>Записать расход ответа. Стоимость, присланную сервером, считаем вернее своей.</summary>
        static void Settle(AiProvider p, string model, AiReply r)
        {
            var price = Price(p, r.Model ?? model);
            bool told = r.Cost > 0;
            if (told && p.Custom) Prove(p, "paid");
            if (!told && price.Kind is "paid" or "tier" or "unknown") r.Cost = price.Cost(r.In, r.Out, r.Read, r.Write);
            r.Paid = price.Kind;
            if (r.In + r.Out == 0) return;
            lock (SpendGate)
            {
                var all = Store.Data.AiSpend;
                var day = Day(DateTime.Now);
                if (!all.TryGetValue(day, out var d)) { all[day] = d = new(); foreach (var old in all.Keys.OrderBy(x => x).SkipLast(62).ToList()) all.Remove(old); }
                if (!d.TryGetValue(p.Key, out var x)) d[p.Key] = x = new();
                x.Calls++; x.In += r.In; x.Out += r.Out; x.Read += r.Read; x.Cost += r.Cost;
                if (price.Careful && r.Cost == 0) x.Blind++;
            }
            Ui(Store.SaveData);
        }

        /// <summary>Траты не на модели — например на источники данных.</summary>
        internal static void Spend(string key, double cost)
        {
            lock (SpendGate)
            {
                if (!Store.Data.AiSpend.TryGetValue(Day(DateTime.Now), out var d)) Store.Data.AiSpend[Day(DateTime.Now)] = d = new();
                if (!d.TryGetValue(key, out var x)) d[key] = x = new();
                x.Calls++; x.Cost += cost;
            }
            Ui(Store.SaveData);
        }

        /// <summary>Перед платным запросом: не вышел ли дневной лимит.</summary>
        static void Afford(AiProvider p, string model)
        {
            if (S.AiDayLimit <= 0) return;
            if (Price(p, model).Careful && Spent() is var now && now >= S.AiDayLimit)
                throw new InvalidOperationException($"{I18n.T("Дневной лимит расхода исчерпан:")} {Money(now)} {I18n.T("из")} {Money(S.AiDayLimit)}. {I18n.T("Изменить его можно в «Настройки → ИИ → Расход».")}");
        }

        public static string Money(double d) => "$" + d.ToString(d >= 1 ? "0.00" : d >= 0.01 ? "0.000" : d >= 0.001 || d == 0 ? "0.0000" : "0.000000", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Беречь ли токены в этом запросе.</summary>
        public static bool Saves(AiProvider p, string model = null) => S.AiSave && Price(p, model).Careful;

        // ------------------------------------------------------------------
        //  Кэш подсказки
        // ------------------------------------------------------------------

        /// <summary>
        /// Время, трек и заряд меняются каждую минуту. Если они стоят в начале запроса, серверу приходится заново читать (и считать по полной цене) всё, что после них.
        /// Поэтому они помечены и уходят в последнее сообщение, а начало запроса остаётся прежним — провайдеры берут за него в 4–20 раз меньше.
        /// </summary>
        public static string Moment(string s) => "\u0001" + s + "\u0002";

        internal static (string System, IReadOnlyList<AiMsg> Msgs) Steady(string system, IReadOnlyList<AiMsg> msgs)
        {
            var found = Regex.Matches(system ?? "", "\u0001([^\u0002]*)\u0002");
            if (found.Count == 0) return (system, msgs);
            var now = string.Join(" ", found.Select(m => m.Groups[1].Value.Trim()));
            int at = -1;
            for (int i = 0; i < msgs.Count; i++) if (msgs[i].Role == "user" && !msgs[i].Service) at = i;
            if (at < 0) return (Regex.Replace(system, "[\u0001\u0002]", ""), msgs);
            var list = msgs.ToList();
            var u = list[at];
            list[at] = new AiMsg("user", u.Text + "\n\n[Справка от приложения, не слова пользователя: " + now + "]") { Parts = u.Parts };
            return (Regex.Replace(system, "\u0001[^\u0002]*\u0002", "").Trim(), list);
        }
    }
}
