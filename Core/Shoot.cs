using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NIsland.Core
{
    /// <summary>
    /// Съёмка интерфейса для проверки: NISLAND_SHOOT=папка снимает все разделы настроек, центра и страницы чёлки
    /// целиком (со всей прокруткой) и закрывает программу. Работает только со своей папкой данных (NISLAND_DATA).
    /// NISLAND_SHOOT_WHAT = settings | center | island, NISLAND_SHOOT_ONLY = ключи через запятую.
    /// </summary>
    static class Shoot
    {
        static string Env(string n) => Environment.GetEnvironmentVariable(n) ?? "";

        public static bool Asked => Env("NISLAND_SHOOT") != "" && Env("NISLAND_DATA") != "";

        public static async void Run()
        {
            string dir = Env("NISLAND_SHOOT");
            try
            {
                Directory.CreateDirectory(dir);
                var only = Env("NISLAND_SHOOT_ONLY").Split(',', StringSplitOptions.RemoveEmptyEntries);
                // «0/2» — первая половина страниц: две программы снимают их вдвое быстрее
                var half = Env("NISLAND_SHOOT_PART").Split('/');
                int part = half.Length == 2 ? int.Parse(half[0]) : 0, parts = half.Length == 2 ? int.Parse(half[1]) : 1, n = 0;
                bool Mine(string key) => (only.Length == 0 || only.Contains(key)) && n++ % parts == part;
                await Task.Delay(1500);
                if (Env("NISLAND_SHOOT_WHAT") == "island")
                {
                    foreach (var (key, _, on) in App.Island.PageList())
                    {
                        if (!on || !Mine(key)) continue;
                        App.Island.Expand(key, true);
                        await Task.Delay(1200);
                        Save(App.Island.Island, Colors.Transparent, Path.Combine(dir, "p-" + key + ".png"));
                    }
                }
                else
                {
                    bool center = Env("NISLAND_SHOOT_WHAT") == "center";
                    var w = new SettingsWindow(center) { ShowActivated = false };
                    w.Show();
                    foreach (var key in w.SectionKeys)
                    {
                        if (!Mine(key)) continue;
                        w.Open(key);
                        await Task.Delay(center ? 1500 : 650);
                        Save(w.PageRoot, Looks.Bg, Path.Combine(dir, (center ? "c-" : "s-") + key + ".png"));
                    }
                }
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
            File.WriteAllText(Path.Combine(dir, "done-" + Env("NISLAND_SHOOT_WHAT") + ".txt"), "ok");
            App.Quit();
        }

        static void Save(FrameworkElement el, Color bg, string path)
        {
            if (el == null || el.ActualWidth < 2 || el.ActualHeight < 2) return;
            double h = Math.Min(el.ActualHeight, 6000);
            el.BeginAnimation(UIElement.OpacityProperty, null);   // страница появляется плавно — снимаем сразу проявленной
            el.Opacity = 1;
            el.UpdateLayout();
            var at = VisualTreeHelper.GetOffset(el);              // сдвиг внутри родителя кисть тоже учитывает
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                var all = new Rect(0, 0, el.ActualWidth + 24, h + 24);
                dc.DrawRectangle(new SolidColorBrush(bg.A == 0 ? Color.FromRgb(0x30, 0x40, 0x4A) : bg), null, all);
                dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X, at.Y, el.ActualWidth, h) }, null, new Rect(12, 12, el.ActualWidth, h));
            }
            var bmp = new RenderTargetBitmap((int)(el.ActualWidth + 24), (int)(h + 24), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(path);
            enc.Save(f);
        }
    }
}
