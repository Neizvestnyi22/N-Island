using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NIsland.Pages;

namespace NIsland.Controls
{
    /// <summary>Большая обложка: скруглённая, квадратная, круглая или пластинкой, которая крутится, пока играет музыка.</summary>
    public sealed class CoverArt : Grid
    {
        readonly ImageBrush _brush;
        readonly RotateTransform _turn = new();
        AnimationClock _spin;
        readonly Grid _still = new();
        string _shape;
        double _side;
        bool _playing;

        public CoverArt(ImageBrush brush)
        {
            _brush = brush;
            IsHitTestVisible = false;
            // неподвижная часть с тенью рисуется один раз, крутится только наклейка
            _still.CacheMode = new BitmapCache(1.5);
            Unloaded += (_, __) => Spin(false);
        }

        public void Set(string shape, double side, bool playing)
        {
            side = Math.Round(side);
            if (shape != _shape || side != _side) Build(shape, side);
            if (playing != _playing || _spin == null && shape == "vinyl") { _playing = playing; Spin(shape == "vinyl"); }
        }

        void Build(string shape, double side)
        {
            (_shape, _side, Width, Height) = (shape, side, side, side);
            Children.Clear();
            _still.Children.Clear();
            Children.Add(_still);
            static System.Windows.Media.Effects.Effect Shadow() => new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 50, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black };
            if (shape != "vinyl")
            {
                Spin(false);
                double r = shape switch { "square" => 0, "circle" => side / 2, _ => side * 0.09 };
                _still.Children.Add(new Border { CornerRadius = new CornerRadius(r), Background = _brush, Effect = Shadow() });
                return;
            }
            _still.Children.Add(new Ellipse { Fill = UI.Hex("#FF0D0D10"), Effect = Shadow() });
            // дорожки и два блика, как на настоящем виниле
            for (double k = 0.58; k < 0.98; k += 0.05)
                _still.Children.Add(new Ellipse { Width = side * k, Height = side * k, Stroke = UI.Hex("#16FFFFFF"), StrokeThickness = 1 });
            foreach (double turn in new[] { -32.0, 148 })
                _still.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 0,0 L 1,0.14 A 1,1 0 0 0 1,-0.14 Z"), Fill = UI.Hex("#1CFFFFFF"), Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = new TransformGroup { Children = { new ScaleTransform(side * 0.49, side * 0.49), new RotateTransform(turn), new TranslateTransform(side / 2, side / 2) } },
                });
            Children.Add(new Ellipse { Width = side * 0.54, Height = side * 0.54, Fill = _brush, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _turn });
            Children.Add(new Ellipse { Width = side * 0.035, Height = side * 0.035, Fill = UI.Hex("#FF0D0D10") });
        }

        void Spin(bool on)
        {
            if (!on) { _turn.ApplyAnimationClock(RotateTransform.AngleProperty, null); _spin = null; _turn.Angle = 0; return; }
            if (_spin == null)
            {
                _spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(9)) { RepeatBehavior = RepeatBehavior.Forever }.CreateClock();
                _turn.ApplyAnimationClock(RotateTransform.AngleProperty, _spin);
            }
            if (_playing) _spin.Controller.Resume(); else _spin.Controller.Pause();
        }
    }
}
