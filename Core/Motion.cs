using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NIsland.Core
{
    /// <summary>
    /// Пружина для анимаций WPF. Damping — доля критического затухания: 1 — без отскока, 0,7 — заметный мягкий отскок (как в iOS).
    /// Считается по формуле, без покадрового кода: движок WPF сам берёт значение в нужный момент.
    /// </summary>
    public sealed class SpringEase : EasingFunctionBase
    {
        public static readonly DependencyProperty DampingProperty =
            DependencyProperty.Register(nameof(Damping), typeof(double), typeof(SpringEase), new PropertyMetadata(0.72));

        public double Damping { get => (double)GetValue(DampingProperty); set => SetValue(DampingProperty, value); }

        // формула уже описывает разгон и остановку целиком, поэтому «разворот» EaseOut не нужен
        public SpringEase() => EasingMode = EasingMode.EaseIn;

        protected override double EaseInCore(double t) => At(t, Damping);

        /// <summary>Доля пройденного пути в момент t (0…1).</summary>
        public static double At(double t, double damping)
        {
            if (t >= 1) return 1;
            double z = Math.Clamp(damping, 0.2, 0.999), decay = 6.4 * t;      // к концу отведённого времени остаётся меньше 0,2 % пути
            double root = Math.Sqrt(1 - z * z), turn = decay / z * root;
            return 1 - Math.Exp(-decay) * (Math.Cos(turn) + z / root * Math.Sin(turn));
        }

        protected override Freezable CreateInstanceCore() => new SpringEase();
    }

    /// <summary>Все анимации интерфейса в одном месте: одна скорость, одна пружина, один выключатель.</summary>
    public static class Motion
    {
        static Settings S => Store.Settings;

        /// <summary>Анимации включены («Лёгкий режим» и настройка «Анимации: нет» их убирают).</summary>
        public static bool On => !S.LiteMode && S.Motion != "off";
        /// <summary>Полный набор: появление по очереди, отскоки. «Спокойные» — только проявление и скольжение.</summary>
        public static bool Full => On && S.Motion == "full";

        static double Pace => S.AnimSpeed switch { "fast" => 0.72, "smooth" => 1.3, _ => 1 };

        static readonly IEasingFunction Bouncy = Frozen(new SpringEase { Damping = 0.66 }), Calm = Frozen(new SpringEase { Damping = 0.9 });
        public static readonly IEasingFunction Out = Frozen(new QuinticEase { EasingMode = EasingMode.EaseOut });
        public static IEasingFunction Spring => S.Motion == "full" ? Bouncy : Calm;

        static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

        /// <summary>
        /// Потолок частоты — 60 кадров в секунду. На мониторах 120–165 Гц WPF иначе считает вдвое больше кадров,
        /// а в коротких движениях интерфейса разницы не видно.
        /// </summary>
        public static void Limit() =>
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(S.LiteMode ? 30 : 60));

        /// <summary>Довести свойство до значения. С выключенными анимациями — сразу.</summary>
        public static void To(DependencyObject el, DependencyProperty prop, double to, int ms = 420, IEasingFunction ease = null, double? from = null, int delay = 0, Action done = null)
        {
            var target = (IAnimatable)el;
            if (!On)
            {
                target.BeginAnimation(prop, null);
                el.SetValue(prop, to);
                done?.Invoke();
                return;
            }
            var a = new DoubleAnimation { To = to, From = from, Duration = Time(ms), EasingFunction = ease ?? Spring };
            if (delay > 0) a.BeginTime = Time(delay).TimeSpan;
            if (done != null) a.Completed += (_, __) => done();
            target.BeginAnimation(prop, a);
        }

        internal static Duration Time(int ms) => TimeSpan.FromMilliseconds(ms * Pace);

        /// <summary>Въехать на своё место: сдвиг и проявление. Своих прозрачности и положения элемент не теряет.</summary>
        public static void Enter(UIElement el, double dx, double dy, int ms = 460, int delay = 0)
        {
            if (!On || el == null) return;
            // у элемента свой сдвиг или масштаб — его не трогаем, только проявляем
            if (el.RenderTransform == Transform.Identity || el.RenderTransform is TranslateTransform)
            {
                if (el.RenderTransform is not TranslateTransform { IsFrozen: false } shift) el.RenderTransform = shift = new TranslateTransform();
                if (dx != 0) shift.BeginAnimation(TranslateTransform.XProperty, Back(dx, ms, delay, Spring));
                if (dy != 0) shift.BeginAnimation(TranslateTransform.YProperty, Back(dy, ms, delay, Spring));
            }
            el.BeginAnimation(UIElement.OpacityProperty, Back(0, ms * 2 / 3, delay, Out));
        }

        /// <summary>Анимация «откуда-то → обратно к собственному значению»; после неё на элементе ничего не остаётся.</summary>
        static DoubleAnimation Back(double from, int ms, int delay, IEasingFunction ease)
        {
            var a = new DoubleAnimation { From = from, Duration = Time(ms), EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            if (delay > 0) { a.BeginTime = Time(delay).TimeSpan; }
            return a;
        }

        /// <summary>Содержимое появляется по очереди, сверху вниз. Больше десятка элементов не ждём — остальные идут вместе с последним.</summary>
        public static void Cascade(DependencyObject root, double dx = 0, double dy = 10, int step = 26)
        {
            if (!Full) return;
            var panel = root as Panel;
            for (var d = root; panel == null || panel.Children.Count < 2;)
            {
                d = d is Decorator dec ? dec.Child : d is ContentControl cc ? cc.Content as DependencyObject : d is Panel { Children.Count: 1 } p ? p.Children[0] : null;
                if (d == null) return;
                panel = d as Panel;
            }
            int i = 0;
            foreach (var el in panel.Children.OfType<UIElement>().Where(e => e.Visibility == Visibility.Visible))
                Enter(el, dx, dy, 460, Math.Min(i++, 9) * step);
        }

        /// <summary>Короткий пружинный «толчок»: счётчик вырос, сердечко нажали, задача выполнена.</summary>
        public static void Pop(UIElement el, double peak = 1.18)
        {
            if (!Full || el == null) return;
            if (el.RenderTransform is not ScaleTransform { IsFrozen: false } s)
            {
                if (el.RenderTransform != Transform.Identity && el.RenderTransform is not ScaleTransform) return;
                el.RenderTransform = s = new ScaleTransform();
                el.RenderTransformOrigin = new Point(0.5, 0.5);
            }
            s.BeginAnimation(ScaleTransform.ScaleXProperty, Back(peak, 520, 0, Bouncy));
            s.BeginAnimation(ScaleTransform.ScaleYProperty, Back(peak, 520, 0, Bouncy));
        }

        /// <summary>Сменить текст: новое значение мягко всплывает на месте старого. Тот же текст — ничего не делаем.</summary>
        public static void Text(TextBlock t, string text)
        {
            if (t.Text == text) return;
            bool first = string.IsNullOrEmpty(t.Text);
            t.Text = text;
            if (!first && Full && t.IsVisible) Enter(t, 0, 5, 340);
        }
    }
}
