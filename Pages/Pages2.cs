using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    static class Ago
    {
        public static string Of(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalSeconds < 60) return "сейчас";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " мин назад";
            if (t.Date == DateTime.Today) return t.ToString("HH:mm");
            return t.ToString("d MMM, HH:mm", Fmt.Ru);
        }

        public static ControlTemplate PlainBox()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
            bd.SetValue(Border.PaddingProperty, new Thickness(8, 6, 8, 6));
            // подсказка видна, пока поле пустое
            var box = new FrameworkElementFactory(typeof(Grid));
            var hint = new FrameworkElementFactory(typeof(TextBlock)) { Name = "hint" };
            hint.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Tag") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            hint.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)));
            hint.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            hint.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 3, 0));
            hint.SetValue(UIElement.IsHitTestVisibleProperty, false);
            hint.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(hint);
            box.AppendChild(new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" });
            bd.AppendChild(box);
            t.VisualTree = bd;
            var empty = new Trigger { Property = TextBox.TextProperty, Value = "" };
            empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "hint"));
            t.Triggers.Add(empty);
            return t;
        }
    }

    // =====================================================================
    //  Режимы и стиль — «пункт управления»
    // =====================================================================
    public class ModesPage : PageBase
    {
        public override double ExtraHeight => 26;   // два ряда стилей

        readonly UniformGrid _modes = new() { Rows = 1 };
        readonly UniformGrid _presets = new();
        readonly TextBlock _presetName = UI.Text("", 11.5);
        readonly TextBlock _modeDesc = UI.Text("", 11.5);

        public ModesPage()
        {
            _modeDesc.Foreground = _presetName.Foreground = UI.Dim;
            Content = UI.Col(
                UI.Grid("a,*").Add(UI.Text("Режим", 12, true, UI.Dim), _modeDesc.At(0, 1).M(10, 0, 0, 0)),
                _modes.M(0, 4, 0, 8),
                UI.Grid("a,*").Add(UI.Text("Стиль острова", 12, true, UI.Dim), _presetName.At(0, 1).M(10, 0, 0, 0)),
                _presets.M(0, 4, 0, 0)).M(10, 0, 10, 0);
            S.PropertyChanged += (_, e) => { if (Visible && e.PropertyName is nameof(Settings.Mode) or nameof(Settings.Preset)) Render(); };
        }

        public override void OnShown() => Render();

        void Render()
        {
            _modes.Children.Clear();
            _modes.Columns = Modes.All.Length;
            foreach (var m in Modes.All)
            {
                var mode = m;
                bool on = S.Mode == m.Key;
                var tile = new Border
                {
                    CornerRadius = new CornerRadius(12), Margin = new Thickness(3), Padding = new Thickness(2, 7, 2, 7), Cursor = Cursors.Hand,
                    Background = on ? UI.Res("AccentBrush") : UI.Res("CardBrush"), ToolTip = m.Desc,
                    Child = UI.Col(UI.Icon(m.Glyph, 15), UI.Fit(UI.Text(m.Key == "dnd" ? "Не беспок." : m.Name, 10.5), HorizontalAlignment.Center).M(2, 4, 2, 0)),
                };
                tile.OnAccent(on);
                tile.MouseLeftButtonUp += (_, e) => { App.Island.SetMode(mode.Key); e.Handled = true; };
                _modes.Children.Add(tile);
            }
            _modeDesc.Text = Modes.Current.Desc;

            _presets.Children.Clear();
            _presets.Columns = 16;   // стилей больше, чем влезает в один ряд
            _presetName.Text = Presets.Current.Name;
            foreach (var p in Presets.All)
            {
                var preset = p;
                bool on = S.Preset == p.Key;
                Brush fill = p.Scene != null ? Scenery.Brush(p.Scene, 96, 96) : new LinearGradientBrush(ColorUtil.Parse(p.Bg1, Colors.Black), ColorUtil.Parse(p.Bg2, Colors.Black), 45);
                var dot = new Grid { Width = 26, Height = 26, Cursor = Cursors.Hand, ToolTip = p.Name + (p.Glass ? " · стекло" : "") };
                dot.Add(
                    new Ellipse { Fill = fill },
                    new Ellipse { Stroke = new SolidColorBrush(ColorUtil.WithAlpha(ColorUtil.Parse(p.RimColor, Colors.White), Math.Max(0.25, p.Rim))), StrokeThickness = 1.5 },
                    new Ellipse
                    {
                        Margin = new Thickness(4, 2, 4, 13),
                        Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Max(p.Sheen, p.Glass ? 0.12 : 0)), 255, 255, 255)),
                    },
                    new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(ColorUtil.Parse(p.Accent, Colors.White)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
                var ring = new Border
                {
                    Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent, BorderThickness = new Thickness(2),
                    BorderBrush = on ? Brushes.White : Brushes.Transparent, Child = dot, HorizontalAlignment = HorizontalAlignment.Center,
                };
                ring.MouseLeftButtonUp += (_, e) => { Presets.Apply(preset); e.Handled = true; };
                ring.MouseEnter += (_, __) => _presetName.Text = preset.Name;
                ring.MouseLeave += (_, __) => _presetName.Text = Presets.Current.Name;
                _presets.Children.Add(ring);
            }
        }
    }

    // =====================================================================
    //  Переводчик
    // =====================================================================
    public class TranslatePage : PageBase
    {
        readonly TextBox _in = new()
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, CaretBrush = Brushes.White,
            FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0),
        };
        readonly TextBlock _out = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _dir = UI.Text("", 11.5);
        readonly StackPanel _langs = new() { Orientation = Orientation.Horizontal };
        readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(650) };
        int _req;
        string _from;

        public TranslatePage()
        {
            _in.Template = Ago.PlainBox();
            _in.SelectionBrush = UI.Res("AccentBrush");
            _dir.Foreground = UI.Dim;
            _out.Own();
            _in.TextChanged += (_, __) => { _debounce.Stop(); _debounce.Start(); };
            _debounce.Tick += (_, __) => { _debounce.Stop(); Run(); };

            var head = UI.Grid("*,a").Add(_langs, UI.Row(
                UI.IconBtn("\uE8AB", Swap, 12, 28, "Поменять местами: перевод станет исходным текстом"),
                UI.IconBtn("\uE767", () => { if (_out.Text != "") _ = PcControl.Speak(_out.Text, S.TranslateTo); }, 12, 28, "Прочитать перевод вслух"),
                UI.IconBtn("\uE77F", FromClipboard, 12, 28, "Вставить из буфера"),
                UI.IconBtn("\uE8C8", () => { if (_out.Text != "") { ClipboardService.I.CopyBack(_out.Text); App.Island.Toast("\uE8C8", "Перевод скопирован", _out.Text); } }, 12, 28, "Скопировать перевод")).At(0, 1));

            var outBox = new Border
            {
                CornerRadius = new CornerRadius(10), Background = UI.Hex("#10FFFFFF"), Padding = new Thickness(10, 6, 10, 6),
                Child = new ScrollViewer { Content = _out, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };
            var body = UI.Grid("*,*").M(0, 6, 0, 0).Add(_in.M(0, 0, 4, 0), outBox.At(0, 1).M(4, 0, 0, 0));
            Content = UI.Grid(null, "a,*,a").M(8, 0, 8, 0).Add(head, body.At(1, 0), _dir.At(2, 0).M(2, 3, 0, 0));
        }

        public override void OnShown()
        {
            RenderLangs();
            if (_in.Text == "") _dir.Text = "Пиши или вставь текст — переведу автоматически. Язык оригинала определяется сам.";
        }

        void RenderLangs()
        {
            _langs.Children.Clear();
            var items = TranslateService.Langs.Take(6).Select(l => (l.Code, l.Code.ToUpperInvariant()[..2])).ToList();
            if (items.All(i => !Same(i.Code, S.TranslateTo))) items[^1] = (S.TranslateTo, S.TranslateTo.ToUpperInvariant()[..2]);
            _langs.Children.Add(UI.Tabs(items, items.First(i => Same(i.Code, S.TranslateTo)).Code, c => { S.TranslateTo = c; Run(); }));
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Перевод становится исходным текстом, а переводим теперь на язык, с которого переводили.</summary>
        void Swap()
        {
            if (_out.Text == "") return;
            if (!string.IsNullOrEmpty(_from)) S.TranslateTo = TranslateService.Langs.FirstOrDefault(l => Same(l.Code, _from) || Same(l.Code[..2], _from[..2])).Code ?? S.TranslateTo;
            RenderLangs();
            _in.Text = _out.Text;
        }

        void FromClipboard()
        {
            try { if (Clipboard.ContainsText()) _in.Text = Clipboard.GetText(); } catch { }
        }

        async void Run()
        {
            var text = _in.Text;
            int id = ++_req;   // и для пустого поля: перевод стёртого текста не должен появиться потом
            if (string.IsNullOrWhiteSpace(text)) { _out.Text = ""; _from = null; _dir.Text = "Пиши или вставь текст — переведу автоматически. Язык оригинала определяется сам."; return; }
            _dir.Text = "Перевожу…";
            try
            {
                var (res, from, to) = await TranslateService.Translate(text, S.TranslateTo);
                if (id != _req) return;
                _out.Text = res;
                _from = from;
                _dir.Text = $"{TranslateService.Name(from)} → {TranslateService.Name(to)}";
            }
            catch
            {
                if (id == _req) _dir.Text = "Не удалось перевести — проверь интернет";
            }
        }
    }

    // =====================================================================
    //  Запуск: избранное, поиск, калькулятор, валюты, пипетка
    // =====================================================================
    public class LauncherPage : PageBase
    {
        readonly TextBox _q = UI.Box("Поиск в интернете, адрес сайта или пример: 12*(3+4)");
        readonly TextBlock _hint = UI.Text("", 12);
        public override double ExtraHeight => 34;   // два ряда значков

        readonly WrapPanel _tiles = new();

        public static void Add(IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                if (Store.Data.Launch.Any(x => string.Equals(x.Target, p, StringComparison.OrdinalIgnoreCase))) continue;
                Store.Data.Launch.Add(new LaunchItem { Name = System.IO.Path.GetFileNameWithoutExtension(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p, Target = p });
            }
            Store.SaveData();
        }

        public LauncherPage()
        {
            _hint.Foreground = UI.Dim;
            _q.TextChanged += (_, __) => Hint();
            _q.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
            var head = UI.Grid("*,a,a").Add(_q,
                UI.IconBtn("", () => { App.Island.Collapse(true); ColorPicker.I.Start(); }, 14, 32, "Пипетка: кликни на любой цвет экрана — HEX скопируется").At(0, 1).M(6, 0, 0, 0),
                UI.IconBtn("", AddDialog, 13, 32, "Добавить программу, файл или папку").At(0, 2));
            var scroll = new ScrollViewer { Content = _tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Content = UI.Grid(null, "a,a,*").M(8, 0, 8, 0).Add(head, _hint.At(1, 0).M(4, 4, 0, 2), scroll.At(2, 0));
        }

        public override void OnShown() { Hint(); Render(); }
        public override void OnHidden() => _tiles.Children.Clear();

        string _money;
        int _moneyReq;
        bool _moneyFail;

        async void Hint()
        {
            var t = _q.Text.Trim();
            var calc = Calc.TryEval(t);
            var cur = calc == null ? Currency.Parse(t) : null;
            _money = null;
            _moneyFail = false;
            int id = ++_moneyReq;   // курс для прежнего текста уже не нужен
            _hint.Text = t == "" ? "Пример, валюта («100 usd»), сайт или поиск. Правый клик по значку — убрать"
                : calc != null ? $"= {calc}   (Enter — скопировать)"
                : cur != null ? "Считаю по курсу…"
                : Fields.Web(t) != null ? "Enter — открыть сайт"
                : $"Enter — искать в {(S.SearchEngine == "yandex" ? "Яндексе" : S.SearchEngine == "bing" ? "Bing" : "Google")}";
            if (cur is { } c)
            {
                var v = await Currency.Convert(c.Amount, c.From, c.To);
                if (id != _moneyReq) return;
                if (v is double val)
                {
                    _money = Currency.Fmt(val, c.To);
                    _hint.Text = $"{Currency.Fmt(c.Amount, c.From)} ≈ {_money}   (Enter — скопировать, курс open.er-api.com)";
                }
                else { _moneyFail = true; _hint.Text = "Не удалось получить курс — проверь интернет. Enter — искать в интернете"; }
            }
        }

        void Go()
        {
            var t = _q.Text.Trim();
            if (t == "") return;
            var calc = Calc.TryEval(t);
            if (calc != null) { ClipboardService.I.CopyBack(calc); App.Island.Toast("", "Результат скопирован", calc); return; }
            if (_money != null) { ClipboardService.I.CopyBack(_money); App.Island.Toast("", "Сумма скопирована", _money); return; }
            if (Currency.Parse(t) != null && !_moneyFail) return; // курс ещё грузится
            string url = Fields.Web(t) ?? S.SearchEngine switch
                {
                    "yandex" => "https://yandex.ru/search/?text=",
                    "bing" => "https://www.bing.com/search?q=",
                    _ => "https://www.google.com/search?q=",
                } + Uri.EscapeDataString(t);
            SystemService.Run(url);
            _q.Text = "";
            App.Island.Collapse(true);
        }

        void AddDialog()
        {
            var island = App.Island;
            island.Hold = true;
            try
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Добавить в «Запуск»", Filter = "Программы и ярлыки|*.exe;*.lnk;*.url;*.bat|Все файлы|*.*" };
                if (dlg.ShowDialog() == true) { Add(new[] { dlg.FileName }); Render(); }
            }
            finally { island.Hold = false; island.Nudge(); }
        }

        void Render()
        {
            _tiles.Children.Clear();
            foreach (var it in Store.Data.Launch.ToList())
            {
                var item = it;
                FrameworkElement icon;
                var path = Resolve(it.Target);
                var img = path != null ? FileIcons.Get(path) : null;
                if (img != null) icon = new Image { Source = img, Width = 32, Height = 32 };
                else icon = UI.Icon(it.Target.StartsWith("http") ? "" : it.Target.StartsWith("ms-settings") ? "" : it.Target.StartsWith("shell:") ? "" : "", 24);
                var tile = new Border
                {
                    Width = 78, Height = 66, CornerRadius = new CornerRadius(12), Margin = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    ToolTip = it.Target,
                    Child = UI.Col(icon.HA(HorizontalAlignment.Center),
                        new TextBlock { Text = it.Name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 5, 2, 0) }),
                };
                tile.MouseEnter += (_, __) => tile.Background = UI.Res("CardBrush");
                tile.MouseLeave += (_, __) => tile.Background = Brushes.Transparent;
                tile.MouseLeftButtonUp += (_, __) => { SystemService.Run(item.Target); App.Island.Collapse(true); };
                tile.MouseRightButtonUp += (_, e) => { Store.Data.Launch.Remove(item); Store.SaveData(); Render(); e.Handled = true; };
                _tiles.Children.Add(tile);
            }
        }

        static string Resolve(string target)
        {
            try
            {
                if (target.Contains(':') && !target.Contains(":\\")) return null; // url / ms-settings / shell:
                if (File.Exists(target) || Directory.Exists(target)) return target;
                foreach (var dir in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
                {
                    var p = System.IO.Path.Combine(dir, target);
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }
    }
}
