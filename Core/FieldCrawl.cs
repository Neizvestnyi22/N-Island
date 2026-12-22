using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NIsland.Core
{
    /// <summary>
    /// Обход всех полей ввода (только в проверочной копии, NISLAND_SHOOT_WHAT=fields): на каждой странице островка, настроек и центра
    /// в каждое поле вписывается пустое, мусор и очень длинный текст, нажимается Enter и убирается фокус. Отчёт — fields.txt:
    /// сколько полей, какие ошибки и где окно замирало. NISLAND_SHOOT_CLICK — какие кнопки нажимать после ввода.
    /// </summary>
    static class FieldCrawl
    {
        static readonly string[] Texts =
        {
            "", "   ", "-1", "0", "99999999999999999999", "тест \"кавычки\" & <b>|;=,:\\/%d{0} ☃🧑‍💻", "a'b`c$(x)", "http://", "..", "[(*+?", new string('я', 6000), "строка\tс табом", "example.com",
        };

        // с нажатием кнопок — короче: проверки ходят к открытым сервисам, засыпать их мусором нельзя
        static readonly string[] Sent = { "", "тест \"кавычки\" & <b>|;", "-1", "example.com" };

        /// <summary>Кнопки «своего» поля: ближайший общий блок, где есть нужная кнопка.</summary>
        static List<ButtonBase> Near(DependencyObject box, string[] names)
        {
            for (var d = VisualTreeHelper.GetParent(box); d != null; d = VisualTreeHelper.GetParent(d))
            {
                var here = All(d).OfType<ButtonBase>().Where(b => b.IsEnabled && b.IsVisible && names.Contains(b.Content as string ?? (b.Content as TextBlock)?.Text)).ToList();
                if (here.Count > 0) return here;
            }
            return new();
        }

        static readonly StringBuilder Out = new();
        static readonly List<string> Fail = new();
        static string _where = "";
        static int _fields, _tries;

        public static async Task Run(string dir)
        {
            var clicks = Shoot.Env("NISLAND_SHOOT_CLICK").Split(';', StringSplitOptions.RemoveEmptyEntries);
            var only = Shoot.Env("NISLAND_SHOOT_ONLY").Split(',', StringSplitOptions.RemoveEmptyEntries);
            bool Mine(string key) => only.Length == 0 || only.Contains(key);
            void Caught(object _, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) => Fail.Add(_where + " → " + e.Exception);
            Application.Current.DispatcherUnhandledException += Caught;
            foreach (var (key, _, on) in App.Island.PageList())
            {
                if (!on || !Mine(key)) continue;
                App.Island.Expand(key, true);
                await Task.Delay(500);
                // «Запуск» по Enter открывает браузер и программы на этом ПК — там только ввод
                await Page("остров/" + key, () => App.Island.Island, null, key != "apps" && key != "launcher", clicks);
            }
            foreach (bool center in new[] { false, true })
            {
                var w = new SettingsWindow(center) { ShowActivated = false };
                w.Show();
                foreach (var key in w.SectionKeys.ToList())
                {
                    if (!Mine(key)) continue;
                    w.Open(key);
                    await Task.Delay(400);
                    await Page((center ? "центр/" : "настройки/") + key, () => w.PageRoot, w, true, clicks);
                }
                w.Close();
            }
            await Task.Delay(clicks.Length > 0 ? 15000 : 3000);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();   // брошенные задачи с ошибкой заявляют о себе при уборке памяти
            await Task.Delay(500);
            Store.Flush();
            Out.Insert(0, $"полей {_fields}, вводов {_tries}, ошибок {Fail.Count}\n");
            foreach (var f in Fail) Out.AppendLine("ОШИБКА " + f);
            File.WriteAllText(Path.Combine(dir, "fields.txt"), Out.ToString());
        }

        static IEnumerable<DependencyObject> All(DependencyObject o)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                yield return c;
                foreach (var x in All(c)) yield return x;
            }
        }

        static List<Control> Boxes(DependencyObject root) =>
            All(root).OfType<Control>().Where(b => b.IsVisible && (b is TextBox { IsReadOnly: false } || b is PasswordBox)).ToList();

        static async Task Page(string name, Func<DependencyObject> root, SettingsWindow w, bool enter, string[] clicks)
        {
            async Task Unfold()   // поля свёрнутых интеграций; страница после ввода могла перестроиться и свернуть их снова
            {
                if (!name.EndsWith("/hub")) return;
                var shut = All(root()).OfType<Panel>().Where(p => p.Visibility == Visibility.Collapsed).ToList();
                foreach (var p in shut) p.Visibility = Visibility.Visible;
                if (shut.Count > 0) await Task.Delay(150);
            }
            await Unfold();
            int count = Boxes(root()).Count;
            if (count == 0) return;
            _fields += count;
            var buttons = All(root()).OfType<ButtonBase>().Where(b => b.IsVisible).Select(b => b.Content as string ?? (b.Content as TextBlock)?.Text).Where(t => t?.Length > 1).Distinct();
            Out.AppendLine($"{name}: полей {count} · кнопки: {string.Join(" | ", buttons)}");
            for (int i = 0; i < count; i++)
            {
                foreach (var text in clicks.Length > 0 ? Sent : Texts)
                {
                    await Unfold();
                    var now = Boxes(root());
                    if (i >= now.Count) break;   // после ввода страница перестроилась и поле исчезло
                    var box = now[i];
                    _where = $"{name}, поле {i} «{(box is TextBox { Tag: string hint } ? hint : box.Name)}», ввод «{(text.Length > 40 ? text[..20] + "…" + text.Length : text)}»";
                    _tries++;
                    var clock = Stopwatch.StartNew();
                    try
                    {
                        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(box), box);
                        if (box is TextBox tb) tb.Text = text; else ((PasswordBox)box).Password = text;
                        if (enter && PresentationSource.FromVisual(box) is { } src)
                        {
                            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                        }
                        w?.CommitField();
                        if (clicks.Length > 0) foreach (var b in Near(box, clicks))
                            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    }
                    catch (Exception e) { Fail.Add(_where + " → " + e); }
                    if (clock.ElapsedMilliseconds > 400) Out.AppendLine($"  замирание {clock.ElapsedMilliseconds} мс: {_where}");
                    clock.Restart();
                    await Task.Delay(clicks.Length > 0 ? 700 : 40);
                    if (clock.ElapsedMilliseconds > (clicks.Length > 0 ? 1300 : 700)) Out.AppendLine($"  замирание после ввода {clock.ElapsedMilliseconds} мс: {_where}");
                }
                // поле поиска прячет всё, что не подошло: очищаем его, иначе до остальных полей не дойти
                await Unfold();
                if (Boxes(root()) is var left && i < left.Count && left[i] is TextBox last) { last.Text = ""; w?.CommitField(); await Task.Delay(120); }
            }
        }
    }
}
