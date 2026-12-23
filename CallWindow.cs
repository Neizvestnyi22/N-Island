using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Окошко звонка: поверх всех окон, перетаскивается, сворачивается в полоску. Чат можно закрыть — разговор продолжится.</summary>
    public sealed class CallWindow : Window
    {
        static CallWindow _me;
        static bool _wired;
        readonly CallView _view;

        /// <summary>Позвонить из этого разговора или положить трубку.</summary>
        public static async void Toggle(ChatSession s)
        {
            Wire();
            if (Call.Active is { } on) { on.End(); return; }
            if (s == null) return;
            if (await Call.Start(s) is not { } bad) return;
            App.Island?.Toast("\uE717", "Звонок не начался", bad);
            if (!Ears.Ready(out _)) App.ShowSettings("voice");
        }

        static void Wire()
        {
            if (_wired) return;
            _wired = true;
            Call.Switched += () => Application.Current.Dispatcher.BeginInvoke(new Action(() => Show(Call.Active)));
        }

        internal static CallWindow Show(Call c)
        {
            if (c == null) { _me?.Close(); return null; }
            if (_me == null) { _me = new CallWindow(); _me.Closed += (_, __) => _me = null; _me._view.Bind(c); _me.Show(); }
            else _me._view.Bind(c);
            return _me;
        }

        CallWindow()
        {
            Title = I18n.T("Звонок"); WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; Foreground = Brushes.White; UseLayoutRounding = true;
            Looks.Dress(this);
            SourceInitialized += (_, __) => SlipstreamPill.Ghost(this, false);   // на снимках экрана окошка нет, и фокус оно не отбирает
            _view = new CallView();
            var body = new Border
            {
                Background = SlipstreamPill.Back, BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26), Margin = new Thickness(14, 8, 14, 18), Child = _view,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.45, Direction = 270 },
            };
            Content = body;
            body.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { _view.Small = !_view.Small; return; }
                if (e.ButtonState != MouseButtonState.Pressed) return;
                DragMove(); Store.Settings.CallAt = $"{Left + ActualWidth:0};{Top + ActualHeight:0}";
            };
            // размер меняется — нижний правый угол стоит на месте
            SizeChanged += (_, e) => { if (IsLoaded) { Left += e.PreviousSize.Width - e.NewSize.Width; Top += e.PreviousSize.Height - e.NewSize.Height; Keep(); } };
            Loaded += (_, __) =>
            {
                var a = SystemParameters.WorkArea; double r = a.Right - 6, b = a.Bottom - 2;
                if (Store.Settings.CallAt?.Split(';') is { Length: 2 } p && double.TryParse(p[0], out var x) && double.TryParse(p[1], out var y)) { r = x; b = y; }
                Left = r - ActualWidth; Top = b - ActualHeight; Keep();
                body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            };
            Closed += (_, __) => _view.Bind(null);
        }

        /// <summary>Монитор могли отключить — окошко не должно остаться за краем.</summary>
        void Keep()
        {
            double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop;
            Left = Math.Clamp(Left, l, Math.Max(l, l + SystemParameters.VirtualScreenWidth - ActualWidth));
            Top = Math.Clamp(Top, t, Math.Max(t, t + SystemParameters.VirtualScreenHeight - ActualHeight));
        }

        internal static void OpenChat(Call c) => ChatWindow.Open(null, c.Session.Doc);
    }
}
