using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml;

namespace NIsland.Controls
{
    /// <summary>
    /// Разбор рисунка SVG, который прислала модель: только фигуры, линии, заливки и надписи.
    /// Сценарии, ссылки наружу, картинки и подключаемые файлы не читаются вовсе. Недописанный рисунок разбирается до места обрыва.
    /// </summary>
    public sealed class SvgPic
    {
        public sealed class Shape
        {
            public Geometry Area; public string Text; public double Size; public bool Bold; public string Anchor; public Point At;
            public Brush Fill; public Brush Stroke; public double Width = 1; public PenLineCap Cap; public PenLineJoin Join; public double[] Dash;
            public double Alpha = 1; public Matrix Turn = Matrix.Identity;
        }
        public readonly List<Shape> Shapes = new();
        public Rect Box = new(0, 0, 300, 200);
        /// <summary>Рисунок ещё дописывается.</summary>
        public bool Partial;

        const int MostShapes = 3000, MostText = 400_000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        sealed record Mood(string Fill = "black", string Stroke = "none", double Width = 1, double FillA = 1, double StrokeA = 1, double Alpha = 1, string Cap = "", string Join = "", string Dash = "", double Size = 16, bool Bold = false, string Anchor = "start", string Color = "black", bool Hidden = false);

        public static SvgPic Read(string svg)
        {
            int from = svg?.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) ?? -1;
            if (from < 0 || svg.Length > MostText) return null;
            var p = new SvgPic(); var css = new Dictionary<string, Dictionary<string, string>>(); var fills = new Dictionary<string, Brush>(); var parts = new Dictionary<string, (string Name, Dictionary<string, string> A)>();
            // <style> и градиенты могут стоять после фигур — собираем их первым проходом
            foreach (Match m in Regex.Matches(svg, @"<style[^>]*>(?:\s*<!\[CDATA\[)?(.*?)</style>", RegexOptions.Singleline)) foreach (Match r in Regex.Matches(m.Groups[1].Value, @"([^{}]+)\{([^}]*)\}")) foreach (var k in r.Groups[1].Value.Split(',')) css[k.Trim()] = Pairs(r.Groups[2].Value, css.GetValueOrDefault(k.Trim()));
            Gradients(svg, fills);
            var set = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, ConformanceLevel = ConformanceLevel.Fragment, MaxCharactersInDocument = MostText, IgnoreComments = true, IgnoreProcessingInstructions = true };
            var ns = new XmlNamespaceManager(new NameTable()); ns.AddNamespace("xlink", "x"); ns.AddNamespace("inkscape", "x"); ns.AddNamespace("sodipodi", "x");
            var moods = new Stack<(Mood M, Matrix T, bool Skip)>(); moods.Push((new Mood(), Matrix.Identity, false)); bool sized = false;
            try
            {
                using var x = XmlReader.Create(new StringReader(svg[from..].Replace("&nbsp;", " ")), set, new XmlParserContext(null, ns, null, XmlSpace.None));
                (Mood M, Matrix T, bool Skip) text = default; Point pen = default; bool writing = false;
                while (x.Read())
                {
                    if (x.NodeType == XmlNodeType.EndElement)
                    {
                        if (moods.Count > 1) moods.Pop();
                        if (x.LocalName == "text") writing = false; else if (x.LocalName == "tspan" && moods.Count > 1) text = moods.Peek();
                        if (x.LocalName == "svg" && x.Depth == 0) return p;
                        continue;
                    }
                    if (x.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && writing && !text.Skip && !text.M.Hidden)
                    {
                        var s = Regex.Replace(x.Value, @"\s+", " "); if (s.Trim() == "") continue;
                        if (s.Length > 400) s = s[..400];
                        p.Add(new Shape { Text = s.Trim(), At = pen, Size = text.M.Size, Bold = text.M.Bold, Anchor = text.M.Anchor, Fill = Paint(text.M.Fill, text.M, fills), Alpha = text.M.Alpha * text.M.FillA, Turn = text.T });
                        pen.X += s.Length * text.M.Size * 0.52; continue;
                    }
                    if (x.NodeType != XmlNodeType.Element) continue;
                    var name = x.LocalName; bool empty = x.IsEmptyElement; var a = new Dictionary<string, string>();
                    while (x.MoveToNextAttribute()) a[x.LocalName] = x.Value;
                    x.MoveToElement();
                    var (was, turn, skip) = moods.Peek();
                    skip |= name is "defs" or "clipPath" or "mask" or "pattern" or "symbol" or "marker" or "style" or "title" or "desc" or "metadata" or "script" or "foreignObject" or "linearGradient" or "radialGradient" or "filter" or "image" or "a" && false;
                    if (a.TryGetValue("id", out var id) && name is "path" or "circle" or "rect" or "ellipse" or "polygon" or "polyline" or "line" && id != null) parts["#" + id] = (name, a);
                    var mood = Feel(was, name, a, css);
                    if (a.TryGetValue("transform", out var tr)) { var t = Turn(tr); t.Append(turn); turn = t; }
                    if (name == "svg" && !sized)
                    {
                        sized = true; var v = Nums(a.GetValueOrDefault("viewBox"));
                        if (v.Count == 4 && v[2] > 0 && v[3] > 0) p.Box = new Rect(v[0], v[1], v[2], v[3]);
                        else p.Box = new Rect(0, 0, Math.Max(1, Num(a, "width", 300)), Math.Max(1, Num(a, "height", 200)));
                    }
                    if (name is "text" or "tspan")
                    {
                        if (name == "text") { pen = new Point(Num(a, "x"), Num(a, "y")); writing = true; }
                        else { if (a.ContainsKey("x")) pen.X = Num(a, "x"); if (a.ContainsKey("y")) pen.Y = Num(a, "y"); }
                        pen.X += Em(a.GetValueOrDefault("dx"), mood.Size); pen.Y += Em(a.GetValueOrDefault("dy"), mood.Size); text = (mood, turn, skip);
                    }
                    else if (!skip && !mood.Hidden)
                    {
                        var (n, at) = (name, a); var place = turn;
                        if (name == "use" && a.GetValueOrDefault("href") is { } href && parts.TryGetValue(href, out var part)) { (n, at) = part; place = new Matrix(1, 0, 0, 1, Num(a, "x"), Num(a, "y")); place.Append(turn); mood = Feel(mood, n, at, css); }
                        if (Form(n, at) is { } g) p.Add(new Shape { Area = g, Fill = n == "line" ? null : Paint(mood.Fill, mood, fills, mood.FillA), Stroke = Paint(mood.Stroke, mood, fills, mood.StrokeA), Width = mood.Width, Alpha = mood.Alpha, Turn = place,
                            Cap = mood.Cap switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat }, Join = mood.Join switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter }, Dash = Nums(mood.Dash) is { Count: > 0 } d && d.All(v => v >= 0) && d.Sum() > 0 ? d.ToArray() : null });
                    }
                    if (!empty) moods.Push((mood, turn, skip)); else if (name == "text") writing = false;
                }
                p.Partial = true;
            }
            catch (XmlException) { p.Partial = true; }
            return p;
        }

        void Add(Shape s) { if (Shapes.Count < MostShapes && (s.Fill != null || s.Stroke != null)) Shapes.Add(s); }

        // ------------------------------------------------------------------
        static Dictionary<string, string> Pairs(string s, Dictionary<string, string> to = null)
        {
            to ??= new(); foreach (var p in (s ?? "").Split(';')) if (p.IndexOf(':') is > 0 and var i) to[p[..i].Trim()] = p[(i + 1)..].Replace("!important", "").Trim(); return to;
        }

        static Mood Feel(Mood m, string name, Dictionary<string, string> a, Dictionary<string, Dictionary<string, string>> css)
        {
            var own = new Dictionary<string, string>(a);
            void Over(string key) { if (css.TryGetValue(key, out var r)) foreach (var (k, v) in r) own[k] = v; }
            if (css.Count > 0) { Over(name); foreach (var c in (a.GetValueOrDefault("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) { Over("." + c); Over(name + "." + c); } if (a.TryGetValue("id", out var id)) Over("#" + id); }
            if (a.TryGetValue("style", out var st)) foreach (var (k, v) in Pairs(st)) own[k] = v;
            string S(string k, string was) => own.TryGetValue(k, out var v) && v != "inherit" ? v.Trim() : was;
            double N(string k, double was) => own.ContainsKey(k) ? Num(own, k, was) : was;
            return new Mood(S("fill", m.Fill), S("stroke", m.Stroke), Math.Clamp(N("stroke-width", m.Width), 0, 1000), Share(N("fill-opacity", m.FillA)), Share(N("stroke-opacity", m.StrokeA)), m.Alpha * Share(N("opacity", 1)), S("stroke-linecap", m.Cap), S("stroke-linejoin", m.Join), S("stroke-dasharray", m.Dash) is var d && d == "none" ? "" : d,
                Math.Clamp(Em(own.GetValueOrDefault("font-size"), m.Size, m.Size), 1, 1000), S("font-weight", m.Bold ? "bold" : "") is "bold" or "bolder" or "600" or "700" or "800" or "900", S("text-anchor", m.Anchor), S("color", m.Color), m.Hidden || S("display", "") == "none" || S("visibility", "") == "hidden");
        }
        static double Share(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 1;

        static Brush Paint(string s, Mood m, Dictionary<string, Brush> fills, double alpha = 1)
        {
            s = (s ?? "").Trim(); if (s is "" or "none" or "transparent") return null;
            if (Regex.Match(s, @"^url\(\s*['""]?(#[^)'""]+)['""]?\s*\)") is { Success: true } u) { if (!fills.TryGetValue(u.Groups[1].Value, out var b)) return null; if (alpha >= 1) return b; var c = b.Clone(); c.Opacity = alpha; c.Freeze(); return c; }
            if (Shade(s == "currentColor" ? m.Color : s) is not { } col) return null;
            col.A = (byte)Math.Round(col.A * alpha); if (col.A == 0) return null; var r = new SolidColorBrush(col); r.Freeze(); return r;
        }

        internal static Color? Shade(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant(); if (s is "" or "none" or "transparent" or "currentcolor") return s == "currentcolor" ? Colors.Black : null;
            if (Regex.Match(s, @"^#([0-9a-f]{3,8})$") is { Success: true } h)
            {
                var t = h.Groups[1].Value; if (t.Length is 3 or 4) t = string.Concat(t.Select(c => $"{c}{c}")); if (t.Length is not (6 or 8)) return null;
                byte B(int i) => Convert.ToByte(t.Substring(i, 2), 16); return Color.FromArgb(t.Length == 8 ? B(6) : (byte)255, B(0), B(2), B(4));
            }
            if (Regex.Match(s, @"^(rgb|hsl)a?\(([^)]*)\)") is { Success: true } f)
            {
                var p = Regex.Matches(f.Groups[2].Value, @"([-+]?[\d.]+)(%|deg)?").Select(m => (V: double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var v) ? v : 0, Pct: m.Groups[2].Value == "%")).ToList(); if (p.Count < 3) return null;
                double al = p.Count > 3 ? p[3].Pct ? p[3].V / 100 : p[3].V : 1; byte A = (byte)Math.Round(Share(al) * 255);
                byte B(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
                if (f.Groups[1].Value == "rgb") return Color.FromArgb(A, B(p[0].Pct ? p[0].V * 2.55 : p[0].V), B(p[1].Pct ? p[1].V * 2.55 : p[1].V), B(p[2].Pct ? p[2].V * 2.55 : p[2].V));
                double hue = ((p[0].V % 360) + 360) % 360 / 30, sat = Share(p[1].V / 100), li = Share(p[2].V / 100), k = sat * Math.Min(li, 1 - li);
                double C(double n) { double q = (n + hue) % 12; return li - k * Math.Max(-1, Math.Min(Math.Min(q - 3, 9 - q), 1)); }
                return Color.FromArgb(A, B(C(0) * 255), B(C(8) * 255), B(C(4) * 255));
            }
            try { return Regex.IsMatch(s, "^[a-z]+$") ? (Color)ColorConverter.ConvertFromString(s) : null; } catch (FormatException) { return null; }
        }

        static void Gradients(string svg, Dictionary<string, Brush> to)
        {
            foreach (Match m in Regex.Matches(svg, @"<(linear|radial)Gradient\b([^>]*?)(?:/>|>(.*?)</\1Gradient>)", RegexOptions.Singleline).Cast<Match>().Take(60))
            {
                var a = Attrs(m.Groups[2].Value); if (!a.TryGetValue("id", out var id)) continue;
                var stops = new GradientStopCollection();
                foreach (Match s in Regex.Matches(m.Groups[3].Value, @"<stop\b([^>]*?)/?>").Cast<Match>().Take(20)) { var q = Attrs(s.Groups[1].Value); foreach (var (k, v) in Pairs(q.GetValueOrDefault("style"))) q[k] = v; if (Shade(q.GetValueOrDefault("stop-color") ?? "black") is { } c) { c.A = (byte)(c.A * Share(Num(q, "stop-opacity", 1))); stops.Add(new GradientStop(c, Part(q, "offset", 0))); } }
                if (stops.Count == 0) { if (to.TryGetValue(a.GetValueOrDefault("href") ?? "", out var same)) to["#" + id] = same; continue; }
                // координаты «в точках рисунка» встречаются редко; тогда берём общий ход слева направо
                bool own = a.GetValueOrDefault("gradientUnits") == "userSpaceOnUse";
                GradientBrush b = m.Groups[1].Value == "linear" ? own ? new LinearGradientBrush(stops, 0) : new LinearGradientBrush(stops, new Point(Part(a, "x1", 0), Part(a, "y1", 0)), new Point(Part(a, "x2", 1), Part(a, "y2", 0)))
                    : new RadialGradientBrush(stops) { Center = own ? new(0.5, 0.5) : new(Part(a, "cx", 0.5), Part(a, "cy", 0.5)), GradientOrigin = own ? new(0.5, 0.5) : new(Part(a, "fx", Part(a, "cx", 0.5)), Part(a, "fy", Part(a, "cy", 0.5))), RadiusX = own ? 0.5 : Part(a, "r", 0.5), RadiusY = own ? 0.5 : Part(a, "r", 0.5) };
                b.Freeze(); to["#" + id] = b;
            }
        }
        static Dictionary<string, string> Attrs(string s) { var d = new Dictionary<string, string>(); foreach (Match m in Regex.Matches(s, @"([\w:-]+)\s*=\s*(?:""([^""]*)""|'([^']*)')")) d[m.Groups[1].Value.Split(':')[^1]] = m.Groups[2].Value + m.Groups[3].Value; return d; }
        static double Part(Dictionary<string, string> a, string k, double def) => a.TryGetValue(k, out var v) ? v.Trim().EndsWith('%') ? Num(a, k, def * 100) / 100 : Num(a, k, def) : def;

        // ------------------------------------------------------------------
        static double Num(Dictionary<string, string> a, string k, double def = 0) => a.TryGetValue(k, out var s) && Regex.Match(s, @"^\s*[-+]?(\d+\.?\d*|\.\d+)(e[-+]?\d+)?", RegexOptions.IgnoreCase) is { Success: true } m && double.TryParse(m.Value, NumberStyles.Float, Inv, out var v) && Math.Abs(v) < 1e6 ? v : def;
        static double Em(string s, double size, double def = 0) { if (string.IsNullOrWhiteSpace(s)) return def; double v = Num(new() { ["v"] = s }, "v", def); return s.TrimEnd().EndsWith("em") ? v * size : s.TrimEnd().EndsWith('%') ? v * size / 100 : v; }
        static readonly Regex Number = new(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");
        static List<double> Nums(string s) => Number.Matches(s ?? "").Select(m => double.TryParse(m.Value, NumberStyles.Float, Inv, out var v) && Math.Abs(v) < 1e6 ? v : 0).ToList();

        static Matrix Turn(string s)
        {
            var all = Matrix.Identity;
            foreach (Match m in Regex.Matches(s, @"(\w+)\s*\(([^)]*)\)"))
            {
                var n = Nums(m.Groups[2].Value); double A(int i, double d = 0) => i < n.Count ? n[i] : d; var t = Matrix.Identity;
                switch (m.Groups[1].Value)
                {
                    case "translate": t.Translate(A(0), A(1)); break;
                    case "scale": t.Scale(A(0, 1), A(1, A(0, 1))); break;
                    case "rotate": t.RotateAt(A(0), A(1), A(2)); break;
                    case "skewX": t.Skew(A(0), 0); break;
                    case "skewY": t.Skew(0, A(0)); break;
                    case "matrix" when n.Count == 6: t = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                }
                all.Prepend(t);
            }
            return all;
        }

        static Geometry Form(string name, Dictionary<string, string> a)
        {
            Geometry g = null;
            switch (name)
            {
                case "rect":
                    double w = Num(a, "width"), h = Num(a, "height"); if (a.GetValueOrDefault("width")?.EndsWith('%') == true) w *= 100; if (a.GetValueOrDefault("height")?.EndsWith('%') == true) h *= 100; if (w <= 0 || h <= 0) return null;
                    double rx = Num(a, "rx", Num(a, "ry")), ry = Num(a, "ry", rx); g = new RectangleGeometry(new Rect(Num(a, "x"), Num(a, "y"), w, h), Math.Clamp(rx, 0, w / 2), Math.Clamp(ry, 0, h / 2)); break;
                case "circle": if (Num(a, "r") is > 0 and var r) g = new EllipseGeometry(new Point(Num(a, "cx"), Num(a, "cy")), r, r); break;
                case "ellipse": if (Num(a, "rx") is > 0 and var ex && Num(a, "ry") is > 0 and var ey) g = new EllipseGeometry(new Point(Num(a, "cx"), Num(a, "cy")), ex, ey); break;
                case "line": g = new LineGeometry(new Point(Num(a, "x1"), Num(a, "y1")), new Point(Num(a, "x2"), Num(a, "y2"))); break;
                case "polyline" or "polygon":
                    var p = Nums(a.GetValueOrDefault("points")); if (p.Count < 4) return null;
                    var sg = new StreamGeometry(); using (var c = sg.Open()) { c.BeginFigure(new Point(p[0], p[1]), true, name == "polygon"); for (int i = 2; i + 1 < p.Count; i += 2) c.LineTo(new Point(p[i], p[i + 1]), true, true); } g = sg; break;
                case "path": try { g = Path(a.GetValueOrDefault("d")) is { Length: > 0 } d ? Geometry.Parse((a.GetValueOrDefault("fill-rule") == "evenodd" ? "F0 " : "F1 ") + d) : null; } catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidOperationException) { return null; } break;
            }
            if (g != null && !g.IsFrozen) g.Freeze();
            return g;
        }

        /// <summary>Путь SVG → запись, которую понимает Windows: числа могут быть слиты («1.5.5», «a1 1 0 01…»), а путь — оборван.</summary>
        internal static string Path(string d)
        {
            if (string.IsNullOrWhiteSpace(d)) return ""; var o = new StringBuilder(); int i = 0; char cmd = ' ';
            string Take(bool flag)
            {
                while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
                if (i >= d.Length) return null;
                if (flag) return d[i] is '0' or '1' ? d[i++].ToString() : null;
                var m = Number.Match(d, i); if (!m.Success || m.Index != i) return null; i += m.Length; return double.TryParse(m.Value, NumberStyles.Float, Inv, out var v) && Math.Abs(v) < 1e6 ? v.ToString("R", Inv) : null;
            }
            while (true)
            {
                while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
                if (i >= d.Length) break;
                if (char.IsLetter(d[i])) { cmd = d[i++]; if (cmd is 'z' or 'Z') { if (o.Length > 0) o.Append("Z "); cmd = ' '; continue; } }
                else if (cmd == ' ') break;
                int need = char.ToLowerInvariant(cmd) switch { 'm' or 'l' or 't' => 2, 'h' or 'v' => 1, 'c' => 6, 's' or 'q' => 4, 'a' => 7, _ => 0 };
                if (need == 0 || o.Length == 0 && char.ToLowerInvariant(cmd) != 'm') break;
                var n = new string[need]; bool ok = true; for (int k = 0; k < need && ok; k++) ok = (n[k] = Take(need == 7 && k is 3 or 4 && need == 7)) != null;
                if (!ok) break;
                o.Append(cmd).Append(string.Join(' ', n)).Append(' ');
                if (cmd == 'm') cmd = 'l'; else if (cmd == 'M') cmd = 'L';
            }
            return o.ToString();
        }
    }
}
