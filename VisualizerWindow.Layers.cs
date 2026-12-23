using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Раскладки окна (рисунок, обложка, текст, обложка с текстом), набор кнопок и вкладки «Вид», «Звук», «Песни».</summary>
    public partial class VisualizerWindow
    {
        static readonly (string Key, string Name, string Glyph)[] Layouts =
        {
            ("scene", "Рисунок", "\uE9D9"), ("cover", "Обложка", "\uE8B9"), ("lyrics", "Текст", "\uE8D2"), ("split", "Обложка и текст", "\uE89F"),
        };

        readonly Border _backArt = new() { Opacity = 0, Margin = new Thickness(-60), CacheMode = new BitmapCache(0.25) };
        readonly Border _veil = new() { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
        readonly StackPanel _big = new() { VerticalAlignment = VerticalAlignment.Center };
        CoverArt _bigArt;
        /// <summary>Мягкая тень под строкой текста.</summary>
        readonly Border _shade = new() { IsHitTestVisible = false, Height = 190, VerticalAlignment = VerticalAlignment.Bottom, Background = new RadialGradientBrush(Color.FromArgb(0xB4, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)) };
        readonly TextBlock _bigTitle = Big(28, FontWeights.Bold, "#FFFFFFFF"), _bigArtist = Big(17, FontWeights.SemiBold, "#E6FFFFFF"), _bigAlbum = Big(14, FontWeights.Normal, "#BFFFFFFF");
        LyricsWall _wall;

        static TextBlock Big(double size, FontWeight weight, string color) => new()
        {
            FontSize = size, FontWeight = weight, Foreground = UI.Hex(color), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center, Tag = "no-translate",
        };

        string Layout => _mini ? "scene" : S.VizLayout;
        /// <summary>На экране уже весь текст — отдельная строка поверх не нужна.</summary>
        bool HasWall => Layout is "lyrics" or "split";

        readonly ImageBrush _softBrush = new() { Stretch = Stretch.UniformToFill };

        /// <summary>
        /// Размытая обложка для фона: считается один раз на песню. Живое размытие видеокарта повторяла бы на каждом кадре рисунка.
        /// </summary>
        static ImageSource Softened(ImageSource art)
        {
            const int n = 96;
            if (art is not BitmapSource src || src.PixelWidth < 2 || src.PixelHeight < 2) return art;
            try
            {
                double k = (double)n / Math.Min(src.PixelWidth, src.PixelHeight);
                var small = new FormatConvertedBitmap(new TransformedBitmap(src, new ScaleTransform(k, k)), PixelFormats.Bgr32, null, 0);
                int w = small.PixelWidth, h = small.PixelHeight;
                var px = new int[w * h];
                small.CopyPixels(px, w * 4, 0);
                Backdrop.Soften(px, w, h, 7);
                var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
                made.Freeze();
                return made;
            }
            catch { return art; }
        }

        /// <summary>Слой с тенью под текстом: тень считается, когда меняется текст, а не на каждом кадре рисунка под ним.</summary>
        static Grid Still(UIElement e) => new() { IsHitTestVisible = false, CacheMode = new BitmapCache(1.5) { EnableClearType = false }, Children = { e } };

        void BuildLayers()
        {
            _backArt.Background = _softBrush;
            _bigArt = new CoverArt(_artBrush);
            _big.Children.Add(_bigArt);
            _big.Children.Add(_bigTitle.M(0, 22, 0, 0));
            _big.Children.Add(_bigArtist.M(0, 5, 0, 0));
            _big.Children.Add(_bigAlbum.M(0, 4, 0, 0));
            _bigTitle.MaxHeight = 78;
            _stage.ClipToBounds = true;
            foreach (var e in new UIElement[] { _backArt, _viz, _was, _veil, _shade, _big }) _stage.Children.Add(e);
        }

        void ArrangeLayers(double w, double h, bool tiny)
        {
            string mode = Layout;
            _backArt.Show(S.VizCoverBack > 0 && M.Art != null);
            _backArt.Opacity = Math.Clamp(S.VizCoverBack, 0, 100) / 100.0;
            _veil.Opacity = mode == "scene" ? 0 : Math.Clamp(S.VizDim, 0, 95) / 100.0;
            bool art = mode is "cover" or "split";
            _big.Show(art);
            double right = _tab != "" && w >= Beside ? PanelWidth + 12 : 0, free = Math.Max(200, w - right), floor = tiny ? 80 : DockTop ? 40 : _dock.ActualHeight * _dockScale + 40;
            if (mode == "cover" && S.VizLyrics) floor += tiny ? 24 : 56;
            if (art)
            {
                double half = mode == "split" ? free * 0.46 : free;
                double side = Math.Clamp(Math.Min(half * 0.62, (h - floor) * (tiny ? 0.42 : 0.56)), 60, 460);
                side *= Math.Clamp(S.VizCoverSize, 50, 150) / 100.0;
                _bigArt.Set(S.VizCoverShape, side, M.IsPlaying);
                _bigArt.Show(M.Art != null);
                _big.Width = Math.Max(120, half - 48);
                _big.HorizontalAlignment = HorizontalAlignment.Left;
                _big.Margin = new Thickness(24, tiny ? 8 : DockTop ? _dock.ActualHeight * _dockScale + 40 : 30, 0, floor);
                double k = Math.Clamp(side / 260, 0.6, 1.4);
                (_bigTitle.FontSize, _bigArtist.FontSize, _bigAlbum.FontSize) = (26 * k, 16.5 * k, 13.5 * k);
                _bigAlbum.Show(!tiny && _bigAlbum.Text.Length > 0);
            }
            if (HasWall)
            {
                if (_wall == null || _wall.Centered != (mode == "lyrics"))
                {
                    if (_wall != null) _stage.Children.Remove(_wall);
                    _wall = new LyricsWall { Centered = mode == "lyrics" };
                    _stage.Children.Insert(_stage.Children.IndexOf(_big) + 1, _wall);
                }
                _wall.Size = Math.Clamp(free / (mode == "lyrics" ? 30 : 40), 14, 44) * Math.Clamp(S.VizLyricSize, 50, 200) / 100;
                double gap = mode == "lyrics" ? free * 0.10 : free * 0.48;
                _wall.Margin = new Thickness(gap, tiny ? 10 : DockTop ? _dock.ActualHeight * _dockScale + 40 : 60, right + (mode == "lyrics" ? free * 0.10 : 24), floor);
            }
            else if (_wall != null) { _stage.Children.Remove(_wall); _wall = null; }
        }

        bool DockTop => S.VizDockPos == "top" && !_mini;
        double _dockScale => ((ScaleTransform)_dock.LayoutTransform).ScaleY;

        void NextLayout()
        {
            int i = Array.FindIndex(Layouts, l => l.Key == S.VizLayout);
            var next = Layouts[(i + 1) % Layouts.Length];
            S.VizLayout = next.Key;
            Flash(I18n.T("Раскладка: ") + I18n.T(next.Name));
        }

        // ------------------------------------------------------------------
        //  Вид панели плеера
        // ------------------------------------------------------------------

        void Paint()
        {
            byte a = (byte)(255 * Math.Clamp(S.VizDockAlpha, 0, 100) / 100);
            var tones = Tones.Now;
            var ground = S.VizDockTint && M.Art != null ? ColorUtil.Mix(Color.FromRgb(0x12, 0x12, 0x16), tones.Mark, 0.16) : Color.FromRgb(0x12, 0x12, 0x16);
            _dock.Background = new SolidColorBrush(Color.FromArgb(a, ground.R, ground.G, ground.B));
            _dock.BorderThickness = new Thickness(a < 20 ? 0 : 1);
            var mark = S.VizDockTint && M.Art != null ? ColorUtil.Mix(tones.Mark, Colors.White, 0.35) : Colors.White;
            _seek.Foreground = new SolidColorBrush(mark);
            _wave.Tint = mark;
            _wave.Show(S.VizDockWave);
            _seek.Show(!S.VizDockWave);
        }

        /// <summary>Все кнопки, которые можно поставить в нижний ряд.</summary>
        (string Key, string Glyph, string Name, Action Click)[] AllKeys() => new (string, string, string, Action)[]
        {
            ("star", "\uE734", "Рисунок в избранное", () => { bool on = StyleGallery.ToggleStar(_viz.VisualStyle); SyncStyle(); _gallery?.Repaint(); Flash(on ? "Рисунок в избранном" : "Рисунок убран из избранного"); }),
            ("random", "\uE945", "Случайный рисунок (R)", () => RandomStyle()),
            ("palette", "\uE790", "Следующая палитра (C)", NextPalette),
            ("auto", "\uE895", "Автосмена рисунков (A)", ToggleAuto),
            ("layout", "\uE89F", "Раскладка окна (V)", NextLayout),
            ("lyrics", "\uE8D2", "Текст песни (L)", () => S.VizLyrics = !S.VizLyrics),
            ("clock", "\uE823", "Часы (K)", () => S.VizClock = !S.VizClock),
            ("cover", "\uE8B9", "Обложка в центре (O)", () => S.VizCover = !S.VizCover),
            ("mirror", "\uE8AB", "Зеркало", () => S.VizMirror = !S.VizMirror),
            ("quality", "\uE7F4", "Качество картинки (Q)", CycleQuality),
            ("shot", "\uE722", "Снимок: в буфер и в «Изображения» (S)", Snapshot),
            ("ab", "\uE8EE", "Повтор отрезка A–B", LoopAb),
            ("speed", "\uEC4A", "Скорость воспроизведения", () => { M.CycleRate(); UI.After(300, () => Flash(I18n.T("Скорость: ") + M.Rate.ToString("0.##") + "×")); }),
            ("sleep", "\uE708", "Таймер сна", () => OpenPanel(_tab == "player" ? "" : "player")),
            ("eq", "\uE9E9", "Эквалайзер и громкость программ", () => OpenPanel(_tab == "audio" ? "" : "audio")),
            ("songs", "\uE81C", "Недавние и любимые песни", () => OpenPanel(_tab == "songs" ? "" : "songs")),
            ("source", "\uE8D6", "Другой источник музыки", () => { M.CycleSource(); UI.After(400, () => Flash(M.SourceName)); }),
            ("copy", "\uE8C8", "Скопировать название песни", () => { ClipboardService.I.CopyBack(M.TrackLine); Flash("Название скопировано"); }),
        };

        void FillKeys()
        {
            _extras.Children.Clear();
            _keys.Clear();
            var all = AllKeys().ToDictionary(k => k.Key);
            foreach (string key in (S.VizDock ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct())
                if (all.TryGetValue(key, out var k)) _extras.Children.Add(_keys[key] = B(k.Glyph, k.Click, k.Name));
            FitKeys(ActualWidth);
            foreach (var (key, b) in _keys) Refresh(key, b);
        }

        /// <summary>Не помещаются — прячутся последние.</summary>
        void FitKeys(double w)
        {
            double room = Math.Min(S.VizDockWidth, w / _dockScale - _dock.Margin.Left - _dock.Margin.Right) - 34 - 200;
            for (int i = 0; i < _extras.Children.Count; i++) _extras.Children[i].Show((i + 1) * 34 <= room);
        }

        void Refresh(string key, Button b)
        {
            Light(b, key switch
            {
                "auto" => S.VizAuto, "lyrics" => S.VizLyrics, "clock" => S.VizClock, "cover" => S.VizCover, "mirror" => S.VizMirror, "ab" => M.LoopB != null,
                "sleep" => TimerService.I.SleepAt != null || TimerService.I.SleepAfterTrack, "eq" => S.EqOn, "layout" => S.VizLayout != "scene", _ => false,
            });
            if (key == "star") b.Content = StyleGallery.Stars().Contains(_viz.VisualStyle) ? "\uE735" : "\uE734";
            if (key == "ab") b.IsEnabled = M.CanSeek;
            if (key == "speed") b.IsEnabled = M.CanRate;
        }

        void LoopAb()
        {
            string s = M.CycleLoop();
            Flash(s == "A" ? "Начало отрезка отмечено. Нажми ещё раз в конце" : s == null ? "Повтор отрезка выключен" : "Отрезок повторяется");
            SyncStyle();
            SyncTime();
            if (_tab == "player") FillPanel();
        }

        // ------------------------------------------------------------------
        //  Вкладки
        // ------------------------------------------------------------------

        UIElement ViewTab()
        {
            var modes = new WrapPanel();
            foreach (var (key, name, glyph) in Layouts)
            {
                string k = key;
                modes.Children.Add(UI.Pill(UI.IconLabel(glyph, name), () => { S.VizLayout = k; FillPanel(); }).Small().Chosen(S.VizLayout == k).M(0, 0, 6, 6));
            }
            var keys = new WrapPanel();
            var chosen = (S.VizDock ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var (key, glyph, name, _) in AllKeys())
            {
                string k = key;
                var b = B(glyph, () =>
                {
                    if (!chosen.Remove(k)) chosen.Add(k);
                    S.VizDock = string.Join(",", chosen);
                    double at = _body.VerticalOffset;
                    FillPanel();
                    _body.ScrollToVerticalOffset(at);
                }, name, 14, 36);
                Light(b, chosen.Contains(k));
                keys.Children.Add(b.M(0, 0, 4, 4));
            }
            return UI.Col(
                Sect("Раскладка", Pad(modes),
                    Num("Приглушить рисунок", nameof(Settings.VizDim), 0, 95, 5, null, "Под обложкой и текстом"),
                    Num("Размытая обложка фоном", nameof(Settings.VizCoverBack), 0, 100, 5, v => v == 0 ? "нет" : v + "%")),
                Sect("Обложка",
                    Pad((FrameworkElement)SettingsWindow.Seg(nameof(Settings.VizCoverShape), ("round", "Мягкая"), ("square", "Квадрат"), ("circle", "Круг"), ("vinyl", "Пластинка"))),
                    Num("Размер обложки", nameof(Settings.VizCoverSize), 50, 150, 5)),
                Sect("Часы",
                    Flag("Показывать", nameof(Settings.VizClock)),
                    Pad((FrameworkElement)SettingsWindow.Seg(nameof(Settings.VizClockPos), ("tr", "Справа"), ("tl", "Слева"), ("center", "В центре"))),
                    Num("Размер часов", nameof(Settings.VizClockSize), 60, 300, 10),
                    Flag("Секунды", nameof(Settings.VizClockSec))),
                Sect("Кнопки внизу", Pad(UI.Col(keys, UI.Text("Подсвеченные стоят в плеере. Порядок — в каком включаешь", 11.5, false, UI.Dim).Wrap().M(0, 4, 0, 0))),
                    Flag("Ряд с рисунками", nameof(Settings.VizDockLooks))),
                Sect("Панель плеера",
                    Flag("Перемотка волной", nameof(Settings.VizDockWave), "Рисуется, пока песня играет первый раз"),
                    Flag("Цвет обложки", nameof(Settings.VizDockTint)),
                    Num("Плотность фона", nameof(Settings.VizDockAlpha), 0, 100, 5),
                    Num("Размер", nameof(Settings.VizDockScale), 70, 140, 5),
                    Num("Ширина", nameof(Settings.VizDockWidth), 480, 1800, 20, v => v.ToString()),
                    SettingsWindow.Row("Место", null, SettingsWindow.Seg(nameof(Settings.VizDockPos), ("bottom", "Внизу"), ("top", "Вверху"))),
                    Num("Прятать кнопки через", nameof(Settings.VizHideSec), 1, 30, 1, v => v + " с")),
                Sect("На рисунке",
                    Flag("Название трека", nameof(Settings.VizTrack)),
                    Flag("Обложка в центре", nameof(Settings.VizCover)),
                    Flag("Поверх всех окон", nameof(Settings.VizTop))));
        }

        UIElement LooksTab()
        {
            var ready = new WrapPanel();
            foreach (var (name, set) in VizLooks.Ready)
                ready.Children.Add(UI.Pill(name, () => { VizLooks.Use(set); Flash(name); }).Small().M(0, 0, 6, 6));
            var mine = new StackPanel();
            foreach (string name in VizLooks.Names)
            {
                string n = name;
                var row = UI.HoverRow(UI.Text(n, 13, true).Own(), null,
                    UI.IconBtn("\uE74E", () => { VizLooks.Save(n); Flash("Вид обновлён"); }, 12, 28, "Записать сюда то, что сейчас в окне"),
                    UI.IconBtn("\uE74D", () => { VizLooks.Delete(n); FillPanel(); }, 12, 28, "Удалить вид"));
                row.Cursor = System.Windows.Input.Cursors.Hand;
                row.MouseLeftButtonUp += (_, e) => { VizLooks.Use(n); Flash(n); e.Handled = true; };
                mine.Children.Add(row);
            }
            if (mine.Children.Count == 0) mine.Children.Add(UI.Text("Настрой окно как нравится и сохрани под своим именем", 12, false, UI.Dim).Wrap().M(14, 8, 14, 4));
            var box = UI.Box("Название вида");
            void Keep()
            {
                string n = box.Text.Trim();
                if (n.Length == 0) { box.Focus(); return; }
                VizLooks.Save(n.Length > 40 ? n[..40] : n);
                FillPanel();
                Flash("Вид сохранён");
            }
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Keep(); e.Handled = true; } };
            return UI.Col(
                Sect("Готовые", Pad(ready)),
                Sect("Мои", mine, Pad(UI.Grid("*,a").Add(box, UI.Pill("Сохранить", Keep, true).M(8, 0, 0, 0).At(0, 1)))),
                Sect("Поделиться",
                    SettingsWindow.Row("Скопировать вид", "Текстом: можно отправить другу", UI.Pill("Копировать", () => { ClipboardService.I.CopyBack(VizLooks.Export()); Flash("Вид скопирован"); }).Small()),
                    SettingsWindow.Row("Вставить вид", "Из буфера обмена", UI.Pill("Вставить", () =>
                    {
                        string text = null;
                        try { text = Clipboard.GetText(); } catch { }   // буфер бывает занят другой программой
                        Flash(VizLooks.Import(text) > 0 ? "Вид вставлен" : "В буфере нет вида окна");
                    }).Small())));
        }

        UIElement AudioTab()
        {
            var outs = new StackPanel();
            foreach (var d in AudioService.I.Outputs())
            {
                var dev = d;
                outs.Children.Add(UI.Pill(UI.Text(d.Name, 12).Own(), () => { AudioService.I.SetDefaultOutput(dev.Id); UI.After(350, () => { if (_tab == "audio") FillPanel(); }); })
                    .Small().Chosen(d.IsDefault).M(0, 0, 0, 6).HA(HorizontalAlignment.Left));
            }
            var eq = new WrapPanel();
            if (Equalizer.Installed)
            {
                eq.Children.Add(UI.Pill("Выключен", () => { Equalizer.SetOn(false); FillPanel(); }).Small().Chosen(!S.EqOn).M(0, 0, 6, 6));
                foreach (var p in Equalizer.Presets)
                {
                    string k = p.Key;
                    eq.Children.Add(UI.Pill(p.Name, () => { Equalizer.SetPreset(k); Equalizer.SetOn(true); FillPanel(); }).Small().Chosen(S.EqOn && S.EqPreset == k).M(0, 0, 6, 6));
                }
            }
            else eq.Children.Add(UI.Text("Движок эквалайзера ещё не установлен. Он ставится в настройках, раздел «Эквалайзер»", 12, false, UI.Dim).Wrap());
            var apps = new StackPanel();
            foreach (var g in AudioService.I.Apps().GroupBy(a => a.Name))
            {
                string name = g.Key;
                var bar = UI.Slider();
                (bar.Value, bar.Foreground) = (g.Max(a => a.Volume), Brushes.White);
                var pct = UI.Text((int)Math.Round(bar.Value * 100) + "%", 12, true).Own();
                bar.ValueChanged += (_, __) => { if (!bar.IsLoaded) return; AudioService.I.SetAppVolume(name, (float)bar.Value); pct.Text = (int)Math.Round(bar.Value * 100) + "%"; };
                apps.Children.Add(UI.Col(UI.Grid("*,a").Add(UI.Text(name, 12.5).Own(), pct.At(0, 1)), bar.M(0, 5, 0, 0)).M(14, 7, 14, 7));
            }
            if (apps.Children.Count == 0) apps.Children.Add(UI.Text("Сейчас ни одна программа не играет", 12, false, UI.Dim).M(14, 8, 14, 8));
            return UI.Col(Sect("Куда играет", Pad(outs)), Sect("Эквалайзер", Pad(eq)), Sect("Громкость программ", apps));
        }

        UIElement SongsTab()
        {
            UIElement List(IEnumerable<PlayedItem> songs, string none)
            {
                var box = new StackPanel();
                foreach (var p in songs)
                {
                    var it = p;
                    var text = UI.Col(UI.Text(p.Title, 13, true).Own(), UI.Text(p.Artist, 11.5, false, UI.Dim).Own());
                    box.Children.Add(UI.HoverRow(text, null,
                        UI.IconBtn("\uE721", () => FindSong(it), 12, 28, "Найти и включить"),
                        UI.IconBtn("\uE8C8", () => { ClipboardService.I.CopyBack(it.Line); Flash("Название скопировано"); }, 12, 28, "Скопировать")));
                }
                if (box.Children.Count == 0) box.Children.Add(UI.Text(none, 12, false, UI.Dim).M(14, 8, 14, 8));
                return box;
            }
            UIElement Saved()
            {
                var box = new StackPanel();
                foreach (var p in Store.Data.Favorites.Take(60)) box.Children.Add(Pages.MediaPage.SavedRow(p, 40, FillPanel, t => Flash(t), b => UI.IconBtn(b.Glyph, b.Click, 12, 28, b.Tip)));
                if (box.Children.Count == 0) box.Children.Add(UI.Text("Сердечко в плеере сохраняет песню или видео вместе со ссылкой", 12, false, UI.Dim).Wrap().M(14, 8, 14, 8));
                return box;
            }
            UIElement Parts()
            {
                var box = new StackPanel();
                for (int i = 0; i < M.Tracks.Count && i < 200; i++)
                {
                    var t = M.Tracks[i];
                    bool now = i == M.TrackIndex;
                    var time = UI.Text(Time(TimeSpan.FromSeconds(t.Start)), 11.5, false, now ? Brushes.White : UI.Dim).Own();
                    time.MinWidth = 50;
                    var name = UI.Text(t.Line, 13, now).Own();
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    var row = UI.HoverRow(UI.Grid("a,*").Add(time, name.At(0, 1)), null);
                    row.Cursor = System.Windows.Input.Cursors.Hand;
                    row.MouseLeftButtonUp += (_, __) => { if (M.CanSeek) M.Seek(TimeSpan.FromSeconds(t.Start + 0.1)); FillPanel(); };
                    box.Children.Add(row);
                }
                return box;
            }
            var today = TrackBook.I.Total(1);
            string sum = I18n.T("Сегодня: ") + Math.Round(today.Seconds / 60.0) + I18n.T(" мин") + " · " + today.Tracks + I18n.T(" песен");
            return UI.Col(UI.Text(sum, 12.5, false, UI.Dim).M(6, 0, 0, 10),
                M.Tracks == null ? new StackPanel() : Sect(M.TracksAreSongs ? "Песни этой записи" : "Главы видео", Parts()),
                Sect("Сохранённое", Saved()),
                Sect("Недавние", List(Store.Data.Played.Take(40), "Здесь появятся песни, которые играли")));
        }

        /// <summary>Открыть поиск песни там, где её слушали: в Spotify — в нём самом, остальное — на YouTube.</summary>
        static void FindSong(PlayedItem p)
        {
            string q = Uri.EscapeDataString(p.Line);
            if ((p.App ?? "").Contains("Spotify", StringComparison.OrdinalIgnoreCase)) SystemService.OpenWeb("https://open.spotify.com/search/" + q);
            else SystemService.OpenWeb("https://www.youtube.com/results?search_query=" + q);
        }
    }
}
