using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Звуки для работы и сна: дождь, волны, костёр, поезд… Ничего не скачивается — остров сам «сочиняет» 20-секундный кусок
    /// и крутит его по кругу. Звуки можно смешивать. Пока звука нет, служба не держит ни памяти, ни потоков.
    /// </summary>
    public static class Ambience
    {
        const int Rate = 24000, Seconds = 20, N = Rate * Seconds, Join = Rate;   // последняя секунда плавно перетекает в первую

        public static readonly (string Key, string Name, string Glyph)[] All =
        {
            ("rain", "Дождь", "\uE945"), ("waves", "Волны", "\uE81E"), ("wind", "Ветер", "\uE9CA"), ("fire", "Костёр", "\uECAD"),
            ("night", "Ночь", "\uE708"), ("train", "Поезд", "\uE7C0"), ("brown", "Гул", "\uE767"), ("white", "Шум", "\uE994"),
        };

        static Settings S => Store.Settings;
        static readonly object Gate = new();
        static readonly Dictionary<string, float[]> Made = new();
        static IntPtr _wave, _data, _head;
        static int _job;

        public static event Action Changed;

        public static HashSet<string> On { get; } = new();
        public static bool Playing => On.Count > 0;

        public static void Toggle(string key)
        {
            if (!On.Remove(key)) On.Add(key);
            Apply();
        }

        public static void Set(IEnumerable<string> keys)
        {
            On.Clear();
            foreach (var k in keys) if (All.Any(a => a.Key == k)) On.Add(k);
            Apply();
        }

        public static void Stop() { if (On.Count > 0) { On.Clear(); Apply(); } }

        /// <summary>Пересобрать смесь под текущий набор и громкость. Считаем в фоне, играющий буфер меняем на месте — без щелчка.</summary>
        public static void Apply()
        {
            Changed?.Invoke();
            int job = ++_job;
            var keys = On.ToArray();
            float vol = Math.Clamp(S.AmbienceVolume, 0, 100) / 100f;
            Task.Run(() =>
            {
                try
                {
                    if (keys.Length == 0) { lock (Gate) { if (job == _job) { Close(); Made.Clear(); } } return; }
                    var mix = new float[N];
                    foreach (var k in keys)
                    {
                        float[] part;
                        lock (Gate) if (!Made.TryGetValue(k, out part)) Made[k] = part = Make(k);
                        for (int i = 0; i < N; i++) mix[i] += part[i];
                    }
                    var pcm = new short[N];
                    float gain = vol * vol / MathF.Sqrt(keys.Length) * 32000;
                    for (int i = 0; i < N; i++) pcm[i] = (short)Math.Clamp(mix[i] * gain, -32000, 32000);
                    lock (Gate)
                    {
                        if (job != _job) return;
                        if (_wave == IntPtr.Zero) Open();
                        Marshal.Copy(pcm, 0, _data, N);
                        if (!_started) Start();
                    }
                }
                catch (Exception e) { Log.Error(e); }
            });
        }

        // ---------- звуки ----------

        /// <summary>Кусок звука громкостью около единицы на пиках, концы сведены друг с другом.</summary>
        internal static float[] Make(string kind)
        {
            var rnd = new Random(kind.Length * 7919 + kind[0]);
            var a = new float[N + Join];
            float White() => (float)rnd.NextDouble() * 2 - 1;
            float low = 0, low2 = 0, b0 = 0, b1 = 0, b2 = 0;
            float Pink() { float w = White(); b0 = 0.99765f * b0 + w * 0.0990460f; b1 = 0.96300f * b1 + w * 0.2965164f; b2 = 0.57000f * b2 + w * 1.0526913f; return (b0 + b1 + b2 + w * 0.1848f) * 0.2f; }
            float Brown() { low = low * 0.996f + White() * 0.06f; return low; }
            // медленное «дыхание»: сумма синусов с разными периодами
            float Slow(int i, double period, double phase) => (float)(0.5 + 0.5 * Math.Sin(i / (double)Rate * Math.PI * 2 / period + phase));

            switch (kind)
            {
                case "white": for (int i = 0; i < a.Length; i++) { low2 += (White() - low2) * 0.55f; a[i] = low2 * 0.5f; } break;
                case "brown": for (int i = 0; i < a.Length; i++) a[i] = Brown() * 1.1f; break;
                case "rain":
                    for (int i = 0; i < a.Length; i++) { float p = Pink(); low2 += (p - low2) * 0.06f; a[i] = (p - low2) * 0.75f; }
                    for (int d = 0; d < Seconds * 70; d++) Ping(rnd.Next(a.Length), 900 + rnd.Next(3600), 0.002 + rnd.NextDouble() * 0.006, 0.05 + rnd.NextDouble() * 0.16);
                    break;
                case "waves":
                    for (int i = 0; i < a.Length; i++)
                    {
                        float swell = MathF.Pow(Slow(i, 9.5, 0), 2.2f) * 0.85f + MathF.Pow(Slow(i, 6.7, 2), 3) * 0.4f;
                        low2 += (Pink() - low2) * (0.10f + swell * 0.5f);   // на гребне шум ярче
                        a[i] = low2 * (0.12f + swell) * 1.1f + Brown() * 0.16f;
                    }
                    break;
                case "wind":
                    for (int i = 0; i < a.Length; i++)
                    {
                        float gust = Slow(i, 7.3, 1) * Slow(i, 4.1, 0) * 0.8f + Slow(i, 13, 2) * 0.4f;
                        low2 += (Pink() - low2) * (0.02f + gust * 0.06f);
                        a[i] = low2 * (0.5f + gust * 2.4f);
                    }
                    break;
                case "fire":
                    for (int i = 0; i < a.Length; i++) a[i] = Brown() * (0.35f + 0.25f * Slow(i, 1.7, 0)) + Pink() * 0.05f;
                    for (int d = 0; d < Seconds * 9; d++) Ping(rnd.Next(a.Length), 700 + rnd.Next(2600), 0.001 + rnd.NextDouble() * 0.004, 0.2 + Math.Pow(rnd.NextDouble(), 3) * 0.8);
                    break;
                case "night":
                    for (int i = 0; i < a.Length; i++) a[i] = Pink() * 0.05f;
                    foreach (var (f, period, gain, off) in new[] { (4300.0, 1.35, 0.10, 0.0), (3850.0, 1.9, 0.06, 0.6), (4700.0, 2.7, 0.045, 1.1) })
                        for (double t = off; t < Seconds + 1; t += period)
                            for (int c = 0; c < 4; c++)
                            {
                                int s = (int)((t + c * 0.055) * Rate), len = Rate / 28;
                                for (int i = 0; i < len && s + i < a.Length; i++)
                                    a[s + i] += (float)(Math.Sin(i * 2 * Math.PI * f / Rate) * Math.Sin(Math.PI * i / len) * gain);
                            }
                    break;
                case "train":
                    for (int i = 0; i < a.Length; i++) { low2 += (Pink() - low2) * 0.08f; a[i] = Brown() * 0.55f + low2 * 0.7f; }
                    for (double t = 0; t < Seconds + 1; t += 1.25)
                        foreach (var (o, g) in new[] { (0.0, 0.5), (0.17, 0.42), (0.62, 0.3), (0.79, 0.26) })
                        {
                            int s = (int)((t + o) * Rate);
                            for (int i = 0; i < Rate / 9 && s + i < a.Length; i++)
                                a[s + i] += (float)((Math.Sin(i * 2 * Math.PI * 92 / Rate) + White() * 0.35) * Math.Exp(-i / (Rate * 0.022)) * g);
                        }
                    break;
            }

            // «дзинь» капли или щелчок уголька: короткий затухающий тон
            void Ping(int at, double freq, double decay, double gain)
            {
                int len = (int)(decay * 6 * Rate);
                for (int i = 0; i < len && at + i < a.Length; i++) a[at + i] += (float)(Math.Sin(i * 2 * Math.PI * freq / Rate) * Math.Exp(-i / (decay * Rate)) * gain);
            }

            var loop = new float[N];
            float peak = 0.001f;
            for (int i = 0; i < N; i++)
            {
                float v = a[i];
                // начало куска собираем из его же хвоста: на стыке круга ничего не слышно
                if (i < Join) { float k = i / (float)Join; v = v * MathF.Sqrt(k) + a[N + i] * MathF.Sqrt(1 - k); }
                loop[i] = v;
                peak = Math.Max(peak, Math.Abs(v));
            }
            float norm = 0.8f / peak;
            // редкие громкие щелчки не должны делать тихим всё остальное
            if (kind is "fire" or "rain") norm = Math.Min(norm * 1.5f, 3);
            for (int i = 0; i < N; i++) loop[i] = Math.Clamp(loop[i] * norm, -1, 1);
            return loop;
        }

        // ---------- вывод (winmm: один зацикленный буфер) ----------

        static bool _started;

        static void Open()
        {
            var f = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = Rate * 2 };
            int err = waveOutOpen(out _wave, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0);
            if (err != 0) { _wave = IntPtr.Zero; throw new InvalidOperationException("waveOutOpen " + err); }
            _data = Marshal.AllocHGlobal(N * 2);
            _head = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            _started = false;
        }

        static void Start()
        {
            var h = new WAVEHDR { lpData = _data, dwBufferLength = N * 2, dwFlags = 0x4 | 0x8, dwLoops = int.MaxValue };   // начало и конец круга — один блок
            Marshal.StructureToPtr(h, _head, false);
            int size = Marshal.SizeOf<WAVEHDR>();
            waveOutPrepareHeader(_wave, _head, size);
            waveOutWrite(_wave, _head, size);
            _started = true;
        }

        static void Close()
        {
            if (_wave == IntPtr.Zero) return;
            waveOutReset(_wave);
            if (_started) waveOutUnprepareHeader(_wave, _head, Marshal.SizeOf<WAVEHDR>());
            waveOutClose(_wave);
            Marshal.FreeHGlobal(_data);
            Marshal.FreeHGlobal(_head);
            _wave = _data = _head = IntPtr.Zero;
            _started = false;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX { public short wFormatTag, nChannels; public int nSamplesPerSec, nAvgBytesPerSec; public short nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR { public IntPtr lpData; public int dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public int dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    }
}
