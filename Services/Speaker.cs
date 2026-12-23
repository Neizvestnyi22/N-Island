using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NIsland.Services
{
    /// <summary>Проигрывает речь помощника: пауза, мгновенная остановка и громкость для анимации. Обычный waveOut — без лишних библиотек.</summary>
    static class Speaker
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Format { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm")] static extern int waveOutOpen(out IntPtr h, uint device, ref Format f, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutPause(IntPtr h);
        [DllImport("winmm")] static extern int waveOutRestart(IntPtr h);
        [DllImport("winmm")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm")] static extern int waveOutClose(IntPtr h);

        /// <summary>Громкость того, что звучит сейчас, 0…1.</summary>
        public static float Level { get; private set; }
        /// <summary>Пауза: текущая фраза замирает и продолжается с того же места.</summary>
        public static volatile bool Paused;

        public static async Task Play(byte[] wav, CancellationToken ct)
        {
            if (ct.IsCancellationRequested || !Parse(wav, out var f, out int at, out int len) || len < f.Block) return;
            if (waveOutOpen(out var h, uint.MaxValue, ref f, IntPtr.Zero, IntPtr.Zero, 0) is not 0 and var bad) throw new InvalidOperationException("Звук не открылся (" + bad + ")");
            var pin = GCHandle.Alloc(wav, GCHandleType.Pinned);
            int size = Marshal.SizeOf<Header>();
            var hdr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new Header { Data = pin.AddrOfPinnedObject() + at, Length = len }, hdr, false);
                waveOutPrepareHeader(h, hdr, size);
                bool held = Paused; if (held) waveOutPause(h);
                waveOutWrite(h, hdr, size);
                int flags = Marshal.OffsetOf<Header>(nameof(Header.Flags)).ToInt32();
                double sec = 0, full = len / (double)f.Bytes; long last = Environment.TickCount64;
                while ((Marshal.ReadInt32(hdr, flags) & 1) == 0)
                {
                    try { await Task.Delay(25, ct); } catch (OperationCanceledException) { return; }
                    long now = Environment.TickCount64;
                    if (!held) sec += (now - last) / 1000.0;
                    last = now;
                    if (Paused != held) { held = Paused; if (held) waveOutPause(h); else waveOutRestart(h); }
                    Level = held ? 0 : Loud(wav, at + (int)(sec * f.Rate) * f.Block, at + len, f.Rate / 25 * f.Block);
                    // устройство пропало (наушники вынули) — не ждём вечно
                    if (!held && sec > full + 3) return;
                }
            }
            finally
            {
                Level = 0;
                waveOutReset(h); waveOutUnprepareHeader(h, hdr, size); waveOutClose(h);
                Marshal.FreeHGlobal(hdr); pin.Free();
            }
        }

        /// <summary>Где в файле звук. Чужой файл может быть любым — границы проверяем.</summary>
        internal static double Seconds(byte[] w) => Parse(w, out var f, out _, out int len) ? len / (double)f.Bytes : 0;
        static bool Parse(byte[] w, out Format f, out int at, out int len)
        {
            f = default; at = len = 0;
            if (w == null || w.Length < 44 || BitConverter.ToUInt32(w, 0) != 0x46464952 || BitConverter.ToUInt32(w, 8) != 0x45564157) return false;
            for (int p = 12; p + 8 <= w.Length;)
            {
                uint id = BitConverter.ToUInt32(w, p); uint n = BitConverter.ToUInt32(w, p + 4); p += 8;
                if (id == 0x20746D66 && p + 16 <= w.Length)
                    f = new Format { Tag = BitConverter.ToInt16(w, p), Channels = BitConverter.ToInt16(w, p + 2), Rate = BitConverter.ToInt32(w, p + 4), Bytes = BitConverter.ToInt32(w, p + 8), Block = BitConverter.ToInt16(w, p + 12), Bits = BitConverter.ToInt16(w, p + 14) };
                // при потоковой записи длина бывает «неизвестна» — берём до конца файла
                if (id == 0x61746164) { at = p; len = (int)Math.Min(n, (uint)(w.Length - p)); break; }
                if (n > w.Length - p) return false;
                p += (int)(n + (n & 1));
            }
            if (f.Tag != 1 || f.Bits != 16 || f.Channels is not (1 or 2) || f.Rate is < 4000 or > 96000 || f.Block != f.Channels * 2) return false;
            f.Bytes = f.Rate * f.Block; len -= len % f.Block;
            return at > 0;
        }

        static float Loud(byte[] w, int from, int end, int n)
        {
            double sum = 0; int c = 0;
            for (int i = from; i + 1 < Math.Min(end, from + n); i += 8) { double v = BitConverter.ToInt16(w, i) / 32768.0; sum += v * v; c++; }
            return c == 0 ? 0 : (float)Math.Min(1, Math.Sqrt(sum / c) * 3.2);
        }

        /// <summary>Тихий сигнал из нескольких нот: звонок начался или закончился.</summary>
        public static byte[] Chime(params double[] notes)
        {
            const int rate = 24000; double one = 0.11;
            var x = new short[(int)(rate * (one * notes.Length + 0.25))];
            for (int k = 0; k < notes.Length; k++)
                for (int i = 0; i < rate * 0.32; i++)
                {
                    int p = (int)(k * one * rate) + i; if (p >= x.Length) break;
                    double t = i / (double)rate, env = Math.Min(1, t / 0.008) * Math.Exp(-t * 13);
                    x[p] = (short)Math.Clamp(x[p] + (Math.Sin(t * notes[k] * Math.Tau) + 0.18 * Math.Sin(t * notes[k] * 2 * Math.Tau)) * env * 3600, -32000, 32000);
                }
            return Pcm(x, rate);
        }

        public static byte[] Pcm(short[] x, int rate)
        {
            var w = new byte[44 + x.Length * 2];
            using var o = new BinaryWriter(new MemoryStream(w));
            o.Write("RIFF"u8); o.Write(36 + x.Length * 2); o.Write("WAVEfmt "u8); o.Write(16); o.Write((short)1); o.Write((short)1); o.Write(rate); o.Write(rate * 2); o.Write((short)2); o.Write((short)16); o.Write("data"u8); o.Write(x.Length * 2);
            Buffer.BlockCopy(x, 0, w, 44, x.Length * 2);
            return w;
        }
    }
}
