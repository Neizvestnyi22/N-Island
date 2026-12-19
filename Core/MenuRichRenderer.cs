using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NIsland.Core
{
    /// <summary>
    /// HTML, которым бот всегда писал ответы, → Rich HTML (Bot API 10). Понимает смысл строк:
    /// «Имя: значение» — таблица, «• …» и «1. …» — списки, «✅ / ▫️ / ⛔ …» — чек-лист, «💡 / 🔐 / ⚠️ …» — цитата,
    /// первая жирная строка — заголовок, длинные хвосты сворачиваются.
    /// Текст, который не похож ни на что, остаётся абзацем.
    /// </summary>
    public static class MenuRichRenderer
    {
        const int MaxBlocks = 440;   // у Telegram предел 500 блоков: строка таблицы и пункт списка — тоже блок
        const int Fold = 14;         // строк видно сразу, остальное сворачивается

        static List<string[]> ReadRows(string s) { try { return JsonSerializer.Deserialize<List<string[]>>(s[1..^1]) ?? new(); } catch { return new(); } }
        static string Visible(string s) => WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", ""));
        static string E(string s) => WebUtility.HtmlEncode(s ?? "");

        public static string Render(string html)
        {
            html ??= "";
            var res = Build(html, true);
            // слишком много блоков — без таблиц и списков: такое сообщение Telegram примет
            return Regex.Matches(res, "<(p|tr|li|h[1-6]|blockquote|details|pre|footer)[ >]").Count > MaxBlocks ? Build(html, false) : res;
        }

        static string Build(string html, bool smart, bool first = true)
        {
            var sb = new StringBuilder();
            // блочные куски, внутри которых переносы трогать нельзя
            var parts = Regex.Split(html, @"(<details[^>]*>.*?</details>|<pre[^>]*>.*?</pre>|<blockquote[^>]*>.*?</blockquote>|<tg-map[^>]*/>|<hr/?>|\u0002.*?\u0003)", RegexOptions.Singleline);
            for (int pi = 0; pi < parts.Length; pi++)
            {
                var part = parts[pi];
                if (part.Length == 0) continue;
                bool Is(string tag) => part.StartsWith(tag, StringComparison.Ordinal);
                if (Is("<details"))
                {
                    var dm = Regex.Match(part, @"^<details([^>]*)><summary>(.*?)</summary>(.*)</details>$", RegexOptions.Singleline);
                    if (!dm.Success) { sb.Append(part); continue; }
                    // внутри раздела всё вложенное уже свёрнуто — второй раз не сворачиваем
                    sb.Append("<details").Append(dm.Groups[1].Value).Append("><summary>").Append(dm.Groups[2].Value).Append("</summary>").Append(Build(dm.Groups[3].Value, smart, false)).Append("</details>");
                    first = false;
                    continue;
                }
                if (Is("<pre") || Is("<tg-map") || Is("<hr")) { sb.Append(part); first = false; continue; }
                if (Is("<blockquote")) { sb.Append(Regex.Replace(part, "\r?\n", "<br>")); first = false; continue; }
                if (part[0] == '\u0002')   // не StartsWith(string): управляющие символы при сравнении по культуре игнорируются, и подходил любой текст
                {
                    var rows = ReadRows(part);
                    if (rows.Count == 0) continue;
                    sb.Append(Folded(rows.Skip(1).Select(r => "<tr>" + string.Concat(r.Select(c => "<td>" + E(c) + "</td>")) + "</tr>").ToList(),
                        "<table bordered striped>", "<tr>" + string.Concat(rows[0].Select(c => "<th>" + E(c) + "</th>")) + "</tr>", "</table>", smart));
                    first = false;
                    continue;
                }
                var paras = Regex.Split(part.Trim('\n'), @"\n\s*\n").Select(p => p.Trim('\n')).Where(p => p.Trim().Length > 0).ToList();
                for (int i = 0; i < paras.Count; i++)
                {
                    var p = paras[i];
                    // «🎛 <b>Заголовок</b>» в начале абзаца — настоящий заголовок («<b>Имя:</b> значение» — нет)
                    var head = Regex.Match(p, @"^([^\n<]{0,6})<b>([^<\n]{1,80})</b>([^\n<]{0,60})(\n|$)");
                    if (head.Success)
                    {
                        string name = head.Groups[2].Value, tail = head.Groups[3].Value;
                        if (tail.Trim() == "" || !name.EndsWith(':') && !tail.StartsWith(':'))
                        {
                            string tag = first ? "h3" : "h4";
                            sb.Append('<').Append(tag).Append('>').Append(head.Groups[1].Value).Append(name.TrimEnd(':')).Append(tail).Append("</").Append(tag).Append('>');
                            p = p[head.Length..];
                            if (p.Trim().Length == 0) { first = false; continue; }
                        }
                    }
                    bool last = i == paras.Count - 1 && parts.Skip(pi + 1).All(x => x.Trim().Length == 0);
                    Lines(sb, p, smart, last && !first);
                    first = false;
                }
            }
            return sb.ToString();
        }

        enum Kind { Text, Pair, Bullet, Number, Check, Quote }

        static readonly Regex PairRx = new(@"^(?<k>(?:[^\n<>]|</?b>|</?i>){1,70}?)(?<s>:(?<z>(?:</b>|</i>)?)| —)\s+(?<v>\S.*)$", RegexOptions.Compiled);
        const string CheckRx = @"^\s*(✅|☑️?|▫️?|⬜|☐|⛔)\s*(?=\S)";

        static string Key(Match m) => (m.Groups["k"].Value + m.Groups["z"].Value).Trim();

        static bool IsPair(string l)
        {
            if (l.TrimStart().StartsWith('/')) return false;
            var m = PairRx.Match(l);
            if (!m.Success || !Balanced(Key(m)) || !Balanced(m.Groups["v"].Value)) return false;
            var k = Visible(Key(m)).Trim();
            // предложение с двоеточием — не пара: у имени мало слов и нет знаков препинания
            return k.Length is >= 1 and <= 34 && k.Count(c => c == ' ') <= 4 && !Regex.IsMatch(k, @"[.!?;]\s|,\s.*,|/");
        }

        static Kind Classify(string l)
        {
            if (Regex.IsMatch(l, @"^\s*[•·]\s+\S")) return Kind.Bullet;
            if (Regex.IsMatch(l, @"^\s*\d{1,3}[.)]\s+\S")) return Kind.Number;
            if (Regex.IsMatch(l, CheckRx)) return Kind.Check;
            if (Regex.IsMatch(l, @"^\s*(💡|🔐|⚠️?|ℹ️?)\s*\S")) return Kind.Quote;
            return IsPair(l) ? Kind.Pair : Kind.Text;
        }

        static bool Balanced(string l)
        {
            foreach (var t in new[] { "b", "i", "code", "u", "s", "a" })
                if (Regex.Matches(l, "<" + t + "[ >]").Count != Regex.Matches(l, "</" + t + ">").Count) return false;
            return true;
        }

        static void Lines(StringBuilder sb, string p, bool smart, bool last)
        {
            var lines = p.Split('\n');
            // тег, открытый на одной строке и закрытый на другой, — делить абзац нельзя
            if (!smart || lines.Any(l => !Balanced(l))) { sb.Append("<p>").Append(p.Replace("\n", "<br>")).Append("</p>"); return; }

            // строки одного смысла — группой; одиночная «пара» или «пункт» среди текста остаётся текстом
            var groups = new List<(Kind Kind, List<string> Lines)>();
            foreach (var l in lines)
            {
                var k = Classify(l);
                if (groups.Count > 0 && groups[^1].Kind == k) groups[^1].Lines.Add(l); else groups.Add((k, new List<string> { l }));
            }
            var merged = new List<(Kind Kind, List<string> Lines)>();
            foreach (var g in groups)
            {
                var k = g.Lines.Count < 2 && g.Kind is Kind.Pair or Kind.Number or Kind.Check && g.Lines.Count < 2 ? Kind.Text : g.Kind;
                if (k == Kind.Text && merged.Count > 0 && merged[^1].Kind == Kind.Text) merged[^1].Lines.AddRange(g.Lines); else merged.Add((k, g.Lines));
            }

            foreach (var (kind, g) in merged)
                switch (kind)
                {
                    case Kind.Pair:
                        sb.Append(Folded(g.Select(l => { var m = PairRx.Match(l); return "<tr><td>" + Key(m) + "</td><td>" + m.Groups["v"].Value.Trim() + "</td></tr>"; }).ToList(), "<table bordered striped>", "", "</table>", true));
                        break;
                    case Kind.Bullet:
                        sb.Append(Folded(g.Select(l => "<li>" + Regex.Replace(l, @"^\s*[•·]\s+", "") + "</li>").ToList(), "<ul>", "", "</ul>", true));
                        break;
                    case Kind.Number:
                        sb.Append(Folded(g.Select(l => { var m = Regex.Match(l, @"^\s*(\d{1,3})[.)]\s+"); return $"<li value=\"{int.Parse(m.Groups[1].Value)}\">" + l[m.Length..] + "</li>"; }).ToList(), "<ol>", "", "</ol>", true));
                        break;
                    case Kind.Check:
                        sb.Append(Folded(g.Select(l =>
                        {
                            var m = Regex.Match(l, CheckRx);
                            return "<li><input type=\"checkbox\"" + (m.Groups[1].Value[0] is '✅' or '☑' ? " checked" : "") + ">" + l[m.Length..] + "</li>";
                        }).ToList(), "<ul>", "", "</ul>", true));
                        break;
                    case Kind.Quote:
                        sb.Append("<blockquote>").Append(string.Join("<br>", g.Select(l => l.Trim()))).Append("</blockquote>");
                        break;
                    default:
                    {
                        var text = string.Join("<br>", g);
                        var it = last && merged.Count == 1 ? Regex.Match(text, "^<i>((?:(?!</?i>).)*)</i>$", RegexOptions.Singleline) : Match.Empty;
                        if (it.Success) sb.Append("<footer>").Append(it.Groups[1].Value).Append("</footer>");
                        else sb.Append("<p>").Append(text).Append("</p>");
                        break;
                    }
                }
        }

        static string Folded(List<string> items, string open, string head, string close, bool fold)
        {
            if (!fold || items.Count <= Fold + 4) return open + head + string.Concat(items) + close;
            return open + head + string.Concat(items.Take(Fold)) + close +
                   $"<details><summary>＋ {items.Count - Fold}</summary>" + open + string.Concat(items.Skip(Fold)) + close + "</details>";
        }
    }
}
