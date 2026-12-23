using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Панель справа в окне визуализатора: рисунки, цвета, движение, частоты, текст песни и плеер.</summary>
    public partial class VisualizerWindow
    {
        const double PanelWidth = 372, Beside = 1080;
        readonly Border _panel = new()
        {
            Width = PanelWidth, CornerRadius = new CornerRadius(22), Background = UI.Hex("#EE121216"), BorderThickness = new Thickness(1), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform(PanelWidth + 30, 0),
        };
        readonly Border _tabs = new() { Margin = new Thickness(14, 14, 14, 10) };
        readonly ScrollViewer _body = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14, 0, 14, 14), Focusable = false };
        StyleGallery _gallery;
        string _tab = "";

        static readonly (string Key, string Title)[] Tabs = { ("styles", "Рисунки"), ("looks", "Виды"), ("color", "Цвет"), ("fx", "Движение"), ("sound", "Частоты"), ("view", "Вид"), ("text", "Текст"), ("audio", "Звук"), ("player", "Плеер"), ("songs", "Песни") };

        void BuildPanel()
        {
            _panel.BorderBrush = UI.Res("SoftRimBrush");
            _panel.Child = UI.Grid(null, "a,*").Add(_tabs, _body.At(1, 0));
            _panel.MouseLeftButtonDown += (_, e) => e.Handled = true;
            _panel.MouseRightButtonUp += (_, e) => e.Handled = true;
            _panel.MouseWheel += (_, e) => e.Handled = true;
            _root.Children.Add(_panel);
        }

        void FitPanel()
        {
            _panel.Width = Math.Min(PanelWidth, Math.Max(200, ActualWidth - 24));
            // плеер остаётся виден: панель стоит над ним, а в широком окне — рядом
            bool beside = ActualWidth >= Beside;
            _dock.HorizontalAlignment = HorizontalAlignment.Stretch;
            double side = _dock.Margin.Left;
            _dock.Margin = new Thickness(side, _dock.Margin.Top, beside && _tab != "" ? PanelWidth + side + 12 : side, side);
            double taken = beside && _tab != "" ? PanelWidth : 0;
            // надписи встают по середине свободного места, а не под панель
            _lyric.Margin = new Thickness(_lyric.Margin.Left, 0, _lyric.Margin.Left + taken, _lyric.Margin.Bottom);
            _cover.Margin = new Thickness(0, 0, taken, 0);
            double tall = _dock.ActualHeight * _dockScale + side + 10;
            _panel.Margin = new Thickness(12, DockTop && !beside ? tall : 58, 14, beside || DockTop ? 16 : tall);
        }

        void OpenPanel(string tab)
        {
            if (_mini && tab != "") ToggleMini();
            bool was = _tab != "", on = tab != "";
            _tab = tab;
            if (on)
            {
                FitPanel();
                _panel.Visibility = Visibility.Visible;
                _tabs.Child = UI.Tabs(Tabs, tab, t => { _tab = t; FillPanel(); });
                FillPanel();
            }
            else _gallery = null;
            if (was != on)
            {
                var a = new DoubleAnimation(on ? 0 : PanelWidth + 30, TimeSpan.FromMilliseconds(on ? 340 : 240)) { EasingFunction = new CubicEase { EasingMode = on ? EasingMode.EaseOut : EasingMode.EaseIn } };
                if (!on) a.Completed += (_, __) => { if (_tab == "") { _panel.Visibility = Visibility.Collapsed; _body.Content = null; } };
                ((TranslateTransform)_panel.RenderTransform).BeginAnimation(TranslateTransform.XProperty, a);
                Arrange();
            }
            SyncStyle();
            Wake();
        }

        void FillPanel()
        {
            _gallery = null;
            _body.Content = _tab switch
            {
                "color" => ColorTab(),
                "fx" => MotionTab(),
                "sound" => SoundTab(),
                "text" => TextTab(),
                "player" => PlayerTab(),
                "view" => ViewTab(),
                "looks" => LooksTab(),
                "audio" => AudioTab(),
                "songs" => SongsTab(),
                "styles" => StylesTab(),
                _ => null,
            };
            if (_body.Content is FrameworkElement top) top.VerticalAlignment = VerticalAlignment.Top;
            _body.ScrollToTop();
        }

        // ------------------------------------------------------------------
        //  Детали вкладок
        // ------------------------------------------------------------------

        static UIElement Sect(string title, params UIElement[] rows)
        {
            var box = new StackPanel();
            foreach (var r in rows) box.Children.Add(r);
            var card = new Border { CornerRadius = new CornerRadius(16), Background = UI.Hex("#12FFFFFF"), Padding = new Thickness(0, 4, 0, 4), Child = box };
            return title == null ? card.M(0, 0, 0, 12) : UI.Col(UI.Text(title, 12.5, true).M(6, 2, 0, 7), card).M(0, 0, 0, 12);
        }

        static UIElement Pad(FrameworkElement e) => e.M(12, 8, 12, 8);

        /// <summary>Ползунок во всю ширину панели: название слева, значение справа. Двойной клик возвращает значение по умолчанию.</summary>
        static UIElement Num(string title, string prop, int min, int max, int step, Func<int, string> fmt = null, string desc = null)
        {
            var p = typeof(Settings).GetProperty(prop);
            fmt ??= v => v + "%";
            var value = UI.Text("", 12.5, true).Own();
            var bar = UI.Slider(max);
            (bar.Minimum, bar.TickFrequency, bar.IsSnapToTickEnabled, bar.SmallChange, bar.LargeChange, bar.Foreground) = (min, step, true, step, step, Brushes.White);
            void Load() { int v = (int)p.GetValue(S); value.Text = I18n.T(fmt(v)); if ((int)bar.Value != v) bar.Value = v; }
            Load();
            bar.ValueChanged += (_, __) => { if (bar.IsLoaded) { p.SetValue(S, (int)Math.Round(bar.Value)); Load(); } };
            bar.MouseDoubleClick += (_, __) => { p.SetValue(S, p.GetValue(new Settings())); Load(); };
            System.Windows.Automation.AutomationProperties.SetName(bar, I18n.T(title));
            var all = UI.Col(UI.Grid("*,a").Add(UI.Text(title, 13).Wrap(), value.At(0, 1)));
            if (desc != null) all.Children.Add(UI.Text(desc, 11.5, false, UI.Dim).Wrap().M(0, 1, 0, 0));
            all.Children.Add(bar.M(0, 6, 0, 0));
            return all.M(14, 8, 14, 8);
        }

        static UIElement Flag(string title, string prop, string desc = null) => SettingsWindow.Row(title, desc, SettingsWindow.Toggle(prop));

        UIElement StylesTab()
        {
            _gallery = new StyleGallery(_viz.VisualStyle) { Palette = _viz.Palette, Cover = Tones.Now.Mark };
            _gallery.Picked += k => SetStyle(k);
            _gallery.StarsChanged += SyncStyle;
            return UI.Col(_gallery, Sect("Автосмена",
                Flag("Менять рисунок сам", nameof(Settings.VizAuto), "По избранным, если они есть"),
                SettingsWindow.Row("Когда", null, SettingsWindow.Seg(nameof(Settings.VizAutoWhen), ("time", "По времени"), ("track", "С песней"), ("part", "С припевом"))),
                Num("Интервал", nameof(Settings.VizAutoSec), 10, 300, 10, v => v + " с"),
                Flag("В случайном порядке", nameof(Settings.VizAutoRandom)),
                Flag("Плавная смена", nameof(Settings.VizFade)),
                Flag("Новая палитра с каждой песней", nameof(Settings.VizAutoPalette))));
        }

        UIElement ColorTab()
        {
            var pal = new WrapPanel();
            void Mark() { foreach (Button b in pal.Children) b.Chosen((string)b.Tag == _viz.Palette); }
            foreach (var (key, name) in Visualizer.Palettes)
            {
                var k = key;
                var swatch = new Border { Width = 24, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 6, 0), Background = SettingsWindow.PaletteBrush(k) };
                var b = UI.Pill(UI.Row(swatch, UI.Text(name, 11.5)), () => { SetPalette(k); Mark(); }).Small().M(0, 0, 6, 6);
                b.Tag = k;
                pal.Children.Add(b);
            }
            Mark();
            return UI.Col(
                Sect("Палитра", Pad(pal),
                    SettingsWindow.Row("Свои цвета", null, UI.Row(SettingsWindow.Checked(nameof(Settings.VizColorA), 84, Fields.Hex, "#FF2D95"), SettingsWindow.Checked(nameof(Settings.VizColorB), 84, Fields.Hex, "#00E5FF").M(6, 0, 0, 0)))),
                Sect("Свет",
                    Num("Яркость", nameof(Settings.VizBright), 40, 160, 10),
                    Num("Насыщенность", nameof(Settings.VizSat), 0, 150, 10),
                    Num("Свечение", nameof(Settings.VizGlow), 0, 100, 10),
                    Num("Перелив цветов", nameof(Settings.VizHue), 0, 100, 5),
                    Num("Обложка под тему", nameof(Settings.VizThemeMix), 0, 100, 5)),
                Sect("Фон", Pad((FrameworkElement)SettingsWindow.Seg(nameof(Settings.VizBg), ("none", "Чёрный"), ("dark", "Тёмный"), ("art", "Обложка"), ("vignette", "Виньетка")))));
        }

        /// <summary>Готовые характеры: чувствительность, плавность, след, скорость, удары, свечение.</summary>
        static readonly (string Name, int Sens, int Smooth, int Trail, int Speed, int Beat, int Glow, bool Flash)[] Moods =
        {
            ("Обычно", 100, 25, 50, 100, 100, 30, false), ("Спокойно", 80, 65, 65, 60, 40, 40, false), ("Вечеринка", 130, 10, 55, 140, 180, 50, true),
            ("Кино", 90, 50, 80, 50, 70, 70, false), ("Чётко", 110, 5, 15, 100, 110, 10, false), ("Космос", 90, 45, 95, 70, 80, 60, false),
        };

        UIElement MotionTab()
        {
            var moods = new WrapPanel();
            foreach (var m in Moods)
            {
                var b = UI.Pill(m.Name, () =>
                {
                    (S.VizSens, S.VizSmooth, S.VizTrail, S.VizSpeed, S.VizBeatFx, S.VizGlow, S.VizBeatFlash) = (m.Sens, m.Smooth, m.Trail, m.Speed, m.Beat, m.Glow, m.Flash);
                    FillPanel();
                }).Small().M(0, 0, 6, 6);
                pick(b, m.Sens == S.VizSens && m.Smooth == S.VizSmooth && m.Trail == S.VizTrail && m.Speed == S.VizSpeed && m.Beat == S.VizBeatFx && m.Glow == S.VizGlow);
                moods.Children.Add(b);
            }
            static void pick(Button b, bool on) => b.Chosen(on);
            return UI.Col(
                Sect("Характер", Pad(moods)),
                Sect("Движение",
                    Num("Скорость", nameof(Settings.VizSpeed), 10, 400, 10),
                    Num("Плавность", nameof(Settings.VizSmooth), 0, 90, 5, v => v.ToString()),
                    Num("След", nameof(Settings.VizTrail), 0, 100, 5, v => v.ToString()),
                    Num("Плотность", nameof(Settings.VizDensity), 30, 300, 10),
                    Num("Реакция на удары", nameof(Settings.VizBeatFx), 0, 200, 10),
                    Flag("Вспышка на ударе", nameof(Settings.VizBeatFlash)),
                    Flag("Зеркало", nameof(Settings.VizMirror))),
                Sect("Окно",
                    SettingsWindow.Row("Качество", null, SettingsWindow.Seg(nameof(Settings.VizQuality), (1, "Эконом"), (2, "Обычно"), (3, "Высокое"))),
                    SettingsWindow.Row("Кадров в секунду", null, SettingsWindow.Seg(nameof(Settings.VizWinFps), (20, "20"), (30, "30"), (60, "60"))),
                    Flag("Беречь плавность", nameof(Settings.VizAdaptive), "Не успевает — картинка чуть мягче, зато без рывков"),
                    Flag("Экономить в тишине", nameof(Settings.VizPauseSave), "На паузе рисует реже"),
                    Num("Заставка", nameof(Settings.VizSaver), 0, 60, 1, v => v == 0 ? "нет" : v + " мин", "Музыка играет, а за компьютером никого — окно откроется на весь экран"),
                    SettingsWindow.Row("Клавиши", null, UI.Pill("Показать", () => Flash(Keys, 9)).Small())));
        }

        UIElement SoundTab() => UI.Col(
            Sect("Баланс частот", Pad(BalanceView.Card())),
            Sect("Отклик",
                Num("Чувствительность", nameof(Settings.VizSens), 20, 400, 10),
                Num("Сила выравнивания", nameof(Settings.VizBalancePower), 0, 100, 10, null, "Насколько сильно поднимать тихие частоты"),
                Num("Порог тишины", nameof(Settings.VizGate), 0, 30, 1, null, "Шум тише порога не двигает картинку"),
                Num("Контраст", nameof(Settings.VizContrast), 60, 200, 10, null, "Больше — громкое выше, тихое ниже")));

        // ------------------------------------------------------------------
        //  Текст песни
        // ------------------------------------------------------------------

        UIElement TextTab()
        {
            return UI.Col(
                Sect(null,
                    Flag("Строка поверх рисунка", nameof(Settings.VizLyrics)),
                    SettingsWindow.Row("Место", null, SettingsWindow.Seg(nameof(Settings.VizLyricPos), ("bottom", "Внизу"), ("center", "В центре"))),
                    Num("Размер", nameof(Settings.VizLyricSize), 50, 200, 10),
                    SettingsWindow.Row("Цвет строки", null, SettingsWindow.Seg(nameof(Settings.VizLyricColor), ("white", "Белый"), ("cover", "Обложка"), ("custom", "Свой"))),
                    Num("Тень под строкой", nameof(Settings.VizLyricShade), 0, 100, 10),
                    SettingsWindow.Row("Сдвиг текста", "Если строки спешат или отстают", UI.Row(
                        UI.Pill("−0,2 с", () => { M.AdjustOffset(-0.2); Offset(); }).Small(), UI.Pill("+0,2 с", () => { M.AdjustOffset(0.2); Offset(); }).Small().M(6, 0, 0, 0)))),
                new LyricsWall { Size = 14, Height = 320 });
            void Offset() => Flash(I18n.T("Сдвиг текста: ") + M.LyricsOffset.ToString("+0.0;−0.0;0") + I18n.T(" с"), 1.4);
        }

        // ------------------------------------------------------------------
        //  Плеер
        // ------------------------------------------------------------------

        UIElement PlayerTab()
        {
            var rate = UI.Pill(M.Rate.ToString("0.##") + "×", () => M.CycleRate(), false, "Скорость воспроизведения").Small();
            rate.IsEnabled = M.CanRate;
            var sleep = new WrapPanel();
            foreach (int min in new[] { 0, 15, 30, 60, 90 })
            {
                int m = min;
                sleep.Children.Add(UI.Pill(m == 0 ? "Нет" : m + I18n.T(" мин"), () => { TimerService.I.SetSleep(m); TimerService.I.SetSleepAfterTrack(false); FillPanel(); }).Small().Chosen(m == 0 && TimerService.I.SleepAt == null && !TimerService.I.SleepAfterTrack).M(0, 0, 6, 6));
            }
            sleep.Children.Add(UI.Pill("После песни", () => { TimerService.I.SetSleepAfterTrack(true); FillPanel(); }).Small().Chosen(TimerService.I.SleepAfterTrack).M(0, 0, 6, 6));
            string at = TimerService.I.SleepAt is DateTime t ? I18n.T("Музыка остановится в ") + t.ToString("HH:mm") : null;
            return UI.Col(
                Sect("Источник",
                    SettingsWindow.Row(string.IsNullOrEmpty(M.SourceName) ? "Ничего не играет" : M.SourceName, null, UI.Pill("Другой", () => M.CycleSource(), false, "Переключиться на другую программу с музыкой").Small()),
                    SettingsWindow.Row("Скорость", M.CanRate ? null : "Этот плеер не даёт менять скорость", rate),
                    SettingsWindow.Row("Повтор отрезка", M.CanSeek ? "Нажми в начале и ещё раз в конце" : "Этот плеер не даёт перематывать", UI.Pill(M.LoopB != null ? "A–B ✓" : M.LoopA != null ? "A…" : "A–B", LoopAb).Small())),
                Sect("Таймер сна", at == null ? Pad(sleep) : Pad(UI.Col(UI.Text(at, 12, false, UI.Dim).M(0, 0, 0, 8), sleep))),
                Sect("Плеер в островке",
                    Flag("Визуализатор в плеере", nameof(Settings.MediaVisual)),
                    Flag("Мягкие края", nameof(Settings.VizSoft), "Без квадрата за плеером"),
                    SettingsWindow.Row("Такой же рисунок в островке", null, UI.Pill("Поставить", () => { (S.VizStyle, S.VizPalette) = (_viz.VisualStyle, _viz.Palette); Flash("Готово: в островке тот же рисунок"); }).Small())));
        }
    }
}
