using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Погода отдельным окном: живое небо, часы, неделя, подробности и города.</summary>
    public sealed class WeatherWindow : ServiceWindow
    {
        readonly SkyView _sky = new(18);
        readonly TextBlock _temp = UI.Text("—°", 76), _desc = UI.Text("Загрузка…", 19, true), _meta = UI.Text("", 13), _say = UI.Text("", 13.5);
        readonly HourlyChart _hours = new() { Height = 150 };
        readonly WrapPanel _facts = new();
        readonly StackPanel _days = new(), _cities = new();
        readonly TextBox _add = UI.Box("Добавить город");
        bool _busy;

        public static void Open() => ServiceWindow.Show("weather", () => new WeatherWindow());

        WeatherWindow() : base("weather", "Погода", "\uE9CA", 980, 760, 560, 480)
        {
            _temp.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"); _temp.FontWeight = FontWeights.Light; _temp.Own();
            _meta.Own(); _say.Own().Wrap(); _say.MaxWidth = 640; _say.HorizontalAlignment = HorizontalAlignment.Left;
            Tools.Children.Add(UI.IconBtn("\uE774", Map, 13, 30, "Карта осадков и ветра — открыть в браузере"));
            Tools.Children.Add(UI.IconBtn("\uE72C", () => _ = Load(true), 13, 30, "Обновить"));
            Tools.Children.Add(UI.IconBtn("\uE713", () => App.ShowSettings("weather"), 13, 30, "Единицы и уведомления"));

            // под текстом тёмная тень: солнце и облака бывают светлее букв
            Border Shade(Color a, Color b, double angle) => new() { CornerRadius = new CornerRadius(18), IsHitTestVisible = false, Background = new LinearGradientBrush(a, b, angle) };
            var hero = new Grid { Height = 250 };
            hero.Children.Add(_sky);
            hero.Children.Add(Shade(Color.FromArgb(0x8C, 0, 6, 18), Color.FromArgb(0, 0, 6, 18), 0));
            hero.Children.Add(Shade(Color.FromArgb(0, 0, 6, 18), Color.FromArgb(0x78, 0, 6, 18), 90));
            hero.Children.Add(UI.Col(_temp, _desc.M(3, -4, 0, 0), _meta.M(3, 4, 0, 0), _say.M(3, 12, 0, 0)).VA(VerticalAlignment.Bottom).M(24, 0, 24, 20));

            _facts.HorizontalAlignment = HorizontalAlignment.Left;
            var left = UI.Col(Block("По часам", _hours), Block("Подробно", _facts));
            var right = UI.Col(Block("Неделя", _days), Block("Города", UI.Col(_cities, _add.M(0, 8, 0, 0))));
            var cols = new Grid();
            var col = UI.Col(hero, cols.M(0, 12, 0, 0)).M(16, 0, 16, 16);
            void Lay()
            {
                bool wide = ActualWidth > 820;
                cols.Children.Clear(); cols.ColumnDefinitions.Clear(); cols.RowDefinitions.Clear();
                if (wide) { cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) }); cols.ColumnDefinitions.Add(new ColumnDefinition()); right.VerticalAlignment = left.VerticalAlignment = VerticalAlignment.Top; right.Margin = new Thickness(12, 0, 0, 0); cols.Children.Add(left); cols.Children.Add(right.At(0, 1)); }
                else { cols.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); cols.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); right.Margin = new Thickness(0); cols.Children.Add(left); cols.Children.Add(right.At(1, 0)); }
            }
            SizeChanged += (_, e) => { if (e.WidthChanged && (e.PreviousSize.Width > 820) != (e.NewSize.Width > 820) || cols.Children.Count == 0) Lay(); };
            Body.Children.Add(new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            _add.KeyDown += async (_, e) =>
            {
                var c = _add.Text.Trim();
                if (e.Key != Key.Enter || c == "") return;
                _add.IsEnabled = false;
                var info = await WeatherService.Brief(c);
                _add.IsEnabled = true;
                if (info == null) { App.Island?.Toast("\uE9CA", "Город не найден", c); return; }
                _add.Text = "";
                S.WeatherCities = string.Join(", ", List().Append(c.Replace(",", " ")).Distinct(StringComparer.OrdinalIgnoreCase));
                Cities();
            };
            Action upd = () => Dispatcher.BeginInvoke(new Action(Draw));
            WeatherService.Updated += upd;
            Closed += (_, __) => WeatherService.Updated -= upd;
            Loaded += (_, __) => { Draw(); _ = Load(false); Cities(); };
        }

        static Border Block(string title, UIElement body) => Panel_(UI.Col(UI.Text(title, 12.5, true, Soft).M(0, 0, 0, 10), body)).M(0, 0, 0, 12);

        static List<string> List() => (S.WeatherCities ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        static void Map()
        {
            if (WeatherService.Cached is { } w) SystemService.OpenWeb(string.Format(CultureInfo.InvariantCulture, "https://www.windy.com/?rain,{0:0.00},{1:0.00},8", w.Lat, w.Lon));
        }

        async Task Load(bool force)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                if (await WeatherService.Get(force) == null && WeatherService.Cached == null) { _desc.Text = "Не удалось загрузить погоду"; _meta.Text = WeatherService.LastError ?? WeatherService.City; }
                Draw();
            }
            finally { _busy = false; }
        }

        Border Fact(string glyph, string name, string value, string note = null)
        {
            var col = UI.Col(UI.Row(UI.Icon(glyph, 12, Soft).VA(VerticalAlignment.Center), UI.Text(name, 12, false, Soft).M(7, 0, 0, 0)), UI.Text(value, 17, true).Own().M(0, 5, 0, 0));
            if (note != null) col.Children.Add(UI.Text(note, 11.5, false, Soft).Own().Wrap().M(0, 2, 0, 0));
            return new Border { Width = 156, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 14), Child = col };
        }

        void Draw()
        {
            if (WeatherService.Cached is not { } w) return;
            _sky.Set(Sky.Of(w, 0.62, 0.9));
            _temp.Text = Wx.T(w.Temp);
            _desc.Text = WeatherService.Describe(w.Code).Text;
            _meta.Text = $"{w.City} · {I18n.T("ощущается")} {Wx.T(w.Feels)}" + (w.Days.Count > 0 ? $" · ↑{Wx.T(w.Days[0].Max)} ↓{Wx.T(w.Days[0].Min)}" : "") + $" · {w.Now:HH:mm}";
            var lines = new List<string>();
            if (WeatherService.BestWalk(w) is { } walk) lines.Add(walk);
            lines.AddRange(WeatherService.Advice(w).Select(x => WeatherService.NoEmoji(x)));
            _say.Text = string.Join(". ", lines.Where(x => x != "").Take(3).Select(x => I18n.T(x).TrimEnd('.')));
            _hours.Set(w);

            _facts.Children.Clear();
            void F(string g, string n, string v, string note = null) => _facts.Children.Add(Fact(g, n, v, note));
            F("\uEBE7", "Ветер", Wx.Wind(w.Wind), $"{Wx.Dir(w.WindDir)}, {I18n.T("порывы")} {Wx.WindNum(w.Gusts)}");
            F("\uE945", "Влажность", $"{Math.Round(w.Humidity)}%", $"{I18n.T("точка росы")} {Wx.T(w.DewPoint)}");
            if (w.DayRain.Count > 0) F("\uE753", "Осадки сегодня", w.DayRain[0] + "%", w.DayPrecip.Count > 0 && w.DayPrecip[0] > 0 ? $"{w.DayPrecip[0]:0.#} {I18n.T("мм")}" : null);
            F("\uE9D9", "Давление", Wx.Pressure(w.Pressure));
            if (w.DayUv.Count > 0) F("\uE706", "УФ-индекс", $"{w.DayUv[0]:0}", I18n.T(w.DayUv[0] switch { < 3 => "слабый", < 6 => "нужен крем", < 8 => "высокий", _ => "опасный" }));
            if (w.Visibility >= 0) F("\uE7B3", "Видимость", $"{w.Visibility:0.#} {I18n.T("км")}", $"{I18n.T("облачность")} {Math.Round(w.Cloud)}%");
            if (w.Aqi is int aqi) F("\uE9CA", "Воздух", aqi.ToString(), I18n.T(WeatherService.AqiText(aqi).Text));
            if (w.Sunrise is { } up && w.Sunset is { } down) F("\uE706", "Солнце", $"{up:HH:mm} – {down:HH:mm}", $"{I18n.T("день")} {(int)(down - up).TotalHours} {I18n.T("ч")} {(down - up).Minutes} {I18n.T("мин")}");
            if (WeatherService.PollenText(w) is { } pollen) F("\uE8BE", "Пыльца", Fmt.Cap(I18n.T(pollen.Text)));
            if (WeatherService.VersusYesterday(w) is { Length: > 0 } was) F("\uE81C", "Вчера", Wx.T(w.YesterdayMax ?? w.Temp), I18n.T(was));

            _days.Children.Clear();
            if (w.Days.Count == 0) return;
            double low = w.Days.Min(d => d.Min), high = Math.Max(low + 1, w.Days.Max(d => d.Max));
            for (int i = 0; i < w.Days.Count; i++)
            {
                var d = w.Days[i];
                var name = i == 0 ? I18n.T("Сегодня") : Fmt.Cap(d.Day.ToString("ddd, d", Fmt.Ru));
                var bar = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                bar.Children.Add(new Border { Background = Line, CornerRadius = new CornerRadius(2.5) });
                var seg = UI.Grid(FormattableString.Invariant($"{Math.Max(0.001, d.Min - low):0.###}*,{Math.Max(0.4, d.Max - d.Min):0.###}*,{Math.Max(0.001, high - d.Max):0.###}*"));
                seg.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new LinearGradientBrush(Wx.TempColor(d.Min), Wx.TempColor(d.Max), 0) }.At(0, 1));
                bar.Children.Add(seg);
                int rain = i < w.DayRain.Count ? w.DayRain[i] : 0;
                _days.Children.Add(UI.Grid("78,26,40,38,*,34").Add(
                    UI.Text(name, 12.5, i == 0).Own().VA(VerticalAlignment.Center), new WxGlyph(20, d.Code).VA(VerticalAlignment.Center).At(0, 1),
                    UI.Text(rain >= 15 ? rain + "%" : "", 11, false, UI.Hex("#8FB4D9")).Own().VA(VerticalAlignment.Center).M(6, 0, 0, 0).At(0, 2),
                    UI.Text(Wx.T(d.Min), 12.5, false, Soft).Own().VA(VerticalAlignment.Center).HA(HorizontalAlignment.Right).At(0, 3), bar.At(0, 4),
                    UI.Text(Wx.T(d.Max), 12.5, true).Own().VA(VerticalAlignment.Center).HA(HorizontalAlignment.Right).At(0, 5)).M(0, 5, 0, 5));
            }
        }

        int _run;
        async void Cities()
        {
            int run = ++_run;
            var list = List();
            var got = await Task.WhenAll(list.Select(async c => (City: c, Info: await WeatherService.Brief(c))));
            if (run != _run) return;
            _cities.Children.Clear();
            foreach (var (city, info) in got)
            {
                var name = UI.Text(info?.Name ?? city, 13).Own().VA(VerticalAlignment.Center);
                var pinned = UI.IconBtn("\uE711", () => { S.WeatherCities = string.Join(", ", List().Where(x => x != city)); Cities(); }, 10, 26, "Убрать");
                var row = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Padding = new Thickness(4, 3, 0, 3), ToolTip = "Сделать основным городом", Child = UI.Grid("28,*,a,a").Add(info is { } i ? new WxGlyph(20, i.Code).HA(HorizontalAlignment.Left) : new Border(), name.At(0, 1), UI.Text(info is { } j ? Wx.T(j.Temp) : "—", 14, true).Own().VA(VerticalAlignment.Center).M(0, 0, 6, 0).At(0, 2), pinned.At(0, 3)) };
                row.MouseEnter += (_, __) => row.Background = Line; row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += async (_, e) =>
                {
                    if (pinned.IsMouseOver) return;
                    var old = WeatherService.City;
                    S.WeatherCities = string.Join(", ", List().Select(x => x == city ? old : x));
                    S.WeatherCity = city;
                    await Load(true);
                    Cities();
                };
                _cities.Children.Add(row);
            }
            if (list.Count == 0) _cities.Children.Add(UI.Text("Добавь города друзей или поездок — погода будет рядом.", 12, false, Soft).Wrap());
        }
    }
}
