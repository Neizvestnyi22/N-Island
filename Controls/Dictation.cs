using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>Кнопка микрофона у поля ввода: слова появляются в поле, пока человек говорит. Микрофон включён, только пока кнопка нажата.</summary>
    public sealed class Dictation : Grid
    {
        readonly TextBox _box;
        readonly Action _send;
        readonly Button _btn;
        readonly Border _ring = new() { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0, 0), IsHitTestVisible = false };
        Ears.Session _ears;
        string _before = "", _after = "";
        bool _busy;
        public bool On => _ears != null;

        public Dictation(TextBox box, Action send, double size = 32)
        {
            _ring.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
            _box = box; _send = send;
            _btn = UI.IconBtn("\uE720", () => _ = Toggle(), 14, size, "Говорить — слова сразу появятся в поле (Ctrl+M)");
            _ring.CornerRadius = new CornerRadius(size / 2); _ring.Width = _ring.Height = size;
            Children.Add(_ring); Children.Add(_btn);
            Unloaded += (_, __) => Stop();
        }

        public async Task Toggle()
        {
            if (_busy) return;
            if (On) { Stop(); return; }
            if (!Ears.Ready(out var why)) { App.Island?.Toast("\uE720", "Голос не настроен", why); App.ShowSettings("voice"); return; }
            _busy = true;
            try
            {
                var s = await Task.Run(() => { var x = new Ears.Session(); if (x.Opened(out var bad)) return x; x.Dispose(); throw new InvalidOperationException(I18n.T(bad ?? "Микрофон не ответил")); });
                int at = _box.SelectionStart;
                _before = _box.Text[..at]; _after = _box.Text[(at + _box.SelectionLength)..];
                if (_before != "" && !char.IsWhiteSpace(_before[^1])) _before += " ";
                s.Words += (text, final) => Dispatcher.BeginInvoke(new Action(() => Put(s, text, final)));
                s.Level += (v, _) => Dispatcher.BeginInvoke(new Action(() => { double k = On ? 0.7 + Math.Min(0.75, v * 2.4) : 0; _ring.RenderTransform = new ScaleTransform(k, k); s.Mute = Ears.Talking; }));
                s.Failed += e => Dispatcher.BeginInvoke(new Action(() => { App.Island?.Toast("\uE720", "Голос", e); Stop(); }));
                _ears = s;
                _btn.Content = "\uE71A"; _btn.ToolTip = I18n.T("Закончить");
                _box.Focus();
            }
            catch (Exception e) { App.Island?.Toast("\uE720", "Микрофон", e.Message); }
            finally { _busy = false; }
        }

        void Put(Ears.Session from, string text, bool final)
        {
            if (_ears != from && !final) return;
            if (text == "") return;
            _box.Text = _before + text + _after;
            _box.CaretIndex = (_before + text).Length;
            if (!final) return;
            _before += text + " ";
            if (Store.Settings.SttSend && _ears == from) { _before = _after = ""; _send(); }
        }

        public void Stop()
        {
            var s = _ears; _ears = null;
            _btn.Content = "\uE720"; _btn.ToolTip = I18n.T("Говорить — слова сразу появятся в поле (Ctrl+M)");
            _ring.RenderTransform = new ScaleTransform(0, 0);
            if (s == null) return;
            // последние слова ещё разбираются — дождёмся их, потом закроем микрофон
            Task.Run(async () => { try { await s.Stop(); } catch (Exception e) { Log.Info("dictation: " + e.Message); } finally { s.Dispose(); } });
        }
        /// <summary>Сообщение отправлено: следующие слова начнут новую строку.</summary>
        public void Sent() { _before = _after = ""; }
    }
}
