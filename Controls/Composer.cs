using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    /// <summary>Поле сообщения: текст, голос, вложения. Общее для островка и окна чата.</summary>
    public sealed class Composer : Border
    {
        public readonly TextBox Box;
        public readonly Dictation Voice;
        readonly WrapPanel _chips = new();
        readonly List<ChatFile> _files = new();
        readonly Button _send, _plus;
        readonly StackPanel _extra = new() { Orientation = Orientation.Horizontal };
        readonly Func<ChatSession> _s;
        /// <summary>Перед отправкой: false — не отправлять.</summary>
        public Func<bool> Before = () => true;
        /// <summary>Место для кнопок режима и модели слева внизу.</summary>
        public StackPanel Extra => _extra;

        readonly bool _compact; readonly TextBlock _hint;
        ChatLook L => _compact ? ChatLook.Island : ChatLook.Chat;

        /// <summary>Цвета поля — по теме чата; в островке всегда тёмные.</summary>
        public void Dress()
        {
            Box.Foreground = Box.CaretBrush = L.Ink; Box.SelectionBrush = L.Pick; _hint.Foreground = L.Soft;
            _send.Background = L.Main; _send.Foreground = L.MainInk;
            Background = _compact ? UI.Hex("#1CFFFFFF") : L.Card; BorderBrush = _compact ? UI.Hex("#22FFFFFF") : L.Line;
        }

        public Composer(Func<ChatSession> session, bool compact)
        {
            _compact = compact;
            _s = session;
            Box = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = compact ? 62 : 220, FontSize = compact ? 13 : 14, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 4, 2, 4),
            };
            var hint = _hint = UI.Text("Напиши или скажи…", Box.FontSize); hint.IsHitTestVisible = false;
            Box.TextChanged += (_, __) => { hint.Show(Box.Text == ""); if (_s() is { } s) s.Doc.Draft = Box.Text; Mark(); Suggest(); };
            Box.LostKeyboardFocus += (_, __) => Shut();
            Box.PreviewKeyDown += Keys;
            DataObject.AddPastingHandler(Box, (_, e) => { if (Paste()) e.CancelCommand(); });
            Voice = new Dictation(Box, () => Send(), compact ? 28 : 32);
            _plus = UI.IconBtn("\uE710", null, 13, compact ? 28 : 32, "Приложить: файл, снимок экрана, звук");
            _plus.Click += (_, __) => ServiceWindow.Menu(_plus, Attach(), true, 270);
            _send = UI.IconBtn("\uE74A", () => { if (_s()?.Busy == true) _s().Stop(); else Send(); }, 13, compact ? 28 : 32, "Отправить");
            var field = new Grid(); field.Children.Add(hint.VA(VerticalAlignment.Center).M(5, 0, 0, 0)); field.Children.Add(Box);
            _chips.Show(false);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(compact ? 18 : 20);
            if (compact) { Padding = new Thickness(4, 3, 4, 3); Child = UI.Grid("a,*,a,a", "a,a").Add(_chips.At(0, 0, 4), _plus.VA(VerticalAlignment.Bottom).At(1, 0), field.At(1, 1).M(2, 0, 4, 0), Voice.VA(VerticalAlignment.Bottom).At(1, 2), _send.VA(VerticalAlignment.Bottom).M(4, 0, 0, 0).At(1, 3)); }
            else
            {
                Padding = new Thickness(10, 8, 8, 8);
                Child = UI.Grid("a,*,a,a", "a,a,a").Add(_chips.At(0, 0, 4), field.At(1, 0, 4).M(4, 0, 4, 6), _plus.At(2, 0), _extra.VA(VerticalAlignment.Center).M(4, 0, 0, 0).At(2, 1), Voice.At(2, 2), _send.M(6, 0, 0, 0).At(2, 3));
            }
            Dress();
            AllowDrop = true;
            Drop += (_, e) => Dropped(e);
            Mark();
        }

        public void Mark()
        {
            bool busy = _s()?.Busy == true;
            _send.Content = busy ? "\uE71A" : "\uE74A";
            _send.Opacity = busy || Box.Text.Trim() != "" || _files.Count > 0 ? 1 : 0.35;
            _send.ToolTip = I18n.T(busy ? "Остановить (Esc)" : "Отправить");
        }

        public Action EditLast = () => { };

        /// <summary>Команда, которую набирают через «/».</summary>
        public sealed record Slash(string Word, string Name, string Note, Action Act);
        public Func<IEnumerable<Slash>> Commands = Array.Empty<Slash>;
        System.Windows.Controls.Primitives.Popup _pop; List<Slash> _found = new(); int _at;

        /// <summary>Строка начинается с «/» — показываем подходящие команды и готовые просьбы.</summary>
        void Suggest()
        {
            var t = Box.Text;
            if (t.Length == 0 || t[0] != '/' || t.Length > 24 || t.Contains('\n') || !Box.IsKeyboardFocusWithin) { Shut(); return; }
            var q = t[1..].Trim();
            _found = Commands().Concat(Ai.Actions().Concat(Library).Select(a => new Slash(a.Name.ToLowerInvariant(), a.Name, null, () => Fill(a))))
                .Where(c => q == "" || c.Word.StartsWith(q, StringComparison.OrdinalIgnoreCase) || I18n.T(c.Name).Contains(q, StringComparison.CurrentCultureIgnoreCase) || c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .DistinctBy(c => c.Name).Take(q == "" ? 30 : 9).ToList();
            _at = 0;
            if (_found.Count == 0) Shut(); else Draw();
        }
        void Shut() { if (_pop != null) _pop.IsOpen = false; _found = new(); }

        void Draw()
        {
            var col = new StackPanel { Margin = new Thickness(5) };
            for (int i = 0; i < _found.Count; i++)
            {
                var c = _found[i]; int n = i;
                var row = new Border { Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(8), Background = i == _at ? L.Line : Brushes.Transparent, Cursor = Cursors.Hand, Child = UI.Grid("*,a").Add(UI.Text(c.Name, 12.5), UI.Text(c.Note ?? "", 11, false, L.Soft).Own().VA(VerticalAlignment.Center).At(0, 1)) };
                row.MouseEnter += (_, __) => { if (_at != n) { ((Border)col.Children[_at]).Background = Brushes.Transparent; _at = n; row.Background = L.Line; } };
                row.MouseLeftButtonDown += (_, e) => { e.Handled = true; Choose(n); };
                col.Children.Add(row);
            }
            _pop ??= new System.Windows.Controls.Primitives.Popup { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, StaysOpen = true, AllowsTransparency = true, VerticalOffset = -4 };
            var roll = new ScrollViewer { Content = col, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _pop.Child = new Border { Background = L.Card, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Width = 320, Child = roll };
            System.Windows.Documents.TextElement.SetForeground(_pop.Child, L.Ink); System.Windows.Documents.TextElement.SetFontFamily(_pop.Child, Box.FontFamily);
            _pop.IsOpen = true;
            if (_at > 6) roll.Loaded += (_, __) => ((FrameworkElement)col.Children[_at]).BringIntoView();
        }

        void Choose(int n) { var c = _found[n]; Shut(); Box.Text = ""; c.Act(); }

        /// <summary>Готовая просьба: с пропуском — встаёт в поле, без пропуска — отправляется.</summary>
        void Fill(AiAction a)
        {
            if (!a.Prompt.Contains('[')) { Use(a); return; }
            Box.Text = I18n.T(a.Prompt); Box.Focus();
            int from = Box.Text.IndexOf('['), to = Box.Text.IndexOf(']');
            if (from >= 0 && to > from) Box.Select(from, to - from + 1);
        }

        /// <summary>Просьбы на каждый день. В скобках — то, что вписывает человек.</summary>
        static readonly AiAction[] Library =
        {
            new("Объясни просто", "Объясни простыми словами, с примером из жизни: [что объяснить]"), new("Составь план", "Составь понятный план по шагам: [цель]"), new("Письмо", "Напиши вежливое короткое письмо: [кому и о чём]"),
            new("Идеи", "Придумай десять разных идей, лучшие три — первыми: [для чего]"), new("За и против", "Сравни доводы за и против и скажи, что выбрал бы ты: [решение]"), new("Сравни в таблице", "Сравни в таблице по главным свойствам: [что с чем]"),
            new("Проверь факт", "Проверь в интернете, правда ли это, и дай ссылки: [утверждение]"), new("Учи меня", "Научи меня этому по шагам, после каждого шага задавай вопрос и жди ответа: [тема]"), new("Код", "Напиши код с короткими пояснениями: [что он делает]"),
            new("Найди ошибку", "Найди ошибку, объясни причину и покажи исправленный код:\n[код]"), new("Рецепт", "Предложи блюдо из того, что есть, с количеством и временем: [продукты]"), new("Помоги с программой", "Покажи на экране, как это сделать: [что нужно]"),
        };

        void Keys(object _, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (_found.Count > 0 && _pop?.IsOpen == true && e.Key is Key.Up or Key.Down or Key.Tab or Key.Enter or Key.Escape)
            {
                e.Handled = true;
                if (e.Key is Key.Enter or Key.Tab) Choose(_at); else if (e.Key == Key.Escape) Shut();
                else { _at = (_at + (e.Key == Key.Up ? _found.Count - 1 : 1)) % _found.Count; Draw(); }
                return;
            }
            if (e.Key == Key.Enter && !shift && !ctrl) { e.Handled = true; Send(); }
            else if (e.Key == Key.Enter && ctrl) { e.Handled = true; Box.SelectedText = "\n"; Box.CaretIndex = Box.SelectionStart + 1; }
            else if (e.Key == Key.Escape && _s()?.Busy == true) { e.Handled = true; _s().Stop(); }
            else if (e.Key == Key.Up && Box.Text == "") { e.Handled = true; EditLast(); }
            else if (e.Key == Key.M && ctrl) { e.Handled = true; _ = Voice.Toggle(); }
            else if (e.Key == Key.V && ctrl && Paste()) e.Handled = true;
        }

        public void Send(string text = null)
        {
            var s = _s();
            if (s == null || s.Busy) return;
            var say = text ?? Box.Text;
            if (say.Trim() == "" && _files.Count == 0) return;
            if (!Before()) return;
            var files = text == null && _files.Count > 0 ? _files.ToList() : null;
            if (text == null) { Box.Text = ""; Voice.Sent(); _files.Clear(); Chips(); }
            Ears.Hush();
            _ = Go(s, say, files);
        }

        async Task Go(ChatSession s, string say, List<ChatFile> files)
        {
            var t = s.Send(say, files);
            Mark();
            await t;
            // не вышло ответить — вопрос возвращается в поле, а не теряется
            if (s.Lost is { } lost && _s() == s && Box.Text == "") { Box.Text = lost; Box.CaretIndex = lost.Length; if (files != null) { _files.AddRange(files); Chips(); } }
            s.Lost = null;
            Mark();
        }

        // ------------------------------------------------------------------
        //  Вложения
        // ------------------------------------------------------------------

        IEnumerable<(string, string, string, Action)> Attach()
        {
            yield return ("\uE723", "Файл или картинка", "можно перетащить или вставить Ctrl+V", Pick);
            yield return ("\uE7F4", "Снимок экрана", null, () => _ = Shot(0));
            yield return ("\uE737", "Снимок окна под чатом", null, () => _ = Shot(-1));
            yield return ("\uE767", "Послушать звук ПК", "15 секунд того, что играет", () => _ = Listen(true));
            yield return ("\uE720", "Записать с микрофона", "15 секунд", () => _ = Listen(false));
            if (Txt.ClipText() is { Length: > 0 } clip) yield return ("\uE77F", "Текст из буфера обмена", clip.Length > 60 ? clip[..60].Replace('\n', ' ') + "…" : clip.Replace('\n', ' '), () => Add(new ChatFile("text", I18n.T("Буфер обмена"), null, null, clip)));
            yield return (null, "", null, null);
            yield return (null, "Готовые просьбы", null, null);
            foreach (var a in Ai.Actions().Take(12)) yield return ("\uE945", a.Name, null, () => Use(a));
        }

        void Use(AiAction a)
        {
            var clip = Txt.ClipText();
            if (a.Prompt.Contains("{clip}") && string.IsNullOrWhiteSpace(clip)) { App.Island?.Toast("", "Буфер пуст", "Скопируй текст и нажми ещё раз"); return; }
            Send(AiPage.LangPrompt(a.Prompt).Replace("{clip}", clip));
        }

        void Pick()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "*.*|*.*" };
            if (d.ShowDialog() == true) foreach (var f in d.FileNames) AddPath(f);
        }

        public void AddPath(string path)
        {
            try { Add(ChatSession.FromPath(path)); }
            catch (Exception e) { App.Island?.Toast("\uE723", "Файл не приложен", e.Message); }
        }

        public void Dropped(DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files.Take(10)) AddPath(f);
            else if (e.Data.GetData(DataFormats.UnicodeText) is string t) Box.SelectedText = t;
        }

        bool Paste()
        {
            try
            {
                if (Clipboard.ContainsFileDropList()) { foreach (var f in Clipboard.GetFileDropList().Cast<string>().Take(10)) AddPath(f); return true; }
                if (!Clipboard.ContainsText() && Clipboard.ContainsImage() && Clipboard.GetImage() is { } img)
                {
                    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
                    using var ms = new MemoryStream(); enc.Save(ms);
                    Add(ChatSession.Picture(ms.ToArray(), I18n.T("Картинка")));
                    return true;
                }
            }
            catch (System.Runtime.InteropServices.ExternalException) { }   // буфер занят другой программой — обычная вставка попробует сама
            return false;
        }

        async Task Shot(int which)
        {
            var w = Window.GetWindow(this) as ServiceWindow;
            // сам чат на снимке не нужен
            if (w != null) { w.WindowState = WindowState.Minimized; await Task.Delay(450); }
            else await Task.Delay(150);
            try { Add(ChatSession.Picture(await Task.Run(() => PcControl.Screenshot(which, false)), I18n.T(which == 0 ? "Снимок экрана" : "Снимок окна"))); }
            catch (Exception e) { App.Island?.Toast("\uE7F4", "Снимок не вышел", e.Message); }
            finally { if (w != null) { w.WindowState = WindowState.Normal; w.Activate(); } }
        }

        async Task Listen(bool pc)
        {
            using var cts = new CancellationTokenSource();
            var chip = Chip("\uE7C8", I18n.T("Слушаю…"), () => { try { cts.Cancel(); } catch (ObjectDisposedException) { } });
            _chips.Children.Add(chip); _chips.Show(true);
            try { Add(await Task.Run(() => ChatSession.Sound(pc, 15, cts.Token))); }
            catch (OperationCanceledException) { }
            catch (Exception e) { App.Island?.Toast("\uE720", pc ? "Звук ПК" : "Микрофон", e.Message); }
            Chips();
        }

        public void Add(ChatFile f) { _files.Add(f); Chips(); Box.Focus(); }

        void Chips()
        {
            _chips.Children.Clear();
            foreach (var f in _files.ToList()) _chips.Children.Add(Chip(f.Kind switch { "image" => "\uEB9F", "audio" => "\uE8D6", _ => "\uE8A5" }, f.Name, () => { _files.Remove(f); Chips(); }));
            _chips.Show(_files.Count > 0);
            Mark();
        }

        Border Chip(string glyph, string name, Action close)
        {
            var t = UI.Text(name, 11.5).Own(); t.MaxWidth = 200; t.TextTrimming = TextTrimming.CharacterEllipsis;
            return new Border { Background = L.Line, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 3, 2), Margin = new Thickness(0, 0, 6, 6), Child = UI.Row(UI.Icon(glyph, 12, L.Soft).VA(VerticalAlignment.Center), t.VA(VerticalAlignment.Center).M(7, 0, 2, 0), UI.IconBtn("\uE711", close, 9, 22, "Убрать")) };
        }
    }
}
