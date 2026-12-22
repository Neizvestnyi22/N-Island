using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Проверки разбора данных с известным ответом: календари, ленты, письма, домены, числа, фото, QR — и опрос своих интеграций с маленького сервера на этом же ПК.</summary>
    internal static partial class SelfTest
    {
        sealed class Check
        {
            public readonly StringBuilder Log = new();
            public int Bad, Good;
            public void Is(string name, object got, object want)
            {
                bool ok = Equals(got?.ToString() ?? "", want?.ToString() ?? "");
                if (ok) Good++; else { Bad++; Log.AppendLine($"FAIL {name}: получили «{got}», ждали «{want}»"); }
            }
            public void True(string name, bool ok) => Is(name, ok, true);
            public int Save(string output)
            {
                Log.Insert(0, $"проверок {Good + Bad}, ошибок {Bad}\n");
                File.WriteAllText(output, Log.ToString(), new UTF8Encoding(true));
                return Bad == 0 ? 0 : 1;
            }
        }

        /// <summary>Крошечный HTTP-сервер на 127.0.0.1: отвечает тем, что сейчас положили в Reply.</summary>
        sealed class TinyServer : IDisposable
        {
            readonly TcpListener _l = new(IPAddress.Loopback, 0);
            public Func<string, (int Code, string Type, byte[] Body)> Reply;
            public string Url => $"http://127.0.0.1:{((IPEndPoint)_l.LocalEndpoint).Port}/";
            public string LastRequest = "";
            public TinyServer() { _l.Start(); _ = Loop(); }
            async Task Loop()
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _l.AcceptTcpClientAsync(); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
                    _ = Task.Run(async () =>
                    {
                        using (c)
                        {
                            var s = c.GetStream();
                            var buf = new byte[16384];
                            int n = await s.ReadAsync(buf);
                            var all = new MemoryStream();
                            all.Write(buf, 0, n);
                            // тело запроса может прийти вторым куском
                            while (true)
                            {
                                LastRequest = Encoding.UTF8.GetString(all.ToArray());
                                int head = LastRequest.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                                var len = System.Text.RegularExpressions.Regex.Match(LastRequest, @"\r\nContent-Length: (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                if (head < 0 || !len.Success || Encoding.UTF8.GetByteCount(LastRequest[(head + 4)..]) >= int.Parse(len.Groups[1].Value) || (n = await s.ReadAsync(buf)) <= 0) break;
                                all.Write(buf, 0, n);
                            }
                            var (code, type, body) = Reply(LastRequest.Split(' ') is { Length: > 1 } p ? p[1] : "/");
                            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                            await s.WriteAsync(body);
                        }
                    });
                }
            }
            public void Dispose() => _l.Stop();
        }

        static async Task<int> ParseTest(string output)
        {
            var c = new Check();
            foreach (var part in new Action[] { () => Numbers(c), () => Calendars(c), () => Feeds(c), () => Letters(c), () => Domains(c), () => Tools(c), () => Radio(c), () => Photos(c, output) })
                try { part(); } catch (Exception e) { c.Is("сбой", e, ""); }
            foreach (var part in new Func<Check, Task>[] { Hubs, OwnHubs, OwnAi })
                try { await part(c); } catch (Exception e) { c.Is("сбой", e, ""); }
            return c.Save(output);
        }

        /// <summary>Живая проверка сайтов и ссылок: настоящие адреса, известные ответы. Сервис не ответил — это видно в отчёте.</summary>
        static async Task<int> OsintTest(string output)
        {
            var sb = new StringBuilder();
            async Task Run(string name, Func<Task<string>> f)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string r;
                try { r = await f(); } catch (Exception e) { r = "FAIL " + e.GetType().Name + ": " + e.Message; }
                sb.AppendLine($"== {name} ({sw.ElapsedMilliseconds} мс)\n{r}");
            }
            static string Tab(List<(string K, string V)> l) => string.Join("\n", l.Select(x => $"  {x.K}: {x.V}"));
            foreach (var u in new[] { "https://github.com", "http://example.com", "paypal.com.secure-login.xyz", "8.8.8.8", "neverssl.com", "https://bit.ly/3xyz" })
                await Run("ссылка " + u, async () => { var r = await Osint.CheckLink(u); return $"  {r}\n" + string.Join("\n", r.Signals.Select(s => "  " + s)); });
            foreach (var d in new[] { "example.com", "malware.testcategory.com", "isitblocked.org" }) await Run("чёрный список " + d, async () => await Osint.Blocked(d) is { } b ? $"  спросили: {string.Join(", ", b.Asked)}; нашли: {string.Join(", ", b.Hit)}" : "  нет ответа");
            await Run("короткая", async () => string.Join(" → ", await Osint.Unshorten("https://tinyurl.com/2tx")));
            foreach (var d in new[] { "github.com", "privatbank.ua", "bbc.co.uk", "nic.ru" }) await Run("whois " + d, async () => Tab(await Osint.Whois(d)));
            await Run("dns", async () => Tab(await Osint.DnsRecords("github.com")));
            await Run("сертификат", async () => Tab(await Osint.Certificate("github.com")));
            await Run("поддомены", async () => { var l = await Osint.Subdomains("privatbank.ua"); return $"  {l.Count}: " + string.Join(", ", l.Take(8)); });
            await Run("двойники", async () => { var l = await Osint.Lookalikes("privatbank.ua"); return $"  {l.Count}\n" + string.Join("\n", l.Take(8).Select(x => "  " + x)); });
            await Run("архив", async () => "  " + await Osint.Wayback("github.com"));
            await Run("ip", async () => Tab(await Osint.Ip("8.8.8.8")));
            await Run("ip v6", async () => Tab(await Osint.Ip("2606:4700:4700::1111")));
            await Run("ip домашний", async () => Tab(await Osint.Ip("192.168.1.1")));
            await Run("заголовки", async () => Tab(await Osint.Headers("github.com")));
            await Run("порты", async () => Tab(await Osint.Ports("example.com")));
            await Run("утечки", async () => "  " + await Osint.PasswordLeaks("password"));
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        static void Numbers(Check c)
        {
            foreach (var (s, want) in new (string, double?)[]
                     {
                         ("41.2", 41.2), ("-3", -3), ("1e3", 1000), ("1 234,56", 1234.56), ("$96,123.40", 96123.4), ("1.234.567", 1234567), ("1,234,567", 1234567), ("41,25 ₴", 41.25),
                         ("12 °C", 12), ("1\u00A0250 грн", 1250), ("42.", 42), ("1.250,75 €", 1250.75), ("2026-12-22", null), ("abc", null), ("", null), ("NaN", null), ("10/12", null),
                     }) c.Is("число " + s, CustomHub.Number(s)?.ToString("R"), want?.ToString("R"));
            c.Is("Num", Integrations.Num("7,5 %"), 7.5);
            c.Is("Usd крупно", Integrations.Usd(96123.4), "$96,123");
            c.Is("Usd мелко", Integrations.Usd(0.00001234), "$0.00001234");
            c.Is("BaseUrl дом", Integrations.BaseUrl("homeassistant.local:8123/"), "http://homeassistant.local:8123");
            c.Is("BaseUrl сеть", Integrations.BaseUrl("192.168.1.5"), "http://192.168.1.5");
            c.Is("BaseUrl сайт", Integrations.BaseUrl("ntfy.sh"), "https://ntfy.sh");
            using var j = System.Text.Json.JsonDocument.Parse("{\"a\":{\"b\":[{\"c\":5}]},\"d\":[[1,2],[3]]}");
            c.Is("путь", CustomHub.Path(j.RootElement, "a.b[0].c"), 5);
            c.Is("путь массив", CustomHub.Path(j.RootElement, "d[0][1]"), 2);
            c.Is("путь нет", CustomHub.Path(j.RootElement, "a.x.y"), null);
            c.Is("разница", CustomHub.Diff("Цена 100 грн сегодня", "Цена 250 грн сегодня"), "250");
            c.Is("разница убрали", CustomHub.Diff("один два три", "один три"), "убрали: два");
            c.Is("cp1251", CustomHub.Decode(Encoding.GetEncoding(1251).GetBytes("<meta charset=\"windows-1251\">Привет"), null).EndsWith("Привет"), true);
        }

        static void Calendars(Check c)
        {
            string Wrap(string body) => "BEGIN:VCALENDAR\r\n" + body.Replace("\n", "\r\n") + "END:VCALENDAR\r\n";
            string Ev(string body) => "BEGIN:VEVENT\n" + body + "\nEND:VEVENT\n";
            string Show(string ics, DateTime from, DateTime to) => string.Join(" | ", Ics.Parse(Wrap(ics), from, to).Select(e => e.Start.ToString(e.AllDay ? "dd.MM" : "dd.MM HH:mm") + " " + e.Title));
            var a = new DateTime(2026, 11, 1);
            c.Is("неделя", Show(Ev("DTSTART:20261102T090000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE\nSUMMARY:X"), a, a.AddDays(10)), "02.11 09:00 X | 04.11 09:00 X | 09.11 09:00 X");
            c.Is("исключение", Show(Ev("DTSTART:20261102T090000\nRRULE:FREQ=DAILY;COUNT=3\nEXDATE:20261103T090000\nSUMMARY:X"), a, a.AddDays(10)), "02.11 09:00 X | 04.11 09:00 X");
            c.Is("до", Show(Ev("DTSTART;VALUE=DATE:20261102\nRRULE:FREQ=DAILY;UNTIL=20261103\nSUMMARY:X"), a, a.AddDays(10)), "02.11 X | 03.11 X");
            c.Is("через неделю", Show(Ev("DTSTART:20261102T090000\nRRULE:FREQ=WEEKLY;INTERVAL=2\nSUMMARY:X"), a, a.AddDays(20)), "02.11 09:00 X | 16.11 09:00 X");
            c.Is("последняя пятница", Show(Ev("DTSTART:20260130T100000\nRRULE:FREQ=MONTHLY;BYDAY=-1FR\nSUMMARY:X"), a, a.AddDays(30)), "27.11 10:00 X");
            c.Is("год", Show(Ev("DTSTART;VALUE=DATE:19990505\nRRULE:FREQ=YEARLY\nSUMMARY:ДР"), new DateTime(2026, 5, 1), new DateTime(2026, 5, 30)), "05.05 ДР");
            c.Is("склейка строк", Show(Ev("DTSTART:20261102T090000\nSUMMARY:Длинное наз\n вание\\, да"), a, a.AddDays(5)), "02.11 09:00 Длинное название, да");
            c.Is("перенос", Show(Ev("UID:1\nDTSTART:20261102T090000\nRRULE:FREQ=DAILY;COUNT=2\nSUMMARY:X") + Ev("UID:1\nRECURRENCE-ID:20261103T090000\nDTSTART:20261103T150000\nSUMMARY:Y"), a, a.AddDays(5)), "02.11 09:00 X | 03.11 15:00 Y");
            c.Is("отменено", Show(Ev("DTSTART:20261102T090000\nSTATUS:CANCELLED\nSUMMARY:X"), a, a.AddDays(5)), "");
            c.Is("мусор", Show("BEGIN:VEVENT\nDTSTART:что-то\nSUMMARY:X\nEND:VEVENT\n", a, a.AddDays(5)), "");
            var utc = Ics.Parse(Wrap(Ev("DTSTART:20261105T120000Z\nDTEND:20261105T130000Z\nSUMMARY:X")), a, a.AddDays(10)).Single();
            c.Is("UTC → местное", utc.Start, new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc).ToLocalTime());
        }

        static void Feeds(Check c)
        {
            var rss = Rss.Parse("<?xml version=\"1.0\"?><rss><channel><title>Лента</title><item><title>Один &amp;amp; два</title><link>/a</link><guid>g1</guid><pubDate>Mon, 02 Nov 2026 10:00:00 +0200</pubDate></item><item><title>Без&nbsp;даты</title><link>https://x.y/b</link></item></channel></rss>", "https://site.com/rss");
            c.Is("rss записей", rss.Count, 2);
            c.Is("rss заголовок", rss[0].Title, "Один & два");
            c.Is("rss ссылка", rss[0].Link, "https://site.com/a");
            c.Is("rss id", rss[0].Id, "g1");
            c.Is("rss дата", rss[0].At.ToUniversalTime().ToString("dd.MM HH:mm"), "02.11 08:00");
            c.Is("rss без даты", rss[1].Dated, false);
            var atom = Rss.Parse("<feed xmlns=\"http://www.w3.org/2005/Atom\"><title>A</title><entry><title>T</title><id>i1</id><link rel=\"self\" href=\"https://a/self\"/><link href=\"https://a/page\"/><updated>2026-11-02T10:00:00Z</updated></entry></feed>");
            c.Is("atom ссылка", atom.Single().Link, "https://a/page");
            var old = Rss.Parse(Encoding.GetEncoding(1251).GetBytes("<?xml version=\"1.0\" encoding=\"windows-1251\"?><rss><channel><title>Лента</title><item><title>Привет</title><guid>1</guid></item></channel></rss>"));
            c.Is("rss cp1251", old.Single().Title, "Привет");
        }

        static void Letters(Check c)
        {
            var mails = MailHub.Parse(new List<string>
            {
                "* 1 FETCH (UID 7 BODY[HEADER.FIELDS (FROM SUBJECT DATE)] {120}", "From: =?UTF-8?B?0J/RgNC40LLQtdGC?= <a@gmail.com>\r\nSubject: =?UTF-8?Q?=D0=9F=D1=80?=\r\n =?UTF-8?Q?=D0=B8_=D0=B2?=\r\nDate: Tue, 03 Nov 2026 10:00:00 +0000 (UTC)\r\n\r\n", ")",
                "* 2 FETCH (BODY[HEADER.FIELDS (FROM SUBJECT DATE)] {20}", "From: bob@x.com\r\n\r\n", " UID 9)", "a5 OK done",
            });
            c.Is("писем", mails.Count, 2);
            c.Is("от кого", mails[0].From, "Привет");
            c.Is("тема из кусков", mails[0].Subject, "При в");
            c.Is("дата", mails[0].Date?.ToUniversalTime().ToString("dd.MM HH:mm"), "03.11 10:00");
            c.Is("номер после заголовков", mails[1].Uid, 9);
            c.Is("без имени", mails[1].From, "bob@x.com");
            c.Is("папка", MailHub.Imap.Folder("Работа"), "&BCAEMAQxBD4EQgQw-");
            c.Is("папка &", MailHub.Imap.Folder("A&B"), "A&-B");
            c.Is("кавычки", MailHub.Imap.Q("a\"b\\c\r\nX"), "\"a\\\"b\\\\cX\"");
            c.Is("koi8", Osint.Decode("=?KOI8-R?B?8NLJ18XU?="), "Привет");
            var h = Osint.EmailHeaders("Received: from a.b ([IPv6:2607:f8b0::1]) by mx; Tue, 03 Nov 2026 10:00:05 +0000\nReceived: from [169.254.3.3] by a.b; Tue, 03 Nov 2026 10:00:01 +0000\nAuthentication-Results: mx; spf=pass; dkim=pass; dmarc=pass\n" +
                                       "ARC-Authentication-Results: i=1; spf=fail\nFrom: \"security@paypal.com\" <x@evil.top>\nSubject: Hi\nDate: Tue, 03 Nov 2026 10:00:00 +0000\n\n");
            c.True("письмо: внешний IPv6, не служебный", h.Items.Any(i => i.K == "IP отправителя" && i.V.StartsWith("2607:")));
            c.True("письмо: чужой адрес в имени", h.Signals.Any(s => s.Bad && s.Text.Contains("чужой адрес")));
            c.True("письмо: ARC не подменяет итог", !h.Signals.Any(s => s.Text.StartsWith("SPF не прошёл")));
            c.Is("ТТН", NovaPoshtaHub.IsTtn("20400048799000", true), true);
            c.Is("ТТН телефон", NovaPoshtaHub.IsTtn("380501234567", true), false);
            c.Is("репозиторий", ReleasesHub.RepoName("https://github.com/obsproject/obs-studio/releases"), "obsproject/obs-studio");
        }

        static void Domains(Check c)
        {
            foreach (var (h, want) in new[] { ("www.example.com", "example.com"), ("a.b.example.co.uk", "example.co.uk"), ("privatbank.ua", "privatbank.ua"), ("shop.site.com.ua", "site.com.ua"), ("x.kiev.ua", "x.kiev.ua"), ("8.8.8.8", "8.8.8.8") })
                c.Is("домен " + h, Osint.Registrable(h), want);
            c.True("подделка", Osint.Imitation("paypal.com.secure-login.xyz") != null);
            c.True("подмена букв", Osint.Imitation("xn--pypal-4ve.com") != null || Osint.Imitation("pаypal.com") != null);
            c.True("настоящий", Osint.Imitation("www.paypal.com") == null);
            c.True("настоящий google.com.ua", Osint.Imitation("google.com.ua") == null);
            c.True("опечатка", Osint.Typo("gooogle.com") != null || Osint.Imitation("gooogle.com") != null);
            c.True("обычный сайт", Osint.Imitation("nisland-weather.com") == null && Osint.Typo("weather.com") == null);
            c.True("частные", Osint.IsPrivate(IPAddress.Parse("192.168.0.1")) && Osint.IsPrivate(IPAddress.Parse("169.254.1.1")) && Osint.IsPrivate(IPAddress.Parse("fe80::1")) && !Osint.IsPrivate(IPAddress.Parse("8.8.8.8")));
            c.Is("TXT", Osint.DnsText("TXT", "\"v=spf1 \" \"-all\""), "v=spf1 -all");
            var w = Osint.WhoisFields("Domain: x.ua\ncreated: 2010-05-04 12:00:00+03\nexpires: 2027-05-04 12:00:00+03\nregistrar: ua.test\nnserver: ns1.test.ua\n");
            c.Is("whois создан", w.Created?.Year, 2010);
            c.Is("whois истекает", w.Expires?.Year, 2027);
            c.True("двойники", Osint.Variants("paypal.com").Count > 20 && Osint.Variants("paypal.com").All(v => v.Host != "paypal.com"));
        }

        static void Tools(Check c)
        {
            c.Is("base64 слово", ApiTools.Base64("test"), "dGVzdA==");
            c.Is("base64 обратно", ApiTools.Base64("0J/RgNC40LLQtdGC"), "Привет");
            c.True("единицы", ApiTools2.ConvertUnits("2 тб в кб").Replace('\u00A0', ' ').EndsWith("2 147 483 648 кб"));
            c.True("единицы мелко", ApiTools2.ConvertUnits("1 mm в mi").Contains("0,0000006"));
            c.True("единицы тысячи", ApiTools2.ConvertUnits("10 000 м в км").Contains("= 10 км"));
            c.True("единицы кривые", ApiTools2.ConvertUnits("1.2.3.. m в km").StartsWith("Формат") || ApiTools2.ConvertUnits("1.2.3.. m в km").Contains("="));
            c.True("температура", ApiTools2.ConvertUnits("100 c в f").Contains("212"));
            c.True("unix большой", ApiTools2.Unix("9223372036854775807").StartsWith("Такой даты"));
            c.True("unix мс", ApiTools2.Unix("1700000000000").Contains("2023-11-14 22:13:20"));
            c.True("цвет hsl", ApiTools2.Color("hsl(32, 100%, 50%)").Contains("#FF8800"));
            c.True("цвет rgb", ApiTools2.Color("255, 136, 0").Contains("#FF8800") && ApiTools2.Color("1234567").StartsWith("Введи"));
            c.True("регистр", ApiTools2.Case("ПРИВЕТ. КАК ДЕЛА?").Contains("Привет. Как дела?"));
            var p = ApiTools.Password();
            c.True("пароль", p.Length == 18 && p.Any(char.IsDigit) && p.Any(char.IsUpper) && p.Any(char.IsLower));
            c.Is("wifi qr", Qr.Wifi("My;Net", "a:b\\c"), "WIFI:T:WPA;S:My\\;Net;P:a\\:b\\\\c;;");
            c.Is("qr размер", Qr.Encode("HELLO").GetLength(0), 21);
            c.Is("qr максимум", Qr.Encode(new string('a', Qr.MaxBytes)).GetLength(0), 177);
            bool threw = false;
            try { Qr.Encode(new string('a', Qr.MaxBytes + 1)); } catch (InvalidOperationException) { threw = true; }
            c.True("qr слишком длинно", threw);
        }

        /// <summary>Проверка файла изнутри — на безобидных заготовках: пустой «макрос», ярлык на блокнот, обычный архив.</summary>
        static void Insides(Check c, string dir)
        {
            string P(string n) => Path.Combine(dir, n);
            string Zip(string name, params string[] entries)
            {
                using var z = new System.IO.Compression.ZipArchive(File.Create(P(name)), System.IO.Compression.ZipArchiveMode.Create);
                foreach (var e in entries) { using var w = new StreamWriter(z.CreateEntry(e.Split('|')[0]).Open()); w.Write(e.Contains('|') ? e.Split('|')[1] : "x"); }
                return P(name);
            }
            bool Bad(string path, string part) => Osint.CheckFile(path).Signals.Any(s => s.Bad && s.Text.Contains(part));
            string Item(string path, string key) => Osint.CheckFile(path).Items.FirstOrDefault(i => i.K == key).V ?? "";
            var word = Zip("a.docx", "[Content_Types].xml", "word/document.xml");
            c.Is("файл: Word", Item(word, "Что внутри на самом деле"), "документ Word");
            c.True("файл: чистый Word", !Osint.CheckFile(word).Signals.Any(s => s.Bad));
            c.True("файл: макрос", Bad(Zip("m.docm", "[Content_Types].xml", "word/document.xml", "word/vbaProject.bin"), "макросы"));
            c.True("файл: внешний шаблон", Bad(Zip("t.docx", "[Content_Types].xml", "word/_rels/settings.xml.rels|<Relationship Id=\"r1\" Type=\"http://x/attachedTemplate\" TargetMode=\"External\" Target=\"https://example.com/t.dotm\"/>"), "подгружает"));
            c.True("файл: ссылка в документе — не шаблон", !Bad(Zip("l.docx", "[Content_Types].xml", "word/_rels/document.xml.rels|<Relationship Id=\"r1\" Type=\"http://x/hyperlink\" Target=\"https://example.com/\" TargetMode=\"External\"/>"), "подгружает"));
            c.True("файл: двойное расширение в архиве", Bad(Zip("z.zip", "отчёт.pdf.exe", "readme.txt"), "двойным расширением"));
            c.True("файл: обычный архив", !Osint.CheckFile(Zip("ok.zip", "1.txt", "2.txt")).Signals.Any(s => s.Bad));
            c.True("файл: комикс и колесо — не переименованы", !Bad(Zip("k.cbz", "1.jpg"), "переименован") && !Bad(Zip("p.whl", "a.py"), "переименован"));
            File.WriteAllText(P("page.pdf"), "<!DOCTYPE html><html>x</html>");
            c.True("файл: страница вместо PDF", Bad(P("page.pdf"), "веб-страница"));
            File.WriteAllText(P("s.pdf"), "%PDF-1.4\n1 0 obj << /OpenAction << /S /JavaScript /JS (1) >> >> endobj");
            c.True("файл: скрипт в PDF", Bad(P("s.pdf"), "скрипт"));
            File.WriteAllText(P("n.pdf"), "%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj");
            c.True("файл: обычный PDF", !Osint.CheckFile(P("n.pdf")).Signals.Any(s => s.Bad));
            File.WriteAllText(P("u.url"), "[InternetShortcut]\r\nURL=file://server/share/x\r\n");
            c.True("файл: ярлык сайта на файл", Bad(P("u.url"), "не на сайт"));
            File.WriteAllBytes(P("e.jpg"), Array.Empty<byte>());
            c.Is("файл: пустой", Item(P("e.jpg"), "Что внутри на самом деле"), "ничего — файл пустой");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic lnk = shell.CreateShortcut(P("n.lnk"));
            lnk.TargetPath = Path.Combine(Environment.SystemDirectory, "notepad.exe"); lnk.Arguments = "C:\\тест файл.txt"; lnk.Save();
            c.True("файл: ярлык на блокнот", Item(P("n.lnk"), "Ярлык открывает").EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase) && Item(P("n.lnk"), "С параметрами") == "C:\\тест файл.txt" && !Osint.CheckFile(P("n.lnk")).Signals.Any(s => s.Bad));

            var t = Osint.HiddenChars("При\u200Bвет 👨\u200D👩\u200D👧 " + string.Concat("hi".Select(x => char.ConvertFromUtf32(0xE0000 + x))));
            c.True("текст: эмодзи не разваливается", t.Clean.Contains("👨\u200D👩\u200D👧") && t.Clean.StartsWith("Привет"));
            c.True("текст: спрятанная фраза", t.Found.Any(x => x.Contains("«hi»")));
            c.True("текст: чисто", Osint.HiddenChars("Обычный text без трюков").Found[0].EndsWith("✓"));
        }

        /// <summary>Разбор маяков Wi-Fi на байтах из стандарта — чужих роутеров 6 ГГц под рукой нет, а формат известен.</summary>
        static void Radio(Check c)
        {
            byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
            string B(string hex, bool privacy = true) => WifiTools.Beacon(H(hex), privacy).ToString().Replace("ApInfo { ", "").Replace(" }", "");
            const string ccmp = "000FAC04", psk = "000FAC02", sae = "000FAC08";
            c.Is("маяк WPA2", WifiTools.Beacon(H("30 14 0100" + ccmp + "0100" + ccmp + "0100" + psk + "0000"), true).Security, "WPA2");
            c.Is("маяк WPA2/WPA3", WifiTools.Beacon(H("30 18 0100" + ccmp + "0100" + ccmp + "0200" + psk + sae + "0000"), true).Security, "WPA2/WPA3");
            c.Is("маяк WPA3", WifiTools.Beacon(H("30 14 0100" + ccmp + "0100" + ccmp + "0100" + sae + "C000"), true).Security, "WPA3");
            c.Is("маяк WPA2 для фирм", WifiTools.Beacon(H("30 14 0100" + ccmp + "0100" + ccmp + "0100 000FAC01 0000"), true).Security, "WPA2-Enterprise");
            c.Is("маяк OWE", WifiTools.Beacon(H("30 14 0100" + ccmp + "0100" + ccmp + "0100 000FAC12 C000"), true).Security, "OWE");
            c.Is("маяк открытая", WifiTools.Beacon(H("00 03 414243"), false).Security, "Открытая");
            c.Is("маяк WEP", WifiTools.Beacon(H("00 03 414243"), true).Security, "WEP");
            c.Is("маяк WPA + WPS", B("DD 06 0050F2010100 DD 05 0050F20410"), "Security = WPA, Wps = True, Width = 20, Stations = -1, Busy = -1");
            c.Is("маяк загрузка", B("0B 05 0700 80 0000", false), "Security = Открытая, Wps = False, Width = 20, Stations = 7, Busy = 50");
            c.Is("маяк 40 МГц", WifiTools.Beacon(H("3D 16 2405" + new string('0', 40)), false).Width, 40);
            c.Is("маяк 80 МГц", WifiTools.Beacon(H("3D 16 2405" + new string('0', 40) + "C0 05 01 2A 00 0000"), false).Width, 80);
            c.Is("маяк 160 МГц", WifiTools.Beacon(H("C0 05 01 2A 32 0000"), false).Width, 160);
            c.Is("маяк 6 ГГц 160", WifiTools.Beacon(H("FF 0C 24 000002 00 0000 05 03 07 0F 00"), false).Width, 160);
            c.Is("маяк обрезан", WifiTools.Beacon(H("30 40 0100"), true).Security, "WEP");
            WifiAp A(int ch, string band, int width) => new("n", "aa:bb:cc:dd:ee:0" + ch % 10, -50, 100, ch, band, "", "WPA2", false, false, width);
            string Busy(WifiAp a, params int[] chs) => string.Join(",", chs.Where(x => WifiTools.Occupies(a, x)));
            c.Is("канал 36 на 80 МГц", Busy(A(36, "5 ГГц", 80), 36, 40, 44, 48, 52, 100, 149), "36,40,44,48");
            c.Is("канал 157 на 40 МГц", Busy(A(157, "5 ГГц", 40), 149, 153, 157, 161, 165), "157,161");
            c.Is("канал 100 на 20 МГц", Busy(A(100, "5 ГГц", 20), 100, 104), "100");
            c.Is("канал 37 на 6 ГГц", Busy(A(37, "6 ГГц", 80), 29, 33, 37, 41, 45, 49), "33,37,41,45");
            var link = new WifiLink("me", "11:22:33:44:55:66", "me", 90, -50, 5, "6 ГГц", "", 0, 0, "WPA3", "");
            var table = WifiTools.ChannelTable(new() { A(1, "2,4 ГГц", 20), A(5, "6 ГГц", 80) }, link);
            c.Is("6 ГГц не путаем с 2,4", table.Single(x => x.Current).Band, "6 ГГц");
            c.Is("свой канал занят соседом", table.Single(x => x.Current).Networks, 1);
            c.Is("лучший на 6 ГГц", table.Single(x => x.Best && x.Band == "6 ГГц").Channel, 21);
            c.Is("лучший на 2,4 ГГц", table.Single(x => x.Best && x.Band == "2,4 ГГц").Channel, 6);
            WifiAp N(string bssid, string sec, bool cur = false) => new("Home", bssid, -50, 100, 1, "2,4 ГГц", "", sec, cur);
            c.Is("свой роутер — не двойник", WifiTools2.Security(new() { N("11:22:33:44:55:66", "WPA2", true), N("12:22:33:44:55:67", "WPA2/WPA3") }).Max(x => x.Level), 0);
            c.Is("чужая открытая с тем же именем", WifiTools2.Security(new() { N("11:22:33:44:55:66", "WPA2", true), N("aa:bb:cc:44:55:67", "Открытая") }).Max(x => x.Level), 2);
            LanDevice D(string ip, string mac, string kind = "Устройство", string name = "") => new(ip, mac, name, kind, 1);
            var known = new System.Collections.Generic.Dictionary<string, LanSeen>();
            var home = new System.Collections.Generic.List<LanDevice> { D("192.168.1.1", "10:00:00:00:00:01", "Роутер"), D("192.168.1.5", "20:00:00:00:00:05") };
            var day = new DateTime(2026, 1, 1);
            c.Is("первый осмотр сети — новых нет", LanWatch.Mark(home, known, day).Count(x => x.New), 0);
            home.Add(D("192.168.1.9", "30:00:00:00:00:09"));
            var marked = LanWatch.Mark(home, known, day.AddDays(1));
            c.Is("появился один новый", string.Join(",", marked.Where(x => x.New).Select(x => x.Device.Ip)), "192.168.1.9");
            c.Is("второй раз он уже знакомый", LanWatch.Mark(home, known, day.AddDays(2)).Count(x => x.New), 0);
            marked[1].Seen.Name = "Телефон";
            c.Is("своё имя помнится", LanWatch.Mark(home, known, day.AddDays(3))[1].Title, "Телефон");
            var other = new System.Collections.Generic.List<LanDevice> { D("192.168.1.1", "99:00:00:00:00:01", "Роутер"), D("192.168.1.5", "20:00:00:00:00:05") };
            c.Is("другая сеть — свой список", LanWatch.Mark(other, known, day.AddDays(3)).Count(x => x.New), 0);
            LanWatch.Mark(home.Take(1).ToList(), known, day.AddDays(200));
            c.Is("пропавших забываем, названных помним", string.Join(",", known.Values.Where(x => x.Last < day.AddDays(200)).Select(x => x.Name)), "Телефон");
            c.Is("нет адреса роутера — не гадаем", LanWatch.Mark(new() { D("10.0.0.2", "20:00:00:00:00:05") }, known, day).Count(x => x.Seen != null), 0);
            foreach (var (lang, head) in new[] { ("en", "Name          Id            Version  Available Source"), ("ru", "Имя           ИД            Версия   Доступно  Источник"), ("de", "Name          ID            Version  Verfügbar Quelle  ") })
            {
                var t = PcHealth.WingetTable("   - \r   \\ \r" + head + "\r\n" + new string('-', 54) + "\r\nGit           Git.Git       2.40.1   2.51.0    winget\r\nБлокнот       Notepad++.N++ 8.1      8.8.1     winget\r\n2 upgrades available.\r\n");
                c.Is("winget " + lang, string.Join(";", t.Select(x => $"{x.Name}|{x.Id}|{x.Current}|{x.Available}")), "Git|Git.Git|2.40.1|2.51.0;Блокнот|Notepad++.N++|8.1|8.8.1");
            }
            c.True("порог риска ссылки", new Osint.LinkReport("", new(), 7, "", new()) is { Dangerous: true, Suspicious: true, Score: 7 } && new Osint.LinkReport("", new(), 2, "", new()) is { Suspicious: false });
            var p = WifiTools.ParseProfile("<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>Дом 2</name><SSIDConfig><SSID><hex>D094D0BED0BC</hex><name>Дом</name></SSID></SSIDConfig><MSM><security><authEncryption><authentication>WPA2PSK</authentication></authEncryption><sharedKey><protected>false</protected><keyMaterial>пароль</keyMaterial></sharedKey></security></MSM></WLANProfile>");
            c.Is("сохранённая сеть", p.Name + "|" + p.Ssid + "|" + p.Password + "|" + p.Enterprise + p.Open, "Дом 2|Дом|пароль|FalseFalse");
        }

        static void Photos(Check c, string output)
        {
            var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)), "photo-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);
            Insides(c, dir);
            // QR с разной длиной — для внешней проверки другим декодером
            foreach (var (n, t) in new[] { ("a", "https://example.com/?q=1"), ("b", "Привет, это длинный текст для проверки QR-кода. " + string.Concat(Enumerable.Repeat("Лорем ипсум ", 30))), ("c", string.Concat(Enumerable.Range(0, 1100).Select(i => (char)('a' + i % 26)))), ("d", string.Concat(Enumerable.Range(0, 2900).Select(i => (char)('0' + i % 10)))), ("e", Qr.Wifi("Дом;5G", "п@роль:1\\2")) })
            {
                File.WriteAllBytes(Path.Combine(dir, $"qr-{n}.png"), Qr.Png(t));
                File.WriteAllText(Path.Combine(dir, $"qr-{n}.txt"), t);
            }
            var px = new byte[40 * 20 * 3];
            for (int y = 0; y < 20; y++) for (int x = 0; x < 40; x++) if (x < 20) px[(y * 40 + x) * 3 + 2] = 255; else px[(y * 40 + x) * 3] = 255;   // слева красное, справа синее
            var src = BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgr24, null, px, 120);
            var meta = new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=271}", "TestCam");
            meta.SetQuery("/app1/ifd/{ushort=272}", "X100");
            meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            meta.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
            meta.SetQuery("/app1/ifd/gps/{ushort=2}", new ulong[] { R(50, 1), R(27, 1), R(0, 1) });
            meta.SetQuery("/app1/ifd/gps/{ushort=3}", "W");
            meta.SetQuery("/app1/ifd/gps/{ushort=4}", new ulong[] { R(30, 1), R(30, 1), R(36, 1) });
            var enc = new JpegBitmapEncoder { QualityLevel = 100 };
            enc.Frames.Add(BitmapFrame.Create(src, null, meta, null));
            var path = Path.Combine(dir, "shot.jpg");
            using (var o = File.Create(path)) enc.Save(o);
            var m = Osint.Photo(path);
            c.Is("фото камера", m.Items.FirstOrDefault(i => i.K == "Камера").V, "TestCam X100");
            c.Is("фото широта", m.Lat?.ToString("0.0000"), 50.45.ToString("0.0000"));
            c.Is("фото долгота", m.Lon?.ToString("0.0000"), (-30.51).ToString("0.0000"));
            c.Is("фото поворот", m.Orientation, 6);
            var clean = Osint.StripPhoto(path, m.Orientation);
            var after = Osint.Photo(clean);
            c.True("чистая копия", after.Lat == null && after.Items.All(i => i.K is "Размер" or "Метаданные"));
            c.True("в копии нет имени камеры", File.ReadAllBytes(clean).AsSpan().IndexOf("TestCam"u8) < 0);
            var turned = BitmapFrame.Create(new Uri(clean), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            c.Is("копия повёрнута", turned.PixelWidth + "x" + turned.PixelHeight, "20x40");
            var one = new byte[4];
            new FormatConvertedBitmap(turned, PixelFormats.Bgr32, null, 0).CopyPixels(new System.Windows.Int32Rect(10, 5, 1, 1), one, 4, 0);
            c.True("верх копии — красный", one[2] > 200 && one[0] < 60);   // поворот на 90° по часовой: левый край становится верхом
            c.True("вторая копия не затирает первую", Osint.StripPhoto(path, 1) != clean);
            static ulong R(uint num, uint den) => num | (ulong)den << 32;
        }

        /// <summary>Создание, правка и удаление своего сервиса: понятные причины, ничего не остаётся после удаления, ключи не уходят наружу.</summary>
        static async Task OwnHubs(Check c)
        {
            using var srv = new TinyServer();
            (int, string, byte[]) Text(int code, string s) => (code, "application/json", Encoding.UTF8.GetBytes(s));
            CustomHub New(string kind, string url, params (string K, string V)[] v)
            {
                var h = CustomHubs.Create(new CustomHubs.Template("Тест", kind, "#fff", v, ""));
                Integrations.SetValue(h, "url", url);
                return h;
            }
            async Task<string> Why(CustomHub h) { try { return await Integrations.TestOne(h); } catch (Exception e) { return Integrations.Reason(e); } }

            // пути
            using (var j = System.Text.Json.JsonDocument.Parse("{\"a.b\":{\"c\":[1,2,3]},\"Title\":\"T\"}"))
            {
                c.Is("путь: имя с точкой", CustomHub.Path(j.RootElement, "[\"a.b\"].c[0]"), 1);
                c.Is("путь: последний", CustomHub.Path(j.RootElement, "$['a.b'].c[-1]"), 3);
                c.Is("путь: минус без скобок", CustomHub.Path(j.RootElement, "[\"a.b\"].c.-1"), 3);
                c.Is("путь: слишком далеко", CustomHub.Path(j.RootElement, "[\"a.b\"].c[-9]"), null);
                c.Is("путь: огромный номер", CustomHub.Path(j.RootElement, "[\"a.b\"].c[99999999999999]"), null);
                c.Is("путь: регистр", CustomHub.Path(j.RootElement, "title"), "T");
            }

            var val = New("value", srv.Url + "v", ("value", "v"));
            srv.Reply = _ => Text(200, "<html>вход</html>");
            c.True("вместо данных страница", (await Why(val)).Contains("веб-страница"));
            srv.Reply = _ => Text(200, "");
            c.True("пустой ответ", (await Why(val)).Contains("пустой ответ"));
            srv.Reply = _ => Text(400, "{\"message\":\"city is required\"}");
            c.True("причина словами сервера", (await Why(val)).Contains("city is required"));
            srv.Reply = _ => Text(200, "{\"v\":5}");
            Integrations.SetValue(val, "above", "много");
            c.True("порог — не число", (await Why(val)).Contains("должно быть число"));
            Integrations.SetValue(val, "above", "");
            Integrations.SetValue(val, "interval", "часто");
            c.True("интервал — не число", (await Why(val)).Contains("должно быть число") && val.PollSeconds == 900);
            Integrations.SetValue(val, "interval", "0");
            c.Is("интервал не меньше минуты", val.PollSeconds, 60);
            Integrations.SetValue(val, "interval", "15");
            c.True("проверка прошла", (await Why(val)).StartsWith("Работает"));
            val.NextPoll = DateTime.MaxValue;
            Integrations.SetValue(val, "url", srv.Url + "v ");
            c.True("не изменили — не опрашиваем заново", val.NextPoll == DateTime.MaxValue);
            Integrations.SetValue(val, "headers", "X-Api-Key: 123");
            Integrations.SetValue(val, "url", "http://example.com/v");
            c.True("ключ по http — отказ", (await Why(val)).Contains("открытым текстом"));
            c.True("шаблон не заполнен", (await Why(New("list", "https://api.github.com/repos/OWNER/REPO/issues", ("title", "title")))).Contains("OWNER/REPO"));
            c.True("не адрес", (await Why(New("value", "ftp://x/y", ("value", "v")))).Contains("неверный адрес"));
            foreach (var (u, secret) in new[] { ("https://a.b/x?apikey=1", true), ("https://a.b/x?q=1&access_token=z", true), ("https://u:p@a.b/x", true), ("https://a.b/x?city=kyiv", false), ("https://a.b/token/x", false), ("https://a.b/x?key=", false) })
                c.Is("ключ в адресе " + u, CustomHub.HasSecret(u), secret);

            // удаление посреди опроса и сохранения поля
            var gate = new System.Threading.ManualResetEventSlim();
            srv.Reply = _ => { gate.Wait(5000); return Text(200, "{\"v\":7}"); };
            var doomed = New("value", srv.Url + "v", ("value", "v"), ("headers", "X-Api-Key: 1"));
            Integrations.SetEnabled(doomed, true);
            var poll = Integrations.PollOne(doomed);
            await Task.Delay(300);
            CustomHubs.Remove(doomed);
            Integrations.SetValue(doomed, "headers", "X-Api-Key: 2");
            CustomHubs.Rename(doomed, "Призрак");
            gate.Set();
            await poll;
            c.True("удалённый не возвращается", !Store.Settings.Integrations.ContainsKey(doomed.Key) && !Store.Settings.CustomHubs.Any(d => d.Id == doomed.Def.Id) && !Integrations.All.Contains(doomed));

            // испорченный руками файл настроек
            Store.Settings.CustomHubs.Add(null);
            Store.Settings.CustomHubs.Add(new CustomHubDef { Id = null, Name = null, Kind = null, Color = null });
            Store.Settings.Integrations["x:lost"] = new IntegrationConfig();
            CustomHubs.Load();
            var odd = Integrations.All.OfType<CustomHub>().Last();
            c.True("пустые записи не мешают запуску", odd.Name == "Мой сервис" && odd.Fields.Length > 0 && !odd.Ready && !Store.Settings.Integrations.ContainsKey("x:lost"));

            // вебхук: адрес не меняем, русские буквы в заголовке — понятная ошибка
            var hook = Integrations.Get("webhook");
            srv.Reply = p => Text(p == "/hook/" ? 200 : 404, "{}");
            Integrations.SetValue(hook, "url", srv.Url.Replace("http://", "") + "hook/");
            string res;
            try { res = await hook.Test(); } catch (Exception e) { res = Integrations.Reason(e); }
            c.True("вебхук: «/» на конце сохраняется — " + res, res.StartsWith("Работает") && srv.LastRequest.Contains("\"event\":\"test\""));
            Integrations.SetValue(hook, "header", "Bearer секрет");
            try { res = await hook.Test(); } catch (Exception e) { res = Integrations.Reason(e); }
            c.True("вебхук: русские буквы в заголовке", res.Contains("только латинские"));
            Integrations.SetValue(hook, "url", ""); Integrations.SetValue(hook, "header", "");
            foreach (var h in Integrations.All.OfType<CustomHub>().ToList()) CustomHubs.Remove(h);
        }

        /// <summary>Свой ИИ-провайдер: адреса, ключи, ответы разных серверов, удаление.</summary>
        static async Task OwnAi(Check c)
        {
            foreach (var (url, kind, want) in new[]
                     {
                         ("api.example.com/v1/", "openai", "https://api.example.com/v1"), ("https://a.b/v1/chat/completions", "openai", "https://a.b/v1"),
                         ("192.168.1.5:8000/v1", "openai", "http://192.168.1.5:8000/v1"), ("10.0.0.2:1234/v1", "openai", "http://10.0.0.2:1234/v1"), ("localhost:11434/v1", "openai", "http://localhost:11434/v1"),
                         ("https://x.azure.com/openai/v1/chat/completions?api-version=1", "openai", "https://x.azure.com/openai/v1?api-version=1"), ("https://a.b/v1/messages", "anthropic", "https://a.b"),
                     })
                c.Is("адрес ИИ " + url, Ai.Normalize(url, kind), want);
            c.Is("путь перед «?»", Ai.At("https://a/v1?x=1", "/models"), "https://a/v1/models?x=1");

            string Said(string raw) { try { return Ai.Whole(raw, "Т"); } catch (Exception e) { return "ОШИБКА " + e.Message; } }
            c.Is("ответ: error null", Said("{\"error\":null,\"choices\":[{\"message\":{\"content\":\"да\"}}]}"), "да");
            c.Is("ответ: частями", Said("{\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"д\"},{\"type\":\"text\",\"text\":\"а\"}]}}]}"), "да");
            c.Is("ответ: Ollama", Said("{\"message\":{\"role\":\"assistant\",\"content\":\"да\"},\"done\":true}"), "да");
            c.Is("ответ: поток без типа", Said("data: {\"choices\":[{\"delta\":{\"content\":\"д\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"а\"}}]}\n\ndata: {\"choices\":[{\"delta\":null}]}\n\ndata: [DONE]\n"), "да");
            c.Is("ответ: рассуждения", Said("{\"choices\":[{\"message\":{\"content\":null,\"reasoning\":\"думаю\"}}]}"), "думаю");
            c.True("ответ: ошибка сервера", Said("{\"error\":{\"message\":\"bad key\"}}") == "ОШИБКА bad key");
            c.True("ответ: чужой формат", Said("{\"hello\":1}").Contains("не так, как OpenAI") && Said("[1]").Contains("не так, как OpenAI"));
            c.True("ответ: пусто", Said("").Contains("пустой ответ") && Said("{\"choices\":[{\"message\":{\"content\":\"\"}}]}").Contains("пустой ответ"));
            c.True("ответ: страница", Said("<!DOCTYPE html>").Contains("веб-страницу"));

            using var srv = new TinyServer();
            (int, string, byte[]) R(int code, string type, string s) => (code, type, Encoding.UTF8.GetBytes(s));
            srv.Reply = p => p.StartsWith("/v1/models") ? R(200, "application/json", "{\"data\":[{\"id\":\"text-embedding-3\"},{\"id\":7},{\"id\":\"chat-1\"},null,5]}")
                           : p.StartsWith("/v1/chat/completions?v=2") ? R(200, "text/event-stream", "data: {\"error\":null,\"choices\":[{\"delta\":{\"content\":\"да\"}}]}\n\ndata: [DONE]\n\n") : R(404, "text/html", "<html>");
            var mine = Ai.AddCustom(new AiCustomProvider { Name = "Т", BaseUrl = srv.Url + "v1/?v=2", Model = "chat-1", NeedsKey = true });
            var key = "c:" + mine.Id;
            Ai.UpdateCustom(key, x => Ai.SetHeaders(x, "X-Api-Key: {key}\nX-Extra: 1"));
            c.True("заголовки ИИ зашифрованы", !mine.Headers.Contains("X-Extra") && Ai.Headers(mine).Contains("X-Extra: 1"));
            Ai.SetKey(Ai.Find(key), " Bearer sk-1\r\n23\u200B ");
            c.Is("ключ очищен", Ai.Key(Ai.Find(key)), "sk-123");
            c.Is("модели", string.Join(",", await Ai.Models(Ai.Find(key), true)), "7,chat-1,text-embedding-3");
            c.Is("модель для разговора", Ai.ForChat(new[] { "text-embedding-3", "chat-1" }).First(), "chat-1");
            async Task<string> Ask() { try { return await Ai.Ask(new[] { new AiMessage("user", "привет") }, null, default, Ai.Find(key)); } catch (Exception e) { return "ОШИБКА " + e.Message; } }
            c.Is("запрос к своему ИИ", await Ask(), "да");
            c.True("свой заголовок с ключом ушёл, стандартный — нет", srv.LastRequest.Contains("X-Api-Key: sk-123") && !srv.LastRequest.Contains("Authorization:"));
            Ai.SetKey(Ai.Find(key), "sk-сс");
            c.True("нелатинский ключ — понятная ошибка", (await Ask()).Contains("нелатинские"));
            Ai.SetKey(Ai.Find(key), "sk-1");
            Ai.UpdateCustom(key, x => x.Kind = "anthropic");
            c.Is("протокол Anthropic — без /v1", Ai.Url(Ai.Find(key)), srv.Url.TrimEnd('/'));
            srv.Reply = p => R(200, "application/json", "{\"id\":\"m\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"x\",\"content\":[{\"type\":\"text\",\"text\":\"да\"}],\"stop_reason\":\"end_turn\",\"stop_sequence\":null,\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}");
            var stream = Store.Settings.AiStream;
            Store.Settings.AiStream = false;
            var said = await Ask();
            c.True("Anthropic: свои заголовки уходят — " + said, srv.LastRequest.Contains("X-Extra: 1", StringComparison.OrdinalIgnoreCase) && said == "да");
            Store.Settings.AiStream = stream;
            Ai.UpdateCustom(key, x => x.Kind = "openai");
            c.Is("обратно в OpenAI — /v1 на месте", Ai.Url(Ai.Find(key)), srv.Url + "v1?v=2");
            var old = Ai.Find(key);
            Ai.RemoveCustom(key);
            Ai.SetKey(old, "sk-2"); Ai.SetModel(old, "m"); Ai.SetUrl(old, "u");
            c.True("удалённый ИИ не оставляет ключей", !Store.Settings.AiKeys.ContainsKey(key) && !Store.Settings.AiModels.ContainsKey(key) && !Store.Settings.AiUrls.ContainsKey(key));
            Store.Settings.AiCustom.Add(null);
            c.True("пустая запись провайдера", Ai.All.Any());
            Store.Settings.AiCustom.RemoveAll(x => x == null);
        }

        /// <summary>Свои интеграции: первый опрос молчит, новое в любом месте списка замечается, сбой сервера — ещё не «изменилось».</summary>
        static async Task Hubs(Check c)
        {
            var said = new List<string>();
            Integrations.Tap = (_, t, s) => { lock (said) said.Add(t + " | " + s); };
            using var srv = new TinyServer();
            (int, string, byte[]) Json(string s) => (200, "application/json", Encoding.UTF8.GetBytes(s));
            CustomHub New(string kind, params (string K, string V)[] v)
            {
                var h = CustomHubs.Create(new CustomHubs.Template("Тест", kind, "#fff", v, ""));
                Integrations.SetValue(h, "url", srv.Url.Replace("http://", "") + "data");   // адрес без протокола — тоже адрес
                return h;
            }
            async Task<string> Poll(CustomHub h)
            {
                lock (said) said.Clear();
                try { await h.Poll(); } catch (Exception e) { return "ОШИБКА " + e.Message; }
                return string.Join(" / ", said);
            }
            string Items(params int[] ids) => "{\"data\":{\"items\":[" + string.Join(",", ids.Select(i => $"{{\"id\":{i},\"t\":\"Запись &amp; {i}\",\"u\":\"/p/{i}\"}}")) + "]}}";

            var list = New("list", ("items", "data.items"), ("title", "t"), ("id", "id"), ("link", "u"), ("headers", "X-Test: secret1"));
            c.True("заголовки зашифрованы", !list.Cfg.Values["headers"].Contains("X-Test") && list.V("headers") == "X-Test: secret1");
            srv.Reply = _ => Json(Items(1, 2, 3, 4, 5));
            c.Is("список: первый опрос молчит", await Poll(list), "");
            if (list.Rows.Count == 0) return;
            Integrations.SetValue(list, "headers", "X-Test: секрет");
            c.True("кириллица в заголовке — понятная ошибка", (await Poll(list)).Contains("только латинские"));
            Integrations.SetValue(list, "headers", "X-Test: secret1");
            await Poll(list);
            c.True("заголовок ушёл", srv.LastRequest.Contains("X-Test:"));
            c.Is("список: записи", list.Rows.Count + " " + list.Rows[0].Title + " " + list.Rows[0].Url, "5 Запись & 1 " + srv.Url + "p/1");
            srv.Reply = _ => Json(Items(1, 2, 3, 4, 9, 5));
            c.Is("список: новое в конце замечено", await Poll(list), "Тест: Запись & 9 | ");
            c.Is("список: дважды не сообщаем", await Poll(list), "");
            srv.Reply = _ => Json(Items(20, 21, 22, 23, 24));
            c.Is("список: много новых", (await Poll(list)).Split(" / ").Length, 4);
            Integrations.SetValue(list, "items", "data.nope");
            c.True("список: неверный путь", (await Poll(list)).StartsWith("ОШИБКА По пути"));
            Integrations.SetValue(list, "items", "data.items");
            c.Is("список: после смены пути — без ложных", await Poll(list), "");
            srv.Reply = _ => (500, "text/plain", Encoding.UTF8.GetBytes("oops"));
            c.True("список: сервер упал", (await Poll(list)).StartsWith("ОШИБКА"));

            var val = New("value", ("value", "v"), ("above", "100"), ("change", "10"), ("label", "Курс"));
            srv.Reply = _ => Json("{\"v\":\"50,5\"}");
            c.Is("число: первый опрос", await Poll(val), "");
            c.Is("число: показано", val.Rows[0].Title, "Курс: 50.5");
            srv.Reply = _ => Json("{\"v\":120}");
            var got = await Poll(val);
            c.True("число: порог и скачок", got.Contains("выше 100") && got.Contains("+137.6%"));
            c.Is("число: порог один раз", await Poll(val), "");
            srv.Reply = _ => Json("{\"v\":\"2026-12-22\"}");
            c.True("число: дата — не число", (await Poll(val)).Contains("не число"));

            var page = New("page", ("regex", "<b>(\\d+)</b>"));
            srv.Reply = _ => (200, "text/html; charset=windows-1251", Encoding.GetEncoding(1251).GetBytes("Цена <b>100</b>"));
            c.Is("страница: первый опрос", await Poll(page), "");
            srv.Reply = _ => (200, "text/html", Encoding.UTF8.GetBytes("Цена <b>90</b>"));
            c.Is("страница: было → стало", await Poll(page), "Тест — изменилось | 100 → 90");
            srv.Reply = _ => (200, "text/html", Encoding.UTF8.GetBytes("проверка браузера"));
            c.Is("страница: пропажа — не изменение", await Poll(page) + await Poll(page), "");
            c.True("страница: пропало совсем", (await Poll(page)).Contains("больше нет"));
            Integrations.SetValue(page, "regex", "(((");
            c.True("страница: ошибка в выражении", (await Poll(page)).StartsWith("ОШИБКА ошибка в выражении"));
            Integrations.SetValue(page, "regex", "");
            srv.Reply = _ => (200, "text/html", Encoding.UTF8.GetBytes("<html><script>var a=1</script><p>Билетов нет</p></html>"));
            await Poll(page);
            srv.Reply = _ => (200, "text/html", Encoding.UTF8.GetBytes("<html><script>var a=2</script><p>Билетов много</p></html>"));
            c.Is("страница: видно, что поменялось", await Poll(page), "Тест — изменилось | много");

            var st = New("status", ("expect", "ok"));
            srv.Reply = _ => (200, "text/plain", Encoding.UTF8.GetBytes("ok"));
            c.Is("сайт: работает", await Poll(st) + st.Status, "Работает ✓");
            int asked = 0;
            srv.Reply = _ => asked++ == 0 ? (503, "text/plain", Array.Empty<byte>()) : (200, "text/plain", Encoding.UTF8.GetBytes("ok"));
            c.Is("сайт: одиночный сбой — не падение", await Poll(st), "");
            srv.Reply = _ => (503, "text/plain", Array.Empty<byte>());
            c.True("сайт: упал", (await Poll(st)).Contains("не отвечает"));
            srv.Reply = _ => (200, "text/plain", Encoding.UTF8.GetBytes("ok"));
            c.True("сайт: поднялся", (await Poll(st)).Contains("снова работает"));

            // лента: новая запись видна, старая после перестановки — нет
            var feed = Integrations.Get("rss");
            string Feed(params int[] ids) => "<rss><channel><title>L</title>" + string.Concat(ids.Select(i => $"<item><title>N{i}</title><guid>{i}</guid><pubDate>{DateTime.UtcNow.AddMinutes(-60 + i):R}</pubDate></item>")) + "</channel></rss>";
            Integrations.SetValue(feed, "feeds", srv.Url + "rss");
            srv.Reply = _ => (200, "application/rss+xml", Encoding.UTF8.GetBytes(Feed(3, 2, 1)));
            lock (said) said.Clear();
            await feed.Poll();
            c.Is("rss: первый опрос", string.Join("/", said), "");
            srv.Reply = _ => (200, "application/rss+xml", Encoding.UTF8.GetBytes(Feed(3, 4, 2, 1)));
            await feed.Poll();
            c.Is("rss: одна новая", said.Count, 1);
            await feed.Poll();
            c.Is("rss: повтор молчит", said.Count, 1);
            Integrations.Tap = null;
        }
    }
}
