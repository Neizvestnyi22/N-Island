using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Монитор ПК: четыре живых графика и программы, которые их нагружают. В маленьком виде — полоска поверх окон.</summary>
    public sealed class MonitorWindow : ServiceWindow
    {
        /// <summary>График за последние две минуты.</summary>
        sealed class Graph : FrameworkElement
        {
            const int N = 120;
            readonly double[] _v = new double[N];
            readonly Brush _fill; readonly Pen _pen;
            int _n;
            public double Top = 100;
            public bool Auto;
            public Graph(string hex)
            {
                var c = UI.Hex(hex).Color;
                _fill = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)); _fill.Freeze();
                _pen = new Pen(new SolidColorBrush(c), 1.6) { LineJoin = PenLineJoin.Round }; _pen.Freeze();
            }
            public void Add(double v) { Array.Copy(_v, 1, _v, 0, N - 1); _v[N - 1] = v; if (_n < N) _n++; if (IsVisible) InvalidateVisual(); }
            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight;
                if (w < 4 || h < 4) return;
                var line = new Pen(ServiceWindow.Line, 1); line.Freeze();
                for (int i = 1; i < 4; i++) dc.DrawLine(line, new Point(0, Math.Round(h * i / 4) + 0.5), new Point(w, Math.Round(h * i / 4) + 0.5));
                if (_n < 2) return;
                double top = Auto ? Math.Max(Top, _v.Max() * 1.15) : Top;
                Point P(int i) => new(w * i / (N - 1), h - 1 - Math.Clamp(_v[i] / top, 0, 1) * (h - 3));
                StreamGeometry G(bool closed)
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        int s = N - _n;
                        c.BeginFigure(closed ? new Point(P(s).X, h) : P(s), closed, closed);
                        for (int i = closed ? s : s + 1; i < N; i++) c.LineTo(P(i), !closed, true);
                        if (closed) c.LineTo(new Point(w, h), false, false);
                    }
                    g.Freeze();
                    return g;
                }
                dc.DrawGeometry(_fill, null, G(true));
                dc.DrawGeometry(null, _pen, G(false));
            }
        }

        readonly Graph _cpu = new("#7FB2E5"), _ram = new("#B39DDB"), _net = new("#8CC9A1") { Auto = true, Top = 200_000 }, _disk = new("#E0B88A") { Auto = true, Top = 2_000_000 };
        readonly TextBlock _cpuV = Big(), _ramV = Big(), _netV = Big(), _diskV = Big(), _mini = UI.Text("", 13, true);
        static TextBlock Big() => UI.Text("—", 20, true).Own();
        readonly StackPanel _list = new();
        readonly TextBox _find = UI.Box("Найти программу");
        readonly TextBlock _status = UI.Text("", 12, false, Soft);
        readonly Procs.Meter _meter = new();
        readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly FrameworkElement _full;
        List<AppLoad> _last = new();
        string _by = "cpu";
        long _bytes, _at;
        int _n;
        bool _busy, _small;
        double _w, _h;

        public static void Open() => ServiceWindow.Show("monitor", () => new MonitorWindow());

        MonitorWindow() : base("monitor", "Монитор ПК", "\uE9D9", 900, 720, 240, 60)
        {
            _mini.Own(); _status.Own();
            Tools.Children.Add(UI.IconBtn("\uE90F", () => App.ShowCenter("perf"), 13, 30, "Центр управления"));
            Tools.Children.Add(UI.IconBtn("\uE73F", Small, 13, 30, "Маленький вид поверх окон"));
            Border Tile(string name, TextBlock v, Graph g) => Panel_(UI.Grid(null, "a,a,*").Add(UI.Text(name, 12, false, Soft), v.M(0, 2, 0, 8).At(1, 0), g.At(2, 0)), 14);
            var graphs = UI.Grid("*,*", "150,150").Add(Tile("Процессор", _cpuV, _cpu).M(0, 0, 6, 6), Tile("Память", _ramV, _ram).M(6, 0, 0, 6).At(0, 1), Tile("Сеть", _netV, _net).M(0, 6, 6, 0).At(1, 0), Tile("Диск", _diskV, _disk).M(6, 6, 0, 0).At(1, 1));
            var tabs = UI.Tabs(new[] { ("cpu", "Процессор"), ("mem", "Память"), ("disk", "Диск") }, _by, k => { _by = k; List(); }, 30, 12);
            _find.TextChanged += (_, __) => List();
            var head = UI.Grid("a,*,220").Add(tabs, _status.VA(VerticalAlignment.Center).M(12, 0, 12, 0).At(0, 1), _find.At(0, 2)).M(0, 14, 0, 8);
            _full = UI.Grid(null, "a,a,*").M(16, 0, 16, 14).Add(graphs, head.At(1, 0), new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.At(2, 0));
            Body.Children.Add(_full);
            _tick.Tick += (_, __) => _ = Step();
            Loaded += (_, __) => { _tick.Start(); _ = Step(); };
            Closed += (_, __) => _tick.Stop();
            // свёрнутое окно ничего не считает
            StateChanged += (_, __) => { if (WindowState == WindowState.Minimized) _tick.Stop(); else _tick.Start(); };
        }

        void Small()
        {
            _small = !_small;
            _full.Show(!_small);
            if (_small)
            {
                (_w, _h) = (ActualWidth, ActualHeight);
                Head.Children[0].Show(false);
                if (_mini.Parent == null) Head.Children.Add(_mini.VA(VerticalAlignment.Center));
                _mini.Show(true); Topmost = true; Width = 470; Height = 46; ResizeMode = ResizeMode.NoResize;
            }
            else { Head.Children[0].Show(true); _mini.Show(false); Topmost = false; ResizeMode = ResizeMode.CanResize; Width = _w; Height = _h; }
        }

        static long Traffic()
        {
            long sum = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    try { var s = n.GetIPStatistics(); sum += s.BytesReceived + s.BytesSent; } catch (NetworkInformationException) { }
            return sum;
        }

        static string Speed(double b) => (b > 1e6 ? $"{b / 1048576:0.0} {I18n.T("МБ/с")}" : $"{b / 1024:0} {I18n.T("КБ/с")}");
        static string Mem(long b) => b > 1L << 30 ? $"{b / 1073741824.0:0.0} {I18n.T("ГБ")}" : $"{b / 1048576.0:0} {I18n.T("МБ")}";

        async Task Step()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                bool apps = _n++ % 2 == 0;   // программы — раз в две секунды, этого хватает
                var (cpu, ram, bytes, list) = await Task.Run(() => (SystemService.I.CpuPercent(), SystemService.I.RamPercent(), Traffic(), apps ? _meter.Next() : null));
                long now = Environment.TickCount64;
                double net = _at > 0 && bytes >= _bytes ? (bytes - _bytes) * 1000.0 / Math.Max(1, now - _at) : 0;
                (_bytes, _at) = (bytes, now);
                if (list != null) _last = list;
                double disk = _last.Sum(a => (double)a.Disk);
                _cpu.Add(cpu); _ram.Add(ram); _net.Add(net); _disk.Add(disk);
                _cpuV.Text = cpu + "%"; _ramV.Text = ram + "%"; _netV.Text = Speed(net); _diskV.Text = Speed(disk);
                _mini.Text = $"{I18n.T("ЦП")} {cpu}%   {I18n.T("ОЗУ")} {ram}%   {Speed(net)}";
                if (list != null && !_small && !_list.IsMouseOver) List();
            }
            finally { _busy = false; }
        }

        void List()
        {
            Func<AppLoad, double> val = _by switch { "mem" => a => a.Memory, "disk" => a => a.Disk, _ => a => a.Cpu };
            var q = _find.Text.Trim();
            var list = _last.Where(a => q == "" || a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).OrderByDescending(val).Take(q == "" ? 14 : 40).ToList();
            double max = Math.Max(1e-6, list.Count > 0 ? val(list[0]) : 1);
            _list.Children.Clear();
            foreach (var a in list)
            {
                var name = UI.Text(a.Title, 13).Own(); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var bar = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Soft, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 220 * val(a) / max), Margin = new Thickness(0, 5, 0, 0), Opacity = 0.7 };
                TextBlock Num(string s, string by) => UI.Text(s, 12.5, _by == by, _by == by ? null : Soft).Own().HA(HorizontalAlignment.Right).VA(VerticalAlignment.Center);
                var end = UI.PillSure("Закрыть", async () => { int n = await Procs.Close(a.Name); _status.Text = n > 0 ? $"{I18n.T("Закрыто")}: {a.Title}" : I18n.T("Не получилось закрыть"); }, "Сначала попросит закрыться, потом завершит").Small();
                end.Opacity = 0;
                if (a.Vital) { end.IsEnabled = false; end.Visibility = Visibility.Hidden; }
                var row = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 8, 6), Child = UI.Grid("*,70,90,90,110").Add(UI.Col(name, bar), Num($"{a.Cpu:0.0}%", "cpu").At(0, 1), Num(Mem(a.Memory), "mem").At(0, 2), Num(a.Disk > 1024 ? Speed(a.Disk) : "—", "disk").At(0, 3), end.HA(HorizontalAlignment.Right).VA(VerticalAlignment.Center).At(0, 4)) };
                row.MouseEnter += (_, __) => { row.Background = Card; end.Opacity = 1; }; row.MouseLeave += (_, __) => { row.Background = Brushes.Transparent; end.Opacity = 0; };
                _list.Children.Add(row);
            }
            if (list.Count == 0) _list.Children.Add(UI.Text(_last.Count == 0 ? "Считаю…" : "Ничего не нашлось", 12.5, false, Soft).M(10, 8, 0, 0));
        }
    }
}
