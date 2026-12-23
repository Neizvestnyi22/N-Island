using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public partial class SettingsWindow
    {
        /// <summary>Опыт в программах: что помощник выучил, пока работал. Всё лежит обычными файлами.</summary>
        static UIElement LoreRows()
        {
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                var all = Lore.All();
                foreach (var b in all)
                {
                    var what = string.Join("  ·  ", b.Ways.OrderByDescending(w => w.Good).Take(3).Select(w => w.What));
                    var note = UI.Text(string.Format(I18n.T("путей {0}, мест {1}, правил {2}"), b.Ways.Count, b.Map.Values.Sum(x => x.Count), b.Rules.Count) + (what == "" ? "" : "\n" + what), 11.5, false, UI.Dim).Own().Wrap();
                    list.Children.Add(UI.Grid("*,a,a").Add(UI.Col(UI.Text(b.Title, 13).Own(), note).VA(VerticalAlignment.Center),
                        UI.IconBtn("\uE8A5", () => { try { Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Lore.FileOf(b) }, UseShellExecute = false }); } catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Log.Info("lore open: " + e.Message); } }, 12, 30, "Открыть файл и поправить").At(0, 1),
                        UI.IconBtn("\uE74D", () => { Lore.Forget(b); Fill(); }, 12, 30, "Забыть эту программу").At(0, 2)).M(0, 3, 0, 5));
                }
                if (all.Count == 0) list.Children.Add(UI.Text("Пока пусто. Попроси помощника что-нибудь сделать в программе — удачный путь появится здесь, и в следующий раз он пройдёт его сразу.", 12.5, false, UI.Dim).Wrap());
            }
            list.IsVisibleChanged += (_, __) => { if (list.IsVisible) { Lore.Reload(); Fill(); } };
            Fill();
            return Group("Опыт в программах",
                Row("Запоминать, где что находится", "Только названия кнопок и меню. Документы, переписка, сайты и то, что ты печатаешь, сюда не попадают; всё остаётся на этом ПК", Toggle(nameof(Settings.AiLore))),
                Wide(null, null, list));
        }
    }
}
