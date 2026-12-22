using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    // =====================================================================
    //  Намаз
    // =====================================================================
    public class PrayerPage : PageBase
    {
        readonly UniformGrid _cards = new() { Columns = 6, Rows = 1 };
        readonly TextBlock _place = UI.Text("", 12);
        readonly TextBlock _next = UI.Text("", 12.5, true);
        readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(20) };

        public PrayerPage()
        {
            _place.Foreground = UI.Dim;
            var head = UI.Grid("*,a,a").Add(UI.Col(_next, _place),
                UI.IconBtn("", () => Load(true), 12, 26, "Обновить").At(0, 1),
                UI.IconBtn("", () => App.ShowSettings("prayer"), 12, 26, "Город и метод").At(0, 2));
            Content = UI.Grid(null, "a,*").M(8, 0, 8, 4).Add(head, _cards.At(1, 0).M(0, 10, 0, 0));
            _t.Tick += (_, __) => Render();
        }

        public override void OnShown() { Load(false); _t.Start(); }
        public override void OnHidden() => _t.Stop();

        async void Load(bool force)
        {
            _place.Text = $"{S.PrayerCity}, {S.PrayerCountry} · {PrayerService.MethodName(S.PrayerMethod)}";
            if (PrayerService.Cached == null || force) _next.Text = "Загрузка…";
            try { await PrayerService.Get(force); }
            catch { _next.Text = "Не удалось загрузить — проверь город в настройках"; return; }
            Render();
        }

        /// <summary>Небо в минуту намаза: предрассветное, рассвет, полдень, вечер, закат, ночь.</summary>
        static Brush SkyAt(int i, List<(string Name, TimeSpan At)> list)
        {
            var (height, part) = i switch { 0 => (-0.12, 0.9), 1 => (0.06, 0.12), 2 => (1.0, 0.5), 3 => (0.45, 0.76), 4 => (0.02, 0.86), _ => (-0.8, 0.5) };
            var img = Scenery.Get(FormattableString.Invariant($"sky|1,20,2,270,{height},{part}"), 90, 110);
            if (img == null) return UI.Res("CardBrush");
            var b = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            b.Freeze();
            return b;
        }

        void Render()
        {
            var list = PrayerService.Cached;
            if (list == null) return;
            var now = DateTime.Now.TimeOfDay;
            var nextIdx = list.FindIndex(p => p.At > now && p.Name != "Восход");
            _cards.Children.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var (name, at) = list[i];
                bool next = i == nextIdx, past = at <= now;
                var inside = UI.Col(UI.Text(name, 12, false, UI.Hex("#E4FFFFFF")).HA(HorizontalAlignment.Center), UI.Text(at.ToString(@"hh\:mm"), 17, true, Brushes.White).HA(HorizontalAlignment.Center));
                var card = new Border
                {
                    CornerRadius = new CornerRadius(14), Margin = new Thickness(3, next ? 0 : 5, 3, next ? 0 : 5), Padding = new Thickness(4, 10, 4, 10),
                    Background = SkyAt(i, list), Opacity = next ? 1 : past ? 0.42 : 0.72, Child = inside.VA(VerticalAlignment.Bottom),
                    BorderBrush = next ? Brushes.White : UI.Res("RimBrush"), BorderThickness = new Thickness(next ? 1.5 : 1),
                };
                _cards.Children.Add(card);
            }
            if (nextIdx >= 0)
            {
                var left = list[nextIdx].At - now;
                _next.Text = $"{list[nextIdx].Name} через {(left.Hours > 0 ? left.Hours + " ч " : "")}{left.Minutes} мин";
            }
            else _next.Text = "Все намазы на сегодня прошли";
        }
    }

    // =====================================================================
    //  Полка — временное место для файлов
    // =====================================================================
    public class ShelfPage : PageBase
    {
        readonly WrapPanel _tiles = new() { Orientation = Orientation.Vertical };
        readonly ScrollViewer _scroll;
        readonly Border _empty;
        readonly TextBlock _count = UI.Text("", 11.5);

        public static void Add(IEnumerable<string> paths)
        {
            foreach (var p in paths)
                if (!Store.Data.Shelf.Contains(p, StringComparer.OrdinalIgnoreCase)) Store.Data.Shelf.Add(p);
            Store.SaveData();
        }

        public ShelfPage()
        {
            _count.Foreground = UI.Dim;
            _scroll = new ScrollViewer
            {
                Content = _tiles,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            _scroll.PreviewMouseWheel += (_, e) =>
            {
                _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta / 2.0);
                e.Handled = _scroll.ScrollableWidth > 0;
            };
            _empty = new Border
            {
                CornerRadius = new CornerRadius(14),
                BorderBrush = UI.Hex("#40FFFFFF"),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(10, 4, 10, 6),
                Child = UI.Col(
                    UI.Icon("", 24, UI.Dim),
                    UI.Text("Перетащи сюда файлы", 14, true).HA(HorizontalAlignment.Center).M(0, 8, 0, 2),
                    UI.Text("Они подождут на полке — потом вытащи их в любое окно", 12, false, UI.Dim).HA(HorizontalAlignment.Center)),
            };
            var dash = new Rectangle { StrokeDashArray = new DoubleCollection { 4, 3 }, Stroke = UI.Hex("#50FFFFFF"), StrokeThickness = 1.5, RadiusX = 14, RadiusY = 14 };
            _empty.BorderThickness = new Thickness(0);
            var emptyGrid = new Grid().Add(dash.M(10, 4, 10, 6), _empty);

            var allBtn = UI.Pill(UI.IconLabel("", "Перетащить все"), null, false, "Потяни эту кнопку в окно — уйдут все файлы");
            allBtn.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && Store.Data.Shelf.Count > 0) DragOut(allBtn, Store.Data.Shelf.ToArray());
            };
            var foot = UI.Grid("*,a,a").Add(_count, allBtn.At(0, 1),
                UI.Pill(UI.IconLabel("", "Очистить"), () => { Store.Data.Shelf.Clear(); Store.SaveData(); }).At(0, 2).M(6, 0, 0, 0));
            foreach (Button b in foot.Children.OfType<Button>()) { b.Padding = new Thickness(10, 4, 10, 4); b.FontSize = 11; }

            var main = UI.Grid(null, "*,a").M(6, 0, 6, 2).Add(_scroll, foot.At(1, 0).M(4, 4, 4, 0));
            Content = new Grid().Add(emptyGrid, main);
            _emptyGrid = emptyGrid;
            _main = main;
            Store.Data.Shelf.CollectionChanged += (_, __) => { if (Visible) Render(); };
        }

        readonly Grid _emptyGrid, _main;

        public override void OnShown()
        {
            // файлы могли удалить/переместить
            foreach (var gone in Store.Data.Shelf.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList())
                Store.Data.Shelf.Remove(gone);
            Render();
        }

        public override void OnHidden() => _tiles.Children.Clear();

        void Render()
        {
            var items = Store.Data.Shelf.ToList();
            _emptyGrid.Show(items.Count == 0);
            _main.Show(items.Count > 0);
            _count.Text = items.Count + " " + Plural(items.Count, "файл", "файла", "файлов");
            _tiles.Children.Clear();
            foreach (var path in items)
            {
                var p = path;
                var icon = new Image { Source = FileIcons.Get(p), Width = 36, Height = 36 };
                var name = new TextBlock
                {
                    Text = Paths.ShortName(p), FontSize = 11, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center, MaxHeight = 30, Width = 76, Margin = new Thickness(0, 4, 0, 0),
                };
                var x = UI.IconBtn("", () => { Store.Data.Shelf.Remove(p); Store.SaveData(); }, 8, 18, "Убрать с полки");
                x.HorizontalAlignment = HorizontalAlignment.Right;
                x.VerticalAlignment = VerticalAlignment.Top;
                x.Background = UI.Hex("#60000000");
                x.Visibility = Visibility.Hidden;
                var tile = new Border
                {
                    Width = 86, Height = 86, CornerRadius = new CornerRadius(12), Margin = new Thickness(3), Background = Brushes.Transparent,
                    Cursor = Cursors.Hand, ToolTip = p,
                    Child = new Grid().Add(UI.Col(icon, name).VA(VerticalAlignment.Center), x),
                };
                tile.MouseEnter += (_, __) => { tile.Background = UI.Res("CardBrush"); x.Visibility = Visibility.Visible; };
                tile.MouseLeave += (_, __) => { tile.Background = Brushes.Transparent; x.Visibility = Visibility.Hidden; };
                Point down = default;
                tile.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    down = e.GetPosition(tile);
                    if (e.ClickCount == 2) { SystemService.Run(p); e.Handled = true; }
                };
                tile.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed) return;
                    var d = e.GetPosition(tile) - down;
                    if (Math.Abs(d.X) > 6 || Math.Abs(d.Y) > 6) DragOut(tile, new[] { p });
                };
                _tiles.Children.Add(tile);
            }
        }

        static void DragOut(DependencyObject src, string[] files)
        {
            var island = App.Island;
            island.Hold = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, files);
                DragDrop.DoDragDrop(src, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            catch (Exception e) { Log.Error(e); }
            finally { island.Hold = false; island.Nudge(); }
        }

        static string Plural(int n, string one, string few, string many)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return one;
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
            return many;
        }
    }

    // =====================================================================
    //  Пульт — громкость, яркость, быстрые действия, нагрузка
    // =====================================================================
    public class QuickPage : PageBase
    {
        readonly Slider _vol = UI.Slider();
        readonly Slider _bri = UI.Slider(100);
        readonly TextBlock _volText = UI.Text("", 11.5);
        readonly TextBlock _briText = UI.Text("", 11.5);
        readonly Button _volIcon;
        readonly Grid _briRow;
        readonly TextBlock _stats = UI.Text("", 11.5);
        readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer _briApply = new() { Interval = TimeSpan.FromMilliseconds(90) };
        Border _awakeTile, _micTile;
        readonly LiquidGauge _cpu = new(48), _ram = new(48), _battery = new(48, less: true);
        FrameworkElement _batteryBox;
        bool _setting;

        public QuickPage()
        {
            _volText.Foreground = _briText.Foreground = _stats.Foreground = UI.Dim;
            _volText.Width = _briText.Width = 36;
            _volText.TextAlignment = _briText.TextAlignment = TextAlignment.Right;
            _volIcon = UI.IconBtn("", () => AudioService.I.ToggleMute(), 14, 28, "Без звука");
            var volRow = UI.Grid("a,*,a").Add(_volIcon, _vol.At(0, 1).M(6, 0, 6, 0), _volText.At(0, 2));
            _briRow = UI.Grid("a,*,a").Add(UI.IconBtn("", () => _bri.Value = _bri.Value < 29.5 ? 30 : _bri.Value < 59.5 ? 60 : _bri.Value < 99.5 ? 100 : 30, 14, 28, "Яркость: 30, 60, 100% по кругу"), _bri.At(0, 1).M(6, 0, 6, 0), _briText.At(0, 2));
            FrameworkElement Named(LiquidGauge g, string name) => UI.Col(g.HA(HorizontalAlignment.Center), UI.Text(name, 10, false, UI.Dim).HA(HorizontalAlignment.Center).M(0, 2, 0, 0)).M(0, 0, 22, 0);
            _batteryBox = Named(_battery, "Заряд");
            var gauges = UI.Row(Named(_cpu, "Процессор"), Named(_ram, "Память"), _batteryBox);
            gauges.HorizontalAlignment = HorizontalAlignment.Center;
            var sliders = UI.Col(volRow, _briRow.M(0, 1, 0, 0), gauges.M(22, 7, 0, 0));
            sliders.Width = 250;

            _vol.ValueChanged += (_, __) => { if (!_setting) AudioService.I.SetVolume(_vol.Value); _volText.Text = Math.Round(_vol.Value * 100) + "%"; };
            _bri.ValueChanged += (_, __) =>
            {
                _briText.Text = Math.Round(_bri.Value) + "%";
                if (!_setting) { _briApply.Stop(); _briApply.Start(); }
            };
            _briApply.Tick += (_, __) => { _briApply.Stop(); SystemService.I.SetBrightness((int)Math.Round(_bri.Value)); };
            AudioService.I.Changed += (_, __, ___) => { if (Visible) Sync(); };

            var tiles = new UniformGrid { Columns = 4, Rows = 2, Margin = new Thickness(18, 0, 0, 0) };
            _awakeTile = Tile("", "Не спать", () => { SystemService.I.KeepAwake = !SystemService.I.KeepAwake; Sync(); });
            _micTile = Tile("", "Микрофон", () => { AudioService.I.ToggleMicMute(); Sync(); });
            tiles.Children.Add(_awakeTile);
            tiles.Children.Add(_micTile);
            tiles.Children.Add(Tile("", "Скриншот", () => { App.Island.Collapse(true); SystemService.Run("ms-screenclip:"); }));
            tiles.Children.Add(Tile("", "Тема", () => SystemService.I.ToggleTheme()));
            tiles.Children.Add(Tile("", "Диспетчер", () => SystemService.Run("taskmgr")));
            tiles.Children.Add(Tile("", "Блокировка", () => Native.LockWorkStation()));
            tiles.Children.Add(Tile("", "Пипетка", () => { App.Island.Collapse(true); ColorPicker.I.Start(); }));
            tiles.Children.Add(Tile("", "Скрыть", () => App.Island.HideIsland()));

            var top = UI.Grid("a,*").Add(sliders.VA(VerticalAlignment.Center), tiles.At(0, 1));
            Content = UI.Grid(null, "*,a").M(10, 0, 8, 2).Add(top, _stats.At(1, 0).HA(HorizontalAlignment.Center).M(0, 6, 0, 0));
            _t.Tick += (_, __) => Stats();
        }

        Border Tile(string glyph, string label, Action click)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(12), Margin = new Thickness(3), Background = UI.Res("CardBrush"), Cursor = Cursors.Hand,
                Child = UI.Col(UI.Icon(glyph, 15), UI.Fit(UI.Text(label, 10.5), HorizontalAlignment.Center).M(0, 4, 0, 0)).VA(VerticalAlignment.Center),
                Padding = new Thickness(4, 6, 4, 6),
            };
            b.MouseEnter += (_, __) => b.Opacity = 0.85;
            b.MouseLeave += (_, __) => b.Opacity = 1;
            b.MouseLeftButtonUp += (_, e) => { click(); e.Handled = true; };
            return b;
        }

        public override void OnShown()
        {
            Sync();
            var bri = SystemService.I.GetBrightness();
            _briRow.Show(bri != null);
            if (bri != null) { _setting = true; _bri.Value = bri.Value; _setting = false; _briText.Text = bri + "%"; }
            SystemService.I.CpuPercent();
            Stats();
            _t.Start();
        }

        public override void OnHidden() => _t.Stop();

        void Sync()
        {
            var a = AudioService.I;
            _setting = true;
            _vol.Value = a.Muted ? 0 : a.Volume;
            _setting = false;
            _volText.Text = a.Muted ? "выкл" : Math.Round(a.Volume * 100) + "%";
            _volIcon.Content = a.Muted || a.Volume < 0.01 ? "" : "";
            _awakeTile.Background = SystemService.I.KeepAwake ? UI.Res("AccentBrush") : UI.Res("CardBrush");
            _awakeTile.OnAccent(SystemService.I.KeepAwake);
            bool micOff = a.MicMuted;
            _micTile.Background = micOff ? UI.Hex("#FF453A") : UI.Res("CardBrush");
            ((TextBlock)((Viewbox)((StackPanel)_micTile.Child).Children[1]).Child).Text = micOff ? "Микр. выкл" : "Микрофон";
        }

        void Stats()
        {
            var s = SystemService.I;
            long mb;
            using (var p = Process.GetCurrentProcess()) mb = p.WorkingSet64 / (1024 * 1024);
            NetSpeed.Sample();
            int cpu = s.CpuPercent(), ram = s.RamPercent();
            _cpu.Set(cpu / 100.0, cpu + "%");
            _ram.Set(ram / 100.0, ram + "%");
            _batteryBox.Show(s.HasBattery);
            if (s.HasBattery) _battery.Set(s.BatteryPercent / 100.0, s.BatteryPercent + "%");
            string left = !s.HasBattery ? "" : s.Charging ? "⚡ " + I18n.T("Заряжается") + "  ·  " : s.BatteryLeft is TimeSpan t ? $"{I18n.T("Хватит на")} {(int)t.TotalHours} {I18n.T("ч")} {t.Minutes} {I18n.T("мин")}  ·  " : "";
            _stats.Tag = "no-translate";
            _stats.Text = $"{left}↓ {NetSpeed.Fmt(NetSpeed.Down)}  ↑ {NetSpeed.Fmt(NetSpeed.Up)}  ·  N-Island {mb} {I18n.T("МБ")}";
        }
    }
}
