using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Живые списки центра управления: кто нагружает компьютер и кто сидит в интернете.</summary>
    public partial class SettingsWindow
    {
        UIElement Loads(TextBlock status)
        {
            var page = new StackPanel();
            var head = new Border { Margin = new Thickness(14, 12, 14, 8), HorizontalAlignment = HorizontalAlignment.Left };
            var list = new StackPanel();
            page.Children.Add(head); page.Children.Add(list);
            list.Children.Add(Loading());
            string by = "cpu";
            var meter = new Procs.Meter();
            List<AppLoad> last = null;
            bool busy = false;

            void Tab(string key)
            {
                by = key;
                head.Child = UI.Tabs(new[] { ("cpu", "Процессор"), ("mem", "Память"), ("disk", "Диск") }, key, k => { Tab(k); Draw(); }, 30, 12);
            }

            void Draw()
            {
                // пока мышь на списке, строки не переставляем: иначе кнопка «Закрыть» уедет из-под руки к другой программе
                if (last == null || list.IsMouseOver && list.Children.Count > 1) return;
                list.Children.Clear();
                Func<AppLoad, double> val = by switch { "mem" => a => a.Memory, "disk" => a => a.Disk, _ => a => a.Cpu };
                var top = last.OrderByDescending(val).ThenByDescending(a => a.Memory).Take(12).ToList();
                double max = Math.Max(by == "cpu" ? 5 : 1, top.Count > 0 ? val(top[0]) : 1);
                foreach (var a in top)
                {
                    var app = a;
                    string cpu = $"{a.Cpu:0.#}%", mem = Maint.Size(a.Memory), disk = $"{Maint.Size(a.Disk)}/{I18n.T("с")}";
                    var tools = new List<UIElement>();
                    if (a.Path != null) tools.Add(UI.IconBtn("\uE838", () => Tweaks.ShowInFolder(app.Path), 12, 28, "Показать в папке"));
                    if (!a.Vital) tools.Add(UI.IconBtn("\uE711", () => _ = End(app), 11, 28, "Закрыть программу"));
                    list.Children.Add(LoadRow(a.Count > 1 ? $"{a.Title} ×{a.Count}" : a.Title, a.Path,
                        by switch { "mem" => $"{cpu} · {disk}", "disk" => $"{cpu} · {mem}", _ => $"{mem} · {disk}" },
                        by switch { "mem" => mem, "disk" => disk, _ => cpu }, val(a) / max, tools));
                }
            }

            async Task End(AppLoad a)
            {
                if (!Confirm($"Закрыть «{a.Title}»? Сначала программа получит просьбу закрыться, а если не ответит — будет завершена. Несохранённое может пропасть.")) return;
                status.Text = I18n.T("Закрываю") + ": " + a.Title;
                int n = await Procs.Close(a.Name);
                status.Text = n > 0 ? $"{I18n.T("Закрыто")}: {a.Title}" : I18n.T("Не получилось — программа защищена или системная");
                await Step();
            }

            async Task Step()
            {
                if (busy) return;
                busy = true;
                try { last = await Task.Run(meter.Next); Draw(); }
                catch (Exception e) { Log.Error(e); }
                finally { busy = false; }
            }

            async Task First() { await Step(); await Task.Delay(800); await Step(); }
            Tab(by);
            _ = First();
            list.Live(TimeSpan.FromSeconds(2.5), Step);
            return page;
        }

        UIElement OnlineApps(TextBlock status)
        {
            var page = new StackPanel();
            var list = new StackPanel();
            list.Children.Add(Loading());
            page.Children.Add(Item("Программы с открытыми соединениями", "Помогает найти программу, которая тайком качает или отправляет данные. Интернет можно закрыть одной программе — правилом брандмауэра Windows.", Safety.Safe, null));
            page.Children.Add(list);
            bool busy = false;

            async Task Load()
            {
                if (busy || list.IsMouseOver && list.Children.Count > 1) return;
                busy = true;
                try
                {
                    var (links, blocked) = await Task.Run(() => (Procs.Links(), Procs.Blocked()));
                    // имена серверов спрашиваем только у тех, кого покажем
                    var shown = links.Take(20).ToList();
                    var names = await Task.WhenAll(shown.Select(async o => string.Join(", ", (await Task.WhenAll(o.Hosts.Take(3).Select(Procs.HostName))).Distinct()) + (o.Hosts.Length > 3 ? $" +{o.Hosts.Length - 3}" : "")));
                    list.Children.Clear();
                    for (int i = 0; i < shown.Count; i++)
                    {
                        var o = shown[i];
                        var tools = new List<UIElement>();
                        if (!o.Vital && o.Path != null && !blocked.ContainsKey(o.Name))
                            tools.Add(UI.Pill("Без интернета", () => _ = Net(o.Name, o.Title, o.Path, true), false, "Запретить этой программе выходить в интернет").Small());
                        list.Children.Add(LoadRow(o.Title, o.Path, names[i], $"{o.Links} {I18n.T("соед.")}", o.Links / (double)Math.Max(1, shown[0].Links), tools, 104));
                    }
                    if (shown.Count == 0) list.Children.Add(Loading("Нет активных соединений"));
                    if (blocked.Count > 0)
                    {
                        list.Children.Add(new TextBlock { Text = "Без интернета", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Dim, Margin = new Thickness(14, 14, 14, 4) });
                        foreach (var (name, path) in blocked)
                            list.Children.Add(LoadRow(name, path, path ?? "", "", 0, new() { UI.Pill("Вернуть", () => _ = Net(name, name, path, false)).Small() }, 104));
                    }
                }
                catch (Exception e) { Log.Error(e); }
                finally { busy = false; }
            }

            async Task Net(string name, string title, string path, bool off)
            {
                if (off && !Confirm($"Закрыть интернет для «{title}»? Программа продолжит работать, но ничего не скачает и не отправит. Вернуть можно здесь же.")) return;
                status.Text = "Подтверди запрос Windows";
                var why = await Procs.Block(name, path, off);
                status.Text = why != null ? I18n.T(why) : title + ": " + I18n.T(off ? "интернет закрыт ✓" : "интернет снова открыт ✓");
                list.Children.Clear();
                await Load();
            }

            _ = Load();
            list.Live(TimeSpan.FromSeconds(8), Load);
            return page;
        }

        static readonly Dictionary<string, ImageSource> _appIcons = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Программа со значком, полоской и числом справа.</summary>
        static UIElement LoadRow(string title, string path, string note, string value, double part, List<UIElement> tools, double side = 60)
        {
            ImageSource icon = null;
            // список живой: значок одной и той же программы достаём с диска один раз
            if (path != null && !_appIcons.TryGetValue(path, out icon))
            {
                if (_appIcons.Count > 200) _appIcons.Clear();
                icon = _appIcons[path] = FileIcons.Get(path);
            }
            FrameworkElement pic = icon == null ? UI.Icon("\uE71D", 15, UI.Dim) : new Image { Source = icon, Width = 20, Height = 20 };
            var bar = Bar(Math.Clamp(part, 0, 1), "#B8FFFFFF");
            bar.Height = 4;
            var text = UI.Col(
                new TextBlock { Text = title, FontSize = 13, Tag = "no-translate", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = path ?? title },
                new TextBlock { Text = note, FontSize = 11.5, Foreground = UI.Dim, Tag = "no-translate", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = note.Length > 50 ? note : null },
                part > 0 ? bar : null);
            // место под кнопки одинаковое у всех строк — полоски одной длины можно сравнивать глазами
            return UI.Grid($"32,*,84,{side + 8}").M(14, 6, 12, 6).Add(
                pic.HA(HorizontalAlignment.Left).VA(VerticalAlignment.Center),
                text.M(0, 0, 8, 0).At(0, 1),
                new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeights.SemiBold, Tag = "no-translate", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }.At(0, 2),
                UI.Row(tools.ToArray()).HA(HorizontalAlignment.Right).VA(VerticalAlignment.Center).At(0, 3));
        }
    }
}
