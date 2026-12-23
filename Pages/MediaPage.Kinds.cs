using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    /// <summary>Свой вид для музыки, клипа и обычного видео; песни сборника и главы; вкладка «Сохранённое».</summary>
    public partial class MediaPage
    {
        readonly SeekMarks _marks = new();
        readonly TextBlock _mixLine = UI.Text("", 11).Tint(UI.Dim);
        Button _kindBtn, _showBtn, _peakBtn;
        string _savedKind = "";

        bool IsVideo => M.Kind == MediaKind.Video;
        /// <summary>У обычного видео нет ни текста песни, ни музыки для визуализатора.</summary>
        bool NoLyrics => IsVideo && M.Lyrics == null;

        void BuildKinds()
        {
            _kindBtn = UI.IconBtn("", NextKind, 14, 30);
            _showBtn = Small("\uE8A7", M.ShowSource, "Показать окно, где это играет", 12, 26);
            _peakBtn = Small("\uE8D6", () => { if (!TrackBook.I.ToPeak()) App.Island.Toast("\uE8D6", "К припеву", "Здесь перемотка недоступна"); }, "К припеву", 12, 26);
            _mixLine.Cursor = Cursors.Hand;
            _mixLine.TextTrimming = TextTrimming.CharacterEllipsis;
            _mixLine.MouseLeftButtonUp += (_, __) => ShowHistory("mix");
            _mixLine.MouseEnter += (_, __) => _mixLine.Foreground = Brushes.White;
            _mixLine.MouseLeave += (_, __) => _mixLine.Foreground = UI.Dim;
        }

        void NextKind()
        {
            var k = (MediaKind)(((int)M.Kind + 1) % 3);
            M.SetKind(k);
            App.Island.Toast(MediaKinds.Glyph(k), k switch { MediaKind.Music => "Это музыка", MediaKind.Clip => "Это клип", _ => "Это видео" }, "Запомнил для этого канала");
            RefreshLyrics();
            Refresh();
        }

        /// <summary>Вызывается из Refresh: раскладка под то, что играет.</summary>
        void ApplyKind()
        {
            var k = M.Kind;
            _kindBtn.Content = MediaKinds.Glyph(k);
            _kindBtn.ToolTip = I18n.T(k switch { MediaKind.Music => "Это музыка.", MediaKind.Clip => "Это клип.", _ => "Это видео." }) + " " + I18n.T("Неверно? Нажми — поменяю и запомню для этого канала");
            _showBtn.Show(k != MediaKind.Music);
            _peakBtn.Show(k != MediaKind.Video && TrackBook.I.NextPeak(0) >= 0 && M.CanSeek);
            _lyricsBtn.Show(!NoLyrics);
            _vizBtn.Show(k != MediaKind.Video);
            // у кадра видео бока не режем
            if (k != MediaKind.Music && M.Art is { } a && a.PixelWidth > a.PixelHeight * 1.25)
            {
                _art.Width = Math.Round(_art.Height * Math.Min(16 / 9.0, a.PixelWidth / (double)a.PixelHeight));
                _art.CornerRadius = _cover.CornerRadius = new CornerRadius(10);
                _cover.Show(true);
                _disc?.Show(false);
            }
            var t = M.Track;
            _mixLine.Show(M.Tracks != null);
            if (M.Tracks != null)
                _mixLine.Text = t == null ? I18n.T(M.TracksAreSongs ? "Песен в записи: " : "Глав в видео: ") + M.Tracks.Count
                    : $"{M.TrackIndex + 1} / {M.Tracks.Count}  ·  " + (M.TracksAreSongs ? M.MixTitle : t.Title);
            _fav.ToolTip = I18n.T(M.IsFavorite ? "Убрать из сохранённого" : k == MediaKind.Video ? "Сохранить видео вместе со ссылкой на это место" : "Сохранить вместе со ссылкой");
        }

        // ---------------- песни сборника, главы видео ----------------

        void Tracks()
        {
            if (M.Tracks == null) { _histList.Children.Add(UI.Empty("\uE8FD", "Запись не разбита на части", "Когда играет сборник, здесь появится список песен, а у видео — главы")); return; }
            string where = M.MixTitle ?? M.Title;
            _histList.Children.Add(UI.Grid("*,a").M(4, 0, 4, 4).Add(Cut(UI.Text(where, 12).Tint(UI.Dim).Own(), 420).HA(HorizontalAlignment.Left),
                UI.Text(M.Tracks.Count + " · " + Fmt.Time(M.Duration), 11).Tint(UI.Dim).Own().At(0, 1)));
            for (int i = 0; i < M.Tracks.Count && i < 200; i++)
            {
                var t = M.Tracks[i];
                bool now = i == M.TrackIndex;
                var time = UI.Text(Fmt.Time(TimeSpan.FromSeconds(t.Start)), 11).Tint(now ? Brushes.White : UI.Dim).Own();
                time.MinWidth = 46;
                var name = UI.Text(t.Title, 12, now).Own();
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var line = new StackPanel { Children = { name } };
                if (t.Artist != "") line.Children.Add(UI.Text(t.Artist, 10.5).Tint(UI.Dim).Own());
                var row = UI.HoverRow(UI.Grid("a,*,a").Add(time.VA(VerticalAlignment.Center), line.At(0, 1).M(6, 0, 8, 0), UI.Text(now ? "♪" : "", 12).Own().At(0, 2)), null,
                    Small("\uE8C8", () => { ClipboardService.I.CopyBack(t.Line); App.Island.Toast("\uE8C8", "Скопировано", t.Line); }, "Скопировать", 11, 24));
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject d && InButton(d)) return;
                    if (M.CanSeek) M.Seek(TimeSpan.FromSeconds(t.Start + 0.1)); else App.Island.Toast("\uE946", "Этот плеер не даёт перематывать", null);
                    RenderHistory();
                };
                _histList.Children.Add(row);
            }
        }

        static bool InButton(DependencyObject d)
        {
            for (; d is Visual; d = VisualTreeHelper.GetParent(d)) if (d is Button) return true;
            return false;
        }

        // ---------------- сохранённое ----------------

        void Saved()
        {
            var all = Store.Data.Favorites;
            if (all.Count == 0) { _histList.Children.Add(UI.Empty("\uEB51", "Здесь пока пусто", "Сердечко в плеере сохраняет песню или видео вместе со ссылкой")); return; }
            var kinds = new[] { ("", "Всё"), ("Music", "Музыка"), ("Clip", "Клипы"), ("Video", "Видео") }.Where(k => k.Item1 == "" || all.Any(f => KindOf(f) == k.Item1)).ToArray();
            if (!kinds.Any(k => k.Item1 == _savedKind)) _savedKind = "";
            if (kinds.Length > 2) _histList.Children.Add(UI.Tabs(kinds, _savedKind, k => { _savedKind = k; RenderHistory(); }, 24, 10.5).HA(HorizontalAlignment.Left).M(2, 0, 0, 6));
            foreach (var it in all.Where(f => _savedKind == "" || KindOf(f) == _savedKind).Take(120).ToList())
            {
                var item = it;
                _histList.Children.Add(SavedRow(item, 38, () => RenderHistory(),
                    text => App.Island.Toast("\uE71B", text, item.Line), b => Small(b.Glyph, b.Click, b.Tip, 11, 24)));
            }
        }

        internal static string KindOf(PlayedItem f) => f.Kind is "Clip" or "Video" ? f.Kind : "Music";

        /// <summary>Строка сохранённого: обложка, название, откуда; кнопки «открыть», «ссылка», «убрать». Общая для островка и окна плеера.</summary>
        internal static Border SavedRow(PlayedItem it, double art, Action changed, Action<string> say, Func<(string Glyph, Action Click, string Tip), Button> make)
        {
            var kind = Enum.TryParse<MediaKind>(it.Kind, out var k) ? k : MediaKind.Music;
            var pic = new Border { Width = kind == MediaKind.Music ? art : Math.Round(art * 1.5), Height = art, CornerRadius = new CornerRadius(8), Background = UI.Hex("#1EFFFFFF"), Child = UI.Icon(MediaKinds.Glyph(kind), art * 0.38, UI.Dim).HA(HorizontalAlignment.Center) };
            if (Thumb(MediaService.ArtOf(it), art) is { } img) { pic.Child = null; pic.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; }
            var about = new[] { it.Artist, it.Site ?? it.App, it.From, Ago(it.Time) }.Where(s => !string.IsNullOrWhiteSpace(s));
            var title = UI.Text(it.Title, 12.5, true).Own();
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var sub = UI.Text(string.Join(" · ", about), 11).Tint(UI.Dim).Own();
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var tools = new List<Button> { make((it.Url != null ? "\uE8A7" : "\uE721", () => MediaService.Open(it), it.Url != null ? "Открыть по ссылке" : "Найти на YouTube")) };
            if (it.Url != null) tools.Add(make(("\uE71B", () => { ClipboardService.I.CopyBack(it.Url); say("Ссылка скопирована"); }, "Скопировать ссылку")));
            tools.Add(make(("\uE8C8", () => { ClipboardService.I.CopyBack(it.Line); say("Название скопировано"); }, "Скопировать название")));
            tools.Add(make(("\uE711", () => { MediaService.Forget(it); changed(); }, "Убрать")));
            var row = UI.HoverRow(UI.Grid("a,*").Add(pic, UI.Col(title, sub).VA(VerticalAlignment.Center).At(0, 1).M(10, 0, 6, 0)), null, tools.ToArray());
            // кнопки занимают место только под мышью: иначе в узком окне от названия остаётся половина
            var hidden = ((Grid)row.Child).Children[1];
            hidden.Visibility = Visibility.Collapsed;
            row.MouseEnter += (_, __) => hidden.Visibility = Visibility.Visible;
            row.MouseLeave += (_, __) => hidden.Visibility = Visibility.Collapsed;
            row.ToolTip = it.Url;
            row.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && !(e.OriginalSource is DependencyObject d && InButton(d))) { MediaService.Open(it); e.Handled = true; } };
            return row;
        }

        static BitmapSource Thumb(string file, double size)
        {
            if (file == null || !File.Exists(file)) return null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelHeight = (int)(size * 2);
                b.UriSource = new Uri(file);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }   // файл обложки повреждён — будет значок
        }
    }
}
