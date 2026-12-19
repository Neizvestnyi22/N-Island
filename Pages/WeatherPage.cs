using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    /// <summary>
    /// Погода как приборная панель: слева — сейчас и шесть показателей сеткой, справа — сутки (кривая, осадки, ночь, ветер) или дни
    /// с полосой «минимум–максимум» на общей шкале. Снизу — другие города и мировые часы.
    /// </summary>
    public class WeatherPage : PageBase
    {
        readonly WxGlyph _icon = new(42);
        readonly TextBlock _temp = UI.Text("—°", 38);
        readonly TextBlock _desc = UI.Text("Загрузка…", 13, true);
        readonly TextBlock _meta = UI.Text("", 11, false, UI.Dim);
        readonly TextBlock _advice = UI.Text("", 11.5);
        readonly UniformGrid _facts = new() { Columns = 3 };
        readonly HourlyChart _chart = new() { Height = 122 };
        readonly DaysChart _days = new() { Height = 122 };
        readonly StackPanel _foot = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock _hoursTab, _daysTab, _radar;

        public override double ExtraHeight => 38;

        public WeatherPage()
        {
            _temp.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
            _temp.FontWeight = FontWeights.Light;
            _advice.TextWrapping = TextWrapping.Wrap;
            _advice.TextTrimming = TextTrimming.CharacterEllipsis;
            _advice.MaxHeight = 32;
            _advice.Opacity = 0.85;
            var left = UI.Col(
                UI.Row(_icon, _temp.M(8, -4, 0, 0), UI.Col(_desc, _meta.M(0, 1, 0, 0)).M(12, 0, 0, 0)),
                _facts.M(0, 8, 0, 0),
                _advice.M(0, 7, 0, 0));
            left.Width = 258;
            left.VerticalAlignment = VerticalAlignment.Top;

            _hoursTab = Tab("По часам", () => S.WeatherView = "hours");
            _daysTab = Tab("По дням", () => S.WeatherView = "days");
            _radar = Tab("Радар", () =>
            {
                if (WeatherService.Cached is not { } w) return;
                SystemService.OpenWeb(string.Format(CultureInfo.InvariantCulture, "https://www.windy.com/?rain,{0:0.00},{1:0.00},8", w.Lat, w.Lon));
            });
            _radar.ToolTip = "Карта осадков и ветра — открыть в браузере";
            _radar.Foreground = UI.Dim;
            var tabs = UI.Row(_hoursTab, _daysTab.M(16, 0, 0, 0), _radar.M(16, 0, 0, 0));
            tabs.HorizontalAlignment = HorizontalAlignment.Right;
            var right = UI.Grid(null, "a,*").Add(tabs, new Grid().Add(_chart, _days).At(1, 0).M(0, 8, 0, 0));

            var top = UI.Grid("a,*").Add(left.M(12, 0, 0, 0), right.At(0, 1).M(22, 0, 12, 0));
            Content = UI.Grid(null, "*,a").Add(top, new Border { BorderBrush = UI.Res("LineBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 5, 0, 0), Child = _foot }.At(1, 0).M(12, 2, 12, 0));
            WeatherService.Updated += () => { if (Visible) Render(); };
        }

        TextBlock Tab(string text, Action pick)
        {
            var t = UI.Text(text, 11.5, true);
            t.Cursor = System.Windows.Input.Cursors.Hand;
            t.Background = Brushes.Transparent;
            t.Padding = new Thickness(0, 1, 0, 3);
            t.MouseLeftButtonUp += (_, e) => { pick(); Render(); e.Handled = true; };
            return t;
        }

        public override async void OnShown()
        {
            Render();
            var w = await WeatherService.Get();
            if (w == null && WeatherService.Cached == null)
            {
                _desc.Text = "Не удалось загрузить погоду";
                _meta.Text = WeatherService.LastError ?? $"Город: {WeatherService.City}. Проверь интернет или название города в настройках.";
                _meta.TextWrapping = TextWrapping.Wrap;
            }
            if (Visible) Render();
        }

        static UIElement Fact(string label, string value, string tip, string color = null)
        {
            var v = UI.Text(value, 12.5, true, color != null ? UI.Hex(color) : null);
            v.Tag = "no-translate";
            return new Border { Margin = new Thickness(0, 0, 8, 6), Background = Brushes.Transparent, ToolTip = tip, Child = UI.Col(UI.Text(label, 10, false, UI.Dim), v) };
        }

        void Render()
        {
            bool hours = S.WeatherView != "days";
            foreach (var (t, on) in new[] { (_hoursTab, hours), (_daysTab, !hours) })
            {
                t.Opacity = on ? 1 : 0.55;
                t.TextDecorations = null;
            }
            _chart.Show(hours);
            _days.Show(!hours);

            var w = WeatherService.Cached;
            if (w != null)
            {
                _icon.Set(w.Code, w.IsDay);
                _temp.Text = Wx.T(w.Temp);
                _desc.Text = WeatherService.Describe(w.Code).Text;
                _meta.Text = $"{w.City} · {I18n.T("ощущается")} {Wx.T(w.Feels)}";
                _meta.Tag = "no-translate";
                _meta.ToolTip = WeatherService.VersusYesterday(w);

                _facts.Children.Clear();
                _facts.Children.Add(Fact("Ветер", $"{Wx.Dir(w.WindDir)} {Wx.WindNum(w.Wind)}{(w.Gusts > w.Wind + 2 ? "–" + Wx.WindNum(w.Gusts) : "")} {Wx.WindName}", "Направление, скорость и порывы"));
                _facts.Children.Add(Fact("Влажность", $"{Math.Round(w.Humidity)}%", $"Точка росы {Wx.T(w.DewPoint)}, облачность {Math.Round(w.Cloud)}%"));
                _facts.Children.Add(Fact("Давление", w.Pressure > 0 ? Wx.Pressure(w.Pressure) : "—", "Атмосферное давление у земли"));
                if (w.Aqi is int a)
                {
                    var (at, ac) = WeatherService.AqiText(a);
                    _facts.Children.Add(Fact("Воздух", I18n.T(at), $"Индекс качества воздуха {a}" + (w.Pm25 is double pm ? $", PM2.5 {pm:0.#} мкг/м³" : ""), a > 40 ? ac : null));
                }
                var moon = WeatherService.Moon(DateTime.Now);
                if (w.DayUv.Count > 0 && w.DayUv[0] >= 1 && w.IsDay) _facts.Children.Add(Fact("UV", $"{w.DayUv[0]:0}", "Ультрафиолет сегодня: от 3 нужна защита", w.DayUv[0] >= 6 ? "#FF9F0A" : null));
                else _facts.Children.Add(Fact("Луна", $"{moon.Lit}%", moon.Name));
                if (w.Sunrise is DateTime sr && w.Sunset is DateTime ss)
                    _facts.Children.Add(Fact("Солнце", $"{sr:HH:mm}–{ss:HH:mm}", $"День длится {(int)(ss - sr).TotalHours} ч {(ss - sr).Minutes} мин · золотой час с {ss.AddMinutes(-50):HH:mm}"));

                // сначала дождь по минутам и лучшее время выйти, потом — что надеть
                var lines = new List<string>();
                if (WeatherService.BestWalk(w) is { } walk) lines.Add(walk);
                lines.AddRange(WeatherService.Advice(w).Select(x => WeatherService.NoEmoji(x)));
                if (WeatherService.PollenText(w) is { } pl) lines.Add(Fmt.Cap(pl.Text));
                _advice.Tag = "no-translate";
                _advice.Text = string.Join(". ", lines.Where(x => x != "").Take(2).Select(x => I18n.T(x).TrimEnd('.')));

                _chart.Set(w);
                _days.Set(w);
            }
            else if (_desc.Text == "") _desc.Text = "Загрузка…";
            RenderFoot();
        }

        int _footRun;

        /// <summary>Нижняя строка: другие города (клик — сделать основным) и мировые часы.</summary>
        async void RenderFoot()
        {
            int run = ++_footRun;
            var list = (S.WeatherCities ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4).ToList();
            void Build((string City, (string Name, double Temp, int Code)? Info)[] res)
            {
                _foot.Children.Clear();
                foreach (var (city, info) in res)
                {
                    if (info == null) continue;
                    var c = city;
                    var b = UI.Row(new WxGlyph(16, info.Value.Code), UI.Text(info.Value.Name, 11, false, UI.Dim).M(5, 0, 0, 0), UI.Text(Wx.T(info.Value.Temp), 11.5, true).M(5, 0, 0, 0)).M(11, 0, 11, 0);
                    b.Background = Brushes.Transparent;
                    b.Cursor = System.Windows.Input.Cursors.Hand;
                    b.ToolTip = "Сделать основным городом";
                    b.MouseLeftButtonUp += async (_, e) =>
                    {
                        e.Handled = true;
                        var old = WeatherService.City;   // меняем местами: выбранный — основной, прежний — в список
                        S.WeatherCities = string.Join(", ", list.Select(x => x == c ? old : x));
                        S.WeatherCity = c;
                        await WeatherService.Get(true);
                        if (Visible) Render();
                    };
                    _foot.Children.Add(b);
                }
                foreach (var (name, time) in WeatherService.WorldClocks().Take(Math.Max(1, 5 - _foot.Children.Count)))
                {
                    int diff = (int)Math.Round((time - DateTime.Now).TotalHours);
                    _foot.Children.Add(UI.Row(UI.Text(name, 11, false, UI.Dim), UI.Text(time.ToString("HH:mm"), 11.5, true).M(6, 0, 0, 0),
                        UI.Text(diff == 0 ? "" : (diff > 0 ? "+" : "−") + Math.Abs(diff), 10, false, UI.Faint).M(4, 0, 0, 0)).M(11, 0, 11, 0));
                }
            }
            Build(Array.Empty<(string, (string, double, int)?)>());
            if (list.Count == 0) return;
            var got = await System.Threading.Tasks.Task.WhenAll(list.Select(async c => { var i = await WeatherService.Brief(c); return (c, i == null ? ((string, double, int)?)null : (i.Value.Name, i.Value.Temp, i.Value.Code)); }));
            if (run == _footRun && Visible) Build(got);
        }
    }

    /// <summary>Общие кисти и текст для графиков погоды.</summary>
    static class WxDraw
    {
        static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface Reg = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static readonly Brush Dim = Frozen(0x8C, 0xFF, 0xFF, 0xFF), Rain = Frozen(0xFF, 0x6B, 0xB2, 0xF2), RainBar = Frozen(0x66, 0x6B, 0xB2, 0xF2), Night = Frozen(0x0D, 0xFF, 0xFF, 0xFF), Track = Frozen(0x24, 0xFF, 0xFF, 0xFF);
        public static Brush Frozen(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
        public static double Text(DrawingContext dc, string s, double size, Brush b, double x, double y, double dpi, bool bold = true)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Face : Reg, size, b, dpi);
            dc.DrawText(t, new Point(x - t.Width / 2, y));
            return t.Width;
        }
    }

    /// <summary>Сутки: кривая температуры, окрашенная по шкале тепла, вероятность осадков столбиками, ночь — светлой подложкой.</summary>
    public class HourlyChart : FrameworkElement
    {
        WeatherNow _w;
        public void Set(WeatherNow w) { _w = w; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            var pts = _w?.Hours.Where(d => d.T >= _w.Now.AddMinutes(-59)).Take(24).ToList();
            double w = ActualWidth, h = ActualHeight;
            if (pts == null || pts.Count < 2 || w < 60) return;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double top = 38, bottom = h - 17, step = (w - 20) / (pts.Count - 1);
            double min = pts.Min(p => p.Temp), max = pts.Max(p => p.Temp);
            if (max - min < 4) { double mid = (max + min) / 2; min = mid - 2; max = mid + 2; }
            double X(int i) => 10 + i * step;
            double Y(double t) => top + (1 - (t - min) / (max - min)) * (bottom - top - 14);

            // ночь: время между закатом и рассветом (сегодняшние значения годятся и на завтра)
            if (_w.Sunrise is DateTime sr && _w.Sunset is DateTime ss)
            {
                bool Dark(DateTime t) => t.TimeOfDay < sr.TimeOfDay || t.TimeOfDay > ss.TimeOfDay;
                for (int i = 0, from = -1; i <= pts.Count; i++)
                {
                    bool dark = i < pts.Count && Dark(pts[i].T);
                    if (dark && from < 0) from = i;
                    if (!dark && from >= 0) { double a = Math.Max(0, X(from) - step / 2), b = Math.Min(w, X(i - 1) + step / 2); dc.DrawRoundedRectangle(WxDraw.Night, null, new Rect(a, 0, Math.Max(1, b - a), bottom + 1), 4, 4); from = -1; }
                }
            }
            for (int i = 0; i < pts.Count; i++)
                if (pts[i].Rain >= 5) { double bh = pts[i].Rain / 100.0 * 26; dc.DrawRectangle(WxDraw.RainBar, null, new Rect(X(i) - step * 0.36, bottom - bh, step * 0.72, bh)); }
            dc.DrawRectangle(WxDraw.Track, null, new Rect(0, bottom, w, 1));

            // линия меняет цвет вместе с температурой
            for (int i = 1; i < pts.Count; i++)
            {
                var geo = new StreamGeometry();
                using (var c = geo.Open())
                {
                    var p0 = new Point(X(i - 1), Y(pts[i - 1].Temp)); var p1 = new Point(X(i), Y(pts[i].Temp));
                    c.BeginFigure(p0, false, false);
                    c.BezierTo(new Point(p0.X + step / 2, p0.Y), new Point(p1.X - step / 2, p1.Y), p1, true, true);
                }
                geo.Freeze();
                var pen = new Pen(new SolidColorBrush(Wx.TempColor((pts[i - 1].Temp + pts[i].Temp) / 2)), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                pen.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
            for (int i = 0; i < pts.Count; i += 3)
            {
                var p = pts[i];
                bool day = _w.Sunrise == null || _w.Sunset == null || p.T.TimeOfDay >= _w.Sunrise.Value.TimeOfDay && p.T.TimeOfDay <= _w.Sunset.Value.TimeOfDay;
                Wx.Draw(dc, new Point(X(i) - 9, 0), 18, p.Code, day);
                WxDraw.Text(dc, Wx.T(p.Temp), 11, Brushes.White, X(i) + 2, Y(p.Temp) - 18, dpi);
                WxDraw.Text(dc, i == 0 ? I18n.T("Сейчас") : p.T.ToString("HH"), 10, WxDraw.Dim, Math.Max(X(i), i == 0 ? 13 : 0), h - 13, dpi, false);
                if (p.Rain >= 30) WxDraw.Text(dc, p.Rain + "%", 9, WxDraw.Rain, X(i), bottom - 12, dpi);
            }
        }
    }

    /// <summary>Дни: у каждого — полоса от минимума до максимума на общей шкале недели, сразу видно потепление и заморозки.</summary>
    public class DaysChart : FrameworkElement
    {
        WeatherNow _w;
        public void Set(WeatherNow w) { _w = w; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            var days = _w?.Days;
            if (days == null || days.Count == 0 || ActualWidth < 60) return;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, h = ActualHeight, cw = ActualWidth / days.Count;
            double lo = days.Min(d => d.Min), hi = days.Max(d => d.Max);
            if (hi - lo < 4) hi = lo + 4;
            double top = 54, bottom = h - 30;
            double Y(double t) => top + (1 - (t - lo) / (hi - lo)) * (bottom - top);
            for (int i = 0; i < days.Count; i++)
            {
                var (day, max, min, code) = days[i];
                double x = cw * i + cw / 2;
                int rain = i < _w.DayRain.Count ? _w.DayRain[i] : 0;
                bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                WxDraw.Text(dc, cw < 34 ? day.ToString("dd") : i == 0 ? I18n.T("Сегодня") : Fmt.Cap(day.ToString("ddd", Fmt.Ru)), 10.5, i == 0 || weekend ? Brushes.White : WxDraw.Dim, x, 0, dpi, i == 0);
                Wx.Draw(dc, new Point(x - 10, 16), 20, code);
                dc.DrawRoundedRectangle(WxDraw.Track, null, new Rect(x - 2, top, 4, bottom - top), 2, 2);
                var g = new LinearGradientBrush(Wx.TempColor(max), Wx.TempColor(min), 90); g.Freeze();
                double y1 = Y(max), y2 = Math.Max(Y(min), y1 + 4);
                dc.DrawRoundedRectangle(g, null, new Rect(x - 2, y1, 4, y2 - y1), 2, 2);
                WxDraw.Text(dc, Wx.T(max), 11.5, Brushes.White, x, 38, dpi);
                WxDraw.Text(dc, Wx.T(min), 11, WxDraw.Dim, x, h - 28, dpi, false);
                if (rain >= 20) WxDraw.Text(dc, rain + "%", 9.5, WxDraw.Rain, x, h - 13, dpi);
            }
        }
    }
}
