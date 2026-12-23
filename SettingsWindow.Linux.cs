using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public partial class SettingsWindow
    {
        static (CancellationTokenSource Stop, double Part)? _linuxLoad;   // закачка переживает уход со страницы
        static string _linuxDir = Linux.Home;
        static bool _linuxShell;

        /// <summary>Компьютер агента. Пока не поставлен — одно объяснение и одна кнопка.</summary>
        UIElement LinuxSec() => !Linux.Can ? UI.Text(I18n.T("Компьютер агента работает только на 64-битной Windows."), 13, false, UI.Dim).Wrap() : Linux.Installed ? LinuxReady() : LinuxOffer();

        UIElement LinuxOffer()
        {
            var act = UI.Pill("", null, true).HA(HorizontalAlignment.Left);
            var note = UI.Text("", 12.5, false, UI.Dim).Wrap();
            void Fill()
            {
                act.Content = _linuxLoad == null ? $"{I18n.T("Скачать")} · {Linux.Mb} {I18n.T("МБ")}" : I18n.T("Отменить");
                note.Text = _linuxLoad is { } l ? l.Part < 0.8 ? $"{I18n.T("Скачиваю")} · {l.Part / 0.8 * 100:0}%" : I18n.T("Распаковываю…") : I18n.T("На диске займёт около 250 МБ. Удаляется одной кнопкой.");
            }
            act.Click += async (_, __) =>
            {
                if (_linuxLoad is { } l) { l.Stop.Cancel(); return; }
                var stop = new CancellationTokenSource();
                _linuxLoad = (stop, 0); Fill();
                try
                {
                    await Linux.Install(new Progress<double>(v => { if (_linuxLoad != null) { _linuxLoad = (stop, v); Fill(); } }), stop.Token);
                    S.LinuxOn = true;
                    App.Island?.Toast("\uE977", "Компьютер агента", "Готов. Попроси агента что-нибудь посчитать или нарисовать график");
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { App.Island?.Toast("\uE977", "Не установилось", e.Message); }
                finally { _linuxLoad = null; stop.Dispose(); Fill(); }
                if (Linux.Installed && _current == "linux") Open("linux");
            };
            Fill();
            return Panel(
                Group("Компьютер агента",
                    Wide("Зачем он", "Отдельный маленький компьютер внутри N-Island. Агент считает на нём, пишет и запускает код, строит графики и обрабатывает файлы — а твой Windows при этом не трогает.", null),
                    Wide("Это безопасно?", "Он не видит твоих файлов и домашней сети. Файл попадает туда или обратно, только если ты разрешил. Права администратора не нужны.", null),
                    Wide("Нужен ли он", "Нет, это по желанию: чат, агент и Slipstream работают и без него.", null),
                    Wide(null, null, UI.Col(act, note.M(2, 8, 0, 0)))));
        }

        UIElement LinuxReady()
        {
            // ---- состояние
            var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
            var state = UI.Text("", 13.5).VA(VerticalAlignment.Center);
            var power = UI.Pill("", null).VA(VerticalAlignment.Center);
            async void Try(Func<Task> f) { try { await f(); } catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or OperationCanceledException) { App.Island?.Toast("\uE977", "Компьютер агента", e.Message); } }
            void Fill()
            {
                bool on = Linux.Now == Linux.State.On;
                dot.Fill = on ? UI.Hex("#30D158") : Linux.Now == Linux.State.Off ? UI.Hex("#8E8E93") : UI.Hex("#FF9F0A");
                state.Text = Linux.Now switch
                {
                    Linux.State.Starting => I18n.T("Включается…"),
                    Linux.State.Stopping => I18n.T("Засыпает…"),
                    Linux.State.On => Linux.Doing == "" ? I18n.T("Включён, ждёт") : I18n.T("Работает") + ": " + Linux.Doing,
                    _ => I18n.T("Спит. Включится сам, когда понадобится агенту"),
                };
                power.Content = I18n.T(on ? "Усыпить" : "Включить");
                power.IsEnabled = Linux.Now is Linux.State.On or Linux.State.Off;
            }
            power.Click += (_, __) => Try(() => Linux.Now == Linux.State.On ? Linux.Stop(true) : Linux.Start());
            var top = UI.Grid("a,*,a").Add(dot.M(0, 0, 10, 0), state.Own().At(0, 1), power.At(0, 2)).M(0, 4, 0, 4);
            void Again() => Dispatcher.BeginInvoke(new Action(Fill));
            Linux.Changed += Again;
            top.Unloaded += (_, __) => Linux.Changed -= Again;
            Fill();

            var used = UI.Text("", 13, false, UI.Dim).Own().VA(VerticalAlignment.Center);
            used.Loaded += async (_, __) => used.Text = $"{await Task.Run(Linux.Used)} {I18n.T("МБ")}";

            var allow = new CheckBox { Style = UI.St("Switch"), IsChecked = S.LinuxOn };
            allow.Click += (_, __) => S.LinuxOn = allow.IsChecked == true;

            // ---- куда ходил
            var seen = new StackPanel();
            void Visits()
            {
                seen.Children.Clear();
                var all = Linux.Gate.Seen;
                if (all.Count == 0) { seen.Children.Add(UI.Text("Пока никуда не ходил.", 12.5, false, UI.Dim)); return; }
                foreach (var v in all.Take(8)) seen.Children.Add(UI.Grid("*,a").Add(UI.Text(v.Host, 12.5).Own(), UI.Text(v.Open ? "открыт" : "закрыт", 12, false, v.Open ? UI.Dim : UI.Hex("#FF9F0A")).At(0, 1)).M(0, 2, 0, 2));
            }
            Visits();
            seen.Live(TimeSpan.FromSeconds(3), () => { Visits(); return Task.CompletedTask; });

            return Panel(
                Group("Компьютер агента",
                    Wide(null, null, top),
                    Row("Давать агенту", "Агент и Slipstream смогут считать и запускать код на нём", allow),
                    Row("Интернет для него", "Домашняя сеть и этот ПК закрыты для него всегда", UI.Tabs(new[] { ("off", "Нет"), ("shops", "Только программы"), ("all", "Весь") }, S.LinuxNet, v => S.LinuxNet = v)),
                    Row("Память", "Больше — для тяжёлых расчётов. Применится при следующем включении", UI.Tabs(new[] { ("256", "256 МБ"), ("512", "512 МБ"), ("1024", "1 ГБ") }, S.LinuxMb.ToString(), v => { S.LinuxMb = int.Parse(v); Linux.Forget(); })),
                    Row("Засыпать без дела через", "Во сне не тратит ни память, ни процессор и помнит всё открытое", UI.Tabs(new[] { ("1", "1 мин"), ("5", "5 мин"), ("30", "30 мин") }, S.LinuxNap.ToString(), v => S.LinuxNap = int.Parse(v)))),
                Group("Файлы", LinuxFiles(Try)),
                Group("Куда ходил", Wide(null, null, seen)),
                Group("Для опытных", LinuxShell()),
                Group("Место",
                    Row("Занимает на диске", null, used),
                    Row("Вернуть как было", "Сотрёт файлы и программы, которые агент поставил внутри. Твои файлы в Windows не тронет", UI.PillSure("Вернуть", () => Try(Linux.Reset))),
                    Row("Удалить компьютер", "Освободит всё место. Скачать снова можно в любой момент", UI.PillSure("Удалить", () => Try(async () => { await Linux.Remove(); S.LinuxOn = false; Open("linux"); })))));
        }

        /// <summary>Файлы внутри: зайти в папку, забрать в «Загрузки», перетащить свой.</summary>
        UIElement LinuxFiles(Action<Func<Task>> run)
        {
            var list = new StackPanel();
            var where = UI.Text("", 12.5, false, UI.Dim).Own().VA(VerticalAlignment.Center);
            string Nice(string p) => p == Linux.Home ? I18n.T("Домашняя папка") : p.StartsWith(Linux.Home + "/") ? I18n.T("Домашняя папка") + " / " + p[(Linux.Home.Length + 1)..].Replace("/", " / ") : p;
            async Task Show()
            {
                where.Text = Nice(_linuxDir) + " …";
                var items = await Linux.List(_linuxDir, default);
                where.Text = Nice(_linuxDir);
                list.Children.Clear();
                if (_linuxDir != Linux.Home) { var up = UI.HoverRow(UI.IconLabel("\uE72B", "Назад"), null); up.Cursor = Cursors.Hand; up.MouseLeftButtonUp += (_, __) => { _linuxDir = _linuxDir[..Math.Max(1, _linuxDir.LastIndexOf('/'))]; run(Show); }; list.Children.Add(up); }
                foreach (var f in items.Take(100))
                {
                    var path = _linuxDir.TrimEnd('/') + "/" + f.Name;
                    var label = UI.IconLabel(f.Folder ? "\uE8B7" : "\uE8A5", f.Name).Own();
                    var size = f.Folder ? "" : f.Size < 1024 ? f.Size + " Б" : f.Size < 1 << 20 ? $"{f.Size / 1024.0:0} КБ" : $"{f.Size / 1048576.0:0.0} МБ";
                    var row = UI.HoverRow(UI.Grid("*,a").Add(label, UI.Text(size, 12, false, UI.Dim).Own().VA(VerticalAlignment.Center).M(0, 0, 8, 0).At(0, 1)), null,
                        f.Folder ? Array.Empty<Button>() : new[] { UI.IconBtn("\uE896", () => run(async () => { var to = await AiAgent.Keep(path, default); App.Island?.Toast("\uE896", "Сохранено в «Загрузки»", Path.GetFileName(to)); }), 13, 26, "Забрать в «Загрузки»") });
                    if (f.Folder) { row.Cursor = Cursors.Hand; row.MouseLeftButtonUp += (_, __) => { _linuxDir = path; run(Show); }; }
                    list.Children.Add(row);
                }
                if (items.Count == 0) list.Children.Add(UI.Text("Пусто. Перетащи сюда файл или попроси агента что-нибудь сделать.", 12.5, false, UI.Dim).Wrap().M(2, 6, 0, 6));
            }
            var open = UI.Pill("Показать", () => run(Show));
            var add = UI.Pill("Добавить файл", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
                if (dlg.ShowDialog(this) == true) run(() => Take(dlg.FileNames));
            });
            async Task Take(string[] files)
            {
                foreach (var f in files.Where(File.Exists)) { using var s = File.OpenRead(f); await Linux.Put(_linuxDir.TrimEnd('/') + "/" + Path.GetFileName(f), s, default); }
                await Show();
            }
            var all = new Border { Background = Brushes.Transparent, AllowDrop = true, Child = UI.Col(UI.Grid("*,a,a").Add(where, add.M(0, 0, 6, 0).At(0, 1), open.At(0, 2)), list.M(0, 6, 0, 0)) };
            all.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) run(() => Take(f)); };
            where.Text = Nice(_linuxDir);
            return Wide(null, null, all);
        }

        /// <summary>Командная строка — спрятана: обычному человеку она не нужна.</summary>
        UIElement LinuxShell()
        {
            var body = new StackPanel { Visibility = _linuxShell ? Visibility.Visible : Visibility.Collapsed };
            var show = new CheckBox { Style = UI.St("Switch"), IsChecked = _linuxShell };
            show.Click += (_, __) => { _linuxShell = show.IsChecked == true; body.Visibility = _linuxShell ? Visibility.Visible : Visibility.Collapsed; };
            var text = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            text.Own();
            var line = Field("", 460, null, "ls, python3 -c \"print(2**100)\", apk add git …");
            CancellationTokenSource stop = null;
            void Say(string s) => Dispatcher.BeginInvoke(new Action(() => { text.AppendText(s); if (text.Text.Length > 60_000) text.Text = text.Text[^40_000..]; text.ScrollToEnd(); }));
            line.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { stop?.Cancel(); return; }
                if (e.Key != Key.Enter || line.Text.Trim() == "" || stop != null) return;
                e.Handled = true;
                var cmd = line.Text; line.Clear();
                Say($"\n{Linux.Here} $ {cmd}\n");
                stop = new CancellationTokenSource();
                try { var (code, _) = await Linux.Run(cmd, 600, Say, stop.Token); if (code != 0) Say($"[{code}]\n"); }
                catch (OperationCanceledException) { Say("[" + I18n.T("остановлено") + "]\n"); }
                catch (Exception x) when (x is InvalidOperationException or IOException) { Say(I18n.T(x.Message) + "\n"); }
                finally { stop.Dispose(); stop = null; }
            };
            body.Children.Add(text); body.Children.Add(line.M(0, 8, 0, 0));
            body.Children.Add(UI.Text("Enter — выполнить, Esc — остановить.", 12, false, UI.Dim).M(2, 6, 0, 0));
            return UI.Col(Row("Командная строка", "Linux как есть: команды, Python, установка программ через apk add", show), Wide(null, null, body));
        }
    }
}
