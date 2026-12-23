using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NIsland.Controls
{
    /// <summary>
    /// Формула LaTeX, набранная шрифтом Cambria Math из Windows: дроби, корни, индексы, суммы, матрицы, скобки по высоте.
    /// Непонятную команду показывает её именем — формула не пропадает целиком.
    /// </summary>
    public sealed class MathView : FrameworkElement
    {
        readonly Box _box;
        public string Source { get; }

        public MathView(string tex, double size, bool block, Brush ink)
        {
            Source = tex;
            var p = new Parser(tex, ink, block);
            _box = p.All(size * (block ? 1.22 : 1.08));
            ToolTip = null; SnapsToDevicePixels = false; HorizontalAlignment = HorizontalAlignment.Left;
            // в строке текста формула стоит на той же линии, что и буквы
            TextBlock.SetBaselineOffset(this, _box.A + 1);
            System.Windows.Automation.AutomationProperties.SetName(this, tex);
        }
        protected override Size MeasureOverride(Size _) => new(_box.W + 2, _box.A + _box.D + 2);
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            _box.Draw(dc, 1, _box.A + 1);
        }

        // ---- кирпичики: ширина, сколько над линией и сколько под ней

        abstract class Box { public double W, A, D; public abstract void Draw(DrawingContext dc, double x, double y); }

        sealed class Gap : Box { public Gap(double w) => W = w; public override void Draw(DrawingContext dc, double x, double y) { } }

        static readonly Typeface Face = new(new FontFamily("Cambria Math, Cambria, Segoe UI Symbol"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface Plain = new(new FontFamily("Cambria, Segoe UI Symbol"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(new FontFamily("Cambria, Segoe UI Symbol"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        sealed class Sign : Box
        {
            readonly FormattedText _t; readonly double _up; readonly double _k = 1;
            /// <summary>tall — растянуть до такой высоты: скобки вокруг дроби.</summary>
            public Sign(string s, double size, Brush ink, Typeface face = null, double tall = 0, double axis = 0)
            {
                _t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face ?? Face, size, ink, 1.25);
                var b = _t.BuildGeometry(new Point()).Bounds;
                if (b.IsEmpty) { W = _t.WidthIncludingTrailingWhitespace; return; }
                W = Math.Max(_t.WidthIncludingTrailingWhitespace, b.Right);
                A = _t.Baseline - b.Top; D = b.Bottom - _t.Baseline;
                if (tall <= 0) return;
                _k = Math.Max(1, tall / (A + D));
                double mid = (A - D) / 2 * _k; _up = axis - mid; A = tall / 2 + axis; D = tall / 2 - axis;
                if (_k == 1) { A = Math.Max(A, axis); }
            }
            public override void Draw(DrawingContext dc, double x, double y)
            {
                if (_k == 1 && _up == 0) { dc.DrawText(_t, new Point(x, y - _t.Baseline)); return; }
                dc.PushTransform(new MatrixTransform(1, 0, 0, _k, x, y - _up));
                dc.DrawText(_t, new Point(0, -_t.Baseline));
                dc.Pop();
            }
        }

        sealed class Row : Box
        {
            readonly List<Box> _all;
            public Row(List<Box> all) { _all = all; foreach (var b in all) { W += b.W; A = Math.Max(A, b.A); D = Math.Max(D, b.D); } }
            public override void Draw(DrawingContext dc, double x, double y) { foreach (var b in _all) { b.Draw(dc, x, y); x += b.W; } }
        }

        /// <summary>Набор готовых мест: дроби, индексы, матрицы.</summary>
        sealed class Set : Box
        {
            public readonly List<(Box B, double X, double Y)> At = new();
            public readonly List<Action<DrawingContext, double, double>> Lines = new();
            public void Put(Box b, double x, double y) { At.Add((b, x, y)); W = Math.Max(W, x + b.W); A = Math.Max(A, b.A - y); D = Math.Max(D, b.D + y); }
            public override void Draw(DrawingContext dc, double x, double y) { foreach (var (b, dx, dy) in At) b.Draw(dc, x + dx, y + dy); foreach (var l in Lines) l(dc, x, y); }
        }

        // ---- разбор

        sealed class Parser
        {
            readonly string _s; readonly Brush _ink; int _i, _deep; bool _wide;
            public Parser(string s, Brush ink, bool block) { _s = s ?? ""; _ink = ink; _wide = block; }

            public Box All(double size)
            {
                var rows = Table(size, null, "aligned");
                return rows;
            }

            static readonly Dictionary<string, string> Greek = "alpha α beta β gamma γ delta δ epsilon ϵ varepsilon ε zeta ζ eta η theta θ vartheta ϑ iota ι kappa κ lambda λ mu μ nu ν xi ξ omicron ο pi π varpi ϖ rho ρ varrho ϱ sigma σ varsigma ς tau τ upsilon υ phi ϕ varphi φ chi χ psi ψ omega ω Gamma Γ Delta Δ Theta Θ Lambda Λ Xi Ξ Pi Π Sigma Σ Upsilon Υ Phi Φ Psi Ψ Omega Ω hbar ℏ ell ℓ Re ℜ Im ℑ aleph ℵ partial ∂ nabla ∇ infty ∞ emptyset ∅ varnothing ∅ angle ∠ degree ° prime ′ dots … ldots … cdots ⋯ vdots ⋮ ddots ⋱ forall ∀ exists ∃ nexists ∄ neg ¬ lnot ¬ top ⊤ bot ⊥ triangle △ square □ blacksquare ■ star ⋆ checkmark ✓ dagger † % % $ $ & & # # _ _ { { } } | ‖ Vert ‖ vert | lbrace { rbrace } langle ⟨ rangle ⟩ lfloor ⌊ rfloor ⌋ lceil ⌈ rceil ⌉ backslash \\ imath ı jmath ȷ colon : S § P ¶ pounds £ euro €"
                .Split(' ').Chunk(2).ToDictionary(x => x[0], x => x[1]);
            // знаки, вокруг которых нужен воздух
            static readonly Dictionary<string, string> Signs = "times × cdot ⋅ div ÷ pm ± mp ∓ ast ∗ circ ∘ bullet ∙ oplus ⊕ ominus ⊖ otimes ⊗ odot ⊙ cap ∩ cup ∪ setminus ∖ land ∧ wedge ∧ lor ∨ vee ∨ sqcup ⊔ sqcap ⊓ leq ≤ le ≤ geq ≥ ge ≥ neq ≠ ne ≠ ll ≪ gg ≫ approx ≈ sim ∼ simeq ≃ cong ≅ equiv ≡ propto ∝ in ∈ notin ∉ ni ∋ subset ⊂ supset ⊃ subseteq ⊆ supseteq ⊇ subsetneq ⊊ parallel ∥ perp ⊥ mid ∣ nmid ∤ to → rightarrow → gets ← leftarrow ← leftrightarrow ↔ Rightarrow ⇒ implies ⟹ Leftarrow ⇐ impliedby ⟸ Leftrightarrow ⇔ iff ⟺ longrightarrow ⟶ longleftarrow ⟵ mapsto ↦ longmapsto ⟼ uparrow ↑ downarrow ↓ hookrightarrow ↪ rightharpoonup ⇀ rightleftharpoons ⇌ nearrow ↗ searrow ↘ models ⊨ vdash ⊢ dashv ⊣ therefore ∴ because ∵ prec ≺ succ ≻ preceq ⪯ succeq ⪰ lt < gt > coloneqq ≔ leqslant ⩽ geqslant ⩾ lesssim ≲ gtrsim ≳ doteq ≐ asymp ≍ triangleq ≜"
                .Split(' ').Chunk(2).ToDictionary(x => x[0], x => x[1]);
            static readonly Dictionary<string, string> Big = "sum ∑ prod ∏ coprod ∐ int ∫ iint ∬ iiint ∭ oint ∮ bigcup ⋃ bigcap ⋂ bigoplus ⨁ bigotimes ⨂ bigvee ⋁ bigwedge ⋀ bigsqcup ⨆".Split(' ').Chunk(2).ToDictionary(x => x[0], x => x[1]);
            static readonly HashSet<string> Words = new("sin cos tan cot sec csc arcsin arccos arctan sinh cosh tanh coth log ln lg exp det dim ker deg gcd hom arg tg ctg arctg sh ch th mod Pr".Split(' ')), Under = new("lim max min sup inf limsup liminf argmax argmin".Split(' '));
            static readonly Dictionary<string, string> Caps = "hat ^ widehat ^ bar ¯ vec → dot ˙ ddot ¨ dddot ⃛ tilde ~ widetilde ~ acute ´ grave ` check ˇ breve ˘ mathring ˚ overrightarrow → overleftarrow ←".Split(' ').Chunk(2).ToDictionary(x => x[0], x => x[1]);

            char C => _i < _s.Length ? _s[_i] : '\0';
            void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
            string Name() { int a = _i; if (_i < _s.Length && !char.IsAsciiLetter(_s[_i])) return _s[_i++].ToString(); while (_i < _s.Length && char.IsAsciiLetter(_s[_i])) _i++; var n = _s[a.._i]; if (C == '*') _i++; return n; }
            /// <summary>Содержимое скобок как текст.</summary>
            string Raw() { Skip(); if (C != '{') return _i < _s.Length ? _s[_i++].ToString() : ""; int d = 0, a = _i + 1; while (_i < _s.Length) { var c = _s[_i++]; if (c == '\\') _i++; else if (c == '{') d++; else if (c == '}' && --d == 0) return _s[a..(_i - 1)]; } _i = Math.Min(_i, _s.Length); return a <= _s.Length ? _s[a..] : ""; }

            static double Axis(double size) => size * 0.26;
            Sign Sym(string s, double size, Typeface f = null) => new(s, size, _ink, f);

            /// <summary>Одна группа или один знак.</summary>
            Box Arg(double size)
            {
                Skip();
                if (C != '{') return Atom(size, out _) ?? new Gap(0);
                _i++; var b = Line(size, "}"); if (C == '}') _i++; return b;
            }

            /// <summary>Строка до одного из концов: }, &amp;, \\, \right, \end, ].</summary>
            Box Line(double size, string stop)
            {
                var all = new List<Box>();
                if (++_deep > 40) { _i = _s.Length; _deep--; return new Gap(0); }
                bool open = true;   // «минус» в начале — знак числа, без воздуха
                while (true)
                {
                    Skip();
                    if (_i >= _s.Length || stop.Contains(C) || C == '&') break;
                    if (C == '}') { if (stop.Contains('}')) break; _i++; continue; }
                    if (_s.AsSpan(_i).StartsWith(@"\\") || _s.AsSpan(_i).StartsWith(@"\cr") || At(@"\right") || At(@"\end")) break;
                    int was = _i;
                    var b = Atom(size, out int air);
                    if (_i == was) _i++;
                    if (b == null) continue;
                    b = Scripts(b, size);
                    if (air == 1 && open) air = 0;
                    if (air > 0) { double g = size * (air == 1 ? 0.2 : 0.26); all.Add(new Gap(g)); all.Add(b); all.Add(new Gap(g)); } else all.Add(b);
                    open = air > 0;
                }
                _deep--;
                return all.Count == 1 ? all[0] : new Row(all);
            }
            bool At(string cmd) => _s.AsSpan(_i).StartsWith(cmd) && (_i + cmd.Length >= _s.Length || !char.IsAsciiLetter(_s[_i + cmd.Length]));

            Box _last; bool _limits;
            Box Scripts(Box b, double size)
            {
                bool lim = _limits && ReferenceEquals(_last, b); _limits = false;
                Box up = null, low = null; int primes = 0;
                while (true)
                {
                    Skip();
                    if (C == '^' && up == null) { _i++; up = Arg(Small(size)); }
                    else if (C == '_' && low == null) { _i++; low = Arg(Small(size)); }
                    else if (C == '\'') { _i++; primes++; }
                    else if (At(@"\limits")) { _i += 7; lim = true; }
                    else if (At(@"\nolimits")) { _i += 9; lim = false; }
                    else break;
                }
                if (primes > 0) { var p = Sym(new string('′', primes), Small(size) * 1.15); up = up == null ? p : new Row(new() { p, up }); }
                if (up == null && low == null) return b;
                var set = new Set();
                if (lim)
                {
                    double w = Math.Max(b.W, Math.Max(up?.W ?? 0, low?.W ?? 0));
                    set.Put(b, (w - b.W) / 2, 0);
                    if (up != null) set.Put(up, (w - up.W) / 2, -b.A - up.D - size * 0.14);
                    if (low != null) set.Put(low, (w - low.W) / 2, b.D + low.A + size * 0.14);
                    set.W = w + size * 0.08;
                    return set;
                }
                set.Put(b, 0, 0);
                double rise = Math.Max(size * 0.36, b.A - size * 0.28), drop = Math.Max(size * 0.17, b.D + size * 0.02);
                if (up != null && low != null) { double gap = rise - up.D + drop - low.A; if (gap < size * 0.12) { double add = (size * 0.12 - gap) / 2; rise += add; drop += add; } }
                if (up != null) set.Put(up, b.W + size * 0.05, -Math.Max(rise, up.D + size * 0.22));
                if (low != null) set.Put(low, b.W + size * 0.02, drop);
                set.W += size * 0.06;
                return set;
            }
            static double Small(double size) => Math.Max(7.5, size * 0.71);

            static string Italic(char c) => c is >= 'a' and <= 'z' ? c == 'h' ? "ℎ" : char.ConvertFromUtf32(0x1D44E + c - 'a') : c is >= 'A' and <= 'Z' ? char.ConvertFromUtf32(0x1D434 + c - 'A') : c.ToString();

            Box Atom(double size, out int air)
            {
                air = 0;
                Skip();
                if (_i >= _s.Length) return null;
                char c = C;
                if (c == '{') return Arg(size);
                if (c == '\\') { _i++; return Command(Name(), size, out air); }
                if (c is '^' or '_') return new Gap(0);
                if (c == '~') { _i++; return new Gap(size * 0.3); }
                if (char.IsAsciiDigit(c)) { int a = _i; while (char.IsAsciiDigit(C) || C is '.' or ',' && _i + 1 < _s.Length && char.IsAsciiDigit(_s[_i + 1])) _i++; return Sym(_s[a.._i], size); }
                if (c > 127 && char.IsLetter(c)) { int a = _i; while (_i < _s.Length && _s[_i] > 127 && char.IsLetter(_s[_i])) _i++; return Sym(_s[a.._i], size, Plain); }
                _i++;
                if (c == '%') return Sym("%", size);
                if (char.IsHighSurrogate(c) && _i < _s.Length) return Sym(c.ToString() + _s[_i++], size);
                if (c is '=' or '<' or '>' or '≤' or '≥' or '≠' or '≈' or '→' or '⇒' or '∈' or ':') air = 2;
                else if (c is '+' or '-' or '−' or '×' or '⋅' or '±' or '*') { air = 1; if (c == '-') c = '−'; if (c == '*') c = '∗'; }
                if (c is ',' or ';') return new Row(new() { Sym(c.ToString(), size), new Gap(size * 0.18) });
                return Sym(Italic(c), size);
            }

            Box Command(string n, double size, out int air)
            {
                air = 0;
                if (Signs.TryGetValue(n, out var g)) { air = g.Length == 1 && "×⋅÷±∓∗∘∙⊕⊖⊗⊙∩∪∖∧∨⊔⊓".Contains(g) ? 1 : 2; return Sym(g, size); }
                if (Greek.TryGetValue(n, out g)) return Sym(g.Length == 1 && g[0] is >= 'α' and <= 'ω' ? char.ConvertFromUtf32(0x1D6FC + g[0] - 'α') : g, size);
                if (Big.TryGetValue(n, out g))
                {
                    bool wave = n.Contains("int"); double k = _wide ? wave ? 1.9 : 1.5 : 1.15;
                    var b = new Sign(g, size * k, _ink); var set = new Set();
                    set.Put(b, 0, (b.A - b.D) / 2 - Axis(size)); set.W += size * 0.1;
                    _last = set; _limits = _wide && !wave; return set;
                }
                if (Words.Contains(n)) return new Row(new() { new Gap(size * 0.08), Sym(n, size, Plain), new Gap(size * 0.12) });
                if (Under.Contains(n)) { var w = Sym(n.StartsWith("arg") ? "arg " + n[3..] : n.StartsWith("lim") && n.Length > 3 ? "lim " + n[3..] : n, size, Plain); var row = new Row(new() { w, new Gap(size * 0.12) }); _last = row; _limits = _wide; return row; }
                if (Caps.TryGetValue(n, out g))
                {
                    var b = Arg(size); var set = new Set(); set.Put(b, 0, 0);
                    if (n is "bar") return Over(b, size, false);
                    var m = Sym(g, size * (g is "→" or "←" ? 0.62 : 0.95)); double x = (b.W - m.W) / 2 + size * 0.04;
                    set.Put(m, Math.Max(0, x), -Math.Max(b.A, size * 0.42) - m.D - size * 0.06); set.W = Math.Max(b.W, m.W); return set;
                }
                switch (n)
                {
                    case "frac" or "dfrac" or "tfrac" or "cfrac": return Frac(size, true);
                    case "binom" or "dbinom" or "tbinom": return Fence("(", Frac(size, false), ")", size);
                    case "sqrt":
                    {
                        Box root = null; Skip();
                        if (C == '[') { _i++; root = Line(Small(size) * 0.85, "]"); if (C == ']') _i++; }
                        var b = Arg(size); double pad = size * 0.14, h = b.A + pad, w = size * 0.62, left = root == null ? 0 : Math.Max(0, root.W - size * 0.28);
                        var set = new Set(); set.Put(b, left + w, 0);
                        if (root != null) set.Put(root, 0, -(b.A - b.D) / 2 - size * 0.22);
                        set.A = Math.Max(set.A, h + size * 0.08); set.W = left + w + b.W + size * 0.08;
                        var pen = Pen(size); double d = Math.Max(b.D, size * 0.1);
                        set.Lines.Add((dc, x, y) =>
                        {
                            var geo = new StreamGeometry();
                            using (var o = geo.Open()) { o.BeginFigure(new(x + left + w * 0.08, y - (h - d) / 2 + size * 0.1), false, false); o.LineTo(new(x + left + w * 0.24, y - (h - d) / 2 - size * 0.02), true, true); o.LineTo(new(x + left + w * 0.52, y + d), true, true); o.LineTo(new(x + left + w * 0.88, y - h), true, true); o.LineTo(new(x + left + w + b.W + size * 0.05, y - h), true, true); }
                            dc.DrawGeometry(null, pen, geo);
                        });
                        return set;
                    }
                    case "overline": return Over(Arg(size), size, false);
                    case "underline": return Over(Arg(size), size, true);
                    case "boxed" or "fbox":
                    {
                        var b = Arg(size); double p = size * 0.25; var set = new Set(); set.Put(b, p, 0); set.A += p; set.D += p; set.W += p; var pen = Pen(size);
                        set.Lines.Add((dc, x, y) => dc.DrawRoundedRectangle(null, pen, new Rect(x, y - set.A, set.W, set.A + set.D), 3, 3)); return set;
                    }
                    case "cancel" or "bcancel" or "not":
                    {
                        var b = Arg(size); var set = new Set(); set.Put(b, 0, 0); var pen = Pen(size); if (n == "not") air = 2;
                        set.Lines.Add((dc, x, y) => dc.DrawLine(pen, new(x + b.W * (n == "not" ? 0.25 : 0), y + b.D), new(x + b.W * (n == "not" ? 0.75 : 1), y - b.A))); return set;
                    }
                    case "overbrace" or "underbrace":
                    {
                        var b = Arg(size); bool top = n[0] == 'o'; Skip(); Box note = null;
                        if (C == (top ? '^' : '_')) { _i++; note = Arg(Small(size)); }
                        var set = new Set(); set.Put(b, 0, 0); double q = size * 0.22; var pen = Pen(size);
                        double y0 = top ? -b.A - q * 0.5 : b.D + q * 0.5, dir = top ? -1 : 1;
                        if (note != null) set.Put(note, Math.Max(0, (b.W - note.W) / 2), top ? y0 - q - note.D - 2 : y0 + q + note.A + 2); else { set.A = top ? b.A + q * 2 : set.A; set.D = top ? set.D : b.D + q * 2; }
                        set.Lines.Add((dc, x, y) => { double m = b.W / 2, r = Math.Min(q, b.W / 6); var geo = new StreamGeometry(); using (var o = geo.Open()) { o.BeginFigure(new(x, y + y0), false, false); o.QuadraticBezierTo(new(x, y + y0 + dir * r / 2), new(x + r, y + y0 + dir * r / 2), true, true); o.LineTo(new(x + m - r, y + y0 + dir * r / 2), true, true); o.QuadraticBezierTo(new(x + m, y + y0 + dir * r / 2), new(x + m, y + y0 + dir * r), true, true); o.QuadraticBezierTo(new(x + m, y + y0 + dir * r / 2), new(x + m + r, y + y0 + dir * r / 2), true, true); o.LineTo(new(x + b.W - r, y + y0 + dir * r / 2), true, true); o.QuadraticBezierTo(new(x + b.W, y + y0 + dir * r / 2), new(x + b.W, y + y0), true, true); } dc.DrawGeometry(null, pen, geo); });
                        return set;
                    }
                    case "overset" or "stackrel" or "underset":
                    {
                        var a = Arg(Small(size)); var b = Arg(size); var set = new Set(); double w = Math.Max(a.W, b.W); air = 2;
                        set.Put(b, (w - b.W) / 2, 0); set.Put(a, (w - a.W) / 2, n == "underset" ? b.D + a.A + size * 0.1 : -b.A - a.D - size * 0.1); return set;
                    }
                    case "xrightarrow" or "xleftarrow":
                    {
                        Skip(); if (C == '[') { while (_i < _s.Length && _s[_i++] != ']') { } }
                        var a = Arg(Small(size)); var set = new Set(); double w = a.W + size * 0.8, y1 = -Axis(size), dir = n[1] == 'r' ? 1 : -1; var pen = Pen(size); air = 2;
                        set.Put(a, size * 0.4, y1 - a.D - size * 0.14); set.W = w; set.A = Math.Max(set.A, size * 0.5);
                        set.Lines.Add((dc, x, y) => { double tip = dir > 0 ? x + w : x; dc.DrawLine(pen, new(x, y + y1), new(x + w, y + y1)); dc.DrawLine(pen, new(tip, y + y1), new(tip - dir * size * 0.2, y + y1 - size * 0.13)); dc.DrawLine(pen, new(tip, y + y1), new(tip - dir * size * 0.2, y + y1 + size * 0.13)); }); return set;
                    }
                    case "left":
                    {
                        var l = Delim(); var parts = new List<Box>(); var mids = new List<string>();
                        while (true)
                        {
                            int was = _i; parts.Add(Table(size, null, null));
                            if (At(@"\right")) { _i += 6; mids.Add(Delim()); break; }
                            if (_i >= _s.Length || _i == was || At(@"\end")) { mids.Add("."); break; }
                        }
                        return Fence(l, parts.Count == 1 ? parts[0] : new Row(parts), mids[^1], size);
                    }
                    case "big" or "bigl" or "bigr" or "Big" or "Bigl" or "Bigr" or "bigg" or "biggl" or "biggr" or "Bigg" or "Biggl" or "Biggr" or "middle":
                        return Side(Delim(), size, size * (n.StartsWith("bigg") ? 2.1 : n.StartsWith("Bigg") ? 2.7 : n[0] == 'B' ? 1.7 : 1.25));
                    case "begin": { var env = Raw().TrimEnd('*'); if (env == "array") Raw(); return Table(size, env, env); }
                    case "text" or "textrm" or "mathrm" or "operatorname" or "textnormal" or "mbox" or "mathsf" or "textsf" or "rm" or "textit": { var t = n == "rm" ? "" : Raw(); return t == "" ? null : Sym(n is "mathrm" or "operatorname" ? t.Replace("\\", "").Replace("~", " ") : t.Replace("\\$", "$").Replace("\\%", "%").Replace("\\_", "_"), size, Plain); }
                    case "mathbf" or "textbf" or "boldsymbol" or "bm" or "pmb": { var t = Raw(); return t.Contains('\\') ? new Parser(t, _ink, false).Line(size, "") : Sym(t, size, Bold); }
                    case "mathbb" or "Bbb": return Sym(string.Concat(Raw().Select(x => x switch { 'R' => "ℝ", 'N' => "ℕ", 'Z' => "ℤ", 'Q' => "ℚ", 'C' => "ℂ", 'P' => "ℙ", 'H' => "ℍ", >= 'A' and <= 'Z' => char.ConvertFromUtf32(0x1D538 + x - 'A'), _ => x.ToString() })), size);
                    case "mathcal" or "mathscr": return Sym(string.Concat(Raw().Select(x => x switch { 'B' => "ℬ", 'E' => "ℰ", 'F' => "ℱ", 'H' => "ℋ", 'I' => "ℐ", 'L' => "ℒ", 'M' => "ℳ", 'R' => "ℛ", >= 'A' and <= 'Z' => char.ConvertFromUtf32(0x1D49C + x - 'A'), _ => x.ToString() })), size);
                    case "mathfrak": return Sym(string.Concat(Raw().Select(x => x switch { 'C' => "ℭ", 'H' => "ℌ", 'I' => "ℑ", 'R' => "ℜ", 'Z' => "ℨ", >= 'A' and <= 'Z' => char.ConvertFromUtf32(0x1D504 + x - 'A'), >= 'a' and <= 'z' => char.ConvertFromUtf32(0x1D51E + x - 'a'), _ => x.ToString() })), size);
                    case "mathit" or "displaylines" or "ensuremath" or "substack": return Arg(size);
                    case "displaystyle": _wide = true; return null;
                    case "textstyle" or "scriptstyle" or "nonumber" or "notag" or "limits" or "nolimits" or "hline" or "centering" or "phantom": if (n == "textstyle") _wide = false; return null;
                    case "tag": return new Row(new() { new Gap(size * 1.5), Sym("(" + Raw() + ")", size, Plain) });
                    case "label": Raw(); return null;
                    case "color": Raw(); return null;
                    case "textcolor" or "colorbox": Raw(); return Arg(size);
                    case "pmod": { var b = Arg(size); return new Row(new() { new Gap(size * 0.5), Sym("(mod ", size, Plain), b, Sym(")", size) }); }
                    case "bmod": air = 1; return Sym("mod", size, Plain);
                    case ",": return new Gap(size * 0.17);
                    case ":" or ">": return new Gap(size * 0.22);
                    case ";" or " ": return new Gap(size * 0.28);
                    case "!": return new Gap(-size * 0.14);
                    case "quad": return new Gap(size);
                    case "qquad": return new Gap(size * 2);
                    case "hspace" or "hskip" or "vspace": Raw(); return new Gap(size * 0.5);
                    default: return Sym("\\" + n, size * 0.9, Plain);
                }
            }

            Pen Pen(double size) { var p = new Pen(_ink, Math.Max(1, size * 0.055)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

            Box Over(Box b, double size, bool below)
            {
                var set = new Set(); set.Put(b, 0, 0); var pen = Pen(size); double y1 = below ? b.D + size * 0.12 : -b.A - size * 0.12; if (below) set.D = y1 + 1; else set.A = -y1 + 1;
                set.Lines.Add((dc, x, y) => dc.DrawLine(pen, new(x + 1, y + y1), new(x + b.W, y + y1))); return set;
            }

            Box Frac(double size, bool line)
            {
                // дробь внутри дроби и в строке — мельче
                bool was = _wide; double inner = was ? size * 0.92 : Math.Max(8, size * 0.76); _wide = false;
                var a = Arg(inner); var b = Arg(inner); _wide = was;
                double w = Math.Max(a.W, b.W) + size * 0.3, axis = Axis(size), gap = size * 0.16;
                var set = new Set(); set.Put(a, (w - a.W) / 2, -axis - gap - a.D); set.Put(b, (w - b.W) / 2, -axis + gap + b.A); set.W = w + size * 0.08;
                var pen = Pen(size);
                if (line) set.Lines.Add((dc, x, y) => dc.DrawLine(pen, new(x + size * 0.06, y - axis), new(x + w - size * 0.02, y - axis)));
                return set;
            }

            string Delim()
            {
                Skip(); if (_i >= _s.Length) return ".";
                if (C != '\\') return _s[_i++].ToString();
                _i++; var n = Name(); return Greek.GetValueOrDefault(n) ?? Signs.GetValueOrDefault(n) ?? "|";
            }
            Box Side(string s, double size, double tall) => s == "." ? new Gap(size * 0.1) : tall < size * 0.95 ? Sym(s, size) : new Sign(s, size, _ink, null, tall, Axis(size));
            Box Fence(string l, Box body, string r, double size)
            {
                double axis = Axis(size), tall = 2 * Math.Max(body.A - axis, body.D + axis) + size * 0.08;
                return new Row(new() { Side(l, size, tall), body, Side(r, size, tall) });
            }

            /// <summary>Строки и столбцы: матрицы, системы, выравнивание. end — имя окружения, до \end которого читать.</summary>
            Box Table(double size, string end, string kind)
            {
                var rows = new List<List<Box>> { new() };
                while (true)
                {
                    int was = _i;
                    rows[^1].Add(Line(size, kind == "aligned" && end == null ? "" : ""));
                    if (C == '&') { _i++; continue; }
                    if (_s.AsSpan(_i).StartsWith(@"\\") || _s.AsSpan(_i).StartsWith(@"\cr")) { _i += _s[_i + 1] == '\\' ? 2 : 3; Skip(); if (C == '[') while (_i < _s.Length && _s[_i++] != ']') { } rows.Add(new()); continue; }
                    if (At(@"\end")) { _i += 4; Raw(); if (end != null) break; continue; }
                    if (At(@"\right")) { if (end == null && kind == null) break; _i += 6; continue; }
                    if (_i >= _s.Length || _i == was) break;
                }
                if (rows.Count > 1 && rows[^1].Count == 1 && rows[^1][0].W == 0) rows.RemoveAt(rows.Count - 1);
                if (rows.Count == 1 && rows[0].Count == 1 && end == null) return rows[0][0];
                bool pairs = kind is "aligned" or "align" or "split" or "alignat" or "eqnarray", cases = kind is "cases" or "dcases", mid = kind is "gathered" or "gather" or "equation" or "multline";
                int cols = rows.Max(r => r.Count);
                var w = Enumerable.Range(0, cols).Select(c => rows.Max(r => c < r.Count ? r[c].W : 0)).ToArray();
                double space = size * (pairs ? 0 : cases ? 1 : 0.85), lead = size * (pairs || cases || mid ? 0.42 : 0.3), y = 0;
                var set = new Set(); var tops = new List<double>(); double total = 0;
                foreach (var r in rows) { double a = Math.Max(size * 0.68, r.Max(b => b.A)), d = Math.Max(size * 0.2, r.Max(b => b.D)); tops.Add(total + a); total += a + d + lead; }
                total -= lead; double shift = total / 2 + Axis(size);
                for (int k = 0; k < rows.Count; k++)
                {
                    double x = 0;
                    for (int c = 0; c < rows[k].Count; c++)
                    {
                        var b = rows[k][c];
                        double at = pairs ? c % 2 == 0 ? w[c] - b.W : 0 : cases ? 0 : (w[c] - b.W) / 2;
                        set.Put(b, x + at, tops[k] - shift + y); x += w[c] + space + (pairs && c % 2 == 1 ? size : 0);
                    }
                }
                set.A = Math.Max(set.A, shift); set.D = Math.Max(set.D, total - shift);
                return kind switch
                {
                    "pmatrix" => Fence("(", set, ")", size), "bmatrix" => Fence("[", set, "]", size), "Bmatrix" => Fence("{", set, "}", size), "vmatrix" => Fence("|", set, "|", size), "Vmatrix" => Fence("‖", set, "‖", size),
                    "cases" or "dcases" => new Row(new() { Side("{", size, total + size * 0.2), new Gap(size * 0.15), set }), "rcases" => new Row(new() { set, Side("}", size, total + size * 0.2) }),
                    _ => set,
                };
            }
        }
    }
}
