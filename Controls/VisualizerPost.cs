using System;

namespace NIsland.Controls
{
    /// <summary>После рисунка: зеркало, вспышка, развёртка, фон и мягкие края (native/src/post.rs).</summary>
    public partial class Visualizer
    {
        uint[] Post()
        {
            if (!Soft) return Post(St.VizBg ?? "none");
            var made = Post("none");
            if (_out == null || _out.Length != _px.Length) _out = new uint[_px.Length];
            Melt(made, St.VizBg ?? "none");
            return _out;
        }

        byte[] _edge, _pool;
        int _edgeW, _edgeH;

        /// <summary>Края рисунка тают, а фон — мягкое пятно без углов.</summary>
        void Melt(uint[] src, string bg)
        {
            int w = _w, h = _h;
            if (_edge == null || _edgeW != w || _edgeH != h)
            {
                (_edge, _pool, _edgeW, _edgeH) = (new byte[w * h], new byte[w * h], w, h);
                static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double u = Math.Abs(x + 0.5 - w / 2.0) / (w / 2.0), v = Math.Abs(y + 0.5 - h / 2.0) / (h / 2.0);
                        _edge[y * w + x] = (byte)(255 * Ease((1 - Math.Pow(Math.Pow(u, 5) + Math.Pow(v, 5), 0.2)) / 0.30));
                        _pool[y * w + x] = (byte)(255 * Ease(1.25 * (1 - Math.Pow(Math.Pow(u, 2.4) + Math.Pow(v, 2.4), 1 / 2.4))));
                    }
            }
            uint back = bg == "art" ? (uint)(Ground.R << 16 | Ground.G << 8 | Ground.B) : 0x0A0A0Fu;
            uint thick = bg == "none" ? 0u : bg == "art" ? 215u : 165u;
            if (!Core.Rust.Melt(src, _out, _edge, _pool, back, thick)) MeltSlow(src, _out, _edge, _pool, back, thick);
        }

        internal static void MeltSlow(uint[] src, uint[] dst, byte[] edge, byte[] pool, uint back, uint thick)
        {
            uint br = back >> 16 & 255, bg2 = back >> 8 & 255, bb = back & 255;
            for (int i = 0; i < src.Length; i++)
            {
                uint p = src[i], e = edge[i];
                uint a = (p >> 24) * e / 255, r = (p >> 16 & 255) * e / 255, g = (p >> 8 & 255) * e / 255, b = (p & 255) * e / 255;
                if (thick > 0)
                {
                    uint k = pool[i] * thick / 255 * (255 - a) / 255;   // сколько фона видно под рисунком
                    a += k; r += br * k / 255; g += bg2 * k / 255; b += bb * k / 255;
                }
                dst[i] = Math.Min(a, 255) << 24 | Math.Min(r, 255) << 16 | Math.Min(g, 255) << 8 | Math.Min(b, 255);
            }
        }

        uint[] Post(string bg)
        {
            bool mirror = St.VizMirror, scan = _style == "crt";   // сияние добавляет сам рисунок
            double flash = St.VizBeatFlash ? Math.Max(0, 1 - _sinceBeat / 0.15) * Math.Clamp(St.VizBeatFx, 0, 200) / 100.0 : 0;
            if (!mirror && bg == "none" && flash <= 0 && !scan) return _px;
            if (_out == null || _out.Length != _px.Length) _out = new uint[_px.Length];
            int w = _w, h = _h;
            uint bgc = bg == "art" ? (uint)(Ground.R << 16 | Ground.G << 8 | Ground.B) : 0x0A0A0Fu;
            if (Core.Rust.Finish(_px, _out, w, h, new Core.Rust.Post
                {
                    Glow = 0, Mirror = mirror ? 1 : 0, Flash = flash > 0 ? (int)(flash * 46) : 0,
                    Scan = scan ? 1 : 0, Back = bg == "none" ? 0 : bg == "vignette" ? 2 : 1, Color = bgc,
                })) return _out;
            return _px;
        }
    }
}
