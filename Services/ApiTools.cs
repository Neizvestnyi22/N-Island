using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Инструменты на открытых API (без ключей) и локальные утилиты.</summary>
    public static class ApiTools
    {
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static ApiTools() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"NIsland/{AppInfo.Version} (+https://github.com/Neizvestnyi22/N-Island)");

        const string SpeedUrl = "https://speed.cloudflare.com/";
        static readonly SemaphoreSlim SpeedGate = new(1, 1);

        /// <summary>
        /// Скорость интернета через Cloudflare: задержка (по уже открытому соединению, иначе в неё попадает рукопожатие TLS), загрузка в четыре потока
        /// и отдача в два. Каждая часть — не дольше восьми секунд, трафик — не больше 50 + 12 МБ.
        /// </summary>
        public static async Task<string> SpeedTest()
        {
            if (!await SpeedGate.WaitAsync(0)) return "Замер уже идёт — подожди несколько секунд";
            try
            {
                async Task<double> Ping()
                {
                    var t = Stopwatch.StartNew();
                    using var r = await Http.GetAsync(SpeedUrl + "__down?bytes=0");
                    if ((int)r.StatusCode == 429) throw new InvalidOperationException("Сервер замера просит подождать — попробуй через пару минут");
                    r.EnsureSuccessStatusCode();
                    return t.Elapsed.TotalMilliseconds;
                }
                await Ping();   // первое соединение — разогрев
                var pings = new List<double>();
                for (int i = 0; i < 5; i++) pings.Add(await Ping());
                double ping = pings.Order().ElementAt(2);

                var (down, got) = await Measure(4, async (add, ct) =>
                {
                    using var res = await Http.GetAsync(SpeedUrl + "__down?bytes=12500000", HttpCompletionOption.ResponseHeadersRead, ct);
                    res.EnsureSuccessStatusCode();
                    using var s = await res.Content.ReadAsStreamAsync(ct);
                    var buf = new byte[81920];
                    int n;
                    while ((n = await s.ReadAsync(buf, ct)) > 0) add(n);
                });
                var (up, _) = await Measure(2, async (add, ct) =>
                {
                    using var res = await Http.PostAsync(SpeedUrl + "__up", new CountedContent(6_000_000, add, ct), ct);
                });
                var speedRes = $"Загрузка ≈ {down:0.#} Мбит/с · отдача ≈ {(up > 0 ? up.ToString("0.#") : "—")} Мбит/с · задержка {ping:0} мс · скачано {got / 1e6:0.#} МБ (speed.cloudflare.com)";
                PcWatch.AddSpeed(speedRes);   // история скорости (/speedlog)
                return speedRes;
            }
            finally { SpeedGate.Release(); }
        }

        /// <summary>Несколько потоков сразу: сколько байт прошло и за какое время (отсчёт — с первого байта).</summary>
        static async Task<(double Mbps, long Bytes)> Measure(int streams, Func<Action<int>, CancellationToken, Task> work)
        {
            using var stop = new CancellationTokenSource();
            long total = 0, first = 0, last = 0;
            Exception fail = null;
            void Add(int n)
            {
                long now = Stopwatch.GetTimestamp();
                if (Interlocked.CompareExchange(ref first, now, 0) == 0) stop.CancelAfter(8000);
                Interlocked.Exchange(ref last, now);
                Interlocked.Add(ref total, n);
            }
            stop.CancelAfter(15000);   // сервер так и не начал отвечать
            await Task.WhenAll(Enumerable.Range(0, streams).Select(async _ =>
            {
                try { await work(Add, stop.Token); }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is HttpRequestException or IOException) { fail = e; }
            }));
            if (total == 0) return fail != null ? throw fail : (0, 0);
            double sec = Math.Max(0.05, (last - first) / (double)Stopwatch.Frequency);
            return (total * 8 / sec / 1e6, total);
        }

        /// <summary>Тело запроса, которое считает уже отданные байты.</summary>
        sealed class CountedContent : HttpContent
        {
            readonly long _size;
            readonly Action<int> _add;
            readonly CancellationToken _stop;
            public CountedContent(long size, Action<int> add, CancellationToken stop) { _size = size; _add = add; _stop = stop; }
            protected override bool TryComputeLength(out long length) { length = _size; return true; }
            protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext context)
            {
                var buf = new byte[32768];
                Random.Shared.NextBytes(buf);   // нули модем мог бы сжать
                for (long left = _size; left > 0;)
                {
                    int n = (int)Math.Min(left, buf.Length);
                    await stream.WriteAsync(buf.AsMemory(0, n), _stop);
                    left -= n;
                    _add(n);
                }
            }
        }

        public static async Task<string> PublicIp()
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://ipwho.is/" + (I18n.Current == "ru" ? "?lang=ru" : "")));
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) return "Не удалось узнать адрес: " + (r.TryGetProperty("message", out var m) ? m.GetString() : "сервис не ответил");
            string S(string k) => r.TryGetProperty(k, out var v) ? v.ToString() : "";
            string isp = r.TryGetProperty("connection", out var c) && c.TryGetProperty("isp", out var i) ? i.GetString() : "";
            return $"IP {S("ip")} · {S("city")}, {S("country")} · провайдер {isp}";
        }

        public static async Task<string> PingHost(string host)
        {
            host = string.IsNullOrWhiteSpace(host) ? "1.1.1.1" : Osint.HostOf(host);
            if (!Osint.LooksLikeHost(host) && !(await Resolves(host))) return $"{host}: такого адреса нет";
            using var p = new Ping();
            var times = new List<long>();
            int lost = 0;
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    var r = await p.SendPingAsync(host, 2000);
                    if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++;
                }
                catch { lost++; }
            }
            // многие серверы не отвечают на ping, но работают — проверим обычным соединением
            if (times.Count == 0 && await WifiTools2.TcpMs(host) is >= 0 and var tcp) return $"{host}: на ping не отвечает, но сервер работает (соединение за {tcp:0} мс)";
            return times.Count == 0 ? $"{host}: не отвечает" : $"{host}: среднее {times.Average():0} мс (мин {times.Min()}, макс {times.Max()}), потерь {lost} из 4";
        }

        static async Task<bool> Resolves(string host)
        {
            try { return (await System.Net.Dns.GetHostAddressesAsync(host)).Length > 0; } catch (Exception e) when (e is System.Net.Sockets.SocketException or ArgumentException) { return false; }
        }

        // короткое имя → id CoinGecko: люди пишут «btc», а сервис понимает только «bitcoin»
        static readonly Dictionary<string, string> Coins = new(StringComparer.OrdinalIgnoreCase)
        {
            ["btc"] = "bitcoin", ["eth"] = "ethereum", ["ton"] = "the-open-network", ["sol"] = "solana", ["usdt"] = "tether", ["usdc"] = "usd-coin", ["bnb"] = "binancecoin",
            ["xrp"] = "ripple", ["ada"] = "cardano", ["doge"] = "dogecoin", ["trx"] = "tron", ["dot"] = "polkadot", ["ltc"] = "litecoin", ["avax"] = "avalanche-2",
            ["link"] = "chainlink", ["shib"] = "shiba-inu", ["xmr"] = "monero", ["not"] = "notcoin", ["pepe"] = "pepe", ["sui"] = "sui",
        };

        public static async Task<string> Crypto()
        {
            var ids = (Store.Settings.Crypto ?? "bitcoin").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => Coins.TryGetValue(x, out var id) ? id : x.ToLowerInvariant()).Distinct().ToList();
            using var res = await Http.GetAsync($"https://api.coingecko.com/api/v3/simple/price?ids={Uri.EscapeDataString(string.Join(",", ids))}&vs_currencies=usd&include_24hr_change=true");
            if ((int)res.StatusCode == 429) return "Сервис курсов просит подождать — попробуй через минуту";
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var parts = new List<string>();
            foreach (var id in ids)   // в том порядке, в каком монеты записаны в настройках
            {
                if (!doc.RootElement.TryGetProperty(id, out var p) || !p.TryGetProperty("usd", out var u) || u.ValueKind != JsonValueKind.Number) continue;
                var name = Coins.FirstOrDefault(c => c.Value == id).Key?.ToUpperInvariant() ?? id.ToUpperInvariant();
                parts.Add($"{name} {Integrations.Usd(u.GetDouble())}" + (p.TryGetProperty("usd_24h_change", out var c) && c.ValueKind == JsonValueKind.Number ? $" ({(c.GetDouble() >= 0 ? "+" : "")}{c.GetDouble():0.#}%)" : ""));
            }
            return parts.Count == 0 ? "Нет данных — проверь список монет в настройках" : string.Join("   ·   ", parts);
        }

        public static async Task<string> Wiki(string q)
        {
            if (string.IsNullOrWhiteSpace(q)) return "Введи запрос в поле сверху";
            bool cyr = q.Any(ch => ch is >= 'Ѐ' and <= 'ӿ');
            var lang = q.Any(ch => "іїєґІЇЄҐ".Contains(ch)) || cyr && I18n.Current == "uk" ? "uk" : cyr ? "ru" : "en";
            using var s = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://{lang}.wikipedia.org/w/api.php?action=opensearch&limit=1&format=json&search={Uri.EscapeDataString(q.Trim())}"));
            if (s.RootElement[1].GetArrayLength() == 0) return "В Википедии ничего не нашлось";
            var title = s.RootElement[1][0].GetString();
            using var d = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://{lang}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title.Replace(' ', '_'))}"));
            var about = d.RootElement.TryGetProperty("extract", out var x) ? x.GetString() : "";
            return $"{title}: {(string.IsNullOrWhiteSpace(about) ? $"https://{lang}.wikipedia.org/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}" : about)}";
        }

        /// <summary>Адрес сайта, как его вводят: «example.com» → https://example.com. Пусто — это не похоже на адрес.</summary>
        static string Site(string url)
        {
            url = (url ?? "").Trim();
            if (!Osint.LooksLikeHost(url)) return "";
            return url.Contains("://") ? url : "https://" + url;
        }

        public static async Task<string> Shorten(string url)
        {
            if ((url = Site(url)) == "") return "Введи ссылку, например https://example.com/page";
            // is.gd иногда закрыт на обслуживание — тогда TinyURL
            foreach (var api in new[] { "https://is.gd/create.php?format=simple&url=", "https://tinyurl.com/api-create.php?url=" })
                try
                {
                    using var res = await Http.GetAsync(api + Uri.EscapeDataString(url));
                    var text = (await res.Content.ReadAsStringAsync()).Trim();
                    if (res.IsSuccessStatusCode && text.StartsWith("http") && !text.Contains(' ')) return text;
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            return "Не получилось сократить: сервисы не приняли эту ссылку";
        }

        public static async Task<string> SiteCheck(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "Введи адрес сайта в поле сверху";
            if ((url = Site(url)) == "") return "Это не похоже на адрес сайта — например, example.com";
            var sw = Stopwatch.StartNew();
            try
            {
                using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                int code = (int)res.StatusCode;
                // 401, 403 и 429 — сервер жив, просто не пускает программу без браузера
                string verdict = res.IsSuccessStatusCode ? "работает ✓" : code is 401 or 403 or 429 ? "работает, но программам не отвечает" : "есть проблема ⚠";
                return $"{url}: {code} {res.ReasonPhrase} · ответ за {sw.ElapsedMilliseconds} мс · {verdict}";
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or UriFormatException or NotSupportedException) { return $"{url}: недоступен — {Integrations.Reason(e)}"; }
        }

        public static async Task<string> Holidays()
        {
            var cc = string.IsNullOrWhiteSpace(Store.Settings.HolidayCountry) ? RegionInfo.CurrentRegion.TwoLetterISORegionName : Store.Settings.HolidayCountry.Trim().ToUpperInvariant();
            using var res = await Http.GetAsync("https://date.nager.at/api/v3/NextPublicHolidays/" + Uri.EscapeDataString(cc));
            if (res.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NoContent) return $"Нет данных о праздниках для «{cc}»";
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var list = doc.RootElement.EnumerateArray().Take(3).Select(h =>
            {
                var d = DateTime.Parse(h.GetProperty("date").GetString(), Inv);
                int days = (int)(d.Date - DateTime.Today).TotalDays;
                return $"{d.ToString("d MMM", Fmt.Ru)} — {h.GetProperty("localName").GetString()} ({(days <= 0 ? "сегодня" : days == 1 ? "завтра" : $"через {days} дн.")})";
            }).ToList();
            return list.Count == 0 ? $"Нет данных о праздниках для «{cc}»" : $"{cc}: " + string.Join("   ·   ", list);
        }

        public static async Task<string> AirQuality()
        {
            var w = await WeatherService.Get();
            if (w == null) return "Сначала нужна погода — проверь город в настройках";
            var url = string.Format(Inv, "https://air-quality-api.open-meteo.com/v1/air-quality?latitude={0}&longitude={1}&current=european_aqi,pm2_5,pm10", w.Lat, w.Lon);
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var c = doc.RootElement.GetProperty("current");
            double aqi = c.GetProperty("european_aqi").GetDouble();
            var level = aqi <= 20 ? "отличный" : aqi <= 40 ? "хороший" : aqi <= 60 ? "средний" : aqi <= 80 ? "плохой" : "очень плохой";
            return $"{w.City}: воздух {level} (AQI {aqi:0}) · PM2.5 {c.GetProperty("pm2_5").GetDouble():0.#} · PM10 {c.GetProperty("pm10").GetDouble():0.#} мкг/м³";
        }

        // ---------- локальные ----------
        public static string Password(int len = 18)
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%^&*-_=+?";
            var sb = new StringBuilder();
            do
            {
                sb.Clear();
                for (int i = 0; i < len; i++) sb.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);
            }   // сайты требуют все виды знаков сразу — пробуем, пока не сойдётся
            while (len >= 8 && !(sb.ToString() is var p && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c))));
            return sb.ToString();
        }

        public static string Hash(string text)
        {
            var b = Encoding.UTF8.GetBytes(text ?? "");
            return $"SHA-256: {Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant()}\nMD5: {Convert.ToHexString(MD5.HashData(b)).ToLowerInvariant()}";
        }

        public static string Base64(string text)
        {
            text ??= "";
            try
            {
                var raw = Convert.FromBase64String(text.Trim());
                // строгий UTF-8: обычное слово вроде «test» тоже похоже на Base64, но расшифровывается в мусор — его надо кодировать
                var decoded = new UTF8Encoding(false, true).GetString(raw);
                if (decoded != "" && decoded.All(ch => !char.IsControl(ch) || ch is '\n' or '\r' or '\t')) return decoded;
            }
            catch (Exception e) when (e is FormatException or ArgumentException) { }
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        }

        public static string Uuid() => Guid.NewGuid().ToString();
    }
}
