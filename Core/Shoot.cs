using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NIsland.Core
{
    /// <summary>
    /// Съёмка интерфейса для проверки: NISLAND_SHOOT=папка снимает все разделы настроек, центра и страницы чёлки
    /// целиком (со всей прокруткой) и закрывает программу. Работает только со своей папкой данных (NISLAND_DATA).
    /// NISLAND_SHOOT_WHAT = settings | center | island, NISLAND_SHOOT_ONLY = ключи через запятую.
    /// NISLAND_SHOOT_WINDOW = снимать окно целиком, NISLAND_SHOOT_SCALE = во сколько раз крупнее.
    /// </summary>
    static partial class Shoot
    {
        internal static string Env(string n) => Environment.GetEnvironmentVariable(n) ?? "";

        public static bool Asked => Env("NISLAND_SHOOT") != "" && Env("NISLAND_DATA") != "";

        public static async void Run()
        {
            string dir = Env("NISLAND_SHOOT");
            try
            {
                Directory.CreateDirectory(dir);
                Controls.Glider.Flat = true;
                var only = Env("NISLAND_SHOOT_ONLY").Split(',', StringSplitOptions.RemoveEmptyEntries);
                // «0/2» — первая половина страниц: две программы снимают их вдвое быстрее
                var half = Env("NISLAND_SHOOT_PART").Split('/');
                int part = half.Length == 2 ? int.Parse(half[0]) : 0, parts = half.Length == 2 ? int.Parse(half[1]) : 1, n = 0;
                bool Mine(string key) => (only.Length == 0 || only.Contains(key)) && n++ % parts == part;
                await Task.Delay(1500);
                if (Env("NISLAND_SHOOT_MUSIC") != "") { Services.MediaService.I.Demo(); Services.TrackBook.I.Demo(); Services.AudioCapture.I.Demo = true; }
                if (Env("NISLAND_SHOOT_WHAT") == "notify")
                {
                    foreach (var (name, wait) in App.Island.DemoNotify())
                    {
                        await Task.Delay(wait);
                        Save(App.Island.Island, Colors.Transparent, Path.Combine(dir, "p-" + name + ".png"));
                    }
                }
                else if (Env("NISLAND_SHOOT_WHAT") == "glide") { Controls.Glider.Flat = false; await Glide(dir); }
                else if (Env("NISLAND_SHOOT_WHAT") == "lag") await Lag(dir);
                else if (Env("NISLAND_SHOOT_WHAT") == "fields") await FieldCrawl.Run(dir);
                else if (Env("NISLAND_SHOOT_WHAT") == "lang") await Untranslated(dir);
                else if (Env("NISLAND_SHOOT_WHAT") == "viz")
                {
                    VisualizerWindow.Open();
                    foreach (var (name, w, h, tab) in new[] { ("dock", 1100, 660, ""), ("cover", 1100, 660, ""), ("lyrics", 1100, 660, ""), ("split", 1100, 660, ""), ("styles", 1100, 660, "styles"), ("color", 1100, 660, "color"), ("fx", 1100, 660, "fx"), ("sound", 1100, 660, "sound"), ("view", 1100, 660, "view"), ("text", 1100, 660, "text"), ("audio", 1100, 660, "audio"), ("player", 1100, 660, "player"), ("songs", 1100, 660, "songs"), ("looks", 1100, 660, "looks"), ("vinyl", 1100, 660, ""), ("small", 560, 360, ""), ("mini", 380, 214, "") })
                    {
                        if (!Mine(name)) continue;
                        Store.Settings.VizLayout = name is "cover" or "lyrics" or "split" ? name : name == "vinyl" ? "cover" : "scene";
                        Store.Settings.VizCoverShape = name == "vinyl" ? "vinyl" : "round";
                        VisualizerWindow.Stage(w, h, tab);
                        await Task.Delay(tab == "styles" ? 9000 : 1800);
                        Save((FrameworkElement)VisualizerWindow.Current.Content, Colors.Transparent, Path.Combine(dir, "p-" + name + ".png"));
                    }
                }
                else if (Env("NISLAND_SHOOT_WHAT") == "picker")
                {
                    var box = SettingsWindow.SoundPopup(App.Island.Island, "drop", "Как у всех", _ => { });
                    await Task.Delay(900);
                    Save(box, Colors.Transparent, Path.Combine(dir, "p-picker.png"));
                }
                else if (Env("NISLAND_SHOOT_WHAT") == "chat") await ShootChat(dir);
                else if (Env("NISLAND_SHOOT_WHAT") == "windows") await ShootWindows(dir);
                else if (Env("NISLAND_SHOOT_WHAT") == "island")
                {
                    foreach (var (key, _, on) in App.Island.PageList())
                    {
                        if (!on || !Mine(key)) continue;
                        App.Island.Expand(key, true);
                        await Task.Delay(1200);
                        Save(App.Island.Island, Colors.Transparent, Path.Combine(dir, "p-" + key + ".png"));
                        var (all, dead) = Services.SelfTest.DeadButtons(App.Island.Island);
                        File.AppendAllText(Path.Combine(dir, "buttons.txt"), $"{key}\t{all}\t{string.Join("; ", dead)}\n");
                        if (key == "media" && Env("NISLAND_SHOOT_MUSIC") != "" && App.Island.PageOf("media") is Pages.MediaPage player)
                            foreach (var tab in new[] { "played", "fav", "mix", "song", "sum" })
                            {
                                if (tab == "mix" && Services.MediaService.I.Tracks == null) continue;
                                player.ShowHistory(tab);
                                await Task.Delay(tab == "song" ? 3500 : 700);
                                Save(App.Island.Island, Colors.Transparent, Path.Combine(dir, "p-media-" + tab + ".png"));
                            }
                    }
                }
                else
                {
                    bool center = Env("NISLAND_SHOOT_WHAT") == "center";
                    var w = new SettingsWindow(center) { ShowActivated = false };
                    w.Show();
                    foreach (var key in w.SectionKeys)
                    {
                        if (!Mine(key)) continue;
                        w.Open(key);
                        await Task.Delay(key == "overview" ? 20000 : center || key == "agents" ? 6000 : 650);
                        if (Env("NISLAND_SHOOT_CLICK") != "") await Press(w.PageRoot);
                        Save(Env("NISLAND_SHOOT_WINDOW") != "" ? (FrameworkElement)w.Content : w.PageRoot, Looks.Bg, Path.Combine(dir, (center ? "c-" : "s-") + key + ".png"));
                    }
                }
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
            File.WriteAllText(Path.Combine(dir, "done-" + Env("NISLAND_SHOOT_WHAT") + ".txt"), "ok");
            App.Quit();
        }

        /// <summary>
        /// Нажать кнопки страницы перед снимком: NISLAND_SHOOT_CLICK = надписи через «;», NISLAND_SHOOT_WAIT = сколько секунд ждать ответа,
        /// NISLAND_SHOOT_TYPE = «номер поля=текст» через «;» — что впечатать до нажатия.
        /// </summary>
        static async Task Press(DependencyObject root)
        {
            IEnumerable<DependencyObject> All(DependencyObject o)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
                {
                    var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
                    yield return c;
                    foreach (var x in All(c)) yield return x;
                }
            }
            var boxes = All(root).OfType<System.Windows.Controls.TextBox>().Where(b => !b.IsReadOnly).ToList();
            foreach (var t in Env("NISLAND_SHOOT_TYPE").Split(';', StringSplitOptions.RemoveEmptyEntries))
                boxes[int.Parse(t[..t.IndexOf('=')])].Text = t[(t.IndexOf('=') + 1)..];
            // «Раз;Два>Три» — сначала нажать первые две кнопки, подождать и нажать третью
            foreach (var step in Env("NISLAND_SHOOT_CLICK").Split('>'))
            {
                var names = step.Split(';');
                foreach (var b in All(root).OfType<System.Windows.Controls.Primitives.ButtonBase>().Where(b => b.IsEnabled && names.Contains(b.Content as string ?? (b.Content as System.Windows.Controls.TextBlock)?.Text)).ToList())
                    if (b is System.Windows.Controls.RadioButton rb) rb.IsChecked = true;
                    else b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(1000 * (int.TryParse(Env("NISLAND_SHOOT_WAIT"), out var s) ? s : 10));
            }
        }

        /// <summary>
        /// Плавность переключения разделов: паузы между кадрами капли, пока основной поток строит страницу, и снимки списка с экрана по ходу дела.
        /// </summary>
        static async Task Glide(string dir)
        {
            var log = new System.Text.StringBuilder();
            var w = new SettingsWindow(false) { ShowActivated = false, Topmost = true };
            w.Show();
            await Task.Delay(1800);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var at = new List<(double T, double Took)>();
            Controls.LiquidDrop.Seen = took => { lock (at) at.Add((watch.Elapsed.TotalMilliseconds, took)); };
            foreach (int round in new[] { 1, 2 })
                foreach (var key in new[] { "appearance", "music", "general", "sounds", "modes", "agents", "mascot" })
                {
                    lock (at) at.Clear();
                    double t0 = watch.Elapsed.TotalMilliseconds;
                    if (round == 2) Film(w.NavRoot, Path.Combine(dir, "p-" + key), 12, 40);
                    w.Pick(key);
                    await Task.Delay(round == 2 ? 1500 : 1000);
                    lock (at)
                    {
                        var gaps = at.Zip(at.Skip(1), (a, b) => b.T - a.T).ToList();
                        log.AppendLine(at.Count < 2 ? $"{round} {key}: стекла не было" : $"{round} {key,-11} старт {at[0].T - t0,4:0} мс, кадров {at.Count,3}, пауза до {gaps.Max(),3:0} мс, дольше 34 мс — {gaps.Count(x => x > 34)}, кадр {at.Average(x => x.Took):0.0} мс");
                    }
                }
            // только капля, страница на месте
            for (int i = 0; i < 4; i++)
            {
                lock (at) at.Clear();
                ((Controls.Glider)w.NavRoot).MoveTo(new Rect(8, 60 + i % 2 * 300, 210, 36), true);
                await Task.Delay(1000);
                lock (at) { var gaps = at.Zip(at.Skip(1), (a, b) => b.T - a.T).ToList(); log.AppendLine($"капля одна: кадров {at.Count}, пауза до {gaps.Max():0} мс, дольше 34 мс — {gaps.Count(x => x > 34)}, кадр {at.Average(x => x.Took):0.0} мс"); }
            }
            // переключатели внутри страниц: выбираем следующий вариант и снимаем полосу
            int n = 0;
            foreach (var key in new[] { "modes", "appearance", "visual" })
            {
                w.Pick(key);
                await Task.Delay(1500);
                var rails = Inside<Controls.Glider>(w.PageRoot).Where(g => Inside<RadioButton>(g).Count() > 2).Take(1).ToList();
                foreach (var g in rails)
                {
                    g.BringIntoView();
                    await Task.Delay(400);
                    Film(g, Path.Combine(dir, "p-rail" + n++), 12, 45);
                    var all = Inside<RadioButton>(g).ToList();
                    int i = all.FindIndex(r => r.IsChecked == true);
                    all[i <= 0 ? all.Count - 1 : 0].IsChecked = true;
                    await Task.Delay(1500);
                }
            }
            w.Close();
            // полоса страниц острова: и капля едет, и сама лента
            var pages = App.Island.PageList().Where(p => p.On).Select(p => p.Key).ToList();
            foreach (int i in new[] { 0, 2, 5, 6, 3 })
            {
                if (i >= pages.Count) continue;
                if (i > 0 && Inside<Controls.Glider>(App.Island.Marks).FirstOrDefault() is { } bar) Film(bar, Path.Combine(dir, "p-bar" + i), 12, 45);
                App.Island.Expand(pages[i], true);
                await Task.Delay(1600);
            }
            File.WriteAllText(Path.Combine(dir, "glide.txt"), log.ToString());
        }

        /// <summary>
        /// Рывки плеера: паузы между кадрами окна и сколько времени основной поток занят. Раскрытие, спокойная игра, вкладки, сворачивание.
        /// </summary>
        static async Task Lag(string dir)
        {
            var at = new List<double>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan last = default;
            CompositionTarget.Rendering += (_, e) =>
            {
                var t = ((RenderingEventArgs)e).RenderingTime;
                if (t == last) return;
                last = t;
                at.Add(watch.Elapsed.TotalMilliseconds);
            };
            double busy = 0, began = 0;
            var hooks = App.Current.Dispatcher.Hooks;
            int deep = 0;
            hooks.OperationStarted += (_, __) => { if (deep++ == 0) began = watch.Elapsed.TotalMilliseconds; };
            hooks.OperationCompleted += (_, __) => { if (--deep == 0) busy += watch.Elapsed.TotalMilliseconds - began; };
            var log = new System.Text.StringBuilder();
            async Task Part(string name, int ms, Action act)
            {
                at.Clear(); busy = 0;
                double t0 = watch.Elapsed.TotalMilliseconds;
                act();
                await Task.Delay(ms);
                var gaps = at.Zip(at.Skip(1), (a, b) => b - a).ToList();
                if (gaps.Count == 0) { log.AppendLine(name + ": кадров не было"); return; }
                gaps.Sort();
                log.AppendLine($"{name,-12} кадров/с {gaps.Count * 1000.0 / (at[^1] - at[0]),3:0}  95% до {gaps[(int)(gaps.Count * 0.95)],3:0} мс  худший {gaps[^1],3:0}  дольше 25 мс {gaps.Count(g => g > 25),2}  занят {100 * busy / (watch.Elapsed.TotalMilliseconds - t0),3:0}%");
            }
            if (Env("NISLAND_SHOOT_ONLY") == "window")
            {
                App.Island.Collapse();
                VisualizerWindow.Open();
                await Task.Delay(1500);
                foreach (var (name, layout) in new[] { ("рисунок", "scene"), ("обложка", "cover"), ("текст", "lyrics"), ("пополам", "split") })
                {
                    Store.Settings.VizLayout = layout;
                    VisualizerWindow.Stage(1100, 660, "");
                    await Task.Delay(1500);
                    await Part(name, 4000, () => { });
                }
                Store.Settings.VizLayout = "scene";
                await Part("панель", 1500, () => VisualizerWindow.Stage(1100, 660, "fx"));
                await Part("размер", 1500, () => VisualizerWindow.Stage(900, 560, ""));
                File.WriteAllText(Path.Combine(dir, "lag.txt"), log.ToString());
                return;
            }
            foreach (int round in new[] { 1, 2 })
            {
                await Part("раскрытие", 1200, () => App.Island.Expand("media", true));
                await Part("играет", 8000, () => { });
                await Part("свернуть", 1000, () => App.Island.Collapse());
                await Part("в покое", 2500, () => { });
            }
            File.WriteAllText(Path.Combine(dir, "lag.txt"), log.ToString());
        }

        /// <summary>Открыть все страницы и записать надписи, в которых осталась кириллица: язык берётся из настроек.</summary>
        static bool Foreign(string s) => I18n.Current == "uk" ? s.Any(c => c is 'ы' or 'э' or 'ё' or 'ъ' or 'Ы' or 'Э' or 'Ё' or 'Ъ') : s.Any(c => c is >= 'а' and <= 'я' or >= 'А' and <= 'Я');

        static async Task Untranslated(string dir)
        {
            var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
            void Look(string where, DependencyObject root)
            {
                foreach (var e in Inside<FrameworkElement>(root))
                    foreach (var t in new[] { (e as TextBlock)?.Text, e.ToolTip as string, (e as TextBox)?.Tag as string, (e as ContentControl)?.Content as string })
                    {
                        // свёрнутое ещё не раскладывалось и потому не переведено — смотрим, что получится, когда его раскроют
                        if (t == null || e.Tag is "no-translate" || !Foreign(I18n.T(t))) continue;
                        seen.TryAdd(I18n.T(t), where);
                    }
            }
            foreach (bool center in new[] { false, true })
            {
                var w = new SettingsWindow(center) { ShowActivated = false };
                w.Show();
                foreach (var key in w.SectionKeys)
                {
                    w.Open(key);
                    await Task.Delay(center ? 2500 : 700);
                    Look((center ? "c-" : "s-") + key, (DependencyObject)w.Content);
                }
                w.Close();
            }
            foreach (var (key, _, _) in App.Island.PageList())
            {
                App.Island.Expand(key, true);
                await Task.Delay(1200);
                Look("p-" + key, App.Island.Island);
            }
            File.WriteAllLines(Path.Combine(dir, "lang.txt"), seen.Select(p => p.Value + "\t" + p.Key.Replace("\n", " / ")));
        }

        static IEnumerable<T> Inside<T>(DependencyObject at) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var c = VisualTreeHelper.GetChild(at, i);
                if (c is T t) yield return t;
                foreach (var x in Inside<T>(c)) yield return x;
            }
        }

        /// <summary>Снять кусок своего окна с экрана несколько раз подряд — из другого потока, чтобы не мешать.</summary>
        static void Film(FrameworkElement el, string path, int count, int every)
        {
            var host = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(el));
            var p = host.PointToScreen(new Point());
            double k = VisualTreeHelper.GetDpi(el).DpiScaleX;
            int iw = (int)(host.ActualWidth * k), ih = (int)(host.ActualHeight * k);
            new System.Threading.Thread(() =>
            {
                using var all = new System.Drawing.Bitmap(iw * 6, ih * ((count + 5) / 6));
                using var g = System.Drawing.Graphics.FromImage(all);
                for (int i = 0; i < count; i++)
                {
                    g.CopyFromScreen((int)p.X, (int)p.Y, i % 6 * iw, i / 6 * ih, new System.Drawing.Size(iw, ih));
                    System.Threading.Thread.Sleep(every);
                }
                all.Save(path + ".png");
            }) { IsBackground = true }.Start();
        }

        static void Save(FrameworkElement el, Color bg, string path)
        {
            if (el == null || el.ActualWidth < 2 || el.ActualHeight < 2) return;
            double h = Math.Min(el.ActualHeight, 6000);
            el.BeginAnimation(UIElement.OpacityProperty, null);   // страница появляется плавно — снимаем сразу проявленной
            el.Opacity = 1;
            el.UpdateLayout();
            var at = VisualTreeHelper.GetOffset(el);              // сдвиг внутри родителя кисть тоже учитывает
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                var all = new Rect(0, 0, el.ActualWidth + 24, h + 24);
                dc.DrawRectangle(new SolidColorBrush(bg.A == 0 ? Color.FromRgb(0x30, 0x40, 0x4A) : bg), null, all);
                dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X, at.Y, el.ActualWidth, h) }, null, new Rect(12, 12, el.ActualWidth, h));
            }
            double k = double.TryParse(Env("NISLAND_SHOOT_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 1;   // для README — крупнее
            var bmp = new RenderTargetBitmap((int)((el.ActualWidth + 24) * k), (int)((h + 24) * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(path);
            enc.Save(f);
        }
    }
}
