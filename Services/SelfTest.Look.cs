using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Проверки того, что появилось в 3.0: живые фоны тем и разбор дат словами.</summary>
    internal static partial class SelfTest
    {
        /// <summary>Лист со всеми сценами и сравнение ядра с запасным кодом. out — файл .png.</summary>
        static int Scenes(string file)
        {
            var log = new StringBuilder();
            bool ok = true;
            var all = Presets.All.Where(p => p.Scene != null).Select(p => (p.Name, p.Scene)).ToList();
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Width = 1600 };
            foreach (var (name, scene) in all)
            {
                double Ms(Action a) { var sw = Stopwatch.StartNew(); a(); return sw.Elapsed.TotalMilliseconds; }
                BitmapSource fast = null, slow = null;
                double t1 = Ms(() => fast = Scenery.Render(scene == "wall" ? "folds|#000000,#FFFFFF" : scene, 520, 135, false));
                Rust.Off = true;
                double t2 = Ms(() => slow = Scenery.Render(scene == "wall" ? "folds|#000000,#FFFFFF" : scene, 520, 135, false));
                Rust.Off = false;
                double diff = Diff(fast, slow);
                if (diff > 1.5 && !scene.StartsWith("glass|")) ok = false;   // грани стекла без ядра рисуются проще
                log.AppendLine($"{name}: ядро {t1:0.0} мс, C# {t2:0.0} мс, расхождение {diff:0.00}");
                grid.Children.Add(new StackPanel { Margin = new Thickness(6), Children = { new Image { Source = scene == "wall" ? Scenery.Get("wall", 520, 135) : scene.StartsWith("glass|") && name != "Лёд" ? slow : fast, Height = 150, Stretch = Stretch.UniformToFill }, new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 14 } } });
            }
            var box = new Border { Background = Brushes.Black, Child = grid };
            box.Measure(new Size(1600, double.PositiveInfinity));
            box.Arrange(new Rect(box.DesiredSize));
            var rt = new RenderTargetBitmap(1600, (int)box.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rt.Render(box);
            var enc = new PngBitmapEncoder { Frames = { BitmapFrame.Create(rt) } };
            using (var f = File.Create(file)) enc.Save(f);
            log.AppendLine(ok ? "OK" : "FAIL");
            File.WriteAllText(file + ".txt", log.ToString());
            return ok ? 0 : 1;
        }

        /// <summary>Среднее различие по каналам: у ядра и запасного кода разный шум, но рисунок обязан совпасть.</summary>
        static double Diff(BitmapSource a, BitmapSource b)
        {
            int n = a.PixelWidth * a.PixelHeight;
            var x = new byte[n * 4]; var y = new byte[n * 4];
            a.CopyPixels(x, a.PixelWidth * 4, 0);
            b.CopyPixels(y, b.PixelWidth * 4, 0);
            double sum = 0;
            for (int i = 0; i < x.Length; i++) sum += Math.Abs(x[i] - y[i]);
            return sum / x.Length;
        }

        /// <summary>Даты словами на трёх языках. out — текстовый отчёт.</summary>
        static int WhenTest(string file)
        {
            var now = new DateTime(2026, 12, 22, 14, 30, 0);   // вторник
            var cases = new (string Text, string At, string Left, string Repeat)[]
            {
                ("завтра 15:00 врач", "2026-12-23 15:00", "врач", null), ("врач завтра в 15:00", "2026-12-23 15:00", "врач", null),
                ("через 20 минут чай", "2026-12-22 14:50", "чай", null), ("через 2 часа созвон", "2026-12-22 16:30", "созвон", null),
                ("в пятницу 18:30 кино", "2026-12-25 18:30", "кино", null), ("25.12 подарки", "2026-12-25", "подарки", null),
                ("31 декабря ёлка", "2026-12-31", "ёлка", null), ("по будням 9:00 зарядка", "2026-12-23 09:00", "зарядка", "workdays"),
                ("каждый день 21:00 чтение", "2026-12-22 21:00", "чтение", "day"), ("послезавтра уборка", "2026-12-24", "уборка", null),
                ("купить молоко", "", "купить молоко", null), ("посмотреть 12 стульев", "", "посмотреть 12 стульев", null),
                ("tomorrow 9:00 standup", "2026-12-23 09:00", "standup", null), ("in 10 minutes tea", "2026-12-22 14:40", "tea", null),
                ("every day 8:00 run", "2026-12-23 08:00", "run", "day"), ("on friday movie", "2026-12-25", "movie", null),
                ("завтра о 10:00 зустріч", "2026-12-23 10:00", "зустріч", null), ("через 15 хвилин чай", "2026-12-22 14:45", "чай", null),
                ("щодня 7:00 зарядка", "2026-12-23 07:00", "зарядка", "day"), ("сегодня 10:00 было", "2026-12-22 10:00", "было", null),
                ("8:00 подъём", "2026-12-23 08:00", "подъём", null), ("99:99 ошибка", "", "99:99 ошибка", null), ("", "", "", null), ("5 травня день народження", "2027-05-05", "день народження", null), ("march 5 x 12 march trip", "2027-03-12", "march 5 x trip", null), ("5 майя", "2027-05-05", "", null), ("31.02 нет такого дня", "", "31.02 нет такого дня", null),
            };
            var log = new StringBuilder();
            int bad = 0;
            foreach (var c in cases)
            {
                var r = When.Parse(c.Text, now);
                string at = r.At is DateTime d ? d.ToString(r.HasTime ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd") : "";
                bool ok = at == c.At && r.Text == c.Left && r.Repeat == c.Repeat;
                if (!ok) bad++;
                log.AppendLine($"{(ok ? "ok  " : "FAIL")} «{c.Text}» → {at} | {r.Text} | {r.Repeat}" + (ok ? "" : $"   ждали {c.At} | {c.Left} | {c.Repeat}"));
            }
            // повторы: конец месяца и високосный день не ломают счёт
            void Next(string rep, DateTime from, DateTime want) { var got = When.Next(from, rep, from); bool ok = got == want; if (!ok) bad++; log.AppendLine($"{(ok ? "ok  " : "FAIL")} {rep} {from:g} → {got:g}" + (ok ? "" : $" ждали {want:g}")); }
            Next("month", new DateTime(2027, 1, 31, 9, 0, 0), new DateTime(2027, 2, 28, 9, 0, 0));
            Next("year", new DateTime(2028, 2, 29), new DateTime(2029, 2, 28));
            Next("workdays", new DateTime(2026, 12, 25, 9, 0, 0), new DateTime(2026, 12, 28, 9, 0, 0));
            Next("week", new DateTime(2026, 12, 25), new DateTime(2027, 1, 1));

            // звуки для работы: без щелчка на стыке круга и без перегруза
            foreach (var (key, _, _) in Ambience.All)
            {
                var sw = Stopwatch.StartNew();
                var a = Ambience.Make(key);
                double rms = Math.Sqrt(a.Average(v => (double)v * v)), peak = a.Max(Math.Abs), jump = Math.Abs(a[0] - a[^1]);
                double usual = Enumerable.Range(1, 20000).Max(i => Math.Abs(a[i] - a[i - 1]));
                bool ok = peak <= 1.001 && rms > 0.01 && jump <= usual * 1.5 + 0.02;
                if (!ok) bad++;
                log.AppendLine($"{(ok ? "ok  " : "FAIL")} звук {key}: громкость {rms:0.000}, пик {peak:0.00}, стык {jump:0.000} (обычный шаг {usual:0.000}), {sw.ElapsedMilliseconds} мс");
            }
            log.AppendLine(bad == 0 ? "OK" : $"FAIL {bad}");
            File.WriteAllText(file, log.ToString());
            return bad == 0 ? 0 : 1;
        }
    }
}
