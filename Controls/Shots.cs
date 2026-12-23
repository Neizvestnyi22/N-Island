using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>Картинка от помощника прямо в разговоре: нажать — открыть, рядом — сохранить и скопировать.</summary>
    static class Shots
    {
        internal static BitmapSource Read(byte[] data, int wide = 0)
        {
            try { var img = new BitmapImage(); img.BeginInit(); img.StreamSource = new MemoryStream(data); img.CacheOption = BitmapCacheOption.OnLoad; if (wide > 0) img.DecodePixelWidth = wide; img.EndInit(); img.Freeze(); return img; }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException or OverflowException) { return null; }
        }

        internal static FrameworkElement Make(AiStep s, ChatLook look, bool small)
        {
            if (s.Shown == null || (s.Picture ?? Gallery.Load(s.Shown)) is not { } data || Read(data, small ? 600 : 1000) is not { } img) return null;
            double most = small ? 280 : 480, tall = small ? 280 : 440, k = Math.Min(1, Math.Min(most / img.Width, tall / img.Height)), w = Math.Max(40, img.Width * k), h = Math.Max(40, img.Height * k);
            var pic = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = new ImageBrush(img) { Stretch = Stretch.Uniform }, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = I18n.T("Открыть") };
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
            string ext = s.Shown.EndsWith(".png") ? ".png" : ".jpg";
            pic.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                try { var p = Path.Combine(Path.GetTempPath(), "N-Island-" + s.Shown); File.WriteAllBytes(p, data); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true })?.Dispose(); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { App.Island?.Toast("", "Не получилось открыть", x.Message); }
            };
            var save = UI.IconBtn("\uE74E", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { FileName = I18n.T("картинка") + ext, Filter = ext == ".png" ? "PNG|*.png" : "JPEG|*.jpg" };
                if (d.ShowDialog() == true) try { File.WriteAllBytes(d.FileName, data); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { App.Island?.Toast("", "Не получилось сохранить", x.Message); }
            }, 11, 26, "Сохранить картинкой");
            var copy = UI.IconBtn("\uE8C8", () => { if (Read(data) is { } full) try { Clipboard.SetImage(full); App.Island?.Toast("", "Скопировано", null); } catch (System.Runtime.InteropServices.COMException) { } }, 11, 26, "Скопировать картинку");
            return UI.Col(pic, UI.Row(save, copy).M(0, 2, 0, 0)).M(0, 4, 0, 8);
        }
    }
}
