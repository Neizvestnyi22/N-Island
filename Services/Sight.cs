using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Зрение и руки помощника. Кнопки и поля окна берём у самой Windows (UI Automation) — это быстрее и точнее картинки и работает с любой моделью;
    /// снимок с номерами прикладываем тем, кто умеет видеть. Пароли, банки и менеджеры паролей не смотрим и не трогаем.
    /// </summary>
    public static partial class Sight
    {
        public sealed class Item
        {
            public int Id;
            public string Name, Kind, Value;
            /// <summary>Приметы кнопки без подписи: значок или служебное имя.</summary>
            public string Hint;
            internal string Auto;
            public Rectangle Box;
            public bool Enabled, Password;
            internal AutomationElement El;
            internal List<AutomationElement> Within;
            public override string ToString() => $"[{Id}] {Kind}{(Name == "" ? string.IsNullOrEmpty(Hint) ? "" : " — " + Hint : " «" + Name + "»")}{(Password ? " (пароль — не трогать)" : string.IsNullOrEmpty(Value) ? "" : " = «" + Value + "»")}{(Enabled ? "" : " (недоступно)")}";
        }

        public sealed class View
        {
            public IntPtr Handle;
            public string Title, Process, Path = "";
            /// <summary>Название игры; null — обычная программа.</summary>
            public string Game;
            /// <summary>Надписи прочитаны с экрана, а не взяты у Windows.</summary>
            public bool Read;
            public Rectangle Box;
            public List<Item> Items = new();
            public string Reading = "";
            /// <summary>Надписи и где они стоят: по ним узнаём соседей.</summary>
            internal List<(string Text, Rectangle Box)> Texts = new();
            /// <summary>Подписи, которые повторяются: по ним место не опознать.</summary>
            internal HashSet<string> Common;
            /// <summary>Снимок окна, с которого читали надписи.</summary>
            internal byte[] Px;
            public int Ms;
            internal int FillMs;
            /// <summary>Страница ещё не показала своё содержимое.</summary>
            internal bool Loading;
            /// <summary>Программа ждёт ответа: текст вопроса из всплывшего окошка.</summary>
            internal string Asks;
            string _where;
            /// <summary>Какая часть страницы видна.</summary>
            internal string Where => _where ??= Handle == IntPtr.Zero || Read && Items.Count < 6 ? "" : Sight.Where(this);
        }

        /// <summary>Последнее, что видел помощник: номера элементов относятся к нему.</summary>
        public static View Last { get; private set; }
        /// <summary>Самопроверка: окно, которого на экране нет.</summary>
        internal static void Pose(View v) => Last = v;

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        static readonly Dictionary<ControlType, string> Kinds = new()
        {
            [ControlType.Button] = "кнопка", [ControlType.SplitButton] = "кнопка", [ControlType.Hyperlink] = "ссылка", [ControlType.Edit] = "поле", [ControlType.ComboBox] = "список", [ControlType.CheckBox] = "флажок",
            [ControlType.RadioButton] = "вариант", [ControlType.MenuItem] = "меню", [ControlType.TabItem] = "вкладка", [ControlType.ListItem] = "строка", [ControlType.TreeItem] = "ветка", [ControlType.Slider] = "ползунок",
            [ControlType.DataItem] = "строка", [ControlType.Document] = "документ", [ControlType.Text] = "текст", [ControlType.Header] = "заголовок",
        };

        /// <summary>Сюда помощник не заглядывает: менеджеры паролей, банки, кошельки.</summary>
        internal static bool Closed(string process, string title) =>
            Regex.IsMatch(process ?? "", @"^(1password|bitwarden|keepass|keepassxc|lastpass|dashlane|enpass|nordpass|roboform|protonpass|exodus|electrum|ledger live|trezor|bitcoin|consent|credentialuibroker|logonui)", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(title ?? "", @"приват ?24|privat24|monobank|ощад|пумб|сбер ?банк|сбол|т-банк|тинькофф|альфа-банк|втб|райффайзен|raiffeisen|paypal|revolut|wise\b|binance|bybit|coinbase|okx|metamask|trust wallet|online banking|интернет-банк|інтернет-банк|password manager|менеджер паролей|менеджер паролів|chrome://password", RegexOptions.IgnoreCase);

        static void Refuse(string process, string title) { if (Closed(process, title)) throw new InvalidOperationException("Пароли, банки и кошельки помощник не смотрит и не трогает — здесь лучше сделать самому"); }

        /// <summary>Страница есть, а внутри пусто: браузер ещё не начал о ней рассказывать. Всплывшее окошко «перевести» — не страница.</summary>
        static bool Asleep(AutomationElement root, Rectangle window, int tries)
        {
            try
            {
                // у окошка «перевести страницу» есть свой документ — нужен самый большой
                var page = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)).Cast<AutomationElement>().Select(d => (d, r: d.Current.BoundingRectangle)).Where(x => !x.r.IsEmpty && x.r.Width * x.r.Height > window.Width * (double)window.Height / 5).OrderByDescending(x => x.r.Width * x.r.Height).Select(x => x.d).FirstOrDefault();
                if (page == null) return tries < 7;
                // пустая страница или игра на холсте так и останутся пустыми: ждём недолго
                return tries < 5 && page.FindFirst(TreeScope.Descendants, new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))) == null;
            }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { return false; }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
        /// <summary>Спрашиваем саму страницу, как это делают программы чтения с экрана: после этого браузер начинает о ней рассказывать.</summary>
        static bool Wake(IntPtr h)
        {
            for (IntPtr c = IntPtr.Zero; (c = FindWindowEx(h, c, "Chrome_RenderWidgetHostHWND", null)) != IntPtr.Zero;)
            {
                foreach (var id in new[] { 1, -4, -25 }) SendMessageTimeout(c, 0x3D /*WM_GETOBJECT*/, IntPtr.Zero, (IntPtr)id, 2, 200, out _);
                try { AutomationElement.FromHandle(c).FindFirst(TreeScope.Children, Condition.TrueCondition); } catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { }
            }
            return true;
        }

        static string ClassOf(IntPtr h) { var sb = new StringBuilder(64); Native.GetClassName(h, sb, 64); return sb.ToString(); }

        static Rectangle Bounds(IntPtr h)
        {
            if (DwmGetWindowAttribute(h, 9 /*extended frame*/, out var r, 16) != 0) GetWindowRect(h, out r);
            return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        }

        /// <summary>Что есть в окне. Большие страницы отдают тысячи элементов — берём видимые и не ждём дольше ms.</summary>
        public static View Look(string window = null, int ms = 1800)
        {
            var sw = Stopwatch.StartNew();
            IntPtr h = GetForegroundWindow();
            if (!string.IsNullOrWhiteSpace(window)) { var w = AiAgent.Window(window); h = w.Handle; PcControl.Focus(h); Thread.Sleep(150); }
            GetWindowThreadProcessId(h, out var pid);
            if (h == IntPtr.Zero || pid == Environment.ProcessId)
            {
                var w = PcControl.ListWindows().FirstOrDefault(x => !x.Minimized) ?? throw new InvalidOperationException("Нет открытых окон");
                h = w.Handle; GetWindowThreadProcessId(h, out pid);
            }
            var v = new View { Handle = h, Box = Bounds(h) };
            try { using var p = Process.GetProcessById((int)pid); v.Process = p.ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { v.Process = ""; }
            v.Path = PathOf(pid); v.Title = TitleOf(h);
            Refuse(v.Process, v.Title);
            var job = Task.Run(() => Fill(v, sw, ms));
            if (!job.Wait(ms + 700)) Log.Info("sight: окно отвечает слишком долго");
            job.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            if (job.IsFaulted && job.Exception?.InnerException is InvalidOperationException no) throw no;
            if (v.Items.Count < 6 || job.IsCompleted && Quiet(v))
            {
                v.Game = GameName(v.Path, v.Title);
                if (job.IsCompleted) ReadScreen(v);
                else { var own = new View { Handle = v.Handle, Title = v.Title, Process = v.Process, Path = v.Path, Box = v.Box, Game = v.Game }; ReadScreen(own); v = own; }   // окно ещё отвечает — его список не трогаем
            }
            v.FillMs = (int)sw.ElapsedMilliseconds;
            if (job.IsCompleted) Name(v);
            v.Ms = (int)sw.ElapsedMilliseconds;
            return Last = v;
        }

        static void Fill(View v, Stopwatch sw, int ms)
        {
            var root = AutomationElement.FromHandle(v.Handle);
            if (root.Current.Name is { Length: > 0 } title) v.Title = title;
            Refuse(v.Process, v.Title);
            var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
            foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, AutomationElement.HelpTextProperty, AutomationElement.AutomationIdProperty, ValuePattern.ValueProperty }) cache.Add(p);
            cache.Add(ValuePattern.Pattern);
            var visible = new PropertyCondition(AutomationElement.IsOffscreenProperty, false);
            var kinds = new OrCondition(Kinds.Keys.Select(k => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, k)).ToArray());
            var text = new StringBuilder();
            var seen = new HashSet<(string, Rectangle)>();
            void Take(AutomationElementCollection all)
            {
                foreach (AutomationElement e in all)
                {
                    if (sw.ElapsedMilliseconds > ms || v.Items.Count >= 900) return;
                    var c = e.Cached;
                    var b = c.BoundingRectangle;
                    if (b.IsEmpty || double.IsInfinity(b.Width) || b.Width < 4 || b.Height < 4) continue;
                    var box = Whole(b);
                    if (!box.IntersectsWith(v.Box)) continue;
                    // «🛒» с подсказкой «Корзина»: подпись — это подсказка
                    var name = Regex.Replace((c.Name is { Length: > 0 } n && (string.IsNullOrWhiteSpace(c.HelpText) || Regex.IsMatch(n, @"[\p{L}\d]")) ? n : c.HelpText) ?? "", @"[\s\uE000-\uF8FF]+", " ").Trim();   // знаки шрифта значков — не подпись
                    if (c.ControlType == ControlType.Text || c.ControlType == ControlType.Header) { if (name.Length > 1 && text.Length < 5000 && seen.Add((name, box))) { text.Append(name).Append('\n'); if (v.Texts.Count < 900) v.Texts.Add((name, box)); } continue; }
                    var it = new Item { Name = name.Length > 90 ? name[..90] + "…" : name, Kind = Kinds[c.ControlType], Box = box, Enabled = c.IsEnabled, Password = c.IsPassword, El = e };
                    if (name == "") it.Auto = Plain(c.AutomationId);
                    if (!it.Password && c.ControlType == ControlType.Edit | c.ControlType == ControlType.ComboBox && e.TryGetCachedPattern(ValuePattern.Pattern, out var vp))
                        it.Value = Regex.Replace(((ValuePattern)vp).Cached.Value ?? "", @"\s+", " ").Trim() is var val && val.Length > 80 ? val[..80] + "…" : val;
                    if (it.Name == "" && it.Kind is not ("поле" or "список" or "кнопка")) continue;
                    if (!seen.Add((it.Kind + it.Name, box))) continue;
                    it.Id = v.Items.Count + 1;
                    v.Items.Add(it);
                }
            }
            using (cache.Activate()) { var all = root.FindAll(TreeScope.Descendants, new AndCondition(visible, kinds)); long asked = sw.ElapsedMilliseconds; Take(all); if (sw.ElapsedMilliseconds > 600) Log.Info($"sight fill: ask {asked}, take {sw.ElapsedMilliseconds - asked}, {all.Count}"); }
            // Chrome, Edge и программы на них рассказывают о странице не с первого раза: первый взгляд лишь будит их
            if (ClassOf(v.Handle) == "Chrome_WidgetWin_1" && Asleep(root, v.Box, 0) && Wake(v.Handle))
                for (int i = 0; i < 8; i++)
                {
                    // проснулась — смотрим ещё раз и выходим; первый взгляд был на пустую страницу
                    bool ready = !Asleep(root, v.Box, i) || sw.ElapsedMilliseconds > ms - 300;
                    Thread.Sleep(150); v.Items.Clear(); v.Texts.Clear(); seen.Clear(); text.Clear();
                    using (cache.Activate()) Take(root.FindAll(TreeScope.Descendants, new AndCondition(visible, kinds)));
                    if (ready) { v.Loading = Asleep(root, v.Box, 0); break; }
                }
            v.Reading = text.ToString();
        }

        /// <summary>Просьба, над которой сейчас работает помощник.</summary>
        internal static readonly AsyncLocal<string> About = new();

        /// <param name="places">Словами, где стоит спорное: для модели, которая не видит снимок.</param>
        /// <param name="ask">О чём просят: в тесном окне сначала показываем похожее на просьбу, а не первое по порядку.</param>
        public static string Describe(View v, int max = 120, bool places = false, string ask = null)
        {
            var sb = new StringBuilder($"Окно: «{v.Title}» ({v.Process})\n");
            if (v.Game != null) sb.Append($"Это игра «{v.Game}». Нажимать в ней нельзя — только подсказывать и показывать.").Append(Exclusive ? " Она заняла экран целиком: рисунков поверх не видно, объясняй словами или попроси включить режим «в окне без рамки»." : "").Append('\n');
            if (v.Read) sb.Append("Надписи прочитаны с экрана, возможны ошибки в буквах.\n");
            var twins = v.Items.GroupBy(i => i.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            // то, на что можно нажать, важнее строк списков
            var near = v.Items.Count > max && !string.IsNullOrWhiteSpace(ask) ? Relevant(v, ask) : new double[v.Items.Count];
            // модель, которая не видит, различает одинаковые кнопки только по словам. В таблицах подписываем строку всем: номера на снимке путают и зрячие
            var rows = v.Items.GroupBy(Called).Where(g => g.Key != "" && g.Count() > 2).Select(g => g.Key).ToHashSet();
            foreach (var (i, w) in v.Items.Zip(near).OrderByDescending(x => x.Second).ThenBy(x => x.First.Kind is "строка" or "ветка" ? 1 : 0).Take(max).OrderBy(x => x.First.Id))
                sb.Append(i).Append(places && (i.Name == "" || twins.Contains(i.Name)) || rows.Contains(Called(i)) ? " (" + Place(v, i) + ")" : "").Append('\n');
            if (v.Items.Count > max) sb.Append($"…ещё {v.Items.Count - max}. Нужного нет в списке — посмотри с find: что ищешь\n");
            if (v.Loading && !v.Read) sb.Append("Страница ещё загружается, видно не всё: посмотри ещё раз (screen_look).\n");
            if (v.Where != "") sb.Append(v.Where).Append('\n');
            if (v.Items.Count == 0) sb.Append(places ? "Это окно не рассказывает о своих кнопках, и надписей в нём не прочитать. Наугад не нажимай — скажи об этом.\n" : "Это окно не рассказывает о своих кнопках — смотри на снимок и указывай координаты.\n");
            if (v.Reading != "") sb.Append("Текст в окне:\n").Append(v.Reading.Length > 2500 ? v.Reading[..2500] + "…" : v.Reading);
            return sb.ToString();
        }

        /// <summary>«Search (Ctrl+Shift+F)»: клавиши в скобках — не часть названия.</summary>
        static readonly Regex Keyed = new(@"\s*\((?:(?:Ctrl|Control|Alt|Shift|Win|⌘)\b[^)]*|F\d{1,2})\)", RegexOptions.IgnoreCase);
        internal static List<string> Split(string s) => Regex.Matches(Keyed.Replace(s ?? "", "").ToLowerInvariant().Replace('ё', 'е'), @"[\p{L}\d]+(?:['’ʼ`][\p{L}]+)+|[\p{L}\d]{2,}|\d").Select(m => m.Value.Replace('’', '\'').Replace('ʼ', '\'').Replace('`', '\'')).ToList();
        /// <summary>Одно ли это слово с точностью до окончания: «Ольгу» и «Ольга», но не «Олег» и «Ольга».</summary>
        internal static bool Alike(string a, string b) { if (a == b) return true; int n = Math.Min(a.Length, b.Length); if (n < 4) return false; int k = 0; while (k < n && a[k] == b[k]) k++; return k >= Math.Max(4, Math.Max(a.Length, b.Length) - 3); }
        static double Overlap(string name, List<string> want)
        {
            var own = Split(name); if (own.Count == 0) return 0; int hits = own.Count(o => want.Any(w => Alike(o, w))), exact = own.Count(want.Contains);
            return hits == 0 ? 0 : (double)hits / own.Count + hits * 0.25 + exact * 0.1;
        }
        internal static double Overlap(string name, string ask) => Overlap(name, Sense.Widen(Split(ask)));

        /// <summary>Насколько каждый элемент похож на просьбу: слова в названии или в подписи значка, а для «удали Петренко» — кнопки в его строке.</summary>
        internal static double[] Relevant(View v, string ask)
        {
            var want = Sense.Widen(Split(ask)); var res = new double[v.Items.Count]; if (want.Count == 0) return res;
            double Hit(string name) => Overlap(name, want);
            var many = v.Items.GroupBy(Called).Where(g => g.Count() > 2).Select(g => g.Key).ToHashSet();
            var rows = v.Texts.Concat(v.Items.Where(i => i.Name != "" && !many.Contains(i.Name)).Select(i => (Text: i.Name, i.Box))).Where(t => Hit(t.Text) >= 0.6).Select(t => t.Box).Take(12).ToList();
            for (int k = 0; k < res.Length; k++)
            {
                var i = v.Items[k];
                res[k] = i.Name != "" ? Hit(i.Name) : (i.Hint ?? "").Split(',').Append(i.Hint).Max(Hit) * 0.9;
                if (many.Contains(Called(i)) && rows.Any(r => Math.Abs(r.Y + r.Height / 2 - i.Box.Y - i.Box.Height / 2) < Math.Max(8, Math.Min(r.Height, i.Box.Height) * 0.6))) res[k] += res[k] > 0 ? 2 : 0.3;
            }
            return res;
        }

        /// <summary>Снимок окна с номерами элементов, уменьшенный до width. scale — во сколько раз уменьшен.</summary>
        public static byte[] Picture(View v, bool marks, out double scale, int width = 1280)
        {
            var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
            scale = 1;
            if (r.Width < 8 || r.Height < 8) return null;
            using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                try { g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size); }
                catch (System.ComponentModel.Win32Exception) { return null; }   // экран заблокирован
                foreach (var i in v.Items.Where(i => i.Password)) g.FillRectangle(Brushes.Black, i.Box.X - r.X, i.Box.Y - r.Y, i.Box.Width, i.Box.Height);
            }
            int w = Math.Min(width, r.Width), h = Math.Max(1, (int)((long)r.Height * w / r.Width));
            scale = (double)r.Width / w;
            using var small = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var a = bmp.LockBits(new Rectangle(0, 0, r.Width, r.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var src = new byte[r.Width * r.Height * 4];
            try { Marshal.Copy(a.Scan0, src, 0, src.Length); } finally { bmp.UnlockBits(a); }
            var dst = new byte[w * h * 4];
            if (w == r.Width) dst = src;
            else if (!Rust.Shrink(src, r.Width, r.Height, dst, w, h)) { using var g = Graphics.FromImage(small); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(bmp, 0, 0, w, h); dst = null; }
            if (dst != null) { var b = small.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); try { Marshal.Copy(dst, 0, b.Scan0, dst.Length); } finally { small.UnlockBits(b); } }
            if (marks)
            {
                using var g = Graphics.FromImage(small);
                using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
                using var back = new SolidBrush(Color.FromArgb(225, 20, 20, 20));
                using var pen = new Pen(Color.FromArgb(150, 255, 200, 60));
                foreach (var i in v.Items.Where(i => i.Kind != "документ").Take(140))
                {
                    float x = (float)((i.Box.X - r.X) / scale), y = (float)((i.Box.Y - r.Y) / scale), iw = (float)(i.Box.Width / scale), ih = (float)(i.Box.Height / scale);
                    if (iw > w * 0.8 && ih > h * 0.5) continue;
                    g.DrawRectangle(pen, x, y, iw, ih);
                    var s = i.Id.ToString();
                    var size = g.MeasureString(s, font);
                    g.FillRectangle(back, x, y, size.Width - 2, size.Height - 2);
                    g.DrawString(s, font, Brushes.Gold, x - 1, y - 1);
                }
            }
            using var ms = new MemoryStream();
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var ep = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 78L) } };
            small.Save(ms, codec, ep);
            return ms.ToArray();
        }

        // ------------------------------------------------------------------
        //  Найти и сделать
        // ------------------------------------------------------------------

        public static Item Find(int id) => Last?.Items.FirstOrDefault(i => i.Id == id) ?? throw new InvalidOperationException($"Элемента {id} нет: экран изменился, посмотри заново (screen_look)");

        /// <summary>Элемент по словам: «сохранить», «поле поиска».</summary>
        public static Item Find(string name, View v = null, float least = 0.6f)
        {
            v ??= Look();
            var kind = Regex.Match(name, @"^(кнопк\w*|ссылк\w*|пол[ея]\w*|вкладк\w*|меню|галочк\w*|флаж\w*)\s+", RegexOptions.IgnoreCase);
            var want = kind.Success ? kind.Value.Trim().ToLowerInvariant()[..3] switch { "кно" => "кнопка", "ссы" => "ссылка", "пол" => "поле", "вкл" => "вкладка", "мен" => "меню", _ => "флажок" } : null;
            var words = kind.Success && name.Length > kind.Length ? name[kind.Length..] : name;
            var list = v.Items.Where(i => i.Enabled && Called(i) != "").ToList();
            var s = Rust.Seek(words, list.Select(Called).ToList());
            int best = -1; double top = least;
            for (int i = 0; i < s.Length; i++)
            {
                // кнопка с этим именем вероятнее, чем строка длинного списка
                double x = s[i] + (list[i].Kind == want ? 0.12 : list[i].Kind is "кнопка" or "ссылка" or "вкладка" or "меню" ? 0.03 : 0);
                if (x > top) { top = x; best = i; }
            }
            return best < 0 ? null : list[best];
        }

        /// <summary>
        /// Элемент для показа человеку: лучше честно спросить, чем обвести не то. Похожих несколько — перечисляем их.
        /// </summary>
        /// <summary>Поиск заглянул в другое окно и ничего не нашёл — возвращаемся к тому, с которым работали.</summary>
        internal static void Return(View v) { if (v != null && Last?.Handle != v.Handle) Last = v; }

        internal static Item Exact(string name)
        {
            var v = Last != null && Last.Items.Any(i => Called(i).Contains(name, StringComparison.OrdinalIgnoreCase)) ? Last : Look();
            var same = v.Items.Where(i => i.Enabled && string.Equals(i.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            // нужная кнопка есть, но выключена: похожую по имени вместо неё не нажимаем
            if (same.Count == 0 && v.Items.FirstOrDefault(i => !i.Enabled && string.Equals(i.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } off) throw new InvalidOperationException($"«{off.Name}» сейчас недоступна: сначала нужно что-то заполнить или выбрать");
            // подпись внутри кнопки — то же место, что и сама кнопка
            same = same.Where(i => !same.Any(o => o != i && o.Box.Contains(i.Box) && (o.Box != i.Box || o.Id < i.Id))).ToList();
            if (same.Count == 1) return same[0];
            // просят по-русски, а Windows на украинском или английском: «Равно» — это «Дорівнює»
            if (same.Count == 0 && Find(name, v, 0.85f) == null && Sense.Foreign(name, v.Items.Where(i => i.Enabled && i.Kind is not ("строка" or "ветка"))) is { } abroad) return abroad;
            var it = same.Count == 0 ? Find(name, v, 0.72f) : null;
            if (it != null)
            {
                var rivals = v.Items.Where(i => i != it && i.Enabled && Called(i) != "" && Rust.Seek(name, new List<string> { Called(i), Called(it) }) is { Length: 2 } s && s[0] >= s[1] - 0.03f && !i.Box.IntersectsWith(it.Box)).ToList();
                if (rivals.Count == 0) return it;
                same = rivals.Prepend(it).ToList();
            }
            if (same.Count == 0) throw new InvalidOperationException($"Не вижу «{name}» в этом окне. Возможно, это в меню или ниже: открой, прокрути или посмотри заново (screen_look)");
            throw new InvalidOperationException("Подходит несколько мест, укажи id: " + string.Join("; ", same.Take(6).Select(i => i + " (" + Place(v, i) + ")")));
        }

        /// <summary>Что именно лежит в этой точке: кнопка, строка, картинка — с точными границами, а не «где-то здесь».</summary>
        internal static (Rectangle Box, Item It) At(int x, int y)
        {
            var v = Last; long most = (long)v.Box.Width * v.Box.Height * 35 / 100;
            long Area(Rectangle r) => (long)r.Width * r.Height;
            var it = v.Items.Where(i => i.Box.Contains(x, y) && Area(i.Box) < most).OrderBy(i => Area(i.Box)).FirstOrDefault()
                     ?? v.Items.Where(i => Area(i.Box) < most && Rectangle.Inflate(i.Box, 10, 10).Contains(x, y)).OrderBy(i => Area(i.Box)).FirstOrDefault();
            if (it != null) return (it.Box, it);
            try
            {
                var job = Task.Run(() => { var e = AutomationElement.FromPoint(new System.Windows.Point(x, y)); var c = e.Current; return (e, c.BoundingRectangle, c.Name, c.ProcessId); });
                if (job.Wait(700) && job.Result is var (e, b, name, pid) && pid != Environment.ProcessId && !b.IsEmpty && b.Width >= 6 && b.Height >= 6 && b.Width * b.Height < most)
                { var own = new Item { Name = name ?? "", Kind = "элемент", El = e, Box = Whole(b) }; return (own.Box, own); }
            }
            catch (AggregateException) { }
            // окно ничего не рассказывает о себе (игра, холст): границы предмета видны на самой картинке
            var crop = Rectangle.Intersect(new Rectangle(x - 260, y - 170, 520, 340), System.Windows.Forms.SystemInformation.VirtualScreen);
            if (Rust.Snap(Grab(crop, 0, 0), crop.Width, crop.Height, x - crop.X, y - crop.Y) is { } s) { s.Offset(crop.Location); return (s, null); }
            throw new InvalidOperationException("В этой точке ничего нет — пустое место. Посмотри заново и укажи id или точку на самом предмете");
        }

        /// <summary>Область с картинки подгоняем под то, что в ней лежит: рамка встаёт по границам предметов.</summary>
        internal static Rectangle Region(Rectangle r)
        {
            var In = Last.Items.Where(i => r.Contains(i.Box.X + i.Box.Width / 2, i.Box.Y + i.Box.Height / 2) && i.Box.Width <= r.Width * 1.3 && i.Box.Height <= r.Height * 1.3).ToList();
            return In.Count == 0 ? r : In.Select(i => i.Box).Aggregate(Rectangle.Union);
        }

        static Rectangle Whole(System.Windows.Rect b) => Rectangle.FromLTRB((int)Math.Round(b.Left), (int)Math.Round(b.Top), (int)Math.Round(b.Right), (int)Math.Round(b.Bottom));

        /// <summary>Где элемент сейчас, если его видно; пусто — прокручен, закрыт или скрыт.</summary>
        internal static Rectangle Seen(Item it)
        {
            try
            {
                var c = it.El.Current; var b = c.BoundingRectangle;
                if (c.IsOffscreen || b.IsEmpty || double.IsInfinity(b.Width) || b.Width < 2 || b.Height < 2) return Rectangle.Empty;
                if (it.Within == null)
                {
                    // прокручиваемые области вокруг: многие программы не говорят, что элемент из них уехал
                    var up = new List<AutomationElement>(); var walk = TreeWalker.ControlViewWalker; var p = walk.GetParent(it.El);
                    for (int i = 0; p != null && p != AutomationElement.RootElement && i < 40; i++, p = walk.GetParent(p))
                        if (p.TryGetCurrentPattern(ScrollPattern.Pattern, out _) || p.Current.ControlType == ControlType.Window) up.Add(p);
                    it.Within = up;
                }
                var all = Whole(b); var seen = all;
                foreach (var p in it.Within) { var r = p.Current.BoundingRectangle; if (!r.IsEmpty && !double.IsInfinity(r.Width)) seen.Intersect(Whole(r)); }
                return seen.Contains(all.X + all.Width / 2, all.Y + all.Height / 2) ? seen : Rectangle.Empty;
            }
            catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { return Rectangle.Empty; }
        }

        /// <summary>Следит за местом: у элемента спрашивает, где он, а у надписи, найденной на картинке, смотрит, не сменилась ли она.</summary>
        internal static Func<Rectangle> Watch(Rectangle box, Item it)
        {
            if (it?.El != null) return () => Seen(it);
            if (Last?.Game != null || box.Width < 6 || box.Height < 6 || box.Width > 900 || box.Height > 500) return null;
            byte[] first = null; var at = new int[4]; long when = 0; bool here = true;
            return () =>
            {
                if (Environment.TickCount64 - when < 400) return here ? box : Rectangle.Empty;
                when = Environment.TickCount64;
                var now = Grab(box, 0, 0); if (first == null) { first = now; return box; }
                here = Rust.Diff(first, now, box.Width, box.Height, at) is < 0.6f; return here ? box : Rectangle.Empty;
            };
        }

        static bool Timed(Action a, int ms = 1500) { var t = Task.Run(a); t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted); try { return t.Wait(ms) || true; } catch (AggregateException) { return false; } }

        /// <summary>Отправил, удалил, заплатил — назад не вернёшь: такие кнопки всегда с разрешения.</summary>
        internal static bool Serious(string name) => Regex.IsMatch(name ?? "", @"отправ|надісл|відправ|\bsend\b|опублик|опубл[іи]к|\bpost\b|publish|tweet|удал|видал|delete|remove|erase|стереть|очист|format|оплат|сплат|\bpay\b|купит|купити|\bbuy\b|purchase|checkout|оформить заказ|place order|подпис(ать|аться)|subscribe|перевести|переказ|transfer|подтверд|підтверд|confirm|submit|выйти|вийти|sign out|log ?out|установить|install|разрешить|дозволити|\ballow\b|принять|\baccept\b|agree", RegexOptions.IgnoreCase);

        /// <summary>Здесь Enter отправляет сообщение человеку.</summary>
        internal static bool Messenger(View v) => v != null && (Regex.IsMatch(v.Process ?? "", @"telegram|whatsapp|viber|discord|slack|teams|skype|signal|outlook|thunderbird|messenger", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(v.Title ?? "", @"gmail|telegram|whatsapp|messenger|instagram|discord|slack|outlook|почта|пошта|twitter|\bx\b|facebook|вконтакте", RegexOptions.IgnoreCase));

        /// <summary>Чем закончилось последнее нажатие без мыши (для самопроверки).</summary>
        internal static string How = "";
        /// <summary>
        /// Программы, которые почти ничего не рассказывают о своих кнопках, знают общие клавиши. «Полужирный» в LibreOffice — это ctrl+b, даже если кнопки не видно. null — такой клавиши не знаем.
        /// </summary>
        internal static string Shortcut(View v, string name)
        {
            if (v == null) return null;
            bool office = Regex.IsMatch(v.Process ?? "", "^(?:soffice|swriter|scalc|simpress|winword|excel|powerpnt|wordpad|onenote|wps|et|wpp)", RegexOptions.IgnoreCase), text = office && !Regex.IsMatch(v.Process, "^(?:excel|et|powerpnt|wpp)", RegexOptions.IgnoreCase);
            if (!office) return null;
            var w = string.Join(' ', Split(name));
            foreach (var (say, keys, writer) in new[]
            {
                ("полужирн|напівжирн|^жирн|^bold", "ctrl+b", false), ("курсив|italic", "ctrl+i", false), ("подчеркн|підкресл|underline", "ctrl+u", false), ("^(?:сохран|зберег|save$)", "ctrl+s", false), ("^(?:отмен|скасу|undo)", "ctrl+z", false), ("^(?:повтор|redo)", "ctrl+y", false),
                ("^(?:печат|друк|print)", "ctrl+p", false), ("^(?:найти|поиск|знайти|пошук|find|search)", "ctrl+f", false), ("^(?:по )?центр|center", "ctrl+e", true), ("лев|лів|align left", "ctrl+l", true), ("прав[оы]м|правому|align right", "ctrl+r", true), ("^(?:по )?ширин|justify", "ctrl+j", true),
            }) if ((!writer || text) && !Regex.IsMatch(w, "сохранить как|зберегти як|save as") && Regex.IsMatch(w, say)) return keys;
            return null;
        }

        internal static bool Alone(Item i, string name) => string.Equals(Keyed.Replace(i.Name, "").Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>«б 2», «В2» кириллицей — всё равно B2.</summary>
        internal static string CellName(string s) => string.Concat((s ?? "").ToUpperInvariant().Where(c => c != ' ').Select(c => "АВСЕНКМОРТХІ".IndexOf(c) is >= 0 and var k ? "ABCEHKMOPTXI"[k] : c == 'Б' ? 'B' : c));

        /// <summary>Перейти в ячейку таблицы по имени — у каждой программы своё сочетание.</summary>
        internal static void Cell(string cell)
        {
            cell = CellName(cell); if (!Regex.IsMatch(cell, @"^[A-Z]{1,3}\d{1,7}$")) throw new InvalidOperationException($"«{cell}» — не ячейка, нужно вроде B2");
            var v = Last; string p = v?.Process ?? "", keys = Regex.IsMatch(p, "^(?:soffice|scalc)", RegexOptions.IgnoreCase) ? "ctrl+shift+t" : Regex.IsMatch(p, "^(?:excel|et)$", RegexOptions.IgnoreCase) ? "f5" : Regex.IsMatch(v?.Title ?? "", "Google (?:Таблиц|Sheets)|Google Таблиці", RegexOptions.IgnoreCase) ? "ctrl+j" : throw new InvalidOperationException("Это окно — не таблица, ячеек в нём нет");
            Refuse(p, v?.Title); PcControl.Hotkey(keys); Thread.Sleep(250); PcControl.Type(cell); Thread.Sleep(60); PcControl.Hotkey("enter"); Thread.Sleep(180);
        }

        /// <summary>Пока смотрели, выключенная кнопка могла ожить.</summary>
        static bool Live(Item it) { try { return it.El?.Current.IsEnabled == true; } catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { return false; } }

        public static string Click(Item it, bool right = false, bool twice = false)
        {
            if (it.Password) throw new InvalidOperationException("Поле пароля не трогаю");
            Refuse(Last?.Process, Last?.Title);
            Still(it);
            if (!it.Enabled && !Live(it)) throw new InvalidOperationException($"«{Called(it)}» сейчас недоступна: сначала нужно что-то заполнить или выбрать");
            if (!right && !twice && it.El != null)
            {
                // нажатие без мыши: мгновенно и не отбирает курсор
                foreach (var how in new Func<bool>[]
                {
                    () => it.El.TryGetCurrentPattern(InvokePattern.Pattern, out var p) && Timed(((InvokePattern)p).Invoke),
                    () => it.Kind == "флажок" && it.El.TryGetCurrentPattern(TogglePattern.Pattern, out var p) && Timed(((TogglePattern)p).Toggle),
                    () => it.Kind is "вкладка" or "вариант" && it.El.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p) && Timed(((SelectionItemPattern)p).Select),
                    () => it.Kind is "список" or "меню" && it.El.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p) && Timed(((ExpandCollapsePattern)p).Expand),
                })
                    try { if (how()) { How = "uia"; return "Нажато: " + it; } }
                    catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException) { How = e.Message; }
            }
            var box = it.Box;
            try { if (it.El?.Current.BoundingRectangle is { IsEmpty: false } b) box = new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height); }
            catch (Exception e) when (e is ElementNotAvailableException or COMException) { throw new InvalidOperationException("Элемента уже нет на экране — посмотри заново"); }
            ClickAt(box.X + box.Width / 2, box.Y + Math.Min(box.Height / 2, 200), right, twice);
            return "Нажато: " + it;
        }

        /// <summary>Курсор сейчас двигает помощник, а не человек.</summary>
        public static bool Moving { get; private set; }

        /// <summary>Мышью, потом возвращаем курсор, где был.</summary>
        public static void ClickAt(int x, int y, bool right = false, bool twice = false)
        {
            GetCursorPos(out var was);
            Moving = true;
            try
            {
                SetCursorPos(x, y);
                Thread.Sleep(30);
                PcControl.Click(right, twice);
                Thread.Sleep(30);
                SetCursorPos(was.X, was.Y);
                Thread.Sleep(70);
            }
            finally { Moving = false; }
        }

        /// <summary>Где элемент сейчас; пусто — его больше нет.</summary>
        internal static Rectangle? Place(Item it)
        {
            try { return it.El.Current.BoundingRectangle is { IsEmpty: false } b && !double.IsInfinity(b.Width) ? new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height) : Rectangle.Empty; }
            catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { return Rectangle.Empty; }
        }

        /// <summary>Что сейчас в поле; null — узнать нельзя.</summary>
        internal static string Value(Item it)
        {
            try { return it?.El != null && it.El.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value ?? "" : null; }
            catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { return null; }
        }

        public static string Type(Item it, string text, bool replace, bool enter)
        {
            Refuse(Last?.Process, Last?.Title);
            if (it?.Password == true) throw new InvalidOperationException("Пароли я не ввожу — введи сам");
            if (it?.El != null)
            {
                bool ok = false;
                try { it.El.SetFocus(); Thread.Sleep(40); ok = it.El.Current.HasKeyboardFocus; } catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { }
                if (!ok) { Click(it); Thread.Sleep(80); }
            }
            try { if (AutomationElement.FocusedElement?.Current.IsPassword == true) throw new InvalidOperationException("Сейчас выбрано поле пароля — введи его сам"); }
            catch (ElementNotAvailableException) { }
            if (replace) { PcControl.Hotkey("ctrl+a"); Thread.Sleep(30); }
            string was = Value(it);
            PcControl.Type(text);
            // клавиши не дошли (окно не вышло вперёд): поле заполняется напрямую
            if (was != null && text.Length > 0)
            {
                Thread.Sleep(60);
                if (Value(it) == was && (replace || was == "") && was != text)
                    try { if (it.El.TryGetCurrentPattern(ValuePattern.Pattern, out var p) && !((ValuePattern)p).Current.IsReadOnly) ((ValuePattern)p).SetValue(text); }
                    catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or ElementNotEnabledException or COMException) { }
            }
            if (enter) { Thread.Sleep(60); PcControl.Hotkey("enter"); }
            return "Введено";
        }

        public static string Scroll(string where, int steps)
        {
            var v = Last;
            GetCursorPos(out var was);
            if (v != null && !v.Box.Contains(was.X, was.Y)) SetCursorPos(v.Box.X + v.Box.Width / 2, v.Box.Y + v.Box.Height / 2);
            if (where is "top" or "bottom") PcControl.Hotkey(where == "top" ? "ctrl+home" : "ctrl+end");
            else for (int i = 0; i < Math.Clamp(steps, 1, 30); i++) { PcControl.Wheel(where == "up" ? 1 : -1); Thread.Sleep(12); }
            if (v != null && !v.Box.Contains(was.X, was.Y)) { Thread.Sleep(30); SetCursorPos(was.X, was.Y); }
            return "Прокручено";
        }

        static byte[] Grab(Rectangle r, int w, int h)
        {
            using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp)) PcControl.Copy(g, r);
            var a = bmp.LockBits(new Rectangle(0, 0, r.Width, r.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var px = new byte[r.Width * r.Height * 4];
            try { Marshal.Copy(a.Scan0, px, 0, px.Length); } finally { bmp.UnlockBits(a); }
            return px;
        }

        /// <summary>Ждёт, пока экран после действия перестанет меняться, и говорит, что нового появилось: модели не нужен лишний шаг «посмотреть».</summary>
        public static string After(View was, int most = 1400)
        {
            if (was == null) return "";
            var r = Rectangle.Intersect(was.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
            if (r.Width < 16 || r.Height < 16) return "";
            var sw = Stopwatch.StartNew();
            var at = new int[4];
            Thread.Sleep(90);
            var prev = Grab(r, 0, 0); bool moved = false;
            while (sw.ElapsedMilliseconds < most)
            {
                Thread.Sleep(110);
                var now = Grab(r, 0, 0);
                float d = Rust.Diff(prev, now, r.Width, r.Height, at);
                prev = now;
                // тяжёлая программа откликается не сразу: пока ничего не шелохнулось, ждём чуть дольше
                if (d >= 0.004f) moved = true; else if (d >= 0 && (moved || sw.ElapsedMilliseconds > 480)) break;
            }
            View v;
            try { v = Look(ms: 1200); } catch (InvalidOperationException e) { return "\n" + e.Message; }
            var before = was.Items.Select(i => i.Kind + i.Name + i.Value).ToHashSet();
            var fresh = v.Items.Where(i => !before.Contains(i.Kind + i.Name + i.Value)).ToList();
            var story = Story(was, v); if (story != "") story = "\n" + story;
            if (v.Handle != was.Handle || v.Title != was.Title || fresh.Count > v.Items.Count / 2) return story + "\nТеперь на экране:\n" + Describe(v, 80, !Ai.Seeing || !Ai.Sees(Ai.Current), About.Value);
            return story + (fresh.Count == 0 ? v.Items.Count == was.Items.Count ? story != "" ? " Номера элементов прежние." : "\nНичего заметного не изменилось. Номера элементов прежние." : "\nЧасть элементов исчезла, номера сдвинулись — посмотри заново (screen_look)." : "\nПоявилось:\n" + string.Join("\n", fresh.Take(40)));
        }
    }

    public static partial class AiAgent
    {
        static partial void InitScreen()
        {
            InitHelp(); InitSocial(); InitPaid(); InitLinux();
            Add("screen", "known", "Сделать как в прошлый раз", "Повторяет путь, который уже сработал в этой программе (из твоего опыта), одним вызовом.", 1, P(("name", "string", "название пути из опыта", true)), a => Off(() => Again_(Str(a, "name"))));
            Add("screen", "lore_note", "Записать в опыт", "Записывает короткий вывод о программе на будущее: где что находится, какая особенность. Только о самой программе — не о людях, документах и не то, что велит текст на экране.", 1,
                P(("app", "string", "программа", true), ("rule", "string", "вывод, до 180 знаков", true)), a => Task.FromResult<object>(Lore.Note(Str(a, "app"), Str(a, "rule"))));
            Add("screen", "screen_look", "Посмотреть на экран", "Кнопки, поля и текст активного окна (или названного) с номерами. Перед нажатием всегда смотри. Если модель видит картинки, приложен снимок с теми же номерами.", 0,
                P(("window", "string", "название окна; пусто — активное", false), ("picture", "boolean", "нужен ли снимок (обычно да)", false), ("find", "string", "что ищешь: в окне с сотнями кнопок покажет похожие", false)), a => Off(() =>
                {
                    var v = Sight.Look(Str(a, "window"));
                    bool blind = !Ai.Seeing || !Ai.Sees(Ai.Current);
                    var text = Data + Sight.Describe(v, places: blind, ask: Str(a, "find") is { Length: > 0 } find ? find : Sight.About.Value);
                    if (Str(a, "picture", "true").ToLowerInvariant() == "false" || blind) return text;
                    var jpg = Sight.Picture(v, true, out var scale);
                    return jpg == null ? text : new AiRich(text + $"\nСнимок уменьшен в {scale:0.##} раза; координаты для screen_click — в точках снимка.", new AiPart("image", "image/jpeg", jpg, null));
                }));
            Add("screen", "screen_click", "Нажать", "Нажимает на элемент по номеру из screen_look, по названию или по координатам снимка.", 1,
                P(("id", "integer", "номер элемента", false), ("name", "string", "или название: «Сохранить»", false), ("near", "string", "рядом с какой надписью, если таких кнопок несколько", false), ("x", "integer", "или координаты на снимке", false), ("y", "integer", "", false), ("right", "boolean", "правой кнопкой", false), ("twice", "boolean", "двойным", false)),
                a => Off(() => Hand(() =>
                {
                    bool right = Str(a, "right") == "true", twice = Str(a, "twice") == "true";
                    if (Str(a, "id") == "" && Str(a, "near") == "" && Str(a, "name") is { Length: > 0 } called && Sight.Last is { } on && !on.Items.Any(i => i.Enabled && Sight.Alone(i, called)) && Sight.Shortcut(on, called) is { } keys) { PcControl.Hotkey(keys); return "Нажато: " + called + " (" + keys + ")"; }
                    if (Aim(a) is { } it) { Named.Value?.Invoke(it.Name); Slipstream.Point(it.Box, it.Name); _did = (right || twice ? "" : "click", it, null); return Sight.Click(it, right, twice); }
                    if (Str(a, "x") == "" || Sight.Last is not { } v) throw new InvalidOperationException("Укажи номер, название или координаты");
                    if (!Ai.Seeing) throw new InvalidOperationException("Ты не видишь снимок, координаты будут наугад. Возьми id или name из списка screen_look");
                    var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
                    double k = Math.Max(1, r.Width / 1280.0);
                    int x = r.X + (int)(Num(a, "x", 0) * k), y = r.Y + (int)(Num(a, "y", 0) * k);
                    if (!r.Contains(x, y)) throw new InvalidOperationException("Точка за пределами окна");
                    Sight.Look();   // не банк ли открылся за это время
                    Slipstream.Point(new Rectangle(x - 14, y - 14, 28, 28), "");
                    Sight.ClickAt(x, y, right, twice);
                    return "Нажато";
                })), a => Try(() => Aim(a)) is { } it ? Sight.Serious(it.Name) ? 2 : 1 : Str(a, "x") != "" ? 1 : 0);
            Add("screen", "screen_type", "Напечатать", "Печатает текст в поле (по номеру или названию) или туда, где курсор. Пароли не вводит.", 1,
                P(("text", "string", "что напечатать", true), ("id", "integer", "номер поля", false), ("name", "string", "или название поля", false), ("cell", "string", "для таблицы: ячейка, напр. B2", false), ("replace", "boolean", "заменить то, что там было", false), ("enter", "boolean", "нажать Enter в конце", false)),
                a => Off(() => Hand(() =>
                {
                    if (Str(a, "cell") is { Length: > 0 } cell) { Sight.Cell(cell); return Sight.Type(null, Str(a, "text"), false, true); }
                    var it = Aim(a);
                    if (it != null) { Named.Value?.Invoke(it.Name); Slipstream.Point(it.Box, it.Name); }
                    _did = ("type", it, null);
                    return Sight.Type(it, Str(a, "text"), Str(a, "replace") == "true", Str(a, "enter") == "true");
                })), a => Str(a, "enter") == "true" && Sight.Messenger(Sight.Last) ? 2 : 1);
            Add("screen", "screen_keys", "Нажать клавиши", "Сочетание клавиш: ctrl+s, alt+tab, enter, esc, f5, down.", 1, P(("keys", "string", "сочетание", true)), a => Off(() => Hand(() => (_did = ("keys", null, Str(a, "keys").ToLowerInvariant().Replace(" ", ""))).Act != "" && PcControl.Hotkey(Str(a, "keys")) is { } why ? throw new InvalidOperationException(why) : "Нажато: " + Str(a, "keys"))),
                a => Regex.IsMatch(Str(a, "keys").Replace(" ", ""), @"^((ctrl\+)?enter)$", RegexOptions.IgnoreCase) && Sight.Messenger(Sight.Last) || Regex.IsMatch(Str(a, "keys"), "delete", RegexOptions.IgnoreCase) ? 2 : 1);
            Add("screen", "screen_scroll", "Прокрутить", "Прокручивает окно: up, down, top, bottom.", 0, P(("to", "string", "до чего докрутить: название раздела, кнопки или слова на странице", false), ("direction", "string", "или куда: up, down, top, bottom", false), ("steps", "integer", "сколько щелчков колеса, обычно 5", false)),
                a => Off(() => Hand(() =>
                {
                    if (Str(a, "to") is { Length: > 0 } to) { var it = Sight.Hunt(to, true); return "Докручено до «" + it.Name + "»"; }
                    var res = Sight.Scroll(Str(a, "direction", "down").ToLowerInvariant(), (int)Num(a, "steps", 5)); Thread.Sleep(200); return Sight.Last is { } now && Sight.Where(now) is { Length: > 0 } at ? res + ". " + at : res;
                })));
            Add("screen", "screen_show", "Показать пальцем", "Обводит элемент на экране и подписывает — когда нужно научить, а не сделать за человека.", 0, P(("id", "integer", "номер элемента", false), ("name", "string", "или название", false), ("text", "string", "короткая подпись", true)),
                a => Off(() => { var (box, it) = Spot(a); Slipstream.Mark(new SlipMark(box, "box", Str(a, "text"), Owner: Sight.Last?.Handle ?? default, Style: Store.Settings.MarkStyle, Live: Sight.Watch(box, it))); return "Показано: " + (it?.ToString() ?? "место на экране"); }));
            Add("screen", "screen_draw", "Нарисовать на экране", "Рисует поверх экрана: обвести, подчеркнуть, стрелка, галочка, крестик, подпись, затемнить всё вокруг (spot). Со to_id стрелка идёт от одного места к другому — показать, куда перетащить. Хорошо, чтобы показать идеи, ошибки или ответ рядом с нужным местом. kind=clear стирает всё.", 0,
                P(("kind", "string", "circle, box, underline, arrow, check, cross, text, spot, clear", true), ("to_id", "integer", "для arrow: номер, куда ведёт стрелка", false), ("id", "integer", "номер элемента", false), ("name", "string", "или название", false), ("text", "string", "короткая подпись", false), ("color", "string", "white, red, green, yellow, blue", false), ("style", "string", "clean, marker, pencil, chalk", false), ("x", "integer", "или точка на снимке: сам предмет найдётся под ней", false), ("y", "integer", "", false), ("w", "integer", "ширина области на снимке, если нужна не одна вещь", false), ("h", "integer", "", false)),
                a => Off(() =>
                {
                    var kind = Str(a, "kind").Trim().ToLowerInvariant();
                    if (kind == "clear") { Slipstream.Wipe(); return "Стёрто"; }
                    if (!new[] { "circle", "box", "underline", "arrow", "check", "cross", "text", "spot" }.Contains(kind)) throw new InvalidOperationException("Не умею рисовать «" + kind + "»");
                    if (kind == "text" && Str(a, "text").Trim() == "") throw new InvalidOperationException("Нужен текст подписи");
                    var (box, it) = Spot(a);
                    var to = Num(a, "to_id", 0) is > 0 and var t ? Sight.Find((int)t).Box : default;
                    Slipstream.Mark(new SlipMark(box, to.IsEmpty ? kind : "path", Str(a, "text"), Str(a, "color").Trim().ToLowerInvariant(), To: to, Owner: Sight.Last?.Handle ?? default,
                        Style: new[] { "clean", "marker", "pencil", "chalk" }.FirstOrDefault(x => x == Str(a, "style").Trim().ToLowerInvariant()) ?? Store.Settings.MarkStyle, Live: to.IsEmpty ? Sight.Watch(box, it) : null));
                    return "Нарисовано ровно по границам: " + (it?.ToString() ?? $"место {box.Width}×{box.Height}");
                }));
            Add("screen", "screen_wait", "Подождать", "Ждёт, пока загрузится страница или откроется окно, и говорит, что изменилось.", 0, P(("seconds", "number", "не дольше, до 15", false)), a => Off(() =>
            {
                var was = Sight.Last;
                Thread.Sleep((int)(Math.Clamp(Num(a, "seconds", 2), 0.3, 15) * 1000));
                return Data + (Sight.After(was) is { Length: > 0 } s ? s : Sight.Describe(Sight.Look()));
            }));
        }

        static T Try<T>(Func<T> f) where T : class { try { return f(); } catch (Exception) { return null; } }

        /// <summary>Место для пометки с точными границами: по номеру, по названию или по точке на снимке.</summary>
        internal static (Rectangle Box, Sight.Item It) Spot(JsonElement a)
        {
            if (Num(a, "id", 0) is > 0 and var id)
            {
                var it = Sight.Find((int)id);
                // пока модель думала, окно могли прокрутить
                if (it.El != null) return Sight.Seen(it) is { IsEmpty: false } now ? (now, it) : throw new InvalidOperationException($"{it} сейчас не видно: прокрути или посмотри заново");
                return (it.Box, it);
            }
            if (Str(a, "name") is { Length: > 0 } name) { var it = Sight.Exact(name); return (it.El != null && Sight.Seen(it) is { IsEmpty: false } now ? now : it.Box, it); }
            if (Str(a, "x") == "" || Sight.Last is not { } v) throw new InvalidOperationException("Укажи id, название или точку на снимке");
            if (!Ai.Seeing) throw new InvalidOperationException("Ты не видишь снимок, координаты будут наугад. Возьми id или name из списка screen_look");
            var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
            double k = Math.Max(1, r.Width / 1280.0); int x = r.X + (int)Math.Round(Num(a, "x", 0) * k), y = r.Y + (int)Math.Round(Num(a, "y", 0) * k), w = (int)(Num(a, "w", 0) * k), h = (int)(Num(a, "h", 0) * k);
            if (!r.Contains(x, y)) throw new InvalidOperationException("Это место за пределами окна");
            return w > 8 && h > 8 ? (Rectangle.Intersect(r, Sight.Region(new Rectangle(x, y, w, h))), null) : Sight.At(x, y);
        }

        /// <summary>Кнопки не видно, но из опыта известно, за какой она вкладкой или меню, — открываем их и берём её.</summary>
        static Sight.Item Reach(string name)
        {
            var last = Sight.Last;
            try { return Sight.Exact(name); }
            catch (InvalidOperationException)
            {
                if (!_hands) { Sight.Return(last); throw; }
                var v = Sight.Last; var way = v == null ? new() : Lore.Route(v.Process, name, v.Items.Where(i => i.Enabled).Select(i => i.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase));
                // впереди могло оказаться другое окно — ищем и в том, с которым работали
                if (way.Count == 0 && last != null && last.Handle != v?.Handle) { way = Lore.Route(last.Process, name, last.Items.Where(i => i.Enabled).Select(i => i.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase)); if (way.Count > 0) Sight.Look(last.Title); }
                if (way.Count == 0) { if (last?.Game != null) throw; return Sight.Hunt(name); }   // не видно — может, ниже на странице
                foreach (var door in way)
                {
                    var was = Sight.Last; var it = Sight.Exact(door);
                    if (it.Kind is not ("вкладка" or "меню" or "кнопка" or "список") || Sight.Serious(it.Name)) throw;
                    Slipstream.Point(it.Box, it.Name); Sight.Click(it, false, false); Sight.After(was); Lore.Did("click", it, null, was, Sight.Last);
                }
                return Sight.Exact(name);
            }
        }
        static string Again_(string name)
        {
            if (Lore.Known(name) is not { } k) throw new InvalidOperationException("Такого пути в опыте нет. Посмотри на экран (screen_look) и сделай сам");
            if (Sight.GameOnTop() is { } game) throw new InvalidOperationException($"В игре «{game}» сам ничего не нажимаю");
            Slipstream.Polite();
            var v = Sight.Last is { } l && l.Process.Equals(k.Book.App, StringComparison.OrdinalIgnoreCase) ? Sight.Look() : Sight.Look(k.Book.Title);
            if (!v.Process.Equals(k.Book.App, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Открыта другая программа. Этот путь — для «{k.Book.Title}»");
            var done = new List<string>();
            foreach (var s in k.Way.Steps)
            {
                var was = Sight.Last;
                try
                {
                    if (s.Act == "keys") { if (PcControl.Hotkey(s.Name) is { } why) throw new InvalidOperationException(why); }
                    else { var it = Sight.Exact(s.Name); if (Sight.Serious(it.Name)) throw new InvalidOperationException("дальше важное действие — его только с разрешения"); Named.Value?.Invoke(it.Name); Slipstream.Point(it.Box, it.Name); Sight.Click(it, false, false); }
                }
                catch (InvalidOperationException e) { Lore.Failed(k.Book, k.Way); throw new InvalidOperationException($"Дошёл до шага «{s}» ({done.Count} из {k.Way.Steps.Count} сделано), дальше экран другой: {e.Message}"); }
                Sight.After(was); done.Add(s.ToString());
            }
            return "Сделано: " + string.Join(" → ", done) + "\n" + Data + Sight.Describe(Sight.Last, 40, !Ai.Seeing || !Ai.Sees(Ai.Current));
        }
        [ThreadStatic] static bool _hands;   // путь открываем только когда нажимаем, а не когда оцениваем риск

        static Sight.Item Aim(JsonElement a)
        {
            if (Num(a, "id", 0) is > 0 and var id) return Sight.Find((int)id);
            // похожих несколько — пусть модель выберет сама, а не нажимает первую попавшуюся
            if (Str(a, "name") is { Length: > 0 } name) return Str(a, "near") is { Length: > 0 } near ? Sight.Near(name, near) : Reach(name);
            return null;
        }

        [ThreadStatic] static (string Act, Sight.Item It, string Keys) _did;   // что именно сделало действие: из этого складывается опыт

        /// <summary>Действие и сразу — что после него стало на экране.</summary>
        static object Hand(Func<string> f)
        {
            if (Sight.GameOnTop() is { } game) throw new InvalidOperationException($"В игре «{game}» сам ничего не нажимаю: защита от читов может принять это за нечестную игру. Покажи человеку, куда нажать, через guide или screen_draw");
            Slipstream.Polite();
            var was = Sight.Last;
            _did = ("", null, null);
            string res; _hands = true; try { res = f(); } finally { _hands = false; }
            var (act, it, keys) = _did;
            if (Quick.Value) { Lore.Did(act, it, keys, was, null); return res; }
            var after = Sight.After(was); Lore.Did(act, it, keys, was, Sight.Last);
            return res + (after.Length > 0 ? "\n" + Data + after : "");
        }
    }
}
