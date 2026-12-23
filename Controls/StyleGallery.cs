using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland.Controls
{
    public partial class Visualizer
    {
        const int ThumbW = 144, ThumbH = 82;
        static readonly Dictionary<string, BitmapSource> _thumbs = new();
        static readonly SemaphoreSlim _oneThumb = new(1);

        public static void ForgetThumbs() => _thumbs.Clear();

        /// <summary>Картинка стиля для галереи: две секунды придуманной музыки, последний кадр. Рисуется в фоне и запоминается.</summary>
        public static async Task<BitmapSource> Thumb(string key, string palette, Color cover, CancellationToken stop)
        {
            string id = key + "|" + palette + "|" + (palette == "art" ? cover.ToString() : "");
            if (_thumbs.TryGetValue(id, out var ready)) return ready;
            var ink = new Visualizer { _palette = palette, _base = cover };
            ink.BuildLut();
            await _oneThumb.WaitAsync(stop);
            try
            {
                var img = await Task.Run(() =>
                {
                    using var show = new Core.Rust.Show();
                    var px = new uint[ThumbW * ThumbH];
                    float[] bands = new float[64], peaks = new float[64], wave = new float[512];
                    var cue = new Core.Rust.Cue { Kind = Core.Rust.Show.Kind(key), Own = palette == "art" ? 1 : 0, Trail = 50, Density = 1, Punch = 1, Glow = 0.35f, Dt = 1 / 30f };
                    for (int f = 0; f < 64 && !stop.IsCancellationRequested; f++)
                    {
                        DemoSound(f / 30.0, bands, peaks, wave, out cue.Level, out cue.Since);
                        cue.Beat = cue.Since < 1 / 31f ? 1 : 0;
                        cue.Time = 7 + f / 30f;
                        if (!show.Draw(px, ThumbW, ThumbH, cue, bands, peaks, wave, ink._lut)) return null;
                    }
                    for (int i = 0; i < px.Length; i++) px[i] |= 0xFF000000;   // на чёрном
                    var b = BitmapSource.Create(ThumbW, ThumbH, 96, 96, PixelFormats.Pbgra32, null, px, ThumbW * 4);
                    b.Freeze();
                    return b;
                }, stop);
                if (img != null && !stop.IsCancellationRequested) _thumbs[id] = img;
                return img;
            }
            finally { _oneThumb.Release(); }
        }

        /// <summary>Придуманная музыка для картинок и снимков страниц: 120 ударов в минуту, бас, середина и верха живут отдельно.</summary>
        public static void DemoSound(double t, float[] bands, float[] peaks, float[] wave, out float level, out float since)
        {
            double beat = t * 2 % 1;
            since = (float)(beat / 2);
            double kick = Math.Exp(-beat * 5), hat = Math.Exp(-(t * 8 % 1) * 4);
            for (int i = 0; i < 64; i++)
            {
                double u = i / 63.0;
                double low = u < 0.22 ? 0.30 + 0.62 * kick * (1 - u * 2) : 0;
                double mid = Math.Exp(-Math.Pow((u - 0.42 - 0.08 * Math.Sin(t * 1.3)) / 0.18, 2)) * (0.45 + 0.25 * Math.Sin(t * 5 + i * 0.7));
                double top = u > 0.6 ? 0.16 + 0.30 * hat * (0.6 + 0.4 * Math.Sin(i * 2.4)) : 0;
                double v = Math.Clamp(Math.Max(low, Math.Max(mid, top)) * (0.82 + 0.18 * Math.Sin(i * 1.7 + t * 9)), 0.03, 1);
                if (bands != null) bands[i] = (float)v;
                if (peaks != null) peaks[i] = (float)Math.Min(1, v + 0.09);
            }
            if (wave != null)
                for (int i = 0; i < 512; i++)
                    wave[i] = (float)((0.28 + 0.34 * kick) * Math.Sin(i * 0.052 + t * 11) + 0.15 * Math.Sin(i * 0.171 + t * 23) + 0.06 * Math.Sin(i * 0.47));
            level = (float)(0.38 + 0.25 * kick);
        }
    }

    /// <summary>Галерея рисунков визуализатора: картинки, поиск, группы и избранное. Одна и та же в настройках и в окне.</summary>
    public sealed class StyleGallery : StackPanel
    {
        static Settings S => Store.Settings;
        readonly WrapPanel _wrap = new() { Margin = new Thickness(-3, 0, -3, 0) };
        readonly TextBox _find;
        readonly Dictionary<string, (Border Frame, TextBlock Star, Image Pic)> _tiles = new();
        readonly double _tile;
        string _group, _now;
        CancellationTokenSource _stop;

        /// <summary>Выбран рисунок.</summary>
        public event Action<string> Picked;
        /// <summary>Избранное поменялось.</summary>
        public event Action StarsChanged;

        public string Palette { get; set; } = "art";
        public Color Cover { get; set; } = Colors.DodgerBlue;

        public StyleGallery(string current, double tile = 104)
        {
            (_now, _tile, _group) = (current, tile, Stars().Contains(current) ? "★" : Visualizer.Styles.FirstOrDefault(s => s.Key == current)?.Group ?? "");
            _find = UI.Box("Найти рисунок");
            _find.TextChanged += (_, __) => Fill();
            var groups = new List<(string, string)> { ("", $"Все · {Visualizer.Styles.Length}"), ("★", "★") };
            groups.AddRange(Visualizer.Styles.Select(s => s.Group).Distinct().Reverse().Select(g => (g, g)));
            Children.Add(_find);
            Children.Add(UI.Tabs(groups, _group, g => { _group = g; Fill(); }).M(0, 8, 0, 8).HA(HorizontalAlignment.Left));
            Children.Add(_wrap);
            Loaded += (_, __) => Fill();
            Unloaded += (_, __) => _stop?.Cancel();
        }

        public static HashSet<string> Stars() => new((S.VizFavorites ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        public static bool ToggleStar(string key)
        {
            var s = Stars();
            bool on = s.Add(key);
            if (!on) s.Remove(key);
            S.VizFavorites = string.Join(",", s);
            return on;
        }

        public void Select(string key) { _now = key; Mark(); }

        /// <summary>Перерисовать картинки: поменялась палитра или обложка.</summary>
        public void Repaint() { if (IsLoaded) Fill(); }

        void Fill()
        {
            _stop?.Cancel();
            _stop = new CancellationTokenSource();
            _wrap.Children.Clear();
            _tiles.Clear();
            string q = _find.Text.Trim();
            var stars = Stars();
            var list = Visualizer.Styles.Where(s => q.Length > 0
                ? I18n.T(s.Name).Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
                : _group == "" || (_group == "★" ? stars.Contains(s.Key) : s.Group == _group)).ToList();
            foreach (var s in list) _wrap.Children.Add(Tile(s, stars.Contains(s.Key)));
            if (list.Count == 0) _wrap.Children.Add(UI.Text(_group == "★" && q.Length == 0 ? "Правый клик по рисунку — в избранное" : "Ничего не нашлось", 12, false, UI.Dim).M(4, 8, 0, 8));
            Mark();
            _ = Draw(list, _stop.Token);
        }

        FrameworkElement Tile(Visualizer.StyleInfo s, bool star)
        {
            double h = _tile * 0.57;
            var pic = new Image { Width = _tile, Height = h, Stretch = Stretch.UniformToFill, Opacity = 0, Clip = new RectangleGeometry(new Rect(0, 0, _tile, h), 9, 9) };
            var mark = UI.Text("★", 12, true, Brushes.White).HA(HorizontalAlignment.Right).VA(VerticalAlignment.Top).M(0, 3, 6, 0);
            mark.Show(star);
            var frame = new Border
            {
                Width = _tile + 4, Height = h + 4, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                Background = UI.Hex("#FF07070A"), Child = new Grid { Children = { pic, mark } },
            };
            var name = UI.Text(s.Name, 11).HA(HorizontalAlignment.Center).M(0, 4, 0, 0);
            name.MaxWidth = _tile;
            var all = new StackPanel { Margin = new Thickness(3, 0, 3, 9), Cursor = Cursors.Hand, Background = Brushes.Transparent, Children = { frame, name } };
            all.ToolTip = I18n.T(s.Desc) + "\n" + I18n.T("Правый клик — в избранное");
            System.Windows.Automation.AutomationProperties.SetName(all, I18n.T(s.Name));
            all.MouseLeftButtonUp += (_, e) => { _now = s.Key; Mark(); Picked?.Invoke(s.Key); e.Handled = true; };
            all.MouseRightButtonUp += (_, e) => { mark.Show(ToggleStar(s.Key)); StarsChanged?.Invoke(); e.Handled = true; };
            _tiles[s.Key] = (frame, mark, pic);
            return all;
        }

        void Mark()
        {
            foreach (var (key, t) in _tiles) t.Frame.BorderBrush = key == _now ? Brushes.White : UI.Hex("#1EFFFFFF");
        }

        async Task Draw(List<Visualizer.StyleInfo> list, CancellationToken stop)
        {
            try
            {
                foreach (var s in list)
                {
                    var img = await Visualizer.Thumb(s.Key, Palette, Cover, stop);
                    if (stop.IsCancellationRequested) return;
                    if (img == null || !_tiles.TryGetValue(s.Key, out var t)) continue;
                    t.Pic.Source = img;
                    t.Pic.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
                }
            }
            catch (OperationCanceledException) { }
        }
    }
}
