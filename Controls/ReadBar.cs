using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>Полоска озвучки под ответом: видна, только пока он читается.</summary>
    public sealed class ReadBar : Border
    {
        readonly object _key;
        readonly Button _play;
        readonly TextBlock _at = UI.Text("", 11.5).Own();
        readonly Button _rate;
        readonly Border[] _bars = new Border[5];
        readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        static readonly int[] Rates = { 90, 110, 130, 155, 180 };

        /// <param name="text">Что читать, когда нажмут «играть».</param>
        public ReadBar(object key, string text, ChatLook look = null)
        {
            var L = look ?? ChatLook.Island;
            _key = key;
            _play = UI.IconBtn("\uE769", () => Readout.Toggle(_key, text), 12, 28, "Пауза");
            _rate = UI.Pill("", Faster, false, "Скорость речи: действует со следующей фразы").Small();
            _rate.Background = Brushes.Transparent; _rate.Foreground = _at.Foreground = L.Text;
            var wave = new StackPanel { Orientation = Orientation.Horizontal, Height = 16, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 5; i++) wave.Children.Add(_bars[i] = new Border { Width = 2.5, Height = 4, CornerRadius = new CornerRadius(1.25), Background = L.Ink, Opacity = 0.75, Margin = new Thickness(1.25, 0, 1.25, 0), VerticalAlignment = VerticalAlignment.Center });
            Child = UI.Row(_play, wave, UI.IconBtn("\uE892", () => Readout.Skip(-1), 10, 26, "Фраза назад"), UI.IconBtn("\uE893", () => Readout.Skip(1), 10, 26, "Фраза вперёд"),
                _at.VA(VerticalAlignment.Center).M(6, 0, 4, 0), _rate, UI.IconBtn("\uE711", Readout.Stop, 10, 26, "Закончить"));
            Background = L.Pill; CornerRadius = new CornerRadius(16); Padding = new Thickness(3, 2, 3, 2); Margin = new Thickness(-4, 4, 0, 2); HorizontalAlignment = HorizontalAlignment.Left;
            _tick.Tick += (_, __) => Wave();
            Loaded += (_, __) => { Readout.Changed -= Soon; Readout.Changed += Soon; Fill(); };
            Unloaded += (_, __) => { Readout.Changed -= Soon; _tick.Stop(); };
            Fill();
        }

        void Faster()
        {
            int now = Array.FindIndex(Rates, r => r >= Store.Settings.AiVoiceRate);
            Store.Settings.AiVoiceRate = Rates[(now + 1) % Rates.Length];
            Fill();
        }

        void Soon() => Dispatcher.BeginInvoke(new Action(Fill));

        void Fill()
        {
            bool on = Readout.Reads(_key);
            Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) { _tick.Stop(); return; }
            bool wait = Readout.Now == Readout.Is.Loading, held = Readout.Now == Readout.Is.Paused;
            _play.Content = held ? "\uE768" : "\uE769"; _play.ToolTip = I18n.T(held ? "Продолжить" : "Пауза");
            _at.Text = wait && Readout.At == 0 ? I18n.T("готовлю…") : $"{Readout.At + 1} / {Readout.Count}";
            _rate.Content = (Store.Settings.AiVoiceRate / 100.0).ToString("0.0#") + "×";
            if (held) { _tick.Stop(); foreach (var b in _bars) b.Height = 4; } else if (IsLoaded) _tick.Start();
        }

        double _level; int _n;
        void Wave()
        {
            _level += (Speaker.Level - _level) * 0.45; _n++;
            for (int i = 0; i < 5; i++) _bars[i].Height = 4 + 12 * Math.Min(1, _level * (0.65 + 0.35 * Math.Sin(_n * 0.55 + i * 1.7)) * (1 - Math.Abs(i - 2) * 0.17));
        }
    }
}
