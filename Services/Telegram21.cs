using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  2.6: управление ПК из чата и новое из Bot API 10.5.
    //    /tap — снимок с сеткой: выбираешь клетку и кликаешь в неё       /rec 15 — видео экрана
    //    /shots — все мониторы альбомом    /ocr — текст с экрана          /dl ссылка — скачать на ПК
    //    /du папка — что занимает место    /askpc вопрос | да | нет — окно с вопросом на ПК
    //    /chart — график картинкой         /my — свои кнопки              /diag — проверка бота
    //    темы чата (события, ИИ, экран отдельно), реакции на команды, карта, время в поясе телефона
    // =====================================================================
    public partial class TelegramHub
    {
        static readonly (string Cmd, string Desc)[] Commands8 =
        {
            ("style", "Как бот пишет сообщения"), ("macro", "Цепочка команд: /macro кино = /vol 30; /dnd"), ("every", "Повторять: /every 08:00 /weather"),
            ("when", "По событию: /when battery < 20 /saver"), ("rules", "Автоматика"), ("tap", "Нажать на экране ПК"), ("rec", "Видео экрана: /rec 15"),
            ("shots", "Снимки всех мониторов"), ("ocr", "Текст с экрана"), ("dl", "Скачать на ПК: /dl ссылка"), ("du", "Что занимает место"),
            ("askpc", "Спросить того, кто за ПК"), ("chart", "График нагрузки или погоды"), ("my", "Мои кнопки"), ("diag", "Проверка бота"),
        };

        static readonly (string Html, object Keys)? Sent8 = (null, null);   // команда ответила сама

        async Task<(string Html, object Keys)?> Command8(string cmd, string arg)
        {
            string no;
            switch (cmd)
            {
                case "macro": case "macros": return MacroCommand(arg);
                case "every": return arg == "" ? AutoMenu() : AddRule(ParseEvery(arg));
                case "when": return arg == "" ? AutoMenu() : AddRule(ParseWhen(arg));
                case "rules": case "auto": case "automation": return AutoMenu();

                case "tap": case "grid":
                    if ((no = Need("screen")) != null || (no = Need("input")) != null) return (no, null);
                    await TapStart(int.TryParse(arg, out var tm) ? tm : 1);
                    return Sent8;

                case "rec": case "record":
                {
                    if ((no = Need("screen")) != null) return (no, null);
                    var nums = Regex.Matches(arg, @"\d+").Select(m => int.Parse(m.Value.Length > 4 ? "0" : m.Value)).ToArray();
                    int sec = nums.Length > 0 ? Math.Clamp(nums[0], 2, ScreenRecorder.MaxSeconds) : 10, scr = nums.Length > 1 ? nums[1] : 1;
                    return await RecordScreen(sec, scr);
                }

                case "shots":
                    if ((no = Need("screen")) != null) return (no, null);
                    return await AllScreens();

                case "ocr": case "text":
                    if ((no = Need("screen")) != null) return (no, null);
                    return await OcrScreen(arg is "win" or "окно" ? -1 : int.TryParse(arg, out var os) ? os : 0);

                case "dl": case "download":
                    if ((no = Need("files")) != null) return (no, null);
                    if (arg == "") { Await("dl"); return ("⬇️ Пришли ссылку на файл — скачаю на ПК в «Загрузки\\N-Island»", null); }
                    return await DownloadToPc(arg);

                case "du": case "size":
                    if ((no = Need("files")) != null) return (no, null);
                    return await FolderSizes(arg == "" ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : Expand(arg));

                case "askpc": case "question":
                    if ((no = Need("control")) != null) return (no, null);
                    if (arg == "") { Await("askpc"); return ("💬 Что спросить у того, кто за ПК? Варианты ответа — через «|»:\n<code>Скоро освободишь ноутбук? | Да | Через час</code>", null); }
                    return AskPc(arg);

                case "chart": case "graph": return await Chart(arg.ToLowerInvariant().Trim());
                case "my": case "favs": return MyCommand(arg);
                case "diag": case "botinfo": return await Diag();
            }
            // /кино — запуск цепочки по имени
            string line = null; lock (_autoGate) if (cmd != "") Macros.TryGetValue(cmd, out line);
            if (line != null) { await RunMacro(cmd, line); return Sent8; }
            return null;
        }

        /// <summary>Кнопки «pc2:…».</summary>
        async Task<string> Tap8(string rest, long msgId)
        {
            int c = rest.IndexOf(':');
            string op = c > 0 ? rest[..c] : rest, arg = c > 0 ? rest[(c + 1)..] : "";
            if (await AutoTap(op, arg, msgId) is { } auto) return auto;
            switch (op)
            {
                case "t": return await TapButton(arg, msgId);
                case "dlx": if (_downloads.TryGetValue(arg, out var cts)) { cts.Cancel(); return "Останавливаю"; } return "Уже закончено";
                case "du": { if (Need("files") is { } no) return no; if (Get(arg) is not { } p) return Stale; var v = await FolderSizes(p); await Edit(msgId, v.Item1, v.Item2); return ""; }
                case "chart": { var v = await Chart(arg); if (v?.Html != null) await Message(v.Value.Html, v.Value.Keys); return ""; }
                case "fav": { if (Get(arg) is not { } line) return Stale; AddMy("⭐ " + Cut(line.TrimStart('/'), 18), line); return "⭐ Добавлено в «Моё»"; }
                case "my":
                {
                    (string Label, string Line)? it; lock (_autoGate) it = My.Where(x => x.Id == arg).Select(x => ((string, string)?)(x.Label, x.Line)).FirstOrDefault();
                    if (it is not { } m) return Stale;
                    _ = Task.Run(async () => { try { var r = await RunLine(m.Line); if (r != "") await Message(r); } catch (Exception e) { Log.Info("telegram my: " + e.Message); } });
                    return m.Label;
                }
                case "mydel": { lock (_autoGate) My.RemoveAll(x => x.Id == arg); SaveMy(); var v = MyMenu(true); await Edit(msgId, v.Item1, v.Item2); return "Удалено"; }
                case "myed": { var v = MyMenu(arg == "1"); await Edit(msgId, v.Item1, v.Item2); return ""; }
                case "diagfix": return await DiagFix(arg, msgId);
                case "rec":
                    if (Need("screen") is { } no2) return no2;
                    _ = Task.Run(async () => { try { await Reply(await RecordScreen(int.TryParse(arg, out var s) ? s : 10, 1)); } catch (Exception e) { Log.Info("telegram rec: " + e.Message); } });
                    return "🎥 Записываю";
            }
            return Stale;
        }

        // ------------------------------------------------------------------
        //  Темы чата (Bot API 10.5): события, ИИ и экран — каждый в своей
        // ------------------------------------------------------------------

        static readonly AsyncLocal<long> _thread = new();
        static readonly SemaphoreSlim _topicGate = new(1, 1);
        static bool _noTopics;

        static readonly Dictionary<string, (string Name, int Color)> TopicKinds = new()
        {
            ["events"] = ("🔔 События ПК", 16766590), ["ai"] = ("🤖 ИИ", 13338331), ["screen"] = ("📸 Экран", 7322096),
        };

        /// <summary>Номер темы для этого вида сообщений; 0 — темы выключены или недоступны.</summary>
        async Task<long> Topic(string kind)
        {
            if (Remote != null || !Flag("topics") || _noTopics || !TopicKinds.TryGetValue(kind, out var t)) return 0;
            if (long.TryParse(St("topic_" + kind), out var id) && id > 0) return id;
            await _topicGate.WaitAsync();
            try
            {
                if (long.TryParse(St("topic_" + kind), out id) && id > 0) return id;
                var r = await Call("createForumTopic", new { chat_id = V("chat"), name = T(t.Name), icon_color = t.Color });
                id = r.TryGetProperty("message_thread_id", out var m) ? m.GetInt64() : 0;
                if (id > 0) { if (TestSink != null) Cfg.State["topic_" + kind] = id.ToString(); else await Ui(() => { SetSt("topic_" + kind, id.ToString()); return 0; }); }
                return id;
            }
            catch (TgError e) { Log.Info("telegram topics: " + e.Message); _noTopics = true; return 0; }
            finally { _topicGate.Release(); }
        }

        /// <summary>Ответ — в ту же тему, где написали; событие — в свою.</summary>
        static object Threaded(string method, object body)
        {
            if (_thread.Value <= 0 || !method.StartsWith("send", StringComparison.Ordinal)) return body;
            if (JsonSerializer.SerializeToNode(body, JsonOpts) is not JsonObject o || o.ContainsKey("message_thread_id")) return body;
            o["message_thread_id"] = _thread.Value;
            return o;
        }

        /// <summary>Тему удалили в Telegram — забываем её и шлём в общий чат.</summary>
        bool ThreadGone(string message)
        {
            if (_thread.Value <= 0 || message == null || !message.Contains("thread not found", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var k in TopicKinds.Keys) if (St("topic_" + k) == _thread.Value.ToString()) OnUi(() => SetSt("topic_" + k, ""));
            _thread.Value = 0;
            return true;
        }

        // ------------------------------------------------------------------
        //  /tap — клик по клетке снимка
        // ------------------------------------------------------------------

        sealed class TapState { public Rectangle Screen, Area; public int Level; public DateTime At; }
        readonly ConcurrentDictionary<long, TapState> _taps = new();
        const int TapCols = 6, TapRows = 4;
        [DllImport("user32.dll", EntryPoint = "SetCursorPos")] static extern bool SetCursorPos8(int x, int y);

        static (int Cols, int Rows) TapGrid(TapState t) => t.Level == 0 ? (TapCols, TapRows) : (3, 3);

        static Rectangle TapCell(TapState t, int n)
        {
            var (c, r) = TapGrid(t);
            int x = n % c, y = n / c;
            int l = t.Area.Left + t.Area.Width * x / c, tp = t.Area.Top + t.Area.Height * y / r;
            return Rectangle.FromLTRB(l, tp, t.Area.Left + t.Area.Width * (x + 1) / c, t.Area.Top + t.Area.Height * (y + 1) / r);
        }

        static byte[] TapImage(TapState t)
        {
            var a = t.Area;
            double k = t.Level == 0 ? Math.Min(1, 1600.0 / a.Width) : Math.Min(4, 1200.0 / a.Width);
            int w = Math.Max(2, (int)(a.Width * k)), h = Math.Max(2, (int)(a.Height * k));
            using var src = new Bitmap(a.Width, a.Height);
            using (var g = Graphics.FromImage(src)) g.CopyFromScreen(a.Left, a.Top, 0, 0, a.Size);
            using var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawImage(src, new Rectangle(0, 0, w, h));
                var (c, r) = TapGrid(t);
                using var dark = new Pen(System.Drawing.Color.FromArgb(130, 0, 0, 0), 3); using var light = new Pen(System.Drawing.Color.FromArgb(210, 255, 255, 255), 1);
                foreach (var p in new[] { dark, light })
                {
                    for (int i = 1; i < c; i++) g.DrawLine(p, w * i / c, 0, w * i / c, h);
                    for (int i = 1; i < r; i++) g.DrawLine(p, 0, h * i / r, w, h * i / r);
                }
                using var font = new Font("Segoe UI Semibold", t.Level == 0 ? 22 : 26, GraphicsUnit.Pixel);
                using var back = new SolidBrush(System.Drawing.Color.FromArgb(190, 18, 20, 26)); using var fore = new SolidBrush(System.Drawing.Color.White);
                for (int n = 0; n < c * r; n++)
                {
                    var s = (n + 1).ToString(); var z = g.MeasureString(s, font);
                    float x = w * (n % c) / (float)c + 6, y = h * (n / c) / (float)r + 6;
                    g.FillRectangle(back, x, y, z.Width + 4, z.Height);
                    g.DrawString(s, font, fore, x + 2, y);
                }
            }
            using var ms = new MemoryStream();
            var codec = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
            using var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
            bmp.Save(ms, codec, ep);
            return ms.ToArray();
        }

        object TapKeys(TapState t)
        {
            var (c, r) = TapGrid(t);
            var rows = Grid(Enumerable.Range(0, c * r).Select(n => (object)new { text = (n + 1).ToString(), callback_data = "pc2:t:" + n }), c).ToList();
            if (t.Level > 0) rows.Add(Row(new { text = T("👆 Клик по центру"), callback_data = "pc2:t:l", style = "primary" }, B("🖱 Правый", "pc2:t:r"), B("👆👆 Двойной", "pc2:t:d")));
            rows.Add(Row(B("🔄 Обновить", "pc2:t:ref"), t.Level > 0 ? B("⬅️ Весь экран", "pc2:t:all") : B("⌨️ Клавиши", "nav:input")));
            return K(rows.ToArray());
        }

        static string TapCaption(TapState t) => t.Level == 0 ? "👆 " + T("Выбери клетку — покажу её крупнее") : "👆 " + T("Клетка крупнее, чтобы попасть точнее, или клик по центру");

        async Task TapStart(int monitor)
        {
            _thread.Value = _thread.Value > 0 ? _thread.Value : await Topic("screen");
            var all = System.Windows.Forms.Screen.AllScreens;
            var b = all[Math.Clamp(monitor, 1, all.Length) - 1].Bounds;
            var t = new TapState { Screen = b, Area = b, At = DateTime.Now };
            var jpg = await Task.Run(() => TapImage(t));
            long id = await Upload("sendPhoto", "photo", Bytes(jpg, "image/jpeg"), "screen.jpg", TapCaption(t), TapKeys(t));
            _taps[id] = t;
            foreach (var old in _taps.Where(x => (DateTime.Now - x.Value.At).TotalHours > 2).Select(x => x.Key).ToList()) _taps.TryRemove(old, out _);
        }

        async Task<string> TapButton(string arg, long msgId)
        {
            if (Need("screen") is { } n1) return n1;
            if (Need("input") is { } n2) return n2;
            if (!_taps.TryGetValue(msgId, out var t)) return Stale;
            t.At = DateTime.Now;
            string note = "";
            if (int.TryParse(arg, out var n))
            {
                var (c, r) = TapGrid(t);
                if (n < 0 || n >= c * r) return Stale;
                var cell = TapCell(t, n);
                if (cell.Width < 24 || cell.Height < 24) return T("Крупнее некуда — нажми «Клик по центру»");
                t.Area = cell; t.Level++;
            }
            else if (arg == "all") { t.Area = t.Screen; t.Level = 0; }
            else if (arg is "l" or "r" or "d")
            {
                if (t.Level == 0) return Stale;
                SetCursorPos8(t.Area.Left + t.Area.Width / 2, t.Area.Top + t.Area.Height / 2);
                await Task.Delay(40);
                PcControl.Click(right: arg == "r", dbl: arg == "d");
                note = arg == "r" ? "🖱 Правый клик" : arg == "d" ? "🖱 Двойной клик" : "🖱 Клик";
                await Task.Delay(700);   // дать окну открыться, потом показать результат
                t.Area = t.Screen; t.Level = 0;
            }
            if (TestSink == null) await EditPhoto(msgId, await Task.Run(() => TapImage(t)), TapCaption(t), TapKeys(t));
            return note;
        }

        // ------------------------------------------------------------------
        //  Видео, альбом, текст с экрана
        // ------------------------------------------------------------------

        async Task<(string Html, object Keys)?> RecordScreen(int sec, int screen)
        {
            if (ScreenRecorder.Busy) return ("🎥 Запись уже идёт — подожди её конца", null);
            if (_thread.Value <= 0) _thread.Value = await Topic("screen");
            Toast("Запись экрана для Telegram", $"{sec} с, по команде из твоего чата");
            await Action("record_video");
            var path = Path.Combine(Path.GetTempPath(), $"nisland-rec-{DateTime.Now:HHmmssfff}.mp4");
            try
            {
                var err = await ScreenRecorder.Record(screen, sec, path);
                if (err != null) return ("🎥 ⚠️ " + H(T(err)), null);
                var bytes = await File.ReadAllBytesAsync(path);
                if (bytes.Length > MaxUpload) return ("🎥 Видео больше 50 МБ — запиши короче: /rec 10", null);
                await Action("upload_video");
                await Upload("sendVideo", "video", Bytes(bytes, "video/mp4"), $"screen-{DateTime.Now:HHmmss}.mp4", $"🎥 {sec} с · {DateTime.Now:HH:mm:ss} · {Maint.Size(bytes.Length)}",
                    K(Row(B("🔁 10 с", "pc2:rec:10"), B("🔁 30 с", "pc2:rec:30"), B("📸 Снимок", "sh:0"))));
                return Sent8;
            }
            finally { try { File.Delete(path); } catch { } }
        }

        async Task<(string Html, object Keys)?> AllScreens()
        {
            int n = Math.Min(10, PcControl.ScreenCount);
            if (n < 2) { await Screenshot(0, false); return Sent8; }
            if (_thread.Value <= 0) _thread.Value = await Topic("screen");
            await Action("upload_photo");
            var shots = await Task.Run(() => Enumerable.Range(1, n).Select(i => PcControl.Screenshot(i, false)).ToList());
            var media = shots.Select((_, i) => new { type = "photo", media = $"attach://s{i}", caption = i == 0 ? $"🖥 ×{n} · {DateTime.Now:HH:mm:ss}" : null });
            if (TestSink != null) { TestSink("sendMediaGroup", JsonSerializer.Serialize(new { media }, JsonOpts)); return Sent8; }
            using var form = new MultipartFormDataContent { { new StringContent(V("chat")), "chat_id" }, { new StringContent(JsonSerializer.Serialize(media, JsonOpts)), "media" } };
            if (_thread.Value > 0) form.Add(new StringContent(_thread.Value.ToString()), "message_thread_id");
            for (int i = 0; i < shots.Count; i++) form.Add(Bytes(shots[i], "image/jpeg"), "s" + i, $"screen{i + 1}.jpg");
            using var resp = await Big.PostAsync(Api("sendMediaGroup"), form);
            if (!resp.IsSuccessStatusCode) throw new TgError(Integrations.Snip(await resp.Content.ReadAsStringAsync()), (int)resp.StatusCode);
            Toast("Снимки экранов отправлены в Telegram", null);
            return Sent8;
        }

        async Task<(string Html, object Keys)?> OcrScreen(int which)
        {
            await Action("typing");
            var text = await OcrText(await Task.Run(() => PcControl.Screenshot(which, true)));
            Toast("Текст с экрана отправлен в Telegram", null);
            if (string.IsNullOrWhiteSpace(text)) return ("🔤 На экране не нашлось текста", K(Row(B("🔄 Обновить", "sh:0"))));
            return ($"🔤 <b>{T("Текст с экрана")}</b>\n\n" + Fold(H(Cut(text, 3400))), K(Row(Copy("📱 Копировать", text), B("🧠 Спросить ИИ", "ask:ai"))));
        }

        /// <summary>Распознавание встроенным в Windows движком; языки — из профиля пользователя.</summary>
        static async Task<string> OcrText(byte[] image)
        {
            var eng = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (eng == null) return null;
            using var ms = new MemoryStream(image);
            var dec = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ms.AsRandomAccessStream());
            double k = Math.Min(1, (double)global::Windows.Media.Ocr.OcrEngine.MaxImageDimension / Math.Max(dec.PixelWidth, dec.PixelHeight));
            var tr = new global::Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = (uint)(dec.PixelWidth * k), ScaledHeight = (uint)(dec.PixelHeight * k), InterpolationMode = global::Windows.Graphics.Imaging.BitmapInterpolationMode.Fant };
            using var bmp = await dec.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, tr,
                global::Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, global::Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            var r = await eng.RecognizeAsync(bmp);
            return string.Join("\n", r.Lines.Select(l => l.Text));
        }

        // ------------------------------------------------------------------
        //  /dl — скачать на ПК
        // ------------------------------------------------------------------

        readonly ConcurrentDictionary<string, CancellationTokenSource> _downloads = new();
        static int _dlN;

        internal static string SafeName(string s)
        {
            s = Regex.Replace(s ?? "", @"[\x00-\x1f<>:""/\\|?*]", "_").Trim().TrimEnd('.');
            if (s.Length > 120) s = s[..80] + Path.GetExtension(s) is var x && x.Length <= 120 ? x : s[..100];
            return s == "" || Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "file_" + s : s;
        }

        async Task<(string Html, object Keys)?> DownloadToPc(string arg)
        {
            var url = Regex.Match(arg, @"https?://\S+").Value;
            if (url == "" && !arg.Contains(' ') && arg.Contains('.')) url = "https://" + arg;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return ("⬇️ Это не ссылка. Пример: /dl https://сайт/файл.zip", null);
            if (_downloads.Count >= 3) return ("⬇️ Уже качается три файла — подожди", null);
            var id = (++_dlN).ToString("x");
            var cts = new CancellationTokenSource(TimeSpan.FromHours(2));
            _downloads[id] = cts;
            var stop = K(Row(new { text = T("⏹ Остановить"), callback_data = "pc2:dlx:" + id, style = "danger" }));
            string name = H(Cut(uri.Host, 60));
            long msg = await Message($"⬇️ <b>{name}</b>\n{T("Подключаюсь…")}", stop, silent: true);
            if (TestSink != null) { _downloads.TryRemove(id, out _); return Sent8; }
            _ = Task.Run(async () =>
            {
                string part = null;
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) N-Island");
                    using var resp = await DlHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    if (!resp.IsSuccessStatusCode) throw new IOException($"сайт ответил {(int)resp.StatusCode}");
                    var cd = resp.Content.Headers.ContentDisposition;
                    var file = SafeName((cd?.FileNameStar ?? cd?.FileName)?.Trim('"') ?? Uri.UnescapeDataString(Path.GetFileName((resp.RequestMessage?.RequestUri ?? uri).AbsolutePath)));
                    if (!Path.HasExtension(file)) file += resp.Content.Headers.ContentType?.MediaType switch { "text/html" => ".html", "application/pdf" => ".pdf", "image/jpeg" => ".jpg", "image/png" => ".png", "video/mp4" => ".mp4", "application/zip" => ".zip", _ => "" };
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "N-Island");
                    Directory.CreateDirectory(dir);
                    long total = resp.Content.Headers.ContentLength ?? -1;
                    var free = new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace;
                    if (total > 0 && total > free - 500_000_000) throw new IOException("на диске не хватит места");
                    var path = Path.Combine(dir, file);
                    for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(file)} ({i}){Path.GetExtension(file)}");
                    part = path + ".part";
                    name = H(Cut(Path.GetFileName(path), 60));
                    long got = 0; var sw = System.Diagnostics.Stopwatch.StartNew(); var shown = DateTime.MinValue;
                    await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token))
                    await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 17, true))
                    {
                        var buf = new byte[1 << 17]; int n;
                        while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, n), cts.Token);
                            got += n;
                            if (got > free - 500_000_000) throw new IOException("на диске не хватит места");
                            if ((DateTime.Now - shown).TotalSeconds < 4) continue;
                            shown = DateTime.Now;
                            double speed = got / Math.Max(0.5, sw.Elapsed.TotalSeconds);
                            var bar = total > 0 ? $"\n{CardRenderer.Bar(100.0 * got / total)} {100 * got / total}%" : "";
                            var eta = total > 0 && speed > 0 ? " · ≈ " + Fmt.Time(TimeSpan.FromSeconds((total - got) / speed)) : "";
                            try { await Edit(msg, $"⬇️ <b>{name}</b>{bar}\n{Maint.Size(got)}{(total > 0 ? " / " + Maint.Size(total) : "")} · {Maint.Size((long)speed)}/с{eta}", stop); } catch { }
                        }
                    }
                    File.Move(part, path);
                    // пометка «из интернета»: Windows и SmartScreen проверят файл при запуске
                    try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=" + uri.GetLeftPart(UriPartial.Path) + "\r\n"); } catch { }
                    await Edit(msg, $"✅ <b>{name}</b>\n{T("Сохранено")}: {Maint.Size(got)} {T("за")} {Fmt.Time(sw.Elapsed)}\n<code>{H(path)}</code>", K(Row(B("📁 Показать папку", "d:" + Put(dir)), B("📲 Прислать сюда", "f:" + Put(path)))));
                    Toast("Файл скачан по команде из Telegram", Path.GetFileName(path));
                }
                catch (Exception e)
                {
                    try { if (part != null) File.Delete(part); } catch { }
                    try { await Edit(msg, $"⬇️ <b>{name}</b>\n" + (cts.IsCancellationRequested ? T("⏹ Остановлено") : "⚠️ " + H(T(Integrations.Reason(e)))), null); } catch { }
                }
                finally { _downloads.TryRemove(id, out _); cts.Dispose(); }
            });
            return Sent8;
        }

        static readonly HttpClient DlHttp = new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 8, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };

        // ------------------------------------------------------------------
        //  /du — что занимает место
        // ------------------------------------------------------------------

        async Task<(string, object)> FolderSizes(string path)
        {
            if (!Directory.Exists(path)) return ("Нет такой папки: " + H(path), null);
            await Action("typing");
            var until = DateTime.Now.AddSeconds(25);
            bool cut = false;
            var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var items = await Task.Run(() =>
            {
                var res = new ConcurrentBag<(string Path, long Size, int Files, bool Dir)>();
                var top = new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToList();
                Parallel.ForEach(top, new ParallelOptions { MaxDegreeOfParallelism = Rust.On ? 2 : 3 }, e =>
                {
                    if (e is FileInfo f) { res.Add((f.FullName, f.Length, 1, false)); return; }
                    int left = (int)Math.Max(1, (until - DateTime.Now).TotalMilliseconds);
                    if (Rust.DirSize(e.FullName, FileAttributes.ReparsePoint, false, left, out var t))
                    {
                        if (t.Partial != 0) cut = true;
                        res.Add((e.FullName, t.Bytes, (int)Math.Min(int.MaxValue, t.Files), true));
                        return;
                    }
                    long s = 0; int n = 0;
                    try { foreach (var x in ((DirectoryInfo)e).EnumerateFiles("*", opt)) { s += x.Length; if ((++n & 255) == 0 && DateTime.Now > until) { cut = true; break; } } } catch { }
                    res.Add((e.FullName, s, n, true));
                });
                return res.OrderByDescending(x => x.Size).ToList();
            });
            long total = items.Sum(x => x.Size);
            if (items.Count == 0) return ("📂 Пусто: " + H(path), null);
            var rows = items.Take(14).Select(x => new[] { (x.Dir ? "📁 " : "📄 ") + Cut(Path.GetFileName(x.Path), 30), Maint.Size(x.Size), total > 0 ? CardRenderer.Bar(100.0 * x.Size / total, 6) + $" {100 * x.Size / total}%" : "" });
            var parent = Path.GetDirectoryName(path.TrimEnd('\\'));
            var keys = Grid(items.Where(x => x.Dir && x.Size > 0).Take(8).Select(x => B("📁 " + Cut(Path.GetFileName(x.Path), 18), "pc2:du:" + Put(x.Path))), 2).ToList();
            keys.Add(Row(parent != null ? B("⬆️ Выше", "pc2:du:" + Put(parent)) : null, B("📂 Открыть список", "d:" + Put(path)), B("🧹 Очистка", "wg:cleanup")));
            return ($"📊 <b>{H(Cut(Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } nm ? nm : path, 60))}</b>\n{T("Всего")}: {Maint.Size(total)}{(cut ? "+" : "")}\n{T("Путь")}: <code>{H(Cut(path, 120))}</code>\n\n" +
                    Tbl(new[] { "Имя", "Размер", "Доля" }, rows) + (items.Count > 14 ? $"\n\n<i>{T("и ещё")} {items.Count - 14}</i>" : "") + (cut ? "\n\n⚠️ " + T("Папка большая — посчитано не до конца") : ""), K(keys.ToArray()));
        }

        // ------------------------------------------------------------------
        //  /askpc — вопрос на экран ПК
        // ------------------------------------------------------------------

        (string, object) AskPc(string arg)
        {
            var p = arg.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (p.Length == 0) return ("Пустой вопрос", null);
            if (TestSink != null) return ("💬 Вопрос показан на ПК", null);
            OnUi(() => AskWindow.Show(Cut(p[0], 400), p.Skip(1).Take(5).Select(x => Cut(x, 40)).ToArray(), ans =>
                _ = Message(ans == null ? $"💬 {T("Без ответа")}: {H(Cut(p[0], 120))}" : $"💬 <b>{H(Cut(p[0], 200))}</b>\n\n{T("Ответ с ПК")}: {H(Cut(ans, 1500))}").ContinueWith(_ => { })));
            return ($"💬 {T("Вопрос показан на ПК — ответ пришлю сюда")}", null);
        }

        // ------------------------------------------------------------------
        //  /chart — график картинкой
        // ------------------------------------------------------------------

        static readonly List<(DateTime At, int Cpu, int Ram, int Bat, double Down, double Up)> _hour = new();

        static void SampleHour()
        {
            lock (_hour)
            {
                if (_hour.Count > 0 && (DateTime.Now - _hour[^1].At).TotalSeconds < 55) return;
                NetSpeed.Sample();
                var s = SystemService.I;
                _hour.Add((DateTime.Now, s.CpuPercent(), s.RamPercent(), s.HasBattery ? s.BatteryPercent : -1, NetSpeed.Down / 1024, NetSpeed.Up / 1024));
                if (_hour.Count > 1440) _hour.RemoveRange(0, _hour.Count - 1440);
            }
        }

        static object ChartKeys() => K(Row(B("⚙️ Нагрузка", "pc2:chart:cpu"), B("🌐 Сеть", "pc2:chart:net"), B("🔋 Батарея", "pc2:chart:battery")), Row(B("🌦 Погода", "pc2:chart:weather"), B("⏱ Экранное время", "pc2:chart:screentime")));

        async Task<(string Html, object Keys)?> Chart(string kind)
        {
            SampleHour();
            byte[] png; string cap;
            List<(DateTime At, int Cpu, int Ram, int Bat, double Down, double Up)> h;
            lock (_hour) h = _hour.ToList();
            string[] Times() => Enumerable.Range(0, 5).Select(i => h[(h.Count - 1) * i / 4].At.ToString("HH:mm")).ToArray();
            string span = h.Count > 1 ? $"{h[0].At:HH:mm} — {h[^1].At:HH:mm}" : "";
            if (kind is "weather" or "погода")
            {
                var w = await WeatherService.Get();
                var hrs = w?.Hours.Where(x => x.T >= w.Now.AddHours(-1)).Take(25).ToList();
                if (hrs == null || hrs.Count < 3) return ("🌦 Погода недоступна", ChartKeys());
                png = ChartImage.Render($"{w.City}: {Wx.T(w.Temp)}", T("Температура на сутки вперёд"), new[] { new ChartImage.Series(T("Температура"), ChartImage.Amber, hrs.Select(x => x.Temp).ToList()) },
                    Enumerable.Range(0, 5).Select(i => hrs[(hrs.Count - 1) * i / 4].T.ToString("HH:mm")).ToArray(), v => Wx.T(v), double.NaN, double.NaN, hrs.Select(x => (double)x.Rain).ToList(), T("Вероятность дождя, 0–100%"));
                cap = $"🌦 {H(w.City)} · {Wx.T(hrs.Min(x => x.Temp))}…{Wx.T(hrs.Max(x => x.Temp))}";
            }
            else if (kind is "screentime" or "время")
            {
                var days = PcWatch.Days(7).AsEnumerable().Reverse().ToList();
                png = ChartImage.Render(T("Экранное время"), T("Часов в день за неделю"), new[] { new ChartImage.Series(T("Часы"), ChartImage.Blue, days.Select(DayHours).ToList()) },
                    Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6).ToString("ddd", Fmt.Ru)).ToArray(), v => v.ToString("0.#", Fmt.Ru));
                cap = $"⏱ {T("Сегодня")}: {DayHours(days[^1]).ToString("0.0", Fmt.Ru)} {T("ч")}";
            }
            else if (h.Count < 3) return ("📈 Данные ещё собираются: точка раз в минуту. Загляни через пару минут — или посмотри погоду.", ChartKeys());
            else if (kind is "net" or "сеть")
            {
                png = ChartImage.Render(T("Скорость сети"), span, new[] { new ChartImage.Series(T("Приём"), ChartImage.Blue, h.Select(x => x.Down).ToList()), new ChartImage.Series(T("Отдача"), ChartImage.Amber, h.Select(x => x.Up).ToList()) },
                    Times(), v => v >= 1024 ? (v / 1024).ToString("0.#", Fmt.Ru) + " МБ" : v.ToString("0") + " КБ");
                cap = $"🌐 ↓ {NetSpeed.Fmt(h[^1].Down * 1024)} · ↑ {NetSpeed.Fmt(h[^1].Up * 1024)}";
            }
            else if (kind is "battery" or "bat" or "батарея")
            {
                if (h.All(x => x.Bat < 0)) return ("🔋 У этого ПК нет батареи", ChartKeys());
                png = ChartImage.Render(T("Заряд батареи"), span, new[] { new ChartImage.Series(T("Заряд"), ChartImage.Green, h.Select(x => x.Bat < 0 ? double.NaN : x.Bat).ToList()) }, Times(), v => v + "%", 0, 100);
                cap = $"🔋 {h[^1].Bat}%";
            }
            else
            {
                png = ChartImage.Render(T("Нагрузка ПК"), span, new[] { new ChartImage.Series(T("Процессор"), ChartImage.Blue, h.Select(x => (double)x.Cpu).ToList()), new ChartImage.Series(T("Память"), ChartImage.Amber, h.Select(x => (double)x.Ram).ToList()) }, Times(), v => v + "%", 0, 100);
                cap = $"📈 {T("Процессор")} {h[^1].Cpu}% · {T("Память")} {h[^1].Ram}%";
            }
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "chart.png", cap, ChartKeys());
            return Sent8;
        }

        static double DayHours(TrackDay d) => d == null ? 0 : d.ActiveSec / 3600.0;

        // ------------------------------------------------------------------
        //  /my — свои кнопки
        // ------------------------------------------------------------------

        internal sealed class MyButton { public string Id { get; set; } public string Label { get; set; } public string Line { get; set; } }
        List<MyButton> _my;

        List<MyButton> My
        {
            get
            {
                lock (_autoGate)
                {
                    if (_my != null) return _my;
                    _my = new();
                    if (TestSink == null && St("my") is { Length: > 2 } s) try { _my = JsonSerializer.Deserialize<List<MyButton>>(s) ?? new(); } catch { }
                    return _my;
                }
            }
        }

        void SaveMy() { if (TestSink != null) return; string s; lock (_autoGate) s = JsonSerializer.Serialize(My); OnUi(() => SetSt("my", s)); }

        void AddMy(string label, string line)
        {
            lock (_autoGate) { if (My.Count >= 24) My.RemoveAt(0); My.Add(new MyButton { Id = Guid.NewGuid().ToString("N")[..6], Label = label, Line = line }); }
            SaveMy();
        }

        (string, object) MyCommand(string arg)
        {
            if (arg == "") return MyMenu(false);
            var m = Regex.Match(arg, @"^(?:add\s+)?(.{1,30}?)\s*=\s*(.+)$", RegexOptions.Singleline);
            if (!m.Success || Steps(m.Groups[2].Value).Count == 0) return ("⭐ Пример: <code>/my 🎬 Кино = /vol 30; /dnd</code>", null);
            AddMy(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim());
            return MyMenu(false);
        }

        (string, object) MyMenu(bool edit)
        {
            List<MyButton> list; lock (_autoGate) list = My.ToList();
            var rows = Grid(list.Select(b => edit ? (object)new { text = "🗑 " + Cut(b.Label, 20), callback_data = "pc2:mydel:" + b.Id, style = "danger" } : new { text = Cut(b.Label, 24), callback_data = "pc2:my:" + b.Id, style = "primary" }), 2).ToList();
            rows.Add(Row(list.Count > 0 ? B(edit ? "✅ Готово" : "✏️ Изменить", "pc2:myed:" + (edit ? "0" : "1")) : null, B("⚡ Автоматика", "nav:auto"), B("⬅️ Назад", "nav:main")));
            return ($"⭐ <b>{T("Мои кнопки")}</b>\n" + (list.Count == 0 ? T("Здесь появятся твои команды одной кнопкой.") + "\n" : string.Join("\n", list.Select(b => $"{H(b.Label)} — <code>{H(Cut(b.Line, 70))}</code>")) + "\n") +
                    $"\n💡 {T("Добавить")}: <code>/my 🎬 Кино = /vol 30; /brightness 40</code>", K(rows.ToArray()));
        }

        // ------------------------------------------------------------------
        //  /diag — почему что-то не работает и как починить
        // ------------------------------------------------------------------

        async Task<(string, object)> Diag()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            JsonElement me;
            try { me = await Call("getMe", new { }); } catch (Exception e) { return ("🩺 Telegram не отвечает: " + H(Integrations.Reason(e)), null); }
            long ms = sw.ElapsedMilliseconds;
            bool F(string k) => me.ValueKind == JsonValueKind.Object && me.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            string Y(bool v) => v ? "✅" : "▫️";
            bool inl = F("supports_inline_queries"), top = F("has_topics_enabled");
            _noTopics = false;
            int denied = FlagNames.Keys.Count(k => !Flag(k));
            var html = $"🩺 <b>{T("Проверка бота")}</b>\n" +
                $"Бот: @{H(Integrations.S(me, "username"))}\nСвязь: {ms} мс\nВид сообщений: {T(Styles.First(s => s.Key == StyleMode).Name)}\nВиджеты: {T(WidgetsBlocked ? "Telegram не принимает" : StyleMode is "auto" or "widgets" ? "включены" : "не используются")}\n" +
                $"Оформление rich: {T(_noRich ? "Telegram отказал — обычный текст" : RichOn ? "работает" : "выключено")}\nАвтоматика: {Rules.Count(r => r.On)} / {Rules.Count}\nРазрешений выключено: {denied}\n\n" +
                $"{Y(inl)} {T("Инлайн-режим: @бот в любом чате — поделиться треком или погодой")}\n{Y(top)} {T("Темы: события, ИИ и экран в отдельных ветках")}\n{Y(Flag("react"))} {T("Реакции на команды")}\n" +
                (_noRich ? "\n⚠️ " + T("Нажми «Попробовать rich снова», если обновил Telegram") : "");
            var rows = new List<object[]>
            {
                Row(B(inl ? "Выключить инлайн" : "Включить инлайн", "pc2:diagfix:" + (inl ? "inline0" : "inline1")), B(top && Flag("topics") ? "Выключить темы" : "Включить темы", "pc2:diagfix:" + (top && Flag("topics") ? "topics0" : "topics1"))),
                Row(B("📋 Обновить меню команд", "pc2:diagfix:menu"), _noRich ? B("✨ Попробовать rich снова", "pc2:diagfix:rich") : null),
                Row(B("🎨 Вид сообщений", "nav:style"), B("🔐 Разрешения", "nav:perm"), B("⬅️ Назад", "nav:set")),
            };
            return (html, K(rows.ToArray()));
        }

        async Task<string> DiagFix(string what, long msgId)
        {
            string ok;
            try
            {
                switch (what)
                {
                    case "inline1": await Call("setMySettings", new { supports_inline_queries = true, inline_query_placeholder = T("трек, погода, время…") }); _inlineOk = true; ok = "Инлайн-режим включён"; break;
                    case "inline0": await Call("setMySettings", new { supports_inline_queries = false }); _inlineOk = false; ok = "Инлайн-режим выключен"; break;
                    case "topics1": await Call("setMySettings", new { has_topics_enabled = true }); SetField(this, "topics", "1"); _noTopics = false; ok = "Темы включены"; break;
                    case "topics0": SetField(this, "topics", "0"); ok = "Всё снова в одном чате"; break;
                    case "menu": _commandsSet = false; await SetCommands(); await Call("setChatMenuButton", new { chat_id = V("chat"), menu_button = new { type = "commands" } }); return "Меню команд обновлено";
                    case "rich": _noRich = false; ok = "Пробую rich"; break;
                    default: return Stale;
                }
            }
            catch (TgError e) { return "⚠️ " + Cut(e.Message, 150) + " — " + T("это можно включить в @BotFather"); }
            var v = await Diag();
            await Edit(msgId, v.Item1, v.Item2);
            return T(ok);
        }

        // ------------------------------------------------------------------
        //  Инлайн: @бот в любом чате. Только хозяину и только то, чем делятся: трек, погода, время — без данных о ПК
        // ------------------------------------------------------------------

        async Task<List<object>> InlineResults(string q)
        {
            var res = new List<object>();
            void Add(string id, string title, string desc, string html) => res.Add(new { type = "article", id, title, description = desc, input_message_content = new { message_text = html, parse_mode = "HTML", link_preview_options = NoPreview } });
            q = (q ?? "").Trim();
            var m = MediaService.I;
            if (m.HasSession && !string.IsNullOrEmpty(m.TrackLine))
                Add("track", "🎵 " + Cut(m.TrackLine, 60), T("Поделиться тем, что играет"), $"🎵 {T("Сейчас слушаю")}: <b>{H(m.TrackLine)}</b>\n<a href=\"https://song.link/search?q={Uri.EscapeDataString(m.TrackLine)}\">{T("Найти трек")}</a>");
            if (WeatherService.Cached is { } w)
            {
                var (icon, desc) = WeatherService.Describe(w.Code);
                Add("weather", $"{icon} {w.City}: {Wx.T(w.Temp)}", T(desc), $"{icon} <b>{H(w.City)}: {Wx.T(w.Temp)}</b>, {H(T(desc))}\n" + string.Join("\n", w.Days.Take(3).Select(d => $"{Fmt.Cap(d.Day.ToString("ddd d", Fmt.Ru))}: {WeatherService.Describe(d.Code).Icon} {Wx.T(d.Max)} / {Wx.T(d.Min)}")));
            }
            Add("time", "🕐 " + DateTime.Now.ToString("HH:mm"), T("Моё местное время"), $"🕐 {T("У меня сейчас")} {DateTime.Now:HH:mm}, {DateTime.Now.ToString("dddd", Fmt.Ru)}");
            if (Regex.IsMatch(q, @"^[\d\s+\-*/().,%^]{3,60}$") && Regex.IsMatch(q, @"\d\s*[+\-*/^%]\s*[\d(]"))
                try { var r = (await Command("calc", q))?.Html; if (r != null) Add("calc", Cut(System.Net.WebUtility.HtmlDecode(Regex.Replace(r, "<[^>]+>", "")), 60), q, r); } catch { }
            if (q == "") return res;
            return res.Where(x => JsonSerializer.Serialize(x, JsonOpts).Contains(q, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(res[0]).ToList();
        }

        // ------------------------------------------------------------------
        //  Время и карта в rich-сообщениях
        // ------------------------------------------------------------------

        /// <summary>Время, которое Telegram сам покажет в поясе телефона; в обычном тексте — как есть.</summary>
        static string TgTime(DateTime at, string format = "t") => $"<tg-time unix=\"{new DateTimeOffset(at).ToUnixTimeSeconds()}\" format=\"{format}\">{at:HH:mm}</tg-time>";
        static string TgMap(double lat, double lon, int zoom) => string.Create(CultureInfo.InvariantCulture, $"<tg-map lat=\"{lat:0.#####}\" long=\"{lon:0.#####}\" zoom=\"{zoom}\"/>");

        /// <summary>Чего нет в обычном HTML Telegram: карта — убрать, время — текстом, раздел — заголовок и цитата.</summary>
        static string Plainer(string html)
        {
            if (html == null || html.IndexOf('<') < 0) return html;
            html = Regex.Replace(html, @"<tg-map[^>]*/>\n?", "");
            html = Regex.Replace(html, @"</?tg-time[^>]*>", "");
            return Regex.Replace(html, @"<details[^>]*><summary>(.*?)</summary>\n?(.*?)\n?</details>", m => $"<b>{Regex.Replace(m.Groups[1].Value, "</?b>", "")}</b>\n{m.Groups[2].Value}", RegexOptions.Singleline);
        }
    }
}
