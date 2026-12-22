using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>
    /// Стеклянная капля поверх полосы вкладок. Пружины и картинку считает Rust (native/src/drop.rs) в отдельном потоке со своим выводом:
    /// пока основной поток строит новую страницу, капля едет без рывков. Картинка размером с каплю и ездит вместе с ней. На месте поток спит.
    /// </summary>
    internal sealed class LiquidDrop
    {
        static readonly Lazy<Dispatcher> Hand = new(() =>
        {
            Dispatcher d = null;
            using var ready = new ManualResetEventSlim();
            var t = new Thread(() => { d = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "glass", Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.Wait();
            return d;
        });

        /// <summary>Снимок надписей под каплей и его угол на полосе (в пикселях).</summary>
        internal readonly record struct Film(int[] Px, int W, int H, float X, float Y, Vector4 Clip);

        static readonly Film Blank = new(new int[1], 1, 1, 0, 0, default);

        /// <summary>Для проверки плавности (Core/Shoot.cs): сколько миллисекунд занял кадр.</summary>
        internal static Action<double> Seen;

        public readonly HostVisual Host = new();
        public readonly double Scale;
        readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        readonly Action _shown;
        readonly object _key = new();
        DrawingVisual _pic;    // живёт в потоке стекла
        Rust.Drop _drop;       // под _key: основной поток читает его, чтобы продолжить движение с того же места
        Film _film = Blank;
        WriteableBitmap _px;
        VisualTarget _target;
        TimeSpan _last;
        long _tick;
        int _frames;
        bool _busy, _closed;

        /// <param name="shown">Капля появилась на экране.</param>
        public LiquidDrop(in Rust.Drop drop, Action shown)
        {
            (_drop, _shown, Scale) = (drop, shown, drop.Scale);
            Do(() =>
            {
                _pic = new DrawingVisual();
                Draw(0);
                _target = new VisualTarget(Host) { RootVisual = _pic };
                Wake();
            });
        }

        /// <summary>Ехать к новому месту. film — что преломлять по дороге; lo и hi — видимая часть списка.</summary>
        public void Go(Vector4 to, float shift, float shiftTo, Film film, float lo, float hi) => Do(() =>
        {
            lock (_key)
            {
                // далёкий раздел мог уехать за край списка: капля приходит из-за края, а не издалека
                _drop.Lead.Y = Math.Clamp(_drop.Lead.Y, lo - to.W, hi + to.W);
                _drop.Trail.Y = Math.Clamp(_drop.Trail.Y, lo - to.W, hi + to.W);
                _drop.Aim.Y = Math.Clamp(_drop.Aim.Y, lo - to.W, hi + to.W);
                (_drop.To, _drop.Scroll, _drop.ScrollTo) = (to, shift, shiftTo);
            }
            _film = film;
            Wake();
        });

        /// <summary>Сразу встать на место.</summary>
        public void Put(Vector4 to) => Do(() =>
        {
            lock (_key) (_drop.Lead, _drop.Trail, _drop.To, _drop.Aim, _drop.LeadV, _drop.TrailV, _drop.Lift, _drop.LiftV) = (to, to, to, to, default, default, 0, 0);
            Wake();
        });

        /// <summary>Убрать. Возвращает, где капля была и с какой скоростью ехала.</summary>
        public Rust.Drop Stop()
        {
            Do(() =>
            {
                Sleep();
                _closed = true;
                _target?.Dispose();
                (_target, _px, _film) = (null, null, Blank);
            });
            lock (_key) return _drop;
        }

        void Do(Action a) => Hand.Value.BeginInvoke(DispatcherPriority.Send, () =>
        {
            if (_closed) return;
            try { a(); } catch (Exception ex) { Log.Error(ex); }
        });

        void Wake()
        {
            if (_busy) return;
            (_busy, _tick) = (true, 0);
            CompositionTarget.Rendering += Frame;
        }

        void Sleep()
        {
            if (!_busy) return;
            _busy = false;
            CompositionTarget.Rendering -= Frame;
        }

        void Frame(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == _last) return;
            _last = now;
            if (++_frames == 2) _ui.BeginInvoke(DispatcherPriority.Send, _shown);
            long tick = Stopwatch.GetTimestamp();
            double dt = _tick == 0 ? 1 / 60.0 : (tick - _tick) / (double)Stopwatch.Frequency;
            if (dt < 0.007) return;   // на экранах быстрее 144 Гц лишние кадры не нужны
            _tick = tick;
            bool more = false;
            try { more = Draw(dt); } catch (Exception ex) { Log.Error(ex); }
            Seen?.Invoke(Stopwatch.GetElapsedTime(tick).TotalMilliseconds);
            if (!more && _frames > 2) { Sleep(); _film = Blank; }
        }

        /// <summary>true — капля ещё едет.</summary>
        bool Draw(double dt)
        {
            Fit();
            _px.Lock();
            try
            {
                int state;
                lock (_key)
                {
                    (_drop.FilmX, _drop.FilmY, _drop.Clip) = (_film.X, _film.Y, _film.Clip);
                    state = Rust.Move(ref _drop, dt, _film.Px, _film.W, _film.H, _px.BackBuffer, _px.PixelWidth, _px.PixelHeight);
                }
                _px.AddDirtyRect(new Int32Rect(0, 0, _px.PixelWidth, _px.PixelHeight));
                _pic.Offset = new System.Windows.Vector(_drop.AtX / Scale, _drop.AtY / Scale);
                return state == 1;
            }
            finally { _px.Unlock(); }
        }

        /// <summary>Картинка, в которую капля поместится и вытянутой, и с тенью.</summary>
        void Fit()
        {
            double w = 2 * Math.Max(_drop.To.Z, Math.Max(_drop.Lead.Z, _drop.Trail.Z)), h = 2 * Math.Max(_drop.To.W, Math.Max(_drop.Lead.W, _drop.Trail.W)), more = Math.Min(w, h) + 42;
            int pw = (int)Math.Ceiling((w + more) * Scale), ph = (int)Math.Ceiling((h + more) * Scale);
            if (_px != null && _px.PixelWidth >= pw && _px.PixelHeight >= ph) return;
            _px = new WriteableBitmap(pw, ph, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32, null);
            using var dc = _pic.RenderOpen();
            dc.DrawImage(_px, new Rect(0, 0, pw / Scale, ph / Scale));
        }
    }
}
