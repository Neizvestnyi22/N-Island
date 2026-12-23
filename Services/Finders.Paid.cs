using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Платные источники Monid. Цена известна до запуска, на каждый запуск нужен ответ человека, за день нельзя потратить больше предела из настроек.</summary>
    public static partial class Finders
    {
        internal static string MonidOpen = "https://api.monid.ai/public/v1";
        static readonly SemaphoreSlim OnePaid = new(1);
        static readonly (string, string)[] NoAuth = Array.Empty<(string, string)>();

        /// <summary>Только источники, которые читают: ни звонков, ни сообщений, ни заполнения чужих форм.</summary>
        static async Task<JsonArray> Listed(string query, CancellationToken ct)
        {
            var (code, x) = await Post($"{MonidOpen}/endpoints?readonly=true&{query}", null, NoAuth, ct, HttpMethod.Get);
            Refused(code, x);
            return x?["items"] as JsonArray ?? new();
        }

        public static async Task<string> Catalog(string query, CancellationToken ct)
        {
            var all = await Listed("limit=12&q=" + Uri.EscapeDataString(query), ct);
            return all.Count == 0 ? "Такого источника нет" : string.Join("\n", all.Select(x => $"provider={x["provider"]} endpoint={x["endpoint"]} — {Cost(x["price"], 10).Say}. {x["displayDescription"]}"));
        }

        /// <summary>Сколько будет стоить: наибольшее из возможного, если цена зависит от параметров.</summary>
        internal static (double Most, string Say) Cost(JsonNode price, int count)
        {
            if (price is not JsonObject p) return (-1, I18n.T("цена неизвестна"));
            double A(JsonNode n) => Number(n?["value"]) ?? 0;
            string M(double d) => Ai.Money(d);
            double one = A(p["amount"]);
            switch ((string)p["type"])
            {
                case "PER_CALL": return (one, one == 0 ? I18n.T("бесплатно") : $"{M(one)} {I18n.T("за запуск")}");
                case "PER_RESULT": { double flat = A(p["flatFee"]); return (flat + one * count, $"{M(one)} {I18n.T("за результат")}" + (flat > 0 ? $" + {M(flat)}" : "")); }
                case "PER_UNIT": { double per = Math.Max(1, Number(p["per"]) ?? 1); return (one * Math.Ceiling(count / per), $"{M(one)} / {(per > 1 ? per + " " : "")}{p["unit"]}"); }
            }
            var inside = new[] { "variants", "tiers" }.SelectMany(k => (p[k] as JsonArray)?.Select(v => v?["price"]) ?? Array.Empty<JsonNode>()).Append(p["default"]).Where(v => v is JsonObject).Select(v => Cost(v, count).Most).Append(one).ToList();
            return (inside.Max(), $"{M(inside.Min())}–{M(inside.Max())}, {I18n.T("зависит от параметров")}");
        }

        public static async Task<string> Paid(string provider, string endpoint, JsonObject input, Func<string, string[], Task<string>> ask, CancellationToken ct)
        {
            var key = Key(S.MonidKey);
            if (key == "") throw new InvalidOperationException("Нужен ключ Monid: «Настройки → Плагины → Поиск и соцсети»");
            if (S.MonidDay <= 0) throw new InvalidOperationException("Платные источники выключены в настройках");
            var words = Regex.Replace(endpoint, @"[^\w]+", " ").Trim();
            var card = (await Listed($"limit=50&provider={Uri.EscapeDataString(provider)}&q={Uri.EscapeDataString(words)}", ct)).FirstOrDefault(x => (string)x["endpoint"] == endpoint && (string)x["provider"] == provider)
                ?? throw new InvalidOperationException("Такого источника нет среди тех, что только читают данные. Возьми адрес из monid_find");
            var auth = new[] { ("Authorization", "Bearer " + key) };
            var call = new JsonObject { ["provider"] = provider, ["endpoint"] = endpoint };
            if (input == null)
            {
                var (c, about) = await Post(MonidApi + "/inspect", call, auth, ct);
                Refused(c, about);
                var schema = Schema(about)?.ToJsonString(Ai.Raw) ?? "{}";
                return "Параметры источника (запусти ещё раз с input):\n" + (schema.Length > 5000 ? schema[..5000] : schema);
            }
            int count = input.Where(x => Regex.IsMatch(x.Key, "limit|count|max|num|size", RegexOptions.IgnoreCase)).Select(x => (int?)Number(x.Value)).FirstOrDefault(n => n > 0) ?? Math.Max(20, input.Select(x => (x.Value as JsonArray)?.Count ?? 0).DefaultIfEmpty(0).Max());
            var (most, say) = Cost(card["price"], count);
            if (most < 0) throw new InvalidOperationException("Monid не сообщил цену этого источника — не запускаю");
            // по одному: иначе два запуска сразу вместе перешагнут дневной предел
            await OnePaid.WaitAsync(ct);
            try
            {
                double spent = Ai.SpentBy("monid", 1).Cost;
                if (most > 0 && spent + most > S.MonidDay) throw new InvalidOperationException($"Запуск может стоить {Ai.Money(most)}, а предел на день — {Ai.Money(S.MonidDay)} (уже потрачено {Ai.Money(spent)}). Изменить: «Настройки → Плагины»");
                if (most > 0)
                {
                    var ans = await ask($"{I18n.T("Платный источник")} «{(string)card["displayName"] ?? endpoint}» · {say}. {I18n.T("Может стоить до")} {Ai.Money(most)}. {I18n.T("Запустить?")}", new[] { I18n.T("Да"), I18n.T("Нет") });
                    if (ans != I18n.T("Да") && !Reflex.Yes(ans ?? "")) return "Человек не разрешил платный запуск. Обойдись бесплатным поиском.";
                }
                call["input"] = input.DeepClone();
                double real = -1;
                try { return await Launch(call, auth, ct, x => real = x) ?? "Источник ничего не нашёл"; }
                finally { if (real != 0 && most > 0) Ai.Spend("monid", real > 0 ? real : most); }
            }
            finally { OnePaid.Release(); }
        }
    }
}
