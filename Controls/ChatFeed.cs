using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>
    /// Лента разговора: сообщения, действия помощника, разрешения и вопросы. Одна и та же в островке (compact) и в отдельном окне.
    /// Готовые сообщения не перерисовываются — меняется только живой ответ внизу.
    /// </summary>
    public sealed class ChatFeed : Grid
    {
        static Settings S => Store.Settings;
        readonly bool _compact;
        ChatLook L => _compact ? ChatLook.Island : ChatLook.Chat;
        readonly StackPanel _col;
        readonly StackPanel _list = new(), _live = new(), _tail = new();
        readonly ScrollViewer _scroll;
        readonly Button _down;
        readonly List<(AiMessage M, FrameworkElement El)> _shown = new();
        readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        MarkdownView _words;
        readonly Dictionary<AiStep, StepRow> _rows = new();
        StackPanel _liveSteps;
        FrameworkElement _ask; object _askFor;
        ChatSession _s;
        int _first;
        bool _dirty, _stick = true;
        const int Page = 40;

        public ChatSession Session => _s;
        /// <summary>Нажали на подсказку продолжения или пример.</summary>
        public Action<string> Say = _ => { };
        /// <summary>Что показать в пустом разговоре.</summary>
        public Func<FrameworkElement> Empty;
        public Action<ChatDoc> Open;
        double Size => Math.Clamp(S.AiFontSize, 10, 22) + (_compact ? 0 : 1);

        public ChatFeed(bool compact)
        {
            _compact = compact;
            var col = _col = new StackPanel { MaxWidth = compact ? double.PositiveInfinity : ChatLook.Wide, Margin = compact ? new Thickness(2, 0, 8, 4) : new Thickness(24, 8, 24, 16) };
            col.Children.Add(_list); col.Children.Add(_live); col.Children.Add(_tail);
            _scroll = new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            _scroll.ScrollChanged += (_, e) =>
            {
                if (e.ExtentHeightChange == 0) _stick = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 24;
                else if (_stick) _scroll.ScrollToEnd();
                _down.Show(!_stick);
            };
            _down = UI.IconBtn("\uE74B", () => { _stick = true; _scroll.ScrollToEnd(); }, 12, 32, "К последнему сообщению");
            _down.Background = L.Card; _down.HA(HorizontalAlignment.Center).VA(VerticalAlignment.Bottom).M(0, 0, 0, 10);
            _down.Show(false);
            Children.Add(_scroll); Children.Add(_down);
            _tick.Tick += (_, __) => { if (!_dirty) { if (_s?.Busy != true) _tick.Stop(); return; } _dirty = false; Refresh(); };
            Loaded += (_, __) => { if (_s != null) { _s.Changed -= OnChanged; _s.Changed += OnChanged; Refresh(); } };
            Unloaded += (_, __) => { if (_s != null) _s.Changed -= OnChanged; _tick.Stop(); };
        }

        void OnChanged() => Dispatcher.BeginInvoke(new Action(() => { _dirty = true; if (!_tick.IsEnabled) _tick.Start(); }));

        public void Bind(ChatSession s)
        {
            if (_s != null) _s.Changed -= OnChanged;
            _s = s;
            if (s != null) s.Changed += OnChanged;
            Rebuild();
        }

        /// <summary>Сменили тему или ширину: лента перерисовывается, место в разговоре остаётся.</summary>
        public void Dress()
        {
            if (_compact) return;
            double up = _scroll.ScrollableHeight - _scroll.VerticalOffset; bool stick = _stick; int first = _first;
            _col.MaxWidth = ChatLook.Wide; _down.Background = L.Card;
            Background = L.Wall();
            _shown.Clear(); _list.Children.Clear(); ClearLive(); _first = first; Refresh();
            _stick = stick; UpdateLayout(); if (stick) _scroll.ScrollToEnd(); else _scroll.ScrollToVerticalOffset(Math.Max(0, _scroll.ScrollableHeight - up));
        }

        public void Rebuild()
        {
            _shown.Clear(); _list.Children.Clear();
            ClearLive();
            _first = -1; _stick = true;
            Refresh();
            _scroll.ScrollToEnd();
        }

        void ClearLive() { _live.Children.Clear(); _words = null; _liveSteps = null; _rows.Clear(); _ask = null; _askFor = null; }

        public void Refresh()
        {
            if (_s == null) return;
            List<AiMessage> all;
            lock (_s.Doc.Messages) all = _s.Doc.Messages.ToList();
            if (_first < 0 || _first > all.Count) _first = Math.Max(0, all.Count - Page);
            var want = all.Skip(_first).ToList();
            int same = 0;
            while (same < want.Count && same < _shown.Count && ReferenceEquals(want[same], _shown[same].M)) same++;
            for (int i = _shown.Count - 1; i >= same; i--) { _list.Children.Remove(_shown[i].El); _shown.RemoveAt(i); }
            if (_list.Children.Count > _shown.Count) _list.Children.RemoveAt(0);   // кнопка «Показать раньше»
            for (int i = same; i < want.Count; i++)
            {
                var el = Message(want[i], _first + i);
                _shown.Add((want[i], el)); _list.Children.Add(el);
            }
            if (_first > 0)
            {
                var more = UI.Pill($"Показать раньше · {_first}", () => { double was = _scroll.ScrollableHeight - _scroll.VerticalOffset; _first = Math.Max(0, _first - Page); _shown.Clear(); _list.Children.Clear(); _stick = false; Refresh(); UpdateLayout(); _scroll.ScrollToVerticalOffset(_scroll.ScrollableHeight - was); });
                _list.Children.Insert(0, more.HA(HorizontalAlignment.Center).M(0, 4, 0, 10));
            }
            Live();
            Tail(all);
            if (_stick) _scroll.ScrollToEnd();
        }

        // ------------------------------------------------------------------
        //  Живой ответ
        // ------------------------------------------------------------------

        void Live()
        {
            if (!_s.Busy) { if (_live.Children.Count > 0) ClearLive(); return; }
            if (_words == null)
            {
                _liveSteps = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
                _words = new MarkdownView(Size, _compact);
                _live.Children.Add(_liveSteps); _live.Children.Add(_words);
                _live.Children.Add(Dots());
                _live.Margin = new Thickness(0, 6, 0, 10);
            }
            foreach (var s in _s.Steps.ToArray())
            {
                if (!_rows.TryGetValue(s, out var row)) { _rows[s] = row = new StepRow(s, L, true); _liveSteps.Children.Add(row); }
                row.Update();
            }
            _words.Set(_s.Live);
            object want = (object)_s.Waiting ?? _s.Question;
            if (!Equals(want, _askFor))
            {
                if (_ask != null) _live.Children.Remove(_ask);
                _askFor = want;
                _ask = _s.Waiting is { } w ? Approval(w) : _s.Question is { } q ? Question(q, _s.Options) : null;
                if (_ask != null) { _live.Children.Insert(2, _ask); _stick = true; }
            }
            _live.Children[^1].Show(want == null);
        }

        FrameworkElement Dots()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(1, 6, 0, 4) };
            for (int i = 0; i < 3; i++)
            {
                var d = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = L.Soft, Margin = new Thickness(0, 0, 5, 0), Opacity = 0.25 };
                var a = new DoubleAnimation(0.25, 0.9, TimeSpan.FromMilliseconds(520)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 170), EasingFunction = new SineEase() };
                Timeline.SetDesiredFrameRate(a, 20);
                d.Loaded += (_, __) => d.BeginAnimation(OpacityProperty, a);
                d.Unloaded += (_, __) => d.BeginAnimation(OpacityProperty, null);
                row.Children.Add(d);
            }
            return row;
        }

        /// <summary>Карточка разрешения: что именно будет сделано — целиком, без сокращений.</summary>
        FrameworkElement Approval(AiStep s)
        {
            var what = new TextBox { Text = s.What, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = L.Ink, FontSize = 12.5, FontFamily = new FontFamily("Cascadia Mono, Consolas"), MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Tag = "no-translate" };
            var col = UI.Col(UI.Text(I18n.T(s.Title) + "?", 13.5, true).Own());
            if (s.What != "") col.Children.Add(what.M(0, 6, 0, 0));
            var yes = UI.Pill("Разрешить", () => _s.Allow(AiAnswer.Once)); yes.Background = L.Main; yes.Foreground = L.MainInk;
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(yes.M(0, 0, 8, 0));
            if (s.Risk < 2) row.Children.Add(UI.Pill("Разрешать до конца ответа", () => _s.Allow(AiAnswer.Always)).M(0, 0, 8, 0));
            row.Children.Add(UI.Pill("Не надо", () => _s.Allow(AiAnswer.No)));
            col.Children.Add(row);
            return new Border { Background = L.Card, BorderBrush = L.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 6), Child = col };
        }

        FrameworkElement Question(string q, string[] options)
        {
            var col = UI.Col(UI.Text(q, 13.5, true).Own().Wrap());
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var o in options) { var b = UI.Pill(UI.Text(o, 12.5).Own().Wrap(), () => _s.Say(o)); b.MaxWidth = 420; row.Children.Add(b.M(0, 0, 8, 6)); }
            col.Children.Add(row);
            var box = UI.Box("Свой ответ…");
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter && box.Text.Trim() != "") { e.Handled = true; _s.Say(box.Text.Trim()); } };
            col.Children.Add(box.M(0, 4, 0, 0));
            return new Border { Background = L.Card, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 6), Child = col };
        }

        void Tail(List<AiMessage> all)
        {
            _tail.Children.Clear();
            if (_s.Busy) return;
            if (_s.Error is { } bad)
            {
                var row = UI.Grid("a,*,a").Add(UI.Icon("\uE7BA", 14, L.Warn).VA(VerticalAlignment.Top).M(0, 2, 10, 0), UI.Text(bad, 12.5).Wrap().At(0, 1), UI.IconBtn("\uE713", () => App.ShowSettings("ai"), 12, 28, "Настройки ИИ").At(0, 2));
                _tail.Children.Add(new Border { Background = L.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 8, 9), Margin = new Thickness(0, 6, 0, 6), Child = row });
            }
            if (all.Count == 0) { if (_s.Error == null && Empty != null) _tail.Children.Add(Empty()); return; }
            if (all[^1] is { Role: "assistant", Next: { Length: > 0 } next })
            {
                var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
                foreach (var n in next) { var b = UI.Pill(UI.Text(n, _compact ? 11 : 12).Own().Wrap(), () => Say(n)); b.MaxWidth = 380; row.Children.Add(b.M(0, 0, 7, 7)); }
                _tail.Children.Add(row);
            }
        }

        // ------------------------------------------------------------------
        //  Готовые сообщения
        // ------------------------------------------------------------------

        FrameworkElement Message(AiMessage m, int index) => m.Role == "user" ? Mine(m, index) : Shape == "card" ? new Border { Child = Theirs(m, index), Background = L.Card, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 14, 6), Margin = new Thickness(0, 4, 0, 8) } : Theirs(m, index);
        string Shape => _compact ? "bubble" : S.ChatShape;

        static void Copy(string s) { ClipboardService.I.CopyBack(s); App.Island?.Toast("", "Скопировано", null); }
        Button Small(string glyph, string tip, Action a) { var b = UI.IconBtn(glyph, a, 11, _compact ? 22 : 26, tip); return b; }

        static void OnHover(FrameworkElement area, UIElement tools)
        {
            tools.Opacity = 0;
            area.MouseEnter += (_, __) => tools.Opacity = 1;
            area.MouseLeave += (_, __) => tools.Opacity = 0;
            // с клавиатуры кнопки тоже должны быть видны
            tools.IsKeyboardFocusWithinChanged += (_, e) => tools.Opacity = (bool)e.NewValue ? 1 : 0;
        }

        FrameworkElement Mine(AiMessage m, int index)
        {
            var body = new StackPanel();
            var files = _s.Files(m);
            foreach (var f in files.Where(f => f.Kind == "image"))
            {
                var img = new BitmapImage();
                img.BeginInit(); img.StreamSource = new System.IO.MemoryStream(f.Data); img.DecodePixelWidth = 520; img.CacheOption = BitmapCacheOption.OnLoad; img.EndInit(); img.Freeze();
                body.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }, Height = Math.Min(200, 260.0 * img.PixelHeight / Math.Max(1, img.PixelWidth)), Width = 260, Margin = new Thickness(0, 2, 0, 6), HorizontalAlignment = HorizontalAlignment.Left });
            }
            foreach (var name in (m.Files ?? new()).Where(n => !files.Any(f => f.Kind == "image" && f.Name == n))) body.Children.Add(UI.IconLabel("\uE723", name, 11.5).Own().M(0, 1, 0, 4));
            if (m.Source == "tg") body.Children.Add(UI.Text("Из Telegram", 10.5, false, L.Soft).M(0, 0, 0, 2));
            if (m.Text != "")
            {
                var t = Txt.Selectable(m.Text.Length > 6000 ? m.Text[..6000] + "…" : m.Text, Size, L.Ink).Own(); t.SelectionBrush = L.Pick; if (!_compact && ChatLook.Font is { } font) t.FontFamily = font;
                body.Children.Add(t);
            }
            var bubble = new Border { Background = L.Bubble, CornerRadius = new CornerRadius(16, 16, 5, 16), Padding = new Thickness(13, 8, 13, 9), MaxWidth = _compact ? 440 : 600, HorizontalAlignment = HorizontalAlignment.Right, Child = body };
            if (Shape == "plain") { bubble.Background = Brushes.Transparent; bubble.CornerRadius = default; bubble.BorderBrush = L.Main; bubble.BorderThickness = new Thickness(2, 0, 0, 0); bubble.Padding = new Thickness(12, 2, 0, 2); bubble.MaxWidth = double.PositiveInfinity; bubble.HorizontalAlignment = HorizontalAlignment.Left; }
            var tools = UI.Row(Small("\uE70F", "Исправить и отправить заново", () => EditIn(bubble, m)), Small("\uE8C8", "Скопировать", () => Copy(m.Text)));
            bool plain = Shape == "plain";
            var row = plain ? UI.Grid("*,a").M(0, 10, 0, 4).Add(bubble, tools.VA(VerticalAlignment.Top).At(0, 1))
                : UI.Grid("*,a,a").M(_compact ? 40 : 60, 6, 0, 6).Add(tools.VA(VerticalAlignment.Bottom).M(0, 0, 4, 2).At(0, 1), bubble.At(0, 2));
            row.Background = Brushes.Transparent;
            OnHover(row, tools);
            return row;
        }

        public void EditLast()
        {
            for (int i = _shown.Count - 1; i >= 0; i--)
                if (_shown[i].M.Role == "user") { EditIn(((Grid)_shown[i].El).Children.OfType<Border>().First(), _shown[i].M); return; }
        }

        void EditIn(Border bubble, AiMessage m)
        {
            if (_s.Busy) return;
            var was = bubble.Child;
            var box = new TextBox { Text = m.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = Size, MinWidth = 320, MaxHeight = 260, Background = Brushes.Transparent, Foreground = L.Ink, CaretBrush = L.Ink, BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            void Go() { int i; lock (_s.Doc.Messages) i = _s.Doc.Messages.FindIndex(x => ReferenceEquals(x, m)); _ = _s.Edit(i, box.Text); }
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; Go(); }
                if (e.Key == Key.Escape) { e.Handled = true; bubble.Child = was; }
            };
            var yes = UI.Pill("Отправить", Go).Small(); yes.Background = L.Main; yes.Foreground = L.MainInk;
            bubble.Child = UI.Col(box, UI.Row(yes, UI.Pill("Отмена", () => bubble.Child = was).Small().M(6, 0, 0, 0)).HA(HorizontalAlignment.Right).M(0, 8, 0, 2));
            box.Focus(); box.CaretIndex = box.Text.Length;
        }

        FrameworkElement Theirs(AiMessage m, int index)
        {
            var col = new StackPanel { Margin = new Thickness(0, 4, 0, 8), Background = Brushes.Transparent };
            if (m.Steps is { Count: > 0 } steps) col.Children.Add(Done(steps));
            var md = new MarkdownView(Size, _compact) { RunCode = c => Say(I18n.T("Выполни эту команду и покажи результат:") + "\n```powershell\n" + c + "\n```") };
            md.Set(m.Text);
            col.Children.Add(md);
            int At() { lock (_s.Doc.Messages) return _s.Doc.Messages.FindIndex(x => ReferenceEquals(x, m)); }
            var tools = UI.Row(
                Small("\uE8C8", "Скопировать ответ", () => Copy(m.Text)),
                Small("\uE767", "Прочитать вслух", () => Readout.Toggle(m, m.Text)),
                Small("\uE72C", "Ответить заново", () => _ = _s.Again(At())));
            if (m.Others is { Count: > 0 } others)
            {
                // варианты: ‹ 2/3 ›
                var back = Small("\uE76B", "Прошлый вариант", () => _s.Turn(m, -1)); var next = Small("\uE76C", "Следующий вариант", () => _s.Turn(m, 1));
                back.IsEnabled = m.Place > 0; next.IsEnabled = m.Place < others.Count; back.Opacity = back.IsEnabled ? 1 : 0.35; next.Opacity = next.IsEnabled ? 1 : 0.35;
                tools.Children.Insert(0, next); tools.Children.Insert(0, UI.Text($"{m.Place + 1}/{others.Count + 1}", 11, false, L.Soft).Own().VA(VerticalAlignment.Center)); tools.Children.Insert(0, back);
            }
            var star = Small(m.Star ? "\uE735" : "\uE734", "В избранное", null);
            star.Click += (_, __) => { int i = At(); if (i < 0) return; var now = _s.Doc.Messages[i]; _s.Replace(now, now with { Star = !now.Star }); };
            tools.Children.Add(star);
            var more = Small("\uE712", "Ещё", null);
            more.Click += (_, __) => ServiceWindow.Menu(more, More(m, At), true);
            tools.Children.Add(more);
            var info = string.Join(" · ", new[] { m.Model, m.Ms > 0 ? $"{m.Ms / 1000.0:0.0} {I18n.T("с")}" : null, m.In + m.Out > 0 ? $"{m.In + m.Out:N0} {I18n.T("ток.")}" : null, m.Cost > 0 ? "≈ " + Ai.Money(m.Cost) : null }.Where(x => !string.IsNullOrEmpty(x)));
            var foot = UI.Grid("a,*").Add(tools, UI.Text(info, 10.5, false, L.Soft).Own().VA(VerticalAlignment.Center).M(8, 0, 0, 0).At(0, 1)).M(-6, 2, 0, 0);
            col.Children.Add(foot);
            if (m.Star) foot.Opacity = 1; else OnHover(col, foot);
            col.MouseEnter += (_, __) => { if (!Readout.Reads(m)) Readout.Prepare(m.Text); };
            var voice = new ReadBar(m, m.Text, L); col.Children.Add(voice);
            return col;
        }

        static string Plain(string md) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(md, @"```[\s\S]*?```", " "), @"[*_`#>|]+|\]\([^)]*\)|\[", "");

        IEnumerable<(string, string, string, Action)> More(AiMessage m, Func<int> at)
        {
            yield return ("\uE8C8", "Скопировать без разметки", null, () => Copy(Plain(m.Text)));
            yield return ("\uE8A1", "Вставить в другое окно", "туда, где стоит курсор", () => _ = Insert(m.Text));
            yield return ("\uE70B", "В заметки", null, () => { Daily.AddNote(Plain(m.Text)); App.Island?.Toast("\uE70B", "Добавлено в заметки", null); });
            if (!_compact) yield return ("\uE8EE", "Новая ветка отсюда", "попробовать другой путь", () => { if (Chats.Branch(_s.Doc, at() + 1) is { } b) Open?.Invoke(b); });
            var others = Ai.All.Where(p => p.Key != _s.Provider.Key && Ai.Ready(p, out _)).Take(8).ToList();
            if (others.Count == 0) yield break;
            yield return (null, "", null, null);
            yield return (null, "Спросить другую модель", null, null);
            foreach (var p in others) yield return ("\uE8AB", p.Name, null, () => _ = Compare(at(), p));
        }

        async Task Insert(string text)
        {
            ClipboardService.I.CopyBack(text);
            if (Window.GetWindow(this) is ServiceWindow w) { w.Topmost = false; w.WindowState = WindowState.Minimized; }
            await Task.Delay(400);
            if (PcControl.Hotkey("ctrl+v") is { } bad) App.Island?.Toast("\uE8A1", "Не вставилось", bad);
        }

        /// <summary>Тот же вопрос другой модели: ответы рядом, выбрать можно любой.</summary>
        async Task Compare(int index, AiProvider p)
        {
            List<AiMsg> msgs;
            AiMessage was;
            lock (_s.Doc.Messages)
            {
                if (index < 1 || index >= _s.Doc.Messages.Count) return;
                was = _s.Doc.Messages[index];
                msgs = _s.Doc.Messages.Take(index).TakeLast(12).Select(x => new AiMsg(x.Role, x.Text + (x.Extra == null ? "" : "\n\n" + x.Extra))).ToList();
            }
            while (msgs.Count > 0 && msgs[0].Role != "user") msgs.RemoveAt(0);
            var view = _shown.FirstOrDefault(x => ReferenceEquals(x.M, was)).El as StackPanel;
            if (view == null || msgs.Count == 0) return;
            var md = new MarkdownView(Size, _compact);
            md.Set("…");
            using var cts = new CancellationTokenSource();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var card = new Border { BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 8, 8, 10), Margin = new Thickness(0, 8, 0, 4), Child = UI.Col(UI.Grid("*,a").Add(UI.Text(p.Name, 12, true, L.Soft).Own().VA(VerticalAlignment.Center), row.At(0, 1)), md.M(0, 6, 6, 0)) };
            view.Children.Add(card);
            row.Children.Add(Small("\uE711", "Убрать", () => { try { cts.Cancel(); } catch (ObjectDisposedException) { } view.Children.Remove(card); }));
            var sb = new System.Text.StringBuilder(); long at = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var r = await Ai.Talk(msgs, Ai.SystemPrompt("chat", _s.Doc.Persona), null, d =>
                {
                    string now;
                    lock (sb) { if (d == "") sb.Clear(); else sb.Append(d); now = sb.ToString(); }
                    if (Environment.TickCount64 - at < 90) return;
                    at = Environment.TickCount64;
                    Dispatcher.BeginInvoke(new Action(() => md.Set(Ai.StripThinkPartial(now))));
                }, null, cts.Token, p, null);
                var text = Ai.StripThink(r.Text);
                md.Set(text);
                row.Children.Insert(0, UI.Pill("Оставить этот", () => _s.Replace(was, was with { Text = text, Model = p.Name + " · " + Ai.Model(p), Ms = (int)sw.ElapsedMilliseconds, In = r.In, Out = r.Out, Next = null, Steps = null })).Small());
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { md.Set("⚠ " + e.Message); }
        }

        /// <summary>Свёрнутый список сделанного: «3 действия».</summary>
        FrameworkElement Done(List<AiStep> steps)
        {
            var body = new StackPanel();
            int bad = steps.Count(s => s.State is "bad" or "no");
            var arrow = UI.Icon("\uE76C", 9, L.Soft);
            var names = string.Join(", ", steps.Select(s => I18n.T(s.Title)).Distinct().Take(3)) + (steps.Select(s => s.Title).Distinct().Count() > 3 ? "…" : "");
            var head = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(0, 3, 8, 5), Child = UI.Row(arrow.VA(VerticalAlignment.Center).M(1, 0, 8, 0), UI.Text(I18n.T("Выполнено") + $" {steps.Count - bad}/{steps.Count} · " + names, 11.5, false, L.Soft).Own()) };
            head.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (body.Children.Count == 0) foreach (var s in steps) body.Children.Add(new StepRow(s, L));
                else body.Children.Clear();
                arrow.Text = body.Children.Count > 0 ? "\uE70D" : "\uE76C";
            };
            var all = UI.Col(head, body).M(0, 0, 0, 2);
            // картинки видно сразу, даже когда список действий свёрнут
            foreach (var s in steps) if (Shots.Make(s, L, _compact) is { } pic) all.Children.Add(pic);
            return all;
        }
    }

    /// <summary>Строка действия: значок состояния, название, главное. Нажатие показывает результат.</summary>
    public sealed class StepRow : Border
    {
        readonly AiStep _s; readonly ChatLook _l;
        readonly TextBlock _icon = UI.Icon("", 11), _text = UI.Text("", 12), _what = UI.Text("", 11.5), _ms = UI.Text("", 10.5);
        readonly StackPanel _col = new();
        string _state;
        FrameworkElement _more;
        readonly bool _alive;

        /// <param name="alive">Работа идёт сейчас: картинку покажет сама строка. В свёрнутом списке её показывает список.</param>
        public StepRow(AiStep s, ChatLook look, bool alive = false)
        {
            _s = s; _l = look; _alive = alive; _what.Foreground = _ms.Foreground = look.Soft;
            Background = Brushes.Transparent; CornerRadius = new CornerRadius(8); Padding = new Thickness(0, 3, 6, 3); Cursor = Cursors.Hand;
            _text.Text = I18n.T(s.Title); _text.Own(); _what.Own(); _ms.Own();
            _what.TextTrimming = TextTrimming.CharacterEllipsis;
            _col.Children.Add(UI.Grid("22,a,*,a").Add(_icon.VA(VerticalAlignment.Center).HA(HorizontalAlignment.Left), _text.At(0, 1), _what.M(8, 0, 8, 0).VA(VerticalAlignment.Center).At(0, 2), _ms.VA(VerticalAlignment.Center).At(0, 3)));
            Child = _col;
            MouseLeftButtonUp += (_, e) =>
            {
                if (_more != null) { _col.Children.Remove(_more); _more = null; return; }
                if (string.IsNullOrEmpty(_s.Result) && string.IsNullOrEmpty(_s.What)) return;
                var t = Txt.Selectable((_s.What.Length > 60 ? _s.What + "\n\n" : "") + (_s.Result.Length > 4000 ? _s.Result[..4000] + "…" : _s.Result), 11.5, _l.Text).Own();
                _more = new Border { Background = _l.Code, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(22, 4, 0, 6), Child = new ScrollViewer { Content = t, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
                _col.Children.Add(_more);
            };
            Update();
        }

        public void Update()
        {
            _what.Text = _s.What.Replace('\n', ' ');
            if (_state == _s.State) return;
            _state = _s.State;
            if (_alive && _state == "ok" && Shots.Make(_s, _l, false) is { } pic) _col.Children.Add(pic);
            _icon.Text = _state switch { "ok" => "\uE73E", "bad" => "\uE783", "no" => "\uE711", "wait" => "\uE7BA", _ => "\uE712" };
            _icon.Foreground = _state switch { "ok" => _l.Good, "bad" => _l.Bad, "wait" => _l.Warn, _ => _l.Soft };
            _ms.Text = _s.Ms > 400 ? $"{_s.Ms / 1000.0:0.0} {I18n.T("с")}" : "";
        }
    }
}
