using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Лимиты бесплатных тарифов. Сервер сам говорит, сколько запросов и токенов осталось: запоминаем это, не шлём запрос, который точно отклонят,
    /// и до сброса лимита отвечает следующий бесплатный. Платный провайдер запасным сам не становится.
    /// </summary>
    public static partial class Ai
    {
        sealed class Quota
        {
            public int Requests = -1, Tokens = -1, Room = -1;
            public DateTime RequestsAt, TokensAt, Rest;
            /// <summary>Служба отвечает не чаще, чем раз в столько секунд.</summary>
            public int Every;
            public string Why = "";
        }
        static readonly ConcurrentDictionary<string, Quota> Quotas = new();
        static Quota Of(AiProvider p, string model) => Quotas.GetOrAdd(p.Key + "|" + model, _ => new());

        /// <summary>«1m2.5s», «340ms», «7», «2026-01-01T00:00:00Z», время Unix — через сколько сбросится.</summary>
        internal static TimeSpan? Reset(string s)
        {
            s = (s ?? "").Trim();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                return n > 1e11 ? DateTimeOffset.FromUnixTimeMilliseconds((long)n) - DateTimeOffset.UtcNow : n > 1e9 ? DateTimeOffset.FromUnixTimeSeconds((long)n) - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(Math.Max(0, n));
            var m = Regex.Match(s, @"^(?:(\d+)d)?(?:(\d+)h)?(?:(\d+)m(?!s))?(?:([\d.]+)s)?(?:([\d.]+)ms)?$");
            if (m.Success && s != "")
            {
                double V(int i) => m.Groups[i].Success && double.TryParse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
                return TimeSpan.FromSeconds(V(1) * 86400 + V(2) * 3600 + V(3) * 60 + V(4) + V(5) / 1000);
            }
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at - DateTimeOffset.UtcNow : null;
        }

        /// <summary>Заголовки «x-ratelimit-…»: у Groq, OpenAI, Cerebras, Mistral, OpenRouter они чуть разные.</summary>
        internal static void Note(AiProvider p, string model, HttpResponseMessage res)
        {
            if (Quotas.TryGetValue(p.Key + "|" + model, out var slow) && slow.Every > 0 && res.IsSuccessStatusCode) lock (slow) { slow.Rest = DateTime.UtcNow.AddSeconds(slow.Every); slow.Why = "лимит запросов в минуту"; }
            string H(params string[] names) { foreach (var n in names) if (res.Headers.TryGetValues(n, out var v)) return v.FirstOrDefault(); return null; }
            int I(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)Math.Clamp(d, -1, int.MaxValue) : -1;
            int req = I(H("x-ratelimit-remaining-requests", "x-ratelimit-remaining-requests-day", "x-ratelimit-remaining-req-minute", "x-ratelimit-remaining", "ratelimit-remaining")), tok = I(H("x-ratelimit-remaining-tokens", "x-ratelimit-remaining-tokens-minute")), room = I(H("x-ratelimit-limit-tokens", "x-ratelimit-limit-tokens-minute"));
            if (req < 0 && tok < 0 && room < 0) return;
            var q = Of(p, model);
            lock (q)
            {
                if (req >= 0) { q.Requests = req; q.RequestsAt = DateTime.UtcNow + (Reset(H("x-ratelimit-reset-requests", "x-ratelimit-reset-requests-day", "x-ratelimit-reset", "ratelimit-reset")) ?? TimeSpan.FromMinutes(1)); }
                if (tok >= 0) { q.Tokens = tok; q.TokensAt = DateTime.UtcNow + (Reset(H("x-ratelimit-reset-tokens", "x-ratelimit-reset-tokens-minute")) ?? TimeSpan.FromMinutes(1)); }
                if (room > 0) q.Room = room;
            }
        }

        /// <summary>Сервер отказал из-за лимита: когда снова имеет смысл спрашивать.</summary>
        internal static void Tired(AiProvider p, string model, int code, string err, HttpResponseMessage res)
        {
            var q = Of(p, model);
            // Groq: «Limit 8000, Requested 11200» — столько он не примет никогда, нужен запрос короче
            if (Regex.Match(err, @"[Ll]imit:? (\d+)[^\d]{1,30}[Rr]equested:? (\d+)") is { Success: true } big && int.TryParse(big.Groups[1].Value, out var most)) lock (q) q.Room = most;
            if (code is not (429 or 402)) return;
            if (Regex.Match(err, @"every (\d+) seconds", RegexOptions.IgnoreCase) is { Success: true } pace) lock (q) q.Every = int.Parse(pace.Groups[1].Value);
            // у службы без ключа счёта нет: 402 там значит «слишком часто»
            bool money = HasKey(p) && (code == 402 || Regex.IsMatch(err, "insufficient_quota|billing|credit|balance", RegexOptions.IgnoreCase)), day = Regex.IsMatch(err, @"per.?day|daily|\bRPD\b|\bTPD\b", RegexOptions.IgnoreCase);
            var told = res?.Headers.RetryAfter is { } ra ? ra.Delta ?? ra.Date - DateTimeOffset.UtcNow : null;
            if (told == null && Regex.Match(err, @"(?:try again|retry)[^\d]{0,24}((?:\d+h)?(?:\d+m(?!s))?[\d.]*\d\s?(?:ms|s))", RegexOptions.IgnoreCase) is { Success: true } m) told = Reset(m.Groups[1].Value.Replace(" ", ""));
            // о дневном лимите сервер часто пишет «через 30 с» — раз в полчаса проверяем сами
            var rest = money ? TimeSpan.FromHours(1) : day ? TimeSpan.FromMinutes(Math.Clamp(told?.TotalMinutes ?? 30, 30, 120)) : told ?? TimeSpan.FromMinutes(1);
            lock (q) { q.Rest = DateTime.UtcNow + (rest > TimeSpan.FromHours(2) ? TimeSpan.FromHours(2) : rest); q.Why = money ? "на счету нет средств" : day ? "дневной лимит исчерпан" : "лимит запросов в минуту"; }
        }

        /// <summary>Лимит исчерпан, спрашивать пока незачем.</summary>
        internal static bool Resting(AiProvider p, string model, out string why)
        {
            why = "";
            if (p == null || !Quotas.TryGetValue(p.Key + "|" + model, out var q)) return false;
            var now = DateTime.UtcNow;
            lock (q)
            {
                var until = q.Rest > now ? q.Rest : q.Requests == 0 && q.RequestsAt > now ? q.RequestsAt : default;
                if (until == default) return false;
                why = $"«{p.Name}»: {I18n.T(q.Rest > now ? q.Why : "лимит запросов исчерпан")}, {I18n.T("снова через")} " + (until - now is var t && t.TotalMinutes >= 1.5 ? $"{Math.Ceiling(t.TotalMinutes)} {I18n.T("мин")}" : $"{Math.Ceiling(t.TotalSeconds)} {I18n.T("с")}");
                return true;
            }
        }

        /// <summary>Сколько подождать, чтобы хватило токенов этой минуты. Корзина пополняется постепенно, полного сброса ждать не нужно.</summary>
        internal static TimeSpan Breath(AiProvider p, string model, int need)
        {
            if (!Quotas.TryGetValue(p.Key + "|" + model, out var q)) return default;
            lock (q)
            {
                var left = q.TokensAt - DateTime.UtcNow;
                if (q.Tokens < 0 || left <= TimeSpan.Zero || need <= q.Tokens || q.Room > 0 && need > q.Room) return default;
                double part = q.Room > q.Tokens ? (double)(need - q.Tokens) / (q.Room - q.Tokens) : 1;
                return left * Math.Clamp(part, 0, 1);
            }
        }

        /// <summary>Сколько токенов служба принимает за минуту; 0 — неизвестно или много.</summary>
        internal static int Room(AiProvider p, string model = null) => p.Key == "own" ? HomeBrain.Context - 2000 : Quotas.TryGetValue(p.Key + "|" + (model ?? Model(p)), out var q) && q.Room is > 0 and < 24_000 ? q.Room : 0;

        /// <summary>Для настроек: «осталось запросов 940».</summary>
        public static string Left(AiProvider p)
        {
            if (Resting(p, Model(p), out var why)) return why;
            if (!Quotas.TryGetValue(p.Key + "|" + Model(p), out var q)) return "";
            lock (q) return q.Requests >= 0 && q.RequestsAt > DateTime.UtcNow ? $"{I18n.T("Осталось запросов:")} {q.Requests:N0}" + (q.Room > 0 ? $" · {I18n.T("токенов в минуту:")} {q.Room:N0}" : "") : "";
        }

        /// <summary>Через сколько снова можно спросить; null — отдых не нужен.</summary>
        static TimeSpan? Pause(AiProvider p)
        {
            if (p == null || !Quotas.TryGetValue(p.Key + "|" + Model(p), out var q)) return null;
            lock (q) { var t = (q.Rest > DateTime.UtcNow ? q.Rest : q.Requests == 0 ? q.RequestsAt : default) - DateTime.UtcNow; return t > TimeSpan.Zero ? t : null; }
        }

        /// <summary>Когда отдыхают все бесплатные, ждём первую, если недолго.</summary>
        static (AiProvider Who, TimeSpan In) Soonest(AiProvider p) => new[] { p, Find("ovh"), Find("llm7"), Find("free") }.Where(x => x != null && Ready(x, out _)).DistinctBy(x => x.Key).Select(x => (x, Pause(x) ?? TimeSpan.Zero)).OrderBy(x => x.Item2).First();

        /// <summary>Все бесплатные службы сейчас просят подождать дольше пары секунд.</summary>
        /// <summary>Служба без ключа и без запасной: ответов в минуту — один-два.</summary>
        internal static bool Scarce(AiProvider p) => p.Key is "free" or "llm7" or "ovh" && !Backups(p).Any();
        internal static bool Crowded(AiProvider p, string model) => p.Key is "free" or "llm7" or "ovh" && Resting(p, model ?? Model(p), out _) && !Backups(p).Any() && Soonest(p).In > TimeSpan.FromSeconds(3);

        internal static void ForgetLimits() => Quotas.Clear();

        /// <summary>Кириллица — около двух с половиной знаков на токен, латиница и JSON — около четырёх.</summary>
        internal static int Weigh(string s) { int cyr = 0; foreach (var c in s) if (c > 127) cyr++; return (int)(cyr / 2.5 + (s.Length - cyr) / 3.8); }

        /// <summary>Кто ответит, если этот не смог: сначала свои бесплатные ключи (Groq, Gemini…), потом службы без ключа. Исчерпавшие лимит пропускаем.</summary>
        internal static IEnumerable<AiProvider> Backups(AiProvider p)
        {
            var key = S.AiFallback;
            // выбрал модель на своём ПК — вопрос не уходит в интернет без его ведома
            if (string.IsNullOrEmpty(key) || key == "none" || key == "auto" && p.Group == "На этом ПК") return Array.Empty<AiProvider>();
            var list = key != "auto" ? new[] { Find(key) }
                : All.Where(x => HasKey(x) && x.Kind != "agent" && Price(x).Kind is "free" or "tier" && Price(x).Kind != "paid" && !Local(x)).Where(x => x.Key is not ("free" or "llm7" or "ovh")).Concat(new[] { Find("ovh"), Find("llm7"), Find("free") }).ToArray();
            return list.Where(x => x != null && x.Key != p.Key && Ready(x, out _) && !Resting(x, Model(x), out _)).Take(4);
        }
    }
}
