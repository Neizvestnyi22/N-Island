using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland.Controls
{
    /// <summary>
    /// Ответ помощника с разметкой. Разбор — в Rust (md.rs); при потоковом ответе перерисовываются только изменившиеся в конце блоки, поэтому длинный ответ не тормозит.
    /// Текст можно выделить и скопировать.
    /// </summary>
    public sealed class MarkdownView : StackPanel
    {
        readonly List<string> _blocks = new();
        readonly List<(int From, FrameworkElement El)> _groups = new();
        readonly double _size;
        readonly bool _compact;
        /// <summary>Кнопка «Выполнить» у блоков кода; не задана — кнопки нет.</summary>
        public Action<string> RunCode;
        ChatLook L => _compact ? ChatLook.Island : ChatLook.Chat;
        Brush CodeBack => L.Code; Brush Quote => L.Quote; Brush Mono => L.Mono; Brush Link => L.Link; Brush Ink => L.Ink; Brush Marker => L.Marker;
        static Brush B(string hex) { var b = UI.Hex(hex); b.Freeze(); return b; }

        readonly int _deep;
        public MarkdownView(double size, bool compact = false, int deep = 0) { _size = size; _compact = compact; _deep = deep; }

        public string Source { get; private set; } = "";

        public void Set(string text)
        {
            if (text == Source && _groups.Count > 0) return;
            Source = text ?? "";
            var parsed = Rust.Markdown(Source);
            // без ядра показываем текст как есть
            var blocks = parsed == null ? new List<string> { "p\x1f" + Source } : parsed.Split('\x1e', StringSplitOptions.RemoveEmptyEntries).ToList();
            int same = 0;
            while (same < blocks.Count && same < _blocks.Count && blocks[same] == _blocks[same]) same++;
            // меняется группа, в которой первый отличающийся блок, и всё после неё
            int g = _groups.FindLastIndex(x => x.From <= same);
            if (g < 0) g = 0;
            int from = _groups.Count > 0 ? _groups[g].From : 0;
            while (_groups.Count > g) { Children.Remove(_groups[^1].El); _groups.RemoveAt(_groups.Count - 1); }
            _blocks.Clear(); _blocks.AddRange(blocks);
            for (int i = from; i < blocks.Count;)
            {
                char kind = blocks[i][0];
                int start = i;
                FrameworkElement el = null;
                if (kind == 'c') el = Drawn(blocks[i]) ?? Code(blocks[i]);
                else if (kind == 'm') el = Formula(Cut(blocks[i]).Body);
                else if (kind is 'Q' or 'N' or 'D') el = Inside(blocks[i]);
                if (kind is 'c' or 'm' or 'Q' or 'N' or 'D') i++;
                else if (kind is 'T' or 't') { while (i < blocks.Count && blocks[i][0] is 'T' or 't' && (i == start || blocks[i][0] != 'T')) i++; el = Table(blocks.GetRange(start, i - start)); }
                else if (kind == 'r') { i++; el = new Border { Height = 1, Background = L.Line, Margin = new Thickness(0, 10, 0, 10) }; }
                else
                {
                    // группами по 12 абзацев: выделять можно сразу много, а при потоке не перестраивается весь ответ
                    while (i < blocks.Count && i - start < 12 && blocks[i][0] is not ('c' or 'T' or 't' or 'r' or 'm' or 'Q' or 'N' or 'D')) i++;
                    el = Words(blocks.GetRange(start, i - start));
                }
                _groups.Add((start, el));
                Children.Add(el);
            }
        }

        static (string Head, string Body) Cut(string block) { int i = block.IndexOf('\x1f'); return i < 0 ? (block, "") : (block[..i], block[(i + 1)..]); }

        FrameworkElement Words(List<string> blocks)
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontSize = _size, FontFamily = (_compact ? null : ChatLook.Font) ?? Looks.Font, LineHeight = _size * 1.5, TextAlignment = TextAlignment.Left };
            for (int k = 0; k < blocks.Count; k++)
            {
                var (head, body) = Cut(blocks[k]);
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, _compact ? 4 : 8) };
                int level = head.Length > 1 && char.IsDigit(head[1]) ? head[1] - '0' : 0;
                switch (head[0])
                {
                    case 'h':
                        p.FontSize = _size + Math.Max(0, 5 - level * 1.4); p.FontWeight = FontWeights.SemiBold; p.LineHeight = p.FontSize * 1.35;
                        p.Margin = new Thickness(0, k == 0 && _groups.Count == 0 ? 0 : 10, 0, 6);
                        break;
                    case 'q': p.BorderBrush = Quote; p.BorderThickness = new Thickness(3, 0, 0, 0); p.Padding = new Thickness(10, 0, 0, 0); p.Foreground = L.Soft; break;
                    case 'a': p.Margin = new Thickness(18 + level * 18, 0, 0, _compact ? 4 : 6); break;
                    case 'f': p.FontSize = _size - 1.5; p.Foreground = L.Soft; p.Margin = new Thickness(0, 0, 0, 3); p.Inlines.Add(new Run(head[1..] + "  ") { FontWeight = FontWeights.SemiBold }); break;
                    case 'd':
                    {
                        int at = body.IndexOf('\x04'); var term = new Span { FontWeight = FontWeights.SemiBold }; Inline(term.Inlines, body[..Math.Max(0, at)]); p.Inlines.Add(term); p.Margin = new Thickness(0, 0, 0, 2); doc.Blocks.Add(p);
                        p = new Paragraph { Margin = new Thickness(18, 0, 0, _compact ? 4 : 8), Foreground = L.Soft }; body = body[(at + 1)..]; break;
                    }
                    case 'l' or 'n' or 'o' or 'x':
                        double pad = 18 + level * 18;
                        p.Margin = new Thickness(pad, 0, 0, k + 1 < blocks.Count && blocks[k + 1][0] is 'l' or 'n' or 'o' or 'x' or 'a' ? 3 : _compact ? 4 : 8);
                        p.TextIndent = -16;
                        p.Inlines.Add(new Run(head[0] switch { 'n' => head[(head.IndexOf('.') + 1)..] + ". ", 'o' => "☐ ", 'x' => "☑ ", _ => (level % 3) switch { 0 => "•  ", 1 => "◦  ", _ => "▪  " } }) { Foreground = L.Soft });
                        break;
                }
                Inline(p.Inlines, body);
                doc.Blocks.Add(p);
            }
            var box = new RichTextBox(doc)
            {
                IsReadOnly = true, IsDocumentEnabled = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = L.Ink, Padding = new Thickness(0), Focusable = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, SelectionBrush = L.Pick, ContextMenu = null, Tag = "no-translate", IsUndoEnabled = false,
            };
            box.Template = Bare;
            box.PreviewMouseWheel += Pass;
            return box;
        }
        static readonly ControlTemplate Bare = new(typeof(RichTextBox)) { VisualTree = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" } };

        /// <summary>Колесо над текстом прокручивает переписку, а не сам текст.</summary>
        static void Pass(object s, MouseWheelEventArgs e)
        {
            e.Handled = true;
            (VisualTreeHelper.GetParent((DependencyObject)s) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = s });
        }

        void Inline(InlineCollection to, string s)
        {
            bool bold = false, italic = false, strike = false, code = false, under = false, mark = false, key = false, up = false, low = false, hide = false, math = false, note = false, pic = false; string link = null;
            foreach (var (part, i) in s.Split('\x02').Select((p, i) => (p, i)))
            {
                var text = part;
                if (i > 0 && part.Length > 0)
                {
                    text = part[1..];
                    switch (part[0])
                    {
                        case 'b': bold = !bold; break;
                        case 'i': italic = !italic; break;
                        case 's': strike = !strike; break;
                        case 'c': code = !code; break;
                        case 'u': under = !under; break;
                        case 'h': mark = !mark; break;
                        case 'k': key = !key; break;
                        case '^': up = !up; break;
                        case '_': low = !low; break;
                        case 'p': hide = !hide; break;
                        case 'm': math = !math; break;
                        case 'f': note = !note; break;
                        case 'g': pic = !pic; break;
                        case 'l':
                            if (link != null) link = null;
                            else { int at = text.IndexOf('\x03'); if (at >= 0) { link = text[..at]; text = text[(at + 1)..]; } }
                            break;
                    }
                }
                if (text == "") continue;
                if (math) { to.Add(new InlineUIContainer(new MathView(text, _size, false, Ink)) { BaselineAlignment = BaselineAlignment.Baseline }); continue; }
                if (pic) { int cut = text.IndexOf('\x03'); if (cut >= 0) to.Add(new InlineUIContainer(Picture(text[..cut], text[(cut + 1)..]))); continue; }
                var run = new Run(text);
                if (note) { run.BaselineAlignment = BaselineAlignment.Superscript; run.FontSize = _size - 3.5; run.Foreground = Link; }
                if (up || low) { run.BaselineAlignment = up ? BaselineAlignment.Superscript : BaselineAlignment.Subscript; run.FontSize = _size - 3; }
                if (mark) { run.Background = Marker; run.Foreground = L.Ink; }
                if (key) { run.FontFamily = MonoFont; run.Background = Mono; run.FontSize = _size - 1; run.Text = "\u2009" + text + "\u2009"; }
                if (hide)
                {
                    // скрытый текст открывается по нажатию
                    run.Foreground = Brushes.Transparent; run.Background = Quote; run.Cursor = Cursors.Hand; run.ToolTip = I18n.T("Показать");
                    run.PreviewMouseLeftButtonDown += (_, __) => { run.Foreground = Ink; run.Background = Mono; run.ToolTip = null; };
                }
                if (bold) run.FontWeight = FontWeights.SemiBold;
                if (italic) run.FontStyle = FontStyles.Italic;
                if (strike) run.TextDecorations = TextDecorations.Strikethrough; else if (under) run.TextDecorations = TextDecorations.Underline;
                if (code) { run.FontFamily = MonoFont; run.Background = Mono; run.FontSize = _size - 0.5; }
                if (link != null && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                {
                    var h = new Hyperlink(run) { Foreground = Link, TextDecorations = null, ToolTip = link, Cursor = Cursors.Hand };
                    h.Click += (_, __) => SystemService.OpenWeb(u.AbsoluteUri);
                    to.Add(h);
                }
                else to.Add(run);
            }
        }
        static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

        // ------------------------------------------------------------------

        /// <summary>Схема вместо кода, если этот вид понятен. Пока ответ пишется, схема недописана — тогда виден код.</summary>
        FrameworkElement Drawn(string block)
        {
            var (head, body) = Cut(block);
            if (head[1..] is "svg" or "xml" or "html" or "" && Sketch(body) is { } sketch) return sketch;
            if (head[1..] is not ("mermaid" or "mmd") || DiagramView.Make(body, _size - 0.5) is not { } el) return null;
            var tools = UI.Row(UI.IconBtn("\uE74E", () => SavePicture(el), 11, 26, "Сохранить картинкой"), UI.IconBtn("\uE8C8", () => { ClipboardService.I.CopyBack(body); App.Island?.Toast("", "Скопировано", null); }, 11, 26, "Скопировать код"));
            return Frame(UI.Grid("*", "a,a").Add(tools.HA(HorizontalAlignment.Right).M(0, 4, 6, 0), Wide(el.M(16, 0, 16, 16)).At(1, 0)));
        }

        /// <summary>Рисунок из кода SVG: рисуется прямо здесь, фигура за фигурой, пока ответ приходит.</summary>
        FrameworkElement Sketch(string body)
        {
            var t = body.TrimStart(); if (!t.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) && !(t.StartsWith("<?xml") && t.Contains("<svg"))) return null;
            var pic = SvgPic.Read(body); if (pic == null || pic.Shapes.Count == 0) return null;
            var asked = System.Text.RegularExpressions.Regex.Match(t, @"data-style\s*=\s*[""'](\w+)").Groups[1].Value;
            var S = Store.Settings; string style = asked != "" ? asked : S.ChatSketch; var room = new Border { Margin = new Thickness(12, 0, 12, 12) }; SketchView now = null;
            void Show(string key) { style = key; double most = _compact ? 300 : 560; room.Child = now = new SketchView(pic, key, most, _compact ? 260 : 460); }
            Show(style);
            Button pick = null; pick = UI.IconBtn("\uE790", () => ServiceWindow.Menu(pick, SketchView.Styles.Select(s => (s.Key == style || style == "" && s.Key == "clean" ? "\uE73E" : "", s.Name, (string)null, (Action)(() => { S.ChatSketch = s.Key; Show(s.Key); now.Replay(); })))), 11, 26, "Стиль рисунка");
            var tools = UI.Row(pick, UI.IconBtn("\uE768", () => now.Replay(), 11, 26, "Показать, как рисуется"),
                UI.IconBtn("\uE74E", () => { var d = new Microsoft.Win32.SaveFileDialog { FileName = "рисунок.png", Filter = "PNG|*.png|SVG|*.svg" }; if (d.ShowDialog() == true) try { if (d.FilterIndex == 2) System.IO.File.WriteAllText(d.FileName, body); else System.IO.File.WriteAllBytes(d.FileName, now.Png()); } catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { App.Island?.Toast("", "Не получилось сохранить", e.Message); } }, 11, 26, "Сохранить картинкой"),
                UI.IconBtn("\uE8C8", () => { ClipboardService.I.CopyBack(body); App.Island?.Toast("", "Скопировано", null); }, 11, 26, "Скопировать код рисунка"));
            return Frame(UI.Grid("*", "a,a").Add(tools.HA(HorizontalAlignment.Right).M(0, 4, 6, 2), room.At(1, 0)));
        }
        FrameworkElement Formula(string tex)
        {
            var el = Wide(new MathView(tex, _size, true, Ink)); el.Margin = new Thickness(2, 6, 0, 12); el.Background = Brushes.Transparent;
            var copy = new MenuItem { Header = "Скопировать формулу" }; copy.Click += (_, __) => ClipboardService.I.CopyBack(tex);
            el.ContextMenu = new ContextMenu(); el.ContextMenu.Items.Add(copy);
            return el;
        }
        static ScrollViewer Wide(FrameworkElement el)
        {
            var s = new ScrollViewer { Content = el, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalAlignment = HorizontalAlignment.Left };
            s.PreviewMouseWheel += Pass; return s;
        }
        Border Frame(UIElement child) => new() { Child = child, Background = L.Frame, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 4, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };

        void SavePicture(FrameworkElement el)
        {
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "схема.png", Filter = "PNG|*.png" };
            if (d.ShowDialog() != true) return;
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(L.Frame, null, new Rect(0, 0, el.ActualWidth + 32, el.ActualHeight + 32)); dc.DrawRectangle(new VisualBrush(el), null, new Rect(16, 16, el.ActualWidth, el.ActualHeight)); }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(el.ActualWidth + 32) * 2, (int)(el.ActualHeight + 32) * 2, 192, 192, PixelFormats.Pbgra32); bmp.Render(v);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var f = System.IO.File.Create(d.FileName); png.Save(f);
        }

        /// <summary>Блок, внутри которого снова разметка: цитата со списком, выноска, раскрывающаяся часть.</summary>
        FrameworkElement Inside(string block)
        {
            var (head, body) = Cut(block);
            FrameworkElement In()
            {
                // глубже шести уровней показываем как есть
                if (_deep > 5) return new TextBlock { Text = body, FontSize = _size, TextWrapping = TextWrapping.Wrap };
                var v = new MarkdownView(_size, _compact, _deep + 1) { RunCode = RunCode }; v.Set(body); return v;
            }
            if (head[0] == 'Q') return new Border { Child = In(), BorderBrush = Quote, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(0, 0, 0, 8) };
            if (head[0] == 'N')
            {
                var bits = head[1..].Split('\x03');
                var (glyph, name, tint) = bits[0] switch { "warning" or "caution" or "danger" => ("\uE7BA", bits[0] == "warning" ? "Внимание" : "Осторожно", "#E0B88A"), "tip" or "success" => ("\uE82F", "Совет", "#A8C99A"), "important" => ("\uE8C9", "Важно", "#C7A6E8"), _ => ("\uE946", "Заметка", "#9CC4FF") };
                var top = UI.IconLabel(glyph, bits.Length > 1 && bits[1] != "" ? bits[1] : I18n.T(name), _size).Own(); foreach (var t in top.Children.OfType<TextBlock>()) { t.Foreground = B(tint); t.Tag = "no-translate"; }
                var inner = In(); inner.Margin = new Thickness(0, 6, 0, 0);
                return new Border { Child = body.Trim() == "" ? top : UI.Col(top, inner), Background = L.Card, BorderBrush = B(tint), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 9, 12, 8), Margin = new Thickness(0, 4, 0, 10) };
            }
            var mark = UI.Icon("\uE76C", 10, L.Soft).VA(VerticalAlignment.Center); var title = new TextBlock { FontSize = _size, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Tag = "no-translate" };
            Inline(title.Inlines, head.Length > 1 ? head[1..] : I18n.T("Подробнее"));
            var hold = new Border { Margin = new Thickness(18, 6, 0, 0) }; hold.Show(false);
            var line = UI.Grid("a,*").Add(mark.M(0, 0, 8, 0), title.At(0, 1)); line.Background = Brushes.Transparent; line.Cursor = Cursors.Hand;
            line.MouseLeftButtonUp += (_, __) => { bool open = hold.Visibility != Visibility.Visible; if (hold.Child == null) hold.Child = In(); hold.Show(open); mark.Text = open ? "\uE70D" : "\uE76C"; };
            return UI.Col(line, hold).M(0, 2, 0, 10);
        }

        /// <summary>
        /// Картинка из ответа. Сама из интернета не грузится: адрес придумала модель, и в нём могут утечь слова разговора. Нажал — открылась.
        /// </summary>
        FrameworkElement Picture(string url, string alt)
        {
            FrameworkElement Show(byte[] b)
            {
                var img = new System.Windows.Media.Imaging.BitmapImage(); img.BeginInit(); img.StreamSource = new System.IO.MemoryStream(b); img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; img.DecodePixelWidth = 1000; img.EndInit(); img.Freeze();
                return new Border { Child = new Image { Source = img, MaxWidth = Math.Min(560, img.Width), MaxHeight = 420, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, ToolTip = alt == "" ? null : alt }, Margin = new Thickness(0, 4, 0, 4) };
            }
            try { if (url.StartsWith("data:image/") && url.IndexOf(";base64,") is > 0 and var at && !url.StartsWith("data:image/svg")) return Show(Convert.FromBase64String(url[(at + 8)..])); } catch (Exception e) when (e is FormatException or NotSupportedException or System.IO.IOException or ArgumentException) { }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return UI.Text(alt == "" ? url : alt, _size, false, L.Soft).Own();
            var box = new Border { VerticalAlignment = VerticalAlignment.Bottom };
            var ask = UI.Pill(UI.IconLabel("\uEB9F", $"{(alt == "" ? I18n.T("Картинка") : alt)} · {u.Host}", 12).Own(), null, false, "Показать картинку с этого сайта"); ask.Margin = new Thickness(0, 2, 0, 2);
            ask.Click += async (_, __) =>
            {
                ask.IsEnabled = false;
                try { box.Child = Show(await AiAgent.Bytes(url, 12 << 20, default)); }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or InvalidOperationException or NotSupportedException or System.IO.IOException or OperationCanceledException or ArgumentException) { ask.IsEnabled = true; App.Island?.Toast("\uEB9F", "Картинка не открылась", e.Message); }
            };
            box.Child = ask; return box;
        }

        FrameworkElement Code(string block)
        {
            var (head, body) = Cut(block);
            var lang = head[1..];
            var text = new TextBlock { FontFamily = MonoFont, FontSize = _size - 1, LineHeight = (_size - 1) * 1.5, Foreground = L.Text, Tag = "no-translate", TextWrapping = TextWrapping.NoWrap };
            Colour(text.Inlines, body, lang, L);
            var scroll = new ScrollViewer { Content = text, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 460, Padding = new Thickness(14, 4, 14, 12) };
            scroll.PreviewMouseWheel += (s, e) => { if (scroll.ScrollableHeight < 1) Pass(s, e); };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            void Tool(string glyph, string tip, Action a) => tools.Children.Add(UI.IconBtn(glyph, a, 11, 26, tip));
            if (RunCode != null && lang is "powershell" or "ps1" or "ps") Tool("\uE768", "Выполнить — помощник сначала спросит", () => RunCode(body));
            Tool("\uE74E", "Сохранить файлом", () => Save(body, lang));
            Tool("\uE8C8", "Скопировать код", () => { ClipboardService.I.CopyBack(body); App.Island?.Toast("", "Скопировано", null); });
            var top = UI.Grid("*,a").Add(UI.Text(lang == "" ? I18n.T("код") : lang, 11, false, L.Soft).Own().VA(VerticalAlignment.Center), tools.At(0, 1)).M(14, 4, 6, 0);
            return new Border { Background = CodeBack, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 4, 0, 10), Child = UI.Grid(null, "a,*").Add(top, scroll.At(1, 0)) };
        }

        static void Save(string body, string lang)
        {
            var ext = lang switch { "csharp" or "cs" => "cs", "python" or "py" => "py", "javascript" or "js" => "js", "typescript" or "ts" => "ts", "rust" or "rs" => "rs", "html" => "html", "css" => "css", "json" => "json", "markdown" or "md" => "md", "powershell" => "ps1", "sql" => "sql", "xml" => "xml", "yaml" or "yml" => "yml", "java" => "java", "kotlin" => "kt", "cpp" or "c++" => "cpp", "c" => "c", "go" => "go", _ => "txt" };
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "код." + ext, Filter = "." + ext + "|*." + ext + "|*.*|*.*" };
            if (d.ShowDialog() == true) System.IO.File.WriteAllText(d.FileName, body, new UTF8Encoding(false));
        }

        static readonly Regex Parts = new(@"(?<n>//[^\n]*|/\*.*?(?:\*/|$)|(?<![\w&$])#(?!\w{3,8}\b)[^\n]*|--\s[^\n]*|<!--.*?(?:-->|$))|(?<s>""""""[\s\S]*?(?:""""""|$)|""(?:\\.|[^""\\\n])*""?|'(?:\\.|[^'\\\n])*'|`(?:\\.|[^`\\])*`?)|(?<w>\b(?:abstract|as|async|await|base|bool|break|case|catch|char|class|const|continue|def|default|del|delegate|do|double|elif|else|enum|except|export|extends|false|finally|fn|for|foreach|from|func|function|if|impl|implements|import|in|int|interface|is|lambda|let|long|match|mod|mut|namespace|new|nil|None|not|null|or|and|override|package|pass|private|protected|pub|public|raise|readonly|record|ref|return|sealed|select|self|static|string|struct|super|switch|this|throw|trait|true|True|False|try|type|typeof|use|using|val|var|virtual|void|where|while|with|yield|SELECT|FROM|WHERE|INSERT|UPDATE|DELETE|JOIN|ORDER|BY|GROUP|LIMIT|AND|OR)\b)|(?<d>\b\d[\d_.xa-fA-F]*\b)", RegexOptions.Singleline | RegexOptions.Compiled);

        static void Colour(InlineCollection to, string code, string lang, ChatLook l_)
        {
            if (code.Length > 30_000 || lang is "text" or "txt" or "") { to.Add(new Run(code)); return; }
            if (lang is "diff" or "patch")
            {
                foreach (var l in code.Split('\n')) to.Add(new Run(l + "\n") { Foreground = l.StartsWith('+') ? l_.Str : l.StartsWith('-') ? l_.Bad : l.StartsWith("@@") ? l_.Word : l_.Text });
                return;
            }
            int at = 0;
            foreach (Match m in Parts.Matches(code))
            {
                if (m.Index > at) to.Add(new Run(code[at..m.Index]));
                to.Add(new Run(m.Value) { Foreground = m.Groups["n"].Success ? l_.Note : m.Groups["s"].Success ? l_.Str : m.Groups["w"].Success ? l_.Word : l_.Num });
                at = m.Index + m.Length;
            }
            if (at < code.Length) to.Add(new Run(code[at..]));
        }

        FrameworkElement Table(List<string> rows)
        {
            var cells = rows.Select(r => Cut(r).Body.Split('\t')).ToList(); var sides = Cut(rows[0]).Head;
            int cols = Math.Min(12, cells.Max(r => r.Length));
            var g = new Grid();
            for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 340 });
            for (int r = 0; r < cells.Count; r++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int c = 0; c < cols; c++)
                {
                    var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = _size - 0.5, Tag = "no-translate", FontWeight = r == 0 ? FontWeights.SemiBold : FontWeights.Normal, LineHeight = _size * 1.4 };
                    if (c + 1 < sides.Length && sides[c + 1] is 'c' or 'r') t.TextAlignment = sides[c + 1] == 'c' ? TextAlignment.Center : TextAlignment.Right;
                    Inline(t.Inlines, c < cells[r].Length ? cells[r][c] : "");
                    g.Children.Add(new Border { Child = t, Padding = new Thickness(12, 7, 12, 7), BorderBrush = L.Line, BorderThickness = new Thickness(0, 0, 0, r + 1 < cells.Count ? 1 : 0), Background = r == 0 ? L.Card : Brushes.Transparent }.At(r, c));
                }
            }
            var scroll = new ScrollViewer { Content = g, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.PreviewMouseWheel += Pass;
            return new Border { Child = scroll, BorderBrush = L.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 4, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        }
    }
}
