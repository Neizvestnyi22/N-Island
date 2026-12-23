using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;

namespace NIsland.Controls
{
    /// <summary>
    /// Указатель страниц внизу раскрытого острова. «tabs» — стеклянная полоса со значками, «dots» — точки, «line» — дорожка, «none» — пусто.
    /// Значки не пересоздаются при каждом листании: лента просто сдвигается, а «капля» переезжает к новой странице.
    /// </summary>
    public sealed class PageBar : Grid
    {
        const double Cell = 32, Tall = 26, Pad = 3;
        const int Seen = 11, Dots = 9;

        public event Action<int> Picked;

        IReadOnlyList<(string Title, string Glyph, string Font)> _pages = Array.Empty<(string, string, string)>();
        int _index;
        string _mode, _builtFor;
        bool _over;

        StackPanel _strip;
        TranslateTransform _shift;
        Glider _glide;
        SideScroll _roll;

        public PageBar()
        {
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            Background = Brushes.Transparent;
            // точки и дорожка под курсором превращаются в значки (настройка «Иконки страниц»)
            MouseEnter += (_, __) => { _over = true; Refresh(); };
            MouseLeave += (_, __) => { _over = false; Refresh(); };
        }

        static Settings S => Store.Settings;
        string Mode => S.PageMarks == "tabs" || (_over && S.PageIcons) ? "tabs" : S.PageMarks;
        /// <summary>Сколько места нужно полосе по высоте.</summary>
        public static double Room => S.PageMarks == "tabs" ? 36 : 22;

        public void Show(IReadOnlyList<(string Title, string Glyph, string Font)> pages, int index)
        {
            _pages = pages;
            _index = index;
            Refresh();
        }

        void Refresh()
        {
            _mode = Mode;
            if (_pages.Count < 2 || _mode == "none") { Children.Clear(); _builtFor = null; return; }
            if (_mode == "tabs") Tabs(); else if (_mode == "line") Line(); else Marks();
        }

        // ---------- стеклянная полоса ----------

        void Tabs()
        {
            // тот же набор страниц — ленту не трогаем, только двигаем
            string key = "tabs|" + S.ButtonShape + "|" + string.Join("|", _pages.Select(p => p.Title));
            bool fresh = key != _builtFor;
            if (fresh) { _builtFor = key; BuildTabs(); }
            for (int i = 0; i < _strip.Children.Count; i++) Paint(i, false);
            _glide.MoveTo(new Rect(Glider.Room + Cell * _index, Glider.Room, Cell, Tall), !fresh);
            var on = (FrameworkElement)_strip.Children[_index];
            if (fresh) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _roll.Reveal(on, false)); else _roll.Reveal(on);
        }

        /// <summary>Выбранная страница — белая, остальные приглушены: цвет не спорит с содержимым.</summary>
        void Paint(int i, bool over)
        {
            var t = (TextBlock)((Border)_strip.Children[i]).Child;
            t.Opacity = i == _index || over ? 1 : 0.62;
            t.Foreground = Brushes.White;
        }

        void BuildTabs()
        {
            Children.Clear();
            _strip = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < _pages.Count; i++)
            {
                int at = i;
                var p = _pages[i];
                var cell = new Border
                {
                    Width = Cell, Height = Tall, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = p.Title,
                    Child = new TextBlock { Text = p.Glyph, FontFamily = new FontFamily(p.Font), FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                System.Windows.Automation.AutomationProperties.SetName(cell, I18n.T(p.Title));
                cell.MouseEnter += (_, __) => Paint(at, true);
                cell.MouseLeave += (_, __) => Paint(at, false);
                cell.MouseLeftButtonUp += (_, e) => { Picked?.Invoke(at); e.Handled = true; };
                _strip.Children.Add(cell);
            }
            // страниц больше, чем помещается: ленту крутят колесом или тянут, не переключая страницу
            _glide = new Glider(_strip, null, Looks.ButtonRadius(Tall), 0.19) { Margin = new Thickness(0) };
            _roll = new SideScroll(_glide, Glider.Room) { Width = Cell * Math.Min(Seen, _pages.Count) + Glider.Room * 2, Margin = new Thickness(Pad - Glider.Room) };
            Children.Add(new Border { CornerRadius = new CornerRadius(Looks.ButtonRadius(Tall + Pad * 2)), Background = UI.Hex("#16FFFFFF"), BorderBrush = UI.Res("SoftRimBrush"), BorderThickness = new Thickness(1) });
            Children.Add(_roll);
        }

        // ---------- дорожка ----------

        void Line()
        {
            const double all = 84;
            double part = Math.Max(10, all / _pages.Count);
            if (_builtFor != "line" + _pages.Count)
            {
                _builtFor = "line" + _pages.Count;
                Children.Clear();
                _shift = new TranslateTransform();
                Children.Add(new Grid
                {
                    Width = all, Height = 16, Background = Brushes.Transparent, Children =
                    {
                        new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = UI.Hex("#30FFFFFF") },
                        new Border { Height = 3, Width = part, CornerRadius = new CornerRadius(1.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = _shift },
                    },
                });
            }
            Motion.To(_shift, TranslateTransform.XProperty, (all - part) * _index / (_pages.Count - 1), 420);
        }

        // ---------- точки: окно из девяти вокруг текущей, крайние меньше ----------

        void Marks()
        {
            _builtFor = null;
            Children.Clear();
            bool window = _pages.Count > Dots;
            int from = window ? Math.Clamp(_index - Dots / 2, 0, _pages.Count - Dots) : 0, to = window ? from + Dots : _pages.Count;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = from; i < to; i++)
            {
                int at = i;
                bool active = i == _index, edge = !active && ((i == from && from > 0) || (i == to - 1 && to < _pages.Count));
                double d = edge ? 4 : 6;
                var dot = new Border { Width = active ? 14 : d, Height = d, CornerRadius = new CornerRadius(d / 2), Background = active ? Brushes.White : UI.Hex("#60FFFFFF") };
                var hit = new Border { Padding = new Thickness(3, 5, 3, 5), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = _pages[i].Title, Child = dot };
                hit.MouseLeftButtonUp += (_, e) => { Picked?.Invoke(at); e.Handled = true; };
                if (active) Motion.To(dot, WidthProperty, 14, 420, from: 6);
                row.Children.Add(hit);
            }
            Children.Add(row);
        }
    }
}
