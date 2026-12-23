using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    /// <summary>Плеер: полоса-волна, пластинка и панель «История · Сохранённое · Части записи · О песне · Итоги».</summary>
    public partial class MediaPage
    {
        readonly WaveBar _wave = new();
        readonly Border _cover = new() { CornerRadius = new CornerRadius(12) };
        Grid _disc;
        AnimationClock _spin;
        string _peekWas;

        readonly Grid _artHost = new() { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
        StackPanel _more, _lyrTools;
        Button _moreBtn;
        int _dir = 1;

        /// <summary>Кнопка «играть» на стеклянной капле.</summary>
        Grid PlayGlass()
        {
            var drop = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = UI.Hex("#1EFFFFFF"), BorderBrush = UI.Res("LensRimBrush"), BorderThickness = new Thickness(1) };
            var g = new Grid { Children = { drop, _play }, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
            void To(double k) { foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Motion.To(g.RenderTransform, p, k, k < 1 ? 120 : 420, k < 1 ? Motion.Out : Motion.Spring); }
            g.PreviewMouseLeftButtonDown += (_, __) => To(0.9);
            g.PreviewMouseLeftButtonUp += (_, __) => To(1);
            g.MouseEnter += (_, __) => drop.Background = UI.Hex("#30FFFFFF");
            g.MouseLeave += (_, __) => { drop.Background = UI.Hex("#1EFFFFFF"); To(1); };
            return g;
        }

        void ShowMore(bool animate)
        {
            _more.Show(S.PlayerMore);
            _moreBtn.Foreground = S.PlayerMore ? Brushes.White : UI.Res("DimBrush");
            if (animate && S.PlayerMore) Motion.Cascade(_more, 14, 0, 22);
        }

        /// <summary>На паузе обложка чуть отступает, с музыкой — возвращается вперёд.</summary>
        void Breathe(bool animate)
        {
            double k = M.IsPlaying || S.PlayerArtStyle == "vinyl" ? 1 : 0.88;
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                Motion.To(_artHost.RenderTransform, p, k, animate ? 520 : 1, Motion.Spring);
        }

        /// <summary>Новый трек въезжает с той стороны, куда листали.</summary>
        void Slide()
        {
            if (!Visible) return;
            Motion.Enter(_art, _dir * 34, 0, 520);
            Motion.Enter(_title, _dir * 26, 0, 520, 40);
            Motion.Enter(_artist, _dir * 26, 0, 520, 80);
            _dir = 1;
        }

        void SetupMore()
        {
            ShowMore(false);
            _prev.Click += (_, __) => _dir = -1;
            _next.Click += (_, __) => _dir = 1;
            M.TrackChanged += () => Dispatcher.BeginInvoke(new Action(Slide));
            _art.MouseWheel += (_, e) => { AudioService.I.SetVolume(AudioService.I.Volume + (e.Delta > 0 ? 0.05 : -0.05)); e.Handled = true; };
            _wave.MouseWheel += (_, e) => { if (M.CanSeek) M.SeekStep(e.Delta > 0 ? 1 : -1); e.Handled = true; };
            // значки над текстом песни нужны редко: проявляются под мышью или когда текста нет
            _lyricsPane.MouseEnter += (_, __) => Motion.To(_lyrTools, OpacityProperty, 1, 200, Motion.Out);
            _lyricsPane.MouseLeave += (_, __) => Motion.To(_lyrTools, OpacityProperty, M.Lyrics == null ? 1 : 0, 400, Motion.Out);
            _wave.Seek += s => { if (M.CanSeek) M.Seek(TimeSpan.FromSeconds(s)); };
            _wave.Peek += Peek;
            TrackBook.I.Changed += () => { if (Visible) { _wave.Redraw(); Artist(); } };
            _title.Cursor = _art.Cursor = System.Windows.Input.Cursors.Hand;
            _title.ToolTip = _art.ToolTip = I18n.T("О песне: альбом, год, хиты исполнителя");
            _title.MouseLeftButtonUp += (_, __) => ShowHistory("song");
            _art.MouseLeftButtonUp += (_, __) => ShowHistory("song");
            S.PropertyChanged += (_, e) =>
            {
                if (Visible && e.PropertyName is nameof(Settings.PlayerArtStyle) or nameof(Settings.PlayerSeekStyle) or nameof(Settings.PlayerArtSize)) Refresh();
            };
        }

        /// <summary>Под именем исполнителя: альбом, сколько раз играла, темп.</summary>
        void Artist()
        {
            if (_peekWas != null) return;
            int bpm = S.PlayerBpm && !IsVideo ? TrackBook.I.Now?.Bpm ?? 0 : 0;
            _artist.Text = string.Join(" — ", new[] { M.Artist, S.PlayerShowAlbum ? M.Album : null }.Where(s => !string.IsNullOrWhiteSpace(s)))
                + (S.PlayerPlayCount && M.PlayCount is int pc && pc > 1 ? $"  · ×{pc}" : "") + (bpm > 0 ? $"  · {bpm} BPM" : "");
        }

        /// <summary>Мышь над волной: время под курсором и строчка песни, которая там звучит.</summary>
        void Peek(double sec)
        {
            if (sec < 0) { _peekWas = null; _pos.ClearValue(TextBlock.ForegroundProperty); _pos.Foreground = UI.Dim; Artist(); UpdatePos(); return; }
            _peekWas = "";
            _pos.Text = Fmt.Time(TimeSpan.FromSeconds(sec));
            _pos.Foreground = Brushes.White;
            if (M.Tracks?.LastOrDefault(t => t.Start <= sec) is { } part) { _artist.Text = part.Line; return; }
            if (!M.LyricsSynced || M.Lyrics == null) return;
            var at = TimeSpan.FromSeconds(sec);
            var line = M.Lyrics.LastOrDefault(l => l.Time <= at);
            _artist.Text = line == null || string.IsNullOrWhiteSpace(line.Text) ? "♪" : "♪ " + line.Text;
        }

        // ---------------- обложка ----------------

        void ShapeArt(double size)
        {
            bool vinyl = S.PlayerArtStyle == "vinyl", circle = S.PlayerArtStyle == "circle";
            _art.CornerRadius = _cover.CornerRadius = new CornerRadius(circle || vinyl ? size / 2 : Math.Max(6, size * 0.19));
            _cover.Show(!vinyl);
            if (vinyl && _disc == null)
            {
                _disc = Vinyl();
                ((Grid)_art.Child).Children.Add(_disc);
            }
            _disc?.Show(vinyl);
            Breathe(false);
            if (!_lyricsPane.IsMouseOver) { _lyrTools.BeginAnimation(OpacityProperty, null); _lyrTools.Opacity = M.Lyrics == null ? 1 : 0; }
            Spin();
        }

        /// <summary>Пластинка: дорожки, обложка-«яблоко» посередине, отверстие. Рисуется один раз, дальше крутится готовая картинка.</summary>
        Grid Vinyl()
        {
            var face = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(), CacheMode = new BitmapCache(2) };
            face.Children.Add(new Ellipse { Fill = UI.Hex("#0C0C0E"), Stroke = UI.Hex("#2C2C31"), StrokeThickness = 1 });
            foreach (var k in new[] { 0.9, 0.82, 0.74, 0.66 })
                face.Children.Add(new Viewbox { Child = new Grid { Width = 100, Height = 100, Children = { new Ellipse { Width = 100 * k, Height = 100 * k, Stroke = UI.Hex(k is 0.74 ? "#2E2E33" : "#1C1C20"), StrokeThickness = 0.8 } } } });
            // царапинка света едет вместе с диском — вращение видно и на круглой обложке
            face.Children.Add(new Viewbox { Child = new Grid { Width = 100, Height = 100, Children = {
                new Path { Data = Geometry.Parse("M50,3 A47,47 0 0 1 83,16"), Stroke = UI.Hex("#3AFFFFFF"), StrokeThickness = 1.4 },
                new Path { Data = Geometry.Parse("M50,97 A47,47 0 0 1 17,84"), Stroke = UI.Hex("#26FFFFFF"), StrokeThickness = 1.4 },
                new Ellipse { Width = 54, Height = 54, Fill = _artBrush },
                new Ellipse { Width = 7, Height = 7, Fill = UI.Hex("#0C0C0E"), Stroke = UI.Hex("#55FFFFFF"), StrokeThickness = 0.6 } } } });
            return new Grid { Children = { face } };
        }

        /// <summary>Крутится, только когда играет и плеер на экране.</summary>
        void Spin()
        {
            bool go = Visible && M.IsPlaying && S.PlayerArtStyle == "vinyl" && Motion.On;
            if (go && _spin == null && _disc != null)
            {
                var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(5)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, 30);
                _spin = a.CreateClock();
                ((RotateTransform)_disc.Children[0].RenderTransform).ApplyAnimationClock(RotateTransform.AngleProperty, _spin);
            }
            if (_spin == null) return;
            if (go) _spin.Controller.Resume(); else _spin.Controller.Pause();
        }

        // ---------------- панель поверх плеера ----------------

        string _tab = "played";
        Border _tabs;
        readonly Grid _histHead = new();
        Button _histClear;

        void BuildHistory()
        {
            _histHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _histHead.ColumnDefinitions.Add(new ColumnDefinition());
            _histHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _histClear = UI.PillSure("Очистить", () =>
            {
                if (_tab == "fav") foreach (var f in Store.Data.Favorites.ToList()) MediaService.Forget(f); else if (_tab == "sum") TrackBook.I.Forget(); else Store.Data.Played.Clear();
                Store.SaveData();
                RenderHistory();
            });
            _histClear.FontSize = 11;
            _histClear.Padding = new Thickness(10, 3, 10, 3);
            _histHead.Add(Small("\uE72B", HideHistory, "Назад", 11, 26), _histClear.At(0, 2));
            _history.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _history.RowDefinitions.Add(new RowDefinition());
            _history.Background = UI.Hex("#01000000");
            _history.Add(_histHead, new ScrollViewer { Content = _histList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) }.At(1, 0));
            _history.Margin = new Thickness(4, 0, 4, 0);
        }

        internal void ShowHistory(string tab)
        {
            _tab = tab;
            if (_tabs != null) _histHead.Children.Remove(_tabs);
            _tabs = UI.Tabs(new[] { ("played", "История"), ("fav", "Сохранённое"), ("mix", M.TracksAreSongs || M.Tracks == null ? "Песни записи" : "Главы"), ("song", "О песне"), ("sum", "Итоги") }.Where(x => x.Item1 != "mix" || M.Tracks != null), tab, t => { _tab = t; RenderHistory(); }, 26, 11);
            _histHead.Children.Add(_tabs.At(0, 1).M(6, 0, 0, 0));
            _history.Visibility = Visibility.Visible;
            _player.Show(false);
            _empty.Show(false);
            RenderHistory();
        }

        void HideHistory()
        {
            _history.Visibility = Visibility.Collapsed;
            _histList.Children.Clear();
            Refresh();
        }

        void RenderHistory()
        {
            _histList.Children.Clear();
            _histClear.Show(_tab switch { "played" => Store.Data.Played.Count > 0, "fav" => Store.Data.Favorites.Count > 0, "sum" => TrackBook.I.Days.Count > 0, _ => false });
            if (_tab == "song") { Song(); return; }
            if (_tab == "sum") { Totals(); return; }
            if (_tab == "mix") { Tracks(); return; }
            if (_tab == "fav") { Saved(); return; }
            var list = Store.Data.Played;
            if (list.Count == 0)
            {
                _histList.Children.Add(UI.Empty("\uE81C", "История пуста", "Включи музыку, и треки появятся здесь"));
                return;
            }
            foreach (var it in list.Take(60))
            {
                var item = it;
                _histList.Children.Add(UI.HoverRow(
                    UI.Col(UI.Text(it.Title, 12, true), UI.Text($"{it.Artist}{(string.IsNullOrEmpty(it.Artist) ? "" : " · ")}{it.App} · {Ago(it.Time)}", 10.5).Tint(UI.Dim)),
                    null,
                    Small("\uE768", () => Youtube(item.Line), "Найти на YouTube", 11, 24),
                    Small("\uE8C8", () => { ClipboardService.I.CopyBack(item.Line); App.Island.Toast("\uE8C8", "Скопировано", item.Line); }, "Скопировать", 11, 24),
                    Small("\uE711", () => { list.Remove(item); Store.SaveData(); RenderHistory(); }, "Убрать", 9, 24)));
            }
        }

        static string Ago(DateTime t) => t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("dd.MM HH:mm");
        static void Youtube(string what) => SystemService.OpenWeb("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(what));

        // ---------------- о песне ----------------

        async void Song()
        {
            if (string.IsNullOrWhiteSpace(M.Title)) { _histList.Children.Add(UI.Empty("\uE8D6", "Сейчас ничего не играет", "Включи трек — покажу альбом, год и похожих исполнителей")); return; }
            var wait = UI.Text("Ищу в каталоге…", 12).Tint(UI.Dim).M(4, 8, 0, 0);
            _histList.Children.Add(wait);
            string title = M.Title, artist = M.Artist;
            SongInfo.Card c = null;
            try { c = await SongInfo.Find(title, artist); }
            catch (Exception e) { Log.Info("song info: " + e.Message); }
            if (_tab != "song" || !Visible || title != M.Title) return;
            _histList.Children.Clear();
            if (c == null) { _histList.Children.Add(UI.Empty("\uE8D6", "Не нашёл этот трек", "В каталоге Deezer такого нет или нет связи")); return; }

            int bpm = c.Bpm > 0 ? c.Bpm : Math.Max(0, TrackBook.I.Now?.Bpm ?? 0);
            var facts = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
            foreach (var (k, v) in new[] { ("Альбом", c.Album), ("Год", c.Year), ("Темп", bpm > 0 ? bpm + " BPM" : ""), ("Тональность", KeyText()), ("Поклонников", c.Fans > 0 ? Big(c.Fans) : "") })
                if (!string.IsNullOrEmpty(v)) facts.Children.Add(UI.Col(UI.Text(k, 10.5).Tint(UI.Dim), Cut(UI.Text(v, 13, true), 200)).M(0, 0, 22, 0));
            _histList.Children.Add(UI.Text(title + " — " + artist, 14, true).M(0, 0, 0, 4));
            _histList.Children.Add(facts);
            void Chips(string head, IEnumerable<string> names, Func<string, string> ask)
            {
                var list = names.ToList();
                if (list.Count == 0) return;
                var row = new WrapPanel();
                foreach (var n in list) { var p = UI.Pill(n, () => Youtube(ask(n)), false, "Открыть на YouTube"); p.FontSize = 11; row.Children.Add(p.M(0, 0, 5, 5)); }
                _histList.Children.Add(UI.Text(head, 11).Tint(UI.Dim).M(0, 2, 0, 4));
                _histList.Children.Add(row);
            }
            Chips("Популярное у исполнителя", c.Top, n => c.Artist + " " + n);
            Chips("Похожие исполнители", c.Similar, n => n);
        }

        static string KeyText() => TrackBook.I.Now is { Key: > 0 } n ? MusicEar.KeyName(n.Key - 1) + " · " + MusicEar.Wheel(n.Key - 1) : "";

        static TextBlock Cut(TextBlock t, double w) { t.MaxWidth = w; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }
        static string Big(long n) => n >= 1_000_000 ? (n / 1e6).ToString("0.#") + " " + I18n.T("млн") : n >= 1000 ? n / 1000 + " " + I18n.T("тыс.") : n.ToString();

        // ---------------- итоги ----------------

        int _sumDays = 7;

        void Totals()
        {
            if (!S.MusicStats) { _histList.Children.Add(UI.Empty("\uE9D2", "Учёт выключен", "Включается в «Настройки → Музыка → Плеер»")); return; }
            var t = TrackBook.I.Total(_sumDays);
            var range = UI.Tabs(new[] { ("1", "Сегодня"), ("7", "Неделя"), ("30", "Месяц"), ("365", "Год") }, _sumDays.ToString(), d => { _sumDays = int.Parse(d); RenderHistory(); }, 24, 10.5);

            var nums = UI.Row(Fact(Span(t.Seconds), "слушал"), Fact(t.Tracks.ToString(), "треков"), Fact(t.Streak + " " + I18n.T("дн."), "подряд"), Fact(t.BestHour < 0 ? "—" : t.BestHour + ":00", "любимый час"));
            var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            int max = Math.Max(1, t.Week.Max());
            for (int i = 0; i < 7; i++)
            {
                var day = DateTime.Today.AddDays(i - 6);
                bars.Children.Add(new StackPanel
                {
                    Width = 22, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = $"{day:dd.MM} · {Span(t.Week[i] * 60)}",
                    Children =
                    {
                        new Border { Width = 9, Height = 3 + 41.0 * t.Week[i] / max, CornerRadius = new CornerRadius(4.5), Background = i == 6 ? (Brush)UI.Hex("#F2FFFFFF") : UI.Hex("#40FFFFFF") },
                        UI.Text(Fmt.Ru.DateTimeFormat.GetShortestDayName(day.DayOfWeek), 9.5).Tint(UI.Dim).HA(HorizontalAlignment.Center).M(0, 3, 0, 0),
                    },
                });
            }
            _histList.Children.Add(UI.Grid("*,a").Add(UI.Col(range, nums.M(0, 8, 0, 0)), bars.At(0, 1).VA(VerticalAlignment.Bottom)));
            if (t.Artists.Count == 0) { _histList.Children.Add(UI.Text("Пока пусто: итоги появятся, когда поиграет музыка", 12).Tint(UI.Dim).M(0, 12, 0, 0)); return; }

            FrameworkElement Top(string head, List<(string Name, int Sec)> list)
            {
                var col = UI.Col(UI.Text(head, 11).Tint(UI.Dim).M(0, 0, 0, 4));
                foreach (var (name, sec) in list.Take(5))
                {
                    var bar = new Border { HorizontalAlignment = HorizontalAlignment.Left, Height = 2, CornerRadius = new CornerRadius(1), Background = UI.Hex("#8CFFFFFF"), Width = 4 + 150.0 * sec / list[0].Sec, Opacity = 0.8 };
                    col.Children.Add(UI.Col(UI.Grid("*,a").Add(Cut(UI.Text(name, 12), 260).HA(HorizontalAlignment.Left), UI.Text(Span(sec), 10.5).Tint(UI.Dim).At(0, 1)), bar.M(0, 2, 0, 0)).M(0, 0, 0, 5));
                }
                return col;
            }
            _histList.Children.Add(UI.Grid("*,*").M(0, 12, 4, 0).Add(Top("Исполнители", t.Artists).M(0, 0, 14, 0), Top("Песни", t.Songs).At(0, 1)));
        }

        static FrameworkElement Fact(string value, string name) => UI.Col(UI.Text(value, 17, true), UI.Text(name, 10.5).Tint(UI.Dim)).M(0, 0, 22, 0);

        internal static string Span(int sec) => sec < 60 ? "0 " + I18n.T("мин") : sec < 3600 ? sec / 60 + " " + I18n.T("мин") : sec / 3600 + " " + I18n.T("ч") + (sec / 60 % 60 > 0 ? " " + sec / 60 % 60 + " " + I18n.T("мин") : "");
    }
}
