using System;
using System.Runtime.InteropServices;

namespace NIsland.Core
{
    /// <summary>
    /// Быстрое ядро на Rust (папка native): стекло, проходы визуализатора, спектр, кадры записи экрана, размер папок.
    /// Каждый метод возвращает false, если ядра нет (32-битная сборка, файл не на месте) или оно отказалось считать, —
    /// тогда вызывающий считает сам прежним кодом на C#. Поэтому без ядра программа работает так же, только медленнее.
    /// </summary>
    public static unsafe class Rust
    {
        const string Dll = "nisland_core";
        const uint Abi = 1;

        static bool? _ok;

        /// <summary>Выключить ядро — для сравнения в самопроверке.</summary>
        internal static bool Off;

        /// <summary>Почему ядро не используется (null — используется).</summary>
        public static string Why { get; private set; }

        public static bool On
        {
            get
            {
                if (Off) return false;
                if (_ok is { } ok) return ok;
                try
                {
                    uint v = ni_abi();
                    if (v != Abi) Why = $"версия ядра {v}, нужна {Abi}";
                }
                catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException) { Why = e.GetType().Name; }
                _ok = Why == null;
                Log.Info("rust core: " + (Why ?? "on"));
                return _ok.Value;
            }
        }

        // ------------------------------------------------------------------
        //  Стекло
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        public struct Lens
        {
            public double X, Y, AreaW, AreaH, W, H, Radius, Depth, Bend, Split, Shine, TintA;
            public uint Tint;
            public int FlatTop;
        }

        public static bool Vibrant(int[] px, double sat, double lift)
        {
            if (!On) return false;
            fixed (int* p = px) return ni_vibrant((uint*)p, px.Length, sat, lift) == 1;
        }

        public static bool Bend(int[] src, int sw, int sh, int[] dst, int w, int h, in Lens lens)
        {
            if (!On || src.Length < sw * sh || dst.Length < w * h) return false;
            fixed (int* s = src, d = dst) fixed (Lens* l = &lens) return ni_bend((uint*)s, sw, sh, (uint*)d, w, h, l) == 1;
        }

        // ------------------------------------------------------------------
        //  Визуализатор
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        public struct Post { public int Glow, Mirror, Flash, Scan, Back; public uint Color; }

        [StructLayout(LayoutKind.Sequential)]
        public struct PlasmaArgs { public double Scale, Time, Cx, Cy, Mid; public int Alpha, Pad; }

        public static bool Fade(uint[] px, int keep)
        {
            if (!On) return false;
            fixed (uint* p = px) return ni_fade(p, px.Length, keep) == 1;
        }

        public static bool Feedback(uint[] src, uint[] dst, int w, int h, double ox, double oy, double cos, double sin, int keep)
        {
            if (!On || src.Length < w * h || dst.Length < w * h) return false;
            fixed (uint* s = src, d = dst) return ni_feedback(s, d, w, h, ox, oy, cos, sin, keep) == 1;
        }

        public static bool Plasma(uint[] px, int w, int h, uint[] lut, in PlasmaArgs a)
        {
            if (!On || px.Length < w * h || lut.Length < 256) return false;
            fixed (uint* p = px, l = lut) fixed (PlasmaArgs* q = &a) return ni_plasma(p, w, h, l, q) == 1;
        }

        public static bool Fire(float[] heat, uint[] px, int w, int h, uint[] lut, bool art, int frame)
        {
            if (!On || heat.Length < w * h || px.Length < w * h || lut.Length < 256) return false;
            fixed (float* t = heat) fixed (uint* p = px, l = lut) return ni_fire(t, p, w, h, l, art ? 1 : 0, frame) == 1;
        }

        public static bool Finish(uint[] px, uint[] dst, int w, int h, in Post a)
        {
            if (!On || px.Length < w * h || dst.Length < w * h) return false;
            fixed (uint* p = px, d = dst) fixed (Post* q = &a) return ni_post(p, d, w, h, q) == 1;
        }

        // ------------------------------------------------------------------
        //  Звук
        // ------------------------------------------------------------------

        /// <summary>Пакет звука → кольцо из двух копий. pos сдвигается только при успехе.</summary>
        public static bool Samples(IntPtr data, int frames, int ch, int block, int bits, bool isFloat, float[] ring, ref int pos)
        {
            if (!On) return false;
            int kind = isFloat && bits == 32 ? 1 : bits == 16 ? 2 : bits == 24 ? 3 : bits == 32 ? 4 : 0;
            int res;
            fixed (float* r = ring) res = ni_samples((byte*)data, frames, ch, block, kind, r, ring.Length / 2, pos);
            if (res < 0) return false;
            pos = res;
            return true;
        }

        public static bool Spectrum(float[] ring, int start, int n, int[] lo, int[] hi, double[] tilt, float[] raw, out double energy)
        {
            energy = 0;
            if (!On || start < 0 || start + n > ring.Length || lo.Length < raw.Length || hi.Length < raw.Length || tilt.Length < raw.Length) return false;
            double e = 0;
            bool ok;
            fixed (float* x = ring, o = raw) fixed (int* l = lo, h = hi) fixed (double* t = tilt) ok = ni_spectrum(x + start, n, l, h, t, raw.Length, o, &e) == 1;
            energy = e;
            return ok;
        }

        // ------------------------------------------------------------------
        //  Запись экрана и диск
        // ------------------------------------------------------------------

        /// <summary>Кадр BGRX → меньший, строки снизу вверх.</summary>
        public static bool ShrinkFlip(IntPtr src, int sw, int sh, int stride, byte[] dst, int dw, int dh)
        {
            if (!On || dst.Length < dw * dh * 4) return false;
            fixed (byte* d = dst) return ni_shrink_flip((byte*)src, sw, sh, stride, d, dw, dh) == 1;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Total { public long Bytes, Files; public int Partial, Pad; }

        /// <summary>Размер папки со всем содержимым. skip — атрибуты, которые не считаем.</summary>
        public static bool DirSize(string dir, System.IO.FileAttributes skip, bool realSize, int maxMs, out Total total)
        {
            total = default;
            if (!On || string.IsNullOrEmpty(dir)) return false;
            Total t = default;
            bool ok;
            fixed (char* p = dir) ok = ni_dir_size((ushort*)p, dir.Length, (uint)skip, realSize ? 1 : 0, maxMs, &t) == 1;
            total = t;
            return ok;
        }

        // ------------------------------------------------------------------
        //  Граница. Ищем только рядом с программой, а не в текущей папке и PATH — чужую DLL подсунуть нельзя.
        // ------------------------------------------------------------------

        const CallingConvention C = CallingConvention.Cdecl;

        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern uint ni_abi();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_vibrant(uint* px, int len, double sat, double lift);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_bend(uint* src, int sw, int sh, uint* dst, int w, int h, Lens* p);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_fade(uint* px, int len, int keep);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_feedback(uint* src, uint* dst, int w, int h, double ox, double oy, double cos, double sin, int keep);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_plasma(uint* px, int w, int h, uint* lut, PlasmaArgs* p);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_fire(float* heat, uint* px, int w, int h, uint* lut, int art, int frame);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_post(uint* px, uint* dst, int w, int h, Post* p);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_samples(byte* data, int frames, int ch, int block, int kind, float* ring, int n, int pos);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_spectrum(float* x, int n, int* lo, int* hi, double* tilt, int bands, float* raw, double* energy);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_shrink_flip(byte* src, int sw, int sh, int stride, byte* dst, int dw, int dh);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_dir_size(ushort* path, int len, uint skip, int real, int maxMs, Total* total);
    }
}
