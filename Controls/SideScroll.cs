using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Controls
{
    /// <summary>Списки, которые крутятся вверх-вниз: пока внизу или вверху есть ещё строки, край мягко растворяется, а не режет текст.</summary>
    public static class SoftEdges
    {
        const double Fade = 16;

        static readonly DependencyProperty MaskProperty = DependencyProperty.RegisterAttached("Mask", typeof(LinearGradientBrush), typeof(SoftEdges));

        /// <summary>Подключить ко всем прокруткам внутри страницы.</summary>
        public static void Attach(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = VisualTreeHelper.GetChild(root, i);
                if (c is System.Windows.Controls.Primitives.TextBoxBase) continue;
                if (c is ScrollViewer v and not SideScroll && v.VerticalScrollBarVisibility is ScrollBarVisibility.Auto or ScrollBarVisibility.Hidden && v.GetValue(MaskProperty) == null)
                {
                    var stops = new GradientStopCollection { new(Colors.Black, 0), new(Colors.Black, 0), new(Colors.Black, 1), new(Colors.Black, 1) };
                    v.SetValue(MaskProperty, new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1)) { MappingMode = BrushMappingMode.Absolute });
                    v.ScrollChanged += (_, __) => Paint(v);
                    v.SizeChanged += (_, __) => Paint(v);
                    Paint(v);
                }
                Attach(c);
            }
        }

        static void Paint(ScrollViewer v)
        {
            if (v.ScrollableHeight < 1 || v.ActualHeight < 40) { v.OpacityMask = null; return; }
            var mask = (LinearGradientBrush)v.GetValue(MaskProperty);
            double k = Fade / v.ActualHeight;
            byte Dim(double hidden) => (byte)(255 - 255 * Math.Clamp(hidden / Fade, 0, 1));
            mask.EndPoint = new Point(0, v.ActualHeight);
            var s = mask.GradientStops;
            (s[1].Offset, s[2].Offset) = (k, 1 - k);
            s[0].Color = Color.FromArgb(Dim(v.VerticalOffset), 0, 0, 0);
            s[3].Color = Color.FromArgb(Dim(v.ScrollableHeight - v.VerticalOffset), 0, 0, 0);
            v.OpacityMask = mask;
        }
    }

    /// <summary>
    /// Полоса, которая не помещается по ширине: крутится колесом, тянется мышью или пальцем, края растворяются — видно, что там есть ещё.
    /// Когда всё помещается, ведёт себя как обычный контейнер, а колесо отдаёт тому, что под ней.
    /// </summary>
    public sealed class SideScroll : ScrollViewer
    {
        const double Fade = 26;

        static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(SideScroll),
            new PropertyMetadata(0.0, (d, e) => ((SideScroll)d).ScrollToHorizontalOffset((double)e.NewValue)));

        readonly double _room;
        readonly GradientStop _a = new(Colors.Black, 0), _b = new(Colors.Black, 0), _c = new(Colors.Black, 1), _d = new(Colors.Black, 1);
        LinearGradientBrush _mask;
        double _goal, _grab, _from;
        bool _down, _drag;

        /// <param name="room">Запас по краям, который не считается содержимым (стеклянная капля выходит за полосу).</param>
        public SideScroll(UIElement content, double room = 0)
        {
            _room = room;
            Content = content;
            Focusable = false;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            PanningMode = PanningMode.HorizontalOnly;
            ScrollChanged += (_, __) => Edges();
            SizeChanged += (_, __) => Edges();
        }

        public bool Long => ScrollableWidth > 1;

        /// <summary>Плавно прокрутить к месту x.</summary>
        public void Go(double x, bool slide = true)
        {
            x = _goal = Math.Clamp(x, 0, ScrollableWidth);
            if (!slide || !Motion.On || !IsVisible) { BeginAnimation(AtProperty, null); SetValue(AtProperty, x); ScrollToHorizontalOffset(x); return; }
            Motion.To(this, AtProperty, x, 320, Motion.Out, from: HorizontalOffset);
        }

        /// <summary>Показать элемент целиком и чуть-чуть соседей, чтобы было куда идти дальше.</summary>
        public void Reveal(FrameworkElement e, bool slide = true)
        {
            if (e == null || !Long || Content is not UIElement all || !all.IsAncestorOf(e)) return;
            double left = e.TranslatePoint(new Point(), all).X, right = left + e.ActualWidth, side = Math.Min(44, (ViewportWidth - e.ActualWidth) / 2);
            double at = HorizontalOffset, to = left - side < at ? left - side : right + side > at + ViewportWidth ? right + side - ViewportWidth : at;
            if (Math.Abs(to - at) > 0.5) Go(to, slide);
        }

        void Edges()
        {
            if (!Long) { OpacityMask = null; return; }
            double w = Math.Max(1, ActualWidth), k = Math.Min(Fade, w / 4) / w, r = _room / w;
            byte Dim(double hidden) => (byte)(255 - 255 * Math.Clamp(hidden / Fade, 0, 1));
            (_a.Offset, _b.Offset, _c.Offset, _d.Offset) = (r, r + k, 1 - r - k, 1 - r);
            _a.Color = Color.FromArgb(Dim(HorizontalOffset), 0, 0, 0);
            _d.Color = Color.FromArgb(Dim(ScrollableWidth - HorizontalOffset), 0, 0, 0);
            // считаем от самой полосы: стеклянная капля при движении выходит за её края и сбила бы относительные доли
            _mask ??= new LinearGradientBrush(new GradientStopCollection { _a, _b, _c, _d }, new Point(0, 0), new Point(1, 0)) { MappingMode = BrushMappingMode.Absolute };
            _mask.EndPoint = new Point(w, 0);
            OpacityMask = _mask;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (!Long) return;   // пусть крутится то, что снаружи
            e.Handled = true;
            double at = Math.Abs(_goal - HorizontalOffset) < 400 ? _goal : HorizontalOffset;
            Go(at - Math.Sign(e.Delta) * Math.Max(72, ViewportWidth * 0.3));
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            (_down, _drag, _grab, _from) = (Long, false, e.GetPosition(this).X, HorizontalOffset);
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            base.OnPreviewMouseMove(e);
            if (!_down) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _down = false; return; }
            double by = e.GetPosition(this).X - _grab;
            if (!_drag)
            {
                if (Math.Abs(by) < 6) return;
                _drag = true;
                CaptureMouse();
            }
            Go(_from - by, false);
            e.Handled = true;
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonUp(e);
            _down = false;
            if (!_drag) return;
            _drag = false;
            ReleaseMouseCapture();
            e.Handled = true;   // тянули, а не нажимали
        }
    }
}
