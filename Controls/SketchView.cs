using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>
    /// Рисунок модели на «бумаге»: ровно как задумано или одним из ручных стилей.
    /// Положение и размеры фигур во всех стилях одни и те же — меняются только линия, краска и бумага.
    /// </summary>
    public sealed class SketchView : FrameworkElement
    {
        public static readonly (string Key, string Name)[] Styles = { ("clean", "Ровный"), ("pencil", "Карандаш"), ("ink", "Тушь"), ("chalk", "Мел"), ("plan", "Чертёж"), ("water", "Акварель") };

        /// <summary>Один шаг рисования: чем закрыть то, что позади, чем закрасить и какими линиями обвести.</summary>
        sealed class Step { public Geometry Area; public Brush Under, Paint; public List<Point[]> Lines = new(); public Pen Pen; public Geometry Exact; public List<(Geometry G, Pen P)> Extra = new(); public FormattedText Text; public Point At; public Matrix Turn = Matrix.Identity; public double Alpha = 1, Long; }

        readonly SvgPic _pic; readonly double _w, _h, _k; readonly List<Step> _steps = new(); readonly double _long;
        readonly string _style; Drawing _whole; DispatcherTimer _tick; double _shown = -1; DateTime _from;
        readonly Color _paper;

        public SketchView(SvgPic pic, string style, double wide = 560, double tall = 460)
        {
            _pic = pic; _style = Styles.Any(s => s.Key == style) ? style : "clean";
            _k = Math.Min(Math.Min(wide / pic.Box.Width, tall / pic.Box.Height), Math.Max(1, 260 / Math.Max(pic.Box.Width, pic.Box.Height)) * 1.6);
            _w = Math.Max(24, pic.Box.Width * _k); _h = Math.Max(24, pic.Box.Height * _k);
            _paper = _style switch { "chalk" => Color.FromRgb(0x27, 0x30, 0x2C), "plan" => Color.FromRgb(0x1D, 0x3A, 0x5F), "pencil" or "water" => Color.FromRgb(0xFA, 0xF8, 0xF3), _ => Colors.White };
            uint seed = 1; foreach (var s in pic.Shapes) { if (Make(s, seed++ * 2654435761u) is { } st) { _steps.Add(st); _long += st.Long; } }
            ClipToBounds = true; HorizontalAlignment = HorizontalAlignment.Left;
            Unloaded += (_, __) => Stop();
        }

        static SolidColorBrush B(Color c, double a = 1) { c.A = (byte)(c.A * a); var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Pen P(Color c, double w, double a = 1) { var p = new Pen(B(c, a), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }
        static double Light(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        static Color Mix(Color a, Color b, double k) => Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        /// <summary>Главный цвет краски; у перехода — средний.</summary>
        static Color Of(Brush b) => b switch { SolidColorBrush s => s.Color, GradientBrush { GradientStops.Count: > 0 } g => Color.FromArgb((byte)g.GradientStops.Average(x => x.Color.A), (byte)g.GradientStops.Average(x => x.Color.R), (byte)g.GradientStops.Average(x => x.Color.G), (byte)g.GradientStops.Average(x => x.Color.B)), _ => Colors.Black };

        Step Make(SvgPic.Shape s, uint seed)
        {
            var place = s.Turn; place.Translate(-_pic.Box.X, -_pic.Box.Y); place.Scale(_k, _k);
            double grow = Math.Sqrt(Math.Abs(place.Determinant)); if (!(grow > 0) || double.IsInfinity(grow)) return null;
            bool hand = _style != "clean";
            if (s.Text != null)
            {
                var ink = Ink(Of(s.Fill), true);
                var face = new Typeface(new FontFamily(_style switch { "clean" => "Segoe UI", "plan" => "Bahnschrift, Segoe UI", _ => "Segoe Print, Segoe UI" }), FontStyles.Normal, s.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
                // рукописный шрифт шире обычного: без поправки подпись вылезет из своей рамки
                double size = s.Size * (_style is "clean" or "plan" ? 1 : 0.84);
                var t = new FormattedText(s.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, hand ? B(ink) : s.Fill, 1);
                double x = s.At.X - (s.Anchor == "middle" ? t.Width / 2 : s.Anchor == "end" ? t.Width : 0);
                return new Step { Text = t, At = new Point(x, s.At.Y - t.Baseline), Turn = place, Alpha = s.Alpha, Long = 40 };
            }
            var area = s.Area.Clone(); var all = s.Area.Transform.Value; all.Append(place); area.Transform = new MatrixTransform(all); area.Freeze();
            var box = area.Bounds; if (box.IsEmpty || !box.IntersectsWith(new Rect(0, 0, _w, _h))) return null;
            var step = new Step { Area = area, Alpha = s.Alpha };
            if (!hand)
            {
                step.Paint = s.Fill;
                if (s.Stroke != null && s.Width > 0) { var pen = new Pen(s.Stroke, Math.Max(0.6, s.Width * grow)) { StartLineCap = s.Cap, EndLineCap = s.Cap, DashCap = s.Cap, LineJoin = s.Join }; if (s.Dash != null) pen.DashStyle = new DashStyle(s.Dash.Select(d => d / Math.Max(0.01, s.Width)), 0); pen.Freeze(); step.Pen = pen; step.Exact = area; }
                foreach (var (p, _) in Outline(area)) step.Lines.Add(p); step.Long = Length(step.Lines); return step;
            }
            // сплошной фон рисунка в ручных стилях заменяет бумага
            if (s.Stroke == null && box.Width >= _w * 0.96 && box.Height >= _h * 0.96) return null;
            double rough = _style switch { "plan" => 0.35, "ink" => 1.0, "water" => 1.6, _ => 1.3 };
            var outline = Outline(area); var rings = new List<float>();
            foreach (var (p, closed) in outline)
            {
                var flat = new float[p.Length * 2]; for (int i = 0; i < p.Length; i++) { flat[i * 2] = (float)p[i].X; flat[i * 2 + 1] = (float)p[i].Y; }
                var live = Rust.Hand(flat, closed, (float)rough, seed); var to = new Point[live.Length / 2]; for (int i = 0; i < to.Length; i++) to[i] = new Point(live[i * 2], live[i * 2 + 1]);
                step.Lines.Add(to);
                if (rings.Count > 0) { rings.Add(float.NaN); rings.Add(float.NaN); } rings.AddRange(flat);
            }
            var form = Shape(step.Lines, true); step.Area = form;
            double heavy = s.Stroke == null ? 1 : Math.Clamp(s.Width * grow, 0.8, 14);
            var line = s.Stroke != null ? Of(s.Stroke) : s.Fill != null ? Mix(Of(s.Fill), Colors.Black, 0.35) : Colors.Black;
            if (s.Fill != null)
            {
                var c = Of(s.Fill); if (c.A > 200) step.Under = B(_paper);   // непрозрачная фигура закрывает то, что за ней
                var ink = Ink(c, false); double dark = 1 - Light(c), a = c.A / 255.0; bool pale = _style == "chalk" ? dark > 0.93 : dark < 0.05;
                if (_style == "water")
                {
                    step.Paint = B(c, a < 0.99 ? 0.5 : 0.62);
                    if (!pale) step.Extra.Add((form, P(Mix(c, Colors.Black, 0.15), 2.2, 0.35 * a)));   // краска собирается у края
                }
                else if (_style != "plan" && !pale)
                {
                    float gap = (float)(_style == "ink" ? 3.2 + (1 - dark) * 8 : 3.4); float ang = -0.75f + (seed >> 8) % 100 / 260f;
                    var flat = rings.ToArray(); var one = Lines(Rust.Hatch(flat, gap, ang), (float)rough * 0.7f, seed);
                    if (one == null) step.Paint = B(ink, 0.4 * a);
                    else
                    {
                        if (_style != "ink") step.Paint = B(ink, (_style == "chalk" ? 0.10 : 0.16) * a);
                        var pen = P(ink, _style == "ink" ? 0.8 : _style == "chalk" ? 1.7 : 1.25, (_style == "ink" ? 0.85 : 0.5) * a); step.Extra.Add((one, pen));
                        if (_style == "ink" ? dark > 0.72 : dark > 0.6 && _style == "pencil") if (Lines(Rust.Hatch(flat, gap * 1.25f, ang + 1.35f), (float)rough * 0.7f, seed ^ 9) is { } two) step.Extra.Add((two, pen));
                    }
                }
            }
            if (s.Stroke != null || _style != "water")
            {
                double w = _style switch { "plan" => Math.Clamp(heavy, 1, 2), "ink" => Math.Clamp(heavy, 1.1, 6), "chalk" => Math.Max(1.8, heavy), _ => Math.Max(1.15, heavy) };
                step.Pen = P(Ink(line, true), w, (_style == "pencil" ? 0.82 : _style == "chalk" ? 0.88 : 1) * (s.Stroke != null ? Of(s.Stroke).A / 255.0 : 1));
                if (s.Dash != null) { var d = step.Pen.Clone(); d.DashStyle = new DashStyle(s.Dash.Select(v => v * grow / w), 0); d.Freeze(); step.Pen = d; }
                step.Exact = Shape(step.Lines, false);
                // вторая, едва заметная линия — как от карандаша, которым провели ещё раз
                if (_style == "pencil" && step.Lines.Count < 40) { var again = outline.Select(o => { var f = o.P.SelectMany(q => new[] { (float)q.X, (float)q.Y }).ToArray(); var r = Rust.Hand(f, o.Closed, 1.9f, seed ^ 4242); return Enumerable.Range(0, r.Length / 2).Select(i => new Point(r[i * 2], r[i * 2 + 1])).ToArray(); }).ToList(); step.Extra.Add((Shape(again, false), P(Ink(line, true), Math.Max(0.7, w * 0.6), 0.3))); }
            }
            step.Long = Length(step.Lines); return step;
        }

        /// <summary>Цвет в материале стиля: грифель сереет, мел светлеет, на чертеже всё белое.</summary>
        Color Ink(Color c, bool line) => _style switch
        {
            "pencil" => Mix(c, Color.FromRgb(0x3A, 0x3A, 0x3E), line ? 0.6 : 0.3), "ink" => Color.FromRgb(0x18, 0x18, 0x1C), "plan" => Color.FromRgb(0xE6, 0xEF, 0xF8),
            "chalk" => Mix(c, Color.FromRgb(0xF2, 0xF0, 0xE8), Light(c) < 0.35 ? 0.85 : 0.45), "water" => Mix(c, Color.FromRgb(0x30, 0x34, 0x40), 0.25), _ => c
        };

        static List<(Point[] P, bool Closed)> Outline(Geometry g)
        {
            var res = new List<(Point[], bool)>(); int left = 40_000;
            foreach (var f in g.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute).Figures)
            {
                var p = new List<Point> { f.StartPoint };
                foreach (var s in f.Segments) if (s is PolyLineSegment pl) p.AddRange(pl.Points); else if (s is LineSegment l) p.Add(l.Point);
                if ((left -= p.Count) < 0) break;
                if (p.Count > 1) res.Add((p.ToArray(), f.IsClosed));
            }
            return res;
        }
        static Geometry Shape(List<Point[]> lines, bool fill)
        {
            var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var c = g.Open()) foreach (var p in lines) if (p.Length > 1) { c.BeginFigure(p[0], fill, fill); c.PolyLineTo(p.Skip(1).ToList(), !fill, true); }
            g.Freeze(); return g;
        }
        static Geometry Lines(float[] p, float rough, uint seed)
        {
            if (p.Length < 4) return null; var g = new StreamGeometry();
            using (var c = g.Open()) for (int i = 0; i + 3 < p.Length; i += 4)
                {
                    // концы штрихов чуть гуляют, а не обрезаны по линейке
                    float d = ((seed ^ (uint)(i * 7919)) % 100 / 50f - 1) * rough; c.BeginFigure(new Point(p[i] + d, p[i + 1] + d * 0.6), false, false); c.LineTo(new Point(p[i + 2] - d * 0.8, p[i + 3] + d * 0.5), true, false);
                }
            g.Freeze(); return g;
        }
        static double Length(List<Point[]> lines) { double n = 0; foreach (var p in lines) for (int i = 1; i < p.Length; i++) n += (p[i] - p[i - 1]).Length; return Math.Clamp(n, 20, 1500); }

        // ------------------------------------------------------------------
        void Paint(DrawingContext d, Step s, double part)
        {
            if (s.Alpha < 1) d.PushOpacity(s.Alpha);
            if (s.Text != null) { if (part > 0.3) { d.PushTransform(new MatrixTransform(s.Turn)); d.DrawText(s.Text, s.At); d.Pop(); } }
            else if (part >= 1) { if (s.Under != null) d.DrawGeometry(s.Under, null, s.Area); if (s.Paint != null) d.DrawGeometry(s.Paint, null, s.Area); foreach (var (g, p) in s.Extra) d.DrawGeometry(null, p, g); if (s.Pen != null) d.DrawGeometry(null, s.Pen, s.Exact); }
            else
            {
                double left = s.Long * part; var pen = s.Pen ?? P(Of(s.Paint), 1.2, 0.6);
                foreach (var p in s.Lines) for (int i = 1; i < p.Length && left > 0; i++) { left -= (p[i] - p[i - 1]).Length; d.DrawLine(pen, p[i - 1], p[i]); }
            }
            if (s.Alpha < 1) d.Pop();
        }

        void Sheet(DrawingContext d)
        {
            d.DrawRectangle(B(_paper), null, new Rect(0, 0, _w, _h)); if (_style != "plan") return;
            var thin = P(Colors.White, 0.5, 0.10); var bold = P(Colors.White, 0.6, 0.18); int n = 0;
            for (double x = 0; x < _w; x += 14, n++) d.DrawLine(n % 5 == 0 ? bold : thin, new Point(x, 0), new Point(x, _h)); n = 0;
            for (double y = 0; y < _h; y += 14, n++) d.DrawLine(n % 5 == 0 ? bold : thin, new Point(0, y), new Point(_w, y));
        }

        Drawing Whole()
        {
            if (_whole != null) return _whole; var g = new DrawingGroup();
            using (var d = g.Open()) { d.PushClip(new RectangleGeometry(new Rect(0, 0, _w, _h))); Sheet(d); foreach (var s in _steps) Paint(d, s, 1); d.Pop(); }
            g.Freeze(); return _whole = g;
        }

        /// <summary>Показать, как рисунок появляется: линия за линией.</summary>
        public void Replay()
        {
            Stop(); if (_steps.Count == 0) return;
            double time = Math.Clamp(_long / 1400, 1.2, 6); _from = DateTime.UtcNow; _shown = 0;
            _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _tick.Tick += (_, __) => { double t = (DateTime.UtcNow - _from).TotalSeconds / time; if (t >= 1) Stop(); else _shown = _long * t; InvalidateVisual(); };
            _tick.Start(); InvalidateVisual();
        }
        void Stop() { _tick?.Stop(); _tick = null; _shown = -1; }

        protected override Size MeasureOverride(Size a) { double k = double.IsInfinity(a.Width) ? 1 : Math.Min(1, a.Width / _w); return new Size(_w * k, _h * k); }
        protected override Size ArrangeOverride(Size a) => a;
        protected override void OnRender(DrawingContext d)
        {
            double k = RenderSize.Width / _w; if (!(k > 0)) return;
            d.PushClip(new RectangleGeometry(new Rect(RenderSize), 8, 8)); d.PushTransform(new ScaleTransform(k, k));
            if (_shown < 0) d.DrawDrawing(Whole());
            else { Sheet(d); double left = _shown; foreach (var s in _steps) { if (left <= 0) break; Paint(d, s, Math.Min(1, left / s.Long)); left -= s.Long; } }
            d.Pop(); d.Pop();
        }

        /// <summary>Картинка png: по длинной стороне около 1600 точек, чтобы не была мыльной в документе.</summary>
        public byte[] Png()
        {
            double k = Math.Clamp(1600 / Math.Max(_w, _h), 1, 6); var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.PushTransform(new ScaleTransform(k, k)); d.DrawDrawing(Whole()); }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(_w * k), (int)Math.Ceiling(_h * k), 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp)); using var m = new System.IO.MemoryStream(); png.Save(m); return m.ToArray();
        }
    }
}
