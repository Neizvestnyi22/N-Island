using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Нажимает ли точно тот, кто не видит экрана: кнопки без подписей, одинаковые кнопки, окно-холст без кнопок вовсе.</summary>
        static int PressTest(string output)
        {
            var res = Pump(() => Application.Current.Dispatcher.InvokeAsync(PressCheck).Task.Unwrap());
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        /// <summary>Холст: сам рисует значки и надписи и ничего о них не рассказывает — как игры и часть программ.</summary>
        sealed class Canvas_ : FrameworkElement
        {
            public (string Text, double X, double Y, double Size, bool Icon)[] What;
            public Color Ink;
            protected override void OnRender(DrawingContext d)
            {
                foreach (var (t, x, y, s, icon) in What)
                    d.DrawText(new FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(icon ? "Segoe MDL2 Assets" : "Segoe UI"), s, new SolidColorBrush(Ink), VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
            }
            protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
        }

        static async Task<List<string>> PressCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (extra == null ? "" : "  ← " + extra));
            static async Task<string> Fails(Func<object> f) { try { return "нет отказа: " + await Task.Run(f); } catch (InvalidOperationException e) { return "!" + e.Message; } }
            PcControl.TestOwn = true;
            string hit = "";
            Button Icon(string glyph, string tag, double size)
            {
                var b = new Button { Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size }, Width = size + 18, Height = size + 16, Margin = new Thickness(5), BorderThickness = new Thickness(0) };
                b.Click += (_, __) => hit = tag; return b;
            }
            var kinds = new (string Glyph, string Name)[] { ("\uE721", "поиск"), ("\uE713", "настройки"), ("\uE710", "добавить"), ("\uE74D", "корзина"), ("\uE70F", "изменить"), ("\uE74E", "сохранить"), ("\uE72C", "обновить"), ("\uE720", "микрофон"), ("\uE896", "скачать"), ("\uE711", "закрыть"), ("\uE80F", "домой"), ("\uE8B7", "папка") };

            foreach (var (dark, size) in new[] { (false, 16.0), (true, 14.0), (true, 22.0) })
            {
                var bar = new WrapPanel { Width = 420 };
                foreach (var (g, n) in kinds) { var b = Icon(g, n, size); if (dark) { b.Background = new SolidColorBrush(Color.FromRgb(45, 47, 52)); b.Foreground = Brushes.White; } bar.Children.Add(b); }
                var pan = new StackPanel { Children = { bar } };
                foreach (var who in new[] { "Иван Петров", "Мария Ли", "Олег Сидоренко" })
                {
                    var del = new Button { Content = "Удалить", Margin = new Thickness(60, 3, 0, 3) }; del.Click += (_, __) => hit = "удалить " + who;
                    pan.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = who, Width = 150, Foreground = dark ? Brushes.White : Brushes.Black, VerticalAlignment = VerticalAlignment.Center }, del } });
                }
                var title = $"Проверка нажатий {(dark ? "тёмная" : "светлая")} {size}";
                var w = new Window { Title = title, Width = 460, Height = 330, Left = 50, Top = 60, Topmost = true, ShowActivated = false, Content = pan, Background = dark ? new SolidColorBrush(Color.FromRgb(32, 33, 37)) : Brushes.White };
                w.Show(); await Task.Delay(500);
                var v = await Task.Run(() => Sight.Look(title));
                var got = v.Items.Where(i => i.Hint?.StartsWith("значок") == true).ToList();
                int right = 0; var wrong = new List<string>();
                foreach (var (_, n) in kinds)
                {
                    hit = "";
                    try { await Task.Run(() => Sight.Click(Sight.Exact(n))); } catch (InvalidOperationException e) { wrong.Add(n + ": " + e.Message[..Math.Min(60, e.Message.Length)]); continue; }
                    for (int i = 0; i < 15 && hit == ""; i++) await Task.Delay(30);
                    if (hit == n) right++; else wrong.Add(n + "→" + hit);
                }
                Is($"значки без подписи, {title[18..]}: нажат нужный", right >= 11 && wrong.All(x => !x.Contains('→')), $"{right} из {kinds.Length}, {v.Ms} мс" + (wrong.Count > 0 ? "; " + string.Join("; ", wrong) : ""));
                Is("одинаковые кнопки: переспрашивает, а не жмёт первую", (await Fails(() => Sight.Exact("Удалить"))) is var ask && ask.StartsWith("!Подходит несколько") && ask.Contains("Мария"), ask);
                hit = ""; await Task.Run(() => Sight.Click(Sight.Near("Удалить", "Мария Ли")));
                for (int i = 0; i < 15 && hit == ""; i++) await Task.Delay(30);
                Is("«Удалить» рядом с «Мария Ли»", hit == "удалить Мария Ли", hit);
                Is("чего нет — не жмёт", (await Fails(() => Sight.Exact("оплатить заказ"))).StartsWith("!"));
                if (!dark) Is("для незрячей модели места описаны словами", Sight.Describe(v, places: true) is var d && d.Contains("в строке «Мария Ли»"), d.Split('\n').FirstOrDefault(x => x.Contains("Удалить")));
                w.Close(); await Task.Delay(80);
            }

            // незнакомый значок лучше оставить без имени, чем назвать чужим
            {
                var odd = "\uE774\uE707\uE7C1\uE790\uE945\uEC4F\uE909\uE8D2\uE804\uE706\uE708\uE7F4\uE772\uE8A5\uE9D9\uE7E8";
                var bar = new WrapPanel { Width = 420 }; foreach (var g in odd) bar.Children.Add(Icon(g.ToString(), "", 18));
                var w = new Window { Title = "Проверка чужих значков", Width = 460, Height = 200, Left = 50, Top = 60, Topmost = true, ShowActivated = false, Content = bar, Background = Brushes.White };
                w.Show(); await Task.Delay(400);
                var v = await Task.Run(() => Sight.Look("Проверка чужих значков"));
                var named = v.Items.Where(i => i.Name == "" && !string.IsNullOrEmpty(i.Hint)).Select(i => i.Hint).ToList();
                Is("незнакомым значкам не даёт чужих имён", named.Count <= 1, $"{named.Count} из {odd.Length}: " + string.Join("; ", named));
                w.Close(); await Task.Delay(80);
            }

            foreach (var dark in new[] { true, false })
            {
                var back = dark ? Color.FromRgb(28, 30, 34) : Color.FromRgb(246, 246, 248);
                var art = new Canvas_ { Ink = dark ? Colors.White : Color.FromRgb(30, 30, 30), What = new[] { ("\uE713", 30.0, 30.0, 24.0, true), ("\uE721", 110, 30, 24, true), ("\uE74D", 190, 30, 24, true), ("Начать работу", 40.0, 120.0, 22.0, false), ("Открыть проект", 40, 170, 22, false) } };
                var title = "Проверка холста " + (dark ? "тёмный" : "светлый");
                var w = new Window { Title = title, Width = 420, Height = 300, Left = 60, Top = 80, Topmost = true, ShowActivated = false, Content = art, Background = new SolidColorBrush(back) };
                w.Show(); await Task.Delay(500);
                var v = await Task.Run(() => Sight.Look(title));
                double k = VisualTreeHelper.GetDpi(w).DpiScaleX;
                // мышью в проверке не водим: сверяем, куда пришёлся бы щелчок
                foreach (var (say, n) in new[] { ("настройки", 0), ("поиск", 1), ("корзина", 2), ("начать работу", 3), ("открыть проект", 4) })
                {
                    var (_, x, y, s, icon) = art.What[n]; var at = art.PointToScreen(new Point(x, y));
                    var real = new Rect(at.X, at.Y, s * k * (icon ? 1 : 6), s * k * (icon ? 1 : 1.4));
                    var it = await Task.Run(() => { try { return Sight.Exact(say); } catch (InvalidOperationException) { return null; } });
                    var to = it == null ? new Point() : new Point(it.Box.X + it.Box.Width / 2.0, it.Box.Y + it.Box.Height / 2.0);
                    Is($"холст {(dark ? "тёмный" : "светлый")}: «{say}»", it != null && real.Contains(to), it == null ? "не найдено" : $"{it}, мимо центра на {Math.Abs(to.Y - real.Y - real.Height / 2):0} т.");
                }
                if (dark)
                {
                    var old = await Task.Run(() => Sight.Exact("начать работу"));
                    art.What[3] = ("Стереть всё", 40, 120, 22, false); art.InvalidateVisual(); await Task.Delay(200);
                    Is("надпись сменилась — не нажимает вслепую", (await Fails(() => Sight.Click(old))) is var no && no.Contains("уже другое"), no);
                }
                Is("время взгляда", v.Ms < 2500, v.Ms + " мс");
                w.Close(); await Task.Delay(80);
            }
            return res;
        }
    }
}
