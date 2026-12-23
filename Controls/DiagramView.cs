using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland.Controls
{
    /// <summary>Схемы Mermaid прямо в ответе: блок-схема, диалог по времени, круговая и столбчатая диаграмма. Незнакомый вид остаётся кодом.</summary>
    static class DiagramView
    {
        static readonly Brush Ink = B("#ECECEE"), Soft = B("#A6A6AE"), Fill = B("#26262B"), Edge = B("#55555E"), Wire = B("#8A8A94"), Back = B("#17171A");
        /// <summary>Спокойные цвета долей: различимы и рядом, и при нарушении цветовосприятия.</summary>
        static readonly Brush[] Parts = new[] { "#7FA6D9", "#D9A066", "#86B58A", "#C08BB5", "#D7C26E", "#7FB9B5", "#CF8379", "#A39BD1" }.Select(B).ToArray();
        static Brush B(string hex) { var b = UI.Hex(hex); b.Freeze(); return b; }

        public static FrameworkElement Make(string src, double size)
        {
            try
            {
                var lines = src.Split('\n', ';').Select(l => Regex.Replace(l, @"%%.*$", "").Trim()).Where(l => l != "").ToList();
                // заголовок между --- и --- не нужен
                if (lines.Count > 0 && lines[0] == "---") { int e = lines.IndexOf("---", 1); if (e > 0) lines = lines.Skip(e + 1).ToList(); }
                if (lines.Count < 2 || lines.Count > 220) return null;
                var head = lines[0].ToLowerInvariant();
                var el = Regex.IsMatch(head, @"^(graph|flowchart)\b") ? Flow(lines, size)
                    : head.StartsWith("statediagram") ? Flow(lines.Select(l => Regex.Replace(l, @"^(\S+)\s*-->\s*(\S+)\s*:\s*(.+)$", "$1 -->|$3| $2").Replace("[*]", "*")).ToList(), size)
                    : head == "sequencediagram" ? Talk(src.Split('\n').Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("%%")).ToList(), size)
                    : head.StartsWith("pie") ? Pie(src.Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList(), size)
                    : head.StartsWith("xychart") ? Bars(lines, size) : null;
                return el;
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException) { Log.Info("diagram: " + e.Message); return null; }
        }

        static FormattedText T(string s, double size, Brush ink, double most = 190, bool bold = false)
        {
            var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Looks.Font, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, ink, 1.25) { MaxTextWidth = Math.Max(20, most), TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = 6 };
            t.MaxTextWidth = Math.Min(most, Math.Ceiling(t.Width) + 1);
            return t;
        }
        /// <summary>Текст подписи: кавычки, переносы &lt;br&gt; и коды знаков.</summary>
        static string Label(string s) => System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(s.Trim().Trim('"', '`'), @"<br\s*/?>|\\n", "\n"), @"</?[a-z][^>]*>|\*\*", "")).Replace("#quot;", "\"").Trim();

        sealed class Canvas_ : FrameworkElement
        {
            public Action<DrawingContext> Paint; public Size Size_;
            protected override Size MeasureOverride(Size _) => Size_;
            protected override void OnRender(DrawingContext dc) { dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); Paint(dc); }
        }

        static void Arrow(DrawingContext dc, Brush ink, Point to, Vector dir)
        {
            if (dir.Length < 0.01) return; dir.Normalize(); var n = new Vector(-dir.Y, dir.X);
            var g = new StreamGeometry(); using (var o = g.Open()) { o.BeginFigure(to, true, true); o.LineTo(to - dir * 8 + n * 4, true, false); o.LineTo(to - dir * 8 - n * 4, true, false); }
            dc.DrawGeometry(ink, null, g);
        }

        // ------------------------------------------------------------------
        //  Блок-схема
        // ------------------------------------------------------------------

        sealed class Node { public string Id, Text; public char Shape = '['; public int Layer = -1; public double X, Y, W, H, Key; public FormattedText Ft; public bool Dummy; }
        sealed class Link { public Node A, B; public string Text = ""; public bool Dash, Thick, Head = true; public List<Node> Way; public bool Back; }

        static FrameworkElement Flow(List<string> lines, double size)
        {
            bool side = Regex.IsMatch(lines[0], @"\b(LR|RL)\b"), flip = Regex.IsMatch(lines[0], @"\b(RL|BT)\b");
            var nodes = new Dictionary<string, Node>(); var links = new List<Link>();
            Node Get(string id) { if (!nodes.TryGetValue(id, out var n)) nodes[id] = n = new Node { Id = id, Text = id == "*" ? "" : id, Shape = id == "*" ? '*' : '[' }; return n; }
            foreach (var line in lines.Skip(1))
            {
                if (Regex.Match(line, @"^direction\s+(\w+)") is { Success: true }) continue;
                if (Regex.IsMatch(line, @"^(subgraph|end|classDef|class|style|linkStyle|click|note|state|accTitle|accDescr|\})(\s|$)", RegexOptions.IgnoreCase)) continue;
                int i = 0; List<Node> prev = null; Link pend = null;
                void Space() { while (i < line.Length && line[i] == ' ') i++; }
                Node One()
                {
                    Space();
                    var m = Regex.Match(line[i..], @"^(\*|[\p{L}\p{N}_](?:[\p{L}\p{N}_.]|-(?![-.>]))*)"); if (!m.Success) return null;
                    i += m.Length; var n = Get(m.Value);
                    foreach (var (a, b, shape) in new[] { ("([", "])", '('), ("[[", "]]", '['), ("[(", ")]", 'o'), ("((", "))", 'O'), ("{{", "}}", 'h'), ("[/", "/]", '/'), ("[\\", "\\]", '/'), ("[", "]", '['), ("(", ")", 'r'), ("{", "}", '{'), (">", "]", '[') })
                        if (line.AsSpan(i).StartsWith(a))
                        {
                            // в кавычках скобки — часть текста
                            int q = i + a.Length, e = q < line.Length && line[q] == '"' && line.IndexOf('"', q + 1) is > 0 and var qe ? line.IndexOf(b, qe) : line.IndexOf(b, q);
                            if (e > 0) { n.Text = Label(line[q..e]); n.Shape = shape; i = e + b.Length; }
                            break;
                        }
                    var cls = Regex.Match(line[i..], @"^:::\w+"); i += cls.Length;
                    return n;
                }
                while (i < line.Length)
                {
                    var group = new List<Node>();
                    while (One() is { } n) { group.Add(n); Space(); if (i < line.Length && line[i] == '&') { i++; continue; } break; }
                    if (group.Count == 0) break;
                    if (prev != null && pend != null) foreach (var a in prev) foreach (var b in group) links.Add(new Link { A = a, B = b, Text = pend.Text, Dash = pend.Dash, Thick = pend.Thick, Head = pend.Head });
                    Space();
                    var w = Regex.Match(line[i..], @"^(?:<)?(?:(?<k>--|==|-\.)\s*(?<t>[^-=.>|][^>|]*?)\s*(?<e>-{2,}>?|={2,}>?|\.+->?)|(?<k>-{2,}|={2,}|-\.+-)(?<e>[>xo]?))\s*(?:\|(?<t>[^|]*)\|)?");
                    if (!w.Success) break;
                    i += w.Length; var kind = w.Groups["k"].Value;
                    pend = new Link { Text = Label(w.Groups["t"].Value), Dash = kind.Contains('.'), Thick = kind.Contains('='), Head = w.Groups["e"].Value.EndsWith('>') || w.Groups["e"].Value is "x" or "o" };
                    prev = group;
                }
            }
            if (nodes.Count < 1 || nodes.Count > 80) return null;

            // слои: каждый узел ниже всех, кто на него указывает; обратные стрелки на раскладку не влияют
            var state = new Dictionary<Node, int>();
            void Visit(Node n) { state[n] = 1; foreach (var l in links.Where(l => l.A == n)) { if (state.GetValueOrDefault(l.B) == 1) l.Back = true; else if (!state.ContainsKey(l.B)) Visit(l.B); } state[n] = 2; }
            foreach (var n in nodes.Values) if (!state.ContainsKey(n)) Visit(n);
            foreach (var n in nodes.Values) n.Layer = 0;
            for (int pass = 0, moved = 1; moved > 0 && pass < nodes.Count + 1; pass++) { moved = 0; foreach (var l in links.Where(l => !l.Back && l.A != l.B)) if (l.B.Layer < l.A.Layer + 1) { l.B.Layer = l.A.Layer + 1; moved++; } }

            var all = nodes.Values.ToList();
            foreach (var n in all)
            {
                n.Ft = T(n.Text == "" ? " " : n.Text, size, Ink);
                n.W = Math.Max(46, n.Ft.Width + 28); n.H = n.Ft.Height + 18;
                if (n.Shape == '{') { n.W = n.Ft.Width * 1.45 + 34; n.H = n.Ft.Height * 1.5 + 26; }
                if (n.Shape == 'O') n.W = n.H = Math.Max(n.Ft.Width, n.Ft.Height) + 26;
                if (n.Shape == '*') n.W = n.H = 16;
            }
            // длинные стрелки ведём через пустые места в промежуточных слоях, чтобы не шли сквозь блоки
            foreach (var l in links)
            {
                l.Way = new() { l.A };
                int a = l.A.Layer, b = l.B.Layer, step = Math.Sign(b - a);
                for (int k = a + step; step != 0 && k != b; k += step) { var d = new Node { Dummy = true, Layer = k, W = 14, H = 14, Text = "" }; all.Add(d); l.Way.Add(d); }
                l.Way.Add(l.B);
            }
            var layers = all.GroupBy(n => n.Layer).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
            var near = new Dictionary<Node, List<Node>>();
            void Near(Node a, Node b) { (near.TryGetValue(a, out var l) ? l : near[a] = new()).Add(b); }
            foreach (var l in links) for (int k = 0; k + 1 < l.Way.Count; k++) { Near(l.Way[k], l.Way[k + 1]); Near(l.Way[k + 1], l.Way[k]); }
            for (int pass = 0; pass < 8; pass++)
                foreach (var (layer, at) in (pass % 2 == 0 ? layers.Select((l, i) => (l, i)) : layers.Select((l, i) => (l, i)).Reverse()).ToList())
                {
                    int other = at + (pass % 2 == 0 ? -1 : 1); if (other < 0 || other >= layers.Count) continue;
                    var pos = layers[other].Select((n, i) => (n, i)).ToDictionary(x => x.n, x => (double)x.i);
                    for (int k = 0; k < layer.Count; k++) { var q = near.GetValueOrDefault(layer[k])?.Where(pos.ContainsKey).Select(n => pos[n]).ToList(); layer[k].Key = q is { Count: > 0 } ? q.Average() : k; }
                    var sorted = layer.OrderBy(n => n.Key).ToList(); layer.Clear(); layer.AddRange(sorted);
                }
            // места: поперёк — рядом друг с другом и ближе к соседям, вдоль — по слоям
            double Across(Node n) => side ? n.H : n.W; double Along(Node n) => side ? n.W : n.H;
            foreach (var layer in layers) { double x = 0; foreach (var n in layer) { n.X = x + Across(n) / 2; x += Across(n) + 26; } double half = (x - 26) / 2; foreach (var n in layer) n.X -= half; }
            for (int pass = 0; pass < 12; pass++)
                foreach (var layer in pass % 2 == 0 ? layers : Enumerable.Reverse(layers).ToList())
                {
                    foreach (var n in layer) if (near.TryGetValue(n, out var q)) n.X = n.X * 0.3 + q.Average(m => m.X) * 0.7;
                    for (int k = 1; k < layer.Count; k++) { double min = layer[k - 1].X + (Across(layer[k - 1]) + Across(layer[k])) / 2 + 26; if (layer[k].X < min) { double push = (min - layer[k].X) / 2; layer[k].X = min - push; for (int j = k - 1; j >= 0; j--) { double most = layer[j + 1].X - (Across(layer[j]) + Across(layer[j + 1])) / 2 - 26; if (layer[j].X <= most) break; layer[j].X = most; } } }
                    for (int k = 1; k < layer.Count; k++) layer[k].X = Math.Max(layer[k].X, layer[k - 1].X + (Across(layer[k - 1]) + Across(layer[k])) / 2 + 26);
                }
            double y = 0; var tags = links.Where(l => l.Text != "").ToDictionary(l => l, l => T(l.Text, size - 1.5, Soft, 130));
            for (int k = 0; k < layers.Count; k++)
            {
                double h = layers[k].Max(Along); foreach (var n in layers[k]) n.Y = y + h / 2;
                double gap = 38; foreach (var (l, t) in tags) if (Math.Min(l.A.Layer, l.B.Layer) == layers[k][0].Layer) gap = Math.Max(gap, (side ? t.Width : t.Height) + 34);
                y += h + gap;
            }
            double low = all.Min(n => n.X - Across(n) / 2) - 14, high = all.Max(n => n.X + Across(n) / 2) + 14, end = all.Max(n => n.Y + Along(n) / 2) + 14;
            double loops = links.Any(l => l.A == l.B) ? 34 : 0; high += loops;
            foreach (var n in all) { double a = n.X - low, b = flip ? end - n.Y : n.Y + 14; (n.X, n.Y) = side ? (b, a) : (a, b); }
            var total = side ? new Size(end + 14, high - low) : new Size(high - low, end + 14);

            return new Canvas_
            {
                Size_ = total, Paint = dc =>
                {
                    foreach (var l in links)
                    {
                        var pen = new Pen(Wire, l.Thick ? 2.4 : 1.3) { DashStyle = l.Dash ? new DashStyle(new double[] { 3, 3 }, 0) : DashStyles.Solid }; pen.Freeze();
                        if (l.A == l.B)
                        {
                            var n = l.A; var g0 = new StreamGeometry(); using (var o = g0.Open()) { o.BeginFigure(new(n.X + n.W / 2, n.Y - 6), false, false); o.BezierTo(new(n.X + n.W / 2 + 30, n.Y - 22), new(n.X + n.W / 2 + 30, n.Y + 22), new(n.X + n.W / 2 + 2, n.Y + 6), true, false); }
                            dc.DrawGeometry(null, pen, g0); Arrow(dc, Wire, new(n.X + n.W / 2, n.Y + 5), new Vector(-1, -0.4)); continue;
                        }
                        var pts = l.Way.Select(n => new Point(n.X, n.Y)).ToList();
                        pts[0] = Rim(l.A, pts[1], side); pts[^1] = Rim(l.B, pts[^2], side);
                        // туда и обратно между теми же блоками — две линии рядом, а не одна поверх другой
                        if (links.Any(o => o.A == l.B && o.B == l.A)) { var off = (l.Back ? 1 : -1) * Math.Min(26, (side ? Math.Min(l.A.H, l.B.H) : Math.Min(l.A.W, l.B.W)) / 5); for (int k = 0; k < pts.Count; k++) pts[k] += side ? new Vector(0, off) : new Vector(off, l.A.Shape == '{' && k == 0 || l.B.Shape == '{' && k == pts.Count - 1 ? Math.Sign(pts[k == 0 ? 1 : k - 1].Y - pts[k].Y) * -Math.Abs(off) * (k == 0 ? l.A.H / l.A.W : l.B.H / l.B.W) : 0); }
                        var g = new StreamGeometry(); Vector dir = default;
                        using (var o = g.Open())
                        {
                            o.BeginFigure(pts[0], false, false);
                            for (int k = 1; k < pts.Count; k++) { var (a, b) = (pts[k - 1], pts[k]); var (c1, c2) = side ? (new Point((a.X + b.X) / 2, a.Y), new Point((a.X + b.X) / 2, b.Y)) : (new Point(a.X, (a.Y + b.Y) / 2), new Point(b.X, (a.Y + b.Y) / 2)); o.BezierTo(c1, c2, b, true, true); dir = b - c2; }
                        }
                        dc.DrawGeometry(null, pen, g);
                        if (l.Head) Arrow(dc, Wire, pts[^1], dir);
                        if (tags.TryGetValue(l, out var t)) { int k = pts.Count / 2; var m = new Point((pts[k - 1].X + pts[k].X) / 2, (pts[k - 1].Y + pts[k].Y) / 2); dc.DrawRoundedRectangle(Back, null, new Rect(m.X - t.Width / 2 - 5, m.Y - t.Height / 2 - 1, t.Width + 10, t.Height + 2), 4, 4); dc.DrawText(t, new Point(m.X - t.MaxTextWidth / 2, m.Y - t.Height / 2)); }
                    }
                    var line = new Pen(Edge, 1.2); line.Freeze();
                    foreach (var n in all.Where(n => !n.Dummy))
                    {
                        var r = new Rect(n.X - n.W / 2, n.Y - n.H / 2, n.W, n.H);
                        switch (n.Shape)
                        {
                            case '{': Shape(dc, line, new(n.X, r.Top), new(r.Right, n.Y), new(n.X, r.Bottom), new(r.Left, n.Y)); break;
                            case 'h': Shape(dc, line, new(r.Left, n.Y), new(r.Left + 12, r.Top), new(r.Right - 12, r.Top), new(r.Right, n.Y), new(r.Right - 12, r.Bottom), new(r.Left + 12, r.Bottom)); break;
                            case '/': Shape(dc, line, new(r.Left + 10, r.Top), new(r.Right, r.Top), new(r.Right - 10, r.Bottom), new(r.Left, r.Bottom)); break;
                            case 'O': dc.DrawEllipse(Fill, line, new(n.X, n.Y), n.W / 2, n.H / 2); break;
                            case '*': dc.DrawEllipse(Wire, null, new(n.X, n.Y), 8, 8); break;
                            case 'o': dc.DrawRoundedRectangle(Fill, line, r, 6, 6); dc.DrawLine(line, new(r.Left + 2, r.Top + 6), new(r.Right - 2, r.Top + 6)); break;
                            default: { double c = n.Shape == '(' ? n.H / 2 : n.Shape == 'r' ? 12 : 7; dc.DrawRoundedRectangle(Fill, line, r, c, c); break; }
                        }
                        if (n.Shape != '*') dc.DrawText(n.Ft, new Point(n.X - n.Ft.MaxTextWidth / 2, n.Y - n.Ft.Height / 2 + (n.Shape == 'o' ? 2 : 0)));
                    }
                },
            };
        }
        static void Shape(DrawingContext dc, Pen pen, params Point[] p) { var g = new StreamGeometry(); using (var o = g.Open()) { o.BeginFigure(p[0], true, true); o.PolyLineTo(p.Skip(1).ToList(), true, true); } dc.DrawGeometry(Fill, pen, g); }
        /// <summary>Где стрелка касается блока: на стороне, обращённой к соседу.</summary>
        static Point Rim(Node n, Point to, bool side) => side ? new Point(n.X + Math.Sign(to.X - n.X) * n.W / 2, n.Y) : new Point(n.X, n.Y + Math.Sign(to.Y - n.Y) * n.H / 2);

        // ------------------------------------------------------------------
        //  Диалог по времени
        // ------------------------------------------------------------------

        static FrameworkElement Talk(List<string> lines, double size)
        {
            var who = new List<string>(); var name = new Dictionary<string, string>();
            void Who(string id, string title = null) { if (!name.ContainsKey(id)) { who.Add(id); name[id] = title ?? id; } else if (title != null) name[id] = title; }
            var steps = new List<(char Kind, string A, string B, string Text, bool Dash, bool Head)>();
            foreach (var l in lines.Skip(1))
            {
                var m = Regex.Match(l, @"^(?:participant|actor)\s+(\S+)(?:\s+as\s+(.+))?$", RegexOptions.IgnoreCase);
                if (m.Success) { Who(m.Groups[1].Value, m.Groups[2].Success ? Label(m.Groups[2].Value) : null); continue; }
                m = Regex.Match(l, @"^(.+?)\s*(--?(?:>>|>|x|\)))\s*[+-]?\s*(.+?)\s*:\s*(.*)$");
                if (m.Success) { var (a, b) = (m.Groups[1].Value.Trim(), m.Groups[3].Value.Trim()); Who(a); Who(b); steps.Add(('m', a, b, Label(m.Groups[4].Value), m.Groups[2].Value.StartsWith("--"), m.Groups[2].Value.TrimStart('-') != ">")); continue; }
                m = Regex.Match(l, @"^Note\s+(?:over|left of|right of)\s+([^:]+):\s*(.+)$", RegexOptions.IgnoreCase);
                if (m.Success) { var ids = m.Groups[1].Value.Split(',').Select(v => v.Trim()).ToArray(); foreach (var id in ids) Who(id); steps.Add(('n', ids[0], ids[^1], Label(m.Groups[2].Value), false, false)); continue; }
                m = Regex.Match(l, @"^(loop|alt|opt|par|else|and|critical|break)\b\s*(.*)$", RegexOptions.IgnoreCase);
                if (m.Success) steps.Add(('g', "", "", (m.Groups[1].Value.ToLowerInvariant() switch { "loop" => "повтор", "alt" => "если", "opt" => "по желанию", "else" => "иначе", "par" or "and" => "одновременно", _ => "" }) is { Length: > 0 } w ? I18n.T(w) + " " + m.Groups[2].Value : m.Groups[2].Value, false, false));
            }
            if (who.Count is < 1 or > 12 || steps.Count == 0) return null;
            var heads = who.Select(w => T(name[w], size, Ink, 150, true)).ToList(); var texts = steps.Select(s => T(s.Text == "" ? " " : s.Text, size - 1, s.Kind == 'g' ? Soft : Ink, 230)).ToList();
            var x = new double[who.Count]; x[0] = heads[0].Width / 2 + 24;
            for (int i = 1; i < who.Count; i++)
            {
                x[i] = x[i - 1] + Math.Max(110, (heads[i - 1].Width + heads[i].Width) / 2 + 44);
                for (int s = 0; s < steps.Count; s++) if (steps[s].Kind == 'm') { int a = who.IndexOf(steps[s].A), b = who.IndexOf(steps[s].B); if (Math.Max(a, b) == i && a != b) x[i] = Math.Max(x[i], x[Math.Min(a, b)] + texts[s].Width + 34); }
            }
            double top = heads.Max(h => h.Height) + 18, y = top + 22; var ys = new List<double>();
            for (int s = 0; s < steps.Count; s++) { ys.Add(y); y += texts[s].Height + (steps[s].Kind == 'm' ? steps[s].A == steps[s].B ? 34 : 22 : 24); }
            double wide = Math.Max(x[^1] + heads[^1].Width / 2 + 24, steps.Select((s, i) => s.Kind == 'm' && s.A == s.B ? x[who.IndexOf(s.A)] + 44 + texts[i].Width : 0).Max() + 10);
            return new Canvas_
            {
                Size_ = new(wide, y + 8), Paint = dc =>
                {
                    var life = new Pen(Edge, 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) }; var line = new Pen(Edge, 1.2);
                    for (int i = 0; i < who.Count; i++) { dc.DrawLine(life, new(x[i], top), new(x[i], y)); dc.DrawRoundedRectangle(Fill, line, new Rect(x[i] - heads[i].Width / 2 - 14, 2, heads[i].Width + 28, top - 4), 8, 8); dc.DrawText(heads[i], new(x[i] - heads[i].MaxTextWidth / 2, (top - heads[i].Height) / 2)); }
                    for (int s = 0; s < steps.Count; s++)
                    {
                        var (k, a, b, _, dash, head) = steps[s]; var t = texts[s]; double at = ys[s];
                        if (k == 'g') { dc.DrawLine(life, new(8, at + t.Height / 2), new(wide - 8, at + t.Height / 2)); dc.DrawRoundedRectangle(Back, null, new Rect(12, at - 1, t.Width + 12, t.Height + 2), 4, 4); dc.DrawText(t, new(18 - (t.MaxTextWidth - t.Width) / 2, at)); continue; }
                        double xa = x[who.IndexOf(a)], xb = x[who.IndexOf(b)];
                        if (k == 'n') { double l = Math.Min(xa, xb), r = Math.Max(xa, xb), m = (l + r) / 2, w = Math.Max(t.Width + 20, r - l + 30); dc.DrawRoundedRectangle(B("#33301F"), new Pen(B("#5E5836"), 1), new Rect(m - w / 2, at - 4, w, t.Height + 8), 6, 6); dc.DrawText(t, new(m - t.MaxTextWidth / 2, at)); continue; }
                        var pen = new Pen(Wire, 1.4) { DashStyle = dash ? new DashStyle(new double[] { 4, 3 }, 0) : DashStyles.Solid };
                        if (a == b) { var g = new StreamGeometry(); using (var o = g.Open()) { o.BeginFigure(new(xa, at + 6), false, false); o.LineTo(new(xa + 32, at + 6), true, false); o.LineTo(new(xa + 32, at + 24), true, false); o.LineTo(new(xa + 2, at + 24), true, false); } dc.DrawGeometry(null, pen, g); Arrow(dc, Wire, new(xa + 1, at + 24), new(-1, 0)); dc.DrawText(t, new(xa + 40 - (t.MaxTextWidth - t.Width) / 2, at + 6)); continue; }
                        double ly = at + t.Height + 5; dc.DrawText(t, new((xa + xb) / 2 - t.MaxTextWidth / 2, at)); dc.DrawLine(pen, new(xa, ly), new(xb, ly)); if (head) Arrow(dc, Wire, new(xb, ly), new(xb - xa, 0));
                    }
                },
            };
        }

        // ------------------------------------------------------------------
        //  Доли и столбцы
        // ------------------------------------------------------------------

        static string N(double v) => v.ToString(Math.Abs(v) >= 1000 ? "N0" : "0.##", CultureInfo.CurrentCulture);

        static FrameworkElement Pie(List<string> lines, double size)
        {
            var title = Regex.Match(string.Join("\n", lines.Take(3)), @"title\s+(.+)").Groups[1].Value.Trim();
            var parts = lines.Select(l => Regex.Match(l, @"^""(.+)""\s*:\s*([\d.]+)$")).Where(m => m.Success).Select(m => (Name: m.Groups[1].Value, V: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).Where(p => p.V > 0).Take(8).ToList();
            double sum = parts.Sum(p => p.V); if (parts.Count == 0 || sum <= 0) return null;
            var names = parts.Select(p => T($"{p.Name} · {p.V / sum * 100:0.#}%", size, Ink, 260)).ToList(); var cap = title == "" ? null : T(title, size + 1, Ink, 420, true);
            double top = cap == null ? 6 : cap.Height + 16, r = 74, row = names.Max(n => n.Height) + 7, h = Math.Max(r * 2, row * parts.Count);
            return new Canvas_
            {
                Size_ = new(Math.Max(r * 2 + 40 + names.Max(n => n.Width) + 24, cap?.Width + 10 ?? 0), top + h + 8), Paint = dc =>
                {
                    if (cap != null) dc.DrawText(cap, new(2, 0));
                    var c = new Point(r + 4, top + h / 2); double a = -90;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        double s = parts[i].V / sum * 360; var gap = new Pen(Back, 2);
                        Point P(double deg, double rr) => new(c.X + rr * Math.Cos(deg * Math.PI / 180), c.Y + rr * Math.Sin(deg * Math.PI / 180));
                        if (s > 359.9) { dc.DrawEllipse(null, new Pen(Parts[i], 34), c, r - 17, r - 17); }
                        else { var g = new StreamGeometry(); using (var o = g.Open()) { o.BeginFigure(P(a, r), true, true); o.ArcTo(P(a + s, r), new(r, r), 0, s > 180, SweepDirection.Clockwise, true, false); o.LineTo(P(a + s, r - 34), true, false); o.ArcTo(P(a, r - 34), new(r - 34, r - 34), 0, s > 180, SweepDirection.Counterclockwise, true, false); } dc.DrawGeometry(Parts[i], gap, g); }
                        a += s; double y = top + (h - row * parts.Count) / 2 + i * row;
                        dc.DrawRoundedRectangle(Parts[i], null, new Rect(r * 2 + 34, y + names[i].Height / 2 - 5, 10, 10), 3, 3); dc.DrawText(names[i], new(r * 2 + 52 - (names[i].MaxTextWidth - names[i].Width) / 2, y));
                    }
                },
            };
        }

        static FrameworkElement Bars(List<string> lines, double size)
        {
            var all = string.Join("\n", lines); var title = Regex.Match(all, @"title\s+""?([^""\n]+)").Groups[1].Value;
            var x = Regex.Match(all, @"x-axis[^\[\n]*\[([^\]]+)\]").Groups[1].Value.Split(',').Select(Label).Where(s => s != "").ToList();
            var sets = Regex.Matches(all, @"^(bar|line)[^\[\n]*\[([^\]]+)\]", RegexOptions.Multiline).Select(m => (Line: m.Groups[1].Value == "line", V: m.Groups[2].Value.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())).Take(4).ToList();
            if (sets.Count == 0) return null; int n = Math.Min(40, sets.Max(s => s.V.Length)); if (n == 0) return null;
            double max = Math.Max(0, sets.Max(s => s.V.Max())), min = Math.Min(0, sets.Min(s => s.V.Min())); if (max - min < 1e-9) max = min + 1;
            double w = Math.Clamp(620.0 / n, 26, 74), h = 170; var cap = title == "" ? null : T(title, size + 1, Ink, 560, true); double top = (cap?.Height ?? 0) + 26, left = 8;
            var names = Enumerable.Range(0, n).Select(i => T(i < x.Count ? x[i] : (i + 1).ToString(), size - 2, Soft, w - 4)).ToList();
            double Y(double v) => top + (max - v) / (max - min) * h; int bars = Math.Max(1, sets.Count(s => !s.Line));
            return new Canvas_
            {
                Size_ = new(left * 2 + w * n, top + h + names.Max(t => t.Height) + 12), Paint = dc =>
                {
                    if (cap != null) dc.DrawText(cap, new(2, 0));
                    dc.DrawLine(new Pen(Edge, 1), new(left, Y(0)), new(left + w * n, Y(0))); int b = 0;
                    for (int s = 0; s < sets.Count; s++)
                    {
                        var ink = Parts[s];
                        if (sets[s].Line) { var pts = sets[s].V.Take(n).Select((v, i) => new Point(left + w * (i + 0.5), Y(v))).ToList(); for (int i = 1; i < pts.Count; i++) dc.DrawLine(new Pen(ink, 2), pts[i - 1], pts[i]); foreach (var p in pts) dc.DrawEllipse(ink, new Pen(Back, 2), p, 4, 4); continue; }
                        double bw = w * 0.7 / bars;
                        for (int i = 0; i < Math.Min(n, sets[s].V.Length); i++) { double v = sets[s].V[i], y0 = Y(Math.Max(0, v)), hh = Math.Max(1, Math.Abs(Y(v) - Y(0))); dc.DrawRoundedRectangle(ink, null, new Rect(left + w * i + w * 0.15 + b * bw + 1, y0, bw - 2, hh), 3, 3); if (bars == 1 && n <= 20) { var t = T(N(v), size - 2, Soft, w); dc.DrawText(t, new(left + w * (i + 0.5) - t.MaxTextWidth / 2, y0 - t.Height - 2)); } }
                        b++;
                    }
                    for (int i = 0; i < n; i++) dc.DrawText(names[i], new(left + w * (i + 0.5) - names[i].MaxTextWidth / 2, top + h + 6));
                },
            };
        }
    }
}
