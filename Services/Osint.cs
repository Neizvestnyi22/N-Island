using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// OSINT и проверки безопасности по открытым источникам: ссылки (фишинг, сокращатели), домены (RDAP/WHOIS, DNS, сертификаты,
    /// поддомены по Certificate Transparency, архив Wayback), IP-адреса, заголовки безопасности сайтов, утечка пароля (k-анонимность —
    /// пароль никуда не уходит), метаданные и GPS в фото, хэш файла для VirusTotal. Только публичные данные, без ключей.
    /// </summary>
    public static partial class Osint
    {
        /// <summary>Имя устройства или сервера по адресу; не ответил вовремя — пусто. Опоздавшую ошибку гасим: в журнале ей не место.</summary>
        internal static async Task<string> HostName(string ip, int ms)
        {
            var t = System.Net.Dns.GetHostEntryAsync(ip);
            _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
            try { return (await t.WaitAsync(TimeSpan.FromMilliseconds(ms))).HostName ?? ""; } catch { return ""; }
        }

        static readonly HttpClient Http = Make(true);
        static readonly HttpClient NoRedirect = Make(false);

        static HttpClient Make(bool redirects)
        {
            var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = redirects, AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(8) })
            { Timeout = TimeSpan.FromSeconds(18), MaxResponseContentBufferSize = 32 * 1024 * 1024 };   // проверяемый сайт не должен забить память
            h.DefaultRequestHeaders.UserAgent.ParseAdd($"Mozilla/5.0 (Windows NT 10.0; Win64; x64) NIsland/{AppInfo.Version}");
            return h;
        }

        /// <summary>Что передать из быстрого поиска в раздел OSINT.</summary>
        public static string Pending;

        static readonly System.Text.RegularExpressions.Regex HostRx = new(@"^(?=.{4,253}$)([a-z0-9а-яёіїєґ]([a-z0-9а-яёіїєґ-]{0,61}[a-z0-9а-яёіїєґ])?\.)+[a-zа-яіїєґ]{2,63}$|^xn--", RegexOptions.IgnoreCase);

        /// <summary>Похоже ли на домен, адрес сайта или IP — до того, как идти в сеть.</summary>
        public static bool LooksLikeHost(string input)
        {
            input = (input ?? "").Trim();
            if (input.Length == 0 || input.Contains(' ')) return false;
            if (IPAddress.TryParse(input, out _)) return true;
            if (!Uri.TryCreate(input.Contains("://") ? input : "http://" + input, UriKind.Absolute, out var u)) return false;
            return IPAddress.TryParse(u.Host, out _) || HostRx.IsMatch(u.Host) || HostRx.IsMatch(u.IdnHost);
        }

        public static string HostOf(string input)
        {
            input = (input ?? "").Trim();
            if (input == "") return "";
            if (!input.Contains("://")) input = "http://" + input;
            return Uri.TryCreate(input, UriKind.Absolute, out var u) ? u.IdnHost.ToLowerInvariant() : input;
        }

        static string Url(string input)
        {
            input = (input ?? "").Trim();
            return input.Contains("://") ? input : "https://" + input;
        }

        /// <summary>Домашние, служебные и прочие адреса, которых в интернете нет.</summary>
        public static bool IsPrivate(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = ip.GetAddressBytes();
            return b[0] is 0 or 10 or >= 224 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127;
        }

        // зоны второго уровня, где сам домен — третий: «shop.com.ua», «bbc.co.uk»
        static readonly HashSet<string> SecondLevel = new(("com net org gov edu co ac mil or ne go gob gouv gub nom ltd plc me sch nhs asso firm info biz in id gen ind web").Split(' '));
        static readonly HashSet<string> UaRegions = new((
            "pp k12 kiev kyiv kharkov kharkiv kh od odesa odessa lviv lv dp dnipro dnepropetrovsk dnipropetrovsk zp zaporizhzhe zaporizhzhia mk mykolaiv nikolaev ks kherson pl poltava vn vinnica vinnytsia " +
            "cherkassy cherkasy ck cn chernihiv chernigov cv chernivtsi chernovtsy dn donetsk if ivano-frankivsk khmelnitskiy khmelnytskyi km kirovograd kr crimea sebastopol lt lg lugansk luhansk lutsk volyn rv rivne rovno sm sumy te ternopil uz uzhgorod uzhhorod zakarpattia yalta zhitomir zhytomyr zt").Split(' '));

        /// <summary>Регистрируемый домен: «login.paypal.com.evil.xyz» → «evil.xyz», «shop.com.ua» → «shop.com.ua». IP-адрес — как есть.</summary>
        public static string Registrable(string host)
        {
            host = (host ?? "").TrimEnd('.');
            if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return host;
            var p = host.Split('.');
            if (p.Length <= 2) return host;
            bool second = p[^1].Length == 2 && SecondLevel.Contains(p[^2]) || p[^1] == "ua" && UaRegions.Contains(p[^2]) || p[^1] == "ru" && p[^2] is "msk" or "spb";
            return string.Join(".", p.Skip(p.Length - (second ? 3 : 2)));
        }

        // ------------------------------------------------------------------
        //  Ссылка: куда ведёт и похожа ли на фишинг
        // ------------------------------------------------------------------

        /// <summary>Пройти по цепочке редиректов, не открывая сайт в браузере (сокращатели bit.ly, t.co, clck.ru…).</summary>
        public static async Task<List<string>> Unshorten(string url)
        {
            var (chain, error) = await Follow(url);
            return chain.Count == 1 && error != null ? throw error : chain;
        }

        /// <summary>
        /// Цепочка переходов и ошибка на последнем шаге. Останавливается на ссылке не на сайт (tg://, intent://) и на адресе домашней сети:
        /// чужая короткая ссылка не должна заставить остров постучаться в твой роутер.
        /// </summary>
        static async Task<(List<string> Chain, Exception Error)> Follow(string url)
        {
            var chain = new List<string> { Url(url) };
            for (int i = 0; i < 12; i++)
            {
                try
                {
                    if (!Uri.TryCreate(chain[^1], UriKind.Absolute, out var cur) || cur.Scheme is not ("http" or "https") || await Local(cur.DnsSafeHost)) break;
                    using var req = new HttpRequestMessage(HttpMethod.Get, cur);
                    using var resp = await NoRedirect.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                    string next = null;
                    if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location is { } loc) next = (loc.IsAbsoluteUri ? loc : new Uri(cur, loc)).ToString();
                    else if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentType?.MediaType == "text/html")
                    {
                        // переход из самой страницы: <meta http-equiv="refresh" content="0; url=…">
                        var m = Regex.Match(await Head(resp, 64 * 1024), @"<meta[^>]+http-equiv\s*=\s*[""']?refresh[^>]+content\s*=\s*[""']?\s*(\d+)\s*[;,]\s*url\s*=\s*['""]?([^'""\s>]+)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                        if (m.Success && m.Groups[1].Value.Length < 2 && Uri.TryCreate(cur, WebUtility.HtmlDecode(m.Groups[2].Value), out var to)) next = to.ToString();
                    }
                    if (next == null || chain.Contains(next)) break;
                    chain.Add(next);
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UriFormatException or RegexMatchTimeoutException) { return (chain, e); }
            }
            return (chain, null);
        }

        static async Task<bool> Local(string host)
        {
            if (host == "localhost") return true;
            if (IPAddress.TryParse(host, out var ip)) return IsPrivate(ip);
            try { return (await Dns.GetHostAddressesAsync(host)).Any(IsPrivate); }
            catch (SocketException) { return false; }
        }

        /// <summary>Только начало ответа — страница может быть бесконечной.</summary>
        static async Task<string> Head(HttpResponseMessage resp, int max)
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[max];
            int n = await s.ReadAtLeastAsync(buf, max, false, cts.Token);
            return Encoding.UTF8.GetString(buf, 0, n);
        }

        // настоящие адреса известных сервисов: под них чаще всего подделываются
        static readonly Dictionary<string, string[]> Brands = new()
        {
            ["google"] = new[] { "google.com", "gmail.com", "googleapis.com", "googleusercontent.com", "gstatic.com", "withgoogle.com", "goo.gl", "g.co", "googleblog.com", "googlevideo.com", "googletagmanager.com", "google-analytics.com", "googlesource.com", "blog.google" },
            ["gmail"] = new[] { "gmail.com" }, ["youtube"] = new[] { "youtube.com", "youtu.be", "youtube-nocookie.com" },
            ["apple"] = new[] { "apple.com", "icloud.com", "apple.news", "apple-dns.net" }, ["icloud"] = new[] { "icloud.com" },
            ["microsoft"] = new[] { "microsoft.com", "microsoftonline.com", "live.com", "office.com", "office365.com", "outlook.com", "windows.com", "azure.com", "aka.ms", "microsoftstore.com", "microsoft365.com", "cloud.microsoft", "sharepoint.com", "msn.com", "bing.com" },
            ["outlook"] = new[] { "outlook.com" }, ["office"] = new[] { "office.com" }, ["office365"] = new[] { "office365.com" },
            ["paypal"] = new[] { "paypal.com", "paypal.me", "paypalobjects.com" },
            ["facebook"] = new[] { "facebook.com", "fb.com", "fb.me", "fbcdn.net", "facebook.net", "messenger.com", "meta.com" }, ["instagram"] = new[] { "instagram.com", "cdninstagram.com", "ig.me" },
            ["whatsapp"] = new[] { "whatsapp.com", "wa.me", "whatsapp.net" }, ["telegram"] = new[] { "telegram.org", "t.me", "telegram.me", "telegram.dog", "telegra.ph", "tg.dev" },
            ["tiktok"] = new[] { "tiktok.com", "tiktokcdn.com", "tiktokv.com" }, ["twitter"] = new[] { "twitter.com", "x.com", "t.co", "twimg.com" }, ["netflix"] = new[] { "netflix.com", "nflxvideo.net" },
            ["amazon"] = new[] { "amazon.com", "amzn.to", "amazonaws.com", "amazon.co.uk", "media-amazon.com" },
            ["steam"] = new[] { "steampowered.com", "steamcommunity.com", "steamstatic.com", "steamusercontent.com", "steamdeck.com", "s.team", "steamgames.com" }, ["steamcommunity"] = new[] { "steamcommunity.com" }, ["steampowered"] = new[] { "steampowered.com" },
            ["binance"] = new[] { "binance.com", "binance.us", "bnbstatic.com" }, ["metamask"] = new[] { "metamask.io" },
            ["privat24"] = new[] { "privat24.ua", "privatbank.ua" }, ["privatbank"] = new[] { "privatbank.ua", "privat24.ua" }, ["monobank"] = new[] { "monobank.ua", "send.monobank.ua" },
            ["novaposhta"] = new[] { "novaposhta.ua", "novapost.com" }, ["ukrposhta"] = new[] { "ukrposhta.ua" }, ["olx"] = new[] { "olx.ua", "olx.pl", "olx.kz", "olx.ro", "olx.bg", "olx.pt", "olxcdn.com" },
            ["rozetka"] = new[] { "rozetka.com.ua" }, ["diia"] = new[] { "diia.gov.ua", "gov.ua" }, ["kaspi"] = new[] { "kaspi.kz" }, ["yandex"] = new[] { "yandex.ru", "yandex.com", "ya.ru", "yandex.net" },
            ["discord"] = new[] { "discord.com", "discord.gg", "discordapp.com", "discord.gift", "discordapp.net", "discord.new", "discord.dev" }, ["roblox"] = new[] { "roblox.com", "rbxcdn.com" },
            ["epicgames"] = new[] { "epicgames.com", "epicgames.dev" }, ["spotify"] = new[] { "spotify.com", "spotify.link", "scdn.co", "spotifycdn.com" }, ["github"] = new[] { "github.com", "github.io", "githubusercontent.com", "githubassets.com", "github.dev" },
        };
        static readonly HashSet<string> Official = Brands.Values.SelectMany(x => x).ToHashSet();
        // обычные слова: в поддомене компании («office.firma.ua») это не обман, а «finance» — не опечатка в «binance»
        static readonly HashSet<string> Common = new() { "office", "outlook", "apple", "steam", "diia" };
        static readonly HashSet<string> NotTypos = new() { "finance", "discard", "discords", "instagrams", "amazona", "amazons" };
        // бесплатные площадки: страницу завёл кто угодно, а возраст домена — это возраст площадки
        static readonly HashSet<string> FreeHosts = new() { "github.io", "gitlab.io", "pages.dev", "workers.dev", "vercel.app", "netlify.app", "herokuapp.com", "web.app", "firebaseapp.com", "blogspot.com", "weebly.com", "wixsite.com",
            "wordpress.com", "glitch.me", "repl.co", "replit.app", "onrender.com", "surge.sh", "webflow.io", "carrd.co", "ngrok.io", "ngrok-free.app", "trycloudflare.com", "notion.site", "framer.app", "tilda.ws", "square.site", "godaddysites.com", "lovable.app", "r2.dev", "translate.goog" };

        static bool IsOfficial(string reg) => Official.Contains(reg) || Regex.IsMatch(reg, @"^(google|amazon|yandex)\.((com?|net)\.)?[a-z]{2}$");

        const string CyrLook = "аеорсухікмтвнгјѕԁԛԝһ", LatLook = "aeopcyxikmtbhrjsdqwh";

        /// <summary>Как строку прочтёт глаз: кириллические двойники, 0 вместо o, 1 вместо l, rn вместо m.</summary>
        internal static string Skeleton(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s.ToLowerInvariant()) { int i = CyrLook.IndexOf(c); sb.Append(i >= 0 ? LatLook[i] : c switch { '0' => 'o', '1' => 'l', '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', _ => c }); }
            return sb.ToString().Replace("rn", "m").Replace("vv", "w");
        }

        /// <summary>Расстояние с перестановкой соседних букв: «gogole» от «google» — одна ошибка.</summary>
        internal static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            return d[a.Length, b.Length];
        }

        /// <summary>Подделывается ли адрес под известный сервис: сколько добавить к риску и что сказать (null — нет). Работает без сети.</summary>
        internal static (int Risk, string Text)? Imitation(string host)
        {
            var reg = Registrable(host);
            if (IsOfficial(reg) || IPAddress.TryParse(host, out _)) return null;
            string Uni(string s) { try { return new IdnMapping().GetUnicode(s); } catch (ArgumentException) { return s; } }
            string regName = Uni(reg.Split('.')[0]), sub = host.Length > reg.Length ? Uni(host[..^(reg.Length + 1)]) : "";
            string Site(string b) => Brands[b][0];
            var regTokens = regName.Split('-', StringSplitOptions.RemoveEmptyEntries);
            foreach (var b in Brands.Keys.OrderByDescending(x => x.Length))
            {
                if (regName == b) return (3, $"Называется «{b}», но это не официальный сайт — настоящий адрес {Site(b)}");
                if (regTokens.Contains(b) || b.Length >= 6 && !Common.Contains(b) && (regName.StartsWith(b) || regName.EndsWith(b))) return (4, $"В адресе есть «{b}», но это не официальный сайт — настоящий адрес {Site(b)}");
                if (Regex.IsMatch("." + sub + ".", @"\." + Regex.Escape(b) + @"\.(com|org|net|ua|me|io|gg|kz|ru)\b")) return (5, $"Адрес начинается как «{b}», но сайт на самом деле — {reg}");
                if (!Common.Contains(b) && sub.Split('.', '-').Contains(b)) return (3, $"В адресе есть «{b}», но сайт на самом деле — {reg}");
            }
            foreach (var t in regTokens.Append(regName).Distinct())
                foreach (var b in Brands.Keys)
                    if (t != b && Skeleton(t) == b) return (5, $"Подмена букв: «{t}» выглядит как «{b}», настоящий адрес — {Site(b)}");
            return null;
        }

        /// <summary>Похоже на опечатку в известном имени («paypla», «monobnak») — само по себе ещё не обман, смотрим вместе с возрастом домена.</summary>
        internal static string Typo(string host)
        {
            var reg = Registrable(host);
            var name = reg.Split('.')[0];
            if (IsOfficial(reg) || name.Length < 6 || NotTypos.Contains(name)) return null;
            return Brands.Keys.FirstOrDefault(b => b.Length >= 6 && !Common.Contains(b) && name != b && Distance(name, b) == 1);
        }

        static readonly string[] RiskyTlds = { "zip", "mov", "top", "xyz", "click", "gq", "tk", "ml", "cf", "ga", "work", "rest", "cam", "buzz", "monster", "sbs", "cfd", "lol", "icu", "support", "bond", "cyou", "quest", "skin", "autos", "beauty", "hair", "makeup" };

        public record LinkReport(string Final, List<string> Chain, int Risk, string Verdict, List<(bool Bad, string Text)> Signals)
        {
            /// <summary>Пороги живут здесь: раньше бот сравнивал балл со шкалой 0–100, а он бывает только до десяти с небольшим, — и фишинг проходил как «чисто».</summary>
            public bool Dangerous => Risk >= 6;
            public bool Suspicious => Risk >= 3;
            public int Score => Math.Min(10, Risk);
        }

        public static async Task<LinkReport> CheckLink(string input)
        {
            var signals = new List<(bool, string)>();
            int risk = 0;
            void Bad(int r, string text) { risk += r; signals.Add((true, text)); }
            void Good(string text) => signals.Add((false, text));
            input = (input ?? "").Trim();
            if (!LooksLikeHost(input))
                return new LinkReport(input, new() { input }, 0, "Это не похоже на ссылку — вставь адрес целиком, например https://bit.ly/abc", signals);
            var (chain, error) = await Follow(input);
            // сайт не отвечает — адрес всё равно разбираем: фишинговые домены часто живут считанные дни
            if (error != null) Bad(1, "Сайт не отвечает или домена уже нет (" + Integrations.Reason(error) + ")");
            var final = chain[^1];
            if (chain.Count > 1) signals.Add((chain.Count > 4, $"Переадресаций по пути: {chain.Count - 1}"));
            var uri = new Uri(final);
            if (uri.Scheme is not ("http" or "https"))
            {
                Bad(1, $"Ссылка открывает программу или приложение ({uri.Scheme}:), а не сайт");
                if (chain.Count > 1) uri = new Uri(chain[^2]);
                else return new LinkReport(final, chain, 3, "Подозрительно — будь осторожен", signals);
            }
            var host = uri.IdnHost.ToLowerInvariant();
            var reg = Registrable(host);
            bool ip = IPAddress.TryParse(host.Trim('[', ']'), out var addr), official = IsOfficial(reg), free = FreeHosts.Contains(reg);

            if (uri.Scheme != "https") Bad(2, "Без шифрования (http) — пароли и карты туда вводить нельзя");
            else Good("Соединение зашифровано (https)");
            if (ip && IsPrivate(addr)) Bad(chain.Count > 1 ? 4 : 0, "Это адрес внутри домашней сети, а не сайт в интернете");
            else if (ip) Bad(3, "Вместо названия сайта — голый IP-адрес");
            foreach (var u in chain.Select(c => Uri.TryCreate(c, UriKind.Absolute, out var x) ? x : null).Where(x => x?.UserInfo.Contains('.') == true).Take(1))
                Bad(5, $"Обман со знаком «@»: до него написано «{Uri.UnescapeDataString(u.UserInfo)}», а сайт на самом деле — {u.IdnHost}");
            if (!uri.IsDefaultPort) Bad(1, $"Необычный порт :{uri.Port} — обычные сайты его не указывают");

            var labels = host.Split('.').Where(l => l.StartsWith("xn--")).Select(l => { try { return new IdnMapping().GetUnicode(l); } catch (ArgumentException) { return l; } }).ToList();
            if (labels.Any(l => l.Any(c => c < 128 && char.IsLetter(c)) && l.Any(c => c >= 128))) Bad(4, "В домене смешаны латинские и другие буквы: " + uri.Host);
            else if (labels.Count > 0) Good("Домен на национальном языке: " + string.Join(".", host.Split('.').Select(l => { try { return new IdnMapping().GetUnicode(l); } catch (ArgumentException) { return l; } })));
            var fake = Imitation(host);
            if (fake is { } im) Bad(im.Risk, im.Text);
            if (official) Good($"Официальный домен: {reg}");
            if (free) Bad(1, $"Страница на бесплатной площадке {reg} — завести её мог кто угодно");
            if (!ip && host.Count(c => c == '.') >= 4 && !official) Bad(1, "Очень длинный адрес из многих частей");
            if (reg.Count(c => c == '-') >= 3 && labels.Count == 0) Bad(1, "Много дефисов в домене — частый приём фишинга");
            if (!ip && RiskyTlds.Contains(reg.Split('.')[^1])) Bad(1, $"Зона .{reg.Split('.')[^1]} часто используется для мошенничества");
            if (Path.GetExtension(uri.AbsolutePath).TrimStart('.').ToLowerInvariant() is { Length: > 0 } e2 && (Dangerous.Contains(e2) || e2 == "apk")) Bad(official ? 0 : 2, $"Ссылка сразу скачивает программу (.{e2}) — запускай, только если доверяешь источнику");

            // остальное — по сети, всё сразу
            var ageTask = ip || free ? Task.FromResult<double?>(null) : DomainAge(reg);
            var blockTask = ip ? Task.FromResult<(List<string> Asked, List<string> Hit)?>(null) : Blocked(host);
            var archTask = ip ? null : Wayback(host).WaitAsync(TimeSpan.FromSeconds(8));
            var age = await ageTask;
            if (age is double days)
            {
                if (days < 30) Bad(4, $"Домен зарегистрирован {Math.Max(0, (int)days)} дн. назад — очень свежий");
                else if (days < 180) Bad(2, $"Домену всего {(int)(days / 30)} мес.");
                else Good($"Домену {days / 365:0.#} лет");
            }
            else if (error != null && !ip && !free) Bad(1, "О домене нет сведений о регистрации");
            if (fake == null && !ip && (age ?? 0) < 730 && Typo(host) is { } typo) Bad(3, $"Похоже на опечатку в «{typo}» — настоящий адрес {Brands[typo][0]}");
            if (await blockTask is { } blocked)
            {
                if (blocked.Hit.Count > 0) Bad(6, "Сайт в чёрных списках вредоносных: " + string.Join(", ", blocked.Hit));
                else Good("В чёрных списках его нет. Проверено: " + string.Join(", ", blocked.Asked));
            }
            if (archTask != null)
                try
                {
                    var wb = await archTask;
                    if (wb.Count == 0) Bad(official ? 0 : 1, "Сайта нет в веб-архиве — у него нет истории");
                    else Good($"Сайт есть в веб-архиве, первый снимок: {wb.First}");
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or TimeoutException or JsonException) { }   // архив часто перегружен — это не повод судить о сайте

            string verdict = risk >= 6 ? "Опасно: очень похоже на фишинг — не вводи там данные" : risk >= 3 ? "Подозрительно — будь осторожен" : "Явных признаков обмана не найдено";
            return new LinkReport(final, chain, risk, verdict, signals.OrderByDescending(s => s.Item1).ToList());
        }

        /// <summary>
        /// Чёрные списки без ключей: защитные DNS Cloudflare и Quad9 не отдают адрес вредоносных и фишинговых сайтов. Уходит только имя сайта.
        /// null — проверить не удалось или такого сайта нет вовсе. Asked — кто на самом деле ответил.
        /// </summary>
        internal static async Task<(List<string> Asked, List<string> Hit)?> Blocked(string host)
        {
            async Task<(bool Ok, int Status, List<string> Ips)> Ask(string server)
            {
                try
                {
                    using var doc = await Json($"{server}?name={Uri.EscapeDataString(host)}&type=A", r => r.Headers.Accept.ParseAdd("application/dns-json")).WaitAsync(TimeSpan.FromSeconds(7));
                    var ips = doc.RootElement.TryGetProperty("Answer", out var a) ? a.EnumerateArray().Where(x => S(x, "type") == "1").Select(x => S(x, "data")).ToList() : new();
                    return (true, doc.RootElement.GetProperty("Status").GetInt32(), ips);
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or TimeoutException or JsonException or KeyNotFoundException) { return (false, 0, new()); }
            }
            var quad = Quad9(host);
            var got = await Task.WhenAll(Ask("https://cloudflare-dns.com/dns-query"), Ask("https://security.cloudflare-dns.com/dns-query"));
            var (plain, cf, q9) = (got[0], got[1], await quad);
            if (!plain.Ok || plain.Ips.Count == 0 || !cf.Ok && q9 == null) return null;
            var res = new List<string>();
            if (cf.Ok && cf.Ips.Contains("0.0.0.0") && !plain.Ips.Contains("0.0.0.0")) res.Add("Cloudflare");
            if (q9 == 3 && plain.Status == 0) res.Add("Quad9");
            return (new[] { cf.Ok ? "Cloudflare" : null, q9 != null ? "Quad9" : null }.Where(x => x != null).ToList(), res);
        }

        /// <summary>Код ответа Quad9 (3 — «такого имени нет», так он отвечает на вредоносные). Понимает только двоичный запрос и HTTP/2.</summary>
        // своё соединение на каждый вопрос: второй запрос по уже открытому HTTP/2 этот сервер оставляет без ответа
        static readonly HttpClient Quad = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = TimeSpan.FromSeconds(8) };

        static async Task<int?> Quad9(string host)
        {
            var q = new List<byte> { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var l in host.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (l.Length > 63) return null;
                q.Add((byte)l.Length);
                q.AddRange(Encoding.ASCII.GetBytes(l));
            }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://dns.quad9.net/dns-query") { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher, Content = new ByteArrayContent(q.ToArray()) };
                req.Content.Headers.ContentType = new("application/dns-message");
                using var resp = await Quad.SendAsync(req);
                if (!resp.IsSuccessStatusCode) return null;
                var a = await resp.Content.ReadAsByteArrayAsync();
                return a.Length > 3 ? a[3] & 15 : null;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or TimeoutException) { return null; }
        }

        // ------------------------------------------------------------------
        //  Домен: RDAP (современный WHOIS), DNS, сертификат, поддомены, архив
        // ------------------------------------------------------------------

        static async Task<JsonDocument> Json(string url, Action<HttpRequestMessage> setup = null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            setup?.Invoke(req);
            using var resp = await Http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException(Integrations.Snip(body), null, resp.StatusCode);
            return JsonDocument.Parse(body);
        }

        static string S(JsonElement e, string k) => Integrations.S(e, k);

        public static async Task<double?> DomainAge(string domain)
        {
            try
            {
                using var doc = await Json("https://rdap.org/domain/" + Uri.EscapeDataString(domain));
                if (doc.RootElement.TryGetProperty("events", out var evs))
                    foreach (var ev in evs.EnumerateArray())
                        if (S(ev, "eventAction") == "registration" && DateTime.TryParse(S(ev, "eventDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d))
                            return (DateTime.UtcNow - d).TotalDays;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { }
            try { return WhoisFields(await WhoisText(domain)).Created is { } c ? (DateTime.UtcNow - c).TotalDays : null; }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or InvalidOperationException) { return null; }
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> WhoisServers = new();

        /// <summary>Обычный WHOIS (порт 43) — для зон, где нет современного RDAP, например .ru, .kz, .io.</summary>
        static async Task<string> WhoisText(string domain)
        {
            if (!Regex.IsMatch(domain, @"^[a-z0-9.-]{3,253}$")) throw new InvalidOperationException("неверное имя домена");
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12));
            async Task<string> Ask(string server, string q)
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(server, 43, cts.Token);
                using var s = tcp.GetStream();
                await s.WriteAsync(Encoding.ASCII.GetBytes(q + "\r\n"), cts.Token);
                var buf = new byte[64 * 1024];
                int n = await s.ReadAtLeastAsync(buf, buf.Length, false, cts.Token);
                return Encoding.UTF8.GetString(buf, 0, n);
            }
            var tld = domain.Split('.')[^1];
            if (!WhoisServers.TryGetValue(tld, out var srv))
            {
                srv = Regex.Match(await Ask("whois.iana.org", tld), @"^whois:\s*(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value;
                if (!Regex.IsMatch(srv, @"^[a-z0-9.-]+$", RegexOptions.IgnoreCase)) srv = "";
                WhoisServers[tld] = srv;
            }
            if (srv == "") throw new InvalidOperationException("для этой зоны нет открытого WHOIS");
            return await Ask(srv, domain);
        }

        internal static (DateTime? Created, DateTime? Expires, string Registrar, List<string> Ns) WhoisFields(string text)
        {
            string V(string rx) => Regex.Match(text ?? "", @"^[ \t]*(?:" + rx + @")\s*\.*:?[ \t]+(\S[^\r\n]*)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value.Trim();
            DateTime? D(string s)
            {
                s = Regex.Replace(s, @"\s*\(.*$|(?<=\d)T.*$|\s+\d\d:\d\d.*$", "").Trim();
                foreach (var f in new[] { "yyyy-MM-dd", "yyyy.MM.dd", "yyyy/MM/dd", "dd.MM.yyyy", "dd-MMM-yyyy", "dd/MM/yyyy", "yyyyMMdd", "d MMM yyyy" })
                    if (DateTime.TryParseExact(s, f, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) return d;
                return null;
            }
            var ns = Regex.Matches(text ?? "", @"^[ \t]*(?:nserver|name server|nameserver)s?\s*:[ \t]*(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value.TrimEnd('.', ',').ToLowerInvariant()).Distinct().ToList();
            return (D(V("creation date|created on|created|registered on|registered|registration time|domain created")), D(V("registry expiry date|registrar registration expiration date|expiration date|expiry date|expires on|expires|expire|paid-till|expiration time")), V("registrar|sponsoring registrar"), ns);
        }

        public static async Task<List<(string K, string V)>> Whois(string input)
        {
            var domain = Registrable(HostOf(input));
            if (IPAddress.TryParse(domain, out _)) return new() { ("WHOIS", "Это IP-адрес — смотри его в разделе «IP-адрес»") };
            var res = new List<(string, string)> { ("Домен", domain) };
            string Date(DateTime d) => d.ToString("d MMMM yyyy", Fmt.Ru);
            Exception error;
            try
            {
                using var doc = await Json("https://rdap.org/domain/" + Uri.EscapeDataString(domain));
                var r = doc.RootElement;
                foreach (var ev in r.TryGetProperty("events", out var evs) ? evs.EnumerateArray() : Enumerable.Empty<JsonElement>())
                {
                    if (!DateTime.TryParse(S(ev, "eventDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d)) continue;
                    var name = S(ev, "eventAction") switch { "registration" => "Зарегистрирован", "expiration" => "Оплачен до", "last changed" => "Изменён", _ => null };
                    if (name == null) continue;
                    var note = name == "Зарегистрирован" ? $" · {T("лет")}: {(DateTime.UtcNow - d).TotalDays / 365:0.#}" : name == "Оплачен до" && d < DateTime.UtcNow.AddDays(30) ? " · " + T(d < DateTime.UtcNow ? "срок вышел" : "скоро закончится") : "";
                    res.Add((name, Date(d) + note));
                }
                if (r.TryGetProperty("entities", out var ents))
                    foreach (var en in ents.EnumerateArray())
                        if (en.TryGetProperty("roles", out var roles) && roles.EnumerateArray().Any(x => x.GetString() == "registrar"))
                            res.Add(("Регистратор", VcardName(en)));
                if (r.TryGetProperty("nameservers", out var ns))
                    res.Add(("Серверы имён", string.Join(", ", ns.EnumerateArray().Select(x => S(x, "ldhName").TrimEnd('.').ToLowerInvariant()))));
                if (r.TryGetProperty("status", out var st))
                    res.Add(("Статус", string.Join(", ", st.EnumerateArray().Select(x => x.GetString()))));
                if (res.Count > 1) return res;
                error = new KeyNotFoundException();
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException) { error = e; }
            try
            {
                var text = await WhoisText(domain);
                var w = WhoisFields(text);
                // «сервис бесплатный» в примечаниях — не «домен свободен»: смотрим на слова, только если сведений о домене нет
                if (w.Created == null && w.Ns.Count == 0 && Regex.IsMatch(text, @"no match|not found|no entries found|no data found|is free|no object found|available for registration", RegexOptions.IgnoreCase)) { res.Add(("WHOIS", "такой домен не зарегистрирован")); return res; }
                if (w.Created is { } c) res.Add(("Зарегистрирован", Date(c) + $" · {T("лет")}: {(DateTime.UtcNow - c).TotalDays / 365:0.#}"));
                if (w.Expires is { } x) res.Add(("Оплачен до", Date(x)));
                if (w.Registrar != "") res.Add(("Регистратор", w.Registrar));
                if (w.Ns.Count > 0) res.Add(("Серверы имён", string.Join(", ", w.Ns)));
                if (res.Count > 1) return res;
            }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or InvalidOperationException) { }
            res.Add(("WHOIS", error is HttpRequestException { StatusCode: HttpStatusCode.NotFound } ? "такой домен не зарегистрирован, или его зона не отдаёт сведения" : "нет данных для этой зоны (" + Integrations.Reason(error) + ")"));
            return res;
        }

        static string T(string s) => I18n.T(s);

        static string VcardName(JsonElement en)
        {
            try
            {
                foreach (var item in en.GetProperty("vcardArray")[1].EnumerateArray())
                    if (item[0].GetString() == "fn") return item[3].GetString();
            }
            catch { }
            return S(en, "handle");
        }

        static readonly Dictionary<string, int> DnsTypes = new() { ["A"] = 1, ["NS"] = 2, ["CNAME"] = 5, ["MX"] = 15, ["TXT"] = 16, ["AAAA"] = 28, ["CAA"] = 257 };

        /// <summary>Записи одного типа (без чужих: на запрос A сервер присылает и CNAME) и признак, что ответ подписан DNSSEC.</summary>
        internal static async Task<(List<string> Data, bool Signed)> DnsQuery(string name, string type)
        {
            using var doc = await Json($"https://cloudflare-dns.com/dns-query?name={Uri.EscapeDataString(name)}&type={type}", r => r.Headers.Accept.ParseAdd("application/dns-json"));
            var r = doc.RootElement;
            var vals = !r.TryGetProperty("Answer", out var ans) ? new() : ans.EnumerateArray().Where(a => S(a, "type") == DnsTypes[type].ToString()).Select(a => DnsText(type, S(a, "data"))).Where(v => v != "").Distinct().ToList();
            return (vals, S(r, "AD").Equals("true", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>«"кусок 1" "кусок 2"» → одна строка; CAA из шестнадцатеричного вида — в читаемый.</summary>
        internal static string DnsText(string type, string s)
        {
            if (type == "TXT") return Regex.Replace(s.Trim(), @"""\s+""", "").Trim('"');
            if (type == "CAA" && Regex.Match(s, @"^\\#\s+\d+\s+([0-9a-fA-F ]+)$") is { Success: true } m)
            {
                var b = Convert.FromHexString(m.Groups[1].Value.Replace(" ", ""));
                if (b.Length > 2 && b.Length >= 2 + b[1]) return $"{b[0]} {Encoding.ASCII.GetString(b, 2, b[1])} \"{Encoding.ASCII.GetString(b, 2 + b[1], b.Length - 2 - b[1])}\"";
            }
            return s.TrimEnd('.');
        }

        /// <summary>DNS через DNS-over-HTTPS Cloudflare: A, AAAA, MX, NS, TXT, CAA, политика почты DMARC и подпись DNSSEC.</summary>
        public static async Task<List<(string K, string V)>> DnsRecords(string input)
        {
            var host = HostOf(input);
            if (IPAddress.TryParse(host, out _)) return new() { ("DNS", "Это IP-адрес — DNS-записи есть только у доменов") };
            var reg = Registrable(host);
            var res = new List<(string, string)>();
            Exception fail = null;
            bool signed = false;
            async Task<List<string>> Q(string name, string type)
            {
                try { var (d, s) = await DnsQuery(name, type); signed |= s; return d; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or FormatException) { fail = e; return null; }
            }
            var types = new[] { "A", "AAAA", "CNAME", "MX", "NS", "TXT", "CAA" };
            var got = await Task.WhenAll(types.Select(t => Q(t is "NS" or "CAA" ? reg : host, t)).Append(Q("_dmarc." + reg, "TXT")));
            if (got.All(g => g == null)) throw fail;
            for (int i = 0; i < types.Length; i++)
                if (got[i] is { Count: > 0 } v) res.Add((types[i], string.Join("\n", v.Take(12)) + (v.Count > 12 ? "\n… +" + (v.Count - 12) : "")));
            if (res.Count == 0) return new() { ("DNS", "записей не найдено — домена может не существовать") };
            if (got[^1] != null) res.Add(("DMARC", got[^1].FirstOrDefault(x => x.StartsWith("v=DMARC", StringComparison.OrdinalIgnoreCase)) ?? "нет — письма от имени этого домена легче подделать"));
            res.Add(("DNSSEC", signed ? "ответы подписаны ✓" : "нет — ответы DNS не подписаны"));
            return res;
        }

        /// <summary>Сертификат сайта прямо сейчас: кому выдан, кем, до какого числа, на какие имена. Данных на сайт не отправляем — только смотрим.</summary>
        public static async Task<List<(string K, string V)>> Certificate(string input)
        {
            var host = HostOf(input);
            int port = Uri.TryCreate(Url(input), UriKind.Absolute, out var u) && u.Scheme == "https" && !u.IsDefaultPort ? u.Port : 443;
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var tcp = new TcpClient();
            try { await tcp.ConnectAsync(host, port, cts.Token); }
            catch (OperationCanceledException) { throw new TimeoutException($"сайт не отвечает на порту {port}"); }
            byte[] raw = null;
            var errors = SslPolicyErrors.None;
            using var ssl = new SslStream(tcp.GetStream(), false, (_, c, __, e) => { raw = c?.GetRawCertData(); errors = e; return true; });
            try { await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token); }
            catch (OperationCanceledException) { throw new TimeoutException("сайт не закончил защищённое соединение"); }
            if (raw == null) throw new InvalidOperationException("сертификат не получен");
            using var cert = X509CertificateLoader.LoadCertificate(raw);
            var names = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateDnsNames()).Distinct().ToList();
            int left = (int)Math.Floor((cert.NotAfter - DateTime.Now).TotalDays);
            string Why() => string.Join(", ", new[]
            {
                errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? "выдан на другое имя" : null,
                errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) ? (cert.Subject == cert.Issuer ? "самодельный, никем не подтверждён" : cert.NotAfter < DateTime.Now ? "истёк" : "цепочка не доверена") : null,
                errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable) ? "не прислан" : null,
            }.Where(x => x != null).Select(T));
            var res = new List<(string, string)>
            {
                ("Выдан для", cert.GetNameInfo(X509NameType.SimpleName, false)),
                ("Кем выдан", cert.GetNameInfo(X509NameType.SimpleName, true)),
                ("Действует", $"{cert.NotBefore.ToString("d MMM yyyy", Fmt.Ru)} — {cert.NotAfter.ToString("d MMM yyyy", Fmt.Ru)} (" + (left < 0 ? T("истёк") : T("осталось") + $" {left} " + T("дн.")) + ")"),
                ("Проверка Windows", errors == SslPolicyErrors.None ? "в порядке ✓" : T("ОШИБКА: ") + Why()),
                ("Протокол", ssl.SslProtocol.ToString().Replace("Tls13", "TLS 1.3").Replace("Tls12", "TLS 1.2") + (ssl.SslProtocol is SslProtocols.Tls13 or SslProtocols.Tls12 ? "" : " — " + T("устарел"))),
            };
            if (names.Count > 0) res.Add(($"{T("Имена")} ({names.Count})", string.Join("\n", names.Take(40)) + (names.Count > 40 ? "\n…" : "")));
            return res;
        }

        /// <summary>Поддомены из журналов Certificate Transparency (crt.sh) — что «торчит» наружу у домена.</summary>
        public static async Task<List<string>> Subdomains(string input)
        {
            var domain = Registrable(HostOf(input));
            if (IPAddress.TryParse(domain, out _)) throw new InvalidOperationException("нужен домен, а не IP-адрес");
            IEnumerable<string> names;
            try
            {
                using var doc = await Json("https://crt.sh/?output=json&q=" + Uri.EscapeDataString("%." + domain));
                names = doc.RootElement.EnumerateArray().SelectMany(e => S(e, "name_value").Split('\n')).ToList();
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
            {
                // crt.sh часто перегружен — запасной журнал сертификатов Cert Spotter
                using var doc = await Json($"https://api.certspotter.com/v1/issuances?domain={Uri.EscapeDataString(domain)}&include_subdomains=true&expand=dns_names");
                names = doc.RootElement.EnumerateArray().SelectMany(x => x.TryGetProperty("dns_names", out var d) ? d.EnumerateArray().Select(y => y.GetString()) : Enumerable.Empty<string>()).ToList();
            }
            return names
                .Select(n => (n ?? "").Trim().TrimStart('*', '.').ToLowerInvariant())
                .Where(n => (n == domain || n.EndsWith("." + domain)) && !n.Contains('@'))
                .Distinct().OrderBy(n => n.Length).ThenBy(n => n).Take(300).ToList();
        }

        /// <summary>
        /// «Двойники» домена: похожие имена (пропуск и перестановка букв, 0 вместо o, другие зоны), которые уже кем-то заняты.
        /// Полезно владельцу сайта и тем, кто боится ошибиться в адресе банка. Проверяется только наличие имени в DNS.
        /// </summary>
        public static async Task<List<(string Host, string Why, string Ip)>> Lookalikes(string input, Action<string> progress = null)
        {
            var domain = Registrable(HostOf(input));
            if (IPAddress.TryParse(domain, out _) || !domain.Contains('.')) throw new InvalidOperationException("нужен домен, а не IP-адрес");
            var all = Variants(domain);
            int done = 0, failed = 0;
            using var gate = new System.Threading.SemaphoreSlim(10);
            var got = await Task.WhenAll(all.Select(async v =>
            {
                await gate.WaitAsync();
                try { var (ips, _) = await DnsQuery(v.Host, "A"); return (v.Host, v.Why, Ip: ips.FirstOrDefault()); }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { System.Threading.Interlocked.Increment(ref failed); return (v.Host, v.Why, Ip: null); }
                finally { gate.Release(); progress?.Invoke($"Проверяю похожие имена… {System.Threading.Interlocked.Increment(ref done) * 100 / all.Count}%"); }
            }));
            if (failed * 2 > all.Count) throw new HttpRequestException("DNS не отвечает");   // пустой список выглядел бы как «двойников нет»
            return got.Where(g => g.Ip != null).ToList();
        }

        internal static List<(string Host, string Why)> Variants(string domain)
        {
            int dot = domain.IndexOf('.');
            string name = domain[..dot], tld = domain[dot..];
            var res = new Dictionary<string, string>();
            void Add(string n, string z, string why) { if (n.Length >= 2 && n + z != domain && Regex.IsMatch(n, "^[a-z0-9]([a-z0-9-]*[a-z0-9])?$")) res.TryAdd(n + z, why); }
            foreach (var z in new[] { ".com", ".net", ".org", ".info", ".online", ".site", ".shop", ".xyz", ".top", ".app", ".ua", ".com.ua", ".in.ua" }) Add(name, z, "другая зона");
            foreach (var (a, b) in new[] { ("o", "0"), ("l", "1"), ("i", "1"), ("i", "l"), ("l", "i"), ("e", "3"), ("a", "4"), ("s", "5"), ("m", "rn"), ("w", "vv"), ("-", "") })
                for (int i = name.IndexOf(a, StringComparison.Ordinal); i >= 0; i = name.IndexOf(a, i + 1, StringComparison.Ordinal)) Add(name[..i] + b + name[(i + a.Length)..], tld, "похожий знак");
            for (int i = 0; i + 1 < name.Length; i++) Add(name[..i] + name[i + 1] + name[i] + name[(i + 2)..], tld, "буквы местами");
            for (int i = 0; i < name.Length; i++) Add(name.Remove(i, 1), tld, "пропущена буква");
            for (int i = 0; i < name.Length; i++) Add(name.Insert(i, name[i].ToString()), tld, "лишняя буква");
            foreach (var w in new[] { "login", "support", "pay", "secure" }) { Add(name + "-" + w, tld, "приманка в имени"); Add(w + "-" + name, tld, "приманка в имени"); }
            return res.Take(90).Select(x => (x.Key, x.Value)).ToList();
        }

        public record ArchiveInfo(int Count, string First, string Last, string Url);

        /// <summary>Веб-архив: когда сайт появился, сколько снимков, ссылка на ближайший.</summary>
        public static async Task<ArchiveInfo> Wayback(string input)
        {
            var host = HostOf(input);
            Task<JsonDocument> Ask(string tail) => Json($"https://web.archive.org/cdx/search/cdx?url={Uri.EscapeDataString(host)}&output=json&fl=timestamp&{tail}");
            var tasks = new[] { Ask("limit=1"), Ask("limit=-1"), Ask("limit=500&collapse=timestamp:6") };
            await Task.WhenAll(tasks);
            using JsonDocument first = tasks[0].Result, last = tasks[1].Result, count = tasks[2].Result;
            string Ts(JsonDocument d) => d.RootElement.GetArrayLength() > 1 ? Pretty(d.RootElement[1][0].GetString()) : "";
            int n = Math.Max(0, count.RootElement.GetArrayLength() - 1);
            return new ArchiveInfo(n, Ts(first), Ts(last), "https://web.archive.org/web/*/" + host);
        }

        static string Pretty(string ts) => ts.Length >= 8 && DateTime.TryParseExact(ts[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("MMMM yyyy", Fmt.Ru) : ts;

        // ------------------------------------------------------------------
        //  IP и сайт
        // ------------------------------------------------------------------

        /// <summary>Сведения об IP: страна, город, провайдер, AS, хостинг или прокси, обратное имя. Пусто — свой внешний IP.</summary>
        public static async Task<List<(string K, string V)>> Ip(string input)
        {
            input = (input ?? "").Trim();
            if (input != "" && !IPAddress.TryParse(input, out _))
            {
                var addrs = await Dns.GetHostAddressesAsync(HostOf(input));
                if (addrs.Length == 0) throw new InvalidOperationException("у этого домена нет адреса");
                input = (addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs[0]).ToString();
            }
            if (IPAddress.TryParse(input, out var own) && IsPrivate(own))
                return new() { ("IP", input), ("Тип", IPAddress.IsLoopback(own) ? "этот же компьютер" : own.GetAddressBytes() is { Length: 4 } b && b[0] == 100 ? "общий адрес провайдера (CGNAT) — своего внешнего адреса у тебя нет" : "адрес внутри домашней сети — в интернете он ничего не значит") };
            var res = new List<(string, string)>();
            using (var doc = await Json("https://ipwho.is/" + input))
            {
                var r = doc.RootElement;
                if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) throw new InvalidOperationException(S(r, "message"));
                var conn = r.TryGetProperty("connection", out var c) ? c : default;
                res.Add(("IP", S(r, "ip")));
                res.Add(("Где", string.Join(", ", new[] { S(r, "country"), S(r, "region"), S(r, "city") }.Where(x => x != ""))));
                if (S(conn, "isp") is { Length: > 0 } isp) res.Add(("Провайдер", isp));
                if (S(conn, "asn") is { Length: > 0 } asn) res.Add(("Сеть (AS)", "AS" + asn + (S(conn, "domain") is { Length: > 0 } dom ? " · " + dom : "")));
                if (r.TryGetProperty("timezone", out var tz)) res.Add(("Часовой пояс", S(tz, "id")));
                input = S(r, "ip");
            }
            try
            {
                // по https: какой адрес проверяют, по дороге никто не видит
                using var doc = await Json($"https://proxycheck.io/v2/{Uri.EscapeDataString(input)}?vpn=1");
                if (doc.RootElement.TryGetProperty(input, out var r))
                    res.Add(("Тип", S(r, "proxy") == "yes" ? "VPN, прокси или Tor" : S(r, "type") switch
                    {
                        "Residential" => "обычный домашний", "Wireless" => "мобильная сеть", "Hosting" => "сервер / хостинг", "Business" => "организация", "" => "обычный домашний или офисный", var t => t,
                    }));
            }
            catch { }
            var name = await HostName(input, 4000);
            if (name != "" && name != input) res.Add(("Обратное имя", name));
            return res;
        }

        /// <summary>Заголовки безопасности сайта и чем он работает.</summary>
        public static async Task<List<(string K, string V)>> Headers(string input)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var resp = await Http.GetAsync(Url(input), HttpCompletionOption.ResponseHeadersRead);
            var res = new List<(string, string)>
            {
                ("Ответ", $"{(int)resp.StatusCode} {resp.ReasonPhrase} · {sw.ElapsedMilliseconds} мс"),
                ("Итоговый адрес", resp.RequestMessage?.RequestUri?.ToString() ?? ""),
            };
            string H(string name) => resp.Headers.TryGetValues(name, out var v) ? string.Join(", ", v) : resp.Content.Headers.TryGetValues(name, out var cv) ? string.Join(", ", cv) : null;
            if (H("Server") is { } server) res.Add(("Сервер", server));
            if (H("X-Powered-By") is { } pb) res.Add(("Сделан на", pb));
            var checks = new (string Header, string Why)[]
            {
                ("Strict-Transport-Security", "всегда HTTPS"), ("Content-Security-Policy", "защита от внедрения скриптов"), ("X-Frame-Options", "защита от подмены в рамке"),
                ("X-Content-Type-Options", "запрет подмены типа файлов"), ("Referrer-Policy", "не раскрывает, откуда пришёл"), ("Permissions-Policy", "ограничивает камеру и микрофон"),
            };
            int ok = 0;
            var csp = H("Content-Security-Policy") ?? "";
            foreach (var (h, why) in checks)
            {
                // frame-ancestors в CSP — современная замена X-Frame-Options
                bool has = H(h) != null || h == "X-Frame-Options" && csp.Contains("frame-ancestors");
                if (has) ok++;
                res.Add((h, T(has ? "есть ✓" : "нет ✗") + " — " + T(why) + (h == "Content-Security-Policy" && csp.Contains("'unsafe-inline'") && !csp.Contains("'nonce-") && !csp.Contains("'sha256-") ? " · " + T("но разрешает встроенные скрипты (unsafe-inline)") : "")));
            }
            if (resp.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                var list = cookies.ToList();
                int Miss(string flag) => list.Count(c => !Regex.IsMatch(c, @";\s*" + flag + @"(\s*;|\s*=|\s*$)", RegexOptions.IgnoreCase));
                int s = Miss("Secure"), ho = Miss("HttpOnly"), ss = Miss("SameSite");
                res.Add(("Cookie", $"{T("всего")}: {list.Count}" + (s + ho + ss == 0 ? " · " + T("все защищены ✓") : (s > 0 ? $" · {T("без Secure")}: {s}" : "") + (ho > 0 ? $" · {T("без HttpOnly")}: {ho}" : "") + (ss > 0 ? $" · {T("без SameSite")}: {ss}" : ""))));
            }
            if (resp.RequestMessage?.RequestUri is { Scheme: "https", IsDefaultPort: true } site)
                try
                {
                    using var plain = await NoRedirect.GetAsync("http://" + site.IdnHost + "/", HttpCompletionOption.ResponseHeadersRead);
                    res.Add(("Обычный http", plain.Headers.Location is { } l && (l.IsAbsoluteUri ? l.Scheme == "https" : false) ? "сам переводит на https ✓" : (int)plain.StatusCode < 400 ? "открывается без шифрования ✗" : "не открывается ✓"));
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { res.Add(("Обычный http", "не открывается ✓")); }
            else if (resp.RequestMessage?.RequestUri?.Scheme == "http") res.Add(("Шифрование", "сайт открылся без https ✗"));
            res.Insert(2, ("Защита", $"{ok} из {checks.Length} заголовков безопасности"));
            return res;
        }

        // ------------------------------------------------------------------
        //  Пароль, фото, файлы
        // ------------------------------------------------------------------

        /// <summary>Сколько раз пароль встречался в утечках (Have I Been Pwned, k-анонимность: наружу уходят только 5 символов хэша).</summary>
        public static async Task<long> PasswordLeaks(string password)
        {
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.pwnedpasswords.com/range/" + hash[..5]);
            req.Headers.TryAddWithoutValidation("Add-Padding", "true");
            using var resp = await Http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync();
            foreach (var line in body.Split('\n'))
            {
                var p = line.Trim().Split(':');
                if (p.Length == 2 && p[0] == hash[5..] && long.TryParse(p[1], out var n)) return n;
            }
            return 0;
        }

        public record PhotoMeta(List<(string K, string V)> Items, double? Lat, double? Lon, int Orientation);

        /// <summary>Что спрятано в фото: камера, дата, программа, координаты съёмки и пометки о происхождении (ИИ, редактор).</summary>
        public static PhotoMeta Photo(string path)
        {
            var items = new List<(string, string)>();
            double? lat = null, lon = null;
            int orient = 1;
            using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
            var f = dec.Frames[0];
            items.Add(("Размер", $"{f.PixelWidth} × {f.PixelHeight}, {Maint.Size(fs.Length)}"));
            if (f.Metadata is BitmapMetadata m)
            {
                // в JPEG данные лежат в /app1, в TIFF и HEIC — сразу в /ifd
                object Raw(string q) { foreach (var p in new[] { "/app1/ifd", "/ifd" }) try { if (m.GetQuery(p + q) is { } v) return v; } catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException or IOException or System.Runtime.InteropServices.COMException) { } return null; }
                string Q(string q) => Raw(q)?.ToString();
                void Add(string name, string v) { v = v?.Trim('\0', ' '); if (!string.IsNullOrWhiteSpace(v)) items.Add((name, v)); }
                Add("Камера", string.Join(" ", new[] { SafeGet(() => m.CameraManufacturer), SafeGet(() => m.CameraModel) }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()));
                Add("Снято", SafeGet(() => m.DateTaken));
                Add("Программа", SafeGet(() => m.ApplicationName) ?? Q("/{ushort=305}"));
                Add("Автор", SafeGet(() => m.Author == null ? null : string.Join(", ", m.Author)) ?? Q("/{ushort=315}"));
                Add("Авторские права", SafeGet(() => m.Copyright));
                Add("Подпись к фото", SafeGet(() => m.Title));
                Add("Объектив", Q("/exif/{ushort=42036}"));
                Add("Серийный номер камеры", Q("/exif/{ushort=42033}"));
                if (int.TryParse(Q("/{ushort=274}"), out var o)) orient = o;
                lat = Gps(Raw("/gps/{ushort=2}"), Q("/gps/{ushort=1}"), 90);
                lon = Gps(Raw("/gps/{ushort=4}"), Q("/gps/{ushort=3}"), 180);
                if (lat == null || lon == null || lat == 0 && lon == 0) lat = lon = null;   // камера без спутников пишет нули
                if (lat != null) items.Add(("Координаты", string.Create(CultureInfo.InvariantCulture, $"{lat:0.00000}, {lon:0.00000}")));
            }
            if (Origin(fs) is { } from) items.Add(("Происхождение", from));
            if (items.Count == 1) items.Add(("Метаданные", "нет — фото чистое"));
            return new PhotoMeta(items, lat, lon, orient);
        }

        /// <summary>Пометки, которые оставляют генераторы картинок и редакторы. Нет пометки — это ничего не доказывает: её легко убрать.</summary>
        static string Origin(FileStream fs)
        {
            fs.Position = 0;
            var buf = new byte[(int)Math.Min(fs.Length, 2 * 1024 * 1024)];
            fs.ReadExactly(buf);
            bool Has(string s) => buf.AsSpan().IndexOf(Encoding.ASCII.GetBytes(s)) >= 0;
            if (Has("trainedAlgorithmicMedia") || Has("TrainedAlgorithmicMedia")) return T("в файле написано, что картинку создал ИИ");
            if (Has("tEXtparameters") && Has("Steps:")) return T("сделано в Stable Diffusion — внутри остался запрос");
            if (Has("tEXtprompt") && Has("class_type")) return T("сделано в ComfyUI — внутри осталась схема");
            if (Has("c2pa")) return T("есть подпись происхождения C2PA — её ставят камеры, редакторы и генераторы ИИ");
            return null;
        }

        static string SafeGet(Func<string> f) { try { return f(); } catch { return null; } }

        static double? Gps(object raw, string reference, double max)
        {
            if (raw is not ulong[] r || r.Length < 3) return null;
            static double R(ulong v) { double num = v & 0xFFFFFFFF, den = v >> 32; return den == 0 ? 0 : num / den; }
            double deg = R(r[0]) + R(r[1]) / 60 + R(r[2]) / 3600;
            return deg > max ? null : reference?.Trim('\0', ' ') is "S" or "W" ? -deg : deg;
        }

        /// <summary>Копия фото без метаданных (координат, камеры, дат). Поворот, прозрачность и цвета сохраняются. Оригинал не трогаем, готовые копии не затираем.</summary>
        public static string StripPhoto(string path, int orientation)
        {
            BitmapSource src;
            System.Collections.ObjectModel.ReadOnlyCollection<System.Windows.Media.ColorContext> colors = null;
            using (var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                try { colors = frame.ColorContexts; } catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException) { }   // профиль цвета — не личные данные, а без него фото с телефона тускнеет
                src = frame;
            }
            // поворот из EXIF применяем к пикселям, иначе без метаданных фото «ляжет на бок»; 2, 4, 5 и 7 — зеркальные (фронтальная камера)
            double angle = orientation switch { 3 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 };
            if (angle != 0) src = new TransformedBitmap(src, new System.Windows.Media.RotateTransform(angle));
            if (orientation is 2 or 5 or 7) src = new TransformedBitmap(src, new System.Windows.Media.ScaleTransform(-1, 1));
            if (orientation == 4) src = new TransformedBitmap(src, new System.Windows.Media.ScaleTransform(1, -1));
            bool png = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);
            BitmapEncoder enc = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
            enc.Frames.Add(BitmapFrame.Create(src, null, null, colors));   // именно так: Create(src) перенёс бы метаданные исходного кадра
            string dir = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path) + "_clean", ext = png ? ".png" : ".jpg", outPath = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(outPath); i++) outPath = Path.Combine(dir, $"{name} ({i}){ext}");
            using (var o = new FileStream(outPath, FileMode.CreateNew)) enc.Save(o);
            // проверяем сам результат: обещали чистую копию — в ней не должно остаться ничего, кроме размера
            var left = Photo(outPath);
            if (left.Lat != null || left.Items.Any(i => i.K is "Камера" or "Снято" or "Автор" or "Серийный номер камеры"))
            {
                File.Delete(outPath);
                throw new InvalidOperationException("не удалось убрать все метаданные — копия не сохранена");
            }
            return outPath;
        }

        public static string Sha256(string path)
        {
            using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
    }
}
