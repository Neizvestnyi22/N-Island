using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Баланс частот визуализатора. У музыки бас почти всегда громче верхов, а у тихого трека вся картинка мелкая:
    /// здесь полосы выравниваются — само собой по тому, что играет, или по замеру — и поверх ложится ручная поправка.
    /// Все визуализаторы (островок, окно, галерея) пользуются одним балансом. Только с потока окна.
    /// </summary>
    public static class SoundBalance
    {
        const int N = AudioCapture.BandCount;
        static Settings St => Store.Settings;

        /// <summary>Участки ручной настройки: восемь по восемь полос.</summary>
        public static readonly (string Name, string Tip)[] Zones = Enumerable.Range(0, 8)
            .Select(z => (new[] { "Саб", "Бас", "Низ", "Тепло", "Середина", "Голос", "Верха", "Воздух" }[z], Hz(z * 8 - 0.5) + "–" + Hz(z * 8 + 7.5))).ToArray();
        static string Hz(double band)
        {
            double f = AudioCapture.BandHz(0) * Math.Pow(AudioCapture.BandHz(1) / AudioCapture.BandHz(0), band);
            return f < 1000 ? $"{f:0} Гц" : (f / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " кГц";
        }

        public static readonly (string Name, int[] Tone)[] Presets =
        {
            ("Ровно", new[] { 0, 0, 0, 0, 0, 0, 0, 0 }), ("Бас", new[] { 6, 5, 2, 0, -2, -2, -1, 0 }), ("Голос", new[] { -6, -4, -1, 2, 5, 5, 1, -2 }),
            ("Верха", new[] { -4, -3, -1, 0, 1, 3, 5, 6 }), ("Улыбка", new[] { 5, 4, 0, -3, -3, 0, 4, 5 }), ("Без саба", new[] { -12, -5, 0, 0, 1, 1, 1, 1 }),
        };

        // ------------------------------------------------------------------
        //  Обучение по музыке
        // ------------------------------------------------------------------

        static readonly float[] _mean = new float[N], _auto = Ones(), _tone = Ones(), _curve = Ones();
        static double _heard, _last;
        static float _top = 0.7f, _gain = 1;
        static int _frame = -1;
        static string _track, _toneOf, _curveOf;

        static float[] Ones() => Enumerable.Repeat(1f, N).ToArray();

        /// <summary>Множитель полосы сейчас — для графика в настройках.</summary>
        public static float GainOf(int band) => (St.VizBalance == "auto" ? _auto[band] : St.VizBalance == "calib" ? _curve[band] : 1) * _tone[band];

        static void Learn(float[] bands, double dt)
        {
            float sum = 0;
            for (int i = 0; i < N; i++) sum += bands[i];
            if (sum / N < 0.02f) return;   // тишина ничему не учит
            string track = MediaService.I.Title;
            if (track != _track) (_track, _heard) = (track, Math.Min(_heard, 2));   // новый трек — привыкаем заново, но не с нуля
            _heard = Math.Min(30, _heard + dt);
            float k = (float)(1 - Math.Exp(-dt / Math.Clamp(_heard, 0.4, 7)));
            for (int i = 0; i < N; i++) _mean[i] += (bands[i] - _mean[i]) * k;
            if (St.VizBalance != "auto") return;
            Even(_mean, Math.Clamp(St.VizBalancePower, 0, 100) / 100f, _auto, (float)(1 - Math.Exp(-dt / 0.8)));
        }

        /// <summary>Кривая, которая делает полосы похожими по высоте. Бас остаётся чуть выше: так картинка живее.</summary>
        static void Even(float[] mean, float power, float[] to, float speed)
        {
            float all = 0;
            for (int i = 0; i < N; i++) all += mean[i] / N;
            for (int i = 0; i < N; i++)
            {
                float near = 0, w = 0;
                for (int d = -4; d <= 4; d++)
                {
                    if (i + d < 0 || i + d >= N) continue;
                    float q = 5 - Math.Abs(d);
                    near += mean[i + d] * q; w += q;
                }
                float want = MathF.Pow((all * (1.14f - 0.28f * i / (N - 1)) + 0.03f) / (near / w + 0.03f), power);
                to[i] += (Math.Clamp(want, 0.35f, 4f) - to[i]) * speed;
            }
        }

        /// <summary>Чувствительность, баланс, порог и контраст — до того, как рисунок возьмёт полосы.</summary>
        public static void Apply(float[] bands, float[] peaks, int frame, double now)
        {
            if (_toneOf != St.VizTone) { _toneOf = St.VizTone; var t = Tone(); for (int i = 0; i < N; i++) _tone[i] = Db(t, i); }
            if (_curveOf != St.VizCurve) { _curveOf = St.VizCurve; ReadCurve(); }
            bool auto = St.VizBalance == "auto", fixedCurve = St.VizBalance == "calib";
            bool fresh = frame != _frame;
            if (fresh)
            {
                double dt = Math.Clamp(now - _last, 0.001, 0.1);
                (_frame, _last) = (frame, now);
                Learn(bands, dt);
            }
            float sens = Math.Clamp(St.VizSens, 20, 400) / 100f, gate = Math.Clamp(St.VizGate, 0, 40) / 100f, gamma = Math.Clamp(St.VizContrast, 50, 200) / 100f, top = 0;
            for (int i = 0; i < N; i++)
            {
                float k = (auto ? _auto[i] : fixedCurve ? _curve[i] : 1) * _tone[i];
                top = Math.Max(top, bands[i] * k);
                bands[i] = Shape(bands[i] * k * _gain * sens, gate, gamma);
                peaks[i] = Math.Max(Shape(peaks[i] * k * _gain * sens, gate, gamma), bands[i]);
            }
            if (!fresh) return;
            // общая громкость: тихая запись не должна рисовать еле живую картинку
            if (top > 0.03f) _top += (top - _top) * (top > _top ? 0.10f : 0.0025f);
            _gain += ((auto ? Math.Clamp(0.88f / Math.Max(_top, 0.05f), 0.6f, 2.4f) : 1) - _gain) * 0.05f;
        }

        static float Shape(float v, float gate, float gamma)
        {
            v = Math.Clamp((v - gate) / (1 - gate), 0, 1);
            return gamma == 1 ? v : MathF.Pow(v, gamma);
        }

        public static float Level(float level) => Math.Clamp(level * _gain * Math.Clamp(St.VizSens, 20, 400) / 100f, 0, 1);

        // ------------------------------------------------------------------
        //  Ручная поправка
        // ------------------------------------------------------------------

        public static int[] Tone()
        {
            var p = (St.VizTone ?? "").Split(',');
            return Enumerable.Range(0, 8).Select(i => i < p.Length && int.TryParse(p[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, -12, 12) : 0).ToArray();
        }

        public static void SetTone(IEnumerable<int> db)
        {
            St.VizTone = string.Join(",", db.Select(v => Math.Clamp(v, -12, 12).ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>Между участками поправка переходит плавно.</summary>
        static float Db(int[] tone, int band)
        {
            float f = Math.Clamp((band - 3.5f) / 8f, 0, 7);
            int a = (int)f, b = Math.Min(7, a + 1);
            float k = f - a;
            k = k * k * (3 - 2 * k);
            return MathF.Pow(10, (tone[a] + (tone[b] - tone[a]) * k) / 20f);
        }

        static void ReadCurve()
        {
            var p = (St.VizCurve ?? "").Split(',');
            for (int i = 0; i < N; i++) _curve[i] = p.Length == N && int.TryParse(p[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, 25, 500) / 100f : 1;
        }

        public static bool Calibrated => (St.VizCurve ?? "").Count(c => c == ',') == N - 1;

        // ------------------------------------------------------------------
        //  Калибровка: послушать 10 секунд и запомнить
        // ------------------------------------------------------------------

        public const double Listen = 10;
        static DispatcherTimer _timer;

        /// <summary>Идёт замер: доля 0…1; −1 — не идёт.</summary>
        public static double Progress { get; private set; } = -1;
        /// <summary>Доля; true — готово, false — музыки не было слышно, null — ещё слушаем.</summary>
        public static event Action<double, bool?> Calibrating;

        public static void Calibrate()
        {
            if (_timer != null) return;
            var lease = AudioCapture.I.Use(60);
            var b = new float[N];
            var sum = new double[N];
            double heard = 0, waited = 0;
            const double Step = 0.033;
            Progress = 0;
            _timer = new DispatcherTimer(TimeSpan.FromSeconds(Step), DispatcherPriority.Background, (_, __) =>
            {
                waited += Step;
                AudioCapture.I.Read(b, null, null);
                double all = b.Average(v => (double)v);
                if (all > 0.03)
                {
                    heard += Step;
                    // громкие места важнее тихих: по ним глаз и судит о балансе
                    for (int i = 0; i < N; i++) sum[i] += b[i] * all;
                }
                Progress = Math.Min(1, heard / Listen);
                bool? done = heard >= Listen ? true : waited > Listen * 2.5 ? false : null;
                if (done != null)
                {
                    _timer.Stop();
                    _timer = null;
                    lease.Dispose();
                    Progress = -1;
                    if (done == true) Keep(sum);
                }
                Calibrating?.Invoke(done == null ? Progress : 1, done);
            }, System.Windows.Application.Current.Dispatcher);
            _timer.Start();
            Calibrating?.Invoke(0, null);
        }

        internal static void Keep(double[] sum)
        {
            double max = Math.Max(1e-6, sum.Max());
            var mean = sum.Select(v => (float)(v / max * 0.7)).ToArray();
            var to = Ones();
            Even(mean, Math.Clamp(St.VizBalancePower, 30, 100) / 100f, to, 1);
            // общий размах после выравнивания — почти во всю высоту
            float top = Enumerable.Range(0, N).Max(i => mean[i] * to[i]);
            float k = Math.Clamp(0.62f / Math.Max(0.05f, top), 0.6f, 2f);
            St.VizCurve = string.Join(",", to.Select(v => ((int)Math.Round(v * k * 100)).ToString(CultureInfo.InvariantCulture)));
            St.VizBalance = "calib";
        }
    }
}
