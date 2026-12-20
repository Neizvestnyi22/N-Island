using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;

namespace NIsland.Core
{
    /// <summary>
    /// Счётчики кадровых циклов для поиска подтормаживаний: NISLAND_PERF=1 → раз в 10 с в журнал
    /// «сколько раз сработал каждый цикл». Без переменной — пустые вызовы, ничего не считается.
    /// </summary>
    public static class Perf
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("NISLAND_PERF") == "1";
        static readonly ConcurrentDictionary<string, int> Hits = new();
        static Timer _t;

        static readonly ConcurrentDictionary<string, long> Ticks = new();
        public static long Now => On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        /// <summary>Сколько времени ушло на участок: в журнале — миллисекунды за 10 секунд.</summary>
        public static void Time(string what, long from)
        {
            if (!On) return;
            long t = System.Diagnostics.Stopwatch.GetTimestamp() - from;
            Ticks.AddOrUpdate(what, t, (_, v) => v + t);
        }

        /// <summary>Кто и сколько занимает поток окон: имя обработчика → миллисекунды за 10 секунд.</summary>
        public static void Watch(System.Windows.Threading.Dispatcher d)
        {
            if (!On) return;
            var field = typeof(System.Windows.Threading.DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var args = typeof(System.Windows.Threading.DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var began = new System.Collections.Generic.Stack<long>();
            string Name(System.Windows.Threading.DispatcherOperation op)
            {
                var m = field?.GetValue(op) as Delegate;
                // у таймера сам обработчик лежит в событии Tick
                var timer = m?.Target as System.Windows.Threading.DispatcherTimer ?? args?.GetValue(op) as System.Windows.Threading.DispatcherTimer;
                if (timer != null && typeof(System.Windows.Threading.DispatcherTimer).GetField("Tick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(timer) is Delegate tick) m = tick;
                return m == null ? "?" : m.Method.DeclaringType?.Name + "." + m.Method.Name;
            }
            d.Hooks.OperationStarted += (_, e) => began.Push(System.Diagnostics.Stopwatch.GetTimestamp());
            d.Hooks.OperationCompleted += (_, e) => { if (began.Count > 0) Time("ui:" + Name(e.Operation), began.Pop()); Hit("ui"); };
            d.Hooks.OperationAborted += (_, e) => { };
        }

        public static void Hit(string what)
        {
            if (!On) return;
            Hits.AddOrUpdate(what, 1, (_, v) => v + 1);
            _t ??= new Timer(_ =>
            {
                var snap = Hits.ToArray();
                Hits.Clear();
                if (Ticks.ToArray() is { Length: > 0 } took)
                {
                    Ticks.Clear();
                    Log.Info("PERF ms: " + string.Join(", ", took.OrderByDescending(k => k.Value).Take(24).Select(k => $"{k.Key}={k.Value * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0}")));
                }
                Log.Info("PERF 10s: " + string.Join(", ", snap.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(ScanAnimations));
            }, null, 10000, 10000);
        }

        /// <summary>Какие элементы в окнах сейчас под анимацией (бесконечная анимация = постоянная перерисовка).</summary>
        static void ScanAnimations()
        {
            foreach (System.Windows.Window w in System.Windows.Application.Current.Windows)
            {
                var found = new System.Collections.Generic.List<string>();
                void Walk(System.Windows.DependencyObject d, int depth)
                {
                    if (d is System.Windows.UIElement u && u.HasAnimatedProperties && u.IsVisible)
                        found.Add(u.GetType().Name + (u is System.Windows.FrameworkElement fe && fe.Name != "" ? "#" + fe.Name : "") + "@" + depth);
                    int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
                    for (int i = 0; i < n; i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(d, i), depth + 1);
                }
                try { Walk(w, 0); } catch { }
                if (found.Count > 0) Log.Info($"PERF anim [{w.GetType().Name} {w.Title}]: " + string.Join(", ", found.Take(25)) + (found.Count > 25 ? $" …+{found.Count - 25}" : ""));
            }
        }
    }
}
