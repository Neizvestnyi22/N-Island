using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Звуки, уведомления и подсказки.</summary>
    public partial class SettingsWindow
    {
        UIElement SoundsSec() => Panel(
            Group(null,
                Row("Звуки", "Все звуки N-Island. В режиме «Ночь» и «Не беспокоить» звучат только таймер и важное", Toggle(nameof(Settings.Sounds))),
                Row("Громкость", null, Stepper(nameof(Settings.SoundVolume), 0, 100, 10, v => v + "%", () => Sound.Preview(S.SoundReminder))),
                Row("Ночью тише", "С 22 до 7 звуки вполголоса", Toggle(nameof(Settings.SoundNight)))),
            Group("Важное",
                Row("Таймер и помодоро", "Мелодия повторяется трижды, чтобы её точно услышали", SoundPicker(nameof(Settings.SoundTimer), true)),
                Row("Напоминания", "Вода, намаз и другие мягкие напоминания", SoundPicker(nameof(Settings.SoundReminder))),
                Row("События и важные слова", "События календаря и уведомления с важными словами", SoundPicker(nameof(Settings.SoundAlert)))),
            Group("Повседневное",
                Row("Уведомления", "Если включён звук уведомлений в разделе «Звонки и уведомления»", SoundPicker(nameof(Settings.SoundNotify))),
                Row("Дело сделано", "Отметил задачу, привычку или выпил дневную норму воды", SoundPicker(nameof(Settings.SoundDone))),
                Row("Зарядка", "Подключили или отключили зарядку, низкий заряд", SoundPicker(nameof(Settings.SoundPower))),
                Row("Устройства", "Флешка, наушники, другое устройство вывода", SoundPicker(nameof(Settings.SoundDevice))),
                Row("Снимок по просьбе с телефона", "Слышно, когда экран снимают через бота", SoundPicker(nameof(Settings.SoundShot)))),
            Group("Остров",
                Row("Раскрытие острова", null, SoundPicker(nameof(Settings.SoundOpen))),
                Row("Персонаж", "Когда его гладят или тыкают", SoundPicker(nameof(Settings.SoundPet)))),
            Group("Свой звук у приложений", AppSoundRows()),
            Note("Звуки синтезируются самим N-Island — без файлов и интернета. Нажми на название, чтобы увидеть все звуки сразу или выбрать свой файл (WAV, MP3, M4A)."));

        /// <summary>Выбор звука: нажатие открывает все звуки плиткой, рядом — «Прослушать».</summary>
        static UIElement SoundPicker(string prop, bool repeat = false)
        {
            var p = P(prop);
            return SoundPick(() => (string)p.GetValue(S), v => p.SetValue(S, v), repeat);
        }

        static UIElement SoundPick(Func<string> get, Action<string> set, bool repeat = false, string none = null)
        {
            var name = UI.Text("", 13, true);
            string Shown() => get() is { } v ? Sound.NameOf(v) : I18n.T(none ?? "—");
            name.Text = Shown();
            name.MaxWidth = 170;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            Button open = null;
            open = UI.Pill(name, () => SoundPopup(open, get(), none, v => { set(v); name.Text = Shown(); Sound.Preview(v, repeat); }));
            open.MinWidth = 118;
            return UI.Row(open, UI.IconBtn("\uE768", () => Sound.Preview(get(), repeat), 12, 30, "Прослушать"));
        }

        internal static Border SoundPopup(UIElement at, string current, string none, Action<string> pick)
        {
            var grid = new UniformGrid { Columns = 4 };
            var pop = new Popup { PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 6, PopupAnimation = PopupAnimation.None };
            void Add(string key, string title)
            {
                var b = UI.Pill(UI.Text(title, 12, key == current), () => { pop.IsOpen = key is null or "none" || key == current; pick(key); if (key is null or "none") pop.IsOpen = false; });
                b.Margin = new Thickness(3);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                if (key == current) b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
                grid.Children.Add(b);
            }
            if (none != null) Add(null, I18n.T(none));
            foreach (var (key, title) in Sound.Themes) Add(key, I18n.T(title));
            var file = UI.Pill(UI.Text(I18n.T("Свой файл…"), 12), () =>
            {
                pop.IsOpen = false;
                var d = new Microsoft.Win32.OpenFileDialog { Filter = I18n.T("Звук") + " (*.wav;*.mp3;*.m4a;*.wma;*.flac)|*.wav;*.mp3;*.m4a;*.wma;*.flac" };
                if (d.ShowDialog() == true && File.Exists(d.FileName)) pick("file:" + d.FileName);
            });
            file.Margin = new Thickness(3);
            grid.Children.Add(file);
            var box = new Border
            {
                Child = grid, Width = 470, Padding = new Thickness(7), CornerRadius = new CornerRadius(18), Margin = new Thickness(14),
                Background = UI.Hex("#F21C1C20"), BorderBrush = UI.Hex("#26FFFFFF"), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.45 },
            };
            pop.Child = box;
            pop.IsOpen = true;
            Motion.Enter(box, 0, -8);
            return box;
        }

        UIElement[] AppSoundRows()
        {
            var apps = NotificationLog.Items.Select(i => i.App).Concat((S.AppSounds ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')[0]))
                .Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
            if (apps.Count == 0) return new[] { Row("Пока пусто", "Приложения появятся здесь после первого уведомления", new Border()) };
            return apps.Select(a => Row(a, null, SoundPick(() => Sound.ForApp(a), v => Sound.SetForApp(a, v), false, "Как у всех"))).ToArray();
        }

        // ---------- уведомления ----------

        UIElement NotifyLook() => Group("Вид и порядок",
            Row("Строк текста", "Длинное сообщение видно целиком, остров становится выше", Stepper(nameof(Settings.NotifyLines), 1, 3, 1, v => v.ToString())),
            Row("Полоска времени", "Показывает, сколько уведомление ещё провисит. Наведи мышь — оно подождёт", Toggle(nameof(Settings.NotifyTimeLine))),
            Row("Читать вслух", "Голос называет приложение и отправителя", Toggle(nameof(Settings.NotifySpeak))));

        UIElement NotifyQuiet() => Group("Тихие часы",
            Row("Тихие часы", "Уведомления не всплывают и ждут в центре. Важные слова и звонки проходят", Toggle(nameof(Settings.NotifyQuiet))),
            Row("С какого часа", null, Stepper(nameof(Settings.NotifyQuietFrom), 0, 23, 1, v => $"{v}:00")),
            Row("До какого часа", null, Stepper(nameof(Settings.NotifyQuietTo), 0, 23, 1, v => $"{v}:00")),
            Wide("Сейчас молчат", "Наведи мышь на уведомление и нажми «тише» — приложение помолчит час", MutedList()));

        static UIElement MutedList()
        {
            var wrap = new WrapPanel();
            void Fill()
            {
                wrap.Children.Clear();
                foreach (var m in IslandWindow.Muted())
                {
                    var b = UI.Pill($"{m.Key} · {(m.Value == DateTime.MaxValue ? I18n.T("всегда") : I18n.T("до") + " " + m.Value.ToString("HH:mm"))}  ✕", () => { IslandWindow.Mute(m.Key, null); Fill(); });
                    b.Margin = new Thickness(0, 0, 6, 6);
                    wrap.Children.Add(b);
                }
                if (wrap.Children.Count == 0) wrap.Children.Add(UI.Text(I18n.T("Никто не заглушён"), 12.5, false, UI.Hex("#9CFFFFFF")));
            }
            Fill();
            return wrap;
        }

        UIElement NudgesGroup() => Group("Подсказки острова", Nudges.All.Select(n =>
        {
            var box = new CheckBox { Style = UI.St("Switch"), IsChecked = Nudges.On(n.Key) };
            box.Click += (_, _) => Nudges.Set(n.Key, box.IsChecked == true);
            return Row(n.Name, n.Hint, box);
        }).ToArray());
    }
}
