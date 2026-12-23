using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    // Центр управления → Безопасность Windows
    public partial class SettingsWindow
    {
        UIElement SafeSec()
        {
            var page = new StackPanel();
            // аудит
            var audit = new StackPanel();
            page.Children.Add(Group("Настройки безопасности Windows",
                Item("Проверить", "Защитник и его базы, брандмауэр, UAC, SmartScreen, подмена сайтов в hosts, прокси, удалённый рабочий стол, неподписанные программы в автозапуске.", Safety.Safe,
                    Act("Проверить", async () =>
                    {
                        audit.Children.Clear();
                        audit.Children.Add(Loading("Проверяю…"));
                        var list = await WinSafety.Audit();
                        audit.Children.Clear();
                        foreach (var (lvl, title, advice) in list)
                        {
                            var (glyph, color) = lvl switch { 2 => ("", "#FF453A"), 1 => ("", "#FF9F0A"), _ => ("", "#30D158") };
                            audit.Children.Add(UI.Grid("a,*").M(14, 5, 14, 5).Add(UI.Icon(glyph, 14, UI.Hex(color)).VA(VerticalAlignment.Top).M(0, 2, 10, 0),
                                UI.Col(new TextBlock { Text = I18n.T(title), FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                                       advice == null ? null : new TextBlock { Text = I18n.T(advice), FontSize = 12, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap }).At(0, 1)));
                        }
                        return null;
                    }, null, true),
                    extra: UI.Pill("Безопасность Windows", () => SystemService.Run("windowsdefender:"))),
                audit));

            page.Children.Add(Group("Автозагрузка",
                Row("Следить за автозагрузкой", "Сообщу, когда какая-то программа пропишет себя в автозапуск Windows — так закрепляется большинство вредоносных программ",
                    ToggleAct(nameof(Settings.AvWatchStartup), v => { S.AvWatchStartup = v; WinSafety.Watch(); }))));

            // файлы, оставшиеся в карантине прошлых версий
            var box = new StackPanel();
            var old = Group("Карантин прошлых версий", Info("Здесь файлы, которые раньше убрал антивирус приложения. Верни нужные или удали их."), box);
            void Render()
            {
                box.Children.Clear();
                var all = OldQuarantine.All();
                old.Visibility = all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                foreach (var it in all)
                {
                    var id = it.Id;
                    box.Children.Add(UI.Grid("*,a,a").M(14, 4, 14, 4).Add(
                        UI.Col(new TextBlock { Text = System.IO.Path.GetFileName(it.Original), FontSize = 13, FontWeight = FontWeights.SemiBold, Tag = "no-translate" },
                               new TextBlock { Text = $"{it.At:dd.MM.yyyy} · {Maint.Size(it.Size)} · {it.Original}", FontSize = 11, Foreground = UI.Dim, Tag = "no-translate", TextTrimming = TextTrimming.CharacterEllipsis }),
                        UI.Pill("Вернуть", () => { var e = OldQuarantine.Restore(id); if (e != null) App.Island.Toast("\uE7BA", "Не удалось", e); Render(); }, false, "Файл вернётся на прежнее место").At(0, 1),
                        UI.Pill("Удалить навсегда", () => { OldQuarantine.Delete(id); Render(); }, false, "Удалить зашифрованную копию без возможности восстановления").At(0, 2).M(6, 0, 0, 0)));
                }
            }
            Render();
            page.Children.Add(old);
            page.Children.Add(Note("Файлы на вирусы проверяет Защитник Windows. N-Island смотрит только настройки и автозагрузку."));
            return page;
        }
    }
}
