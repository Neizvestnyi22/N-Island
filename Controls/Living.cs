using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>
    /// Картинка, которую по кадрам считает ядро на Rust. Кадр готовится в фоновом потоке, окно только показывает готовое;
    /// когда элемент не виден или ему незачем двигаться, кадров нет совсем.
    /// </summary>
    public abstract class RustView : FrameworkElement
    {
        int[] _px;
        WriteableBitmap _bmp;
        IDisposable _clock;
        bool _busy, _dirty;
        protected double Time;
        /// <summary>Больше точек на единицу, чем здесь, не считать: мягкой картинке они не нужны.</summary>
        protected double MaxDpi = 2;
        protected double Fps = 15;

        protected RustView()
        {
            IsHitTestVisible = false;
            IsVisibleChanged += (_, __) => Sync();
            SizeChanged += (_, __) => Redraw();
            Unloaded += (_, __) => { _clock?.Dispose(); _clock = null; };
            Loaded += (_, __) => Sync();
        }

        /// <summary>Есть ли чему двигаться.</summary>
        protected abstract bool Alive { get; }
        /// <summary>Шаг состояния перед кадром.</summary>
        protected virtual void Step(double dt) { }
        /// <summary>Снимок состояния: что посчитать в фоне.</summary>
        protected abstract Func<int[], int, int, bool> Frame(double dpi);
        /// <summary>Без ядра — простая фигура.</summary>
        protected abstract void Plain(DrawingContext dc);
        protected virtual Geometry Shape => null;

        /// <summary>Включить или остановить кадры по текущему состоянию.</summary>
        protected void Sync()
        {
            bool on = IsVisible && IsLoaded && Rust.On && Motion.On && Store.Settings.LivePages && Alive;
            if (on && _clock == null) _clock = FrameClock.Add(dt => { Perf.Hit("live"); dt = Math.Min(dt, 0.2); Time += dt; Step(dt); Draw(true); if (!Alive) Sync(); }, Fps);
            else if (!on && _clock != null) { _clock.Dispose(); _clock = null; }
            if (!on && IsVisible) { Step(1e3); Draw(false); }
        }

        protected void Redraw() { if (IsVisible) Draw(false); }

        void Draw(bool background)
        {
            if (ActualWidth < 4 || ActualHeight < 4 || !Rust.On) { InvalidateVisual(); return; }
            if (_busy) { _dirty |= !background; return; }
            double dpi = Math.Min(VisualTreeHelper.GetDpi(this).DpiScaleX, MaxDpi);
            int w = (int)Math.Round(ActualWidth * dpi), h = (int)Math.Round(ActualHeight * dpi);
            if (_px == null || _px.Length != w * h) _px = new int[w * h];
            var px = _px;
            var frame = Frame(dpi);
            if (!background || _bmp == null) { if (frame(px, w, h)) Show(px, w, h); return; }
            _busy = true;
            Painter.Do(() =>
            {
                bool ok = false;
                try { ok = frame(px, w, h); } catch (Exception e) { Log.Error(e); }
                Dispatcher.BeginInvoke(() =>
                {
                    _busy = false;
                    if (ok) Show(px, w, h);
                    if (_dirty) { _dirty = false; Draw(false); }
                });
            });
        }

        /// <summary>
        /// Один поток на все живые элементы. Пул потоков здесь не годится: на редких коротких задачах его потоки
        /// подолгу крутятся в ожидании следующей и тратят больше, чем сама картинка.
        /// </summary>
        static class Painter
        {
            static readonly Queue<Action> Jobs = new();
            static bool _started;

            public static void Do(Action job)
            {
                lock (Jobs)
                {
                    Jobs.Enqueue(job);
                    if (!_started)
                    {
                        _started = true;
                        new Thread(Loop) { IsBackground = true, Name = "live", Priority = ThreadPriority.BelowNormal }.Start();
                    }
                    Monitor.Pulse(Jobs);
                }
            }

            static void Loop()
            {
                while (true)
                {
                    Action job;
                    lock (Jobs) { while (Jobs.Count == 0) Monitor.Wait(Jobs); job = Jobs.Dequeue(); }
                    job();
                }
            }
        }

        void Show(int[] px, int w, int h)
        {
            if (_bmp == null || _bmp.PixelWidth != w || _bmp.PixelHeight != h) { _bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null); InvalidateVisual(); }
            _bmp.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var shape = Shape;
            if (shape != null) dc.PushClip(shape);
            if (_bmp != null && Rust.On) dc.DrawImage(_bmp, new Rect(RenderSize)); else Plain(dc);
            if (shape != null) dc.Pop();
        }
    }

    public enum LiveKind { Water, Dial, Waves, Globe, Orb }

    /// <summary>Сосуд с водой, светящийся циферблат, волны сигнала, глобус или шар — с пружинистыми переходами.</summary>
    public sealed class LiveArt : RustView
    {
        readonly LiveKind _kind;
        double _value, _shown, _vel, _energy, _heat, _push, _pushV;
        Color _a = Colors.White, _b = Colors.White;
        readonly double _radius;

        public LiveArt(LiveKind kind, double w, double h, double radius = 999) { _kind = kind; Width = w; Height = h; _radius = radius; Fps = kind == LiveKind.Water && w > 60 ? 15 : 10; MaxDpi = kind == LiveKind.Orb ? 1.25 : 2; }

        public LiveArt Tint(Color a, Color b) { if (a != _a || b != _b) { _a = a; _b = b; Redraw(); } return this; }

        /// <summary>Уровень 0…1.</summary>
        public double Value
        {
            get => _value;
            set
            {
                value = Math.Clamp(value, 0, 1);
                if (Math.Abs(value - _value) < 0.0004) return;
                if (_kind == LiveKind.Water && IsVisible) Splash((value - _value) * 9);
                _value = value;
                Sync();
            }
        }

        /// <summary>Насколько живо, 0…1. На нуле циферблат, глобус и шар замирают и не тратят кадры.</summary>
        public double Energy { get => _energy; set { value = Math.Clamp(value, 0, 1); if (value == _energy) return; _energy = value; Sync(); } }

        /// <summary>Толкнуть воду или шар.</summary>
        public void Splash(double k) { _pushV += Math.Clamp(k, -5, 5); Sync(); }

        bool Moving => Math.Abs(_value - _shown) > 0.001 || Math.Abs(_vel) > 0.003 || Math.Abs(_energy - _heat) > 0.01 || Math.Abs(_push) > 0.01 || Math.Abs(_pushV) > 0.05;
        protected override bool Alive => Moving || (_kind == LiveKind.Water ? _shown > 0.003 : _energy > 0.01);

        protected override void Step(double dt)
        {
            if (dt > 10) { (_shown, _vel, _heat, _push, _pushV) = (_value, 0, _energy, 0, 0); return; }
            // мелкие шаги: пружина не должна разлетаться на редких кадрах
            for (int n = Math.Max(1, (int)Math.Ceiling(dt / 0.02)), i = 0; i < n; i++)
            {
                double d = dt / n;
                _vel += ((_value - _shown) * 60 - _vel * 11) * d;
                _shown += _vel * d;
                _pushV += (-_push * 70 - _pushV * 3.2) * d;
                _push += _pushV * d;
            }
            _heat += (_energy - _heat) * Math.Min(1, dt * 4);
        }

        protected override Func<int[], int, int, bool> Frame(double dpi)
        {
            static uint C(Color c) => (uint)(c.R << 16 | c.G << 8 | c.B);
            var l = new Live
            {
                Kind = (int)_kind, Color = C(_a), Color2 = C(_b), Time = (float)(Time % 3600), Value = (float)Math.Clamp(_shown, 0, 1), Energy = (float)Math.Clamp(_heat + Math.Min(0.5, Math.Abs(_push)), 0, 1),
                Push = (float)Math.Clamp(_push, -1, 1), Radius = (float)(_radius * dpi), Dpi = (float)dpi,
            };
            return (px, w, h) => Rust.Live(px, w, h, l);
        }

        protected override void Plain(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, r = Math.Min(w, h) / 2;
            var fill = new LinearGradientBrush(_a, _b, 90);
            var back = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
            if (_kind == LiveKind.Water)
            {
                double q = Math.Min(_radius, r);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), q, q));
                dc.DrawRectangle(back, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(fill, null, new Rect(0, h * (1 - _value), w, h * _value));
                dc.Pop();
            }
            else if (_kind == LiveKind.Dial)
            {
                var c = new Point(w / 2, h / 2);
                dc.DrawEllipse(null, new Pen(back, 7), c, r - 9, r - 9);
                if (_value <= 0.001) return;
                double a = Math.Min(_value, 0.9999) * Math.PI * 2;
                var g = new StreamGeometry();
                using (var x = g.Open())
                {
                    x.BeginFigure(new Point(c.X, c.Y - r + 9), false, false);
                    x.ArcTo(new Point(c.X + Math.Sin(a) * (r - 9), c.Y - Math.Cos(a) * (r - 9)), new Size(r - 9, r - 9), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
                }
                dc.DrawGeometry(null, new Pen(fill, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
            }
            else dc.DrawEllipse(fill, null, new Point(w / 2, h / 2), r * 0.7, r * 0.7);
        }
    }

    /// <summary>Круглый сосуд с подписью: загрузка, память, заряд. Чем полнее, тем теплее цвет (для заряда — наоборот).</summary>
    public sealed class LiquidGauge : Grid
    {
        readonly LiveArt _art;
        readonly TextBlock _text;
        readonly bool _less;

        /// <param name="less">true — плохо, когда мало (заряд), false — когда много (память).</param>
        public LiquidGauge(double size, bool less = false, double font = 11.5)
        {
            _less = less;
            _art = new LiveArt(LiveKind.Water, size, size) { Energy = 0.05 };
            _text = new TextBlock { FontSize = Math.Max(font, 1), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Tag = "no-translate" };
            Width = Height = size;
            Background = Brushes.Transparent;
            Children.Add(_art);
            if (font > 0) Children.Add(_text);
        }

        public LiquidGauge Set(double part, string text = null)
        {
            double bad = _less ? 1 - part : part;
            var (a, b) = bad > 0.90 ? (Color.FromRgb(0xF0, 0x5E, 0x58), Color.FromRgb(0xB8, 0x22, 0x34)) : bad > 0.78 ? (Color.FromRgb(0xEC, 0x9A, 0x36), Color.FromRgb(0xC0, 0x5C, 0x14))
                : _less ? (Color.FromRgb(0x3C, 0xB8, 0x72), Color.FromRgb(0x14, 0x78, 0x4A)) : (Color.FromRgb(0x3F, 0x9C, 0xE4), Color.FromRgb(0x1D, 0x55, 0xA8));
            _art.Tint(a, b);
            _art.Value = part;
            _text.Text = text ?? "";
            return this;
        }
    }

    /// <summary>Живое небо по прогнозу.</summary>
    public sealed class SkyView : RustView
    {
        Sky _sky;
        readonly double _radius;
        public SkyView(double radius) { _radius = radius; MaxDpi = 1; Fps = 10; Time = 40; }
        public void Set(Sky sky) { _sky = sky; Sync(); }
        protected override bool Alive => true;
        protected override Geometry Shape => new RectangleGeometry(new Rect(RenderSize), _radius, _radius);
        protected override Func<int[], int, int, bool> Frame(double dpi)
        {
            var s = _sky;
            s.Time = (float)Time; s.Dpi = (float)dpi;
            return (px, w, h) => Rust.Sky(px, w, h, s);
        }
        protected override void Plain(DrawingContext dc)
        {
            bool day = _sky.Sun > 0;
            double grey = _sky.Cloud * 0.7;
            Color M(Color a, Color b) => Color.FromRgb((byte)(a.R + (b.R - a.R) * grey), (byte)(a.G + (b.G - a.G) * grey), (byte)(a.B + (b.B - a.B) * grey));
            var top = M(day ? Color.FromRgb(0x1E, 0x66, 0xC0) : Color.FromRgb(5, 9, 0x18), day ? Color.FromRgb(0x59, 0x68, 0x7A) : Color.FromRgb(0x0B, 0x0F, 0x17));
            var low = M(day ? Color.FromRgb(0x9C, 0xCF, 0xF5) : Color.FromRgb(0x1C, 0x2A, 0x52), day ? Color.FromRgb(0xA3, 0xAF, 0xBB) : Color.FromRgb(0x20, 0x28, 0x33));
            dc.DrawRectangle(new LinearGradientBrush(top, low, 90), null, new Rect(RenderSize));
        }
    }
}
