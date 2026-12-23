using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>
    /// Карта места: один обход диска — и дальше папки, большие файлы, дубликаты, пустые папки и типы открываются сразу.
    /// Сами ничего не удаляем: файл уходит в корзину по кнопке, а рядом с файлами Windows и программ такой кнопки нет.
    /// </summary>
    public partial class SettingsWindow
    {
        /// <summary>Показать результат, когда он готов. Ошибка попадает в журнал и на страницу, а не теряется вместе с надписью «Загрузка…».</summary>
        async void Fill<T>(Task<T> work, Action<T> show, Panel host = null)
        {
            try
            {
                var r = await work;
                show(r);
            }
            catch (Exception e)
            {
                Log.Error(e);
                if (host == null) return;
                host.Children.Clear();
                host.Children.Add(Loading(I18n.T("Не получилось: ") + I18n.T(Integrations.Reason(e))));
            }
        }

        UIElement DiskMap()
        {
            var page = new StackPanel();
            var top = new WrapPanel { Margin = new Thickness(14, 12, 14, 4) };
            var line = new TextBlock { FontSize = 12.5, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 4, 14, 10), Text = "Выбери, что посмотреть. Диск читается один раз, это быстро." };
            var tabs = new Border { Margin = new Thickness(14, 0, 14, 10), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left };
            var body = new StackPanel();
            page.Children.Add(top); page.Children.Add(line); page.Children.Add(tabs); page.Children.Add(body);

            DiskTree tree = null;
            string tab = "folders";
            int turn = 0;   // пока считалось одно, могли попросить другое — тогда старый ответ не показываем
            var stop = UI.Pill("Остановить", () => tree?.Stop());
            stop.Visibility = Visibility.Collapsed;
            var sources = new List<Button>();

            async Task Watch(DiskTree t, Task work, string what)
            {
                stop.Visibility = Visibility.Visible;
                foreach (var b in sources) b.IsEnabled = false;
                long from = t.Progress.Bytes;
                try
                {
                    while (await Task.WhenAny(work, Task.Delay(150)) != work)
                    {
                        var (files, bytes) = t.Progress;
                        line.Text = what == "read" ? $"{I18n.T("Читаю диск")}: {files:N0} · {Maint.Size(bytes)}" : $"{I18n.T("Сравниваю содержимое")}: {Maint.Size(bytes - from)}";
                    }
                    await work;
                }
                finally { stop.Visibility = Visibility.Collapsed; foreach (var b in sources) b.IsEnabled = true; }
            }

            async void Start(string[] roots, Button by)
            {
                int me = ++turn;
                tree?.Dispose();
                var t = tree = new DiskTree(roots);
                tabs.Visibility = Visibility.Collapsed;
                body.Children.Clear();
                foreach (var b in sources) b.Chosen(b == by);
                try
                {
                    var walk = t.Walk();
                    await Watch(t, walk, "read");
                    if (me != turn) return;
                    if (!walk.Result) { line.Text = Rust.On ? "Остановлено" : "Ядро программы не загрузилось — карта недоступна"; return; }
                    Total(t);
                    tabs.Visibility = Visibility.Visible;
                    Tab(tab);
                }
                catch (Exception e) { Log.Error(e); line.Text = I18n.T("Не получилось: ") + I18n.T(Integrations.Reason(e)); }
            }

            void Total(DiskTree t) => line.Text = $"{I18n.T("Файлов")}: {t.Files:N0} · {Maint.Size(t.Bytes)} · {Math.Max(0.1, t.Took.TotalSeconds):0.0} {I18n.T("с")}" + (Shared(t) ? "\n" + I18n.T("Сумма больше занятого места: часть файлов Windows — ссылки на одни и те же данные.") : "");

            // у Windows один файл может лежать сразу в нескольких папках, поэтому на целом диске сумма честно выходит больше занятого
            static bool Shared(DiskTree t)
            {
                try { return t.Roots.Length == 1 && t.Roots[0].Length <= 3 && new DriveInfo(t.Roots[0]) is var d && t.Bytes > (d.TotalSize - d.TotalFreeSpace) * 1.02; } catch { return false; }
            }

            void Tab(string key)
            {
                tab = key;
                tabs.Child = UI.Tabs(new[] { ("folders", "Папки"), ("big", "Большие файлы"), ("twins", "Дубликаты"), ("empty", "Пустые папки"), ("kinds", "Типы") }, key, Tab, 32, 12.5);
                var t = tree;
                Task job = key switch { "big" => Big(t), "twins" => Twins(t), "empty" => Empty(t), "kinds" => Kinds(t), _ => Folders(t, new()) };
                _ = Guard(job);
            }

            async Task Guard(Task job)
            {
                try { await job; }
                catch (Exception e) { Log.Error(e); body.Children.Clear(); body.Children.Add(Loading(I18n.T("Не получилось: ") + I18n.T(Integrations.Reason(e)))); }
            }

            // ---------------------------------------------------------------- папки

            async Task Folders(DiskTree t, List<DiskTree.Folder> way)
            {
                int me = ++turn;
                int id = way.Count == 0 ? 0 : way[^1].Id;
                var list = await t.Folders(id);
                // один корень — сразу показываем, что внутри него
                if (way.Count == 0 && list.Count == 1) { await Folders(t, new() { list[0] }); return; }
                var files = id == 0 ? new() : await t.Big(id, false, 25);
                if (me != turn) return;
                body.Children.Clear();
                if (way.Count > 0)
                {
                    var crumbs = new WrapPanel { Margin = new Thickness(10, 0, 14, 6) };
                    for (int i = 0; i < way.Count; i++)
                    {
                        int depth = i;
                        if (i > 0) crumbs.Children.Add(UI.Icon("\uE76C", 9, UI.Dim).M(2, 0, 2, 0));
                        var b = UI.Pill(Short(way[i].Name), () => _ = Guard(Folders(t, way.Take(depth + 1).ToList()))).Small().Chosen(i == way.Count - 1);
                        b.Tag = "no-translate";
                        crumbs.Children.Add(b);
                    }
                    if (t.Roots.Length > 1) crumbs.Children.Insert(0, UI.IconBtn("\uE80F", () => _ = Guard(Folders(t, new())), 12, 26, "Ко всем папкам"));
                    body.Children.Add(crumbs);
                }
                long all = way.Count == 0 ? t.Bytes : way[^1].Bytes;
                long max = Math.Max(1, Math.Max(list.Count > 0 ? list[0].Bytes : 0, files.Count > 0 ? files[0].Bytes : 0));
                if (list.Count == 0 && files.Count == 0) body.Children.Add(Loading("Здесь пусто или только мелкие файлы"));
                foreach (var f in list.Where(f => f.Bytes > 0 || list.Count < 20))
                {
                    var next = f;
                    var dir = System.IO.Path.Combine(way.Select(w => w.Name).Append(f.Name).ToArray());
                    body.Children.Add(MapRow("\uE8B7", Short(f.Name), $"{f.Files:N0} {I18n.T("файлов")}", f.Bytes, all, max,
                        () => _ = Guard(Folders(t, way.Append(next).ToList())),
                        UI.IconBtn("\uE8A7", () => OpenDir(dir), 12, 28, "Открыть в Проводнике")));
                }
                foreach (var f in files) body.Children.Add(FileLine(f, all, max));
            }

            // ---------------------------------------------------------------- остальные вкладки

            async Task Big(DiskTree t)
            {
                int me = ++turn;
                var list = await t.Big();
                if (me != turn) return;
                body.Children.Clear();
                if (list.Count == 0) body.Children.Add(Loading("Больших файлов нет ✓"));
                foreach (var f in list) body.Children.Add(FileLine(f, t.Bytes, Math.Max(1, list[0].Bytes)));
            }

            async Task Twins(DiskTree t)
            {
                int me = ++turn;
                body.Children.Clear();
                var work = t.Twins();
                await Watch(t, work, "twins");
                if (me != turn) return;
                Total(t);
                var groups = work.Result.Where(g => g.Any(f => !DiskTree.Guarded(f.Path))).ToList();
                if (groups.Count == 0) { body.Children.Add(Loading("Одинаковых файлов не найдено ✓")); return; }
                long waste = groups.Sum(g => g[0].Bytes * (g.Count - 1));
                body.Children.Add(Info($"{I18n.T("Групп")}: {groups.Count} · {I18n.T("можно освободить")} {Maint.Size(waste)}. {I18n.T("Сравнивается содержимое целиком. Первым стоит самый старый файл — его обычно и оставляют.")}"));
                foreach (var g in groups.Take(60))
                {
                    body.Children.Add(new TextBlock { Text = $"{g[0].Name} · {Maint.Size(g[0].Bytes)} × {g.Count}", FontSize = 13, FontWeight = FontWeights.SemiBold, Tag = "no-translate", Margin = new Thickness(14, 12, 14, 2), TextTrimming = TextTrimming.CharacterEllipsis });
                    int left = g.Count;
                    foreach (var f in g)
                        // последнюю копию убрать нельзя: это уже не дубликат, а сам файл
                        body.Children.Add(FileLine(f, 0, 0, () => left > 1, () => left--, f == g[0] ? "самый старый" : null));
                }
            }

            async Task Empty(DiskTree t)
            {
                int me = ++turn;
                var list = await t.Empty();
                if (me != turn) return;
                body.Children.Clear();
                if (list.Count == 0) { body.Children.Add(Loading("Пустых папок нет ✓")); return; }
                body.Children.Add(Item($"{I18n.T("Пустых папок")}: {list.Count}", "Перед удалением каждая проверяется ещё раз. Папки с файлами, ссылками, без доступа и внутри проектов сюда не попадают.", null, Act("Убрать все пустые", async () =>
                {
                    if (!Confirm($"Убрать пустые папки: {list.Count}? Файлов в них нет, но сами папки в корзину не попадут.")) return null;
                    int n = await Task.Run(() =>
                    {
                        int k = 0;
                        foreach (var d in list) try { if (!SelfTest.Dry && !Directory.EnumerateFileSystemEntries(d).Any()) { Directory.Delete(d); k++; } } catch { }
                        return k;
                    });
                    body.Children.Clear();
                    body.Children.Add(Loading($"{I18n.T("Убрано пустых папок")}: {n}"));
                    return null;
                })));
                foreach (var d in list.Take(100)) body.Children.Add(new TextBlock { Text = d, FontSize = 12, Foreground = UI.Dim, Tag = "no-translate", Margin = new Thickness(14, 3, 14, 3), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = d });
            }

            async Task Kinds(DiskTree t)
            {
                int me = ++turn;
                var list = await t.Kinds();
                if (me != turn) return;
                body.Children.Clear();
                foreach (var k in list.Where(k => k.Bytes > 0))
                    body.Children.Add(MapRow("\uE8A5", k.Ext == "" ? I18n.T("без расширения") : "." + k.Ext, $"{k.Count:N0} {I18n.T("файлов")}", k.Bytes, t.Bytes, Math.Max(1, list[0].Bytes), null));
            }

            // ---------------------------------------------------------------- строки

            UIElement FileLine(DiskTree.Item f, long all, long max, Func<bool> may = null, Action gone = null, string mark = null)
            {
                Border row = null;
                bool own = !DiskTree.Guarded(f.Path);
                var buttons = new List<UIElement> { UI.IconBtn("\uE838", () => Tweaks.ShowInFolder(f.Path), 12, 28, "Показать в папке") };
                if (own) buttons.Add(UI.IconBtn("\uE74D", () =>
                {
                    if (may != null && !may()) { line.Text = "Это последняя копия — её не трогаем"; return; }
                    var why = Trash.Send(f.Path);
                    if (why != null) { line.Text = I18n.T(why); return; }
                    line.Text = $"{I18n.T("В корзине")}: {f.Name}";
                    gone?.Invoke();
                    row.Visibility = Visibility.Collapsed;
                }, 12, 28, "В корзину"));
                var note = (mark != null ? I18n.T(mark) + " · " : "") + (f.Changed.Year > 1990 ? f.Changed.ToString("d MMM yyyy", Fmt.Ru) + " · " : "") + f.Dir;
                return row = MapRow("\uE8A5", f.Name, note, max > 0 ? f.Bytes : -1, all, max, null, buttons.ToArray());
            }

            top.Children.Add(Source("Мои папки", DiskTree.Personal()));
            foreach (var d in Drives()) top.Children.Add(Source($"{I18n.T("Диск")} {d.TrimEnd('\\')}", new[] { d }));
            Button pick = null;
            pick = UI.Pill("Другая папка…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = I18n.T("Какую папку разобрать") };
                if (dlg.ShowDialog(this) == true) Start(new[] { dlg.FolderName }, pick);
            });
            pick.Margin = new Thickness(0, 0, 8, 6);
            sources.Add(pick);
            top.Children.Add(pick);
            stop.Margin = new Thickness(0, 0, 8, 6);
            top.Children.Add(stop);
            page.Unloaded += (_, __) => { turn++; tree?.Dispose(); tree = null; body.Children.Clear(); tabs.Visibility = Visibility.Collapsed; };
            return page;

            Button Source(string title, string[] roots)
            {
                Button b = null;
                b = UI.Pill(title, () => Start(roots, b));
                b.Margin = new Thickness(0, 0, 8, 6);
                sources.Add(b);
                return b;
            }
        }

        static IEnumerable<string> Drives()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                bool ok;
                try { ok = d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady; } catch { ok = false; }
                if (ok) yield return d.Name;
            }
        }

        static string Short(string name) => name.Contains('\\') && System.IO.Path.GetFileName(name.TrimEnd('\\')) is { Length: > 0 } n ? n : name;

        static void OpenDir(string dir)
        {
            try { System.Diagnostics.Process.Start(Sys.Exe("explorer.exe"), $"\"{dir}\"")?.Dispose(); } catch (Exception e) { Log.Info("map: " + e.Message); }
        }

        /// <summary>Строка карты: полоска — доля от самого большого рядом, проценты — от всей папки.</summary>
        static Border MapRow(string glyph, string name, string note, long bytes, long all, long max, Action open, params UIElement[] tools)
        {
            var title = new TextBlock { Text = name, FontSize = 13, Tag = "no-translate", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
            var text = UI.Col(title, new TextBlock { Text = note, FontSize = 11.5, Foreground = UI.Dim, Tag = "no-translate", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = note.Length > 60 ? note : null });
            if (max > 0)
            {
                var bar = Bar(bytes / (double)max, "#B8FFFFFF");
                bar.Height = 4;
                text.Children.Add(bar);
            }
            var size = bytes < 0 ? null : UI.Col(
                new TextBlock { Text = Maint.Size(bytes), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Tag = "no-translate", HorizontalAlignment = HorizontalAlignment.Right },
                all > 0 ? new TextBlock { Text = $"{100.0 * bytes / all:0.#}%", FontSize = 11, Foreground = UI.Dim, Tag = "no-translate", HorizontalAlignment = HorizontalAlignment.Right } : null);
            var g = UI.Grid("26,*,86,a,18").Add(
                UI.Icon(glyph, 14, UI.Dim).HA(HorizontalAlignment.Left).VA(VerticalAlignment.Center),
                text.M(0, 0, 8, 0).At(0, 1),
                size?.VA(VerticalAlignment.Center).At(0, 2),
                UI.Row(tools).M(6, 0, 0, 0).VA(VerticalAlignment.Center).At(0, 3),
                open == null ? null : UI.Icon("\uE76C", 10, UI.Dim).VA(VerticalAlignment.Center).HA(HorizontalAlignment.Right).At(0, 4));
            var row = new Border { Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Child = g };
            row.MouseEnter += (_, __) => row.Background = UI.Hex("#12FFFFFF");
            row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
            if (open != null)
            {
                row.Cursor = Cursors.Hand;
                row.Focusable = true;
                System.Windows.Automation.AutomationProperties.SetName(row, name);
                row.MouseLeftButtonUp += (_, e) => { if (!e.Handled) { e.Handled = true; open(); } };
                row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; open(); } };
            }
            return row;
        }
    }
}
