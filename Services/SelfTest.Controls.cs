using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Каждый переключатель, ползунок и выбор на всех страницах настроек и центра: сдвигаем и смотрим, поменялась ли настройка.
    /// Кнопки не нажимаем (часть из них меняет Windows) — проверяем, что к ним что-то привязано.
    /// Остров и службы здесь не запущены, настройки только в памяти: на сам ПК проверка не влияет.
    /// </summary>
    internal static partial class SelfTest
    {
        static readonly PropertyInfo[] SettingProps = typeof(Settings).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && (p.PropertyType.IsValueType || p.PropertyType == typeof(string))).ToArray();

        static Dictionary<PropertyInfo, object> Snap() => SettingProps.ToDictionary(p => p, p => p.GetValue(Store.Settings));

        static List<string> Changed(Dictionary<PropertyInfo, object> was) => SettingProps.Where(p => !Equals(p.GetValue(Store.Settings), was[p])).Select(p => p.Name).ToList();

        static void Restore(Dictionary<PropertyInfo, object> was) { foreach (var (p, v) in was) if (!Equals(p.GetValue(Store.Settings), v)) p.SetValue(Store.Settings, v); }

        static IEnumerable<DependencyObject> Tree(DependencyObject o)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var x = VisualTreeHelper.GetChild(o, i); yield return x; foreach (var y in Tree(x)) yield return y; }
        }

        /// <summary>Есть ли у элемента свой обработчик события.</summary>
        static bool Handles(UIElement e, params RoutedEvent[] events)
        {
            var store = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(e);
            if (store == null) return false;
            var get = store.GetType().GetMethod("GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return events.Any(ev => get.Invoke(store, new object[] { ev }) is RoutedEventHandlerInfo[] { Length: > 0 });
        }

        /// <summary>Кнопки, к которым ничего не привязано. Для страниц острова: там кнопки не нажимаем, только ищем пустые.</summary>
        internal static (int All, List<string> Dead) DeadButtons(DependencyObject root)
        {
            var all = Tree(root).OfType<ButtonBase>().Where(b => b.TemplatedParent == null).ToList();
            return (all.Count, all.Where(b => b.Command == null && b.ContextMenu == null && BindingOperations.GetBinding(b, ToggleButton.IsCheckedProperty) == null
                && !Handles(b, ButtonBase.ClickEvent, ToggleButton.CheckedEvent, ToggleButton.UncheckedEvent, UIElement.PreviewMouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent, UIElement.PreviewMouseLeftButtonUpEvent)).Select(Caption).ToList());
        }

        static string Caption(DependencyObject e)
        {
            string Texts(DependencyObject o) => string.Join(" ", Tree(o).OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t) && t[0] < 0xE000).Take(2));
            var own = Texts(e);
            for (var d = VisualTreeHelper.GetParent(e); own == "" && d != null; d = VisualTreeHelper.GetParent(d)) own = Texts(d);
            return own.Length > 60 ? own[..60] : own;
        }

        /// <summary>Идёт проверка окон: всё, что меняет саму Windows (реестр, питание, команды, права администратора), не выполняется.</summary>
        internal static bool Dry;

        static string Bound(DependencyObject o) => o.GetValue(SettingsWindow.BoundProperty) as string;

        static int ControlsTest(string output)
        {
            Dry = true;
            var c = new Check();
            var log = new StringBuilder();
            Wait(Controls(c, log));
            File.WriteAllText(Path.ChangeExtension(output, ".list.txt"), log.ToString());
            return c.Save(output);
        }

        static async Task Controls(Check c, StringBuilder log)
        {
            foreach (var center in new[] { false, true })
            {
                var w = new SettingsWindow(center) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = -6000 };
                w.Show();
                foreach (var key in w.SectionKeys)
                {
                    var page = (center ? "центр/" : "настройки/") + key;
                    try
                    {
                        w.Open(key);
                        await Task.Delay(center ? 700 : 250);
                        await Page(c, log, w, page);
                    }
                    catch (Exception e) { c.Is(page + ": сбой", e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault(), ""); }
                }
                w.Close();
            }
        }

        static async Task Page(Check c, StringBuilder log, SettingsWindow w, string page)
        {
            List<T> Now<T>() where T : DependencyObject => Tree(w.PageRoot).OfType<T>().ToList();
            var start = Snap();
            async Task Try(string what, Action move, bool must = true)
            {
                var was = Snap();
                move();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                var got = Changed(was);
                log.AppendLine($"{page}\t{what}\t{(got.Count == 0 ? "—" : string.Join(",", got))}");
                if (must) c.True($"{page}: «{what}» ничего не меняет", got.Count > 0);
                Restore(was);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);   // соседние кнопки догоняют значение
            }

            // переключатели
            for (int i = 0; i < Now<CheckBox>().Count; i++)
            {
                var cb = Now<CheckBox>()[i];
                var name = Caption(cb);
                if (BindingOperations.GetBinding(cb, ToggleButton.IsCheckedProperty) is { } b)
                    await Try("переключатель " + name + " (" + b.Path.Path + ")", () => cb.IsChecked = cb.IsChecked != true);
                else
                {
                    // свой обработчик: включает службу Windows или сервис — не трогаем, но он должен быть
                    bool has = Handles(cb, ButtonBase.ClickEvent, ToggleButton.CheckedEvent, ToggleButton.UncheckedEvent);
                    log.AppendLine($"{page}\tпереключатель {name}\t{(has ? "свой обработчик" : "ПУСТО")}");
                    c.True($"{page}: переключатель «{name}» без обработчика", has);
                }
            }
            // ползунки: к обоим краям
            for (int i = 0; i < Now<Slider>().Count; i++)
            {
                var sl = Now<Slider>()[i];
                var name = Caption(sl);
                if (Bound(sl) == null) { log.AppendLine($"{page}\tползунок {name}\tне нажимаем: меняет Windows"); continue; }
                await Try($"ползунок {name} {sl.Minimum:0.#}…{sl.Maximum:0.#}", () => sl.Value = sl.Value > (sl.Minimum + sl.Maximum) / 2 ? sl.Minimum : sl.Maximum);
            }
            // выбор одного из нескольких: каждый вариант
            for (int i = 0; i < Now<RadioButton>().Count; i++)
            {
                var rb = Now<RadioButton>()[i];
                if (Bound(rb) == null)
                {
                    c.True($"{page}: выбор «{Caption(rb)}» без обработчика", Handles(rb, ToggleButton.CheckedEvent, ButtonBase.ClickEvent));
                    log.AppendLine($"{page}\tвыбор {Caption(rb)}\tне нажимаем: свой обработчик");
                    continue;
                }
                if (rb.IsChecked == true) continue;
                await Try("выбор " + Caption(rb), () => rb.IsChecked = true);
            }
            // «− значение +»
            for (int i = 0; i < Now<RepeatButton>().Count; i++)
            {
                var rb = Now<RepeatButton>()[i];
                if (rb.TemplatedParent != null || Tree(w.PageRoot).OfType<Slider>().Any(s => s.IsAncestorOf(rb))) continue;   // части полосы прокрутки
                var pair = (VisualTreeHelper.GetParent(rb) as Panel)?.Children.OfType<RepeatButton>().ToList();
                if (pair is not { Count: 2 } || pair[0] != rb) continue;
                if ((VisualTreeHelper.GetParent(rb) as Panel).Children.OfType<TextBlock>().All(t => Bound(t) == null))
                {
                    c.True($"{page}: шаг «{Caption(rb)}» без обработчика", pair.All(x => Handles(x, ButtonBase.ClickEvent)));   // меняет саму Windows (скорость мыши) — не нажимаем
                    continue;
                }
                await Try("шаг " + Caption(rb), () => { foreach (var x in pair) { if (Changed(start).Count == 0) x.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); } });
            }
            // кнопки и всё, что выглядит кликабельным
            foreach (var b in Now<Button>().Where(b => b.TemplatedParent == null))
            {
                bool has = Handles(b, ButtonBase.ClickEvent, UIElement.PreviewMouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent) || b.Command != null || b.ContextMenu != null;
                if (!has) log.AppendLine($"{page}\tкнопка {Caption(b)}\tПУСТО");
                c.True($"{page}: кнопка «{Caption(b)}» ничего не делает", has);
            }
            foreach (var e in Now<FrameworkElement>().Where(e => e.GetType().Namespace != "NIsland.Controls" && e is not ButtonBase and not TextBox and not PasswordBox && e.TemplatedParent == null && e.ReadLocalValue(FrameworkElement.CursorProperty) == Cursors.Hand))
            {
                bool has = false;
                for (DependencyObject d = e; d is not null && d != w.PageRoot && !has; d = VisualTreeHelper.GetParent(d))
                    has = d is ButtonBase || d is UIElement u && Handles(u, UIElement.MouseLeftButtonUpEvent, UIElement.MouseLeftButtonDownEvent, UIElement.PreviewMouseLeftButtonDownEvent, UIElement.PreviewMouseLeftButtonUpEvent, UIElement.MouseDownEvent, UIElement.MouseUpEvent);
                c.True($"{page}: «{Caption(e)}» выглядит кнопкой, но ничего не делает", has);
            }
            Restore(start);
        }
    }
}
