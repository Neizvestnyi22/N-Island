using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    // =====================================================================
    //  Календарь
    // =====================================================================
    public class CalendarPage : PageBase
    {
        DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1), _sel = DateTime.Today;
        readonly TextBlock _monthLabel = UI.Text("", 14, true), _selLabel = UI.Text("", 13, true), _hint = UI.Text("", 11, false, UI.Dim);
        readonly UniformGrid _days = new() { Columns = 7, Rows = 6 }, _week = new() { Columns = 7 };
        readonly StackPanel _list = new();
        readonly TextBox _title = UI.Box("Событие: «завтра 15:00 врач»");

        public CalendarPage()
        {
            _monthLabel.Cursor = Cursors.Hand;
            _monthLabel.ToolTip = "Вернуться к сегодня";
            _monthLabel.MouseLeftButtonUp += (_, e) => { Pick(DateTime.Today); e.Handled = true; };
            var head = UI.Grid("*,a,a").Add(_monthLabel,
                UI.IconBtn("\uE76B", () => Turn(-1), 10, 22).At(0, 1), UI.IconBtn("\uE76C", () => Turn(1), 10, 22).At(0, 2));
            var left = UI.Grid(null, "22,15,*").M(4, 0, 0, 0).Add(head, _week.At(1, 0), _days.At(2, 0));
            left.Width = 236;

            var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 5, 0, 4) };
            _title.FontSize = 12;
            _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddEvent(); };
            _title.TextChanged += (_, __) => _hint.Text = When.Parse(_title.Text, DateTime.Now).Label;
            var right = UI.Grid(null, "22,*,a").M(18, 0, 6, 2).Add(
                UI.Grid("*,a").Add(_selLabel, _hint.At(0, 1)), scroll.At(1, 0),
                UI.Grid("*,a").Add(_title, UI.IconBtn("\uE710", AddEvent, 12, 28, "Добавить").At(0, 1).M(4, 0, 0, 0)).At(2, 0));
            Content = UI.Grid("a,*").Add(left, right.At(0, 1));
            Store.Data.Events.CollectionChanged += (_, __) => { if (Visible) Render(); };
        }

        public override void OnShown() => Render();

        void Turn(int by) { _month = _month.AddMonths(by); Render(); Motion.Enter(_days, 18 * by, 0, 380); }

        void Pick(DateTime day)
        {
            _sel = day;
            _month = new DateTime(day.Year, day.Month, 1);
            Render();
        }

        void Render()
        {
            var ru = Fmt.Ru;
            _monthLabel.Text = Fmt.Cap(ru.DateTimeFormat.MonthNames[_month.Month - 1]) + " " + _month.Year;
            _week.Children.Clear();
            var names = S.CalMondayFirst ? new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" } : new[] { "Вс", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб" };
            foreach (var n in names) _week.Children.Add(UI.Text(n, 10, true, UI.Faint).HA(HorizontalAlignment.Center));

            _days.Children.Clear();
            int first = ((int)_month.DayOfWeek + (S.CalMondayFirst ? 6 : 0)) % 7;
            var start = _month.AddDays(-first);
            for (int i = 0; i < 42; i++) _days.Children.Add(Cell(start.AddDays(i)));

            var evs = Daily.On(_sel).ToList();
            int away = (_sel - DateTime.Today).Days;
            _selLabel.Text = _sel == DateTime.Today ? "Сегодня" : Fmt.Cap(_sel.ToString("ddd, d MMMM", ru)) + (away > 1 ? $" · через {away} дн." : "");
            _list.Children.Clear();
            foreach (var ev in evs) _list.Children.Add(EventRow(ev, null));
            if (evs.Count > 0) return;

            // день свободен — показываем, что впереди
            var ahead = Daily.Ahead(60, 3).ToList();
            _list.Children.Add(UI.Text(ahead.Count > 0 ? "Свободно. Ближайшее:" : "Свободный день. Дату, время и повтор можно писать словами.", 12, false, UI.Dim).Wrap().M(0, 2, 0, 4));
            foreach (var (day, ev) in ahead) _list.Children.Add(EventRow(ev, day));
        }

        FrameworkElement Cell(DateTime d)
        {
            bool cur = d.Month == _month.Month, today = d == DateTime.Today, sel = d == _sel, off = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var tb = UI.Text(d.Day.ToString(), 11.5, today || sel, !cur ? UI.Faint : off ? UI.Hex("#B0FFFFFF") : Brushes.White).HA(HorizontalAlignment.Center);
            if (today) tb.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            var bg = new Border { Width = 26, CornerRadius = new CornerRadius(8), Background = today ? UI.Res("AccentBrush") : sel ? UI.Hex("#2EFFFFFF") : Brushes.Transparent };
            if (sel) { bg.BorderBrush = UI.Res("RimBrush"); bg.BorderThickness = new Thickness(1); }
            var cell = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand }.Add(bg, tb);
            int n = cur ? Daily.On(d).Take(3).Count() : 0;
            if (n > 0)
            {
                var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
                for (int i = 0; i < n; i++) dots.Children.Add(new Ellipse { Width = 3, Height = 3, Margin = new Thickness(0.5, 0, 0.5, 0), Fill = UI.Res(today ? "AccentTextBrush" : "AccentBrush") });
                cell.Add(dots);
            }
            cell.MouseEnter += (_, __) => { if (!today && !sel) bg.Background = UI.Hex("#16FFFFFF"); };
            cell.MouseLeave += (_, __) => { if (!today && !sel) bg.Background = Brushes.Transparent; };
            cell.MouseLeftButtonUp += (_, e) => { Pick(d); e.Handled = true; };
            return cell;
        }

        FrameworkElement EventRow(CalEvent ev, DateTime? day)
        {
            var sub = (day is DateTime d ? Fmt.Cap(When.Name(d, false)) + " · " : "") + I18n.T(ev.TimeLabel) + (ev.Repeat == null ? "" : " · " + When.RepeatName(ev.Repeat));
            return UI.HoverRow(UI.Grid("a,*").Add(
                new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = UI.Res("AccentBrush"), Margin = new Thickness(0, 2, 0, 2) },
                UI.Col(UI.Text(ev.Title, 12.5, true).Own(), UI.Text(sub, 11, false, UI.Dim)).At(0, 1).M(8, 0, 4, 0)),
                UI.IconBtn("\uE711", () => { Store.Data.Events.Remove(ev); Store.SaveData(); }, 9, 22, "Удалить"));
        }

        void AddEvent()
        {
            var ev = Daily.AddEvent(_title.Text, _sel);
            if (ev == null) return;
            _title.Text = "";
            Pick(ev.Date.Date);
        }
    }

    // =====================================================================
    //  Задачи
    // =====================================================================
    public class TodoPage : PageBase
    {
        readonly TextBox _input = UI.Box("«Завтра 18:00 забрать посылку!»");
        readonly TextBlock _hint = UI.Text("", 11, false, UI.Dim), _footer = UI.Text("", 11.5, false, UI.Dim);
        readonly StackPanel _list = new();
        readonly Border _bar = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        readonly Button _clear;
        readonly Grid _foot;
        string _filter = "all";

        public TodoPage()
        {
            _bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
            _input.TextChanged += (_, __) =>
            {
                _hint.Text = When.Parse(_input.Text, DateTime.Now).Label;
                _foot.Show(Store.Data.Todos.Count > 0 || _hint.Text != "");   // в пустом списке подсказка о сроке тоже нужна
            };
            var filter = UI.Tabs(new[] { ("all", "Все"), ("today", "Сегодня"), ("flag", "Важные") }, _filter, k => { _filter = k; Render(); Motion.Cascade(_list, 10, 0); });
            var top = UI.Grid("*,a,a").Add(_input, UI.IconBtn("\uE710", Add, 13, 30, "Добавить").At(0, 1).M(4, 0, 6, 0), filter.At(0, 2));
            var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 4) };
            _clear = UI.Pill("Убрать выполненные", ClearDone).Small();
            _foot = UI.Grid("a,*,a,a").Add(
                new Grid { Width = 90, VerticalAlignment = VerticalAlignment.Center }.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Hex("#24FFFFFF") }, _bar),
                _footer.At(0, 1).M(10, 0, 0, 0), _hint.At(0, 2).M(0, 0, 8, 0), _clear.At(0, 3));
            _foot.Height = 24;
            Content = UI.Grid(null, "a,*,a").M(8, 0, 8, 0).Add(top, scroll.At(1, 0), _foot.At(2, 0));
            Daily.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (Visible) Render(); }));
        }

        public override void OnShown() => Render();

        void Add()
        {
            if (Daily.AddTodo(_input.Text) != null) _input.Text = "";
        }

        void ClearDone()
        {
            foreach (var d in Store.Data.Todos.Where(x => x.Done).ToList()) Store.Data.Todos.Remove(d);
            Daily.Notify();
        }

        void Render()
        {
            _list.Children.Clear();
            var all = Store.Data.Todos;
            var items = Daily.Sorted(all.Where(t => (!S.TodoHideDone || !t.Done)
                && (_filter == "all" || _filter == "flag" && t.Flag || _filter == "today" && t.Due is DateTime d && d.Date <= DateTime.Today))).ToList();
            if (items.Count == 0)
                _list.Children.Add(_filter == "all"
                    ? UI.Empty("\uE73E", "Всё сделано", "Срок, время и повтор пиши словами: «по будням 9:00 зарядка». Восклицательный знак — важная.")
                    : UI.Text(_filter == "today" ? "На сегодня ничего не осталось" : "Важных задач нет", 12.5, false, UI.Dim).M(4, 8, 0, 0));
            foreach (var t in items) _list.Children.Add(Row(t));
            int done = all.Count(x => x.Done), left = all.Count - done;
            _footer.Text = $"{left} осталось · {done} выполнено";
            _foot.Show(all.Count > 0 || _hint.Text != "");
            _clear.Show(done > 0);
            Motion.To(_bar, WidthProperty, all.Count == 0 ? 0 : 90.0 * done / all.Count, 420);
        }

        FrameworkElement Row(TodoItem t)
        {
            var chk = new CheckBox { Style = UI.St("RoundCheck"), IsChecked = t.Done, VerticalAlignment = VerticalAlignment.Center };
            var text = UI.Text(t.Text, 13, false, t.Done ? UI.Faint : Brushes.White).Own();
            if (t.Done) text.TextDecorations = TextDecorations.Strikethrough;
            // отметка успевает «выпрыгнуть», и только потом список перестраивается
            chk.Click += (_, __) => { bool on = chk.IsChecked == true; UI.After(on ? 260 : 0, () => Daily.Complete(t, on)); };
            var flag = UI.IconBtn(t.Flag ? "\uE735" : "\uE734", () => { t.Flag = !t.Flag; Daily.Notify(); }, 11, 24, t.Flag ? "Не важная" : "Важная");
            if (t.Flag) flag.Foreground = UI.Hex("#FFD60A");
            var body = UI.Grid("a,*,a").Add(chk, text.At(0, 1).M(10, 0, 4, 0));
            if (t.Due is DateTime at)
                body.Children.Add(UI.Text((t.Repeat != null ? "↻ " : "") + When.Name(at, t.DueTime), 11, t.Overdue, t.Overdue ? UI.Hex("#FF6961") : UI.Dim).M(8, 0, 4, 0).At(0, 2));
            return UI.HoverRow(body, t.Flag ? flag : null,
                t.Flag ? null : flag, UI.IconBtn("\uE74D", () => { Store.Data.Todos.Remove(t); Daily.Notify(); }, 11, 24, "Удалить"));
        }
    }

    // =====================================================================
    //  Привычки
    // =====================================================================
    public class HabitsPage : PageBase
    {
        readonly TextBox _input = UI.Box("Новая привычка: «Зарядка 8:00»");
        readonly StackPanel _list = new();
        readonly TextBlock _total = UI.Text("", 11.5, true, UI.Dim);

        /// <summary>Значок подбирается по названию — чтобы список не был одинаковым.</summary>
        static readonly (string Words, string Icon)[] Guess =
        {
            ("зарядк спорт трениров бег йог sport workout run gym пробіж", "💪"), ("чита книг read book", "📖"), ("вод water пить", "💧"), ("сон спать сплю sleep", "🌙"),
            ("англ язык учи learn мов урок вчи", "🧠"), ("прогул гул walk шаг крок", "🚶"), ("медит дых meditat дих", "🧘"), ("гитар музык пиан music", "🎵"), ("код програм code", "💻"),
            ("сахар слад sugar солод", "🍏"), ("витамин таблет vitamin вітамін", "💊"), ("убор clean приб", "🧹"), ("дневник писа write journal щоден", "✍️"),
        };

        public HabitsPage()
        {
            _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
            var top = UI.Grid("*,a,a").Add(_input, UI.IconBtn("\uE710", Add, 13, 30, "Добавить").At(0, 1).M(4, 0, 10, 0), _total.At(0, 2).M(0, 0, 4, 0));
            var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 7, 0, 0) };
            Content = UI.Grid(null, "a,*").M(8, 0, 8, 0).Add(top, scroll.At(1, 0));
            Daily.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (Visible) Render(); }));
        }

        public override void OnShown() => Render();

        void Add()
        {
            var w = When.Parse(_input.Text, DateTime.Now);
            var name = w.Text.Trim();
            if (name == "")
            {
                if (w.HasTime) App.Island.Toast("\uE7BA", "Напиши название привычки", "Например: Зарядка 8:00");
                return;
            }
            if (Store.Data.Habits.Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase))) { App.Island.Toast("\uE7BA", "Такая привычка уже есть", name); return; }
            var low = name.ToLowerInvariant();
            Store.Data.Habits.Add(new Habit
            {
                Name = Fmt.Cap(name), Remind = w.HasTime ? w.At.Value.ToString("HH:mm") : null,
                Icon = Guess.FirstOrDefault(g => g.Words.Split(' ').Any(low.Contains)).Icon ?? "✨",
            });
            _input.Text = "";
            Daily.Notify();
        }

        void Render()
        {
            _list.Children.Clear();
            var all = Store.Data.Habits;
            if (all.Count == 0)
            {
                var ideas = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var s in new[] { "Зарядка 8:00", "Чтение 21:00", "Прогулка" })
                    ideas.Children.Add(UI.Pill(s, () => { _input.Text = I18n.T(s); Add(); }).Small().M(3, 0, 3, 0));
                _list.Children.Add(UI.Empty("\uE73A", "Привычки", "Отмечай каждый день — серия растёт. Начни с одной.", ideas));
                _total.Text = "";
                return;
            }
            _total.Text = $"{all.Count(h => h.DoneOn(DateTime.Today))} / {all.Count} сегодня";
            foreach (var h in all) _list.Children.Add(Row(h));
        }

        FrameworkElement Row(Habit h)
        {
            var week = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 6; i >= 0; i--)
            {
                var day = DateTime.Today.AddDays(-i);
                bool on = h.DoneOn(day);
                var label = UI.Text(Fmt.Cap(Fmt.Ru.DateTimeFormat.GetShortestDayName(day.DayOfWeek)), 10, true, on ? UI.Res("AccentTextBrush") : UI.Dim).HA(HorizontalAlignment.Center);
                var dot = new Border
                {
                    Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand, ToolTip = day.ToString("d MMMM", Fmt.Ru),
                    Background = on ? UI.Res("AccentBrush") : UI.Hex("#14FFFFFF"), BorderBrush = UI.Res(i == 0 && !on ? "RimBrush" : "SoftRimBrush"), BorderThickness = new Thickness(1), Child = label,
                };
                dot.MouseLeftButtonUp += (_, e) => { Daily.Check(h, day); e.Handled = true; };
                week.Children.Add(dot);
            }
            int run = Daily.Streak(h);
            return UI.HoverRow(UI.Grid("a,*,a,a").Add(
                new TextBlock { Text = h.Icon, FontSize = 17, FontFamily = new FontFamily("Segoe UI Emoji"), VerticalAlignment = VerticalAlignment.Center, Width = 26 },
                UI.Col(UI.Text(h.Name, 13, true).Own(), h.Remind == null ? null : UI.Text("⏰ " + h.Remind, 10.5, false, UI.Dim)).VA(VerticalAlignment.Center).At(0, 1).M(4, 0, 6, 0),
                UI.Text(run > 0 ? $"🔥 {run}" : "", 12, true, UI.Hex("#FF9F0A")).At(0, 2).M(0, 0, 10, 0),
                week.At(0, 3)), null,
                UI.IconBtn("\uE74D", () => { Store.Data.Habits.Remove(h); Daily.Notify(); }, 11, 24, "Удалить привычку"));
        }
    }

    // =====================================================================
    //  Вода
    // =====================================================================
    public class WaterPage : PageBase
    {
        const double GlassW = 92, GlassH = 136;
        readonly TextBlock _big = UI.Text("0.0", 34, true), _goal = UI.Text("", 14, false, UI.Dim), _info = UI.Text("", 12, false, UI.Dim), _pct = UI.Text("", 17, true);
        readonly WrapPanel _cups = new();
        readonly Grid _chart = new();
        readonly LiveArt _glass = new LiveArt(LiveKind.Water, GlassW, GlassH, 24) { Energy = 0.35 }.Tint(Color.FromRgb(0x6C, 0xD2, 0xFF), Color.FromRgb(0x0F, 0x68, 0xDC));
        string _view = "day";

        public WaterPage()
        {
            // стакан рисует ядро: волны, пузырьки и блики на дне; глоток раскачивает воду
            var cup = new Grid { Width = GlassW, Height = GlassH, Margin = new Thickness(10, 0, 0, 0) }.Add(_glass, _pct.HA(HorizontalAlignment.Center));

            _goal.VerticalAlignment = VerticalAlignment.Bottom;
            var left = UI.Col(UI.Row(_big, _goal.M(6, 0, 0, 7)), _info, _cups.M(0, 12, 0, 0)).VA(VerticalAlignment.Center);
            var right = UI.Grid(null, "a,*").Add(
                UI.Tabs(new[] { ("day", "День"), ("week", "Неделя") }, _view, k => { _view = k; Render(); Motion.Cascade(_chart, 0, 14, 12); }).HA(HorizontalAlignment.Right), _chart.At(1, 0).M(0, 8, 0, 4));
            // кнопки в узком острове переносятся на вторую строку, а графику всегда остаётся место
            left.MaxWidth = 264;
            Content = UI.Grid("a,a,*").Add(cup, left.At(0, 1).M(18, 0, 0, 0), right.At(0, 2).M(16, 0, 10, 0));
            Water.Changed += () => { if (Visible) Render(); };
        }

        public override void OnShown() => Render();

        void Render()
        {
            Motion.Text(_big, Fmt.Liters(Water.TodayMl));
            _goal.Text = $"/ {Fmt.Liters(S.WaterGoal)} л";
            _info.Text = Water.Progress >= 1 ? "Цель выполнена 🎉" : Water.NextReminder is DateTime next ? $"Напомню в {next:HH:mm}" : "Сегодня";
            _pct.Text = Math.Round(Water.Progress * 100) + "%";
            _glass.Value = Water.Progress;

            _cups.Children.Clear();
            _cups.Children.Add(UI.Pill(UI.IconLabel("\uE710", S.WaterCup + " мл"), () => Water.Drink(S.WaterCup), true, "Выпить стакан"));
            foreach (var v in new[] { 100, 500 }.Where(v => v != S.WaterCup)) _cups.Children.Add(UI.Pill("+" + v, () => Water.Drink(v), false, v + " мл").M(6, 0, 0, 4));
            _cups.Children.Add(UI.IconBtn("\uE7A7", Water.Undo, 13, 30, "Отменить последний стакан").M(4, 0, 0, 0));

            _chart.Children.Clear();
            _chart.ColumnDefinitions.Clear();
            if (_view == "week") Week(); else Hours();
        }

        void Hours()
        {
            var hours = Water.Hourly();
            int from = Math.Clamp(S.WaterFrom, 0, 23), to = Math.Clamp(S.WaterTo, from + 1, 24), max = Math.Max(S.WaterCup * 2, hours.Max());
            for (int h = from; h < to; h++)
                Bar(hours[h] / (double)max, h == DateTime.Now.Hour, (h - from) % 3 == 0 ? h.ToString("00") : "", $"{h}:00 — {hours[h]} мл", 9);
        }

        void Week()
        {
            var by = Store.Data.Water.GroupBy(w => w.Time.Date).ToDictionary(g => g.Key, g => g.Sum(w => w.Ml));
            double max = Math.Max(S.WaterGoal, by.Count == 0 ? 1 : by.Values.Max());
            for (int i = 6; i >= 0; i--)
            {
                var d = DateTime.Today.AddDays(-i);
                int ml = by.GetValueOrDefault(d);
                Bar(ml / max, i == 0, Fmt.Cap(Fmt.Ru.DateTimeFormat.GetShortestDayName(d.DayOfWeek)), $"{d:d.MM} — {Fmt.Liters(ml)} л", 18);
            }
        }

        void Bar(double part, bool now, string label, string tip, double width)
        {
            int col = _chart.ColumnDefinitions.Count;
            _chart.ColumnDefinitions.Add(new ColumnDefinition());
            _chart.Children.Add(UI.Grid(null, "*,14").Add(
                new Border
                {
                    Width = width, CornerRadius = new CornerRadius(Math.Min(6, width / 2)), VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(4, part * 84), ToolTip = tip,
                    Background = UI.Hex(part <= 0 ? "#1EFFFFFF" : now ? "#64D2FF" : "#0A84FF"),
                },
                UI.Text(label, 9.5, now, now ? Brushes.White : UI.Faint).HA(HorizontalAlignment.Center).At(1, 0)).At(0, col));
        }
    }

    // =====================================================================
    //  Заметки: несколько листов
    // =====================================================================
    public class NotesPage : PageBase
    {
        const int Max = 6;
        readonly TextBox _box = new()
        {
            AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, CaretBrush = Brushes.White,
            FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0),
        };
        readonly TextBlock _info = UI.Text("", 11, false, UI.Faint);
        readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
        int _at;
        bool _loading;

        static List<string> More => Store.Data.NotesMore;
        static int Count => 1 + More.Count;
        static string Get(int i) => (i == 0 ? Store.Data.Notes : More[i - 1]) ?? "";
        static void Put(int i, string v) { if (i == 0) Store.Data.Notes = v; else More[i - 1] = v; }

        public NotesPage()
        {
            _box.Template = Ago.PlainBox();
            _box.SelectionBrush = UI.Res("AccentBrush");
            _box.Tag = I18n.T("Пиши — сохраняется само");
            _box.TextChanged += (_, __) =>
            {
                if (_loading) return;
                Put(_at, _box.Text);
                Store.SaveData();
                Info();
                Tabs();
            };
            var foot = UI.Grid("*,a,a,a,a,a").Add(_info,
                UI.IconBtn("\uE8A7", () => { App.Island.Collapse(); NotesWindow.Open(); }, 12, 26, "Открыть большим окном").At(0, 5),
                UI.IconBtn("\uE787", () => Insert(DateTime.Now.ToString("d MMMM, HH:mm", Fmt.Ru)), 12, 26, "Вставить дату и время").At(0, 1),
                UI.IconBtn("\uE73A", ToTodo, 12, 26, "Выделенные строки (или текущую) — в задачи").At(0, 2),
                UI.IconBtn("\uE8C8", () => { if (_box.Text != "") { ClipboardService.I.CopyBack(_box.Text); App.Island.Toast("\uE8C8", "Заметка скопирована", null); } }, 12, 26, "Копировать всё").At(0, 3),
                UI.IconBtn("\uE74D", Remove, 12, 26, "Удалить лист").At(0, 4));
            Content = UI.Grid(null, "a,*,a").M(8, 0, 8, 0).Add(_tabs.M(0, 0, 0, 6), _box.At(1, 0), foot.At(2, 0).M(4, 2, 0, 0));
            // заметку дописали из бота, поиска или MCP, а лист открыт: без этого следующая буква стёрла бы дописанное
            Daily.NoteAdded += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!Visible || _at != 0) return;
                int caret = _box.CaretIndex;
                Open(0);
                _box.CaretIndex = Math.Min(caret, _box.Text.Length);
            }));
        }

        public override void OnShown() => Open(Math.Min(_at, Count - 1));

        void Open(int i)
        {
            _at = i;
            _loading = true;
            if (_box.Text != Get(i))
            {
                _box.Text = Get(i);
                // отмена (Ctrl+Z) — только внутри листа: иначе она вернула бы текст соседнего и записала его сюда
                _box.IsUndoEnabled = false;
                _box.IsUndoEnabled = true;
            }
            _loading = false;
            Info();
            Tabs();
        }

        void Info()
        {
            int words = _box.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
            _info.Text = $"{words} сл. · {_box.Text.Length} симв.";
        }

        void Tabs()
        {
            _tabs.Children.Clear();
            for (int i = 0; i < Count; i++)
            {
                int k = i;
                var first = Get(i).Split('\n').FirstOrDefault(l => l.Trim() != "")?.Trim() ?? I18n.T(i == 0 ? "Заметка" : "Новый лист");
                _tabs.Children.Add(UI.Pill(new TextBlock { Text = first, MaxWidth = 72, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "no-translate" }, () => Open(k)).Small().Chosen(i == _at).M(0, 0, 4, 0));
            }
            if (Count < Max) _tabs.Children.Add(UI.IconBtn("\uE710", () => { More.Add(""); Open(Count - 1); App.Island.TakeKeyboard(_box); }, 11, 24, "Новый лист"));
        }

        void Insert(string s) { int at = _box.SelectionStart; _box.SelectedText = s; _box.SelectionLength = 0; _box.CaretIndex = at + s.Length; }

        void ToTodo()
        {
            var text = _box.SelectedText.Trim();
            if (text == "" && _box.Text != "") text = _box.GetLineText(Math.Max(0, _box.GetLineIndexFromCharacterIndex(_box.CaretIndex))).Trim();
            var lines = text.Split('\n').Select(l => l.Trim(' ', '-', '•', '\r', '\t')).Where(l => l != "").Take(20).ToList();
            foreach (var l in Enumerable.Reverse(lines)) Daily.AddTodo(l);
            if (lines.Count > 0) App.Island.Toast("\uE73A", "Добавлено в задачи", lines.Count == 1 ? lines[0] : lines.Count.ToString());
        }

        void Remove()
        {
            var gone = Get(_at);
            if (_at > 0) More.RemoveAt(_at - 1);
            else if (More.Count > 0) { Store.Data.Notes = More[0]; More.RemoveAt(0); }
            else Store.Data.Notes = "";
            Store.SaveData();
            // текст не пропадает совсем: он остаётся в буфере обмена
            if (gone.Trim() != "") { ClipboardService.I.CopyBack(gone); App.Island.Toast("\uE74D", "Лист удалён", "Текст — в буфере обмена"); }
            Open(Math.Min(_at, Count - 1));
        }
    }
}
