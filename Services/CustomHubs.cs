using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Своя интеграция без программирования: что опрашивать и как показать.</summary>
    public class CustomHubDef
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
        public string Name { get; set; } = "Мой сервис";
        /// <summary>list — список записей из JSON; value — одно число с порогами; page — страница сайта изменилась; status — сайт/API отвечает.</summary>
        public string Kind { get; set; } = "list";
        public string Color { get; set; } = "#8E8E93";
    }

    /// <summary>
    /// Своя интеграция: любой JSON API, число с порогами, изменение страницы или проверка доступности.
    /// Настраивается полями в карточке (адрес, заголовки, пути в JSON), всё остальное — как у встроенных: опрос,
    /// записи на странице «Сервисы», всплывашки о новом и пересылка важного на телефон.
    /// </summary>
    public class CustomHub : Integration
    {
        public readonly CustomHubDef Def;
        public CustomHub(CustomHubDef d) { Def = d; }

        /// <summary>Удалена. Опрос мог ещё идти, а поле — сохраняться: их запись не должна вернуть удалённое в настройки.</summary>
        internal bool Gone;
        readonly IntegrationConfig _gone = new();
        public override IntegrationConfig Cfg => Gone ? _gone : base.Cfg;

        public override string Key => "x:" + Def.Id;
        public override string Name => Def.Name;
        public override string Glyph => Def.Kind switch { "value" => "", "page" => "", "status" => "", _ => "" };
        public override string Color => Def.Color;
        public override string Desc => Def.Kind switch
        {
            "value" => "Своя интеграция: число из JSON (курс, температура, баланс, счётчик) — всплывашка, когда выходит за пороги",
            "page" => "Своя интеграция: следит за страницей сайта и сообщает, когда она изменилась (цена, наличие, расписание)",
            "status" => "Своя интеграция: проверяет, что сайт или API отвечает, и сообщает, когда он упал и поднялся",
            _ => "Своя интеграция: записи из любого JSON API — новые показываются всплывашкой",
        };
        public override string Help => Def.Kind switch
        {
            "list" => "Путь в JSON — через точку, номер в квадратных скобках: data.items, items[0].title, user.login. Пусто в «Список» — ответ сам является списком",
            "value" => "Путь к числу: bitcoin.usd, main.temp, data[0].price",
            "page" => "Необязательное регулярное выражение вырежет нужный кусок (например, цену): (\\d[\\d\\s]*) ₴ — иначе сравнивается весь текст страницы",
            _ => null,
        };
        public override int PollSeconds => (int)Math.Clamp(Math.Round(Number(V("interval")) ?? 15), 1, 1440) * 60;

        public override HubField[] Fields
        {
            get
            {
                var f = new List<HubField> { new("url", "Адрес", "https://…") };
                if (Def.Kind is "list" or "value" or "status")
                    f.Add(new HubField("headers", "Заголовки", "по строке «Имя: значение», например Authorization: Bearer …", "multikey", Required: false));
                switch (Def.Kind)
                {
                    case "list":
                        f.Add(new("items", "Список", "путь к массиву, например data.items", Required: false));
                        f.Add(new("title", "Заголовок записи", "например title или name"));
                        f.Add(new("sub", "Подпись", "например author.name", Required: false));
                        f.Add(new("link", "Ссылка", "например url", Required: false));
                        f.Add(new("id", "Уникальный id", "по нему видно новые записи; пусто — заголовок", Required: false));
                        f.Add(new("notify", "Всплывашка о новых записях", "", "bool", Required: false, Default: "1"));
                        break;
                    case "value":
                        f.Add(new("value", "Путь к числу", "например bitcoin.usd"));
                        f.Add(new("label", "Подпись", "например «Биткоин»", Required: false));
                        f.Add(new("unit", "Единица", "$, °C, ₴", Required: false));
                        f.Add(new("above", "Сообщить, если больше", "", Required: false));
                        f.Add(new("below", "Сообщить, если меньше", "", Required: false));
                        f.Add(new("change", "Сообщить при изменении на, %", "например 5", Required: false));
                        break;
                    case "page":
                        f.Add(new("regex", "Что сравнивать (регулярное выражение)", "", Required: false));
                        break;
                    case "status":
                        f.Add(new("expect", "Ожидаемый текст в ответе", "", Required: false));
                        break;
                }
                f.Add(new("important", "Важное — на телефон и со звуком", "", "bool", Required: false, Default: "0"));
                f.Add(new("interval", "Как часто, мин", "15", Required: false, Default: "15"));
                return f.ToArray();
            }
        }

        // ------------------------------------------------------------------
        //  Запрос и пути в JSON
        // ------------------------------------------------------------------

        /// <summary>Адрес, как его вводят люди: «example.com/api» без https:// тоже годится.</summary>
        string Address
        {
            get
            {
                var u = Integrations.FullUrl(V("url"));
                if (u.Contains("OWNER/REPO")) throw new InvalidOperationException("замени OWNER/REPO в адресе на свой репозиторий");
                return Uri.TryCreate(u, UriKind.Absolute, out var a) && a.Scheme is "http" or "https" ? u : throw new UriFormatException("неверный адрес");
            }
        }

        /// <summary>Адрес для уведомления: оно может уйти в Telegram или Discord, поэтому ссылку с ключом внутри не показываем.</summary>
        string Link => HasSecret(Address) ? null : Address;

        internal static bool HasSecret(string url) =>
            Regex.IsMatch(url, @"[?&][\w.\-]*(key|token|secret|signature|\bsig|auth|passw|pwd|appid)[\w.\-]*=[^&#]", RegexOptions.IgnoreCase) || Regex.IsMatch(url, @"^[a-z]+://[^/?#]*@", RegexOptions.IgnoreCase);

        async Task<(int Code, string Body, double Ms)> Fetch()
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Address);
            // ключ из заголовков по http:// прочитал бы любой на пути; домашняя сеть и этот ПК — можно
            if (req.RequestUri.Scheme == "http" && !NIsland.Core.Sys.IsLocalNet(req.RequestUri.Host) && Regex.IsMatch(V("headers"), @"^[^:\n]*(auth|key|token|secret|cookie)[^:\n]*:", RegexOptions.IgnoreCase | RegexOptions.Multiline))
                throw new InvalidOperationException("адрес начинается с http:// — ключ из заголовков ушёл бы открытым текстом, поставь https://");
            foreach (var line in (V("headers") ?? "").Split('\n'))
            {
                int c = line.IndexOf(':');
                if (line.Any(ch => ch > 126)) throw new InvalidOperationException("в заголовках можно только латинские буквы, цифры и знаки");
                if (c > 0) req.Headers.TryAddWithoutValidation(line[..c].Trim(), line[(c + 1)..].Trim());
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var res = await Http.SendAsync(req);
            double ms = sw.Elapsed.TotalMilliseconds;
            return ((int)res.StatusCode, Decode(await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.CharSet), ms);
        }

        /// <summary>Ответ сервера с ошибкой — причина словами самого сервера, если она есть.</summary>
        static void Check(int code, string body)
        {
            if (code < 400) return;
            if (code is 401 or 403 or 404 or 429 or >= 500) throw new HttpRequestException(Integrations.Snip(body), null, (System.Net.HttpStatusCode)code);
            var why = body.TrimStart().StartsWith('<') ? "" : Integrations.Snip(body);
            throw new InvalidOperationException($"ответ {code}" + (why != "" ? ": " + why : ""));
        }

        static JsonDocument Json(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) throw new InvalidOperationException("сервер прислал пустой ответ");
            if (body.TrimStart().StartsWith('<')) throw new InvalidOperationException("по этому адресу веб-страница, а не данные — нужен адрес API");
            return JsonDocument.Parse(body);
        }

        /// <summary>В поле с числом написано не число — говорим об этом, а не молча живём без порога.</summary>
        void NeedNumbers(params string[] keys)
        {
            foreach (var k in keys)
                if (V(k) is { Length: > 0 } s && Number(s) == null)
                    throw new InvalidOperationException($"в поле «{T(Fields.First(f => f.Key == k).Label)}» должно быть число");
        }

        /// <summary>Текст ответа: кодировка из заголовка, иначе из самой страницы (meta charset), иначе UTF-8.</summary>
        internal static string Decode(byte[] data, string charset)
        {
            var head = Encoding.ASCII.GetString(data, 0, Math.Min(2048, data.Length));
            foreach (var name in new[] { charset, Regex.Match(head, @"<meta[^>]+charset\s*=\s*[""']?\s*([\w\-]+)", RegexOptions.IgnoreCase).Groups[1].Value })
                if (!string.IsNullOrWhiteSpace(name))
                    try { return Encoding.GetEncoding(name.Trim('"', '\'', ' ')).GetString(data).TrimStart('\uFEFF'); }
                    catch (ArgumentException) { }
            return Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        }

        /// <summary>Число из ответа: 41.2, «1 234,56», «$96,123.40», «12 °C». Дата или телефон числом не считаются.</summary>
        internal static double? Number(string s)
        {
            s = (s ?? "").Trim();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain)) return double.IsFinite(plain) ? plain : null;
            var m = Regex.Match(s, @"^[^\d\-]{0,12}(-?\s?\d[\d\s\u00A0\u202F.,'’]*)\D{0,16}$");
            if (!m.Success) return null;
            var n = Regex.Replace(m.Groups[1].Value, @"[\s\u00A0\u202F'’]", "").TrimEnd('.', ',');
            int dot = n.LastIndexOf('.'), comma = n.LastIndexOf(',');
            // дробная часть — после последнего знака; если один и тот же знак встречается несколько раз, это разделитель тысяч
            if (dot >= 0 && comma >= 0) n = dot > comma ? n.Replace(",", "") : n.Replace(".", "").Replace(',', '.');
            else if (comma >= 0) n = n.Count(c => c == ',') > 1 ? n.Replace(",", "") : n.Replace(',', '.');
            else if (n.Count(c => c == '.') > 1) n = n.Replace(".", "");
            return double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }

        /// <summary>Путь «a.b[0].c» в JSON. Пустой путь — сам элемент, [-1] — последний, ["имя.с точкой"] — имя как есть, «$.» в начале можно.</summary>
        public static JsonElement? Path(JsonElement root, string path)
        {
            var cur = root;
            path = (path ?? "").Trim();
            if (path.StartsWith("$.") || path == "$" || path.StartsWith("$[")) path = path[1..];
            foreach (Match m in Regex.Matches(path, @"\[\s*(?:""([^""]+)""|'([^']+)')\s*\]|\[\s*(-?\d+)\s*\]|([^.\[\]]+)"))
            {
                var name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value.Trim();
                if (m.Groups[3].Success || cur.ValueKind == JsonValueKind.Array)
                {
                    if (cur.ValueKind != JsonValueKind.Array || !int.TryParse(m.Groups[3].Success ? m.Groups[3].Value : name, out var i)) return null;
                    if (i < 0) i += cur.GetArrayLength();
                    if (i < 0 || i >= cur.GetArrayLength()) return null;
                    cur = cur[i];
                    continue;
                }
                if (cur.ValueKind != JsonValueKind.Object) return null;
                if (!cur.TryGetProperty(name, out var next))
                {
                    // «Title» вместо «title» — частая описка
                    next = cur.EnumerateObject().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
                    if (next.ValueKind == JsonValueKind.Undefined) return null;
                }
                cur = next;
            }
            return cur;
        }

        static string Text(JsonElement? e)
        {
            if (e is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "";
            // заголовки часто приходят с &amp; и &#39; и с разметкой внутри
            var s = v.ValueKind == JsonValueKind.String ? Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(v.GetString(), @"</?(b|i|u|em|strong|a|p|br|span|div|code|pre|img|h\d|ul|ol|li|small|mark)\b[^<>]*>", " ", RegexOptions.IgnoreCase)), @"\s+", " ").Trim() : v.ToString();
            return s.Length > 300 ? s[..300] + "…" : s;
        }

        void Say(string title, string sub, string url)
        {
            if (Gone) return;
            bool imp = Flag("important");
            Notify(title, sub, url, important: imp);
        }

        public override async Task Poll()
        {
            if (string.IsNullOrWhiteSpace(V("url"))) throw new InvalidOperationException("Укажи адрес");
            NeedNumbers(Def.Kind == "value" ? new[] { "interval", "above", "below", "change" } : new[] { "interval" });
            // поменяли адрес или путь — прошлые записи и значения больше не для сравнения: иначе пришла бы пачка ложных «новых»
            var src = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", new[] { "url", "items", "id", "value", "regex", "expect" }.Select(V)))))[..12];
            if (St("src") != src)
            {
                if (St("src") != null) foreach (var k in Cfg.State.Keys.ToList()) SetSt(k, null);
                _page = null;
                SetSt("src", src);
            }
            switch (Def.Kind)
            {
                case "list": await PollList(); break;
                case "value": await PollValue(); break;
                case "page": await PollPage(); break;
                default: await PollStatus(); break;
            }
        }

        async Task PollList()
        {
            var (code, body, _) = await Fetch();
            Check(code, body);
            using var doc = Json(body);
            var at = Path(doc.RootElement, V("items"));
            // обычно это массив, но бывает и словарь «ключ → запись»
            var list = at switch
            {
                { ValueKind: JsonValueKind.Array } a => a.EnumerateArray().Take(200).ToList(),
                { ValueKind: JsonValueKind.Object } o when V("items") != "" || o.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Object) => o.EnumerateObject().Select(p => p.Value).Take(200).ToList(),
                _ => throw new InvalidOperationException(V("items") == "" ? "ответ — не список: укажи путь к нему в поле «Список»" : $"По пути «{V("items")}» нет списка — проверь поле «Список»"),
            };
            Uri.TryCreate(Address, UriKind.Absolute, out var root);
            var rows = new List<HubRow>();
            var seen = Seen("seen", '\u0001');
            bool first = St("seen") == null;
            var ids = new List<string>();
            var fresh = new List<HubRow>();
            foreach (var item in list)
            {
                var title = Text(Path(item, V("title")));
                if (title == "") continue;
                var sub = V("sub") != "" ? Text(Path(item, V("sub"))) : "";
                string link = V("link") != "" ? Text(Path(item, V("link"))) : "";
                link = link != "" && Uri.TryCreate(root, link, out var abs) && abs.Scheme is "http" or "https" ? abs.AbsoluteUri : null;
                var id = V("id") != "" && Text(Path(item, V("id"))) is { Length: > 0 } given ? given : title;
                var row = new HubRow { Title = title, Sub = sub, Url = link };
                if (!first && !seen.Contains(id) && !ids.Contains(id)) fresh.Add(row);
                ids.Add(id);
                if (rows.Count < 30) rows.Add(row);
            }
            if (rows.Count == 0 && list.Count > 0) throw new InvalidOperationException($"в записях нет поля «{V("title")}» — проверь «Заголовок записи»");
            if (Flag("notify"))
            {
                foreach (var r in fresh.Take(3)) Say(Name + ": " + r.Title, r.Sub, r.Url);
                if (fresh.Count > 3) Say(Name, $"и ещё новых записей: {fresh.Count - 3}", null);
            }
            Remember("seen", ids, 600, '\u0001');
            if (first && ids.Count == 0) SetSt("seen", "\u0001");   // пустой список — тоже начало отсчёта
            Rows = rows;
            Status = $"Записей: {rows.Count}{(list.Count > rows.Count ? "+" : "")} · {Clock}";
        }

        async Task PollValue()
        {
            var (code, body, _) = await Fetch();
            Check(code, body);
            using var doc = Json(body);
            var raw = Text(Path(doc.RootElement, V("value")));
            if (raw == "") throw new InvalidOperationException($"По пути «{V("value")}» ничего нет");
            if (Number(raw) is not { } v) throw new InvalidOperationException($"По пути «{V("value")}» не число: «{(raw.Length > 60 ? raw[..60] + "…" : raw)}»");
            string label = V("label") is { Length: > 0 } l ? l : Name, unit = V("unit");
            string Show(double x) => x.ToString(Math.Abs(x) >= 100 ? "#,0.##" : Math.Abs(x) >= 0.01 || x == 0 ? "0.####" : "0.##########", CultureInfo.InvariantCulture).Replace(',', ' ') + (unit != "" ? " " + unit : "");
            double? prev = double.TryParse(St("last"), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
            double Lim(string k) => Number(V(k)) ?? double.NaN;
            double above = Lim("above"), below = Lim("below"), change = Lim("change");
            // пороги: сообщаем один раз при пересечении, а не на каждом опросе
            string zone = !double.IsNaN(above) && v > above ? "above" : !double.IsNaN(below) && v < below ? "below" : "ok";
            if (zone != (St("zone") ?? "ok") && zone != "ok")
                Say($"{label}: {Show(v)}", zone == "above" ? $"выше {Show(above)}" : $"ниже {Show(below)}", Link);
            SetSt("zone", zone);
            if (double.IsNaN(change) || change <= 0) SetSt("base", null);   // выключено — старую точку отсчёта не храним
            else if (!double.TryParse(St("base"), NumberStyles.Float, CultureInfo.InvariantCulture, out var basis) || basis == 0) SetSt("base", (prev is double pv && pv != 0 ? pv : v).ToString(CultureInfo.InvariantCulture));
            else if ((v - basis) / Math.Abs(basis) * 100 is var pct && Math.Abs(pct) >= change)
            {
                Say($"{label}: {(pct > 0 ? "+" : "")}{pct.ToString("0.#", CultureInfo.InvariantCulture)}%", $"{Show(basis)} → {Show(v)}", Link);
                SetSt("base", v.ToString(CultureInfo.InvariantCulture));
            }
            SetSt("last", v.ToString(CultureInfo.InvariantCulture));
            Rows = new List<HubRow> { new() { Title = $"{label}: {Show(v)}", Sub = (prev is double q && q != v ? T("было") + $" {Show(q)} · " : "") + Clock, Url = null } };
            Status = Rows[0].Title;
        }

        async Task PollPage()
        {
            var (code, body, _) = await Fetch();
            if (code >= 400) throw new HttpRequestException("страница ответила " + code, null, (System.Net.HttpStatusCode)code);
            string text, rx = V("regex");
            if (rx != "")
            {
                Match m;
                try { m = Regex.Match(body, rx, RegexOptions.Singleline, TimeSpan.FromSeconds(2)); }
                catch (RegexMatchTimeoutException) { throw new InvalidOperationException("выражение слишком сложное — упрости его"); }
                catch (ArgumentException e) { throw new InvalidOperationException("ошибка в выражении: " + e.Message); }
                if (!m.Success)
                {
                    // один раз могла прийти «проверка браузера» вместо страницы — о пропаже говорим после трёх опросов подряд
                    if (St("hash") == null) throw new InvalidOperationException("выражение ничего не нашло на странице");
                    int miss = (int)Integrations.Num(St("miss")) + 1;
                    SetSt("miss", miss.ToString());
                    if (miss == 3) Say(Name, "На странице больше нет того, за чем следим", Link);
                    Status = $"Не найдено на странице · {Clock}";
                    return;
                }
                SetSt("miss", null);
                text = Text(m.Groups.Count > 1 ? m.Groups[1].Value : m.Value);
            }
            else
            {
                // весь текст страницы без разметки, скриптов и пробелов — чтобы не реагировать на смену рекламы и счётчиков
                var t = Regex.Replace(body, @"<!--[\s\S]*?-->|<(script|style|noscript|template|svg)\b[\s\S]*?</\1\s*>", " ", RegexOptions.IgnoreCase);
                text = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(t, "<[^>]+>", " ")), @"\s+", " ").Trim();
                if (text == "") throw new InvalidOperationException("на странице нет текста — она собирается скриптами, следить за ней не получится");
            }
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
            var old = St("hash");
            if (old != null && old != hash)
                Say(Name + " — изменилось", rx != "" ? (St("text") is { Length: > 0 } was ? $"{was} → {text}" : text) : _page != null ? Diff(_page, text) : "Страница обновилась", Link);
            if (old != hash) { SetSt("hash", hash); SetSt("changed", old == null ? null : DateTime.Now.ToString("o")); }
            if (rx != "") SetSt("text", text.Length > 200 ? text[..200] : text); else _page = text;
            Rows = new List<HubRow>
            {
                new() { Title = rx != "" ? text : Name, Url = Address,
                        Sub = DateTime.TryParse(St("changed"), null, DateTimeStyles.RoundtripKind, out var ca) ? T("изменилось") + " " + ca.ToString("d MMM, HH:mm", Fmt.Ru) : T("пока без изменений") },
            };
            Status = "Проверено " + Clock;
        }

        static string Text(string html) => Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

        string _page;   // прошлый текст страницы — только в памяти, чтобы показать, что именно поменялось

        /// <summary>Что появилось в тексте (или исчезло) — кусок между общим началом и общим концом.</summary>
        internal static string Diff(string a, string b)
        {
            int i = 0, ea = a.Length, eb = b.Length;
            while (i < ea && i < eb && a[i] == b[i]) i++;
            while (ea > i && eb > i && a[ea - 1] == b[eb - 1]) { ea--; eb--; }
            // до границ слов, чтобы не показывать половинки
            while (i > 0 && !char.IsWhiteSpace(b[i - 1])) i--;
            while (eb > 0 && !char.IsWhiteSpace(b[eb - 1]) && eb < b.Length && ea < a.Length && !char.IsWhiteSpace(b[eb])) { eb++; ea++; }
            static string Cut(string s) => s.Length > 120 ? s[..120] + "…" : s;
            var now = b[i..Math.Max(i, eb)].Trim();
            return now != "" ? Cut(now) : "убрали: " + Cut(a[i..Math.Max(i, ea)].Trim());
        }

        async Task PollStatus()
        {
            bool up = false;
            string why = "";
            for (int attempt = 0; attempt < 2 && !up; attempt++)
            {
                if (attempt > 0) await Task.Delay(4000);   // одиночный сбой — ещё не «упал»
                try
                {
                    var (code, body, ms) = await Fetch();
                    up = code < 400 && (V("expect") == "" || body.Contains(V("expect"), StringComparison.OrdinalIgnoreCase));
                    why = code >= 400 ? T("ответ") + " " + code : !up ? T("нет ожидаемого текста") : $"{ms:0} {T("мс")}";
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.IO.IOException) { why = T(Integrations.Reason(e)); }
            }
            if (!up && !await UptimeHub.Online()) throw new HttpRequestException("нет интернета");
            var was = St("up");
            if (was != (up ? "1" : "0") && (was != null || !up)) Say(up ? $"{Name} снова работает" : $"{Name} не отвечает", why, Link);
            SetSt("up", up ? "1" : "0");
            Rows = new List<HubRow> { new() { Title = (up ? "● " : "○ ") + Name, Sub = why + " · " + Clock, Url = Address } };
            Status = up ? "Работает ✓" : "Не отвечает: " + why;
        }
    }

    /// <summary>Свои интеграции: создать из шаблона, удалить.</summary>
    public static class CustomHubs
    {
        public record Template(string Name, string Kind, string Color, (string Key, string Value)[] Values, string Note);

        public static readonly Template[] Templates =
        {
            new("Свой JSON API", "list", "#8E8E93", Array.Empty<(string, string)>(), "Пустая — заполни адрес и пути сам"),
            new("Число с порогами", "value", "#30D158", Array.Empty<(string, string)>(), "Курс, температура, баланс — с уведомлением при выходе за пороги"),
            new("Изменилась страница", "page", "#FF9F0A", Array.Empty<(string, string)>(), "Цена товара, наличие, расписание, новости на сайте"),
            new("Сайт работает?", "status", "#FF453A", Array.Empty<(string, string)>(), "Сообщит, когда сайт упал и когда поднялся"),
            new("Биткоин (CoinGecko)", "value", "#F7931A", new[] { ("url", "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd"), ("value", "bitcoin.usd"), ("label", "Биткоин"), ("unit", "$"), ("change", "5"), ("interval", "30") }, "Курс и скачки больше 5%"),
            new("Задачи (issues) репозитория GitHub", "list", "#24292E", new[] { ("url", "https://api.github.com/repos/OWNER/REPO/issues?state=open"), ("title", "title"), ("sub", "user.login"), ("link", "html_url"), ("id", "id"), ("interval", "30") }, "Замени OWNER/REPO"),
            new("Hacker News по слову", "list", "#FF6600", new[] { ("url", "https://hn.algolia.com/api/v1/search_by_date?tags=story&query=windows"), ("items", "hits"), ("title", "title"), ("sub", "author"), ("link", "url"), ("id", "objectID"), ("interval", "60") }, "Замени слово в конце адреса"),
            new("Погода по координатам (Open-Meteo)", "value", "#0A84FF", new[] { ("url", "https://api.open-meteo.com/v1/forecast?latitude=50.45&longitude=30.52&current=temperature_2m"), ("value", "current.temperature_2m"), ("label", "Температура"), ("unit", "°C"), ("below", "0"), ("interval", "30") }, "Сообщит о морозе"),
            new("Новые вопросы Stack Overflow по тегу", "list", "#F48024", new[] { ("url", "https://api.stackexchange.com/2.3/questions?order=desc&sort=creation&site=stackoverflow&tagged=c%23"), ("items", "items"), ("title", "title"), ("sub", "owner.display_name"), ("link", "link"), ("id", "question_id"), ("interval", "30") }, "Замени тег в адресе"),
        };

        public static CustomHub Create(Template t, string name = null)
        {
            var def = new CustomHubDef { Name = string.IsNullOrWhiteSpace(name) ? t.Name : name.Trim(), Kind = t.Kind, Color = t.Color };
            Store.Settings.CustomHubs ??= new();
            Store.Settings.CustomHubs.Add(def);
            var hub = new CustomHub(def);
            Integrations.Add(hub);
            foreach (var (k, v) in t.Values) Integrations.SetValue(hub, k, v);
            Store.SaveSettings();
            return hub;
        }

        public static void Remove(CustomHub hub)
        {
            Integrations.SetEnabled(hub, false);
            hub.Gone = true;
            Integrations.Drop(hub);
            Store.Settings.CustomHubs?.RemoveAll(d => d.Id == hub.Def.Id);
            Store.Settings.Integrations?.Remove(hub.Key);
            Store.SaveSettings();
            Integrations.RaiseChanged();
        }

        public static void Rename(CustomHub hub, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            hub.Def.Name = name.Trim();
            Store.SaveSettings();
        }

        /// <summary>При запуске — добавить сохранённые свои интеграции к встроенным.</summary>
        public static void Load()
        {
            var defs = Store.Settings.CustomHubs ??= new();
            // файл настроек могли править руками: пустые записи и записи без номера не должны мешать запуску
            defs.RemoveAll(d => d == null);
            foreach (var d in defs) { if (string.IsNullOrWhiteSpace(d.Id)) d.Id = Guid.NewGuid().ToString("N")[..8]; if (string.IsNullOrWhiteSpace(d.Name)) d.Name = "Мой сервис"; }
            // настройки (и ключи) сервисов, которых уже нет
            if (Store.Settings.Integrations is { } cfg && cfg.Keys.Where(k => k.StartsWith("x:") && defs.All(d => "x:" + d.Id != k)).ToList() is { Count: > 0 } lost)
            {
                foreach (var k in lost) cfg.Remove(k);
                Store.SaveSettings();
            }
            foreach (var d in defs)
                if (Integrations.Get("x:" + d.Id) == null)
                {
                    var hub = new CustomHub(d);
                    Integrations.Add(hub);
                    // заголовки с ключами до 3.0 лежали открытым текстом — шифруем, как остальные ключи
                    if (hub.Cfg.Values.TryGetValue("headers", out var h) && h?.Contains(':') == true) { hub.Cfg.Values["headers"] = Secret.Protect(h); Store.SaveSettings(); }
                }
        }
    }
}
