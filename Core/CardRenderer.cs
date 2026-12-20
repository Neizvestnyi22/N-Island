using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NIsland.Core
{
    /// <summary>
    /// Состояние карточки (то же, что раньше получал виджет Telegram) → обычное сообщение:
    /// rich-разметка Bot API 10, запасной HTML для старых клиентов и ряды кнопок.
    /// Ничего не знает о боте: имя операции в callback_data превращает функция <c>cb</c>.
    /// </summary>
    public static class CardRenderer
    {
        public record Card(string Rich, string Plain, List<object[]> Keys, string Note, string Signature);

        static string E(string s) => WebUtility.HtmlEncode(s ?? "");
        static string S(JsonNode n) => n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToString();
        static double D(JsonNode n) { try { return n is JsonValue v ? v.TryGetValue<double>(out var d) ? d : double.Parse(n.ToString(), CultureInfo.InvariantCulture) : 0; } catch { return 0; } }

        public static string Bar(double pct, int width = 10)
        {
            int on = (int)Math.Round(Math.Clamp(pct, 0, 100) / 100 * width);
            return new string('▰', on) + new string('▱', width - on);
        }

        /// <summary>График одной строкой: ▁▂▃▅▇.</summary>
        public static string Spark(IReadOnlyList<double> v, double max = 0, int width = 24)
        {
            if (v == null || v.Count == 0) return "";
            // точек больше, чем помещается, — берём максимум каждого отрезка, чтобы пики не пропали
            if (v.Count > width)
                v = Enumerable.Range(0, width).Select(i => v.Skip(i * v.Count / width).Take(Math.Max(1, (i + 1) * v.Count / width - i * v.Count / width)).Max()).ToList();
            max = Math.Max(max, v.Max());
            if (max <= 0) return new string('▁', v.Count);
            const string g = "▁▂▃▄▅▆▇█";
            return string.Concat(v.Select(x => g[Math.Clamp((int)Math.Round(Math.Max(0, x) / max * 7), 0, 7)]));
        }

        static string Clock(double sec)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, sec));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        static string Short(string s, int n)
        {
            s ??= "";
            if (s.Length <= n) return s;
            int cut = char.IsHighSurrogate(s[n - 1]) ? n - 1 : n;
            return s[..cut].TrimEnd() + "…";
        }

        static object Btn(string text, string data, string style) => style == null ? new { text, callback_data = data } : new { text, callback_data = data, style };

        /// <param name="cb">Операция карточки → callback_data (не длиннее 64 байт).</param>
        public static Card Render(string state, Func<string, string> cb, Func<string, string> tr = null)
        {
            tr ??= s => s;
            var d = JsonNode.Parse(state)!.AsObject();
            var rich = new StringBuilder();
            var plain = new StringBuilder();
            var keys = new List<object[]>();
            var now = DateTimeOffset.UtcNow;

            string title = S(d["h"]), sub = S(d["s"]);
            rich.Append("<h3>").Append(E(title)).Append("</h3>");
            plain.Append("<b>").Append(E(title)).Append("</b>");
            if (sub != "") { rich.Append("<p>").Append(E(sub)).Append("</p>"); plain.Append('\n').Append(E(sub)); }

            if (d["cal"] is JsonObject cal)
            {
                // месяц сеткой: сегодня — выделено, дни с событиями — жирным
                int lead = (int)D(cal["lead"]), days = (int)D(cal["days"]), today = (int)D(cal["today"]);
                var marks = (cal["marks"] as JsonArray)?.Select(x => (int)D(x)).ToHashSet() ?? new();
                var names = (cal["names"] as JsonArray)?.Select(S).ToArray() ?? Array.Empty<string>();
                rich.Append("<table bordered><tr>").Append(string.Concat(names.Select(x => "<th align=\"center\">" + E(x) + "</th>"))).Append("</tr>");
                plain.Append("\n\n<pre>").Append(string.Join(" ", names.Select(x => Short(x, 2).TrimEnd('…').PadLeft(3))));
                for (int c = 0; c < lead + days; c++)
                {
                    if (c % 7 == 0) { rich.Append(c > 0 ? "</tr><tr>" : "<tr>"); plain.Append('\n'); }
                    int day = c - lead + 1;
                    string v = day < 1 ? "" : day.ToString();
                    rich.Append("<td align=\"center\">").Append(day == today && day > 0 ? "<mark><b>" + v + "</b></mark>" : marks.Contains(day) ? "<b>" + v + "•</b>" : v).Append("</td>");
                    plain.Append((day == today && day > 0 ? "[" + v + "]" : marks.Contains(day) ? v + "*" : v).PadLeft(3)).Append(' ');
                }
                rich.Append("</tr></table>");
                plain.Append("</pre>");
            }

            var rows = (d["r"] as JsonArray)?.OfType<JsonArray>().Where(r => r.Count > 0).ToList() ?? new();
            var pick = new List<object>();   // кнопки строк списка: складываются рядами под сообщением
            int num = 0;
            for (int i = 0; i < rows.Count;)
            {
                string t = S(rows[i][0]);
                int j = i + 1;
                if (t is "b" or "k" or "l" or "t") while (j < rows.Count && S(rows[j][0]) == t) j++;
                var group = rows.GetRange(i, j - i);
                i = j;
                plain.Append("\n\n");
                switch (t)
                {
                    case "b":
                        rich.Append("<table bordered>");
                        foreach (var r in group)
                        {
                            var val = r.Count > 4 && r[4] != null ? S(r[4]) : S(r[2]) + "%";
                            rich.Append("<tr><td>").Append(E(S(r[1]))).Append("</td><td><code>").Append(Bar(D(r[2]))).Append("</code></td><td align=\"right\"><b>").Append(E(val)).Append("</b></td></tr>");
                        }
                        rich.Append("</table>");
                        plain.Append(string.Join("\n", group.Select(r => $"{E(S(r[1]))} <code>{Bar(D(r[2]), 8)}</code> {E(r.Count > 4 && r[4] != null ? S(r[4]) : S(r[2]) + "%")}")));
                        break;
                    case "k":
                        rich.Append("<table bordered striped>");
                        foreach (var r in group) rich.Append("<tr><td>").Append(E(S(r[1]))).Append("</td><td align=\"right\"><b>").Append(E(r.Count > 2 ? S(r[2]) : "")).Append("</b></td></tr>");
                        rich.Append("</table>");
                        plain.Append(string.Join("\n", group.Select(r => $"{E(S(r[1]))}: <b>{E(r.Count > 2 ? S(r[2]) : "")}</b>")));
                        break;
                    case "l":
                    {
                        // строка с кнопкой: текст — в нумерованном списке, действие — кнопкой с тем же номером
                        bool acts = group.Any(r => r.Count > 2 && S(r[2]) != "");
                        int from = num + 1;
                        rich.Append(acts ? $"<ol start=\"{from}\">" : "<ul>");
                        var lines = new List<string>();
                        foreach (var r in group)
                        {
                            string text = S(r[1]), op = r.Count > 2 ? S(r[2]) : "", label = r.Count > 3 ? S(r[3]) : "";
                            rich.Append("<li>").Append(E(text)).Append("</li>");
                            if (acts) num++;
                            lines.Add((acts ? num + ". " : "• ") + E(text));
                            if (op == "") continue;
                            string style = label is "✖" or "🗑" or "✕" ? "danger" : null;
                            pick.Add(Btn(label is "" or "›" or "↗" ? num + ". " + Short(text, 22) : label.Length <= 4 ? label + " " + num : num + ". " + Short(label, 20), cb(op), style));
                        }
                        rich.Append(acts ? "</ol>" : "</ul>");
                        plain.Append(string.Join("\n", lines));
                        break;
                    }
                    case "t":
                        rich.Append("<p>").Append(string.Join("<br>", group.Select(r => E(S(r[1])).Replace("\n", "<br>")))).Append("</p>");
                        plain.Append(string.Join("\n", group.Select(r => E(S(r[1])))));
                        break;
                    case "T":
                        rich.Append("<h4>").Append(E(S(group[0][1]))).Append("</h4>");
                        plain.Append("<b>").Append(E(S(group[0][1]))).Append("</b>");
                        break;
                    case "y":
                    {
                        string label = S(group[0][1]), text = S(group[0][2]);
                        rich.Append("<pre>").Append(E(text)).Append("</pre>");
                        plain.Append("<code>").Append(E(text)).Append("</code>");
                        if (text.Length is > 0 and <= 256) pick.Add(new { text = label, copy_text = new { text } });
                        break;
                    }
                    case "p":
                    {
                        double pos = D(group[0][1]), dur = D(group[0][2]);
                        var line = $"{Clock(pos)} {Bar(dur > 0 ? pos / dur * 100 : 0, 12)} {Clock(dur)}";
                        rich.Append("<p><code>").Append(line).Append("</code></p>");
                        plain.Append("<code>").Append(line).Append("</code>");
                        break;
                    }
                    case "g":
                    {
                        var r = group[0];
                        var v = (r[2] as JsonArray)?.Select(D).ToList() ?? new();
                        var line = Spark(v, r.Count > 5 ? D(r[5]) : 0);
                        var val = r.Count > 4 ? S(r[4]) : "";
                        rich.Append("<p>").Append(E(S(r[1]))).Append(" <b>").Append(E(val)).Append("</b><br><code>").Append(line).Append("</code></p>");
                        plain.Append(E(S(r[1]))).Append(" <b>").Append(E(val)).Append("</b>\n<code>").Append(line).Append("</code>");
                        break;
                    }
                    case "d":
                    case "u":
                    {
                        // время считает сам Telegram: метка tg-time меняется на экране без правок сообщения
                        var r = group[0];
                        double sec = D(r[1]);
                        bool run = r.Count > 2 && D(r[2]) > 0;
                        long unix = now.AddSeconds(t == "d" ? sec : -sec).ToUnixTimeSeconds();
                        string note = r.Count > 3 ? S(r[3]) : "", big = Clock(sec);
                        rich.Append("<h2>").Append(big).Append("</h2>");
                        plain.Append("<b>").Append(big).Append("</b>");
                        if (run)
                        {
                            var tag = $"<tg-time unix=\"{unix}\" format=\"T\">{DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime():HH:mm:ss}</tg-time> · <tg-time unix=\"{unix}\" format=\"r\">{big}</tg-time>";
                            rich.Append("<p>").Append(E(tr(t == "d" ? "Закончится в" : "Начато в"))).Append(' ').Append(tag).Append("</p>");
                            plain.Append('\n').Append(E(tr(t == "d" ? "Закончится в" : "Начато в"))).Append(' ').Append(tag);
                        }
                        if (note != "") { rich.Append("<p>").Append(E(note)).Append("</p>"); plain.Append('\n').Append(E(note)); }
                        break;
                    }
                    case "Y":
                    {
                        // текст песни целиком: куплеты — через пустую строку
                        string text = S(group[0][1]);
                        rich.Append("<blockquote>").Append(E(text).Replace("\n", "<br>")).Append("</blockquote>");
                        plain.Append("<blockquote expandable>").Append(E(Short(text, 3300))).Append("</blockquote>");
                        break;
                    }
                    case "L":
                    {
                        var r = group[0];
                        var lines = (r[2] as JsonArray)?.OfType<JsonArray>().Select(x => (At: D(x[0]), Text: S(x[1]))).ToList() ?? new();
                        double at = D(r[1]) > 0 && r.Count > 3 && D(r[3]) > 0 ? (now.ToUnixTimeMilliseconds() - D(r[3])) / 1000 * (r.Count > 4 && D(r[4]) > 0 ? D(r[4]) : 1) : 0;
                        int cur = lines.FindLastIndex(x => x.At <= at + 0.05);
                        var show = lines.Skip(Math.Max(0, cur - 1)).Take(6).ToList();
                        string Line((double At, string Text) x, bool rc) => cur >= 0 && x == lines[cur] ? (rc ? "<b><mark>" + E(x.Text) + "</mark></b>" : "<b>" + E(x.Text) + "</b>") : E(x.Text);
                        rich.Append("<blockquote>").Append(string.Join("<br>", show.Select(x => Line(x, true)))).Append("</blockquote>");
                        plain.Append("<blockquote>").Append(string.Join("\n", show.Select(x => Line(x, false)))).Append("</blockquote>");
                        break;
                    }
                    default:
                        while (plain.Length > 0 && plain[^1] == '\n') plain.Length--;
                        break;
                }
            }
            foreach (var chunk in pick.Chunk(pick.Count <= 4 ? 2 : 3)) keys.Add(chunk);
            foreach (var b in (d["b"] as JsonArray)?.OfType<JsonArray>() ?? Enumerable.Empty<JsonArray>())
            {
                var line = b.OfType<JsonArray>().Where(x => x.Count > 1 && S(x[1]) is not ("ref" or ""))
                            .Select(x => Btn(S(x[0]), cb(S(x[1])), x.Count > 2 ? S(x[2]) switch { "d" => "danger", "p" => "primary", "s" => "success", _ => null } : null)).ToArray();
                foreach (var part in line.Chunk(5)) keys.Add(part);
            }
            var sig = rich + JsonSerializer.Serialize(keys);
            var stamp = $"<tg-time unix=\"{now.ToUnixTimeSeconds()}\" format=\"t\">{DateTime.Now:HH:mm}</tg-time>";
            rich.Append("<footer>N-Island · ").Append(stamp).Append("</footer>");
            return new Card(rich.ToString(), plain.ToString(), keys, S(d["e"]), sig);
        }

        /// <summary>Инлайн-клавиатура → ряды кнопок внутри пузыря (Bot API 10.3). null — есть кнопка, которой в rich-сообщении быть не может.</summary>
        public static string Bubble(object markup)
        {
            if (markup == null) return null;
            var sb = new StringBuilder();
            var n = JsonSerializer.SerializeToNode(markup)?["inline_keyboard"] as JsonArray;
            if (n == null || n.Count == 0) return null;
            foreach (var row in n.OfType<JsonArray>())
            {
                sb.Append("<tg-button-row align=\"center\">");
                foreach (var b in row.OfType<JsonObject>())
                {
                    string style = b["style"] is { } st ? $" style=\"{E(S(st))}\"" : "", attrs;
                    if (b["disabled"] != null) attrs = "type=\"disabled\"";
                    else if (b["callback_data"] is { } cd) attrs = $"type=\"callback_data\"{style} data=\"{E(S(cd))}\"";
                    else if (b["url"] is { } u) attrs = $"type=\"url\"{style} url=\"{E(S(u))}\"";
                    else if (b["copy_text"] is JsonObject ct) attrs = $"type=\"copy_text\"{style} text=\"{E(S(ct["text"])).Replace("\n", "&#10;")}\"";
                    else if (b["switch_inline_query"] is { } si) attrs = $"type=\"switch_inline_query\" query=\"{E(S(si))}\"";
                    else if (b["switch_inline_query_current_chat"] is { } sc) attrs = $"type=\"switch_inline_query_current_chat\" query=\"{E(S(sc))}\"";
                    else return null;
                    sb.Append("<tg-button ").Append(attrs).Append('>').Append(E(S(b["text"]))).Append("</tg-button>");
                }
                sb.Append("</tg-button-row>");
            }
            return sb.ToString();
        }
    }
}
