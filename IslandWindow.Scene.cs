using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NIsland.Core;
using NIsland.Services;

namespace NIsland
{
    /// <summary>
    /// Живой фон острова: картинка темы медленно плывёт под стеклом. Двигает её сама система анимаций WPF (без таймера и пересчётов),
    /// а содержимое на это время лежит в кеше видеокарты — кадр складывается из готовых картинок. Свёрнутый остров стоит на месте.
    /// </summary>
    public partial class IslandWindow
    {
        const double SceneW = 1040, SceneH = 270, DriftX = 130, DriftY = 9;
        readonly TranslateTransform _sceneAt = new(), _drift = new();
        readonly ScaleTransform _sceneZoom = new(1, 1);
        AnimationClock[] _driftClocks;
        IDisposable _beatClock;

        DateTime _sceneSeen;
        bool _scene, _drifting;

        string _sceneKey;

        /// <summary>Картина темы, а пока играет музыка и так выбрано — складки в цветах обложки.</summary>
        string SceneNow()
        {
            var m = MediaService.I;
            bool glass = P.Scene?.StartsWith("glass|", StringComparison.Ordinal) == true;
            if (!S.SceneFromArt || !m.IsPlaying || m.Art == null)
                return S.SceneWeather && Rust.On && Services.WeatherService.Cached is { } w ? Sky.Scene(w) : P.Scene;
            static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            var c = m.ArtColor;
            string dark = Hex(Color.FromRgb((byte)(c.R * 0.22), (byte)(c.G * 0.22), (byte)(c.B * 0.26))), mid = Hex(Color.FromRgb((byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.68)));
            if (glass) return $"glass|#07080B,{Hex(c)},{Hex(Color.FromRgb((byte)(255 - (255 - c.R) * 0.45), (byte)(c.G * 0.55 + 60), (byte)(c.B * 0.55 + 50)))},#FFFFFF";
            return Scenery.Of(P.Scene?.Split('|')[0] is { } kind and not "wall" ? kind : "silk", dark, mid, Hex(c));
        }

        /// <summary>Сменился трек или пауза: если картина другая — новая мягко проступает.</summary>
        void ArtScene()
        {
            if (SceneNow() == _sceneKey) return;
            ApplyScene();
            if (_scene) Motion.To(SceneImg, OpacityProperty, 1, 700, Motion.Out, 0.15, 0, () => SceneImg.BeginAnimation(OpacityProperty, null));
        }

        /// <summary>Прогноз обновился: «небо за окном» меняется вместе с ним.</summary>
        void WatchSky() => Services.WeatherService.Updated += () => Dispatcher.BeginInvoke(new Action(() => { if (S.SceneWeather) ArtScene(); }));

        /// <summary>Поставить картинку темы (или убрать, если тема — ровный цвет).</summary>
        void ApplyScene()
        {
            _sceneKey = SceneNow();
            _scene = _sceneKey != null && !S.LiteMode;
            SceneHost.Visibility = _scene ? Visibility.Visible : Visibility.Collapsed;
            SceneImg.Source = _scene ? Scenery.Get(_sceneKey, 832, 216, fadeTop: !Floating) : null;
            if (_scene && SceneImg.RenderTransform is not TransformGroup)
            {
                SceneImg.Width = SceneW;
                SceneImg.Height = SceneH;
                SceneImg.RenderTransform = new TransformGroup { Children = { _drift, _sceneZoom, _sceneAt } };
            }
            PlaceScene();
            RunScene();
        }

        /// <summary>Свёрнутый остров — «капля» той же картины в уменьшении, раскрытый — вся картина, но темнее: на ней текст.</summary>
        void PlaceScene()
        {
            double open = Smooth(_opE);
            bool shade = (_scene || _blur) && S.TextShade > 0;
            Shade.Visibility = shade ? Visibility.Visible : Visibility.Collapsed;
            double small = _scene && !S.SceneCollapsed ? 0 : 1;   // фон только в раскрытом острове
            double text = Smooth(_opA);   // во всплывашке — текст, ему нужна такая же подложка, как в раскрытом
            if (shade) Shade.Opacity = Math.Clamp(S.TextShade, 0, 100) / 100.0 * Math.Max(text * 0.92, 0.55 * small + (1 - 0.55 * small) * open) * (_scene ? _sceneKey.StartsWith("glass|", StringComparison.Ordinal) ? 0.76 : 1 : 0.7);
            if (!_scene) return;
            // картина всегда шире острова с запасом на течение
            double full = Math.Max(Math.Max(1, (_w + 8) / (SceneW - 2 * DriftX)), (_h + 4) / (SceneH - 2 * DriftY)), zoom = 0.44 + (full - 0.44) * open;
            _sceneZoom.ScaleX = _sceneZoom.ScaleY = zoom;
            _sceneAt.X = (_w - SceneW * zoom) / 2;
            _sceneAt.Y = (_h - SceneH * zoom) / 2;
            double light = Math.Clamp(S.SceneLight, 15, 100) / 100.0;
            SceneHost.Opacity = Math.Clamp(0.8 * small + (light - 0.8 * small) * open, 0, 1) * Math.Clamp(_bgA, 0, 1);
        }

        /// <summary>Плыть или стоять: зависит от того, раскрыт ли остров, и от настройки.</summary>
        void RunScene()
        {
            bool open = _mode == Mode.Expanded;
            if (!open || Island.IsMouseOver || !_drifting && _sceneSeen == default) _sceneSeen = DateTime.Now;
            // закреплённый остров, на который полминуты никто не наводит мышь, не тратит кадры зря
            bool watched = !open || (DateTime.Now - _sceneSeen).TotalSeconds < 30;
            bool move = watched && _scene && Motion.On && !_hiddenFs && !Modes.Hidden && (open ? S.SceneMotion != "off" : S.SceneMotion == "always" && S.SceneCollapsed);
            if (move != _drifting)
            {
                _drifting = move;
                if (move && _driftClocks == null)
                {
                    AnimationClock Flow(DependencyProperty p, double by, double sec)
                    {
                        var a = new DoubleAnimation(-by, by, TimeSpan.FromSeconds(sec)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                        Timeline.SetDesiredFrameRate(a, 30);
                        var c = a.CreateClock();
                        _drift.ApplyAnimationClock(p, c);
                        return c;
                    }
                    _driftClocks = new[] { Flow(TranslateTransform.XProperty, DriftX, 24), Flow(TranslateTransform.YProperty, DriftY, 15) };
                }
                if (_driftClocks != null) foreach (var c in _driftClocks) { if (move) c.Controller.Resume(); else c.Controller.Pause(); }
                // пока фон движется, страница рисуется один раз и потом только накладывается сверху
                ExpandedView.CacheMode = move && open ? new BitmapCache(_dpi) { SnapsToDevicePixels = true } : null;
            }
            bool beat = move && open && S.ThemeBeat;
            if (beat && _beatClock == null) _beatClock = FrameClock.Add(BeatFrame, 10);
            if (!beat && _beatClock != null) { _beatClock.Dispose(); _beatClock = null; SceneImg.BeginAnimation(OpacityProperty, null); }
        }

        int _beatsSeen;

        /// <summary>На ударе музыки картина вспыхивает и плавно гаснет. Звук здесь не слушаем: берём удары, если их и так считает визуализатор.</summary>
        void BeatFrame(double dt)
        {
            var a = AudioCapture.I;
            if (!a.Running || a.Beats == _beatsSeen || !MediaService.I.IsPlaying) return;
            _beatsSeen = a.Beats;
            var flash = new DoubleAnimation(1, 0.72, TimeSpan.FromMilliseconds(420)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            Timeline.SetDesiredFrameRate(flash, 30);
            SceneImg.BeginAnimation(OpacityProperty, flash);
        }
    }
}
