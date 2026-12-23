using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
    /// <summary>Заметки и дела: листы слева, текст посередине, задачи справа. Всё то же, что в островке и боте.</summary>
    public sealed class NotesWindow : ServiceWindow
    {
        readonly StackPanel _sheets = new(), _todos = new();
        readonly TextBox _text = new() { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, FontSize = 15, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(4), SelectionBrush = UI.Hex("#5A6A85") };
        readonly MarkdownView _view = new(15);
        readonly ScrollViewer _page;
        readonly TextBox _find = UI.Box("Найти в заметках"), _todo = UI.Box("Новая задача: завтра в 9 позвонить");
        readonly TextBlock _info = UI.Text("", 11.5, false, Soft);
        readonly Border _left, _right;
        readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(500) };
        CancellationTokenSource _ai;
        string _before;
        int _at;
        bool _loading, _read, _done;

        static List<string> More => Store.Data.NotesMore;
        static int Count => 1 + More.Count;
        static string Get(int i) => (i == 0 ? Store.Data.Notes : More[i - 1]) ?? "";
        static void Put(int i, string v) { if (i == 0) Store.Data.Notes = v; else More[i - 1] = v; }

        public static void Open() => ServiceWindow.Show("notes", () => new NotesWindow());

        NotesWindow() : base("notes", "Заметки и дела", "\uE70B", 1080, 700, 520, 420)
        {
            _info.Own();
            _page = new ScrollViewer { Content = _view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Padding = new Thickness(6, 4, 10, 4) };
            var read = UI.IconBtn("\uE890", null, 13, 30, "Читать с оформлением (Ctrl+E)");
            void Read() { _read = !_read; read.Content = _read ? "\uE70F" : "\uE890"; if (_read) _view.Set(_text.Text); _page.Show(_read); _text.Show(!_read); if (!_read) _text.Focus(); }
            read.Click += (_, __) => Read();
            var ai = UI.IconBtn("\uE945", null, 13, 30, "Помощь ИИ с этим листом");
            ai.Click += (_, __) => Menu(ai, Helps());
            var more = UI.IconBtn("\uE712", null, 13, 30, "Ещё");
            more.Click += (_, __) => Menu(more, Extra());
            foreach (var b in new[] { read, ai, more }) Tools.Children.Add(b);

            _text.TextChanged += (_, __) => { if (_loading) return; Put(_at, _text.Text); Info(); _save.Stop(); _save.Start(); };
            _save.Tick += (_, __) => { _save.Stop(); Store.SaveData(); Sheets(); };
            _find.TextChanged += (_, __) => Sheets();
            var add = UI.Pill(UI.IconLabel("\uE710", "Новый лист"), Add, false, "Ctrl+N");
            _left = new Border { Width = 220, Background = Side, Child = UI.Grid(null, "a,a,*").M(10, 4, 10, 10).Add(add, _find.At(1, 0).M(0, 10, 0, 8), new ScrollViewer { Content = _sheets, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.At(2, 0)) };

            _todo.KeyDown += (_, e) => { if (e.Key != Key.Enter || _todo.Text.Trim() == "") return; Daily.AddTodo(_todo.Text); _todo.Text = ""; };
            var tabs = UI.Tabs(new[] { ("open", "Сделать"), ("done", "Готово") }, "open", k => { _done = k == "done"; Todos(); }, 28, 12);
            _right = new Border { Width = 300, Background = Side, Child = UI.Grid(null, "a,a,*").M(14, 6, 12, 12).Add(UI.Grid("*,a").Add(UI.Text("Задачи", 14, true).VA(VerticalAlignment.Center), tabs.At(0, 1)), _todo.At(1, 0).M(0, 10, 0, 8), new ScrollViewer { Content = _todos, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.At(2, 0)) };

            var sheet = new Grid(); sheet.Children.Add(_text); sheet.Children.Add(_page);
            var mid = UI.Grid(null, "*,a").M(20, 4, 20, 10).Add(sheet, _info.M(6, 6, 0, 0).At(1, 0));
            Body.Children.Add(UI.Grid("a,*,a").Add(_left, mid.At(0, 1), _right.At(0, 2)));

            SizeChanged += (_, __) => { _left.Show(ActualWidth > 640); _right.Show(ActualWidth > 860); };
            Action todos = () => Dispatcher.BeginInvoke(new Action(Todos));
            // бот, поиск или помощник дописали заметку: показываем её, не теряя место курсора
            Action notes = () => Dispatcher.BeginInvoke(new Action(() => { if (_at == 0 && _text.Text != Get(0)) { int c = _text.CaretIndex; Go(0); _text.CaretIndex = Math.Min(c, _text.Text.Length); } else Sheets(); }));
            Daily.Changed += todos; Daily.NoteAdded += notes;
            Closed += (_, __) => { Daily.Changed -= todos; Daily.NoteAdded -= notes; _ai?.Cancel(); Store.SaveData(); };
            Activated += (_, __) => { if (_at < Count && _text.Text != Get(_at)) Go(_at); };
            PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                if (e.Key == Key.N) Add(); else if (e.Key == Key.E) Read(); else if (e.Key == Key.F) _find.Focus(); else return;
                e.Handled = true;
            };
            Go(0); Todos();
            Loaded += (_, __) => _text.Focus();
        }

        void Add() { More.Add(""); Go(Count - 1); _text.Focus(); }

        void Go(int i)
        {
            _at = Math.Clamp(i, 0, Count - 1);
            _loading = true;
            _text.Text = Get(_at);
            // отмена (Ctrl+Z) — только внутри листа
            _text.IsUndoEnabled = false; _text.IsUndoEnabled = true;
            _loading = false;
            if (_read) _view.Set(_text.Text);
            Info(); Sheets();
        }

        void Info()
        {
            int words = _text.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
            _info.Text = $"{words} {I18n.T("сл.")} · {_text.Text.Length} {I18n.T("симв.")} · {I18n.T("сохранено")}";
        }

        void Sheets()
        {
            _sheets.Children.Clear();
            var q = _find.Text.Trim();
            var all = Enumerable.Range(0, Count).Select(i => (I: i, T: Get(i))).ToList();
            if (q.Length > 1) { var score = Rust.Seek(q, all.Select(a => a.T).ToList()); all = all.Where((_, k) => score[k] > 0.55f).ToList(); }
            foreach (var (i, t) in all)
            {
                var lines = t.Split('\n').Select(l => l.Trim(' ', '#', '*', '-', '\r', '\t')).Where(l => l != "").Take(2).ToList();
                var name = UI.Text(lines.Count > 0 ? lines[0] : I18n.T(i == 0 ? "Заметка" : "Новый лист"), 13, i == _at).Own(); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var col = UI.Col(name);
                if (lines.Count > 1) { var sub = UI.Text(lines[1], 11.5, false, Soft).Own(); sub.TextTrimming = TextTrimming.CharacterEllipsis; col.Children.Add(sub.M(0, 2, 0, 0)); }
                var row = new Border { Child = col, Background = i == _at ? Line : Brushes.Transparent, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand };
                row.MouseEnter += (_, __) => { if (i != _at) row.Background = Card; };
                row.MouseLeave += (_, __) => { if (i != _at) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonUp += (_, __) => Go(i);
                _sheets.Children.Add(row);
            }
        }

        void Todos()
        {
            _todos.Children.Clear();
            var list = _done ? Store.Data.Todos.Where(t => t.Done).Take(60).ToList() : Daily.Sorted(Store.Data.Todos.Where(t => !t.Done)).ToList();
            foreach (var t in list)
            {
                var check = new CheckBox { Style = UI.St("RoundCheck"), IsChecked = t.Done, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
                check.Click += (_, __) => { Daily.Complete(t, check.IsChecked == true); Todos(); };
                var words = UI.Text(t.Text, 13, false, t.Done ? Soft : null).Own().Wrap();
                var col = UI.Col(words);
                if (t.Due is { } due) col.Children.Add(UI.Text(Fmt.Cap(due.ToString(t.DueTime ? "ddd, d MMM · HH:mm" : "ddd, d MMM", Fmt.Ru)), 11.5, false, t.Overdue ? UI.Hex("#E0957F") : Soft).Own().M(0, 2, 0, 0));
                var tools = UI.Row(UI.IconBtn(t.Flag ? "\uE735" : "\uE734", () => { t.Flag = !t.Flag; Daily.Notify(); }, 11, 26, "Важное"), UI.IconBtn("\uE711", () => { Store.Data.Todos.Remove(t); Daily.Notify(); }, 10, 26, "Удалить"));
                if (!t.Flag) tools.Opacity = 0;
                var row = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 5, 0, 5), Child = UI.Grid("a,*,a").Add(check, col.At(0, 1), tools.VA(VerticalAlignment.Top).At(0, 2)) };
                row.MouseEnter += (_, __) => tools.Opacity = 1; row.MouseLeave += (_, __) => { if (!t.Flag) tools.Opacity = 0; };
                _todos.Children.Add(row);
            }
            if (list.Count == 0) _todos.Children.Add(UI.Text(_done ? "Здесь появятся сделанные задачи." : "Всё сделано.", 12.5, false, Soft).Wrap().M(0, 6, 0, 0));
        }

        // ------------------------------------------------------------------

        IEnumerable<(string, string, string, Action)> Helps()
        {
            if (_ai != null) { yield return ("\uE71A", "Остановить", null, () => _ai?.Cancel()); yield break; }
            if (_before != null) yield return ("\uE7A7", "Вернуть как было", null, () => { _text.Text = _before; _before = null; });
            yield return ("\uE70F", "Исправить ошибки", null, () => _ = Help("Исправь опечатки, грамматику и пунктуацию. Смысл, стиль и разметку не меняй."));
            yield return ("\uE8E4", "Навести порядок", "заголовки, списки, ничего не потерять", () => _ = Help("Приведи заметку в порядок: заголовки, списки, абзацы в Markdown. Ничего не выбрасывай и не придумывай."));
            yield return ("\uE8FD", "Сократить", null, () => _ = Help("Сократи до сути, сохрани все факты, даты и числа."));
            yield return ("\uE8C1", "Перевести", "на английский или с него", () => _ = Help("Если текст на английском — переведи на " + (I18n.Current == "uk" ? "украинский" : "русский") + ", иначе переведи на английский. Разметку сохрани."));
            yield return ("\uE73A", "Достать задачи", "появятся в списке справа", () => _ = ToTodos());
        }

        async Task Help(string what)
        {
            var src = _text.SelectedText.Trim() != "" ? _text.SelectedText : _text.Text;
            bool part = src != _text.Text;
            int from = _text.SelectionStart, len = _text.SelectionLength, sheet = _at;
            if (src.Trim() == "") return;
            if (await Ask(what + "\nВерни только готовый текст, без пояснений.\n\n" + src) is not { Length: > 0 } res || sheet != _at) return;
            _before = _text.Text;
            if (part && from + len <= _text.Text.Length) { _text.Select(from, len); _text.SelectedText = res; } else _text.Text = res;
            if (_read) _view.Set(_text.Text);
        }

        async Task ToTodos()
        {
            if (_text.Text.Trim() == "") return;
            if (await Ask("Выпиши из заметки дела, которые нужно сделать. По одному на строку, коротко, со сроком словами, если он есть. Если дел нет — пустой ответ.\n\n" + _text.Text) is not { } res) return;
            var lines = res.Split('\n').Select(l => l.Trim(' ', '-', '•', '*', '\r', '\t')).Where(l => l.Length > 2).Take(20).ToList();
            foreach (var l in Enumerable.Reverse(lines)) Daily.AddTodo(l);
            _done = false; Todos();
            App.Island?.Toast("\uE73A", lines.Count == 0 ? "Дел не нашлось" : "Добавлено в задачи", lines.Count == 0 ? null : lines.Count.ToString());
        }

        async Task<string> Ask(string ask)
        {
            _ai = new CancellationTokenSource();
            _info.Text = I18n.T("ИИ работает…");
            try { return Ai.StripThink(await Ai.Ask(new List<AiMessage> { new("user", ask) }, null, _ai.Token)).Trim(); }
            catch (OperationCanceledException) { return null; }
            catch (Exception e) { App.Island?.Toast("", "ИИ не ответил", e.Message); return null; }
            finally { _ai = null; Info(); }
        }

        IEnumerable<(string, string, string, Action)> Extra()
        {
            yield return ("\uE787", "Вставить дату и время", null, () => { _text.SelectedText = DateTime.Now.ToString("d MMMM, HH:mm", Fmt.Ru); _text.CaretIndex = _text.SelectionStart + _text.SelectionLength; });
            yield return ("\uE8C8", "Скопировать лист", null, () => { ClipboardService.I.CopyBack(_text.Text); App.Island?.Toast("", "Скопировано", null); });
            yield return ("\uE74E", "Сохранить файлом", null, () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { FileName = I18n.T("Заметка") + ".md", Filter = "*.md|*.md|*.txt|*.txt" };
                if (d.ShowDialog() == true) File.WriteAllText(d.FileName, _text.Text, new UTF8Encoding(false));
            });
            yield return ("\uE8BD", "Обсудить в чате", null, () => ChatWindow.Open(I18n.T("Вот моя заметка. Прочитай и скажи, что можно улучшить:") + "\n\n" + _text.Text));
            yield return (null, "", null, null);
            yield return ("\uE74D", _at == 0 ? "Очистить лист" : "Удалить лист", "вернуть можно 15 секунд", () =>
            {
                int i = _at; var gone = Get(i);
                if (i == 0) Store.Data.Notes = ""; else More.RemoveAt(i - 1);
                Store.SaveData();
                Go(Math.Min(i, Count - 1));
                if (gone.Trim() != "") Undo(i, gone);
            });
        }

        void Undo(int i, string text)
        {
            var back = UI.Pill("Вернуть удалённый лист", null).Small();
            var bar = (Grid)_info.Parent;
            back.Click += (_, __) => { bar.Children.Remove(back); if (i == 0) Store.Data.Notes = text + (Store.Data.Notes == "" ? "" : "\n" + Store.Data.Notes); else More.Insert(Math.Min(i - 1, More.Count), text); Store.SaveData(); Go(i); };
            back.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(back.At(1, 0));
            UI.After(15000, () => bar.Children.Remove(back));
        }
    }
}
