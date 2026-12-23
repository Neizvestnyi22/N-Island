using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        // лента: похожие названия нарочно стоят рядом
        static readonly string[] CrowdRibbon =
        {
            "Вставить", "Вставить значения", "Вставить формулы", "Вставить ссылку", "Вставить рисунок", "Вставить строку", "Вставить столбец", "Сохранить", "Сохранить как", "Сохранить все", "Сохранить копию", "Копировать", "Копировать формат", "Вырезать",
            "Удалить строку", "Удалить столбец", "Удалить лист", "Удалить дубликаты", "Удалить все", "Печать", "Быстрая печать", "Предварительный просмотр", "Параметры", "Параметры страницы", "Параметры печати", "Параметры вида", "Шрифт", "Размер шрифта",
            "Цвет шрифта", "Цвет заливки", "Цвет ярлычка", "Полужирный", "Курсив", "Подчёркнутый", "Зачёркнутый", "По левому краю", "По центру", "По правому краю", "По ширине", "Закрепить области", "Закрепить верхнюю строку", "Закрепить первый столбец",
            "Снять закрепление", "Сортировка", "Сортировка по возрастанию", "Сортировка по убыванию", "Фильтр", "Очистить фильтр", "Очистить формат", "Очистить всё", "Найти", "Найти и заменить", "Найти далее", "Проверка орфографии", "Перевести", "Комментарий",
            "Новый комментарий", "Удалить комментарий", "Показать комментарии", "Защитить лист", "Защитить книгу", "Масштаб", "Масштаб 100%", "Новое окно", "Упорядочить всё", "Разделить", "Скрыть", "Показать", "Макросы", "Записать макрос",
            "Диаграмма", "Диаграмма с областями", "Сводная таблица", "Сводная диаграмма", "Undo", "Redo", "Export PDF", "Export CSV", "Share", "Share link",
        };
        // значки без подписи: только рисунок
        static readonly (char Glyph, string Say)[] CrowdIcons =
        {
            ('\uE721', "лупа"), ('\uE713', "шестерёнка"), ('\uE710', "плюс"), ('\uE70F', "карандаш"), ('\uE74E', "дискета"), ('\uE700', "три полоски"), ('\uE712', "три точки"), ('\uE72C', "обновить"), ('\uE80F', "домой"), ('\uE734', "звезда"),
            ('\uE896', "скачать"), ('\uE72D', "поделиться"), ('\uE724', "отправить"), ('\uE720', "микрофон"), ('\uE722', "камера"), ('\uE768', "воспроизвести"), ('\uE769', "пауза"), ('\uE767', "громкость"), ('\uE723', "скрепка"), ('\uE8C8', "копировать"),
            ('\uE787', "календарь"), ('\uE77B', "профиль"), ('\uEA8F', "колокольчик"), ('\uE72E', "замок"), ('\uE8B7', "папка"), ('\uE749', "принтер"), ('\uE717', "трубка"), ('\uE740', "во весь экран"), ('\uE946', "информация"), ('\uE753', "облако"),
        };
        static readonly string[] CrowdPeople =
        {
            "Петренко Олег", "Петренко Ольга", "Петров Иван", "Иванов Пётр", "Іваненко Марія", "Сидоренко Анна", "Коваль Андрій", "Ковальчук Андрей", "Шевченко Тарас", "Шевчук Дарья", "Бондар Юлия", "Бондаренко Юрий", "Мельник Ірина", "Мельников Игорь",
            "Ткач Вера", "Ткаченко Виктор", "Кравец Яна", "Кравченко Яков", "Олійник Софія", "Олейник Семён", "Smith John", "Smith Joanna", "Brown Alice", "Browning Alan", "Лысенко Роман", "Лисенко Романа", "Мороз Лев", "Морозова Лена", "Савченко Кирилл", "Савчук Кира",
        };

        /// <summary>Отдельный процесс: тесное окно, где почти триста кнопок. Каждая пишет в файл, кто она.</summary>
        static int CrowdWindow(string mark)
        {
            void Note(string tag) { for (int i = 0; i < 40; i++) try { File.WriteAllText(mark, tag); return; } catch (IOException) { Thread.Sleep(10); } }
            Button B(string text, string tag, double size = 11) { var b = new Button { Content = text, FontSize = size, Margin = new Thickness(1), Padding = new Thickness(4, 0, 4, 1) }; b.Click += (_, __) => Note(tag); return b; }
            Button G(char glyph, string tag, double box) { var b = new Button { Content = new TextBlock { Text = glyph.ToString(), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = box * 0.62 }, Width = box, Height = box, Margin = new Thickness(1), Padding = new Thickness(0) }; b.Click += (_, __) => Note(tag); return b; }
            var ribbon = new WrapPanel(); foreach (var t in CrowdRibbon) ribbon.Children.Add(B(t, t));
            var icons = new WrapPanel(); foreach (var (g, say) in CrowdIcons) icons.Children.Add(G(g, "значок " + say, 24));
            var grid = new Grid { Margin = new Thickness(4) }; for (int c = 0; c < 10; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c % 5 == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            for (int i = 0; i < CrowdPeople.Length; i++)
            {
                int row = i / 2, col = i % 2 * 5; if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); var who = CrowdPeople[i];
                var cells = new UIElement[] { new TextBlock { Text = who, FontSize = 11, VerticalAlignment = VerticalAlignment.Center }, B("Открыть", "Открыть " + who, 10), B("Изменить", "Изменить " + who, 10), B("Удалить", "Удалить " + who, 10), G('\uE717', "позвонить " + who, 19) };
                for (int k = 0; k < 5; k++) { Grid.SetRow(cells[k], row); Grid.SetColumn(cells[k], col + k); grid.Children.Add(cells[k]); }
            }
            var side = new ListBox { Width = 130, FontSize = 10 }; for (int i = 1; i <= 60; i++) side.Items.Add(new ListBoxItem { Content = $"Лист {i}", Padding = new Thickness(3, 0, 3, 0) });
            var dock = new DockPanel(); foreach (var (e, d) in new (UIElement, Dock)[] { (ribbon, Dock.Top), (icons, Dock.Top), (side, Dock.Left) }) { DockPanel.SetDock(e, d); dock.Children.Add(e); }
            dock.Children.Add(grid);
            var w = new Window { Title = "Тесное окно для проверки", Width = 1180, Height = 690, Left = 20, Top = 10, Topmost = true, Content = dock };
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(110) }; end.Tick += (_, __) => w.Close(); end.Start();
            w.ShowDialog(); return 0;
        }

        /// <summary>Очень много кнопок, похожих и одинаковых названий и значков без подписи: находим и нажимаем ровно ту.</summary>
        static int CrowdTest(string output)
        {
            var res = new List<string>(); void Is(string n, bool ok, object got = null) => res.Add((ok ? "ok   " : "BAD  ") + n + (got == null ? "" : "  ← " + got));
            var mark = Path.Combine(Core.Store.Dir, "crowd-hit.txt"); PcControl.TestOwn = true;
            using var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath, new[] { "--selftest", "crowdwin", mark }) { UseShellExecute = false });
            try
            {
                Pump(() => Task.Run(() =>
                {
                    const string Win = "Тесное окно для проверки"; Sight.View v = null;
                    for (int i = 0; i < 40; i++) try { v = Sight.Look(Win); if (v.Title.Contains("Тесное") && v.Items.Count > 200) break; Thread.Sleep(250); } catch (InvalidOperationException) { Thread.Sleep(250); }
                    var times = Enumerable.Range(0, 3).Select(_ => (v = Sight.Look(Win)).Ms).OrderBy(x => x).ToList();
                    Is("видно всё окно", v.Items.Count >= CrowdRibbon.Length + CrowdIcons.Length + CrowdPeople.Length * 4, v.Items.Count + " элементов"); Is("взгляд быстрый", times[1] < 2500, times[1] + " мс, из них список " + v.FillMs);
                    string Hit(Func<Sight.Item> find)
                    {
                        try { File.WriteAllText(mark, ""); Sight.Click(find()); for (int i = 0; i < 40; i++) { try { if (File.ReadAllText(mark) is { Length: > 0 } s) return s; } catch (IOException) { } Thread.Sleep(15); } return "ничего"; }
                        catch (InvalidOperationException e) { return "отказ: " + (e.Message.Length > 90 ? e.Message[..90] : e.Message); }
                    }
                    void All(string what, IEnumerable<(string Say, string Want, Func<Sight.Item> Find)> set, double need)
                    {
                        var list = set.ToList(); int good = 0, wrong = 0; var miss = new List<string>(); var sw = Stopwatch.StartNew();
                        foreach (var (say, want, find) in list) { var got = Hit(find); if (got == want) good++; else { if (!got.StartsWith("отказ")) wrong++; miss.Add($"{say} → {got}"); } }
                        // промолчать можно, нажать не то — нельзя
                        Is($"{what}: {good} из {list.Count}, не туда {wrong}", good >= list.Count * need && wrong == 0, $"{sw.ElapsedMilliseconds / Math.Max(1, list.Count)} мс на нажатие" + (miss.Count > 0 ? "; " + string.Join(" | ", miss.Take(6)) : ""));
                    }
                    All("похожие названия", CrowdRibbon.Select(t => (t, t, (Func<Sight.Item>)(() => Sight.Exact(t)))), 1);
                    All("то же маленькими буквами", CrowdRibbon.Where((_, i) => i % 3 == 0).Select(t => (t.ToLowerInvariant(), t, (Func<Sight.Item>)(() => Sight.Exact(t.ToLowerInvariant().Replace('ё', 'е'))))), 1);
                    All("значки без подписи", CrowdIcons.Where(x => x.Say is not ("копировать" or "трубка")).Select(x => (x.Say, "значок " + x.Say, (Func<Sight.Item>)(() => Sight.Exact(x.Say)))), 0.8);
                    foreach (var what in new[] { "Удалить", "Изменить", "позвонить" }) All("«" + what + "» в строке", CrowdPeople.Select(w => (what + " " + w, what + " " + w, (Func<Sight.Item>)(() => Sight.Near(what, w)))), 0.95);
                    var many = Hit(() => Sight.Exact("трубка")); Is("тридцать одинаковых значков — спрашивает", many.StartsWith("отказ"), many);
                    var lone = Hit(() => Sight.Exact("Изменить")); Is("одинаковых тридцать — спрашивает, а не жмёт", lone.StartsWith("отказ"), lone);
                    // что увидит модель: нужное должно попасть в короткий список
                    v = Sight.Look(Win); int seen = 0; var lost = new List<string>(); var asks = new List<(string Say, Func<Sight.Item> It)>();
                    foreach (var t in CrowdRibbon) asks.Add(("нажми " + t.ToLowerInvariant(), () => v.Items.First(i => i.Name == t)));
                    foreach (var w in CrowdPeople) asks.Add(("удали " + w, () => Sight.Near("Удалить", w)));
                    foreach (var (say, it) in asks) { int id = it().Id; if (Sight.Describe(v, 45, true, say).Contains($"[{id}] ")) seen++; else lost.Add(say); }
                    Is("нужная кнопка есть в списке из 45", seen == asks.Count, $"{seen} из {asks.Count} {string.Join(" | ", lost.Take(5))}");
                    var line = Sight.Describe(v, 45, true, "удали Мороз Лев").Split('\n').Where(l => l.Contains("«Удалить»") && l.Contains("Мороз Лев")).ToList(); Is("одинаковые кнопки подписаны строкой", line.Count == 1, line.FirstOrDefault());
                    var sw2 = Stopwatch.StartNew(); Sight.Describe(v, 90, true, "удали Мороз Лев"); Is("описание готово быстро", sw2.ElapsedMilliseconds < 200, sw2.ElapsedMilliseconds + " мс");
                    return 0;
                }));
            }
            catch (Exception e) { res.Add("BAD  " + (e.InnerException ?? e)); }
            finally { try { app.Kill(); } catch (InvalidOperationException) { } }
            File.WriteAllLines(output, res); return res.Any(r => r.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
