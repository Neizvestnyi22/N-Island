using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Папки со своими указаниями, команды через «/» и подсказка по клавишам.</summary>
    public sealed partial class ChatWindow
    {
        static readonly HashSet<string> Shut = new();   // свёрнутые папки — до закрытия программы

        /// <summary>Закреплённые, потом папки, потом остальные по времени.</summary>
        void Rows()
        {
            var all = Chats.All;
            foreach (var d in all.Where(d => d.Pinned)) { if (_rows.Children.Count == 0) Caption_("Закреплённые"); Row_(d); }
            foreach (var f in Chats.Folders)
            {
                var name = f.Name; var mine = all.Where(d => d.Folder == name && !d.Pinned).ToList();
                bool open = !Shut.Contains(name);
                var more = UI.IconBtn("\uE712", null, 11, 24, "Ещё"); more.Opacity = 0;
                more.Click += (_, __) => Menu(more, FolderMenu(f));
                var title = UI.Text(name, 12.5, true).Own(); title.TextTrimming = TextTrimming.CharacterEllipsis;
                var row = new Border
                {
                    Child = UI.Grid("24,*,a,a").Add(UI.Icon(open ? "\uE838" : "\uE8B7", 13, Soft).HA(HorizontalAlignment.Left).VA(VerticalAlignment.Center), title.VA(VerticalAlignment.Center).At(0, 1), UI.Text(mine.Count.ToString(), 11, false, Soft).Own().VA(VerticalAlignment.Center).M(6, 0, 4, 0).At(0, 2), more.At(0, 3)),
                    Background = Brushes.Transparent, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 4, 4), Margin = new Thickness(0, _rows.Children.Count == 0 ? 6 : 1, 0, 1), MinHeight = 32, Cursor = Cursors.Hand,
                };
                row.MouseEnter += (_, __) => { more.Opacity = 1; row.Background = Card; };
                row.MouseLeave += (_, __) => { more.Opacity = 0; row.Background = Brushes.Transparent; };
                row.MouseLeftButtonUp += (_, __) => { if (more.IsMouseOver) return; if (!Shut.Remove(name)) Shut.Add(name); List(); };
                row.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(row, FolderMenu(f)); };
                _rows.Children.Add(row);
                if (open) foreach (var d in mine) Row_(d, 14);
            }
            string group = null;
            foreach (var d in all.Where(d => !d.Pinned && Chats.FolderOf(d) == null))
            {
                var g = d.Updated.Date == DateTime.Today ? "Сегодня" : d.Updated.Date == DateTime.Today.AddDays(-1) ? "Вчера" : d.Updated > DateTime.Now.AddDays(-7) ? "На этой неделе" : "Раньше";
                if (g != group) { group = g; Caption_(g); }
                Row_(d);
            }
        }
        void Caption_(string text) => _rows.Children.Add(UI.Text(text, 11, false, Soft).M(10, 12, 0, 4));

        IEnumerable<(string, string, string, Action)> FolderMenu(ChatFolder f)
        {
            yield return ("\uE710", "Новый разговор здесь", null, () => { var d = Chats.New(); d.Folder = f.Name; Shut.Remove(f.Name); Go(d); });
            yield return ("\uE8FD", "Указания для папки", "помощник учтёт их во всех её разговорах", () => Write("Указания для папки", "Например: это диплом по истории, отвечай научным стилем", f.Rules, true, t => { f.Rules = t; Store.SaveData(); }));
            yield return ("\uE70F", "Переименовать", null, () => Write("Название папки", "Название", f.Name, false, t => { if (t != "" && Chats.Folders.All(x => x.Name != t)) { Chats.RenameFolder(f, t); List(); } }));
            yield return ("\uE74D", "Убрать папку", "разговоры останутся", () => { Chats.RenameFolder(f, null); List(); });
        }

        IEnumerable<(string, string, string, Action)> MoveTo(ChatDoc d)
        {
            void Put(string name) { d.Folder = name; Shut.Remove(name); if (d.Messages.Count > 0) Chats.Save(d, touch: false); List(); }
            foreach (var f in Chats.Folders) yield return (d.Folder == f.Name ? "\uE73E" : "\uE8B7", f.Name, null, () => Put(f.Name));
            if (Chats.FolderOf(d) != null) yield return ("\uE711", "Без папки", null, () => Put(""));
            yield return ("\uE8F4", "Новая папка", null, () => Write("Новая папка", "Название", "", false, t => { if (t == "") return; Chats.AddFolder(t); Put(t); }));
        }

        /// <summary>Небольшое поле поверх окна: название или указания.</summary>
        void Write(string title, string hint, string text, bool many, Action<string> done)
        {
            var box = UI.Box(hint); box.Text = text ?? ""; box.Width = 340;
            if (many) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.Height = 120; box.VerticalContentAlignment = VerticalAlignment.Top; }
            var pop = new Popup { PlacementTarget = this, Placement = PlacementMode.Center, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
            void Ok() { pop.IsOpen = false; done(box.Text.Trim()); }
            var yes = UI.Pill("Сохранить", Ok); yes.Background = ChatLook.Chat.Main; yes.Foreground = ChatLook.Chat.MainInk;
            pop.Child = new Border
            {
                Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(10),
                Child = UI.Col(UI.Text(title, 14, true), box.M(0, 10, 0, 12), UI.Row(yes, UI.Pill("Отмена", () => pop.IsOpen = false).M(8, 0, 0, 0)).HA(HorizontalAlignment.Right)),
            };
            System.Windows.Documents.TextElement.SetForeground(pop.Child, ChatLook.Chat.Ink); System.Windows.Documents.TextElement.SetFontFamily(pop.Child, FontFamily);
            box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && (!many || Keyboard.Modifiers == ModifierKeys.Control)) { e.Handled = true; Ok(); } else if (e.Key == Key.Escape) { e.Handled = true; pop.IsOpen = false; } };
            pop.IsOpen = true; box.Focus(); box.CaretIndex = box.Text.Length;
        }

        // ------------------------------------------------------------------
        //  Команды через «/»
        // ------------------------------------------------------------------

        IEnumerable<Composer.Slash> Commands()
        {
            yield return new("новый", "Новый разговор", "Ctrl+N", () => Go(Chats.New()));
            yield return new("звонок", "Поговорить голосом", "Ctrl+D", () => CallWindow.Toggle(_feed.Session));
            yield return new("модель", "Выбрать модель", null, () => Menu(_model, Models(), true, 320));
            yield return new("режим", "Что можно делать на ПК", null, () => Menu(_mode, Modes(), true, 300));
            yield return new("роль", "Как отвечать", null, () => Menu(_persona, Personas(), true));
            yield return new("указания", "Указания для этого разговора", null, Rules);
            yield return new("папка", "Положить в папку", null, () => Menu(_say, MoveTo(_doc), true));
            yield return new("итог", "Кратко подвести итог", null, () => _say.Send(I18n.T("Подведи короткий итог этого разговора: что выяснили, что решили, что осталось сделать.")));
            yield return new("сохранить", "Сохранить как веб-страницу", null, () => Save(_doc, true));
            yield return new("тема", "Оформление чата", null, () => ShowLook(true));
            yield return new("клавиши", "Горячие клавиши", "Ctrl+/", Keys_);
        }

        void Rules() => Write("Указания для этого разговора", "Например: отвечай по-английски и поправляй мои ошибки", _doc.Rules, true, t => { _doc.Rules = t; if (_doc.Messages.Count > 0) Chats.Save(_doc, touch: false); Marks(); });

        void Keys_()
        {
            var keys = new[] { ("Enter", "Отправить"), ("Shift+Enter", "Новая строка"), ("/", "Команды и готовые просьбы"), ("↑", "Исправить последний вопрос"), ("Esc", "Остановить ответ"), ("Ctrl+N", "Новый разговор"), ("Ctrl+F", "Поиск по разговорам"), ("Ctrl+D", "Звонок"), ("Ctrl+B", "Список разговоров"), ("Ctrl+Shift+C", "Скопировать последний ответ"), ("Ctrl +  −", "Размер текста") };
            Menu(_say, new (string, string, string, Action)[] { (null, "Горячие клавиши", null, null) }.Concat(keys.Select(k => ((string)null, k.Item1, k.Item2, (Action)(() => { })))), true, 300);
        }
    }
}
