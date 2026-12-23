using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>
    /// Визуализатор в отдельном окне: рисунок, плеер снизу и панель настроек справа. Здесь само окно — размер, клавиши,
    /// автосмена и надписи поверх; плеер и панель — в VisualizerWindow.Dock.cs и VisualizerWindow.Panel.cs.
    /// </summary>
    public partial class VisualizerWindow : Window
    {
        static VisualizerWindow _win;
        static Settings S => Store.Settings;
        static MediaService M => MediaService.I;

        public static VisualizerWindow Current => _win;

        public static void Open()
        {
            if (_win == null) { _win = new VisualizerWindow(); _win.Closed += (_, __) => _win = null; _win.Show(); }
            if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal;
            _win.Activate();
        }

        /// <summary>Заставка: музыка играет, за компьютером давно никого, и на экране не фильм — открываем окно на весь экран.</summary>
        public static void Saver()
        {
            if (S.VizSaver <= 0 || _win != null || !M.IsPlaying || PcWatch.IdleSeconds() < S.VizSaver * 60) return;
            if (Native.IsForegroundFullscreen(IntPtr.Zero, System.Windows.Forms.Screen.PrimaryScreen)) return;
            Open();
            _win._saver = true;
            _win.ToggleFull();
            _win.Sleep();
        }

        /// <summary>Поставить размер и вкладку — для снимков страниц.</summary>
        public static void Stage(double w, double h, string tab)
        {
            (_win.Width, _win.Height) = (w, h);
            _win.OpenPanel(tab);
            _win.Wake();
        }

        readonly Visualizer _viz = new();
        readonly Grid _root = new() { Background = Brushes.Black };
        /// <summary>Всё, что попадает на снимок: рисунок и надписи, без кнопок.</summary>
        readonly Grid _stage = new();
        readonly Border _info = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(10), Background = UI.Hex("#8A0C0C10"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18) };
        readonly ImageBrush _artBrush = new() { Stretch = Stretch.UniformToFill };
        readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "no-translate" };
        readonly TextBlock _artist = new() { FontSize = 13, Foreground = UI.Hex("#D8FFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis, Tag = "no-translate", Margin = new Thickness(0, 2, 0, 0) };
        readonly TextBlock _lyric = new()
        {
            FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Tag = "no-translate", IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.95, Color = Colors.Black },
        };
        readonly StackPanel _clock = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 58, 26, 0), IsHitTestVisible = false };
        readonly TextBlock _time = new() { FontSize = 46, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, Tag = "no-translate" };
        readonly TextBlock _date = new() { FontSize = 14, Foreground = UI.Hex("#D8FFFFFF"), HorizontalAlignment = HorizontalAlignment.Right, Tag = "no-translate" };
        CoverArt _cover;
        readonly Image _was = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Opacity = 0 };
        readonly Border _hint = new() { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 7, 14, 8), Background = UI.Hex("#B00C0C10"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 16, 60, 0), Opacity = 0, IsHitTestVisible = false };
        readonly TextBlock _hintText = new() { FontSize = 12.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        readonly DispatcherTimer _idle = new(), _cycle = new(), _second = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly Random _rnd = new();
        Rect _restore;
        bool _full, _mini, _awake = true, _saver;
        Point _mouse;
        string _track;

        VisualizerWindow()
        {
            Title = "N-Island — " + I18n.T("визуализатор");
            Background = Brushes.Black;
            Foreground = Brushes.White;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            FontFamily = Looks.Font;
            _lyric.FontFamily = DesktopLyricsWindow.Font(S.LyricsFont);
            System.Windows.Documents.TextElement.SetFontFamily(_clock, Looks.ClockFont);
            MinWidth = 300; MinHeight = 170;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
            try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/island.ico")); } catch { }
            RestoreBounds0();
            Topmost = S.VizTop;

            _viz.VisualStyle = S.VizWinStyle;
            _viz.Palette = S.VizWinPalette;
            _viz.Fps = S.VizWinFps;
            ApplyQuality();

            var art = new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(10), Background = _artBrush };
            _info.Child = UI.Row(art, UI.Col(_title, _artist).M(12, 0, 6, 0).VA(VerticalAlignment.Center));
            _title.MaxWidth = _artist.MaxWidth = 380;
            _cover = new CoverArt(_artBrush) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _clock.Children.Add(_time);
            _clock.Children.Add(_date);
            foreach (var t in new[] { _time, _date }) t.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 0, Opacity = 0.8, Color = Colors.Black };
            _hint.Child = _hintText;

            BuildLayers();
            _stage.Children.Add(_cover);
            _stage.Children.Add(Still(_lyric));
            _stage.Children.Add(Still(_clock));
            _root.Children.Add(_stage);
            _root.Children.Add(_info);
            BuildDock();
            BuildPanel();
            _root.Children.Add(_hint);
            Content = _root;

            MouseMove += (_, e) =>
            {
                // окно, появившееся под мышью, шлёт событие и без движения: смотрим, сдвинулась ли она на самом деле
                var at = e.GetPosition(this);
                bool moved = (at - _mouse).Length > 3;
                bool first = _mouse == default;
                _mouse = at;
                if (!moved || first) return;
                if (_saver) { Close(); return; }
                Wake();
            };
            MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { ToggleFull(); return; }
                if (!_full) try { DragMove(); } catch { }
            };
            MouseRightButtonUp += (_, e) => { OpenPanel(_tab == "" ? "styles" : ""); e.Handled = true; };
            MouseWheel += (_, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control) Volume(Math.Sign(e.Delta));
                else Step(e.Delta > 0 ? -1 : 1);
            };
            KeyDown += OnKey;
            SizeChanged += (_, __) => Arrange();
            _idle.Tick += (_, __) => Sleep();
            AudioCapture.I.PartChanged += OnPart;
            _cycle.Tick += (_, __) => { if (S.VizAuto && S.VizAutoWhen == "time") AutoStep(); else _cycle.Stop(); };
            _second.Tick += (_, __) => ShowClock();

            M.Changed += OnTrack;
            M.PlaybackChanged += SyncDock;
            M.Tick += SyncTime;
            M.LyricIndexChanged += UpdateLyric;
            M.LyricsChanged += UpdateLyric;
            AudioService.I.Changed += OnVolume;
            S.PropertyChanged += OnSetting;
            SourceInitialized += (_, __) => Native.Corners(new WindowInteropHelper(this).Handle, true);
            Closed += (_, __) =>
            {
                M.Changed -= OnTrack;
                M.PlaybackChanged -= SyncDock;
                M.Tick -= SyncTime;
                M.LyricIndexChanged -= UpdateLyric;
                M.LyricsChanged -= UpdateLyric;
                AudioService.I.Changed -= OnVolume;
                S.PropertyChanged -= OnSetting;
                AudioCapture.I.PartChanged -= OnPart;
            _cycle.Stop(); _idle.Stop(); _second.Stop();
                SaveBounds();
                Visualizer.ForgetThumbs();
                if (S.LowMemory) Dispatcher.BeginInvoke(new Action(() => MemoryTrim.Now(true)));
            };
            Loaded += (_, __) =>
            {
                Arrange();
                OnTrack();
                SyncDock();
                SyncTime();
                UpdateLyric();
                ShowClock();
                RestartCycle();
                Wake();
            };
        }

        // ------------------------------------------------------------------
        //  Клавиши
        // ------------------------------------------------------------------

        const string Keys = "← → рисунок · ↑ ↓ громкость · , . перемотка · пробел пауза · N P трек · C цвета · R случайный · G рисунки · V раскладка · A автосмена · L текст · K часы · O обложка · S снимок · M без звука · F11 весь экран · Esc выход · J к припеву";

        void OnKey(object s, KeyEventArgs e)
        {
            if (_saver) { e.Handled = true; Close(); return; }
            if (e.OriginalSource is TextBox) { if (e.Key == Key.Escape) { OpenPanel(""); e.Handled = true; } return; }
            switch (e.Key)
            {
                case Key.Left: Step(-1); break;
                case Key.Right: Step(1); break;
                case Key.Up: Volume(1); break;
                case Key.Down: Volume(-1); break;
                case Key.OemComma: M.SeekBy(-10); break;
                case Key.OemPeriod: M.SeekBy(10); break;
                case Key.C: NextPalette(); break;
                case Key.R: RandomStyle(); break;
                case Key.G: case Key.Tab: OpenPanel(_tab == "" ? "styles" : ""); break;
                case Key.B: OpenPanel(_tab == "sound" ? "" : "sound"); break;
                case Key.A: ToggleAuto(); break;
                case Key.L: S.VizLyrics = !S.VizLyrics; break;
                case Key.T: S.VizTrack = !S.VizTrack; break;
                case Key.K: S.VizClock = !S.VizClock; break;
                case Key.O: S.VizCover = !S.VizCover; break;
                case Key.S: Snapshot(); break;
                case Key.V: NextLayout(); break;
                case Key.M: AudioService.I.ToggleMute(); break;
                case Key.Q: CycleQuality(); break;
                case Key.F: case Key.F11: ToggleFull(); break;
                case Key.F1: Flash(Keys, 9); break;
                case Key.Space: M.TogglePlay(); break;
                case Key.J: ToPeak(); break;
                case Key.N: case Key.MediaNextTrack: M.Next(); break;
                case Key.P: case Key.MediaPreviousTrack: M.Prev(); break;
                case Key.Escape: if (_tab != "") OpenPanel(""); else if (_full) ToggleFull(); else Close(); break;
                default: return;
            }
            e.Handled = true;
            Wake();
        }

        // ------------------------------------------------------------------
        //  Рисунок и цвета
        // ------------------------------------------------------------------

        /// <summary>Прошлый рисунок растворяется в новом: снимок старого кадра гаснет поверх.</summary>
        void Dissolve()
        {
            if (!S.VizFade || _viz.ActualWidth < 10 || !IsLoaded) return;
            var bmp = new RenderTargetBitmap(Math.Max(1, (int)_viz.ActualWidth / 2), Math.Max(1, (int)_viz.ActualHeight / 2), 48, 48, PixelFormats.Pbgra32);
            bmp.Render(_viz);
            bmp.Freeze();
            _was.Source = bmp;
            var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(650)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } };
            a.Completed += (_, __) => { if (_was.Source == bmp) _was.Source = null; };
            _was.BeginAnimation(OpacityProperty, a);
        }

        void SetStyle(string key, bool quiet = false)
        {
            if (key != _viz.VisualStyle) Dissolve();
            _viz.VisualStyle = key;
            S.VizWinStyle = key;
            _gallery?.Select(key);
            SyncStyle();
            if (!quiet) Flash(I18n.T(Visualizer.NameOf(key)) + " — " + I18n.T(Visualizer.Styles.First(x => x.Key == key).Desc));
            RestartCycle();
        }

        void Step(int dir, bool quiet = false) => SetStyle(Visualizer.Next(_viz.VisualStyle, dir), quiet);

        void RandomStyle(bool quiet = false)
        {
            var stars = StyleGallery.Stars();
            var pool = Visualizer.Styles.Select(s => s.Key).Where(k => k != _viz.VisualStyle && (stars.Count < 3 || stars.Contains(k))).ToArray();
            SetStyle(pool[_rnd.Next(pool.Length)], quiet);
        }

        void ToPeak() { if (!TrackBook.I.ToPeak()) Flash(I18n.T(TrackBook.I.Parts == null ? "Припев найдётся, когда песня дозвучит" : "Здесь перемотка недоступна")); }

        DateTime _partAt;
        /// <summary>Начался или кончился припев — другой рисунок. Не чаще раза в восемь секунд.</summary>
        void OnPart(int was, int now)
        {
            if (now != MusicEar.Peak && was != MusicEar.Peak) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible || !S.VizAuto || S.VizAutoWhen != "part" || (DateTime.Now - _partAt).TotalSeconds < 8) return;
                _partAt = DateTime.Now;
                AutoStep();
            });
        }

        void AutoStep() { if (S.VizAutoRandom) RandomStyle(true); else Step(1, true); }

        void RestartCycle()
        {
            _cycle.Stop();
            _cycle.Interval = TimeSpan.FromSeconds(Math.Clamp(S.VizAutoSec, 10, 300));
            if (S.VizAuto && S.VizAutoWhen == "time") _cycle.Start();
        }

        void ToggleAuto()
        {
            S.VizAuto = !S.VizAuto;
            Flash(!S.VizAuto ? I18n.T("Автосмена выключена") : S.VizAutoWhen == "track" ? I18n.T("Новый рисунок с каждой песней") : S.VizAutoWhen == "part" ? I18n.T("Рисунок меняется с припевом") : I18n.T("Автосмена рисунков каждые ") + S.VizAutoSec + I18n.T(" с"));
        }

        void SetPalette(string key)
        {
            _viz.Palette = key;
            S.VizWinPalette = key;
        }

        void NextPalette()
        {
            int i = Array.FindIndex(Visualizer.Palettes, p => p.Key == _viz.Palette);
            var p = Visualizer.Palettes[(i + 1) % Visualizer.Palettes.Length];
            SetPalette(p.Key);
            Flash(I18n.T("Палитра: ") + I18n.T(p.Name));
        }

        void ApplyQuality() => _viz.MaxPixels = Math.Clamp(S.VizQuality, 1, 3) switch { 1 => 360 * 200, 2 => 640 * 360, _ => 960 * 540 };

        void CycleQuality()
        {
            S.VizQuality = S.VizQuality % 3 + 1;
            Flash(I18n.T("Качество: ") + I18n.T(S.VizQuality switch { 1 => "экономное", 2 => "обычное", _ => "высокое" }));
        }

        /// <summary>Любая настройка, поменянная кнопкой, клавишей или в панели, доходит сюда и сразу видна.</summary>
        void OnSetting(object s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == null || !e.PropertyName.StartsWith("Viz")) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnSetting(s, e))); return; }
            switch (e.PropertyName)
            {
                case nameof(Settings.VizQuality): ApplyQuality(); break;
                case nameof(Settings.VizWinFps): _viz.Fps = S.VizWinFps; break;
                case nameof(Settings.VizWinStyle): if (_viz.VisualStyle != S.VizWinStyle) SetStyle(S.VizWinStyle, true); break;
                case nameof(Settings.VizWinPalette): if (_viz.Palette != S.VizWinPalette) _viz.Palette = S.VizWinPalette; break;
                case nameof(Settings.VizLyricColor): case nameof(Settings.VizLyricShade): UpdateLyric(); break;
                case nameof(Settings.VizClockPos): case nameof(Settings.VizClockSize): case nameof(Settings.VizClockSec): Arrange(); ShowClock(); break;
                case nameof(Settings.VizCoverShape): case nameof(Settings.VizCoverSize): case nameof(Settings.VizDockPos): case nameof(Settings.VizDockWidth): Arrange(); break;
                case nameof(Settings.VizAuto): case nameof(Settings.VizAutoSec): case nameof(Settings.VizAutoWhen): RestartCycle(); break;
                case nameof(Settings.VizLyrics): case nameof(Settings.VizLyricPos): case nameof(Settings.VizLyricSize): Arrange(); UpdateLyric(); break;
                case nameof(Settings.VizTrack): case nameof(Settings.VizCover): case nameof(Settings.VizDim): case nameof(Settings.VizCoverBack): Arrange(); break;
                case nameof(Settings.VizLayout): Arrange(); UpdateLyric(); break;
                case nameof(Settings.VizDock): FillKeys(); break;
                case nameof(Settings.VizDockLooks): case nameof(Settings.VizDockAlpha): case nameof(Settings.VizDockScale): case nameof(Settings.VizDockTint): case nameof(Settings.VizDockWave): Arrange(); SyncTime(); break;
                case nameof(Settings.VizClock): Arrange(); ShowClock(); break;
                case nameof(Settings.VizTop): Topmost = S.VizTop || _full || _mini; break;
                default: return;
            }
            SyncStyle();
        }

        // ------------------------------------------------------------------
        //  Надписи поверх рисунка
        // ------------------------------------------------------------------

        void OnTrack()
        {
            _title.Text = string.IsNullOrEmpty(M.Title) ? I18n.T("Сейчас ничего не играет") : M.Title;
            _artist.Text = M.Artist;
            if (_artBrush.ImageSource != M.Art) _softBrush.ImageSource = Softened(M.Art);
            _artBrush.ImageSource = M.Art;
            _bigTitle.Text = _title.Text;
            _bigArtist.Text = M.Artist;
            _bigAlbum.Text = M.Album;
            _viz.Tint(Tones.Now);
            if (_gallery != null && _viz.Palette == "art" && _gallery.Cover != Tones.Now.Mark) { _gallery.Cover = Tones.Now.Mark; _gallery.Repaint(); }
            bool fresh = _track != null && _track != M.Key && !string.IsNullOrEmpty(M.Title);
            _track = M.Key;
            if (fresh && S.VizAuto && S.VizAutoWhen == "track") AutoStep();
            if (fresh && S.VizAutoPalette) SetPalette(Visualizer.Palettes[_rnd.Next(Visualizer.Palettes.Length)].Key);
            SyncDock();
            Arrange();
            // новая песня: название показывается само, даже если кнопки спрятаны
            if (fresh && S.VizTrack && !_awake)
            {
                Fade(_info, true);
                UI.After(6000, () => { if (!_awake) Fade(_info, false); });
            }
        }

        void UpdateLyric()
        {
            double size = Math.Clamp(ActualWidth / 30, 15, 46) * Math.Clamp(S.VizLyricSize, 50, 200) / 100;
            _lyric.FontSize = size;
            LyricsAnim.ShowLine(_lyric, S.VizLyrics && !HasWall ? M.CurrentLyric : null, centered: true, color: false);
            _lyric.Foreground = S.VizLyricColor switch
            {
                "cover" => new SolidColorBrush(ColorUtil.Mix(Tones.Now.Mark, Colors.White, 0.45)),
                "custom" => new SolidColorBrush(ColorUtil.Parse(S.VizColorA, Colors.White)),
                _ => Brushes.White,
            };
            // тень под строкой: чем светлее рисунок, тем она нужнее
            _shade.Opacity = Math.Clamp(S.VizLyricShade, 0, 100) / 100.0;
            _shade.Show(S.VizLyrics && !HasWall && !string.IsNullOrEmpty(M.CurrentLyric));
        }

        void ShowClock()
        {
            _second.IsEnabled = S.VizClock;
            _clock.Show(S.VizClock && !_mini);
            _time.Text = DateTime.Now.ToString(S.VizClockSec ? "HH:mm:ss" : "HH:mm");
            _date.Text = DateTime.Now.ToString("dddd, d MMMM", Fmt.Ru);
        }

        void Flash(string text, double seconds = 2.6)
        {
            _hintText.Text = I18n.T(text);
            _hint.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
            {
                KeyFrames =
                {
                    new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(160)),
                    new LinearDoubleKeyFrame(1, TimeSpan.FromSeconds(seconds)),
                    new LinearDoubleKeyFrame(0, TimeSpan.FromSeconds(seconds + 0.45)),
                },
            });
        }

        static void Fade(UIElement e, bool on)
        {
            e.IsHitTestVisible = on;
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 180 : 420)));
        }

        void Wake()
        {
            _idle.Stop();
            _idle.Interval = TimeSpan.FromSeconds(Math.Clamp(S.VizHideSec, 1, 60));
            _idle.Start();
            if (_awake) return;
            _awake = true;
            Cursor = null;
            foreach (var e in Chrome) Fade(e, true);
        }

        void Sleep()
        {
            _idle.Stop();
            if (_tab != "" || Chrome.Any(e => e.IsMouseOver)) { _idle.Start(); return; }
            _awake = false;
            foreach (var e in Chrome) Fade(e, false);
            if (_full) Cursor = Cursors.None;
        }

        // ------------------------------------------------------------------
        //  Окно
        // ------------------------------------------------------------------

        void ToggleFull()
        {
            if (_mini) ToggleMini();
            if (!_full)
            {
                _restore = new Rect(Left, Top, Width, Height);
                var h = new WindowInteropHelper(this).Handle;
                var scr = System.Windows.Forms.Screen.FromHandle(h).Bounds;
                double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
                Native.Corners(h, false);
                (Left, Top, Width, Height) = (scr.Left / k, scr.Top / k, scr.Width / k, scr.Height / k);
                Topmost = true;
                _full = true;
            }
            else
            {
                _full = false;
                Topmost = S.VizTop;
                (Left, Top, Width, Height) = (_restore.Left, _restore.Top, _restore.Width, _restore.Height);
                Native.Corners(new WindowInteropHelper(this).Handle, true);
                Cursor = null;
            }
            Arrange();
        }

        /// <summary>Маленькое окошко в углу поверх всех окон — и обратно.</summary>
        void ToggleMini()
        {
            if (_full) ToggleFull();
            OpenPanel("");
            _mini = !_mini;
            if (_mini)
            {
                _restore = new Rect(Left, Top, Width, Height);
                var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
                double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
                (Width, Height) = (380, 214);
                (Left, Top) = (area.Right / k - Width - 16, area.Bottom / k - Height - 16);
            }
            else (Left, Top, Width, Height) = (_restore.Left, _restore.Top, _restore.Width, _restore.Height);
            Topmost = _mini || S.VizTop;
            Arrange();
        }

        /// <summary>Снимок рисунка без кнопок: в буфер обмена и в «Изображения\N-Island».</summary>
        void Snapshot()
        {
            try
            {
                double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
                var bmp = new RenderTargetBitmap((int)(_stage.ActualWidth * k), (int)(_stage.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
                bmp.Render(_stage);
                bmp.Freeze();
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "N-Island");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "viz-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".png");
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using (var f = File.Create(file)) png.Save(f);
                try { Clipboard.SetImage(bmp); } catch { }   // буфер бывает занят другой программой
                Flash(I18n.T("Снимок скопирован и сохранён: ") + file, 4);
            }
            catch (Exception e) { Log.Info("viz snapshot: " + e.Message); Flash("Не получилось сохранить снимок"); }
        }

        void RestoreBounds0()
        {
            var v = (S.VizBounds ?? "").Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (v.Length == 4 && !v.Any(double.IsNaN))
            {
                var r = new Rect(v[0], v[1], Math.Max(MinWidth, v[2]), Math.Max(MinHeight, v[3]));
                // окно должно попасть хотя бы на один экран
                if (System.Windows.Forms.Screen.AllScreens.Any(s => new Rect(s.WorkingArea.Left, s.WorkingArea.Top, s.WorkingArea.Width, s.WorkingArea.Height).IntersectsWith(r)))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    (Left, Top, Width, Height) = (r.Left, r.Top, r.Width, r.Height);
                    return;
                }
            }
            (Width, Height) = (1040, 620);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        void SaveBounds()
        {
            if (_saver) return;
            var r = _full || _mini ? _restore : new Rect(Left, Top, Width, Height);
            S.VizBounds = string.Join(",", new[] { r.Left, r.Top, r.Width, r.Height }.Select(x => Math.Round(x).ToString(CultureInfo.InvariantCulture)));
        }
    }
}
