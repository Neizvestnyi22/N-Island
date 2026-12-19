using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using global::Windows.Media.Core;
using global::Windows.Media.MediaProperties;
using global::Windows.Media.Transcoding;
using global::Windows.Storage;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Короткое видео экрана в MP4 (H.264) средствами самой Windows, без сторонних программ:
    /// кадры снимаются по требованию кодировщика, поэтому в памяти лежит один кадр, а не всё видео.
    /// </summary>
    public static class ScreenRecorder
    {
        public const int MaxSeconds = 60;
        static int _busy;

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT pt; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

        public static bool Busy => _busy != 0;

        /// <summary>Записать экран (0 — весь рабочий стол, 1… — монитор) в файл. null — успех, иначе причина отказа.</summary>
        public static async Task<string> Record(int screen, int seconds, string path, int fps = 12, int maxWidth = 1280, CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return "Запись уже идёт";
            try
            {
                seconds = Math.Clamp(seconds, 2, MaxSeconds); fps = Math.Clamp(fps, 5, 20);
                var all = System.Windows.Forms.Screen.AllScreens;
                var src = screen >= 1 && screen <= all.Length ? all[screen - 1].Bounds : all.Length > 1 ? System.Windows.Forms.Screen.PrimaryScreen.Bounds : System.Windows.Forms.SystemInformation.VirtualScreen;
                double k = Math.Min(1, maxWidth / (double)src.Width);
                int w = Math.Max(64, (int)(src.Width * k) / 2 * 2), h = Math.Max(64, (int)(src.Height * k) / 2 * 2);   // H.264 требует чётных сторон

                var vp = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)w, (uint)h);
                vp.FrameRate.Numerator = (uint)fps; vp.FrameRate.Denominator = 1;
                var mss = new MediaStreamSource(new VideoStreamDescriptor(vp)) { BufferTime = TimeSpan.Zero, Duration = TimeSpan.FromSeconds(seconds), IsLive = false };

                using var full = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppRgb);
                using var small = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                var buf = new byte[w * h * 4];
                int frame = 0;
                var clock = new System.Diagnostics.Stopwatch();   // пойдёт с первого кадра: кодировщик сам разгоняется до двух секунд
                Exception failed = null;

                void Grab()
                {
                    using (var g = Graphics.FromImage(full))
                    {
                        g.CopyFromScreen(src.Left, src.Top, 0, 0, src.Size);
                        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
                        if (GetCursorInfo(ref ci) && (ci.flags & 1) != 0)
                        {
                            var hdc = g.GetHdc();
                            try { DrawIconEx(hdc, ci.pt.X - src.Left - 4, ci.pt.Y - src.Top - 4, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3); } finally { g.ReleaseHdc(hdc); }
                        }
                    }
                    var fd = full.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try { if (Core.Rust.ShrinkFlip(fd.Scan0, src.Width, src.Height, fd.Stride, buf, w, h)) return; }
                    finally { full.UnlockBits(fd); }
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                        g.DrawImage(full, new Rectangle(0, 0, w, h));
                    }
                    var d = small.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try { for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, buf, (h - 1 - y) * w * 4, w * 4); /* кодировщик ждёт строки снизу вверх */ }
                    finally { small.UnlockBits(d); }
                }

                mss.Starting += (_, a) => a.Request.SetActualStartPosition(TimeSpan.Zero);
                mss.SampleRequested += (src0, a) =>
                {
                    if (frame >= seconds * fps || ct.IsCancellationRequested || failed != null) { a.Request.Sample = null; return; }
                    var def = a.Request.GetDeferral();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            if (!clock.IsRunning) clock.Start();
                            var due = TimeSpan.FromSeconds(frame / (double)fps);
                            var wait = due - clock.Elapsed;
                            if (wait > TimeSpan.Zero) await Task.Delay(wait);
                            Grab();
                            // время кадра — по часам: если ноутбук не успевает, видео не ускоряется
                            var at = clock.Elapsed > due + TimeSpan.FromSeconds(1.0 / fps) ? clock.Elapsed : due;
                            frame = Math.Max(frame + 1, (int)(at.TotalSeconds * fps) + 1);
                            var s = MediaStreamSample.CreateFromBuffer(buf.ToArray().AsBuffer(), at);
                            s.Duration = TimeSpan.FromSeconds(1.0 / fps); s.KeyFrame = true;
                            a.Request.Sample = s;
                        }
                        catch (Exception e) { failed = e; a.Request.Sample = null; }
                        finally { def.Complete(); }
                    });
                };

                var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
                profile.Audio = null;
                profile.Video.Width = (uint)w; profile.Video.Height = (uint)h;
                profile.Video.FrameRate.Numerator = (uint)fps; profile.Video.FrameRate.Denominator = 1;
                profile.Video.Bitrate = (uint)Math.Clamp(w * h * fps / 6, 600_000, 4_000_000);

                var dir = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path));
                var file = await dir.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
                using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    var tr = new MediaTranscoder { HardwareAccelerationEnabled = true };
                    var prep = await tr.PrepareMediaStreamSourceTranscodeAsync(mss, stream, profile);
                    if (!prep.CanTranscode) return "Windows не смогла начать запись: " + prep.FailureReason;
                    await prep.TranscodeAsync();
                }
                return failed != null ? failed.Message : new FileInfo(path).Length > 0 ? null : "Видео получилось пустым";
            }
            catch (Exception e) { Log.Info("screen recorder: " + e.Message); return e.Message; }
            finally { _busy = 0; }
        }
    }
}
