using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>
    /// Уведомления в острове: очередь вместо «последнее вытеснило всё», счётчик сообщений от одного приложения, текст в две-три
    /// строки, кнопки «позже», «тише на час» и «закрыть» при наведении, тихие часы и свой звук у приложения.
    /// </summary>
    public partial class IslandWindow
    {
        const int MaxQueue = 6;
        readonly List<Activity> _queue = new();
        double _actH = 46;
        StackPanel _actMore;

        /// <summary>Показать уведомление: то же приложение — обновляем на месте, другое — ждёт своей очереди.</summary>
        void Notify(Activity a)
        {
            bool busy = _mode == Mode.Activity && _act is { Kind: "notif" or "notifkey" } && DateTime.Now < _actEnds && a.Kind == "notif" && a.Action == null;   // код подтверждения показываем сразу
            if (!busy) { ShowActivity(a); return; }
            if (_act.Source == a.Source) { a.Count = _act.Count + 1; ShowActivity(a); return; }
            if (_queue.FirstOrDefault(q => q.Source == a.Source) is { } same) { a.Count = same.Count + 1; _queue[_queue.IndexOf(same)] = a; }
            else
            {
                if (_queue.Count >= MaxQueue) _queue.RemoveAt(0);   // остальное ждёт в центре уведомлений
                _queue.Add(a);
            }
            Badge();
        }

        /// <summary>Следующее из очереди; false — очередь пуста.</summary>
        bool NextInQueue()
        {
            if (_queue.Count == 0 || Modes.Dnd || Modes.Hidden) { _queue.Clear(); return false; }
            var n = _queue[0];
            _queue.RemoveAt(0);
            if (_queue.Count > 1) n.Seconds = Math.Min(n.Seconds, 3);
            ShowActivity(n);
            return _mode == Mode.Activity;
        }

        void Badge()
        {
            int here = _act?.Count ?? 0, wait = _queue.Count;
            ActCount.Text = here > 1 && wait > 0 ? $"{here} · +{wait}" : here > 1 ? here.ToString() : wait > 0 ? "+" + wait : "";
            ActCountBox.Visibility = ActCount.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            if (ActCount.Text != "") Motion.Pop(ActCountBox);
        }

        /// <summary>Высота под текст: длинное сообщение видно в две-три строки, а не обрезанным.</summary>
        double Measure(Activity a)
        {
            bool text = a.Kind is "notif" or "notifkey" or "agent" or "hub" or "nudge";
            ActSub.TextWrapping = text && S.NotifyLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            const double line = 16;
            ActSub.LineHeight = line;
            ActSub.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            ActSub.MaxHeight = line * (text ? S.NotifyLines : 1) + 4;
            if (!text || S.NotifyLines < 2 || string.IsNullOrEmpty(a.Sub)) return 46;
            ActButton.Measure(new Size(double.PositiveInfinity, 40));
            double w = 440 - 24 - 30 - 18 - (a.Action != null ? ActButton.DesiredSize.Width : 0);
            ActSub.Measure(new Size(Math.Max(120, w), double.PositiveInfinity));
            int lines = Math.Clamp((int)Math.Round(ActSub.DesiredSize.Height / line), 1, S.NotifyLines);
            return 46 + (lines - 1) * line;
        }

        /// <summary>Полоска снизу показывает, сколько уведомление ещё провисит.</summary>
        void TimeLine(Activity a)
        {
            bool on = S.NotifyTimeLine && a.Kind is "notif" or "notifkey" && Motion.On;
            ActTime.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            var scale = (ScaleTransform)ActTime.RenderTransform;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            if (!on) return;
            ActTime.Background = new SolidColorBrush(ColorUtil.WithAlpha(a.Tint ?? Colors.White, 0.7));
            var run = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(a.Seconds));
            Timeline.SetDesiredFrameRate(run, 20);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, run);
        }

        /// <summary>Кнопки при наведении. Создаются один раз, когда понадобились.</summary>
        void MoreButtons(bool show)
        {
            show &= _mode == Mode.Activity && _act is { Kind: "notif" or "notifkey" };
            if (_actMore == null)
            {
                if (!show) return;
                _actMore = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Button Icon(string glyph, string tip, Action<Activity> act) => UI.IconBtn(glyph, () => { if (_act is { } a) { act(a); EndActivity(); } }, 11, 26, tip);
                _actMore.Children.Add(Icon("\uE823", "Напомнить через 10 минут", Later));
                _actMore.Children.Add(Icon("\uE7ED", "Это приложение молчит час", a => Mute(a.Source, TimeSpan.FromHours(1))));
                _actMore.Children.Add(Icon("\uE711", "Убрать", _ => { }));
                Grid.SetColumn(_actMore, 3);
                ActivityView.Children.Add(_actMore);
            }
            if (show == (_actMore.Visibility == Visibility.Visible) && _actMore.Tag != null) return;
            _actMore.Tag = this;
            _actMore.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) Motion.Enter(_actMore, 8, 0);
        }

        static void Later(Activity a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                a.Kind = "notifkey";   // просили напомнить — покажем и в «Не беспокоить»
                Sound.Play(SoundEvent.Reminder);
                App.Island?.Notify(a);
            };
            t.Start();
        }

        /// <summary>Для съёмки: показывает уведомления одно за другим и отдаёт имя кадра с паузой перед ним.</summary>
        internal IEnumerable<(string Name, int Wait)> DemoNotify()
        {
            void Toast(string app, string title, string body) => OnToast(new Toast { App = app, Title = title, Body = body });
            Toast("Telegram", "Оля", "Привет!");
            yield return ("n1", 900);
            Toast("Telegram", "Оля", "Смотри, какой длинный текст сообщения: он не помещается в одну строку, поэтому остров стал выше и показал его в две строки");
            yield return ("n2", 900);
            Toast("Discord", "general", "Кто сегодня играет?");
            Toast("Почта", "Счёт за интернет", "Оплатите до 25 декабря");
            yield return ("n3", 900);
            MoreButtons(true);
            yield return ("n4", 700);
            EndActivity();
            yield return ("n5", 900);
            Toast("Сообщения", "Банк", "Код подтверждения 482913. Никому его не говорите");
            yield return ("n6", 900);
            _act = null; _queue.Clear();
            ShowActivity(new Activity { Kind = "nudge", Glyph = "\uE735", Tint = Colors.Gold, Title = "Серия под угрозой · 12", Sub = "Зарядка", Wide = true, ActionText = "Отметить", Action = () => { } });
            yield return ("n7", 900);
        }

        // ---------- тишина ----------

        /// <summary>Приложение → до какого времени молчит (DateTime.MaxValue — пока не включат).</summary>
        internal static Dictionary<string, DateTime> Muted()
        {
            var res = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in (S.NotifyMuted ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                if (p.LastIndexOf('=') is > 0 and var i && long.TryParse(p[(i + 1)..], out var ticks) && ticks > DateTime.Now.Ticks) res[p[..i]] = new DateTime(Math.Min(ticks, DateTime.MaxValue.Ticks));
            return res;
        }

        internal static void Mute(string app, TimeSpan? time)
        {
            if (string.IsNullOrEmpty(app)) return;
            var all = Muted();
            if (time is { } t) all[app] = t == TimeSpan.MaxValue ? DateTime.MaxValue : DateTime.Now + t; else all.Remove(app);
            S.NotifyMuted = string.Join('\n', all.Select(p => p.Key.Replace("\n", " ") + "=" + p.Value.Ticks));
        }

        /// <summary>Тихие часы: с … до …, в том числе через полночь.</summary>
        internal static bool QuietHour(DateTime now, int from, int to) => from == to ? false : from < to ? now.Hour >= from && now.Hour < to : now.Hour >= from || now.Hour < to;

        /// <summary>Молчит ли сейчас это приложение (важные слова проходят всегда).</summary>
        static bool Hushed(string app) => S.NotifyQuiet && QuietHour(DateTime.Now, S.NotifyQuietFrom, S.NotifyQuietTo) || Muted().ContainsKey(app ?? "");

        static DateTime _spoke;

        static void ReadAloud(string from, string title)
        {
            if (!S.NotifySpeak || Modes.Silent || (DateTime.Now - _spoke).TotalSeconds < 6) return;
            _spoke = DateTime.Now;
            _ = PcControl.Speak(from + ". " + (S.NotifyHideText ? "" : title));
        }

        // ---------- звуки событий ----------

        static void SoundOf(Activity a)
        {
            switch (a.Kind)
            {
                case "battery" or "lowbat": Sound.Play(SoundEvent.Power); break;
                case "usb" or "output": Sound.Play(SoundEvent.Device); break;
                case "nudge": Sound.Play(SoundEvent.Reminder); break;
            }
        }
    }
}
