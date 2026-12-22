using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland
{
    // Живой образец стекла в разделе «Внешний вид»: капля лежит на обоях, её можно таскать мышью, а ползунки ниже меняют и её, и остров.
    public partial class SettingsWindow
    {
        const double DropW = 230, DropH = 84;

        /// <summary>Обои для образца: небольшая чёткая копия. Нет обоев — рисуем цветной узор, чтобы преломление было видно.</summary>
        static BitmapSource StageImage(int w, int h)
        {
            try
            {
                var file = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
                if (!string.IsNullOrEmpty(file) && System.IO.File.Exists(file))
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.UriSource = new Uri(file);
                    img.DecodePixelWidth = w;
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.EndInit();
                    if (img.PixelHeight >= h) { var cut = new CroppedBitmap(img, new Int32Rect(0, (img.PixelHeight - h) / 2, w, h)); cut.Freeze(); return cut; }
                }
            }
            catch (Exception e) { Log.Info("stage: " + e.Message); }
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(UI.Hex("#1B2B4A"), null, new Rect(0, 0, w, h));
                string[] c = { "#F0703C", "#E8A23A", "#3FA796", "#3C6FD1", "#8C4FD0" };
                for (int i = 0; i < 22; i++) dc.DrawEllipse(UI.Hex(c[i % c.Length]), null, new Point(i * 73 % w, i * 47 % h), 22 + i % 4 * 9, 22 + i % 4 * 9);
            }
            var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            r.Render(v);
            r.Freeze();
            return r;
        }

        UIElement GlassStage()
        {
            const int W = 600, H = 210;
            var shot = StageImage(W, H);
            var wall = new Border { CornerRadius = new CornerRadius(15), Background = new ImageBrush(shot) { Stretch = Stretch.Fill } };
            var lens = new Image { Width = DropW, Height = DropH, IsHitTestVisible = false };
            var body = new Border { Width = DropW, Height = DropH, CornerRadius = new CornerRadius(DropH / 2), BorderBrush = UI.Res("RimBrush"), BorderThickness = new Thickness(1.2), ClipToBounds = true };
            var face = UI.Row(UI.Icon("\uE8D6", 20, Brushes.White), UI.Col(UI.Text("Жидкое стекло", 14, true), UI.Text("Потяни меня", 11.5, false, UI.Hex("#C8FFFFFF"))).M(12, 0, 0, 0)).HA(HorizontalAlignment.Center);
            var scale = new ScaleTransform();
            var at = new TranslateTransform();
            var drop = new Grid
            {
                Width = DropW, Height = DropH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Cursor = System.Windows.Input.Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { scale, at } }, Children = { body, lens, face },
            };
            var stage = new Grid { Height = H, ClipToBounds = true, Children = { wall, drop } };

            double k = 1;   // во сколько раз образец шире исходной картинки
            void Paint()
            {
                if (stage.ActualWidth < 50) return;
                k = stage.ActualWidth / W;
                double depth = Math.Clamp(S.LensDepth, 3, DropH * 0.42);
                var area = new Rect(-at.X, -at.Y, stage.ActualWidth, H);
                var bent = !S.LiquidGlass ? null : GlassLens.Bend(shot, area, DropW, DropH, DropH / 2, false, depth, depth * 1.7 * Math.Clamp(S.LiquidRefract, 0, 100) / 60.0,
                    Math.Clamp(S.LensDispersion, 0, 100) / 200.0, Math.Clamp(S.LensLight, 0, 100) / 100.0 * 0.9, Colors.Black, S.GlassTint / 100.0 * 0.6);
                lens.Source = bent;
                body.Background = new SolidColorBrush(Color.FromArgb((byte)(S.GlassTint * 1.6), 0, 0, 0));
            }

            // перетаскивание: капля тянется вдоль движения и пружинит, когда её отпускают
            Point? grab = null;
            Point last = default;
            drop.MouseLeftButtonDown += (_, e) =>
            {
                grab = e.GetPosition(drop); last = e.GetPosition(stage);
                drop.CaptureMouse();
                Motion.To(scale, ScaleTransform.ScaleXProperty, 1.06, 200, Motion.Out);
                Motion.To(scale, ScaleTransform.ScaleYProperty, 1.06, 200, Motion.Out);
                e.Handled = true;
            };
            drop.MouseMove += (_, e) =>
            {
                if (grab is not Point g) return;
                var p = e.GetPosition(stage);
                at.X = Math.Clamp(p.X - g.X, 0, Math.Max(0, stage.ActualWidth - DropW));
                at.Y = Math.Clamp(p.Y - g.Y, 0, H - DropH);
                double vx = Math.Min(1, Math.Abs(p.X - last.X) / 26), vy = Math.Min(1, Math.Abs(p.Y - last.Y) / 26);
                last = p;
                Motion.To(scale, ScaleTransform.ScaleXProperty, 1.06 + (vx - vy) * 0.12, 140, Motion.Out);
                Motion.To(scale, ScaleTransform.ScaleYProperty, 1.06 + (vy - vx) * 0.12, 140, Motion.Out);
                Paint();
            };
            drop.LostMouseCapture += (_, __) => { grab = null; Motion.To(scale, ScaleTransform.ScaleXProperty, 1, 620); Motion.To(scale, ScaleTransform.ScaleYProperty, 1, 620); };
            drop.MouseLeftButtonUp += (_, __) => drop.ReleaseMouseCapture();
            stage.SizeChanged += (_, __) => { at.X = (stage.ActualWidth - DropW) / 2; at.Y = (H - DropH) / 2; Paint(); };

            System.ComponentModel.PropertyChangedEventHandler h = (_, e) =>
            {
                if (e.PropertyName is nameof(Settings.LiquidGlass) or nameof(Settings.LiquidRefract) or nameof(Settings.LensDepth) or nameof(Settings.LensDispersion)
                    or nameof(Settings.LensLight) or nameof(Settings.GlassTint)) Dispatcher.BeginInvoke(new Action(Paint), DispatcherPriority.Background);
            };
            stage.Loaded += (_, __) => { S.PropertyChanged -= h; S.PropertyChanged += h; };
            stage.Unloaded += (_, __) => S.PropertyChanged -= h;
            return new Border { CornerRadius = new CornerRadius(16), BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), Child = stage, Margin = new Thickness(0, 0, 0, 18) };
        }
    }
}
