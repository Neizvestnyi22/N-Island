using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public sealed partial class SlipstreamPill
    {
        /// <summary>
        /// Пометка поверх чужого окна: обводка, подчёркивание, стрелка, галочка, подпись. Каждая — своё маленькое окно, клики проходят насквозь.
        /// Линия рисуется за треть секунды, как от руки; подпись — такая же чёрная плашка, как сам островок.
        /// </summary>
        sealed class Sketch : Window
        {
            const int Most = 24;
            readonly bool _brief;

            readonly bool _lesson;

            public static void Show(SlipMark m)
            {
                bool brief = m.Kind == "tap";
                foreach (var old in Marks.OfType<Sketch>().Where(x => x._brief || m.Lesson && x._lesson).ToArray()) old.Close();
                if (m.Kind == "over" || m.Box.Width < 2 || m.Box.Height < 2) return;
                if (Marks.Count >= Most) Marks[0].Close();
                var w = new Sketch(m, brief);
                Marks.Add(w);
                w.Closed += (_, __) => Marks.Remove(w);
                ((Window)w).Show();
            }

            /// <summary>Подпись; у шага урока и у списка мест — с номером.</summary>
            static UIElement Label(string badge, string text)
            {
                var t = UI.Text(text, 13.5, false, Brushes.White).Own().Wrap();
                if (badge == "") return t;
                var n = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0), Child = UI.Text(badge, 11.5, true, Brushes.Black).Own().HA(HorizontalAlignment.Center).VA(VerticalAlignment.Center) };
                if (text == "") return n;
                t.MaxWidth = 286;
                return UI.Row(n.VA(VerticalAlignment.Top).M(-3, 1, 8, 0), t);
            }

            readonly SlipMark _m;
            readonly Canvas _g = new();
            System.Drawing.Rectangle _box;

            /// <summary>
            /// Держится за свой элемент: окно передвинули или прокрутили — пометка на новом месте; элемент скрылся — и она скрылась.
            /// </summary>
            void Follow()
            {
                var owner = _m.Owner;
                RECT at = default; bool tied = owner != default && GetWindowRect(owner, out at);
                GetWindowThreadProcessId(owner, out var pid);
                Task<System.Drawing.Rectangle> ask = null; (int, int, int, int) asked = default; int gone = 0; bool lost = false;
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                t.Tick += (_, __) =>
                {
                    if (tied)
                    {
                        if (!IsWindow(owner) || !GetWindowRect(owner, out var now)) { if (!_lesson) Close(); return; }
                        if (now.R - now.L != at.R - at.L && !IsIconic(owner) && _m.Live == null) { if (!_lesson) Close(); return; }
                        if (now.L != at.L || now.T != at.T) { _box.Offset(now.L - at.L, now.T - at.T); Shift(now.L - at.L, now.T - at.T); }
                        // место закрыто другим окном — рисовать поверх чужого нельзя
                        var over = GetAncestor(WindowFromPoint(new System.Drawing.Point(_box.X + _box.Width / 2, _box.Y + _box.Height / 2)), 2);
                        GetWindowThreadProcessId(over, out var who);
                        bool hide = IsIconic(owner) || over != IntPtr.Zero && over != owner && who != pid && who != Environment.ProcessId;
                        Opacity = hide || lost ? 0 : 1;
                        if (hide) { at = now; return; }
                        at = now;
                    }
                    if (_m.Live == null) return;
                    var frame = (at.L, at.T, at.R, at.B);
                    if (ask is { IsCompleted: true })
                    {
                        // пока спрашивали, окно могли сдвинуть — такой ответ уже неверен
                        if (ask.IsCompletedSuccessfully && asked == frame)
                        {
                            var r = ask.Result; lost = r.IsEmpty;
                            gone = lost ? gone + 1 : 0; if (gone > 120 && !_lesson) { Close(); return; }
                            if (!lost && r != _box) { bool same = r.Size == _box.Size; var (dx, dy) = (r.X - _box.X, r.Y - _box.Y); _box = r; if (same) Shift(dx, dy); else Draw(false); }
                        }
                        ask = null;
                    }
                    if (ask == null) { asked = frame; ask = Task.Run(_m.Live); }
                };
                t.Start();
                Closed += (_, __) => t.Stop();
            }

            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
            [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint how);

            void Shift(int dx, int dy) { var me = Where(this); SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), me.X + dx, me.Y + dy, 0, 0, 0x11); }

            /// <summary>Что нарисовано, в точках экрана: для самопроверки.</summary>
            internal readonly List<(string What, Rect At)> Drawn = new();

            Sketch(SlipMark mark, bool brief)
            {
                _m = mark; _box = mark.Box; _brief = brief; _lesson = mark.Lesson;
                WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; IsHitTestVisible = false; ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.Manual; Left = -9000; Top = -9000; Width = 10; Height = 10;
                Looks.Dress(this);
                Content = _g;
                SourceInitialized += (_, __) => { Ghost(this, true); Draw(true); };
                var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(brief ? 0.8 : _lesson ? 600 : mark.Kind == "spot" ? 12 : 45) };
                life.Tick += (_, __) => { life.Stop(); var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)); a.Completed += (_, __) => Close(); _g.BeginAnimation(OpacityProperty, a); };
                Loaded += (_, __) => { _g.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))); life.Start(); };
                Closed += (_, __) => life.Stop();
                if (!brief && (mark.Owner != default || mark.Live != null)) Follow();
            }

            /// <summary>
            /// Всё считается в точках экрана от настоящих границ элемента и только потом переводится в масштаб монитора: ни «примерно», ни «от руки».
            /// </summary>
            void Draw(bool anew)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var kind = _m.Kind == "step" ? "box" : _m.Kind; var text = _m.Text ?? ""; var to = _m.To; var style = _m.Style ?? "clean";
                var scr = System.Windows.Forms.Screen.FromRectangle(_box).Bounds;
                // сначала на нужный монитор: у него может быть свой масштаб
                SetWindowPos(hwnd, new IntPtr(-1), scr.X, scr.Y, 10, 10, 0x10);
                double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
                _g.Children.Clear(); Drawn.Clear();
                var ink = UI.Hex(_m.Color switch { "red" => "#FF453A", "green" => "#30D158", "yellow" => "#FFD60A", "blue" => "#64B5FF", "white" => "#FFFFFF", _ => style == "marker" ? "#FFD60A" : "#FFFFFF" });
                var r = new Rect(_box.X, _box.Y, _box.Width, _box.Height); var screen = new Rect(scr.X, scr.Y, scr.Width, scr.Height);
                double o = Math.Round((_brief ? 2 : 4) * k);
                Rect Around(Rect x) { x.Inflate(o, o); x.Intersect(Rect.Inflate(screen, -Math.Ceiling(1.5 * k), -Math.Ceiling(1.5 * k))); return x; }
                var rim = Around(r); var shapes = new List<(Geometry Geo, double Thick, bool Fill)>(); var solid = new List<Rect> { rim };

                void Box(Rect x, double round, double thick = 2.5) { Drawn.Add(("рамка", x)); shapes.Add((new RectangleGeometry(x, round, round), thick, false)); }
                void Seg(Point a, Point b, double thick = 3) { Drawn.Add(("линия", new Rect(a, b))); shapes.Add((new LineGeometry(a, b), thick, false)); }
                void Tip(Point at, Vector dir)
                {
                    dir.Normalize(); var n = new Vector(-dir.Y, dir.X); double s = 10 * k;
                    var f = new PathFigure(at - dir * s + n * s * 0.7, new PathSegment[] { new LineSegment(at, true), new LineSegment(at - dir * s - n * s * 0.7, true) }, false);
                    Drawn.Add(("остриё", new Rect(at, at))); shapes.Add((new PathGeometry(new[] { f }), 3, false));
                }

                Border tag = null; Size ts = default;
                if (!_brief && (text.Trim() != "" || _m.Badge != ""))
                {
                    tag = new Border { Background = Brushes.Black, BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(12, 6, 12, 7), MaxWidth = 340, Child = Label(_m.Badge ?? "", text) };
                    tag.Measure(new Size(340, 600)); ts = new Size(Math.Ceiling(tag.DesiredSize.Width * k), Math.Ceiling(tag.DesiredSize.Height * k));
                }
                Rect? label = null; double air = Math.Round(7 * k);
                switch (kind)
                {
                    case "circle": Box(rim, Math.Min(rim.Width, rim.Height) / 2); break;
                    case "underline": { double y = Math.Min(r.Bottom + 2 * k, screen.Bottom - 2 * k); Seg(new(r.Left, y), new(r.Right, y)); break; }
                    case "check":
                        {
                            // рядом, а не поверх: само место должно остаться видно
                            double s = Math.Clamp(r.Height * 0.5, 9 * k, 22 * k), x = rim.Right + air + s * 2.2 < screen.Right ? rim.Right + air : rim.Left - air - s * 2, y = r.Top + r.Height / 2;
                            var f = new PathFigure(new(x, y), new PathSegment[] { new LineSegment(new(x + s * 0.7, y + s * 0.65), true), new LineSegment(new(x + s * 1.9, y - s * 0.75), true) }, false);
                            var geo = new PathGeometry(new[] { f }); Drawn.Add(("галочка", geo.Bounds)); shapes.Add((geo, 4, false)); solid.Add(geo.Bounds); break;
                        }
                    case "cross": Seg(r.TopLeft, r.BottomRight); Seg(r.TopRight, r.BottomLeft); break;
                    case "text": break;
                    case "path":
                        {
                            var b = new Rect(to.X, to.Y, to.Width, to.Height); var end = Around(b); solid.Add(end);
                            Box(rim, 8 * k, 1.8); Box(end, 8 * k, 1.8);
                            Point ca = new(rim.X + rim.Width / 2, rim.Y + rim.Height / 2), cb = new(end.X + end.Width / 2, end.Y + end.Height / 2);
                            Vector d = cb - ca; if (d.Length < 1) break;
                            // от края первого места до края второго, не заходя внутрь
                            Point Edge(Rect x, Point c, Vector v) { double q = Math.Min(Math.Abs(v.X) < 1e-6 ? 1e9 : x.Width / 2 / Math.Abs(v.X), Math.Abs(v.Y) < 1e-6 ? 1e9 : x.Height / 2 / Math.Abs(v.Y)); return c + v * q; }
                            var n = d; n.Normalize(); Point p = Edge(rim, ca, d) + n * 2 * k, e = Edge(end, cb, -d) - n * 4 * k;
                            if ((e - p) * n > 6 * k) { Seg(p, e); Tip(e, n); }
                            if (tag != null) { var m = p + (e - p) / 2; label = Fit(new Rect(m.X + 10 * k, m.Y + 8 * k, ts.Width, ts.Height)); }
                            break;
                        }
                    case "spot": break;
                    case "arrow":
                        {
                            double len = 44 * k, cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
                            // сторона, где хватает места и стрелке, и подписи
                            var sides = new (Vector Dir, double Room, double Need)[] { (new(-1, 0), screen.Right - rim.Right, len + ts.Width + air * 2), (new(1, 0), rim.Left - screen.Left, len + ts.Width + air * 2), (new(0, -1), screen.Bottom - rim.Bottom, len + ts.Height + air * 2), (new(0, 1), rim.Top - screen.Top, len + ts.Height + air * 2) };
                            var s = sides.FirstOrDefault(x => x.Room >= x.Need); if (s.Dir == default) s = sides.OrderByDescending(x => x.Room / x.Need).First();
                            Point e = s.Dir.X != 0 ? new(s.Dir.X < 0 ? rim.Right : rim.Left, cy) : new(cx, s.Dir.Y < 0 ? rim.Bottom : rim.Top), b = e - s.Dir * len;
                            Seg(b, e); Tip(e, s.Dir);
                            if (tag != null) label = Fit(s.Dir.X < 0 ? new Rect(b.X + air, cy - ts.Height / 2, ts.Width, ts.Height) : s.Dir.X > 0 ? new Rect(b.X - air - ts.Width, cy - ts.Height / 2, ts.Width, ts.Height) : s.Dir.Y < 0 ? new Rect(cx - ts.Width / 2, b.Y + air, ts.Width, ts.Height) : new Rect(cx - ts.Width / 2, b.Y - air - ts.Height, ts.Width, ts.Height));
                            break;
                        }
                    default: Box(rim, Math.Min(9 * k, Math.Min(rim.Width, rim.Height) / 2)); break;
                }
                Rect Fit(Rect x) { x.X = Math.Clamp(x.X, screen.Left + 4, Math.Max(screen.Left + 4, screen.Right - x.Width - 4)); x.Y = Math.Clamp(x.Y, screen.Top + 4, Math.Max(screen.Top + 4, screen.Bottom - x.Height - 4)); return x; }
                if (tag != null && label == null)
                {
                    // подпись снизу, сверху, справа или слева — где помещается и не закрывает само место
                    var tries = kind == "text" ? new[] { new Rect(r.X, r.Y, ts.Width, ts.Height) } : new[] { new Rect(rim.X, rim.Bottom + air, ts.Width, ts.Height), new Rect(rim.X, rim.Top - air - ts.Height, ts.Width, ts.Height), new Rect(solid.Max(x => x.Right) + air, r.Y + (r.Height - ts.Height) / 2, ts.Width, ts.Height), new Rect(solid.Min(x => x.Left) - air - ts.Width, r.Y + (r.Height - ts.Height) / 2, ts.Width, ts.Height) };
                    label = tries.Select(Fit).Cast<Rect?>().FirstOrDefault(x => kind == "text" || !solid.Any(y => y.IntersectsWith(x.Value))) ?? Fit(tries[0]);
                }

                var all = kind == "spot" ? screen : rim; foreach (var d in shapes) all.Union(Rect.Inflate(d.Geo.Bounds, 5 * k, 5 * k)); if (label is { } lb) { all.Union(Rect.Inflate(lb, 2, 2)); Drawn.Add(("подпись", lb)); }
                all = new Rect(new Point(Math.Floor(all.Left), Math.Floor(all.Top)), new Point(Math.Ceiling(all.Right), Math.Ceiling(all.Bottom)));
                var map = new MatrixTransform(1 / k, 0, 0, 1 / k, -all.X / k, -all.Y / k);
                if (kind == "spot")
                {
                    // весь экран темнее, само место — светлым
                    var hole = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(rim, 9 * k, 9 * k), map); Drawn.Add(("рамка", rim));
                    _g.Children.Add(new Path { Data = hole, Fill = UI.Hex("#99000000") });
                }
                if (style == "marker" && kind is "box" or "circle" or "underline" && !_brief)
                    // маркер закрашивает ровно само место
                    _g.Children.Add(new Path { Data = new RectangleGeometry(kind == "underline" ? new Rect(r.X, r.Top + r.Height * 0.55, r.Width, r.Height * 0.45) : r, 2 * k, 2 * k, map), Fill = ink, Opacity = 0.36 });
                else
                    foreach (var (geo, thick, _) in shapes)
                    {
                        var data = geo.Clone(); data.Transform = map; double t = style == "pencil" ? thick * 0.6 : style == "chalk" ? thick * 1.5 : style == "marker" ? thick * 2.2 : thick;
                        foreach (var (brush, w) in new[] { ((Brush)UI.Hex("#8C000000"), t + 2.5), (ink, t) })   // тёмная кромка: линия видна и на белом
                        {
                            var p = new Path { Data = data, Stroke = brush, StrokeThickness = w, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeDashCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                            _g.Children.Add(p);
                            if (style == "chalk") { p.StrokeDashArray = new DoubleCollection { 1.6, 1.3, 0.5, 1.2, 2.4, 1.25, 0.9, 1.35 }; p.Opacity = 0.92; continue; }
                            if (!anew) continue;
                            double len = 0; foreach (var f in data.GetFlattenedPathGeometry().Figures) { var q = f.StartPoint; foreach (var seg in f.Segments) foreach (var z in seg is PolyLineSegment pl ? pl.Points : new PointCollection { ((LineSegment)seg).Point }) { len += (z - q).Length; q = z; } if (f.IsClosed) len += (f.StartPoint - q).Length; }
                            double dash = len / w + 1; p.StrokeDashArray = new DoubleCollection { dash, dash };
                            var run = new DoubleAnimation(dash, 0, TimeSpan.FromMilliseconds(_brief ? 120 : 320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                            run.Completed += (_, __) => p.StrokeDashArray = null;
                            p.BeginAnimation(Shape.StrokeDashOffsetProperty, run);
                        }
                    }
                if (label is { } l && tag != null) { Canvas.SetLeft(tag, (l.X - all.X) / k); Canvas.SetTop(tag, (l.Y - all.Y) / k); _g.Children.Add(tag); }
                SetWindowPos(hwnd, new IntPtr(-1), (int)all.X, (int)all.Y, (int)all.Width, (int)all.Height, 0x10);
                _k = k;
            }
            double _k;

            /// <summary>Где на экране на самом деле лежит нарисованное: по окну и его содержимому, а не по расчёту.</summary>
            internal static List<(string Kind, Rect Real, List<(string, Rect)> Plan, bool Seen)> Test() => Marks.OfType<Sketch>().Select(w =>
            {
                var at = Where(w); var all = Rect.Empty;
                foreach (var p in w._g.Children.OfType<Path>().Where(p => p.Stroke != null || p.Opacity < 1)) { var b = p.Data.Bounds; all.Union(new Rect(at.X + b.X * w._k, at.Y + b.Y * w._k, b.Width * w._k, b.Height * w._k)); }
                return (w._m.Kind, all, w.Drawn.ToList(), w.Opacity > 0.5);
            }).ToList();
        }

        internal static List<(string Kind, Rect Real, List<(string, Rect)> Plan, bool Seen)> TestMarks() => Sketch.Test();

        /// <summary>Номера на всём, что нажимается: одно окно на все, клики проходят насквозь.</summary>
        sealed class Plates : Window
        {
            readonly IReadOnlyList<(int N, System.Drawing.Rectangle Box)> _all;
            readonly System.Drawing.Rectangle _scr;

            public static void Show(IReadOnlyList<(int N, System.Drawing.Rectangle Box)> all)
            {
                foreach (var old in Marks.OfType<Plates>().ToArray()) old.Close();
                if (all.Count == 0) return;
                var w = new Plates(all);
                Marks.Add(w);
                w.Closed += (_, __) => Marks.Remove(w);
                ((Window)w).Show();
            }

            Plates(IReadOnlyList<(int N, System.Drawing.Rectangle Box)> all)
            {
                _all = all;
                _scr = System.Windows.Forms.Screen.FromRectangle(all[all.Count / 2].Box).Bounds;
                WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; IsHitTestVisible = false; ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.Manual; Left = -9000; Top = -9000; Width = 10; Height = 10;
                Looks.Dress(this);
                var c = new Canvas(); Content = c;
                SourceInitialized += (_, __) =>
                {
                    Ghost(this, true);
                    double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
                    var used = new List<Rect>();
                    foreach (var (n, b) in _all)
                    {
                        if (!_scr.IntersectsWith(b)) continue;
                        double wide = n > 9 ? 24 : 18, x = Math.Max(0, (b.X - _scr.X) / k - 4), y = Math.Max(0, (b.Y - _scr.Y) / k - 6);
                        var at = new Rect(x, y, wide, 17);
                        // соседние кнопки стоят вплотную — сдвигаем номер, чтобы оба читались
                        for (int i = 0; i < 4 && used.Any(u => u.IntersectsWith(at)); i++) at.Offset(wide + 2, 0);
                        used.Add(at);
                        var tag = new Border { Width = wide, Height = 17, CornerRadius = new CornerRadius(8.5), Background = Brushes.Black, BorderBrush = UI.Hex("#73FFFFFF"), BorderThickness = new Thickness(1), Child = UI.Text(n.ToString(), 10.5, true, Brushes.White).Own().HA(HorizontalAlignment.Center).VA(VerticalAlignment.Center) };
                        Canvas.SetLeft(tag, at.X); Canvas.SetTop(tag, at.Y); c.Children.Add(tag);
                    }
                    SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), _scr.X, _scr.Y, _scr.Width, _scr.Height, 0x10);
                };
                var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                life.Tick += (_, __) => Close();
                life.Start();
                Closed += (_, __) => life.Stop();
            }
        }
    }
}
