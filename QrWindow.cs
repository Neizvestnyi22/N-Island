using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>QR-код крупно посреди экрана: удобно навести камеру с другого конца стола. Закрывается щелчком или клавишей Esc.</summary>
    public static class QrWindow
    {
        static Window _win;

        public static void Show(string text, string title, string note = null)
        {
            System.Windows.Media.Imaging.BitmapSource img;
            try { img = Qr.Image(text, 720); }
            catch (InvalidOperationException e) { App.Island?.Toast("\uE7BA", I18n.T("Не получилось"), I18n.T(e.Message)); return; }
            _win?.Close();
            var pic = new Image { Source = img, Width = 320, Height = 320, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.NearestNeighbor);
            var col = UI.Col(
                new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 12), Tag = "no-translate" },
                new Border { CornerRadius = new CornerRadius(12), Background = Brushes.White, Padding = new Thickness(4), Child = pic },
                note == null ? null : new TextBlock { Text = note, FontSize = 12, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, MaxWidth = 320, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });
            var w = new Window
            {
                Title = "N-Island — QR", SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false, FontFamily = Looks.Font, Cursor = Cursors.Hand,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(20), Margin = new Thickness(24), Padding = new Thickness(20), Background = new SolidColorBrush(Looks.Side),
                    BorderBrush = UI.Hex("#30FFFFFF"), BorderThickness = new Thickness(1), Child = col,
                    Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 4, Opacity = 0.5 },
                },
            };
            w.MouseLeftButtonUp += (_, __) => w.Close();
            w.KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter or Key.Space) w.Close(); };
            w.Closed += (_, __) => { if (_win == w) _win = null; };
            _win = w;
            w.Show();
            w.Activate();
        }
    }
}
