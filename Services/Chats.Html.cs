using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NIsland.Services
{
    public static partial class Chats
    {
        /// <summary>Разметка ответа → веб-страница: таблицы, списки, код. Всё чужое экранировано, скриптов на странице нет.</summary>
        internal static string Html(string md)
        {
            var o = new StringBuilder(); var lists = new Stack<(int In, string Tag)>(); var para = new List<string>();
            var lines = (md ?? "").Replace("\r", "").Split('\n');
            void Para() { if (para.Count > 0) { o.Append("<p>").Append(Line(string.Join("\n", para)).Replace("\n", "<br>")).Append("</p>"); para.Clear(); } }
            void Lists(int keep) { while (lists.Count > 0 && lists.Peek().In >= keep) o.Append("</li></").Append(lists.Pop().Tag).Append('>'); }
            static string[] Cells(string s) => Regex.Split(s.Trim().Trim('|'), @"(?<!\\)\|").Select(c => c.Trim()).ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                var s = lines[i]; var t = s.Trim(); int deep = s.Length - s.TrimStart().Length;
                if (Regex.Match(t, @"^(`{3,}|~{3,})\s*([\w+#.-]*)") is { Success: true } fence)
                {
                    Para(); var code = new StringBuilder(); var end = fence.Groups[1].Value;
                    for (i++; i < lines.Length && !lines[i].Trim().StartsWith(end, StringComparison.Ordinal); i++) code.Append(lines[i].Length >= deep && lines[i][..deep].Trim() == "" ? lines[i][deep..] : lines[i]).Append('\n');
                    o.Append("<pre><code>").Append(E(code.ToString().TrimEnd('\n'))).Append("</code></pre>"); continue;
                }
                if (t == "") { Para(); if (i + 1 < lines.Length && lines[i + 1].Trim() is { Length: > 0 } n && !Regex.IsMatch(n, @"^([-*+]|\d+[.)])\s") && lines[i + 1].Length == lines[i + 1].TrimStart().Length) Lists(0); continue; }
                if (Regex.Match(t, @"^(#{1,6})\s+(.+?)\s*#*$") is { Success: true } h) { Para(); Lists(0); int n = Math.Min(6, h.Groups[1].Length + 1); o.Append($"<h{n}>").Append(Line(h.Groups[2].Value)).Append($"</h{n}>"); continue; }
                if (Regex.IsMatch(t, @"^([-*_])(\s*\1){2,}$")) { Para(); Lists(0); o.Append("<hr>"); continue; }
                if (t[0] == '>')
                {
                    Para(); Lists(0); var q = new List<string>();
                    for (; i < lines.Length && lines[i].TrimStart().StartsWith('>'); i++) q.Add(Regex.Replace(lines[i].TrimStart()[1..], "^ ", ""));
                    i--; o.Append("<blockquote>").Append(q[0].StartsWith('>') && q.Count > 50 ? E(string.Join("\n", q)) : Html(string.Join("\n", q))).Append("</blockquote>"); continue;
                }
                if (t.Contains('|') && i + 1 < lines.Length && Regex.IsMatch(lines[i + 1].Trim(), @"^\|?\s*:?-{2,}:?\s*(\|\s*:?-+:?\s*)*\|?$") && lines[i + 1].Contains('-'))
                {
                    Para(); Lists(0);
                    var side = Cells(lines[i + 1]).Select(c => c.EndsWith(':') ? c.StartsWith(':') ? "center" : "right" : "left").ToArray();
                    void Row(string tag, string src) { var c = Cells(src); o.Append("<tr>"); for (int k = 0; k < side.Length; k++) o.Append($"<{tag} style=\"text-align:{side[k]}\">").Append(Line(k < c.Length ? c[k] : "")).Append($"</{tag}>"); o.Append("</tr>"); }
                    o.Append("<table>"); Row("th", t);
                    for (i += 2; i < lines.Length && lines[i].Contains('|') && lines[i].Trim() != ""; i++) Row("td", lines[i]);
                    i--; o.Append("</table>"); continue;
                }
                if (Regex.Match(s, @"^\s*(?:([-*+])|(\d+)[.)])\s+(.*)$") is { Success: true } li)
                {
                    Para(); var tag = li.Groups[1].Success ? "ul" : "ol";
                    Lists(deep + 1);
                    if (lists.Count > 0 && lists.Peek().In == deep && lists.Peek().Tag == tag) o.Append("</li>");
                    else { Lists(deep); o.Append('<').Append(tag).Append(tag == "ol" && li.Groups[2].Value is not "1" and { Length: < 6 } from ? $" start=\"{from}\"" : "").Append('>'); lists.Push((deep, tag)); }
                    var body = li.Groups[3].Value; var box = Regex.Match(body, @"^\[([ xXхХ])\]\s+");
                    o.Append("<li>").Append(box.Success ? box.Groups[1].Value == " " ? "☐ " : "☑ " : "").Append(Line(box.Success ? body[box.Length..] : body)); continue;
                }
                if (lists.Count > 0 && deep > 0) { o.Append("<br>").Append(Line(t)); continue; }
                Lists(0); para.Add(t);
            }
            Para(); Lists(0);
            return o.ToString();
        }

        static string E(string s) => System.Net.WebUtility.HtmlEncode(s);

        /// <summary>Внутри строки: код, ссылки, жирный, курсив. Код вынимается первым — в нём звёздочки ничего не значат.</summary>
        static string Line(string s)
        {
            var keep = new List<string>(); string Hold(string h) { keep.Add(h); return $"\u0001{keep.Count - 1}\u0002"; }
            s = Regex.Replace(s.Replace("\u0001", "").Replace("\u0002", ""), @"(`+)(.+?)\1", m => Hold("<code>" + E(m.Groups[2].Value.Trim()) + "</code>"));
            s = Regex.Replace(s, @"!?\[([^\]]*)\]\((https?://[^\s)]+)[^)]*\)", m => Hold($"<a href=\"{E(m.Groups[2].Value)}\" rel=noreferrer>{E(m.Groups[1].Value is { Length: > 0 } n ? n : m.Groups[2].Value)}</a>"));
            s = Regex.Replace(s, @"(?<![\w""(])https?://[^\s<>()]+[^\s<>().,;:!?]", m => Hold($"<a href=\"{E(m.Value)}\" rel=noreferrer>{E(m.Value)}</a>"));
            s = Regex.Replace(s, @"\\([\\`*_{}\[\]()#+\-.!|>~])", m => Hold(E(m.Groups[1].Value)));
            s = E(s);
            s = Regex.Replace(s, @"\*\*(?=\S)(.+?)(?<=\S)\*\*|__(?=\S)(.+?)(?<=\S)__", m => "<b>" + m.Groups[1].Value + m.Groups[2].Value + "</b>");
            s = Regex.Replace(s, @"(?<![\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\w)|(?<!\w)_(?=\S)([^_\n]+?)(?<=\S)_(?!\w)", m => "<i>" + m.Groups[1].Value + m.Groups[2].Value + "</i>");
            s = Regex.Replace(s, @"~~(?=\S)(.+?)(?<=\S)~~", "<s>$1</s>"); s = Regex.Replace(s, @"==(?=\S)(.+?)(?<=\S)==", "<mark>$1</mark>");
            for (int n = 0; n < 3 && s.Contains('\u0001'); n++) s = Regex.Replace(s, "\u0001(\\d+)\u0002", m => keep[int.Parse(m.Groups[1].Value)]);
            return s;
        }
    }
}
