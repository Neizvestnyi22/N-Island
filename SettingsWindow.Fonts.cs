using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland
{
    /// <summary>Шрифты и текст: магазин свободных шрифтов, свой файл и всё, что помогает читать.</summary>
    public partial class SettingsWindow
    {
        string _fontFor = "ui", _fontGroup = "clean", _fontAsk = "";
        int _fontRun;
        static List<string> _winFonts;

        static string FontKey(string where) => where switch { "lyrics" => S.LyricsFont, "clock" => S.ClockFont, _ => S.UiFont };
        static FontFamily FontNow(string where) => where switch { "lyrics" => DesktopLyricsWindow.Font(S.LyricsFont), "clock" => Looks.ClockFont, _ => Looks.Font };
        static void SetFont(string where, string key)
        {
            if (where == "lyrics") S.LyricsFont = key == "" ? "default" : key; else if (where == "clock") S.ClockFont = key; else S.UiFont = key == "" ? "system" : key;
        }

        UIElement FontsSec()
        {
            var shelf = new System.Windows.Controls.Primitives.UniformGrid { Margin = new Thickness(0, 0, -8, 8), Columns = 2, VerticalAlignment = VerticalAlignment.Top };
            shelf.SizeChanged += (_, e) => shelf.Columns = Math.Max(1, (int)(e.NewSize.Width / 230));
            var used = new StackPanel();
            var note = UI.Text("", 12).Tint(UI.Dim).M(4, 0, 0, 8);
            note.TextWrapping = TextWrapping.Wrap;
            note.Show(false);
            void Say(string t) { note.Text = t; note.Show(true); }

            void Used()
            {
                used.Children.Clear();
                foreach (var (key, name, say) in new[] { ("ui", "Интерфейс", "Остров, настройки и все окна"), ("lyrics", "Текст песен", "Жёлтый кот играл на скрипке"), ("clock", "Часы", DateTime.Now.ToString("HH:mm")) })
                {
                    string k = FontKey(key), where = key;
                    var sample = UI.Text(say, key == "clock" ? 26 : 17);
                    sample.FontFamily = FontNow(key);
                    if (key == "clock") UI.Own(sample);
                    var plain = Looks.Fonts.FirstOrDefault(f => f.Key == k).Name ?? k switch { "" => "Как у интерфейса", "light" => "Тонкий", "serif" => "С засечками", "mono" => "Моно", "script" => "Рукописный", _ => "Обычный" };
                    var title = FontStore.Title(k);
                    var what = UI.Text(title ?? plain, 12).Tint(UI.Dim);
                    if (title != null) UI.Own(what);
                    bool own = key switch { "ui" => k != "system", "lyrics" => k != "default", _ => k != "" };
                    var row = UI.Grid("120,*,a").M(14, 10, 14, 10).Add(UI.Col(UI.Text(name, 13.5), what.M(0, 2, 0, 0)), sample.At(0, 1),
                        UI.Row(UI.Pill(_fontFor == key ? "Выбери ниже" : "Сменить", () => { _fontFor = where; Used(); Fill(); }, _fontFor == key),
                            own ? UI.IconBtn("\uE7A7", () => { SetFont(where, ""); Used(); Fill(); }, 13, 30, "Вернуть обычный").M(4, 0, 0, 0) : null).At(0, 2));
                    if (used.Children.Count > 0) used.Children.Add(Divider(row));
                    used.Children.Add(row);
                }
            }

            void Pick(string key, string name)
            {
                SetFont(_fontFor, key);
                Say("«" + name + "» — " + I18n.T(_fontFor switch { "lyrics" => "теперь шрифт песен", "clock" => "теперь шрифт часов", _ => "теперь шрифт интерфейса" }));
                Used(); Fill();
            }

            Border Card(string name, string key, FontFamily family, StoreFont store)
            {
                bool now = FontKey(_fontFor) == key, have = store == null || FontStore.Has(store.Id);
                var big = UI.Own(UI.Text("Їжак Ёлка 12:45", 19));
                big.TextTrimming = TextTrimming.None;
                if (family != null) big.FontFamily = family; else big.Opacity = 0.25;
                var small = UI.Own(UI.Text("Швидкий бурий лис стрибає", 12).Tint(UI.Dim));
                if (family != null) small.FontFamily = family; else small.Opacity = 0.25;
                var act = UI.Text(now ? "Стоит" : have ? "Поставить" : "Скачать", 12, true).Tint(now ? Brushes.White : UI.Dim);
                var foot = UI.Grid("*,a").Add(UI.Own(UI.Text(name, 12.5, true)), act.At(0, 1)).M(0, 9, 0, 0);
                var card = new Border
                {
                    Height = 106, CornerRadius = new CornerRadius(13), Padding = new Thickness(13, 11, 13, 10), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Background = UI.Res(now ? "CardHoverBrush" : "CardBrush"),
                    BorderThickness = new Thickness(1), BorderBrush = UI.Hex(now ? "#66FFFFFF" : "#12FFFFFF"), ClipToBounds = true, Child = UI.Col(big, small.M(0, 2, 0, 0), foot),
                };
                card.MouseEnter += (_, __) => card.Background = UI.Res("CardHoverBrush");
                card.MouseLeave += (_, __) => { if (!now) card.Background = UI.Res("CardBrush"); };
                bool busy = false;
                card.MouseLeftButtonUp += async (_, __) =>
                {
                    if (busy) return;
                    if (store != null && !FontStore.Has(store.Id))
                    {
                        busy = true; act.Text = "Качаю…";
                        var error = await FontStore.Install(store);
                        busy = false;
                        if (error != null) { act.Text = "Скачать"; Say(error); return; }
                    }
                    Pick(key, name);
                };
                if ((store != null && have || key.StartsWith("own:")) && !now)
                {
                    var menu = new ContextMenu();
                    var del = new MenuItem { Header = "Удалить с компьютера" };
                    del.Click += (_, __) => { var id = key[(key.IndexOf(':') + 1)..]; foreach (var w in new[] { "ui", "lyrics", "clock" }) if (FontKey(w) == key) SetFont(w, ""); FontStore.Remove(id); Used(); Fill(); };
                    menu.Items.Add(del);
                    card.ContextMenu = menu;
                }
                if (store != null && family == null)
                    card.Loaded += async (_, __) =>
                    {
                        var f = await FontStore.Preview(store);
                        if (f == null) return;
                        big.FontFamily = small.FontFamily = f; big.Opacity = small.Opacity = 1;
                    };
                return card;
            }

            async void Fill()
            {
                int run = ++_fontRun;
                shelf.Children.Clear();
                bool Fits(string name) => _fontAsk == "" || name.Contains(_fontAsk, StringComparison.OrdinalIgnoreCase);
                if (_fontGroup == "mine")
                    foreach (var id in FontStore.Own().Where(i => Fits(FontStore.OwnName(i)))) shelf.Children.Add(Card(FontStore.OwnName(id), "own:" + id, FontStore.Get("own:" + id), null));
                if (_fontGroup == "windows" && _fontAsk == "" || _fontGroup == "windows")
                {
                    if (_winFonts == null) { shelf.Children.Add(UI.Text("Смотрю, какие шрифты стоят…", 12).Tint(UI.Dim)); _winFonts = await Task.Run(FontStore.Installed); if (run != _fontRun) return; shelf.Children.Clear(); }
                    foreach (var n in _winFonts.Where(Fits).Take(60)) shelf.Children.Add(Card(n, "win:" + n, new FontFamily(n), null));
                }
                else
                    foreach (var f in FontStore.All.Where(f => _fontAsk != "" ? Fits(f.Name) : _fontGroup == "mine" ? FontStore.Has(f.Id) : f.Group == _fontGroup))
                        shelf.Children.Add(Card(f.Name, "store:" + f.Id, FontStore.Has(f.Id) ? FontStore.Get("store:" + f.Id) : null, f));
                if (shelf.Children.Count == 0) shelf.Children.Add(UI.Text(_fontGroup == "mine" && _fontAsk == "" ? "Здесь появятся скачанные шрифты и твои файлы" : "Ничего не нашлось. Попробуй другое слово", 12.5).Tint(UI.Dim).M(4, 8, 0, 8));
            }

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            void Chips()
            {
                chips.Children.Clear();
                foreach (var (k, n) in FontStore.Groups.Append(("mine", "Мои")).Append(("windows", "Из Windows")))
                {
                    var key = k;
                    chips.Children.Add(UI.Pill(n, () => { _fontGroup = key; Chips(); Fill(); }, _fontGroup == key).M(0, 0, 6, 6));
                }
            }
            var find = Field(_fontAsk, 190, null, "Найти шрифт");
            find.TextChanged += (_, __) => { _fontAsk = find.Text.Trim(); Fill(); };
            var add = UI.Pill("Свой файл…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = I18n.T("Файл шрифта"), Filter = I18n.T("Шрифты") + "|*.ttf;*.otf;*.ttc", Multiselect = true };
                if (dlg.ShowDialog(this) != true) return;
                var (key, error, cyr) = FontStore.Add(dlg.FileNames);
                if (error != null) { Say(error); return; }
                _fontGroup = "mine"; Chips();
                Pick(key, FontStore.Title(key));
                if (!cyr) note.Text += ". " + I18n.T("В нём нет кириллицы — эти буквы останутся системными");
            }, false, "TTF, OTF или TTC. Начертания одного шрифта выбирай вместе");

            Used(); Chips(); Fill();
            var top = new Border { Child = used };
            return Panel(
                Group("Сейчас", top),
                Group("Чтобы легче читалось",
                    Row("Размер текста", "Подписи и строки в настройках, центре управления и страницах острова", Stepper(nameof(Settings.TextScale), 90, 130, 5, v => v + " %")),
                    Row("Яркость подписей", null, Seg(nameof(Settings.TextContrast), ("soft", "Мягкая"), ("normal", "Обычная"), ("high", "Яркая"))),
                    Row("Толщина", null, Seg(nameof(Settings.TextWeight), ("normal", "Обычная"), ("dense", "Плотнее"))),
                    Row("Чёткие буквы", "Мелкий текст ровно по точкам экрана. Полезно на обычных мониторах без масштаба", Toggle(nameof(Settings.TextSharp)))),
                UI.Grid("*,a,a").Add(Label("Магазин шрифтов"), find.M(0, -4, 6, 8).At(0, 1), add.M(0, -4, 0, 8).At(0, 2)),
                chips, note, shelf,
                Note("Все шрифты свободные (лицензии SIL Open Font и Ubuntu Font). Образцы и файлы приходят с jsDelivr, лежат в папке острова и в Windows не устанавливаются."));
        }
    }
}
