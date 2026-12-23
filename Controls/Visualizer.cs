using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>
    /// Визуализатор музыки под то, что сейчас звучит. Рисует сам в свой битмап (пиксели, сложение света, «эхо» прошлого кадра),
    /// поэтому дерево WPF не нагружается. Стили и палитры переключаются на лету; звук слушается, только пока визуализатор виден.
    /// </summary>
    public partial class Visualizer : FrameworkElement
    {
        public static readonly (string Key, string Name)[] Palettes =
        {
            ("art", "Цвет обложки"), ("accent", "Акцент"), ("rainbow", "Радуга"), ("fire", "Огонь"), ("ocean", "Океан"), ("neon", "Неон"), ("mono", "Белый"),
            ("sunset", "Закат"), ("aurora", "Сияние"), ("vapor", "Ретровейв"), ("matrix", "Матрица"), ("ice", "Лёд"), ("lava", "Лава"), ("candy", "Конфеты"),
            ("gold", "Золото"), ("amber", "Янтарный ЭЛТ"), ("cga", "CGA"), ("pastel", "Пастель"), ("forest", "Лес"), ("custom", "Свои цвета"),
        };

        /// <summary>Следующий стиль. Если есть избранные — ходим только по ним.</summary>
        public static string Next(string current, int dir)
        {
            var fav = (St.VizFavorites ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                             .Where(k => Array.Exists(Styles, s => s.Key == k)).ToArray();
            var keys = fav.Length >= 2 ? fav : Styles.Select(s => s.Key).ToArray();
            int i = Array.IndexOf(keys, current);
            if (i < 0) i = dir > 0 ? -1 : 0;
            return keys[((i + dir) % keys.Length + keys.Length) % keys.Length];
        }

        public static string NameOf(string key) => Array.Find(Styles, s => s.Key == key)?.Name ?? key;

        string _style = "bars", _palette = "art";
        Color _base = Color.FromRgb(0x0A, 0x84, 0xFF);

        public string VisualStyle
        {
            get => _style;
            set { value = Replacement(value ?? "bars"); if (_style == value) return; _style = value; if (_share < 1) { _share = 1; _bmp = null; } (_paced, _cost) = (0, 0); ResetState(); }
        }

        public string Palette { get => _palette; set { value ??= "art"; if (_palette != value) { _palette = value; _lutKey = null; } } }
        public Color BaseColor { get => _base; set { if (_base != value) { _base = value; _lutKey = null; } } }
        /// <summary>Фон «Цвет обложки»: тёмный тон темы с оттенком обложки.</summary>
        public Color Ground { get; set; } = Color.FromRgb(0x10, 0x10, 0x16);
        /// <summary>Растворить картинку к краям: в островке нет ни рамки, ни прямоугольника.</summary>
        public bool Soft { get; set; }
        /// <summary>Цвета рисунка и фона под тему и то, что играет.</summary>
        public void Tint(NIsland.Core.Tones t) => (BaseColor, Ground) = (t.Mark, t.Ground);
        /// <summary>Сколько пикселей рисовать (дальше WPF плавно растягивает): маленькое окно — мало, большое — больше.</summary>
        public int MaxPixels { get => _maxPx; set { if (_maxPx != value) { _maxPx = value; _bmp = null; } } }
        int _maxPx = 360 * 200;
        double _fps;
        /// <summary>Кадров в секунду: своё значение или из настроек.</summary>
        public double Fps { get => _fps > 0 ? _fps : Math.Clamp(St.VizFps, 20, 60); set => _fps = value; }
        static NIsland.Core.Settings St => NIsland.Core.Store.Settings;

        WriteableBitmap _bmp;
        int _w, _h;
        uint[] _px, _out;
        IDisposable _lease;
        bool _hooked;
        readonly float[] _bands = new float[AudioCapture.BandCount], _peaks = new float[AudioCapture.BandCount], _wave = new float[AudioCapture.WaveCount];
        int _lastBeats;
        bool _beat;
        double _t, _lastT, _sinceBeat = 9;
        float _level;
        readonly uint[] _lut = new uint[256];
        string _lutKey;

        public Visualizer()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
            IsHitTestVisible = true;
            Loaded += (_, __) => Sync();
            Unloaded += (_, __) => Sync(false);
            IsVisibleChanged += (_, __) => Sync();
        }

        void Sync(bool? force = null)
        {
            bool on = force ?? (IsLoaded && IsVisible);
            if (on && !_hooked)
            {
                _hooked = true;
                _lease ??= AudioCapture.I.Use(60);
                _lastT = 0;
                CompositionTarget.Rendering += OnFrame;
            }
            else if (!on && _hooked)
            {
                _hooked = false;
                CompositionTarget.Rendering -= OnFrame;
                _lease?.Dispose();
                _lease = null;
                Settle();
                _show?.Dispose();   // спрятали — память рисунка больше не нужна
                _show = null;
            }
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            if (_bmp == null) { Allocate(); return; }
            // окно тянут за край: пока размер меняется, растягиваем готовую картинку, а новую заводим, когда остановились
            _resized ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(160), System.Windows.Threading.DispatcherPriority.Background, (_, __) => { _resized.Stop(); Allocate(); }, Dispatcher);
            _resized.Stop();
            _resized.Start();
        }

        System.Windows.Threading.DispatcherTimer _resized;

        void Allocate()
        {
            double W = ActualWidth, H = ActualHeight;
            if (W < 4 || H < 4) return;
            double k = Math.Min(1.5, Math.Sqrt(MaxPixels * _share / (W * H)));
            int w = Math.Max(32, (int)(W * k)), h = Math.Max(24, (int)(H * k));
            if (_bmp != null && w == _w && h == _h) return;
            Settle();
            _ready = null;
            _w = w; _h = h;
            _px = new uint[w * h];
            _out = null;
            _bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            ResetState();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_bmp != null) dc.DrawImage(_bmp, new Rect(0, 0, ActualWidth, ActualHeight));
        }

        void OnFrame(object sender, EventArgs e)
        {
            if (_bmp == null) { Allocate(); if (_bmp == null) return; }
            double now = ((RenderingEventArgs)e).RenderingTime.TotalSeconds;
            // тишина дольше трёх секунд: рисунок почти замер, хватит и двенадцати кадров
            _quiet = _level > 0.004 ? 0 : _quiet + (now - _seen);
            _seen = now;
            double fps = St.VizPauseSave && _quiet > 3 ? Math.Min(12, Fps) : Fps;
            // кадры — через равное число обновлений экрана: 45 из 60 чередовали бы короткие и длинные паузы, а это и есть рывки
            double gap = now - _tick;
            _tick = now;
            if (gap > 0.002 && gap < 0.05) _refresh += (gap - _refresh) * 0.05;
            if (_lastT > 0 && now - _lastT < Math.Max(1, Math.Round(1 / (fps * _refresh))) * _refresh - _refresh * 0.4) return;
            if (_job is { IsCompleted: false }) return;   // прошлый кадр ещё рисуется — основной поток не ждёт его
            if (_ready != null)
            {
                _bmp.WritePixels(new Int32Rect(0, 0, _w, _h), _ready, _w * 4, 0);
                _ready = null;
                Pace(_took);
                if (_bmp == null) return;
            }
            double dt = _lastT == 0 ? 1 / Fps : Math.Min(0.1, now - _lastT);
            _lastT = now;
            double speed = Math.Clamp(St.VizSpeed, 10, 400) / 100.0;
            _t += dt * speed;

            var cap = AudioCapture.I;
            cap.Read(_bands, _peaks, _wave);
            SoundBalance.Apply(_bands, _peaks, cap.Frame, now);
            Smooth((float)dt);
            float loud = SoundBalance.Level(cap.Level);
            _level += (loud - _level) * (1 - MathF.Exp(-(float)dt * (loud > _level ? 22 : 7)));
            int beats = cap.Beats;
            _beat = beats != _lastBeats && cap.Running && St.VizBeatFx > 0;
            _lastBeats = beats;
            _sinceBeat = _beat ? 0 : _sinceBeat + dt;
            BuildLut();

            // рисуем в стороне: кнопки, текст и анимации окна не ждут картинку, она появится со следующим обновлением экрана
            _job = System.Threading.Tasks.Task.Run(() =>
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                try { Draw(dt * speed); _ready = Post(); }
                catch (Exception ex) { NIsland.Core.Log.Info("visualizer: " + ex.Message); }
                _took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            });
        }

        System.Threading.Tasks.Task _job;
        volatile uint[] _ready;
        double _took, _tick, _refresh = 1 / 60.0;

        /// <summary>Дождаться кадра, который рисуется прямо сейчас: дальше меняем размер или убираем рисунок.</summary>
        void Settle() { if (_job is { IsCompleted: false } j) j.Wait(); }

        double _cost, _share = 1, _quiet, _seen;
        int _paced;

        /// <summary>Кадр не успевает — уменьшаем картинку (её сглаживает видеокарта), чтобы движение и весь компьютер оставались плавными.</summary>
        void Pace(double ms)
        {
            _cost = _cost == 0 ? ms : _cost * 0.94 + ms * 0.06;
            if (++_paced < 40 || !St.VizAdaptive) return;
            if (_cost < 1000 / Fps * 0.7 || _share < 0.3) return;
            _share *= 0.7;
            (_paced, _cost, _bmp) = (0, 0, null);
        }

        Core.Rust.Show _show;
        int _kind = -1;

        readonly float[] _sm = new float[AudioCapture.BandCount], _speed = new float[AudioCapture.BandCount];
        readonly float[] _top = new float[AudioCapture.BandCount], _fall = new float[AudioCapture.BandCount], _hold = new float[AudioCapture.BandCount];

        /// <summary>
        /// Плавность: каждая полоса — пружина без отскока, вверх быстрее, вниз мягче. Идёт по времени, а не по кадрам,
        /// поэтому на любой частоте экрана движение одинаковое и без ступенек. Пик задерживается и падает с разгоном.
        /// </summary>
        void Smooth(float dt)
        {
            float s = Math.Clamp(St.VizSmooth, 0, 90) / 90f, up = 50 - 38 * s, down = 20 - 15 * s;
            for (int i = 0; i < _bands.Length; i++)
            {
                float goal = _bands[i], w = goal > _sm[i] ? up : down, e = MathF.Exp(-w * dt), d = _sm[i] - goal, t = (_speed[i] + w * d) * dt;
                _speed[i] = (_speed[i] - w * t) * e;
                float x = _bands[i] = _sm[i] = Math.Clamp(goal + (d + t) * e, 0, 1.2f);
                if (x >= _top[i]) (_top[i], _fall[i], _hold[i]) = (x, 0, 0.16f);
                else if ((_hold[i] -= dt) < 0) { _fall[i] += 1.5f * dt; _top[i] = Math.Max(x, _top[i] - _fall[i] * dt); }
                _peaks[i] = _top[i];
            }
        }

        void Draw(double dt)
        {
            _show ??= new Core.Rust.Show();
            if (_kind < 0) _kind = Core.Rust.Show.Kind(_style);
            var cue = new Core.Rust.Cue
            {
                Kind = _kind, Beat = _beat ? 1 : 0, Own = _palette == "art" ? 1 : 0, Trail = Math.Clamp(St.VizTrail, 0, 100),
                Time = (float)(_t % 36000), Dt = (float)Math.Clamp(dt, 0, 0.1), Level = _level, Since = (float)Math.Min(9, _sinceBeat),
                Density = Math.Clamp(St.VizDensity, 30, 300) / 100f, Punch = Math.Clamp(St.VizBeatFx, 0, 200) / 100f, Glow = Math.Clamp(St.VizGlow, 0, 100) / 100f,
            };
            if (!_show.Draw(_px, _w, _h, cue, _bands, _peaks, _wave, _lut)) Bars();
        }

        void ResetState()
        {
            Settle();
            _ready = null;
            if (_px != null) Array.Clear(_px);
            _show?.Dispose();
            (_show, _kind) = (null, -1);
            Array.Clear(_sm);
            Array.Clear(_speed);
            Array.Clear(_top);
        }

        // ------------------------------------------------------------------
        //  Палитры
        // ------------------------------------------------------------------

        void BuildLut()
        {
            var accent = (Application.Current?.Resources["AccentBrush"] as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
            int hue = St.VizHue > 0 ? (int)(_t * St.VizHue * 0.9) % 360 / 2 * 2 : 0;   // перелив: тон медленно идёт по кругу
            string key = _palette + "|" + _base + "|" + accent + "|" + hue + "|" + St.VizSat + "|" + St.VizBright + "|" + St.VizColorA + St.VizColorB;
            if (key == _lutKey) return;
            _lutKey = key;
            var ca = NIsland.Core.ColorUtil.Parse(St.VizColorA, Color.FromRgb(255, 45, 149));
            var cb = NIsland.Core.ColorUtil.Parse(St.VizColorB, Color.FromRgb(0, 229, 255));
            double sat = Math.Clamp(St.VizSat, 0, 150) / 100.0, bri = Math.Clamp(St.VizBright, 40, 160) / 100.0;
            for (int i = 0; i < 256; i++)
            {
                double t = i / 255.0;
                Color c = _palette switch
                {
                    "sunset" => Grad(t, (0, 45, 10, 90), (0.35, 200, 30, 110), (0.65, 255, 110, 60), (1, 255, 220, 120)),
                    "aurora" => Grad(t, (0, 5, 40, 60), (0.35, 0, 200, 140), (0.7, 90, 240, 200), (1, 200, 120, 255)),
                    "vapor" => Grad(t, (0, 60, 0, 120), (0.4, 255, 40, 180), (0.7, 255, 150, 220), (1, 0, 240, 255)),
                    "matrix" => Grad(t, (0, 0, 30, 5), (0.5, 0, 180, 40), (0.85, 80, 255, 120), (1, 220, 255, 220)),
                    "ice" => Grad(t, (0, 20, 40, 90), (0.5, 90, 170, 255), (1, 240, 250, 255)),
                    "lava" => Grad(t, (0, 30, 0, 0), (0.3, 150, 0, 20), (0.6, 255, 60, 0), (0.85, 255, 170, 0), (1, 255, 255, 160)),
                    "candy" => Grad(t, (0, 255, 90, 160), (0.33, 255, 200, 80), (0.66, 120, 220, 255), (1, 200, 140, 255)),
                    "gold" => Grad(t, (0, 60, 35, 0), (0.5, 210, 150, 30), (0.8, 255, 215, 90), (1, 255, 250, 210)),
                    "amber" => Grad(t, (0, 40, 15, 0), (0.6, 255, 150, 0), (1, 255, 225, 150)),
                    "cga" => t < 0.33 ? Color.FromRgb(85, 255, 255) : t < 0.66 ? Color.FromRgb(255, 85, 255) : Color.FromRgb(255, 255, 255),
                    "pastel" => Hsv(200 + t * 160, 0.35, 1),
                    "forest" => Grad(t, (0, 10, 40, 10), (0.5, 60, 160, 60), (0.8, 180, 220, 80), (1, 240, 255, 200)),
                    "custom" => Grad(t, (0, ca.R / 3, ca.G / 3, ca.B / 3), (0.45, ca.R, ca.G, ca.B), (0.85, cb.R, cb.G, cb.B), (1, Math.Min(255, cb.R + 90), Math.Min(255, cb.G + 90), Math.Min(255, cb.B + 90))),
                    "rainbow" => Hsv(t * 300, 0.85, 1),
                    "fire" => Grad(t, (0, 40, 0, 0), (0.35, 210, 25, 0), (0.65, 255, 140, 0), (0.85, 255, 220, 60), (1, 255, 255, 225)),
                    "ocean" => Grad(t, (0, 0, 25, 70), (0.4, 0, 95, 210), (0.75, 0, 205, 235), (1, 215, 255, 255)),
                    "neon" => Grad(t, (0, 125, 0, 255), (0.5, 255, 0, 185), (1, 0, 240, 255)),
                    "mono" => Grad(t, (0, 110, 110, 125), (1, 255, 255, 255)),
                    "accent" => Around(accent, t),
                    _ => Around(_base, t),
                };
                if (hue != 0 || sat != 1 || bri != 1)
                {
                    RgbToHsv(c, out double h, out double s, out double v);
                    c = Hsv(h + hue, Math.Clamp(s * sat, 0, 1), Math.Clamp(v * bri, 0, 1));
                }
                _lut[i] = (uint)(c.R << 16 | c.G << 8 | c.B);
            }
        }

        /// <summary>Оттенки вокруг цвета: от глубокого к светлому со сдвигом тона — так одна обложка даёт живую гамму.</summary>
        static Color Around(Color c, double t)
        {
            RgbToHsv(c, out double h, out double s, out double v);
            if (s < 0.12) return Hsv(h, s, 0.45 + 0.55 * t);   // белый/серый акцент — просто от серого к белому
            return Hsv(h - 25 + 70 * t, Math.Clamp(s * (1.05 - 0.45 * t), 0, 1), Math.Clamp(0.55 + 0.5 * t + (v - 0.8) * 0.3, 0.35, 1));
        }

        static Color Grad(double t, params (double At, int R, int G, int B)[] stops)
        {
            for (int i = 1; i < stops.Length; i++)
            {
                if (t > stops[i].At) continue;
                var a = stops[i - 1]; var b = stops[i];
                double k = (t - a.At) / Math.Max(1e-6, b.At - a.At);
                return Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
            }
            var l = stops[^1];
            return Color.FromRgb((byte)l.R, (byte)l.G, (byte)l.B);
        }

        static Color Hsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            (double r, double g, double b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
            return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }

        static void RgbToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max;
            s = max == 0 ? 0 : d / max;
            if (d == 0) h = 0;
            else if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        // ------------------------------------------------------------------
        //  Без ядра (незнакомый процессор, повреждённый файл): простые столбики
        // ------------------------------------------------------------------

        void Bars()
        {
            Array.Clear(_px);
            int n = Math.Clamp(_w / 7, 12, 56), gap = Math.Max(1, _w / n / 4);
            for (int i = 0; i < n; i++)
            {
                int x0 = i * _w / n, x1 = (i + 1) * _w / n - gap, top = _h - Math.Max(1, (int)(_bands[i * (_bands.Length - 1) / n] * (_h - 2)));
                for (int y = top; y < _h; y++)
                {
                    uint c = _lut[255 - y * 200 / _h] | 0xFF000000;
                    for (int x = x0; x < x1; x++) _px[y * _w + x] = c;
                }
            }
        }

        static string Replacement(string key) => key switch { "cassette" => "capsules", "vinyl" => "record", "skyline" => "city", _ => key };
    }
}
