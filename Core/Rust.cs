using System;
using System.Runtime.InteropServices;

namespace NIsland.Core
{
    /// <summary>
    /// Быстрое ядро на Rust (папка native): стекло, проходы визуализатора, спектр, кадры записи экрана, размер папок, персонаж в 3D, поиск признаков в файлах.
    /// Каждый метод возвращает false, если ядра нет (файл не на месте, сборка для ARM) или оно отказалось считать, —
    /// тогда вызывающий считает сам прежним кодом на C#. Поэтому без ядра программа работает так же, только медленнее.
    /// </summary>
    public static unsafe partial class Rust
    {
        internal const string Dll = "nisland_core";
        const uint Abi = 18;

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

        /// <summary>Живой фон темы (см. Scenery).</summary>
        internal static bool Scene(int[] px, int w, int h, Scenery.Sheet[] sheets, uint[] colors, bool fade)
        {
            if (!On || px.Length < w * h || colors.Length == 0) return false;
            fixed (int* p = px) fixed (Scenery.Sheet* s = sheets) fixed (uint* c = colors) return ni_scene((uint*)p, w, h, s, sheets.Length, c, colors.Length, fade ? 1 : 0) == 1;
        }

        /// <summary>Небо по прогнозу (см. Core/Sky.cs).</summary>
        internal static bool Sky(int[] px, int w, int h, in Sky sky)
        {
            if (!On || px.Length < w * h) return false;
            fixed (int* p = px) fixed (Sky* s = &sky) return ni_sky((uint*)p, w, h, s) == 1;
        }

        /// <summary>Капля под вкладкой (native/src/drop.rs). Размеры — в точках окна: середина и половины сторон.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Drop
        {
            public System.Numerics.Vector4 Lead, LeadV, Trail, TrailV, To, Aim;
            public float Lift, LiftV, Radius, Scale, Rainbow, Fill, FilmX, FilmY, Scroll, ScrollV, ScrollTo;
            public System.Numerics.Vector4 Clip, Ground;
            public int AtX, AtY;
        }

        /// <summary>Шаг капли и новый кадр: 1 — ещё едет, 2 — доехала, 0 — не вышло.</summary>
        internal static int Move(ref Drop drop, double dt, int[] film, int fw, int fh, IntPtr px, int w, int h)
        {
            if (!On || px == IntPtr.Zero || (long)film.Length < (long)fw * fh) return 0;
            fixed (Drop* d = &drop) fixed (int* f = film)
                return ni_drop(d, (float)dt, (uint*)f, fw, fh, (uint*)px, w, h);
        }

        /// <summary>Живой элемент страницы: вода, циферблат, волны, глобус, шар.</summary>
        internal static bool Live(int[] px, int w, int h, in Live live)
        {
            if (!On || px.Length < w * h) return false;
            fixed (int* p = px) fixed (Live* l = &live) return ni_live((uint*)p, w, h, l) == 1;
        }

        // ------------------------------------------------------------------
        //  Визуализатор
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        public struct Post { public int Glow, Mirror, Flash, Scan, Back; public uint Color; }

        /// <summary>Что сейчас звучит и как рисовать. Порядок полей — как в native/src/show/mod.rs.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Cue
        {
            public int Kind, Beat, Own, Trail;
            public float Time, Dt, Level, Since, Density, Punch, Glow, Pad;
        }

        /// <summary>Визуализатор: частицы, история и прошлые кадры живут в ядре.</summary>
        public sealed class Show : IDisposable
        {
            IntPtr _p;

            public Show() { if (On) _p = ni_show_new((uint)Environment.TickCount); }

            /// <summary>Номер рисунка по ключу; −1 — такого нет или нет ядра.</summary>
            public static int Kind(string key)
            {
                if (!On) return -1;
                var b = System.Text.Encoding.UTF8.GetBytes(key ?? "");
                fixed (byte* p = b) return ni_show_kind(p, b.Length);
            }

            public bool Draw(uint[] px, int w, int h, in Cue cue, float[] bands, float[] peaks, float[] wave, uint[] lut)
            {
                if (_p == IntPtr.Zero || cue.Kind < 0 || px.Length < w * h || bands.Length < 64 || peaks.Length < 64 || wave.Length < 512 || lut.Length < 256) return false;
                fixed (uint* p = px, l = lut) fixed (float* b = bands, q = peaks, v = wave) fixed (Cue* c = &cue)
                    return ni_show_frame(_p, p, w, h, c, b, q, v, l) == 1;
            }

            public void Dispose()
            {
                var p = System.Threading.Interlocked.Exchange(ref _p, IntPtr.Zero);
                if (p != IntPtr.Zero) ni_show_free(p);
                GC.SuppressFinalize(this);
            }

            ~Show() => Dispose();
        }

        public static bool Finish(uint[] px, uint[] dst, int w, int h, in Post a)
        {
            if (!On || px.Length < w * h || dst.Length < w * h) return false;
            fixed (uint* p = px, d = dst) fixed (Post* q = &a) return ni_post(p, d, w, h, q) == 1;
        }

        // ------------------------------------------------------------------
        //  Персонаж
        // ------------------------------------------------------------------

        public const int MaxBits = 48;

        /// <summary>Поза персонажа. Порядок полей — как в native/src/mascot.rs.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Pose
        {
            public float Scale, Cx, Cy, Time;
            public int Skin, Hat, Glasses, Prop;
            public uint Tint, Accent;
            public float Alpha, Glow, Yaw, Pitch, Roll, X, Y, Squash;
            public int EyeL, EyeR;
            public float OpenL, OpenR, Eye, LookX, LookY, Lid, LidAng, Lower, Brow, BrowY, BrowL, BrowR, MouthW, MouthC;
            public float MouthO, MouthWave, MouthX, Tongue, Teeth, Blush, Lx, Ly, Lz, Rx, Ry, Rz, FootL, FootR;
            public float EarL, EarR, Tail, HatY, Shadow, Scarf;
            public int Pattern; public uint Tint2; public int Neck, Mat;
            public float Wing;

            /// <summary>Смешать две позы: числа — плавно, облик и виды глаз — из второй.</summary>
            public static void Mix(in Pose a, in Pose b, float k, ref Pose p)
            {
                p = b;
                p.Scale = a.Scale + (b.Scale - a.Scale) * k; p.Cx = a.Cx + (b.Cx - a.Cx) * k; p.Cy = a.Cy + (b.Cy - a.Cy) * k; p.Time = a.Time + (b.Time - a.Time) * k;
                p.Alpha = a.Alpha + (b.Alpha - a.Alpha) * k; p.Glow = a.Glow + (b.Glow - a.Glow) * k; p.Yaw = a.Yaw + (b.Yaw - a.Yaw) * k; p.Pitch = a.Pitch + (b.Pitch - a.Pitch) * k; p.Roll = a.Roll + (b.Roll - a.Roll) * k; p.X = a.X + (b.X - a.X) * k; p.Y = a.Y + (b.Y - a.Y) * k; p.Squash = a.Squash + (b.Squash - a.Squash) * k;
                p.OpenL = a.OpenL + (b.OpenL - a.OpenL) * k; p.OpenR = a.OpenR + (b.OpenR - a.OpenR) * k; p.Eye = a.Eye + (b.Eye - a.Eye) * k; p.LookX = a.LookX + (b.LookX - a.LookX) * k; p.LookY = a.LookY + (b.LookY - a.LookY) * k; p.Lid = a.Lid + (b.Lid - a.Lid) * k; p.LidAng = a.LidAng + (b.LidAng - a.LidAng) * k; p.Lower = a.Lower + (b.Lower - a.Lower) * k; p.Brow = a.Brow + (b.Brow - a.Brow) * k; p.BrowY = a.BrowY + (b.BrowY - a.BrowY) * k; p.BrowL = a.BrowL + (b.BrowL - a.BrowL) * k; p.BrowR = a.BrowR + (b.BrowR - a.BrowR) * k; p.MouthW = a.MouthW + (b.MouthW - a.MouthW) * k; p.MouthC = a.MouthC + (b.MouthC - a.MouthC) * k;
                p.MouthO = a.MouthO + (b.MouthO - a.MouthO) * k; p.MouthWave = a.MouthWave + (b.MouthWave - a.MouthWave) * k; p.MouthX = a.MouthX + (b.MouthX - a.MouthX) * k; p.Tongue = a.Tongue + (b.Tongue - a.Tongue) * k; p.Teeth = a.Teeth + (b.Teeth - a.Teeth) * k; p.Blush = a.Blush + (b.Blush - a.Blush) * k; p.Lx = a.Lx + (b.Lx - a.Lx) * k; p.Ly = a.Ly + (b.Ly - a.Ly) * k; p.Lz = a.Lz + (b.Lz - a.Lz) * k; p.Rx = a.Rx + (b.Rx - a.Rx) * k; p.Ry = a.Ry + (b.Ry - a.Ry) * k; p.Rz = a.Rz + (b.Rz - a.Rz) * k; p.FootL = a.FootL + (b.FootL - a.FootL) * k; p.FootR = a.FootR + (b.FootR - a.FootR) * k;
                p.EarL = a.EarL + (b.EarL - a.EarL) * k; p.EarR = a.EarR + (b.EarR - a.EarR) * k; p.Tail = a.Tail + (b.Tail - a.Tail) * k; p.HatY = a.HatY + (b.HatY - a.HatY) * k; p.Shadow = a.Shadow + (b.Shadow - a.Shadow) * k; p.Scarf = a.Scarf + (b.Scarf - a.Scarf) * k;
                p.Time = b.Time; p.Wing = a.Wing + (b.Wing - a.Wing) * k;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Bit { public int Kind; public uint Color; public float X, Y, Z, Size, Rot, Alpha; }

        public static bool Mascot(int[] px, int w, int h, in Pose pose, Bit[] bits, int count)
        {
            if (!On || px.Length < w * h || count > bits.Length) return false;
            fixed (int* p = px) fixed (Pose* q = &pose) fixed (Bit* b = bits) return ni_mascot((uint*)p, w, h, q, b, count) == 1;
        }

        /// <summary>Новая поза нарисуется так же, как уже нарисованная, — кадр можно не считать.</summary>
        public static bool MascotSame(in Pose drawn, in Pose next)
        {
            if (!On) return false;
            fixed (Pose* a = &drawn) fixed (Pose* b = &next) return ni_mascot_same(a, b) == 1;
        }

        /// <summary>Что танцевать. Порядок полей — как в native/src/dance.rs.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Step { public float Beat, Energy, Punch, Level, Held; public int Section, Style; public uint Seed; public int Skin, Sing; }

        /// <summary>Поставить в позу танца. Возвращает номер движения или −1, если ядра нет.</summary>
        public static int Dance(in Step step, ref Pose pose)
        {
            if (!On) return -1;
            fixed (Step* s = &step) fixed (Pose* p = &pose) return ni_dance(s, p) - 1;
        }

        // ------------------------------------------------------------------
        //  Слух
        // ------------------------------------------------------------------

        /// <summary>Что слышно в песне. Порядок полей — как Mood и Heard в ядре.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Heard { public int Section, Style; public float Energy, Punch, Bright, Held, Full; public int Key; public float Sure; }

        /// <summary>Слух со своей памятью; пользуется им только поток захвата звука.</summary>
        public sealed class Ear : IDisposable
        {
            IntPtr _p;
            public Ear() { if (On) _p = ni_ear_new(); }
            public void Reset() { if (_p != IntPtr.Zero) ni_ear_reset(_p); }
            public void Push(float[] x, int at, int n, int rate)
            {
                if (_p == IntPtr.Zero || n <= 0 || at < 0 || at + n > x.Length) return;
                fixed (float* f = x) ni_ear_push(_p, f + at, n, rate);
            }
            public bool Hear(float[] bands, float level, float bpm, float dt, int hint, int genre, out Heard heard)
            {
                heard = default;
                if (_p == IntPtr.Zero || bands.Length < 64) return false;
                fixed (float* b = bands) fixed (Heard* h = &heard) return ni_ear_hear(_p, b, level, bpm, dt, hint, genre, h) == 1;
            }
            public void Dispose()
            {
                var p = System.Threading.Interlocked.Exchange(ref _p, IntPtr.Zero);
                if (p != IntPtr.Zero) ni_ear_free(p);
                GC.SuppressFinalize(this);
            }
            ~Ear() => Dispose();
        }

        /// <summary>Карта песни: по байту на кусок, 0 — не знаем, иначе 1 + момент.</summary>
        public static bool Parts(byte[] full, double seconds, byte[] map)
        {
            if (!On || full.Length == 0 || map.Length != full.Length) return false;
            fixed (byte* f = full, o = map) return ni_parts(f, full.Length, (float)seconds, o) == 1;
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
        //  Карта диска — обёртка в Services/DiskTree.cs
        // ------------------------------------------------------------------

        internal static IntPtr TreeWalk(string roots, long min, uint skip, long* progress)
        {
            if (!On) return IntPtr.Zero;
            fixed (char* p = roots) return ni_tree((ushort*)p, roots.Length, min, skip, progress);
        }

        internal static string TreeAsk(IntPtr tree, int what, int id, int top, long* progress)
        {
            // с запасом: сравнивать все файлы второй раз из-за короткого буфера было бы обидно
            for (int cap = what == 5 ? 1 << 20 : 1 << 16; ;)
            {
                var buf = System.Buffers.ArrayPool<char>.Shared.Rent(cap);
                try
                {
                    int need;
                    fixed (char* b = buf) need = ni_tree_ask(tree, what, id, top, progress, (ushort*)b, buf.Length);
                    if (need <= 0) return "";
                    if (need <= buf.Length) return new string(buf, 0, need);
                    cap = need + 1024;
                }
                finally { System.Buffers.ArrayPool<char>.Shared.Return(buf); }
            }
        }

        /// <summary>Процессы (0) или соединения (1) строками. null — ядра нет.</summary>
        internal static string Procs(int what)
        {
            if (!On) return null;
            for (int cap = 1 << 16, i = 0; i < 4; i++)
            {
                var buf = System.Buffers.ArrayPool<char>.Shared.Rent(cap);
                try
                {
                    int need;
                    fixed (char* b = buf) need = ni_procs(what, (ushort*)b, buf.Length);
                    if (need < 0) return null;
                    if (need <= buf.Length) return new string(buf, 0, need);
                    cap = need + 8192;   // пока мы шли за местом побольше, могли запуститься новые программы
                }
                finally { System.Buffers.ArrayPool<char>.Shared.Return(buf); }
            }
            return null;
        }

        internal static void TreeFree(IntPtr tree) { if (tree != IntPtr.Zero) ni_tree_free(tree); }

        // ------------------------------------------------------------------
        //  Граница. В собранной программе ядро лежит внутри exe, .NET распаковывает его в свою папку. Берём его только оттуда:
        //  лайт-версия сначала смотрела рядом с exe, и nisland_core.dll, подложенная в «Загрузки», запустилась бы вместо нашей.
        // ------------------------------------------------------------------

        static Rust() => NativeLibrary.SetDllImportResolver(typeof(Rust).Assembly, Find);

        static IntPtr Find(string name, System.Reflection.Assembly asm, DllImportSearchPath? path)
        {
            if (name != Dll) return IntPtr.Zero;   // остальные библиотеки — обычным порядком
            static string Full(string d) => System.IO.Path.GetFullPath(d).TrimEnd('\\');
#pragma warning disable IL3000   // пустой путь как раз и значит «всё в одном файле»
            bool single = string.IsNullOrEmpty(asm.Location);
#pragma warning restore IL3000
            var near = Full(AppContext.BaseDirectory);
            var dirs = single ? (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries) : new[] { near };
            foreach (var d in dirs)
            {
                var dir = Full(d);
                if (single && dir.Equals(near, StringComparison.OrdinalIgnoreCase)) continue;
                var file = System.IO.Path.Combine(dir, Dll + ".dll");
                if (System.IO.File.Exists(file)) return NativeLibrary.Load(file);
            }
            // .NET 10 в лайт-версии папку распаковки в этом списке не сообщает (в .NET 8 сообщал), её знает только сама среда.
            // Но среда сначала смотрит рядом с exe, поэтому при файле с таким именем там не загружаем ничего — работает код C#.
            if (single && !System.IO.File.Exists(System.IO.Path.Combine(near, Dll + ".dll")) && !System.IO.File.Exists(System.IO.Path.Combine(near, Dll))
                && NativeLibrary.TryLoad(Dll, asm, DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32, out var core)) return core;
            throw new DllNotFoundException(Dll);   // не отдаём поиск системе
        }

        const CallingConvention C = CallingConvention.Cdecl;

        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern uint ni_abi();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_vibrant(uint* px, int len, double sat, double lift);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_bend(uint* src, int sw, int sh, uint* dst, int w, int h, Lens* p);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_drop(Drop* state, float dt, uint* film, int fw, int fh, uint* px, int w, int h);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern IntPtr ni_show_new(uint seed);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern void ni_show_free(IntPtr show);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_show_kind(byte* name, int len);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_show_frame(IntPtr show, uint* px, int w, int h, Cue* cue, float* bands, float* peaks, float* wave, uint* lut);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_post(uint* px, uint* dst, int w, int h, Post* p);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_scene(uint* px, int w, int h, Scenery.Sheet* sheets, int count, uint* colors, int ncolors, int fade);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_sky(uint* px, int w, int h, Sky* sky);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_live(uint* px, int w, int h, Live* live);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_mascot(uint* px, int w, int h, Pose* pose, Bit* bits, int count);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_mascot_same(Pose* drawn, Pose* next);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_dance(Step* step, Pose* pose);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern IntPtr ni_ear_new();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern void ni_ear_free(IntPtr ear);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_ear_reset(IntPtr ear);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_ear_push(IntPtr ear, float* x, int n, int rate);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_ear_hear(IntPtr ear, float* bands, float level, float bpm, float dt, int hint, int genre, Heard* heard);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_parts(byte* full, int n, float seconds, byte* map);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_samples(byte* data, int frames, int ch, int block, int kind, float* ring, int n, int pos);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_spectrum(float* x, int n, int* lo, int* hi, double* tilt, int bands, float* raw, double* energy);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_shrink_flip(byte* src, int sw, int sh, int stride, byte* dst, int dw, int dh);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_procs(int what, ushort* text, int cap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern IntPtr ni_tree(ushort* roots, int len, long min, uint skip, long* progress);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_tree_ask(IntPtr tree, int what, int id, int top, long* progress, ushort* text, int cap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern void ni_tree_free(IntPtr tree);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        static extern int ni_dir_size(ushort* path, int len, uint skip, int real, int maxMs, Total* total);
    }
}
