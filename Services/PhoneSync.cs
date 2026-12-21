using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Link;
using NIsland.Pages;

namespace NIsland.Services
{
    /// <summary>
    /// Связь с N-Island Launcher на Android-телефоне (протокол и защита — в PhoneLink.cs). Включается в настройках «Телефон»;
    /// пока выключена, программа не слушает сеть. Всё приходящее с телефона показывается на островке, а что телефону
    /// разрешено делать на компьютере, решают переключатели раздела.
    /// </summary>
    public static class PhoneSync
    {
        static PhoneLink _link;
        static PhoneScreenWindow _screen;
        static bool _hooked;

        /// <summary>Что-то поменялось: телефон подключился, ушёл, прислал заряд или музыку. Для страницы настроек.</summary>
        public static event Action Changed;
        public static bool Running => _link != null;
        public static Phone[] Phones => _link?.Phones.ToArray() ?? Array.Empty<Phone>();
        public static (string Id, string Name)[] Known => _link?.Known.Select(k => (k.Key, k.Value)).ToArray() ?? Array.Empty<(string, string)>();
        public static string Inbox => _link?.Inbox ?? "";

        /// <summary>Запуск программы: подписаться на настройки и включить связь, если человек её включил.</summary>
        public static void Init()
        {
            if (!_hooked)
            {
                _hooked = true;
                PhoneScreenWindow.Tr = I18n.T;
                Store.Settings.PropertyChanged += (_, e) => { if (e.PropertyName?.StartsWith("Phone") == true) Apply(); };
            }
            Apply();
        }

        public static void Apply()
        {
            if (Store.Settings.PhoneOn) Start(); else Stop();
            Rules();
        }

        static void Start()
        {
            if (_link != null) return;
            try
            {
                var l = new PhoneLink(Path.Combine(Store.Dir, "phone")) { Name = Environment.MachineName };
                // проверочная копия (NISLAND_DATA) не трогает настоящие «Загрузки»
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NISLAND_DATA"))) l.Inbox = Path.Combine(Store.Dir, "inbox");
                l.AskCode = Ask;
                l.SetClipboard = s => Ui(() => { try { Clipboard.SetText(s); } catch { } });
                l.GetClipboard = () => { string r = null; try { Application.Current?.Dispatcher.Invoke(() => { try { r = Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch { } }); } catch { } return r; };
                l.Got += (p, t, j) => { if (t != "status" && t != "media") Log.Info("phone got: " + t); Ui(() => Got(p, t, j)); };
                l.Joined += p => Ui(() => { Toast(p.Name, I18n.T("Телефон подключён")); Changed?.Invoke(); });
                l.Left += p => Ui(() => Changed?.Invoke());
                l.FileSaved += (p, path) => Ui(() => Toast(I18n.T("Файл с телефона"), Path.GetFileName(path)));
                l.PhoneScreen += (p, jpg, w, h) => Ui(() => ShowScreen(p, jpg));
                l.Log += s => Log.Info("phone: " + s);
                _link = l;
                Rules();
                // для проверки с эмулятором можно слушать только этот компьютер: тогда брандмауэр не спрашивает про сеть
                l.Start(Environment.GetEnvironmentVariable("NISLAND_PHONE_LOOPBACK") == "1" ? System.Net.IPAddress.Loopback : null);
            }
            catch (Exception ex)
            {
                Log.Info("phone start failed: " + ex.Message);
                try { _link?.Dispose(); } catch { }
                _link = null;
                Toast(I18n.T("Связь с телефоном не запустилась"), I18n.T("Порт 47820 занят другой программой"));
            }
            Changed?.Invoke();
        }

        public static void Stop()
        {
            if (_link == null) return;
            try { _link.Dispose(); } catch { }
            _link = null;
            try { _screen?.Close(); } catch { }
            _screen = null;
            Changed?.Invoke();
        }

        /// <summary>Переключатели раздела → что телефону можно на компьютере.</summary>
        static void Rules()
        {
            if (_link == null) return;
            var s = Store.Settings; var a = _link.Allow;
            a.Media = s.PhoneMedia; a.Volume = s.PhoneVolume; a.Input = s.PhoneInput; a.Lock = s.PhoneLock; a.Power = s.PhonePower;
            a.Open = s.PhoneOpen; a.Find = s.PhoneFind; a.Clip = s.PhoneClip; a.Screen = s.PhoneScreen; a.Files = s.PhoneFiles;
        }

        static void Got(Phone p, string type, JsonObject j)
        {
            string S(string k) => (string)j[k] is { } v ? v.Trim() : "";
            switch (type)
            {
                case "notif":
                    if (!Store.Settings.PhoneNotif) return;
                    var title = S("title"); var app = S("app");
                    Toast(title.Length > 0 ? title : app, S("text").Length > 0 ? S("text") : app);
                    break;
                case "call":
                    if (!Store.Settings.PhoneCalls) return;
                    if ((bool?)j["incoming"] ?? true) Toast(S("who").Length > 0 ? S("who") : I18n.T("Неизвестный номер"), I18n.T("Звонок на телефон"));
                    break;
                case "text":
                    if (S("text").Length > 0) Toast(I18n.T("Текст с телефона"), S("text"));
                    break;
                case "find":
                    // телефон зовёт компьютер: три коротких звука и надпись на островке
                    Toast(p.Name, I18n.T("Телефон ищет этот компьютер"));
                    _ = Ring();
                    break;
                case "status":
                case "media":
                    Changed?.Invoke();
                    break;
            }
        }

        static async Task Ring()
        {
            for (int i = 0; i < 3; i++) { try { System.Media.SystemSounds.Exclamation.Play(); } catch { } await Task.Delay(700); }
        }

        static void ShowScreen(Phone p, byte[] jpg)
        {
            if (_screen == null || _screen.IsDisposed)
            {
                _screen = new PhoneScreenWindow(p.Name);
                _screen.FormClosed += (_, __) => { var ph = Phones.FirstOrDefault(x => x.Id == p.Id); ph?.Post("cast.stop"); _screen = null; };
                _screen.Show();
            }
            _screen.Show(jpg);
        }

        // ------------------------------------------------------------------ команды со страницы настроек

        public static void Find(Phone p) => p.Post("find");
        public static void SendClipboard(Phone p)
        {
            string s = null; try { s = Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch { }
            if (string.IsNullOrEmpty(s)) { Toast(I18n.T("Буфер обмена пуст"), I18n.T("Скопируйте текст и нажмите ещё раз")); return; }
            p.Post("clip", new JsonObject { ["text"] = s.Length > 100_000 ? s[..100_000] : s });
            Toast(p.Name, I18n.T("Буфер обмена отправлен на телефон"));
        }
        public static void Forget(string id) { _link?.Forget(id); Changed?.Invoke(); }

        public static async void SendFile(Phone p)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = I18n.T("Файл на телефон") };
            if (d.ShowDialog() != true || _link == null) return;
            var name = Path.GetFileName(d.FileName);
            Toast(p.Name, I18n.T("Отправляю: ") + name);
            bool ok;
            try { ok = await _link.SendFile(p, d.FileName); } catch (Exception ex) { Log.Info("phone file: " + ex.Message); ok = false; }
            Toast(ok ? I18n.T("Файл на телефоне") : I18n.T("Файл не отправлен"), name);
        }

        // ------------------------------------------------------------------ первая встреча: код

        static Task<bool> Ask(string phone, string code)
        {
            var done = new TaskCompletionSource<bool>();
            Ui(() =>
            {
                Window w = null;
                try
                {
                    bool answered = false;
                    void Finish(bool yes) { if (answered) return; answered = true; done.TrySetResult(yes); try { w.Close(); } catch { } }
                    var ink = new SolidColorBrush(Color.FromRgb(240, 241, 244)); var dim = new SolidColorBrush(Color.FromRgb(150, 155, 166));
                    w = new Window
                    {
                        WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = true,
                        Title = "N-Island", SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterScreen, MaxWidth = 460,
                    };
                    var col = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
                    col.Children.Add(new TextBlock { Text = I18n.T("Подключить телефон?"), Foreground = dim, FontSize = 12 });
                    col.Children.Add(new TextBlock { Text = phone, Foreground = ink, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });
                    col.Children.Add(new TextBlock { Text = I18n.T("Совпадает ли код с кодом на телефоне?"), Foreground = dim, FontSize = 13, TextWrapping = TextWrapping.Wrap });
                    col.Children.Add(new TextBlock { Text = code.Length == 6 ? code[..3] + " " + code[3..] : code, Foreground = ink, FontSize = 40, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 16), FontFamily = new FontFamily("Consolas") });
                    var row = new WrapPanel();
                    Button Btn(string text, bool main, bool yes)
                    {
                        var b = new Button { Content = text, FontSize = 14, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, Style = UI.St(main ? "AccentBtn" : "PillBtn") };
                        b.Click += (_, __) => Finish(yes);
                        return b;
                    }
                    row.Children.Add(Btn(I18n.T("Совпадает"), true, true));
                    row.Children.Add(Btn(I18n.T("Нет"), false, false));
                    col.Children.Add(row);
                    w.Content = new Border { Background = new SolidColorBrush(Color.FromRgb(28, 29, 33)), CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1), Child = col };
                    w.KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(false); };
                    w.MouseLeftButtonDown += (_, __) => { try { w.DragMove(); } catch { } };
                    w.Closed += (_, __) => done.TrySetResult(false);
                    w.Show(); w.Activate();
                    // телефон ждёт ответа полторы минуты
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
                    t.Tick += (_, __) => { t.Stop(); Finish(false); };
                    t.Start();
                }
                catch (Exception ex) { Log.Info("phone ask: " + ex.Message); done.TrySetResult(false); }
            });
            return done.Task;
        }

        static void Toast(string title, string sub) => Ui(() => App.Island?.Toast("\uE8EA", title, sub));
        static void Ui(Action a) { try { Application.Current?.Dispatcher.BeginInvoke(a); } catch { } }
    }
}
