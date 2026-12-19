using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Pages;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Вопрос из Telegram тому, кто сидит за ПК: текст и кнопки-ответы (или строка для ответа). Поверх окон, фокус не отбирает.</summary>
    public static class AskWindow
    {
        static Window _open;

        public static void Show(string question, string[] options, Action<string> done)
        {
            try { _open?.Close(); } catch { }
            bool answered = false;
            var ink = new SolidColorBrush(Color.FromRgb(240, 241, 244)); var dim = new SolidColorBrush(Color.FromRgb(150, 155, 166));
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = true, ShowActivated = false,
                Title = "N-Island · Telegram", SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterScreen, MaxWidth = 520,
            };
            void Finish(string ans) { if (answered) return; answered = true; w.Close(); done(ans); }

            var col = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
            col.Children.Add(new TextBlock { Text = I18n.T("Вопрос из Telegram"), Foreground = dim, FontSize = 12 });
            col.Children.Add(new TextBlock { Text = question, Foreground = ink, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16), MaxWidth = 460, MinWidth = 280 });
            var row = new WrapPanel();
            Button Btn(string text, bool main, Action act)
            {
                var b = new Button { Content = text, FontSize = 14, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Style = UI.St(main ? "AccentBtn" : "PillBtn") };
                b.Click += (_, __) => act();
                return b;
            }
            if (options.Length > 0)
                for (int i = 0; i < options.Length; i++) { var o = options[i]; row.Children.Add(Btn(o, i == 0, () => Finish(o))); }
            else
            {
                var box = new TextBox { MinWidth = 300, MaxWidth = 440, FontSize = 14, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap, MaxLength = 1500 };
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter && box.Text.Trim() != "") { e.Handled = true; Finish(box.Text.Trim()); } };
                col.Children.Add(box);
                row.Children.Add(Btn(I18n.T("Ответить"), true, () => { if (box.Text.Trim() != "") Finish(box.Text.Trim()); }));
            }
            row.Children.Add(Btn(I18n.T("Закрыть"), false, () => Finish(null)));
            col.Children.Add(row);
            w.Content = new Border { Background = new SolidColorBrush(Color.FromRgb(24, 26, 31)), BorderBrush = new SolidColorBrush(Color.FromRgb(52, 56, 66)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Child = col };

            // десять минут без ответа — закрыть и сказать об этом в чат
            var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            t.Tick += (_, __) => Finish(null);
            w.Closed += (_, __) => { t.Stop(); if (_open == w) _open = null; if (!answered) { answered = true; done(null); } };
            _open = w;
            t.Start();
            w.Show();
        }
    }
}
