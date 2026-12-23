using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Controls
{
    // 2.7: трёхмерный персонаж. Позу считает MascotRig, картинку — ядро на Rust; без ядра остаётся прежний плоский рисунок
    public partial class Mascot
    {
        readonly MascotRig _rig = new();
        WriteableBitmap _bmp;
        int[] _px;
        bool _solidBroken;

        /// <summary>Рисовать по-старому, плоским.</summary>
        public bool Flat { get; set; }
        /// <summary>Поворачивает глаза и голову за курсором мыши.</summary>
        public bool Follow { get; set; }
        /// <summary>Держит в лапах предметы по случаю.</summary>
        public bool Items { get => _rig.Props; set => _rig.Props = value; }
        public Color Accent { get => _rig.Accent; set => _rig.Accent = value; }
        /// <summary>Тень на «полу» — на большой сцене; в островке её не видно.</summary>
        public bool Shadow { get => _rig.Shadow; set => _rig.Shadow = value; }
        /// <summary>Не опускаться ниже этой частоты (большая сцена).</summary>
        public double MinFps { get; set; }
        /// <summary>Повернуть модель: влево-вправо и вверх-вниз, радианы.</summary>
        public double Turn { get => _rig.Turn; set => _rig.Turn = value; }
        public double Tilt { get => _rig.Tilt; set => _rig.Tilt = value; }
        public void Burst(int kind, int count, uint color = 0) => _rig.Burst(kind, count, color);

        bool Solid => !Flat && !_solidBroken && Rust.On;

        // картинка больше самого элемента: шапки, уши, лапы и значки выходят за его края (в размерах персонажа)
        const double BufW = 2.0, BufH = 1.72, CenterY = 1.10, BodyY = 0.56;

        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);

        IDisposable _ear;
        /// <summary>Танцует — слушает музыку сам, где бы ни стоял: в островке, в окне плеера или на странице.</summary>
        void Hear()
        {
            bool dance = Current is "dance" or "sing" && NIsland.Core.Rust.On && Store.Settings?.LiteMode != true;
            if (!dance) { Deaf(); return; }
            var a = NIsland.Services.AudioCapture.I;
            _ear ??= a.Use(30);
            if (!a.Running) return;
            var h = a.Heard;
            _rig.Level = a.Level; _rig.Bpm = a.Bpm; _rig.SinceBeat = a.SinceBeat;
            _rig.Section = h.Section; _rig.Style = h.Style; _rig.Energy = h.Energy; _rig.Punch = h.Punch; _rig.Held = h.Held;
            _rig.Sing = !string.IsNullOrWhiteSpace(NIsland.Services.MediaService.I.CurrentLyric);
        }
        void Deaf() { _ear?.Dispose(); _ear = null; }

        void StepSolid(double dt)
        {
            double s = Math.Min(ActualWidth, ActualHeight);
            if (s < 6) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            double k = dpi.DpiScaleX, lx = _lookCur, ly = 0;
            if (Follow && GetCursorPos(out var c))
            {
                try
                {
                    var me = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
                    double dx = (c.X - me.X) / (260 * k), dy = (me.Y - c.Y) / (260 * k), len = Math.Sqrt(dx * dx + dy * dy);
                    // далёкий курсор не интересен: смотрит сам, куда хочет
                    double near = Math.Clamp(2.6 - len / 2.2, 0, 1), m = Math.Max(1, len);
                    lx = _lookCur * (1 - near) + dx / m * near;
                    ly = dy / m * near;
                    Watch(c.X / k, len, dt);
                }
                catch (InvalidOperationException) { }   // окно как раз закрывается
            }
            double q = Math.Min(1, dt * 7);
            _rig.LookX += (lx - _rig.LookX) * q;
            _rig.LookY += (ly - _rig.LookY) * q;
            _rig.Skin = _skin; _rig.Hat = Hat; _rig.Tint = Tint; _rig.Bpm = Bpm; _rig.Level = Level; _rig.Jump = _jump; _rig.Spin = _spin;
            _rig.SinceBeat = SinceBeat; _rig.Acts = Store.Settings?.MascotActs != false && Store.Settings?.LiteMode != true;
            Hear();
            bool was = _rig.Acting;
            _rig.Step(dt, Current);
            if (was != _rig.Acting) Retime();

            // большой персонаж на мелком экране: точек в полтора раза больше, чем видно глазу, — считаем меньше, рисуем так же крупно
            if (s > 80) k = Math.Min(k, 1.2);
            int w = (int)Math.Ceiling(s * BufW * k), h = (int)Math.Ceiling(s * BufH * k);
            if (w > 1600 || h > 1600) return;
            if (_bmp == null || _bmp.PixelWidth != w || _bmp.PixelHeight != h)
            {
                _bmp = new WriteableBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32, null);
                _px = new int[w * h];
                RenderOptions.SetBitmapScalingMode(this, k < dpi.DpiScaleX ? BitmapScalingMode.HighQuality : BitmapScalingMode.Unspecified);
                InvalidateVisual();
            }
            long at = Perf.Now;
            if (!_rig.Draw(_px, w, h, s * 0.5 * k, w / 2.0, s * CenterY * k, out bool same)) { _solidBroken = true; _bmp = null; InvalidateVisual(); return; }
            Perf.Time("mascot-rust", at);
            if (same) return;
            Perf.Hit("mascot-new");
            _bmp.WritePixels(new Int32Rect(0, 0, w, h), _px, w * 4, 0);
        }

        bool RenderSolid(DrawingContext dc)
        {
            if (!Solid) return false;
            if (_bmp == null) StepSolid(0);
            if (_bmp == null) return false;
            double s = Math.Min(ActualWidth, ActualHeight);
            dc.DrawImage(_bmp, new Rect(ActualWidth / 2 - _bmp.Width / 2, ActualHeight * BodyY - s * CenterY, _bmp.Width, _bmp.Height));
            return true;
        }

        /// <summary>Новые облики и настроения → ближайшие из плоского набора (запасной рисунок и виджет в Telegram).</summary>
        public static string OldSkin(string skin) => skin switch { "panda" or "fox" => "cat", "dino" or "penguin" => "blob", "alien" => "robot", "bear" or "owl" => "cat", "frog" or "axolotl" => "blob", "unicorn" or "sheep" => "bunny", "dog" or "koala" or "hamster" or "raccoon" or "capybara" => "cat", "dragon" or "octopus" or "bee" or "chick" => "blob", _ => skin };

        public static string OldHat(string hat) => hat switch { "wizard" or "propeller" => "party", "chef" or "grad" => "cap", "halo" => "crown", "nightcap" => "santa", "shades" => "glasses", "viking" or "cowboy" or "tophat" or "beanie" => "cap", "sprout" => "flower", _ => hat };

        /// <summary>Плоский рисунок умеет только одну вещь на голове: нет шапки — покажем очки.</summary>
        public static string FlatHat(string hat, string glasses) => hat is null or "none" && glasses is not (null or "none") ? "glasses" : OldHat(hat);

        public static string OldMood(string mood) => mood switch
        {
            "eat" or "coffee" or "relieved" => "happy", "hungry" => "sad", "read" or "work" or "game" => "focus", "sing" => "dance", "workout" => "hot",
            "photo" or "mischief" => "wink", "rain" => "cold", "gift" => "love", "search" => "curious", "guard" => "cool", "grumpy" => "angry", "sleepy" => "yawn",
            "facepalm" => "confused", "magic" or "balloon" or "flip" or "juggle" or "handstand" or "bubbles" => "excited", "birthday" => "party", "meditate" => "happy", "paws" or "rock" or "scissors" or "paper" => "curious", "coinl" or "coinr" => "happy", "call" => "listen", _ => mood,
        };
    }
}
