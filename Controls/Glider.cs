using System;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland.Controls
{
    /// <summary>
    /// Полоса со стеклянной «каплей» на выбранном варианте. Сама капля — LiquidDrop; здесь — где ей стоять, что преломлять
    /// и простая таблетка на случай, когда анимации спокойные, линза выключена или нет ядра на Rust.
    /// Один элемент для переключателей, списка разделов настроек и полосы страниц острова.
    /// </summary>
    public sealed class Glider : Grid
    {
        /// <summary>Запас вокруг полосы: поднятая капля выходит за её края.</summary>
        public const double Room = 8;

        /// <summary>Снимки в файл: слой из другого потока на них не попадает, поэтому рисуем таблетку.</summary>
        internal static bool Flat;

        static readonly DependencyProperty PhaseProperty =
            DependencyProperty.Register("Phase", typeof(double), typeof(Glider), new PropertyMetadata(1.0, (d, _) => ((Glider)d).Slide()));

        readonly Pill _pill;
        readonly FrameworkElement _content;
        readonly double _radius, _fill;
        FrameworkElement _on;
        ScrollViewer _scroller;
        LiquidDrop _drop;
        Rust.Drop? _left;   // где была капля, когда полосу убрали
        Rect _from, _to, _span;
        long _went;
        bool _shown, _ready;
        Action _after;

        /// <summary>Лента шире окошка (полоса страниц острова): что двигается и чем.</summary>
        public FrameworkElement Strip { get; init; }
        public TranslateTransform Shift { get; init; }

        /// <summary>Держать каплю наготове с самого начала, а не с первого переключения.</summary>
        public bool Eager { get; init; }

        /// <summary>Цвет фона под надписями: им кромка стекла закрывает настоящие буквы, прежде чем показать преломлённые.</summary>
        public Color Ground { get; init; } = Color.FromRgb(0x16, 0x16, 0x18);

        /// <param name="content">Надписи.</param>
        /// <param name="back">Подложка полосы; может быть null.</param>
        /// <param name="fill">Плотность таблетки, 0…1.</param>
        public Glider(FrameworkElement content, FrameworkElement back, double radius, double fill = 0.24)
        {
            (_content, _radius, _fill) = (content, radius, fill);
            Margin = new Thickness(-Room);
            _pill = new Pill(new SolidColorBrush(Color.FromArgb((byte)(fill * 255), 255, 255, 255)));
            if (back != null) { back.Margin = new Thickness(Room); Children.Add(back); }
            Children.Add(_pill);
            Children.Add(new Border { Child = content, Padding = new Thickness(Room) });
            Unloaded += (_, __) => { _left = Detach(); if (_after != null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Later); };
        }

        static bool Glass => Motion.Full && Store.Settings.LensMotion && Rust.On && !Flat;

        /// <summary>Встать на элемент on. null — спрятаться.</summary>
        public void MoveTo(FrameworkElement on, bool slide = true)
        {
            if (on == null || on.ActualWidth < 1 || !on.IsVisible)
            {
                Detach();
                (_on, _shown, _pill.Opacity) = (null, false, 0);
                return;
            }
            slide = slide && _on != null && _on != on;
            _on = on;
            MoveTo(Place(on), slide);
        }

        Rect Place(FrameworkElement on) => new(on.TranslatePoint(new Point(), this), on.RenderSize);

        /// <param name="shift">Куда при этом уезжает лента.</param>
        public void MoveTo(Rect to, bool slide, double shift = 0)
        {
            slide = slide && _shown && Motion.On && IsVisible;
            bool glass = Glass && IsVisible;
            // капля уже стоит или едет туда — не сбиваем
            if (!slide && _shown && Near(to, _to) && (_drop != null || !glass || !Eager)) return;
            if (!glass || _drop != null && _drop.Scale != Dpi) Detach();
            if (glass && _drop == null && (slide || Eager)) Attach(Still(_shown ? _pill.At : to));
            if (_drop != null) { Send(to, slide, shift); return; }

            _from = _shown ? _pill.At : to;
            (_to, _shown, _pill.Opacity) = (to, true, 1);
            Roll(shift, slide ? 300 : 0);
            BeginAnimation(PhaseProperty, slide ? new DoubleAnimation(0, 1, Motion.Time(300)) { EasingFunction = Motion.Out } : null);
            if (!slide) _pill.Place(to, _radius);
        }

        /// <summary>Продолжить движение, начатое другой полосой: страницу вместе с ней построили заново.</summary>
        public void Continue(Glider old, FrameworkElement on)
        {
            _on = on;
            var to = Place(on);
            var was = old._drop != null ? old.Detach() : old._left;
            if (was is Rust.Drop d && Glass && IsVisible) { Attach(d); Send(to, true, 0); }
            else MoveTo(to, false);
        }

        /// <summary>Выполнить тяжёлую работу (построить страницу), когда капля уже едет: движение начинается сразу по щелчку.</summary>
        public void Then(Action work)
        {
            _after = work;
            if (_drop == null || _ready) Later();
        }

        void Later()
        {
            var work = _after;
            _after = null;
            work?.Invoke();
        }

        static bool Near(Rect a, Rect b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height) < 1;

        // ---------- стекло ----------

        double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

        static Vector4 Middle(Rect r) => new((float)(r.X + r.Width / 2), (float)(r.Y + r.Height / 2), (float)(r.Width / 2), (float)(r.Height / 2));

        static Rust.Drop Still(Rect at) { var v = Middle(at); return new() { Lead = v, Trail = v, To = v, Aim = v }; }

        void Attach(Rust.Drop d)
        {
            BeginAnimation(PhaseProperty, null);
            (d.Radius, d.Scale, d.Rainbow, d.Fill) = ((float)_radius, (float)Dpi, 0.5f, (float)_fill);
            d.Ground = new(Ground.R / 255f, Ground.G / 255f, Ground.B / 255f, 0);
            var m = d.Lead;
            _pill.Place(new Rect(m.X - m.Z, m.Y - m.W, m.Z * 2, m.W * 2), _radius);
            (_shown, _ready, _pill.Opacity) = (true, false, 1);
            LiquidDrop drop = null;
            _drop = drop = new LiquidDrop(d, () => { if (_drop == drop) Ready(); });
            AddVisualChild(drop.Host);
        }

        /// <summary>Капля на экране: таблетка под ней больше не нужна.</summary>
        void Ready()
        {
            _ready = true;
            _pill.Opacity = 0;
            _pill.Place(_to, _radius);
            if (_after == null) return;
            // страницу строим, когда спрятанная таблетка действительно пропала с экрана
            int frames = 0;
            void Next(object s, EventArgs e)
            {
                if (++frames < 2) return;
                CompositionTarget.Rendering -= Next;
                Later();
            }
            CompositionTarget.Rendering += Next;
        }

        Rust.Drop? Detach()
        {
            if (_drop == null) return null;
            var d = _drop.Stop();
            RemoveVisualChild(_drop.Host);
            _drop = null;
            _pill.Place(_to, _radius);
            _pill.Opacity = 1;
            return d;
        }

        void Send(Rect to, bool slide, double shift)
        {
            var from = _to;
            _to = to;
            if (_ready) _pill.Place(to, _radius);
            if (!slide) { Roll(shift, 0); _drop.Put(Middle(to)); return; }
            // видимая часть полосы
            var see = new Rect(RenderSize);
            _scroller ??= Up<ScrollViewer>(this);
            if (_scroller != null && _scroller.IsAncestorOf(this)) see.Intersect(_scroller.TransformToDescendant(this).TransformBounds(new Rect(_scroller.RenderSize)));
            if (see.IsEmpty) see = new Rect(RenderSize);
            double now = Shift?.X ?? 0;
            _drop.Go(Middle(to), (float)now, (float)shift, Shoot(from, to, see), (float)see.Top, (float)see.Bottom);
            Roll(shift, 560);
        }

        /// <summary>Снимок надписей, мимо которых капля проедет.</summary>
        LiquidDrop.Film Shoot(Rect from, Rect to, Rect see)
        {
            double k = Dpi;
            var hole = Place(_content);
            if (Strip != null)
            {
                double x = Math.Round(hole.X * k), y = Math.Round(hole.Y * k), was = Shift.X;
                Roll(0, 0);
                var strip = Snap(Strip, new Rect(Strip.RenderSize), k, x, y, new((float)x, (float)y, (float)(x + hole.Width * k), (float)(y + hole.Height * k)));
                Roll(was, 0);
                return strip;
            }
            // перебили на полпути — помним и прошлый путь
            var span = Rect.Union(from, to);
            if (Environment.TickCount64 - _went < 900) span.Union(_span);
            (_span, _went) = (span, Environment.TickCount64);
            span.Inflate(Room, 30);
            span.Intersect(see);
            if (span.IsEmpty || span.Width < 1 || span.Height < 1) return new(new int[1], 1, 1, 0, 0, default);
            double left = Math.Floor(span.X * k) / k, top = Math.Floor(span.Y * k) / k;
            return Snap(_content, new Rect(left - hole.X, top - hole.Y, span.Right - left, span.Bottom - top), k, left * k, top * k, new(-1e5f, -1e5f, 1e5f, 1e5f));
        }

        static LiquidDrop.Film Snap(Visual v, Rect area, double k, double x, double y, Vector4 clip)
        {
            int w = Math.Max(1, (int)Math.Ceiling(area.Width * k)), h = Math.Max(1, (int)Math.Ceiling(area.Height * k));
            area = new Rect(area.X, area.Y, w / k, h / k);
            area.Offset(VisualTreeHelper.GetOffset(v));   // кисть считает от угла родителя
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(new VisualBrush(v) { Viewbox = area, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, new Rect(0, 0, w / k, h / k));
            var shot = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
            shot.Render(dv);
            var px = new int[w * h];
            shot.CopyPixels(px, w * 4, 0);
            return new(px, w, h, (float)Math.Round(x), (float)Math.Round(y), clip);
        }

        /// <summary>Подвинуть ленту.</summary>
        void Roll(double to, int ms)
        {
            if (Shift == null) return;
            if (ms > 0) { Motion.To(Shift, TranslateTransform.XProperty, to, ms, Motion.Out); return; }
            Shift.BeginAnimation(TranslateTransform.XProperty, null);
            Shift.X = to;
        }

        static T Up<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && d is not T) d = VisualTreeHelper.GetParent(d);
            return d as T;
        }

        protected override int VisualChildrenCount => base.VisualChildrenCount + (_drop != null ? 1 : 0);
        protected override Visual GetVisualChild(int index) => _drop != null && index == base.VisualChildrenCount ? _drop.Host : base.GetVisualChild(index);

        // ---------- без стекла ----------

        void Slide()
        {
            if (_drop != null || !_shown) return;
            double t = (double)GetValue(PhaseProperty);
            double Mix(double a, double b) => a + (b - a) * t;
            _pill.Place(new Rect(Mix(_from.X, _to.X), Mix(_from.Y, _to.Y), Mix(_from.Width, _to.Width), Mix(_from.Height, _to.Height)), _radius);
        }

        /// <summary>Таблетка с ободком. Меняется только геометрия, поэтому окно не раскладывается заново.</summary>
        sealed class Pill : FrameworkElement
        {
            readonly RectangleGeometry _shape = new();
            readonly Brush _fill;
            readonly Pen _pen = new(UI.Res("RimBrush"), 1);

            public Pill(Brush fill)
            {
                _fill = fill;
                IsHitTestVisible = false;
                Opacity = 0;
            }

            public Rect At { get; private set; }

            public void Place(Rect r, double radius)
            {
                At = r;
                r.Inflate(r.Width > 2 ? -0.5 : 0, r.Height > 2 ? -0.5 : 0);   // линия ободка целиком внутри
                _shape.Rect = r;
                _shape.RadiusX = _shape.RadiusY = Math.Max(0, Math.Min(radius, At.Height / 2) - 0.5);
            }

            protected override Size MeasureOverride(Size size) => default;
            protected override void OnRender(DrawingContext dc) => dc.DrawGeometry(_fill, _pen, _shape);
        }
    }
}
