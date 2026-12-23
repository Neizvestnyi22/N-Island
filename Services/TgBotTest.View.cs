using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class TgBotTest
    {
        static readonly string[] Views =
        {
            "menu", "music", "nav:musicmore", "nav:noise", "sound", "eq", "nav:mixer", "nav:screen", "nav:win", "top", "nav:input", "nav:mouse", "nav:files", "nav:sys", "nav:modes", "nav:plans", "nav:power", "nav:net",
            "nav:tools", "nav:todo", "nav:timer", "nav:set", "nav:perm", "nav:style", "nav:ai", "nav:more", "nav:scenes", "nav:jobs", "nav:auto", "nav:my", "nav:browser", "nav:widgets", "nav:av", "nav:weather", "nav:day", "nav:look",
            "nav:skins", "nav:coats", "nav:track", "help", "status", "sysinfo", "disk", "battery", "wifi", "week", "screentime", "report", "timeline", "nosuch", "wether", "cmds звук",
        };

        /// <summary>Все экраны бота одной страницей, как их увидит телефон, и картинки-карточки рядом. Ничего не отправляется.</summary>
        static async Task View(StringBuilder log, TelegramHub tg)
        {
            var dir = Path.GetDirectoryName(output);
            var page = new StringBuilder("<!doctype html><meta charset=utf-8><style>body{background:#0e1621;color:#fff;font:15px/1.38 'Segoe UI';margin:14px;columns:330px;column-gap:16px}" +
                ".m{break-inside:avoid;background:#182533;border-radius:16px;padding:10px 12px;margin:0 0 16px;overflow:hidden}.n{color:#6ab3f3;font-size:12px}h1,h2,h3,h4{font-size:17px;margin:4px 0}p{margin:5px 0}table{border-collapse:collapse;width:100%;margin:6px 0}" +
                "td,th{border:1px solid #2b3b4c;padding:4px 7px;text-align:left}tr:nth-child(even){background:#1d2c3c}ul,ol{margin:4px 0;padding-left:20px}blockquote{margin:6px 0;padding:4px 9px;border-left:3px solid #6ab3f3;background:#1f3245;border-radius:5px}" +
                "footer{color:#8fa3b6;font-size:13px}tg-button-row{display:flex;gap:5px;margin:5px 0}tg-button{flex:1;background:#2b5278;border-radius:9px;padding:7px 4px;text-align:center;font-size:13px;overflow:hidden;white-space:nowrap}" +
                "tg-button[style=danger]{background:#7a2e35}tg-button[style=success]{background:#2c6b45}pre,code{white-space:pre-wrap;color:#9fd1ff}</style>");
            foreach (var v in Views)
            {
                int from; lock (Sent) from = Sent.Count;
                try
                {
                    if (v.StartsWith("nav:")) await tg.TestCallback(v);
                    else { var p = v.Split(' ', 2); await tg.TestReply(p[0], p.Length > 1 ? p[1] : ""); }
                }
                catch (Exception e) { log.AppendLine($"{v}: {e.Message}"); continue; }
                List<(string Method, string Json)> got; lock (Sent) got = Sent.Skip(from).ToList();
                foreach (var g in got.Where(g => g.Method is "sendRichMessage" or "editMessageText" or "sendMessage" or "sendPhoto"))
                {
                    using var d = JsonDocument.Parse(g.Json);
                    var html = d.RootElement.TryGetProperty("rich_message", out var rm) ? rm.GetProperty("html").GetString() : d.RootElement.TryGetProperty("text", out var tx) ? tx.GetString().Replace("\n", "<br>") : g.Json;
                    page.Append($"<div class=m><div class=n>{WebUtility.HtmlEncode(v)}</div>{html}</div>");
                }
            }
            File.WriteAllText(Path.Combine(dir, "bot.html"), page.ToString());

            void Save(string name, Func<byte[]> make)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try { File.WriteAllBytes(Path.Combine(dir, name), make()); log.AppendLine($"{name} {sw.ElapsedMilliseconds} ms"); } catch (Exception e) { Problems.Add(name + ": " + e); }
            }
            var w = await WeatherService.Get();
            if (w != null) { Save("weather-h.png", () => PhotoCard.Weather(w, false)); Save("weather-d.png", () => PhotoCard.Weather(w, true)); }
            Save("music.png", () => PhotoCard.Music(new TrackBook.Sum(61200, 214, 6, new[] { 42, 96, 12, 0, 130, 77, 54 }, 21,
                new() { ("Океан Ельзи", 9200), ("Imagine Dragons", 7000), ("The Weeknd", 5100), ("Молчат Дома", 2600), ("Daft Punk", 900) },
                new() { ("Обійми — Океан Ельзи", 2100), ("Believer — Imagine Dragons", 1800), ("Blinding Lights — The Weeknd", 1500), ("Судно — Молчат Дома", 900), ("One More Time — Daft Punk", 420) }), "7"));
            Save("themes.png", () => PhotoCard.Themes(Presets.All, Store.Settings.Preset));
            Save("palette.png", () => { using var b = new System.Drawing.Bitmap(new MemoryStream(PhotoCard.Themes(Presets.All.Take(3).ToList(), ""))); return PhotoCard.Palette(b, PhotoCard.Colors(b)); });
        }

        /// <summary>Карта меню: какие кнопки на каком экране. По ней видно повторы и тупики.</summary>
        static async Task Map(StringBuilder log, TelegramHub tg)
        {
            var seen = new HashSet<string>();
            var queue = new Queue<string>(new[] { "main" });
            var where = new Dictionary<string, List<string>>();
            while (queue.Count > 0)
            {
                var name = queue.Dequeue();
                if (!seen.Add(name)) continue;
                (string Text, object Keys) r;
                try { r = await tg.TestMenu(name); } catch (Exception e) { log.AppendLine("## " + name + " ОШИБКА " + e.Message); continue; }
                log.AppendLine("## " + name + " · " + (r.Text ?? "").Split('\n')[0]);
                using var d = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(r.Keys));
                if (!d.RootElement.TryGetProperty("inline_keyboard", out var rows)) continue;
                foreach (var row in rows.EnumerateArray())
                {
                    var line = new List<string>();
                    foreach (var b in row.EnumerateArray())
                    {
                        var data = b.TryGetProperty("callback_data", out var cd) ? cd.GetString() : b.TryGetProperty("url", out var u) ? u.GetString() : "?";
                        line.Add(b.GetProperty("text").GetString() + " {" + data + "}");
                        var key = data.Split('|')[0];
                        if (!where.TryGetValue(key, out var list)) where[key] = list = new();
                        list.Add(name);
                        if (key.StartsWith("nav:")) queue.Enqueue(key[4..]);
                    }
                    log.AppendLine("   " + string.Join("  ", line));
                }
            }
            log.AppendLine("\n== ПОВТОРЫ");
            foreach (var (key, list) in where.Where(x => x.Value.Distinct().Count() > 1).OrderByDescending(x => x.Value.Count)) log.AppendLine($"{key}  ← {string.Join(", ", list.Distinct())}");
        }
    }
}
