using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using NIsland.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace NIsland.Services
{
    /// <summary>
    /// Игры и программы, которые рисуют всё сами, не рассказывают Windows о своих кнопках. Надписи в них читаем с экрана встроенным распознаванием:
    /// оно работает на этом ПК, без интернета, и даёт номера и места любой модели — даже той, что не видит картинок.
    /// </summary>
    public static partial class Sight
    {
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int max);
        [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);

        /// <summary>Где сейчас окна самого помощника: в играх они видны на снимке, и читать собственные подсказки не нужно.</summary>
        internal static Func<List<Rectangle>> Ours = () => new();

        internal static string PathOf(uint pid)
        {
            var h = OpenProcess(0x1000 /*limited query*/, false, pid);
            if (h == IntPtr.Zero) return "";
            try { var sb = new StringBuilder(1024); uint n = 1024; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : ""; }
            finally { CloseHandle(h); }
        }
        static string TitleOf(IntPtr h) { var sb = new StringBuilder(300); GetWindowTextW(h, sb, 300); return sb.ToString(); }

        /// <summary>Windows сама ведёт список игр, которые запускались на этом ПК (для игровой панели).</summary>
        static readonly Lazy<HashSet<string>> Played = new(() =>
        {
            var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var root = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
                foreach (var k in root?.GetSubKeyNames() ?? Array.Empty<string>()) { using var c = root.OpenSubKey(k); if (c?.GetValue("MatchedExeFullPath") is string p) all.Add(p); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            return all;
        });

        /// <summary>Название игры по её файлу; null — это не игра.</summary>
        internal static string GameName(string path, string title)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var exe = Path.GetFileNameWithoutExtension(path);
            if (Regex.IsMatch(exe, @"^(chrome|msedge|firefox|opera|brave|vivaldi|browser|steam|steamwebhelper|epicgameslauncher|riotclient\w*|battle\.net|discord|obs64|explorer|code|devenv|unity|unityhub|unrealeditor|blender)$", RegexOptions.IgnoreCase)) return null;
            bool known = Played.Value.Contains(path) || Regex.IsMatch(path, @"\\(steamapps\\common|Epic Games|Riot Games|GOG Galaxy\\Games|GOG Games|XboxGames|Ubisoft Game Launcher\\games|EA Games|Battle\.net\\Games|Rockstar Games|Wargaming\.net|\.minecraft|Roblox)\\", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(exe, "^(javaw|minecraft.*)$", RegexOptions.IgnoreCase) && (title ?? "").Contains("Minecraft", StringComparison.OrdinalIgnoreCase);
            if (!known) return null;
            if (!string.IsNullOrWhiteSpace(title)) return title.Trim();
            try { if (FileVersionInfo.GetVersionInfo(path).ProductName is { Length: > 1 } n) return n; } catch (FileNotFoundException) { }
            return exe;
        }

        /// <summary>Игра в активном окне: в неё помощник ничего не нажимает.</summary>
        internal static string GameOnTop()
        {
            var h = GetForegroundWindow();
            GetWindowThreadProcessId(h, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return null;
            // окно, где Windows видит кнопки, игрой не считаем, даже если оно в её списке
            return GameName(PathOf(pid), TitleOf(h)) is { } g && !(Last is { Game: null } l && l.Handle == h) ? g : null;
        }

        /// <summary>Игра заняла экран целиком: нарисованное поверх неё не видно.</summary>
        internal static bool Exclusive => SHQueryUserNotificationState(out int s) == 0 && s == 3;

        /// <summary>Дополняет вид окна надписями, прочитанными с экрана.</summary>
        static void ReadScreen(View v)
        {
            var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
            if (r.Width < 60 || r.Height < 40) return;
            List<(string Text, Rectangle Box)> lines;
            try
            {
                using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                v.Px = Pixels(bmp);
                lines = Read(bmp);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or COMException or ArgumentException) { Log.Info("ocr: " + e.Message); return; }
            var ours = Ours();
            var known = v.Items.Where(i => (long)i.Box.Width * i.Box.Height < (long)r.Width * r.Height * 4 / 10).Select(i => i.Box).ToList();
            var text = new StringBuilder(v.Reading);
            foreach (var (t, b) in lines)
            {
                var box = b; box.Offset(r.Location);
                var mid = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                if (ours.Any(o => o.Contains(mid)) || known.Any(k => k.Contains(mid))) continue;
                // длинные строки — это текст, а не то, на что нажимают
                if (t.Length > 60) { if (text.Length < 5000) text.Append(t).Append('\n'); continue; }
                if (v.Items.Count >= 260) break;
                v.Items.Add(new Item { Id = v.Items.Count + 1, Name = t, Kind = "надпись", Box = box, Enabled = true });
            }
            // значки: у холстов и игр кнопки часто вовсе без надписей
            if (v.Game == null)
                foreach (var icon in Rust.Icons(v.Px, r.Width, r.Height))
                {
                    if (v.Items.Count >= 260) break;
                    var box = icon; box.Offset(r.Location); var mid = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                    if (ours.Any(o => o.Contains(mid)) || known.Any(k => k.Contains(mid)) || lines.Any(l => { var t = l.Box; t.Offset(r.Location); t.Inflate(4, 3); return t.IntersectsWith(box); })) continue;
                    var frame = icon; frame.Inflate(2, 2);
                    if (Sign(v.Px, r.Width, r.Height, frame) is { } sign) v.Items.Add(new Item { Id = v.Items.Count + 1, Name = "", Hint = "значок «" + sign + "»", Kind = "значок", Box = box, Enabled = true });
                }
            v.Reading = text.ToString();
            v.Read = lines.Count > 0;
        }

        static readonly Lazy<OcrEngine[]> Engines = new(() =>
        {
            var ui = System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
            var want = new[] { "ru", "uk", ui, "en" };
            return OcrEngine.AvailableRecognizerLanguages.GroupBy(l => l.LanguageTag.Split('-')[0].ToLowerInvariant()).Where(g => want.Contains(g.Key)).OrderBy(g => g.Key == "en" ? 1 : 0).Take(3)
                .Select(g => OcrEngine.TryCreateFromLanguage(g.First())).Where(e => e != null).ToArray();
        });

        /// <summary>Строки с их местом. Каждый язык распознаёт свой движок; где прочли по-разному, берём более похожее на слова.</summary>
        internal static List<(string Text, Rectangle Box)> Read(Bitmap src)
        {
            if (Engines.Value.Length == 0) return new();
            // мелкий текст читается заметно точнее, если увеличить
            double k = Math.Clamp(2800.0 / src.Width, 1, 2);
            k = Math.Min(k, (double)OcrEngine.MaxImageDimension / Math.Max(src.Width, src.Height));
            int w = (int)(src.Width * k), h = (int)(src.Height * k);
            byte[] px;
            using (var big = Math.Abs(k - 1) < 0.1 ? (Bitmap)src.Clone() : new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                if (big.Width != src.Width) { using var g = Graphics.FromImage(big); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed; g.DrawImage(src, 0, 0, w, h); }
                else { w = src.Width; h = src.Height; k = 1; }
                var a = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                px = new byte[w * h * 4];
                try { Marshal.Copy(a.Scan0, px, 0, px.Length); } finally { big.UnlockBits(a); }
            }
            var all = Task.WhenAll(Engines.Value.Select(e => Task.Run(async () =>
            {
                using var soft = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
                return Split(await e.RecognizeAsync(soft), k);
            }))).GetAwaiter().GetResult();
            var res = all[0];
            foreach (var more in all.Skip(1))
                foreach (var line in more)
                {
                    var same = res.Where(x => Over(x.Box, line.Box) > 0.5).ToList();
                    if (same.Count == 0) { if (Word(line.Text) > 0.6) res.Add(line); continue; }
                    // латиницу английский движок читает лучше, кириллицу — свой; спорное решает разборчивость
                    double gain = same.TrueForAll(x => !x.Text.Any(c => c is >= '\u0400' and <= '\u04FF')) ? -0.05 : 0.04;
                    if (Word(line.Text) <= same.Max(x => Word(x.Text)) + gain) continue;
                    res.RemoveAll(same.Contains); res.Add(line);
                }
            return res.Where(x => x.Text.Count(char.IsLetterOrDigit) >= 2).OrderBy(x => x.Box.Y / 12).ThenBy(x => x.Box.X).ToList();
        }

        static double Over(Rectangle a, Rectangle b) { var i = Rectangle.Intersect(a, b); return i.IsEmpty ? 0 : (double)i.Width * i.Height / Math.Max(1, Math.Min((long)a.Width * a.Height, (long)b.Width * b.Height)); }

        /// <summary>Два пункта меню рядом распознаются одной строкой — делим по широкому промежутку.</summary>
        static List<(string Text, Rectangle Box)> Split(OcrResult r, double k)
        {
            var res = new List<(string Text, Rectangle Box)>();
            foreach (var line in r.Lines)
            {
                var part = new List<OcrWord>();
                void Flush()
                {
                    if (part.Count == 0) return;
                    double l = part.Min(x => x.BoundingRect.Left), t = part.Min(x => x.BoundingRect.Top), rr = part.Max(x => x.BoundingRect.Right), b = part.Max(x => x.BoundingRect.Bottom);
                    res.Add((string.Join(' ', part.Select(x => x.Text)), Rectangle.FromLTRB((int)(l / k), (int)(t / k), (int)Math.Ceiling(rr / k), (int)Math.Ceiling(b / k))));
                    part.Clear();
                }
                foreach (var x in line.Words)
                {
                    if (part.Count > 0 && x.BoundingRect.Left - part[^1].BoundingRect.Right > 1.5 * Math.Max(x.BoundingRect.Height, part[^1].BoundingRect.Height)) Flush();
                    part.Add(x);
                }
                Flush();
            }
            return res;
        }

        /// <summary>Насколько прочитанное похоже на слова: движок чужого языка выдаёт смесь алфавитов и ЗаГЛавные посередине.</summary>
        internal static double Word(string text)
        {
            double sum = 0; int n = 0;
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var s = word.Trim('.', ',', ':', ';', '!', '?', '(', ')', '«', '»', '"', '-', '…');
                if (s == "") continue;
                int cyr = s.Count(c => c is >= '\u0400' and <= '\u04FF'), lat = s.Count(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'), dig = s.Count(char.IsDigit);
                double q = cyr > 0 && lat > 0 ? 0.15 : cyr + lat == 0 ? dig > 0 ? 0.75 : 0.2 : dig > 0 && dig < s.Length && !Regex.IsMatch(s, @"^\p{L}+\d+$|^\d+\p{L}+$") ? 0.4 : 1;
                if (q == 1 && Regex.IsMatch(s, @"\p{Ll}\p{Lu}")) q = 0.55;
                if (q == 1 && s.Length >= 4 && !Regex.IsMatch(s, "[aeiouyаеёиоуыэюяіїє]", RegexOptions.IgnoreCase)) q = 0.5;
                int weight = Math.Max(1, cyr + lat + dig);
                sum += q * weight; n += weight;
            }
            return n == 0 ? 0 : sum / n;
        }
    }
}
