using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace NIsland.Core
{
    // Чат, голос и Slipstream: разбор ответа, поиск, речь в звуке, изменения на экране. Без ядра каждая функция честно отвечает «не умею»
    public static unsafe partial class Rust
    {
        [StructLayout(LayoutKind.Sequential)] public struct Voice { public float Level; public int Speaking, Quiet; }
        [StructLayout(LayoutKind.Sequential)] public struct Sound { public float Seconds, Db, Silence, Speech, Music, Bpm, Beat; }

        /// <summary>Следит, когда человек говорит. Звук — моно 16 кГц.</summary>
        public sealed class Vad : IDisposable
        {
            IntPtr _p;
            public Vad() { if (On) _p = ni_vad_new(); }
            public bool Push(short[] x, int n, out Voice v)
            {
                v = default;
                if (_p == IntPtr.Zero || n < 0 || n > x.Length) return false;
                fixed (short* f = x) fixed (Voice* o = &v) return ni_vad_push(_p, f, n, o) == 1;
            }
            public void Dispose()
            {
                var p = System.Threading.Interlocked.Exchange(ref _p, IntPtr.Zero);
                if (p != IntPtr.Zero) ni_vad_free(p);
                GC.SuppressFinalize(this);
            }
            ~Vad() => Dispose();
        }

        public static bool Describe(short[] x, out Sound s)
        {
            s = default;
            if (!On || x.Length == 0) return false;
            fixed (short* f = x) fixed (Sound* o = &s) return ni_sound(f, x.Length, o) == 1;
        }

        /// <summary>Насколько каждый текст подходит к запросу, 0…1. Понимает окончания, опечатки и русскую запись английских названий.</summary>
        public static float[] Seek(string query, IReadOnlyList<string> texts)
        {
            var res = new float[texts.Count];
            if (texts.Count == 0 || string.IsNullOrWhiteSpace(query)) return res;
            if (On)
            {
                var q = Encoding.UTF8.GetBytes(query.Length > 1000 ? query[..1000] : query);
                var t = Encoding.UTF8.GetBytes(string.Join("\0", texts.Select(x => (x ?? "").Replace('\0', ' '))) + "\0");
                fixed (byte* a = q, b = t) fixed (float* o = res) if (ni_seek(a, q.Length, b, t.Length, o, res.Length) == 1) return res;
            }
            for (int i = 0; i < res.Length; i++) res[i] = texts[i]?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true ? 0.9f : 0;
            return res;
        }

        /// <summary>Лучшее совпадение или −1, если ничего похожего.</summary>
        public static int Best(string query, IReadOnlyList<string> texts, float least = 0.6f)
        {
            var s = Seek(query, texts);
            int best = -1;
            for (int i = 0; i < s.Length; i++) if (s[i] >= least && (best < 0 || s[i] > s[best])) best = i;
            return best;
        }

        /// <summary>Быстрый поиск: оценка каждого названия 0…100 (native/src/find.rs); null — ядра нет.</summary>
        public static float[] Find(string query, IReadOnlyList<string> names, bool typos)
        {
            if (!On) return null;
            var res = new float[names.Count];
            var q = Encoding.UTF8.GetBytes(query.Length > 1000 ? query[..1000] : query);
            var t = Encoding.UTF8.GetBytes(string.Join("\0", names.Select(x => (x ?? "").Replace('\0', ' '))) + "\0");
            fixed (byte* a = q, b = t) fixed (float* o = res) return res.Length == 0 || ni_find(a, q.Length, b, t.Length, o, res.Length, typos ? 1 : 0) == 1 ? res : null;
        }

        /// <summary>Та ли это песня: оценка 0…100 и верны ли отметки времени (native/src/song.rs); null — ядра нет.</summary>
        public static (double Score, bool Synced)? Song(string title, string artist, double dur, string gotTitle, string gotArtist, double gotDur)
        {
            var o = stackalloc double[3];
            return Song(o, dur, gotDur, title, artist, gotTitle, gotArtist) ? (o[0], o[1] > 0) : null;
        }

        /// <summary>Похожесть двух названий или имён, 0…1; null — ядра нет.</summary>
        public static double? Like(string a, string b)
        {
            var o = stackalloc double[3];
            return Song(o, 0, 0, a, b) ? o[2] : null;
        }

        static bool Song(double* o, double dur, double got, params string[] parts)
        {
            if (!On) return false;
            var t = Encoding.UTF8.GetBytes(string.Join('\0', parts.Select(x => (x ?? "").Replace('\0', ' '))));
            fixed (byte* p = t) return ni_song(p, t.Length, dur, got, o) == 1;
        }

        /// <summary>Размытие небольшой картинки на месте (0x00RRGGBB); vivid > 0 — ещё и насыщенность.</summary>
        public static bool Soft(int[] px, int w, int h, int r, int passes, double vivid)
        {
            if (!On || (long)w * h != px.Length) return false;
            fixed (int* p = px) return ni_soft((uint*)p, w, h, r, passes, vivid) == 1;
        }

        /// <summary>Тающие края рисунка плеера и пятно фона под ним.</summary>
        public static bool Melt(uint[] src, uint[] dst, byte[] edge, byte[] pool, uint back, uint thick)
        {
            if (!On || dst.Length < src.Length || edge.Length < src.Length || pool.Length < src.Length) return false;
            fixed (uint* s = src, d = dst) fixed (byte* e = edge, q = pool) return ni_melt(s, d, e, q, src.Length, back, thick) == 1;
        }

        /// <summary>Markdown → метки (см. native/src/md.rs); null — ядра нет.</summary>
        public static string Markdown(string text) => Turn(text, -1);

        /// <summary>Числа, время и знаки словами — для чтения вслух.</summary>
        public static string Spoken(string text, string lang) => Turn(text, lang switch { "uk" => 1, "en" => 2, _ => 0 });

        static string Turn(string text, int lang)
        {
            if (!On) return null;
            var a = Encoding.UTF8.GetBytes(text ?? "");
            var o = new byte[a.Length * 2 + 256];
            for (int i = 0; i < 2; i++)
            {
                int n;
                fixed (byte* p = a.Length == 0 ? new byte[1] : a, q = o) n = lang < 0 ? ni_md(p, a.Length, q, o.Length) : ni_say(lang, p, a.Length, q, o.Length);
                if (n < 0) return null;
                if (n <= o.Length) return Encoding.UTF8.GetString(o, 0, n);
                o = new byte[n];
            }
            return null;
        }

        /// <summary>Доля изменившегося экрана и где именно; −1 — сравнить нельзя.</summary>
        public static float Diff(byte[] a, byte[] b, int w, int h, int[] rect)
        {
            if (!On || w <= 0 || h <= 0 || a.Length < w * h * 4 || b.Length < w * h * 4 || rect.Length < 4) return -1;
            fixed (byte* p = a, q = b) fixed (int* r = rect) return ni_diff(p, q, w, h, r);
        }

        /// <summary>Живая линия «от руки»; без библиотеки — та же линия, но ровная.</summary>
        public static float[] Hand(float[] pts, bool closed, float rough, uint seed) => Sketch(0, pts, closed, rough, 0, seed) ?? pts;
        /// <summary>Штриховка внутри контуров (разделены NaN): точки парами. Без библиотеки — пусто, тогда рисуем сплошной заливкой.</summary>
        public static float[] Hatch(float[] rings, float gap, float angle) => Sketch(1, rings, true, gap, angle, 0) ?? Array.Empty<float>();
        static float[] Sketch(int mode, float[] pts, bool closed, float a, float b, uint seed)
        {
            if (!On || pts.Length < 4) return null;
            var to = new float[20_000]; int n;
            fixed (float* p = pts, q = to) n = ni_sketch(mode, p, pts.Length / 2, closed ? 1 : 0, a, b, seed, q, to.Length / 2);
            return n < 0 || n * 2 > to.Length ? null : to[..(n * 2)];
        }

        public const int IconSize = 24 * 24;
        /// <summary>Небольшие отдельные предметы на картинке — вероятные значки.</summary>
        public static System.Drawing.Rectangle[] Icons(byte[] px, int w, int h)
        {
            if (!On || w <= 0 || h <= 0 || px.Length < w * h * 4) return Array.Empty<System.Drawing.Rectangle>();
            const int most = 400; var r = new int[most * 4]; int n;
            fixed (byte* p = px) fixed (int* q = r) n = ni_icons(p, w, h, q, most);
            var res = new System.Drawing.Rectangle[Math.Clamp(n, 0, most)];
            for (int i = 0; i < res.Length; i++) res[i] = new(r[i * 4], r[i * 4 + 1], r[i * 4 + 2], r[i * 4 + 3]);
            return res;
        }
        /// <summary>Рисунок значка в рамке для сравнения с образцами.</summary>
        public static bool Mask(byte[] px, int w, int h, System.Drawing.Rectangle r, byte[] to)
        {
            if (!On || w <= 0 || h <= 0 || px.Length < w * h * 4 || to.Length < IconSize) return false;
            int* q = stackalloc int[] { r.X, r.Y, r.Width, r.Height };
            fixed (byte* p = px, o = to) return ni_mask(p, w, h, q, o) == 1;
        }
        public static int Alike(byte[] m, byte[] all, int n, out float score)
        {
            score = 0; float s = 0; int at = -1;
            if (On && m.Length >= IconSize && n > 0 && all.Length >= n * IconSize) fixed (byte* p = m, q = all) at = ni_alike(p, q, n, &s);
            score = s; return at;
        }

        /// <summary>Границы предмета под точкой на картинке; null — там пусто.</summary>
        public static System.Drawing.Rectangle? Snap(byte[] px, int w, int h, int x, int y)
        {
            if (!On || w <= 0 || h <= 0 || px.Length < w * h * 4) return null;
            int* r = stackalloc int[4];
            fixed (byte* p = px) return ni_snap(p, w, h, x, y, r) == 1 ? new System.Drawing.Rectangle(r[0], r[1], r[2], r[3]) : null;
        }

        public static bool Shrink(byte[] src, int w, int h, byte[] dst, int dw, int dh)
        {
            if (!On || w <= 0 || h <= 0 || src.Length < w * h * 4 || dst.Length < dw * dh * 4) return false;
            fixed (byte* p = src, q = dst) return ni_shrink(p, w, h, q, dw, dh) == 1;
        }

        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern IntPtr ni_vad_new();
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern void ni_vad_free(IntPtr v);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_vad_push(IntPtr v, short* x, int n, Voice* o);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_sound(short* x, int n, Sound* o);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_find(byte* q, int qn, byte* t, int n, float* o, int count, int typos);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_song(byte* t, int n, double dur, double got, double* o);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_soft(uint* px, int w, int h, int r, int passes, double vivid);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_melt(uint* s, uint* d, byte* e, byte* q, int n, uint back, uint thick);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_seek(byte* q, int qn, byte* t, int n, float* o, int count);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_md(byte* s, int n, byte* o, int cap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_snap(byte* px, int w, int h, int x, int y, int* r);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_sketch(int mode, float* pts, int n, int closed, float a, float b, uint seed, float* to, int cap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_icons(byte* px, int w, int h, int* rects, int max);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_mask(byte* px, int w, int h, int* rect, byte* to);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_alike(byte* m, byte* all, int n, float* score);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_say(int lang, byte* s, int n, byte* o, int cap);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern float ni_diff(byte* a, byte* b, int w, int h, int* rect);
        [DllImport(Dll, CallingConvention = C), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)] static extern int ni_shrink(byte* s, int w, int h, byte* d, int dw, int dh);
    }
}
