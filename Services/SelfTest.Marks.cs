using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Точность пометок: рисуем поверх своего окна и сверяем с настоящими границами кнопки, до пикселя.</summary>
        static int MarksTest(string output)
        {
            var res = Pump(() => Application.Current.Dispatcher.InvokeAsync(() => MarksCheck(output)).Task.Unwrap());
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> MarksCheck(string output)
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) { res.Add((ok ? "ok   " : "BAD  ") + name + (extra == null ? "" : "  ← " + extra)); File.WriteAllLines(output, res); }
            Is("начало", true);
            SlipstreamPill.Wire();
            var b = new Button { Content = "Сохранить", Width = 132, Height = 34, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(150, 130, 0, 0) };
            var c = new Button { Content = "Корзина", Width = 60, Height = 60, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(320, 220, 0, 0) };
            var tall = new Grid { Height = 1500 }; tall.Children.Add(b); tall.Children.Add(c);
            var roll = new ScrollViewer { Content = tall };
            var w = new Window { Title = "Проверка пометок", Width = 520, Height = 420, Left = 40, Top = 60, ShowActivated = false, Topmost = true, Content = roll, Background = Brushes.DimGray };
            w.Show(); await Task.Delay(400); Is("окно", true);
            var h = new WindowInteropHelper(w).Handle; double k = VisualTreeHelper.GetDpi(w).DpiScaleX;
            Rect Real(FrameworkElement e) => new(e.PointToScreen(new Point()), e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight)));
            static System.Drawing.Rectangle Px(Rect r) => System.Drawing.Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));
            static bool Near(double a, double x, double by = 1.01) => Math.Abs(a - x) <= by;
            bool Same(Rect a, Rect x, double by = 1.01) => Near(a.Left, x.Left, by) && Near(a.Top, x.Top, by) && Near(a.Right, x.Right, by) && Near(a.Bottom, x.Bottom, by);
            var root = await Task.Run(() => AutomationElement.FromHandle(h));
            var el = await Task.Run(() => root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Сохранить")));
            var item = new Sight.Item { Id = 1, Name = "Сохранить", Kind = "кнопка", El = el, Box = Px(Real(b)) };
            var seen = await Task.Run(() => Sight.Seen(item));   // не с потока окна: отвечает он сам
            Is("Windows называет те же границы", Same(new Rect(seen.X, seen.Y, seen.Width, seen.Height), Real(b)), seen);
            double o = Math.Round(4 * k);

            async Task<(string Kind, Rect Real, List<(string What, Rect At)> Plan, bool Seen)> Draw(SlipMark m) { Slipstream.Wipe(); await Task.Delay(60); Slipstream.Mark(m); await Task.Delay(520); return SlipstreamPill.TestMarks().LastOrDefault(); }
            SlipMark M(string kind, string text = "", string style = null, bool live = false) => new(Px(Real(b)), kind, text, null, Owner: h, Style: style, Live: live ? () => Sight.Seen(item) : null);
            foreach (var kind in new[] { "box", "circle", "step" })
            {
                var d = await Draw(M(kind)); var want = Real(b); want.Inflate(o, o);
                Is(kind + " ровно вокруг кнопки", Same(d.Real, want), $"надо {want}, вышло {d.Real}");
            }
            {
                var d = await Draw(M("box", "", "marker")); Is("маркер закрашивает ровно кнопку", Same(d.Real, Real(b)), $"{Real(b)} / {d.Real}");
                d = await Draw(M("underline")); var r = Real(b); Is("линия под кнопкой от края до края", Near(d.Real.Left, r.Left) && Near(d.Real.Right, r.Right) && d.Real.Top >= r.Bottom && d.Real.Top <= r.Bottom + 3 * k, d.Real);
                d = await Draw(M("cross")); Is("крестик от угла до угла", Same(d.Real, r), d.Real);
                d = await Draw(M("check")); Is("галочка рядом, а не поверх", !d.Real.IntersectsWith(r), d.Real);
                d = await Draw(M("arrow", "Нажми сюда")); var tip = d.Plan.First(x => x.What == "остриё").At.TopLeft;
                Is("стрелка упирается в середину края", Near(tip.Y, r.Top + r.Height / 2) && Near(tip.X, r.Right + o) || Near(tip.X, r.Left - o) && Near(tip.Y, r.Top + r.Height / 2), tip);
                foreach (var kind in new[] { "box", "arrow", "underline", "circle" }) { d = await Draw(M(kind, "Длинная подпись, которая должна уместиться рядом и ничего не закрыть")); Is(kind + ": подпись не закрывает кнопку", !d.Plan.First(x => x.What == "подпись").At.IntersectsWith(r)); }
                d = await Draw(new SlipMark(Px(Real(b)), "path", "Сюда", To: Px(Real(c)), Owner: h)); tip = d.Plan.First(x => x.What == "остриё").At.TopLeft; var c2 = Real(c); var line = d.Plan.First(x => x.What == "линия").At;
                Is("стрелка между местами не заходит внутрь", !c2.Contains(tip) && !line.IntersectsWith(r) && !line.IntersectsWith(c2) && Rect.Inflate(c2, 12 * k, 12 * k).Contains(tip), tip);
            }
            {
                var d = await Draw(M("box", "Живая", live: true)); var was = d.Real;
                w.Left += 37; w.Top += 21; await Task.Delay(450); d = SlipstreamPill.TestMarks().Last(); var want = Real(b); want.Inflate(o, o);
                Is("окно передвинули — рамка на кнопке", Same(d.Plan.Count > 0 ? new Rect(d.Real.TopLeft, want.Size) : default, want, 1.6), $"надо {want}, вышло {d.Real}");
                roll.ScrollToVerticalOffset(50); await Task.Delay(500); d = SlipstreamPill.TestMarks().Last(); want = Real(b); want.Inflate(o, o);
                Is("прокрутили — рамка поехала следом", Same(d.Real, want, 1.6), $"надо {want}, вышло {d.Real}");
                b.Width = 180; await Task.Delay(500); d = SlipstreamPill.TestMarks().Last(); want = Real(b); want.Inflate(o, o);
                Is("кнопка стала шире — рамка тоже", Same(d.Real, want, 1.6), $"надо {want}, вышло {d.Real}");
                roll.ScrollToVerticalOffset(900); await Task.Delay(600); d = SlipstreamPill.TestMarks().LastOrDefault(); Is("кнопка скрылась — рамка тоже", !d.Seen);
                roll.ScrollToVerticalOffset(0); await Task.Delay(600); d = SlipstreamPill.TestMarks().LastOrDefault(); want = Real(b); want.Inflate(o, o); Is("вернулась — рамка на месте", d.Seen && Same(d.Real, want, 1.6), $"{want} / {d.Real}");
            }
            Slipstream.Wipe(); w.Close();
            return res;
        }
    }
}
