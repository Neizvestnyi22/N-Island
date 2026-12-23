using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Чат с ИИ отдельным окном: разговоры слева, лента и поле справа.</summary>
    public sealed partial class ChatWindow : ServiceWindow
    {
        readonly ChatFeed _feed = new(false);
        readonly Composer _say;
        readonly StackPanel _rows = new();
        readonly TextBox _find = UI.Box("Поиск по разговорам");
        readonly Border _side;
        readonly TextBlock _title = UI.Text("", 13, true);
        readonly Button _model, _mode, _persona;
        readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(220) };
        ChatDoc _doc;
        bool _stars, _wantSide = true;

        public static void Open(string prompt = null, ChatDoc doc = null)
        {
            var w = ServiceWindow.Show("chat", () => new ChatWindow());
            if (doc != null) w.Go(doc);
            if (!string.IsNullOrWhiteSpace(prompt)) { w.Go(Chats.New()); w._say.Send(prompt); }
        }

        ChatWindow() : base("chat", "Чат", "\uE8BD", 1040, 740, 460, 420)
        {
            _title.Own(); _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.VerticalAlignment = VerticalAlignment.Center;
            Head.Children.Clear();
            Head.Children.Add(UI.Grid("a,*").Add(UI.IconBtn("\uE700", () => { _wantSide = _side.Visibility != Visibility.Visible; Fit(); }, 13, 30, "Список разговоров (Ctrl+B)").M(-6, 0, 8, 0), _title.At(0, 1)));
            Tools.Children.Add(UI.IconBtn("\uE720", () => SlipstreamPill.Toggle(), 13, 30, Slipstream.Name + " — управлять компьютером голосом (Ctrl+Alt+S)"));
            Tools.Children.Add(UI.IconBtn("\uE717", () => CallWindow.Toggle(_feed.Session), 13, 30, "Позвонить: говорить с помощником вслух (Ctrl+D)"));
            var more = UI.IconBtn("\uE712", null, 13, 30, "Ещё");
            more.Click += (_, __) => Menu(more, DocMenu(_doc));
            Tools.Children.Add(UI.IconBtn("\uE790", () => ShowLook(), 13, 30, "Оформление: тема, фон, ширина, шрифт"));
            Tools.Children.Add(more);

            _say = new Composer(() => _feed.Session, false) { EditLast = _feed.EditLast, Before = Check, Commands = Commands };
            Button Chip(string tip, Func<IEnumerable<(string, string, string, Action)>> items)
            {
                var b = UI.Pill("", null, false, tip).Small(); b.Background = Brushes.Transparent; b.Foreground = Soft; b.FontSize = 12;
                b.Click += (_, __) => Menu(b, items(), true, 290);
                return b;
            }
            _model = Chip("Модель для этого разговора", Models);
            _mode = Chip("Что помощнику можно делать самому", Modes);
            _persona = Chip("Роль помощника", Personas);
            foreach (var b in new[] { _model, _mode, _persona }) _say.Extra.Children.Add(b);

            _feed.Say = t => _say.Send(t);
            _feed.Open = Go;
            _feed.Empty = Hello;

            var add = UI.Pill(UI.IconLabel("\uE70F", "Новый разговор"), () => Go(Chats.New()), false, "Ctrl+N");
            add.HorizontalContentAlignment = HorizontalAlignment.Left;
            _find.TextChanged += (_, __) => { _wait.Stop(); _wait.Start(); };
            _wait.Tick += (_, __) => { _wait.Stop(); List(); };
            var stars = UI.IconBtn("\uE734", null, 12, 30, "Только избранные ответы");
            stars.Click += (_, __) => { _stars = !_stars; stars.Content = _stars ? "\uE735" : "\uE734"; List(); };
            var scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var foot = UI.Row(
                UI.IconBtn("\uE82F", () => App.ShowSettings("aimem"), 13, 32, "Что помощник помнит"),
                UI.IconBtn("\uE90F", () => App.ShowSettings("aiagent"), 13, 32, "Инструменты и разрешения"),
                UI.IconBtn("\uE720", () => App.ShowSettings("voice"), 13, 32, "Голос"),
                UI.IconBtn("\uE713", () => App.ShowSettings("ai"), 13, 32, "Настройки ИИ"));
            _side = new Border { Width = 252, Background = Side, Child = UI.Grid(null, "a,a,*,a").M(10, 4, 10, 8).Add(add, UI.Grid("*,a").Add(_find, stars.At(0, 1).M(4, 0, 0, 0)).At(1, 0).M(0, 10, 0, 8), scroll.At(2, 0), foot.At(3, 0).M(0, 6, 0, 0)) };

            _say.MaxWidth = 780;
            var main = UI.Grid(null, "*,a,a").Add(_feed, _say.At(1, 0).M(20, 0, 20, 0), (_foot = UI.Text("ИИ может ошибаться. Важное проверяй.", 10.5, false, Soft)).HA(HorizontalAlignment.Center).M(0, 6, 0, 8).At(2, 0));
            var grid = UI.Grid("a,*,a").Add(_side, main.At(0, 1), _look.At(0, 2));
            Dress();
            Action look = () => Dispatcher.BeginInvoke(new Action(Dress)); ChatLook.Changed += look; Closed += (_, __) => ChatLook.Changed -= look;
            Activated += (_, __) => { if (S.ChatTheme == "auto" && ChatLook.Make(ChatLook.Current, "").Light != ChatLook.Chat.Light) ChatLook.Renew(); };
            Body.Children.Add(grid);
            Body.AllowDrop = true; Body.Drop += (_, e) => _say.Dropped(e);

            SizeChanged += (_, __) => Fit();
            PreviewKeyDown += Keys;
            PreviewMouseWheel += (_, e) => { if (Keyboard.Modifiers != ModifierKeys.Control) return; e.Handled = true; Bigger(Math.Sign(e.Delta)); };
            Action changed = () => Dispatcher.BeginInvoke(new Action(() => { List(); Marks(); }));
            Chats.Changed += changed;
            // разговор островка меняется из Telegram и самого островка
            Action main_ = () => Dispatcher.BeginInvoke(new Action(() => { if (_doc?.Id == "main") _feed.Refresh(); }));
            Ai.ChatChanged += main_;
            Closed += (_, __) => { Readout.Stop(); Chats.Changed -= changed; Ai.ChatChanged -= main_; _feed.Session?.Save(); };
            Go(Chats.All.FirstOrDefault(d => d.Id != "main" && d.Updated > DateTime.Now.AddHours(-8)) ?? Chats.New());
            Loaded += (_, __) => _say.Box.Focus();
        }

        void Fit() => _side.Show(_wantSide && ActualWidth > (_look.Visibility == Visibility.Visible ? 940 : 700));

        void Bigger(int by) { S.AiFontSize = Math.Clamp(S.AiFontSize + by, 10, 22); _feed.Rebuild(); }

        void Keys(object _, KeyEventArgs e)
        {
            var mod = Keyboard.Modifiers;
            if (mod == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.N: Go(Chats.New()); break;
                    case Key.F: _wantSide = true; Fit(); _find.Focus(); break;
                    case Key.Oem2 or Key.Divide: Keys_(); break;
                    case Key.D: CallWindow.Toggle(_feed.Session); break;
                    case Key.B: _wantSide = _side.Visibility != Visibility.Visible; Fit(); break;
                    case Key.OemPlus or Key.Add: Bigger(1); break;
                    case Key.OemMinus or Key.Subtract: Bigger(-1); break;
                    default: return;
                }
                e.Handled = true;
            }
            else if (mod == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C && _doc != null)
            {
                AiMessage last; lock (_doc.Messages) last = _doc.Messages.LastOrDefault(m => m.Role == "assistant");
                if (last != null) { ClipboardService.I.CopyBack(last.Text); App.Island?.Toast("", "Скопировано", null); }
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _find.IsKeyboardFocusWithin) { _find.Text = ""; _say.Box.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape && _feed.Session?.Busy == true) { _feed.Session.Stop(); e.Handled = true; }
        }

        bool Check()
        {
            if (Ai.Ready(_feed.Session.Provider, out var why)) return true;
            App.Island?.Toast("", "ИИ не настроен", why);
            App.ShowSettings("ai");
            return false;
        }

        void Go(ChatDoc d)
        {
            _doc = d;
            if (_feed.Session is { } was) { was.Changed -= Busy; was.Done -= Ready; }
            var s = ChatSession.For(d);
            s.Changed += Busy; s.Done += Ready;
            _feed.Bind(s);
            _say.Box.Text = d.Draft ?? ""; _say.Box.CaretIndex = _say.Box.Text.Length;
            Marks(); List();
            _say.Box.Focus();
        }
        AiStep _told;
        void Busy() => Dispatcher.BeginInvoke(new Action(() =>
        {
            _say.Mark();
            if (_feed.Session?.Waiting is { } w && w != _told && !IsActive) { _told = w; App.Island?.Toast("\uE7BA", "Помощник ждёт разрешения", I18n.T(w.Title)); }
        }));
        void Ready(AiMessage m) => Dispatcher.BeginInvoke(new Action(() => { if (Call.Active != null) return; if (IsActive && Environment.ProcessorCount > 4 && !S.AiReadAloud) Readout.Prepare(m.Text); if (!IsActive) App.Island?.Toast("\uE8BD", "Ответ готов", Chats.Name(_doc.Title)); }));

        void Marks()
        {
            var s = _feed.Session;
            if (s == null) return;
            _title.Text = _doc.Temporary ? I18n.T("Временный разговор") : _doc.Title == "" ? I18n.T("Новый разговор") : Chats.Name(_doc.Title);
            bool ok = Ai.Ready(s.Provider, out _);
            _model.Content = UI.Text((ok ? "" : "○ ") + I18n.T(s.Provider.Name) + " · " + Short(s.Model), 12, false, Soft).Own();
            _mode.Content = ModeNames.First(m => m.Key == (s.Mode is "chat" or "auto" ? s.Mode : "ask")).Name;
            _persona.Content = Ai.Personas.FirstOrDefault(p => p.Key == (_doc.Persona != "" ? _doc.Persona : S.AiPersona))?.Name ?? "Обычный";
            _say.Mark();
        }
        static string Short(string model) { var m = (model ?? "").Split('/')[^1]; return m.Length > 28 ? m[..28] + "…" : m; }

        // ------------------------------------------------------------------
        //  Меню
        // ------------------------------------------------------------------

        static readonly (string Key, string Name, string About)[] ModeNames =
        {
            ("chat", "Только ответы", "ничего не делает на компьютере"),
            ("ask", "Спрашивает", "смотрит сам, перед каждым изменением спрашивает"),
            ("auto", "Делает сам", "спрашивает только о важном: команды, отправка, удаление"),
        };

        void Set(Action a) { a(); if (_doc.Messages.Count > 0) Chats.Save(_doc, touch: false); Marks(); }

        IEnumerable<(string, string, string, Action)> Modes() => ModeNames.Select(m => (m.Key == _feed.Session.Mode ? "\uE73E" : "", m.Name, m.About, (Action)(() => Set(() => _doc.Mode = m.Key))));

        IEnumerable<(string, string, string, Action)> Personas() => Ai.Personas.Select(p => (p.Key == (_doc.Persona != "" ? _doc.Persona : S.AiPersona) ? "\uE73E" : "", p.Name, (string)null, (Action)(() => Set(() => _doc.Persona = p.Key))));

        IEnumerable<(string, string, string, Action)> Models()
        {
            yield return (_doc.Provider == "" ? "\uE73E" : "", "Как в настройках", Ai.Current.Name + " · " + Ai.Model(Ai.Current), () => Set(() => _doc.Provider = _doc.Model = ""));
            yield return (null, "", null, null);
            foreach (var p in Ai.All.Where(p => Ai.Ready(p, out _)))
                yield return (_doc.Provider == p.Key ? "\uE73E" : "", p.Name, Short(_doc.Provider == p.Key && _doc.Model != "" ? _doc.Model : Ai.Model(p)), () =>
                {
                    Set(() => { if (_doc.Provider != p.Key) _doc.Model = ""; _doc.Provider = p.Key; });
                    var all = Ai.CachedModels(p);
                    if (all.Count > 1) Menu(_model, new (string, string, string, Action)[] { (null, "Модель", null, null) }.Concat(all.Take(60).Select(m => (m == _feed.Session.Model ? "\uE73E" : "", m, (string)null, (Action)(() => Set(() => _doc.Model = m))))), true, 320);
                });
            yield return (null, "", null, null);
            yield return ("\uE710", "Подключить другую", "Groq, Gemini, OpenRouter, свой сервер…", () => App.ShowSettings("ai"));
        }

        IEnumerable<(string, string, string, Action)> DocMenu(ChatDoc d)
        {
            if (d.Id != "main")
            {
                yield return (d.Pinned ? "\uE77A" : "\uE718", d.Pinned ? "Открепить" : "Закрепить", null, () => { d.Pinned = !d.Pinned; Chats.Save(d, touch: false); });
                yield return ("\uE70F", "Переименовать", null, () => Rename(d));
                yield return ("\uE8B7", "В папку…", null, () => Dispatcher.BeginInvoke(new Action(() => Menu(_find, MoveTo(d)))));
            }
            yield return ("\uE8EE", "Копия разговора", null, () => Go(Chats.Branch(d, d.Messages.Count)));
            yield return ("\uE8A5", "Сохранить как Markdown", null, () => Save(d, false));
            yield return ("\uE774", "Сохранить как веб-страницу", null, () => Save(d, true));
            yield return ("\uE8C8", "Скопировать весь", null, () => { ClipboardService.I.CopyBack(Chats.Export(d, false)); App.Island?.Toast("", "Скопировано", null); });
            yield return ("\uE8FD", "Кратко подвести итог", "что решили и что осталось", () => { Go(d); _say.Send(I18n.T("Подведи короткий итог этого разговора: что выяснили, что решили, что осталось сделать.")); });
            yield return ("\uE727", "Временный разговор", "не сохранится и не попадёт в поиск", () => Go(Chats.New(true)));
            yield return (null, "", null, null);
            yield return ("\uE74D", d.Id == "main" ? "Очистить разговор" : "Удалить", d.Id == "main" ? null : "файл попадёт в Корзину", () => { ChatSession.For(d).Stop(); Chats.Delete(d); if (d.Id == "main") _feed.Rebuild(); else if (_doc == d) Go(Chats.New()); });
        }

        static void Save(ChatDoc d, bool html)
        {
            var name = string.Concat(Chats.Name(d.Title == "" ? "chat" : d.Title).Split(Path.GetInvalidFileNameChars()));
            var ext = html ? ".html" : ".md";
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name + ext, Filter = "*" + ext + "|*" + ext };
            if (dlg.ShowDialog() == true) File.WriteAllText(dlg.FileName, Chats.Export(d, html), new UTF8Encoding(false));
        }

        // ------------------------------------------------------------------
        //  Список разговоров
        // ------------------------------------------------------------------

        ChatDoc _renaming;
        void Rename(ChatDoc d) { _renaming = d; _wantSide = true; Fit(); List(); }

        void List()
        {
            _rows.Children.Clear();
            var q = _find.Text.Trim();
            if (_stars)
            {
                foreach (var d in Chats.All)
                {
                    List<AiMessage> good; lock (d.Messages) good = d.Messages.Where(m => m.Star).ToList();
                    foreach (var m in good) _rows.Children.Add(Item(Chats.Name(d.Title), m.Text, false, () => Go(d)));
                }
                if (_rows.Children.Count == 0) _rows.Children.Add(UI.Text("Отмечай звёздочкой ответы, к которым хочешь вернуться.", 12, false, Soft).Wrap().M(8, 8, 8, 0));
                return;
            }
            if (q.Length > 1)
            {
                var hits = Chats.Search(q);
                foreach (var h in hits.Take(40)) _rows.Children.Add(Item(Chats.Name(h.Chat.Title), h.Text, false, () => Go(h.Chat)));
                if (hits.Count == 0) _rows.Children.Add(UI.Text("Ничего не нашлось", 12, false, Soft).M(8, 8, 8, 0));
                return;
            }
            Rows();
        }

        void Row_(ChatDoc d, double left = 0)
        {
                if (d == _renaming)
                {
                    var box = UI.Box("Название"); box.Text = Chats.Name(d.Title);
                    void Keep() { if (_renaming != d) return; _renaming = null; if (box.Text.Trim() != "") d.Title = box.Text.Trim(); Chats.Save(d, touch: false); List(); }
                    box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keep(); else if (e.Key == Key.Escape) { _renaming = null; List(); } };
                    box.LostKeyboardFocus += (_, __) => Keep();
                    box.Loaded += (_, __) => { box.Focus(); box.SelectAll(); };
                    _rows.Children.Add(box.M(0, 2, 0, 2));
                    return;
                }
                var row = Item(d.Title == "" ? I18n.T("Новый разговор") : Chats.Name(d.Title), null, d == _doc, () => Go(d), d);
                if (left > 0) row.Margin = new Thickness(left, 1, 0, 1);
                _rows.Children.Add(row);
        }

        Border Item(string title, string text, bool on, Action go, ChatDoc d = null)
        {
            var t = UI.Text(title, 12.5).Own(); t.TextTrimming = TextTrimming.CharacterEllipsis;
            var col = UI.Col(t);
            if (text != null) { var s = UI.Text(text.Length > 160 ? text[..160] + "…" : text, 11, false, Soft).Own().Wrap(); s.MaxHeight = 44; col.Children.Add(s.M(0, 2, 0, 0)); }
            var more = UI.IconBtn("\uE712", null, 11, 24, "Ещё");
            more.Opacity = 0;
            var g = UI.Grid("*,a").Add(col.VA(VerticalAlignment.Center));
            if (d != null) { more.Click += (_, __) => Menu(more, DocMenu(d)); g.Add(more.At(0, 1)); }
            var row = new Border { Child = g, Background = on ? Line : Brushes.Transparent, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, d == null ? 7 : 4, 4, d == null ? 7 : 4), Margin = new Thickness(0, 1, 0, 1), MinHeight = 32, Cursor = Cursors.Hand };
            row.MouseEnter += (_, __) => { more.Opacity = 1; if (!on) row.Background = Card; };
            row.MouseLeave += (_, __) => { more.Opacity = 0; if (!on) row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += (_, e) => { if (!more.IsMouseOver) go(); };
            row.MouseRightButtonUp += (_, e) => { if (d != null) { e.Handled = true; Menu(row, DocMenu(d)); } };
            return row;
        }

        // ------------------------------------------------------------------

        FrameworkElement Hello()
        {
            var pet = new Mascot { Width = 84, Height = 84, HorizontalAlignment = HorizontalAlignment.Center };
            var tips = new (string Glyph, string Title, string Ask)[]
            {
                ("\uE7F4", "Объяснить, что на экране", "Посмотри на экран и объясни, что там происходит и что можно сделать дальше."),
                ("\uE774", "Найти и сравнить", "Найди в интернете свежие отзывы и сравни: "),
                ("\uE8B7", "Разобраться с файлами", "Найди в Загрузках большие файлы, которые давно не открывались, и предложи, что с ними сделать. Ничего не удаляй."),
                ("\uE8D6", "Рассказать о песне", "Что сейчас играет? Расскажи о песне и её тексте."),
            };
            var grid = UI.Grid("*,*", "a,a");
            for (int i = 0; i < tips.Length; i++)
            {
                var t = tips[i];
                var c = new Border { Background = Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(i % 2 == 0 ? 0 : 5, 0, i % 2 == 0 ? 5 : 0, 10), Cursor = Cursors.Hand, Child = UI.Grid("26,*").Add(UI.Icon(t.Glyph, 14, Soft).HA(HorizontalAlignment.Left).VA(VerticalAlignment.Center), UI.Text(t.Title, 13).Wrap().VA(VerticalAlignment.Center).At(0, 1)) };
                c.MouseEnter += (_, __) => c.Background = Line; c.MouseLeave += (_, __) => c.Background = Card;
                c.MouseLeftButtonUp += (_, __) => { var ask = I18n.T(t.Ask); if (ask.EndsWith(' ')) { _say.Box.Text = ask; _say.Box.CaretIndex = ask.Length; _say.Box.Focus(); } else _say.Send(ask); };
                grid.Children.Add(c.At(i / 2, i % 2));
            }
            return UI.Col(pet, UI.Text("Чем помочь?", 22, true).HA(HorizontalAlignment.Center).M(0, 10, 0, 6), UI.Text(_doc?.Temporary == true ? "Этот разговор исчезнет, когда закроешь окно." : "Спроси, приложи файл или попроси сделать что-то на компьютере.", 13, false, Soft).Wrap().HA(HorizontalAlignment.Center).M(0, 0, 0, 24), grid).M(0, 70, 0, 0);
        }
    }
}
