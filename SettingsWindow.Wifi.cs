using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Центр управления: разделы «Wi-Fi» (анализ и инструменты) и «OSINT и проверки».</summary>
    public partial class SettingsWindow
    {
        /// <summary>Таблица «название — значение» для результатов.</summary>
        static UIElement Table(IEnumerable<(string K, string V)> rows)
        {
            var sp = new StackPanel { Margin = new Thickness(14, 4, 14, 10) };
            foreach (var (k, v) in rows)
            {
                var g = UI.Grid("170,*").M(0, 3, 0, 3).Add(
                    new TextBlock { Text = I18n.T(k), FontSize = 12, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap },
                    new TextBox
                    {
                        Text = I18n.T(v ?? ""), FontSize = 12.5, Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), Tag = "no-translate",
                    }.At(0, 1));
                sp.Children.Add(g);
            }
            return sp;
        }

        static TextBlock Info(string text, string color = null) => new()
        {
            Style = HideEmpty,
            Text = I18n.T(text), FontSize = 12.5, Foreground = color != null ? UI.Hex(color) : UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 6, 14, 6),
        };

        // ------------------------------------------------------------------
        //  Wi-Fi
        // ------------------------------------------------------------------

        /// <summary>Загрузка каналов полосками: свободный — зелёный, занятый — оранжевый/красный, текущий и лучший отмечены.</summary>
        static UIElement ChannelBars(List<ChannelLoad> table, string band)
        {
            var rows = table.Where(c => c.Band == band).ToList();
            double max = Math.Max(1, rows.Max(c => c.Load));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(14, 4, 14, 2) };
            foreach (var c in rows)
            {
                double h = 6 + 54 * c.Load / max;
                var color = c.Load < 0.15 ? "#30D158" : c.Load < 1 ? "#FFD60A" : c.Load < 2 ? "#FF9F0A" : "#FF453A";
                var bar = new Border { Height = h, Width = 12, CornerRadius = new CornerRadius(3), Background = UI.Hex(color), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
                var col = new Grid { Height = 92, ToolTip = $"{I18n.T("Канал")} {c.Channel}: {I18n.T("сетей")} {c.Networks}" + (c.Current ? " · " + I18n.T("твой") : "") + (c.Best ? " · " + I18n.T("лучший") : "") };
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(62) });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                col.Add(bar,
                    UI.Text(c.Channel.ToString(), 10, c.Current || c.Best, c.Current ? Brushes.White : UI.Dim).HA(HorizontalAlignment.Center).At(1, 0),
                    UI.Text(c.Current ? "●" : c.Best ? "★" : "", 9, false, c.Current ? UI.Hex("#64D2FF") : UI.Hex("#30D158")).HA(HorizontalAlignment.Center).At(2, 0));
                grid.Children.Add(col);
            }
            return grid;
        }

        /// <summary>Windows 11 прячет сети от программ, пока не разрешено местоположение, — говорим прямо и открываем нужную страницу.</summary>
        static UIElement AskLocation() => UI.Col(
            Info("Windows не показывает сети: для этого нужен доступ к местоположению. Включи «Службы определения местоположения» и «Разрешить классическим приложениям доступ».", "#FF9F0A"),
            UI.Pill("Открыть настройки", () => SystemService.Run("ms-settings:privacy-location")).HA(HorizontalAlignment.Left).M(14, 0, 14, 8));

        /// <summary>QR-код сохранённой сети: код рисуется здесь же, пароль никуда не уходит.</summary>
        static async Task<string> ShowWifiQr(string profile)
        {
            var (qr, ssid, error) = await WifiTools.GuestQr(profile);
            if (error != null) return error;
            QrWindow.Show(qr, ssid, I18n.T("Наведи камеру телефона — он подключится сам, пароль вводить не нужно"));
            return null;
        }

        UIElement WifiSec()
        {
            var page = new StackPanel();
            var status = Status();

            // полная проверка сети с советами
            var health = new StackPanel();
            var channels = new StackPanel();
            async Task<string> CheckAll()
            {
                health.Children.Clear();
                var p = Loading("Проверяю сеть…");
                health.Children.Add(p);
                var (items, table, _) = await WifiTools.Health(s => Dispatcher.BeginInvoke(new Action(() => p.Text = I18n.T(s))));
                health.Children.Clear();
                int bad = items.Count(i => i.Level == 2), warn = items.Count(i => i.Level == 1);
                health.Children.Add(Info(bad > 0 ? $"Есть проблемы: {bad}, советов: {warn}" : warn > 0 ? $"Всё работает, советов по улучшению: {warn}" : "Сеть в отличном состоянии ✓",
                    bad > 0 ? "#FF453A" : warn > 0 ? "#FF9F0A" : "#30D158"));
                foreach (var it in items.OrderByDescending(i => i.Level))
                {
                    var (glyph, color) = it.Level switch { 2 => ("", "#FF453A"), 1 => ("", "#FF9F0A"), _ => ("", "#30D158") };
                    health.Children.Add(UI.Grid("a,*").M(14, 6, 14, 6).Add(
                        UI.Icon(glyph, 14, UI.Hex(color)).VA(VerticalAlignment.Top).M(0, 2, 10, 0),
                        UI.Col(new TextBlock { Text = I18n.T(it.Title), FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                               string.IsNullOrEmpty(it.Advice) ? null : new TextBlock { Text = I18n.T(it.Advice), FontSize = 12, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }).At(0, 1)));
                }
                RenderChannels(table);
                return null;
            }
            void RenderChannels(List<ChannelLoad> table)
            {
                channels.Children.Clear();
                channels.Children.Add(Info(I18n.T("Свободные каналы") + " — " + WifiTools.FreeChannels(table), "#9FD0FF"));
                channels.Children.Add(UI.Text("2,4 ГГц", 12, true, UI.Dim).M(14, 4, 0, 0));
                channels.Children.Add(ChannelBars(table, "2,4 ГГц"));
                channels.Children.Add(UI.Text("5 ГГц", 12, true, UI.Dim).M(14, 6, 0, 0));
                channels.Children.Add(ChannelBars(table, "5 ГГц"));
                if (table.Any(c => c.Band == "6 ГГц"))
                {
                    channels.Children.Add(UI.Text("6 ГГц", 12, true, UI.Dim).M(14, 6, 0, 0));
                    channels.Children.Add(ChannelBars(table, "6 ГГц"));
                }
                channels.Children.Add(Info("● — твой канал, ★ — самый свободный из рекомендуемых. На 2,4 ГГц выбирай только 1, 6 или 11 — остальные перекрываются. На 5 ГГц каналы 52–144 — «радарные» (DFS), там бывают короткие обрывы."));
            }
            page.Children.Add(Group("Проверка сети и советы",
                Item("Проверить всё", "Сигнал и скорость соединения, диапазон (есть ли у роутера 5 ГГц), загрузка канала, защита и WPS, стандарт роутера против адаптера, " +
                                      "задержки и потери до роутера и интернета, скорость твоего DNS против Cloudflare и Google, свежесть драйвера, лимитное подключение. По каждому пункту — совет.",
                     Safety.Safe, Act("Проверить всё", CheckAll, null, true)),
                health));
            page.Children.Add(Group("Загрузка каналов", Item("Сканировать каналы", "Сколько сетей на каждом канале и насколько они мешают. Свободный канал выставляется в настройках роутера.", Safety.Safe,
                Act("Сканировать", async () =>
                {
                    channels.Children.Clear();
                    channels.Children.Add(Loading("Сканирую эфир…"));
                    var aps = await WifiTools.Nearby();
                    if (aps.Count == 0 && WifiTools.Denied) { channels.Children.Clear(); channels.Children.Add(AskLocation()); return null; }
                    RenderChannels(WifiTools.ChannelTable(aps, await WifiTools.Current()));
                    return null;
                })), channels));

            var speed = Info("");
            page.Children.Add(Group("Скорость интернета",
                Item("Замер скорости", "Скачивание и задержка через серверы Cloudflare — без рекламы и регистрации.", Safety.Safe,
                     Act("Замерить", async () => { speed.Text = I18n.T("Замеряю…"); speed.Text = I18n.T(await ApiTools.SpeedTest()); return null; })),
                speed));

            var link = new StackPanel();
            link.Children.Add(Loading());
            async Task LoadLink()
            {
                var l = await WifiTools.Current();
                link.Children.Clear();
                if (l == null && WifiTools.Denied) { link.Children.Add(AskLocation()); return; }
                if (l == null) { link.Children.Add(Info(WifiTools.HasAdapter ? "Wi-Fi не подключён" : "Wi-Fi адаптер не найден")); return; }
                link.Children.Add(Table(new[]
                {
                    ("Сеть", l.Ssid), ("Сигнал", $"{l.Signal}% · {l.Rssi} dBm · {I18n.T(WifiTools.SignalWord(l.Rssi))}"),
                    ("Диапазон и канал", $"{l.Band} · {I18n.T("канал")} {l.Channel} · {I18n.T("ширина")} {l.Width} {I18n.T("МГц")}"), ("Стандарт", l.Standard),
                    ("Скорость соединения", $"↓ {l.RxMbps:0} · ↑ {l.TxMbps:0} " + I18n.T("Мбит/с")), ("Защита", I18n.T(l.Security)),
                    ("Точка доступа (BSSID)", l.Bssid), ("Шлюз (роутер)", WifiTools.Gateway()?.ToString() ?? "—"), ("Адаптер", l.Adapter),
                }));
                if (l.Security is "Открытая" or "WEP")
                    link.Children.Add(Info("Сеть без надёжной защиты: всё, что не идёт по https, могут подсмотреть. Включай VPN.", "#FF9F0A"));
                if (l.Band.StartsWith("2") && l.Rssi > -60)
                    link.Children.Add(Info("Подключение на 2,4 ГГц при хорошем сигнале — если у роутера есть 5 ГГц, подключись к ней: будет в разы быстрее.", "#9FD0FF"));
            }
            _ = LoadLink();
            link.Live(TimeSpan.FromSeconds(5), LoadLink);   // сигнал и скорость меняются — таблица обновляется сама
            page.Children.Add(Group("Подключение", link,
                Item("Переподключиться", "Отключиться и подключиться к той же сети заново — помогает, когда интернет «подвис», а значок Wi-Fi есть.", Safety.Safe,
                     Act("Переподключить", async () => { var r = await WifiTools.Reconnect(); await LoadLink(); return r; }, status)),
                Item("Предупреждать о слабом сигнале", "Раз в 30 секунд смотрит сигнал; ниже порога — всплывашка на острове (повторно — только когда сигнал вернётся и снова упадёт).", Safety.Safe,
                     Stepper(nameof(Settings.WifiSignalAlert), 0, 80, 10, v => v == 0 ? I18n.T("выкл") : "< " + v + "%")),
                Item("Настройки роутера", "Открыть страницу роутера в браузере (адрес шлюза) — там меняется пароль, канал, имя сети.", Safety.Safe,
                     UI.Pill("Открыть", WifiTools.OpenRouter)),
                Item("Поделиться сетью по QR-коду", "Гость наводит камеру телефона — и он в сети, диктовать пароль не нужно. Код рисуется на этом компьютере и никуда не отправляется.", Safety.Safe,
                     Act("Показать QR", async () => await WifiTools.Current() is { } l ? await ShowWifiQr(l.Profile) : "Wi-Fi не подключён", null, true)),
                Item("Мобильный хот-спот", "Раздать интернет с ноутбука на телефон или другой ноутбук.", Safety.Safe,
                     UI.Pill("Открыть", () => SystemService.Run("ms-settings:network-mobilehotspot")))));
            page.Children.Add(status);

            // качество связи
            var quality = new StackPanel();
            page.Children.Add(Group("Качество связи — где проблема",
                Item("Проверить", "20 пингов до роутера и столько же до интернета одновременно, плюс время DNS. Покажет, виноват Wi-Fi в квартире или провайдер.", Safety.Safe,
                     Act("Проверить", async () =>
                     {
                         quality.Children.Clear();
                         var p = Loading("Проверяю…");
                         quality.Children.Add(p);
                         var q = await WifiTools.TestQuality(s => Dispatcher.BeginInvoke(new Action(() => p.Text = I18n.T(s))));
                         quality.Children.Clear();
                         quality.Children.Add(Info(q.Verdict, q.Verdict.StartsWith("Отлично") || q.Verdict.StartsWith("Хорошо") ? "#30D158" : "#FF9F0A"));
                         quality.Children.Add(Info(q.Advice));
                         quality.Children.Add(Table(new[]
                         {
                             ("До роутера", q.GwLoss < 0 ? "не отвечает на проверку — так настроен" : $"{q.GwMs:0} мс · разброс {q.GwJitter:0} мс · потери {q.GwLoss:0}%"),
                             ("До интернета (1.1.1.1)", $"{q.NetMs:0} мс · разброс {q.NetJitter:0} мс · потери {q.NetLoss:0}%"),
                             ("DNS", q.DnsMs >= 0 ? $"{q.DnsMs:0} мс" : "не ответил"),
                         }));
                         return null;
                     }, null, true)),
                quality));

            // сети рядом
            var nets = new StackPanel();
            async Task<string> Scan()
            {
                nets.Children.Clear();
                nets.Children.Add(Loading("Сканирую эфир…"));
                var aps = await WifiTools.Nearby();
                var l = await WifiTools.Current();
                nets.Children.Clear();
                var (now, best) = WifiTools.ChannelAdvice(aps, l);
                if (now != "") nets.Children.Add(Info(now + ". " + best, "#9FD0FF"));
                if (aps.Count == 0 && WifiTools.Denied) { nets.Children.Add(AskLocation()); return null; }
                if (aps.Count == 0) nets.Children.Add(Info("Сетей не видно. Если Wi-Fi включён — разреши доступ к местоположению: Параметры → Конфиденциальность → Расположение."));
                int b24 = aps.Count(a => a.Band.StartsWith("2")), b5 = aps.Count - b24;
                if (aps.Count > 0) nets.Children.Add(Info($"Видно точек доступа: {aps.Count} (2,4 ГГц — {b24}, 5/6 ГГц — {b5})"));
                foreach (var a in aps.Take(40))
                {
                    bool weak = a.Security is "Открытая" or "WEP";
                    nets.Children.Add(UI.Grid("*,a").M(14, 5, 14, 5).Add(
                        UI.Col(new TextBlock { Text = (a.Current ? "● " : "") + a.Ssid, FontSize = 13, FontWeight = FontWeights.SemiBold, Tag = "no-translate" },
                               UI.Text($"{a.Band} · {I18n.T("канал")} {a.Channel} · {a.Width} {I18n.T("МГц")} · {a.Standard} · {I18n.T(a.Security)}" + (a.Stations >= 0 ? $" · {I18n.T("устройств")}: {a.Stations}" : "") +
                                       (a.Busy >= 0 ? $" · {I18n.T("эфир занят")}: {a.Busy}%" : "") + $" · {a.Bssid}", 11, false, weak ? UI.Hex("#FF9F0A") : UI.Dim)),
                        UI.Text($"{WifiTools.Bars(a.Signal)}  {a.Signal}% · {a.Rssi} dBm", 12, true).At(0, 1)));
                }
                return null;
            }
            page.Children.Add(Group("Сети рядом и выбор канала",
                Item("Сканировать", "Все сети вокруг: сила сигнала, канал, стандарт и защита. По загрузке каналов подскажу, какой канал выбрать в роутере.", Safety.Safe,
                     Act("Сканировать", Scan)),
                nets));

            // устройства
            var devs = new StackPanel();
            page.Children.Add(Group("Кто подключён к моей сети",
                Item("Найти устройства", "Опрашивает адреса твоей домашней сети и показывает телефоны, ноутбуки, телевизоры и умные устройства. Незнакомое устройство — повод сменить пароль Wi-Fi.", Safety.Safe,
                     Act("Найти", async () =>
                     {
                         devs.Children.Clear();
                         var p = Loading("Ищу устройства…");
                         devs.Children.Add(p);
                         var list = await LanWatch.Scan(s => Dispatcher.BeginInvoke(new Action(() => p.Text = I18n.T(s))));
                         devs.Children.Clear();
                         devs.Children.Add(Info($"Устройств в сети: {list.Count}"));
                         var makers = new Dictionary<LanWatch.Found, Action>();
                         foreach (var f in list)
                         {
                             var d = f.Device;
                             var title = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Tag = "no-translate" };
                             var sub = UI.Text("", 11, false, UI.Dim);
                             sub.Tag = "no-translate";
                             void Fill()
                             {
                                 title.Text = f.Title;
                                 sub.Text = string.Join(" · ", new[] { f.New ? I18n.T("новое") : null, I18n.T(d.Kind), f.Title == d.Ip ? null : d.Ip, f.Seen?.Vendor == f.Title ? null : f.Seen?.Vendor, d.Mac,
                                                                       f.Seen == null || f.New ? null : I18n.T("впервые") + " " + f.Seen.First.ToString("dd.MM.yyyy") }.Where(s => !string.IsNullOrEmpty(s)));
                             }
                             Fill();
                             makers[f] = Fill;
                             if (f.New) sub.Foreground = UI.Hex("#FF9F0A");
                             var name = new Grid();
                             name.Children.Add(title);
                             var edit = f.Seen == null ? null : UI.IconBtn("\uE70F", () =>
                             {
                                 if (name.Children[0] is TextBox) return;
                                 TextBox box = null;
                                 box = Field(f.Seen.Name ?? "", 220, v => { if (name.Children[0] != box) return; LanWatch.Rename(f.Seen, v); name.Children.Clear(); name.Children.Add(title); Fill(); }, "например, телефон мамы");
                                 box.HorizontalAlignment = HorizontalAlignment.Left;
                                 name.Children.Clear();
                                 name.Children.Add(box);
                                 box.Focus();
                             }, 11, 24, "Своё имя");
                             devs.Children.Add(UI.Grid("*,a,a").M(14, 5, 14, 5).Add(UI.Col(name, sub), UI.Text(d.Ms >= 0 ? $"{d.Ms:0} мс" : "", 12, false, UI.Dim).VA(VerticalAlignment.Center).M(8, 0, 6, 0).At(0, 1), edit?.At(0, 2)));
                         }
                         _ = LanWatch.Vendors(list, f => Dispatcher.BeginInvoke(makers[f]));
                         return null;
                     })),
                Item("Сообщать о новом устройстве", "Время от времени осматривает домашнюю сеть и предупреждает на острове и в Telegram, если подключился кто-то незнакомый. Работает только в сети, где ты уже искал устройства.", Safety.Safe,
                     Stepper(nameof(Settings.LanAlertMinutes), 0, 120, 15, v => v == 0 ? I18n.T("выкл") : I18n.T("раз в") + " " + v + " " + I18n.T("мин"))),
                devs));

            // журнал обрывов
            var drops = new StackPanel();
            page.Children.Add(Group("Почему пропадал Wi-Fi",
                Item("Журнал за неделю", "Windows сама записывает, когда пропала связь и почему: слабый сигнал, роутер отключил, не подошёл пароль. Здесь это по-человечески.", Safety.Safe,
                     Act("Показать", async () =>
                     {
                         drops.Children.Clear();
                         drops.Children.Add(Loading("Читаю журнал…"));
                         var all = await WifiTools.Journal(7);
                         drops.Children.Clear();
                         var bad = all.Where(e => e.Kind != WifiEventKind.Connected).OrderByDescending(e => e.At).ToList();
                         if (all.Count == 0) { drops.Children.Add(Info("Записей нет — за неделю Wi-Fi не подключался и не отключался")); return null; }
                         drops.Children.Add(Info(bad.Count == 0 ? "За неделю ни одного обрыва ✓" : $"Отключений: {bad.Count(e => e.Kind == WifiEventKind.Disconnected)}, неудачных подключений: {bad.Count(e => e.Kind == WifiEventKind.Failed)}",
                             bad.Count == 0 ? "#30D158" : "#9FD0FF"));
                         foreach (var e in bad.Take(20))
                             drops.Children.Add(UI.Grid("a,*").M(14, 4, 14, 4).Add(
                                 UI.Text(e.At.ToString("dd.MM HH:mm"), 11.5, false, UI.Dim).M(0, 1, 12, 0),
                                 UI.Col(new TextBlock { Text = e.Ssid, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Tag = "no-translate" },
                                        new TextBlock { Text = e.Reason, FontSize = 11.5, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Tag = "no-translate" }).At(0, 1)));
                         return null;
                     })),
                drops));

            // сохранённые сети: пароль, забыть
            var saved = new StackPanel();
            saved.Children.Add(Loading());
            _ = Tweaks.WifiProfiles().ContinueWith(t => Dispatcher.Invoke(() =>
            {
                saved.Children.Clear();
                foreach (var name in t.Result.Take(40))
                {
                    var n = name;
                    var pass = UI.Text("", 12.5, true);
                    pass.Tag = "no-translate";
                    UIElement row = null;
                    row = UI.Grid("*,a,a,a,a").M(14, 5, 14, 5).Add(new TextBlock { Text = n, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Tag = "no-translate", VerticalAlignment = VerticalAlignment.Center },
                        pass.M(10, 0, 10, 0).At(0, 1),
                        UI.Pill("Пароль", async () =>
                        {
                            var p = await Tweaks.WifiPassword(n);
                            pass.Text = p != null ? p + "  · " + I18n.T(WifiTools2.Strength(p)) : I18n.T("без пароля / недоступен");
                            if (p != null) ClipboardService.I.CopyBack(p);
                        }, false, "Показать и скопировать пароль").At(0, 2),
                        UI.Pill("Забыть", async () =>
                        {
                            var r = await WifiTools.Forget(n);
                            App.Island?.Toast("", "Wi-Fi", r);
                            if (r.Contains("забыта") && row != null) saved.Children.Remove(row);
                        }, false, "Windows перестанет подключаться к этой сети и удалит её пароль").M(6, 0, 0, 0).At(0, 4),
                        Act("QR", () => ShowWifiQr(n)).M(6, 0, 0, 0).At(0, 3));
                    saved.Children.Add(row);
                }
                if (t.Result.Count == 0) saved.Children.Add(Loading("Сохранённых сетей нет"));
            }));
            page.Children.Add(Group("Сохранённые сети", saved));
            AddWifiExtras(page);
            page.Children.Add(Note("Сканирование эфира и устройств только читает данные и ничего не меняет. Wi-Fi-страница острова показывает сигнал вживую — " +
                                   "походи с ноутбуком по квартире, и график покажет, где связь лучше."));
            return page;
        }

        // ------------------------------------------------------------------
        //  OSINT и проверки
        // ------------------------------------------------------------------

        UIElement OsintSec()
        {
            var page = new StackPanel();
            page.Children.Add(Note("Разведка по открытым источникам: проверка ссылок, сайтов, доменов и IP, утечек пароля и того, что спрятано в фото. " +
                                   "Используются только публичные данные и сервисы без ключей. Инструменты — для своей безопасности и проверки сайтов; " +
                                   "поиска и слежки за людьми здесь нет.").M(4, 0, 4, 14));

            // проверка ссылки
            var linkBox = UI.Box("https://bit.ly/… или любой адрес", 440);
            if (Osint.Pending != null) { linkBox.Text = Osint.Pending; Osint.Pending = null; }
            var linkRes = new StackPanel();
            async Task<string> CheckLink()
            {
                if (string.IsNullOrWhiteSpace(linkBox.Text)) return I18n.T("Вставь ссылку");
                linkRes.Children.Clear();
                linkRes.Children.Add(Loading("Проверяю ссылку…"));
                var r = await Osint.CheckLink(linkBox.Text);
                linkRes.Children.Clear();
                linkRes.Children.Add(Info(r.Verdict, r.Dangerous ? "#FF453A" : r.Suspicious ? "#FF9F0A" : "#30D158"));
                linkRes.Children.Add(Table(new[] { ("Ведёт на", r.Final) }.Concat(r.Chain.Count > 2 ? new[] { ("Цепочка", string.Join("\n→ ", r.Chain)) } : Array.Empty<(string, string)>())));
                foreach (var (bad, text) in r.Signals)
                    linkRes.Children.Add(Info((bad ? "⚠ " : "✓ ") + text, bad ? "#FF9F0A" : null).M(14, 1, 14, 1));
                return null;
            }
            page.Children.Add(Group("Проверка ссылки — фишинг и сокращатели",
                Wide("Ссылка", "Раскрою короткую ссылку, не открывая её, и проверю признаки обмана: возраст домена, подмену букв, бренд в чужом адресе, историю в веб-архиве.",
                     UI.Row(linkBox, Act("Проверить", CheckLink, null, true).M(8, 0, 0, 0))),
                linkRes));

            // домен
            var domBox = UI.Box("example.com", 300);
            var domRes = new StackPanel();
            Func<Task<string>> Show(string title, Func<string, Task<UIElement>> work) => async () =>
            {
                if (string.IsNullOrWhiteSpace(domBox.Text)) return I18n.T("Введи домен или адрес сайта");
                if (!Osint.LooksLikeHost(domBox.Text))
                {
                    domRes.Children.Clear();
                    domRes.Children.Add(Info("Это не похоже на домен или адрес сайта — например, example.com или https://example.com/page", "#FF9F0A"));
                    return null;
                }
                domRes.Children.Clear();
                domRes.Children.Add(Loading(I18n.T(title) + "…"));
                try { var el = await work(domBox.Text.Trim()); domRes.Children.Clear(); domRes.Children.Add(el); }
                catch (Exception e) { domRes.Children.Clear(); domRes.Children.Add(Info(I18n.T("Не получилось: ") + Integrations.Reason(e), "#FF9F0A")); }
                return null;
            };
            var domButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            domButtons.Children.Add(Act("WHOIS", Show("Узнаю владельца домена", async d => Table(await Osint.Whois(d)))).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("DNS-записи", Show("Читаю DNS", async d => Table(await Osint.DnsRecords(d)))).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Сертификат", Show("Проверяю сертификат", async d => Table(await Osint.Certificate(d)))).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Поддомены", Show("Ищу поддомены в журналах сертификатов", async d =>
            {
                var subs = await Osint.Subdomains(d);
                return Table(new[] { ("Найдено", subs.Count.ToString()), ("Поддомены", string.Join("\n", subs.Take(120))) });
            })).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Двойники", async () =>
            {
                Action<string> step = null;
                return await Show("Проверяю похожие имена", async d =>
                {
                    if (domRes.Children.Count > 0 && domRes.Children[0] is TextBlock t) step = s => Dispatcher.BeginInvoke(new Action(() => t.Text = I18n.T(s)));
                    var list = await Osint.Lookalikes(d, step);
                    if (list.Count == 0) return Info("Занятых похожих имён не нашлось ✓", "#30D158");
                    var sp = UI.Col(Info($"Занятых похожих имён: {list.Count}. Само по себе это не обман — у сайта бывают свои запасные адреса, — но в письмах и сообщениях к ним стоит присмотреться.", "#9FD0FF"));
                    sp.Children.Add(Table(list.Take(60).Select(x => (x.Host, x.Why))));
                    return sp;
                })();
            }).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Веб-архив", Show("Смотрю веб-архив", async d =>
            {
                var a = await Osint.Wayback(d);
                var sp = (StackPanel)Table(new[] { ("Первый снимок", a.First == "" ? "нет" : a.First), ("Последний снимок", a.Last == "" ? "нет" : a.Last), ("Снимков (по месяцам)", a.Count + (a.Count >= 500 ? "+" : "")) });
                sp.Children.Add(UI.Pill("Открыть историю сайта", () => SystemService.OpenWeb(a.Url)).HA(HorizontalAlignment.Left).M(0, 6, 0, 0));
                return sp;
            })).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Безопасность сайта", Show("Проверяю заголовки", async d => Table(await Osint.Headers(d)))).M(0, 0, 6, 6));
            domButtons.Children.Add(Act("Технологии и robots.txt", Show("Смотрю, на чём сделан сайт", async d => Table(await Osint.SiteTech(d)))).M(0, 0, 6, 6));
            page.Children.Add(Group("Домен и сайт",
                Wide("Домен", "Кто и когда зарегистрировал, DNS и почта, сертификат, поддомены (Certificate Transparency), как сайт выглядел раньше и насколько он защищён.",
                     UI.Col(domBox, domButtons)),
                domRes));

            // IP
            var ipBox = UI.Box("IP или домен — пусто: мой внешний IP", 300);
            var ipRes = new StackPanel();
            page.Children.Add(Group("IP-адрес",
                Wide("IP", "Страна и город, провайдер и сеть (AS), это дом, хостинг, VPN или мобильная сеть, обратное имя.",
                     UI.Row(ipBox, Act("Узнать", async () =>
                     {
                         ipRes.Children.Clear();
                         if (!string.IsNullOrWhiteSpace(ipBox.Text) && !Osint.LooksLikeHost(ipBox.Text))
                         {
                             ipRes.Children.Add(Info("Это не похоже на IP-адрес или домен — например, 8.8.8.8 или example.com", "#FF9F0A"));
                             return null;
                         }
                         ipRes.Children.Add(Loading());
                         try { var r = await Osint.Ip(ipBox.Text); ipRes.Children.Clear(); ipRes.Children.Add(Table(r)); }
                         catch (Exception e) { ipRes.Children.Clear(); ipRes.Children.Add(Info(I18n.T("Не получилось: ") + Integrations.Reason(e), "#FF9F0A")); }
                         return null;
                     }, null, true).M(8, 0, 0, 0))),
                ipRes));

            // пароль
            var pass = new PasswordBox { Width = 300 };
            var passRes = Info("");
            page.Children.Add(Group("Утечка пароля",
                Wide("Пароль", "Проверю по базе Have I Been Pwned (миллиарды утёкших паролей). Пароль никуда не отправляется: наружу уходят только первые 5 символов его хэша.",
                     UI.Row(pass, Act("Проверить", async () =>
                     {
                         if (pass.Password.Length == 0) return I18n.T("Введи пароль");
                         try
                         {
                             long n = await Osint.PasswordLeaks(pass.Password);
                             pass.Clear();
                             passRes.Foreground = n > 0 ? UI.Hex("#FF453A") : UI.Hex("#30D158");
                             passRes.Text = n > 0 ? I18n.T("Этот пароль есть в утечках: ") + n.ToString("N0", Fmt.Ru) + I18n.T(" раз. Смени его везде, где он используется.")
                                                  : I18n.T("В известных утечках не найден ✓ (это не гарантия надёжности — используй длинные разные пароли)");
                         }
                         catch (Exception e) { passRes.Text = I18n.T("Не получилось: ") + Integrations.Reason(e); }
                         return null;
                     }, null, true).M(8, 0, 0, 0))),
                passRes));

            // фото
            var photoRes = new StackPanel();
            page.Children.Add(Group("Фото: метаданные и местоположение",
                Item("Что спрятано в фото", "Камера, дата и — главное — GPS-координаты места съёмки. Перед отправкой фото незнакомцам проверь и сохрани чистую копию.", Safety.Safe,
                     UI.Pill("Выбрать фото…", () =>
                     {
                         var dlg = new Microsoft.Win32.OpenFileDialog { Filter = I18n.T("Фото") + "|*.jpg;*.jpeg;*.tif;*.tiff;*.png;*.heic" };
                         if (dlg.ShowDialog(this) != true) return;
                         photoRes.Children.Clear();
                         try
                         {
                             var m = Osint.Photo(dlg.FileName);
                             photoRes.Children.Add(Table(m.Items));
                             if (m.Lat != null)
                             {
                                 photoRes.Children.Add(Info("В фото есть координаты места съёмки — любой, кто получит файл, увидит, где оно сделано.", "#FF9F0A"));
                                 var lat = m.Lat.Value.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
                                 var lon = m.Lon.Value.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
                                 photoRes.Children.Add(UI.Pill("Показать на карте", () => SystemService.Run($"https://www.openstreetmap.org/?mlat={lat}&mlon={lon}#map=16/{lat}/{lon}")).HA(HorizontalAlignment.Left).M(14, 0, 0, 6));
                             }
                             var file = dlg.FileName;
                             photoRes.Children.Add(UI.Pill("Сохранить копию без метаданных", () =>
                             {
                                 try { var outp = Osint.StripPhoto(file, m.Orientation); App.Island?.Toast("", "Чистая копия сохранена", System.IO.Path.GetFileName(outp)); System.Diagnostics.Process.Start(NIsland.Core.Sys.Exe("explorer.exe"), $"/select,\"{outp}\"")?.Dispose(); }
                                 catch (Exception e) { App.Island?.Toast("", "Не получилось", e.Message); }
                             }, true).HA(HorizontalAlignment.Left).M(14, 0, 0, 10));
                         }
                         catch (Exception e) { photoRes.Children.Add(Info(I18n.T("Не удалось прочитать файл: ") + e.Message, "#FF9F0A")); }
                     })),
                photoRes));

            // файл
            var fileRes = new StackPanel();
            async void RunFile(string path)
            {
                fileRes.Children.Clear();
                fileRes.Children.Add(Loading("Проверяю файл…"));
                try
                {
                    var r = await Task.Run(() => Osint.CheckFile(path));
                    fileRes.Children.Clear();
                    bool bad = r.Signals.Any(s => s.Bad);
                    fileRes.Children.Add(Info(bad ? "Есть признаки опасности — смотри ниже" : "Явных признаков обмана нет", bad ? "#FF9F0A" : "#30D158"));
                    fileRes.Children.Add(Table(r.Items));
                    foreach (var (b, t) in r.Signals) fileRes.Children.Add(Info((b ? "⚠ " : "✓ ") + t, b ? "#FF9F0A" : null).M(14, 1, 14, 1));
                    if (r.Sha256 != null)
                        fileRes.Children.Add(UI.Row(
                            UI.Pill("Отчёт VirusTotal", () => SystemService.Run("https://www.virustotal.com/gui/file/" + r.Sha256), true),
                            UI.Pill("Скопировать хэш", () => { ClipboardService.I.CopyBack(r.Sha256); App.Island?.Toast("", "Скопировано", r.Sha256[..16] + "…"); }).M(8, 0, 0, 0)).M(14, 6, 0, 10));
                }
                catch (Exception e) { fileRes.Children.Clear(); fileRes.Children.Add(Info(I18n.T("Не удалось прочитать файл: ") + e.Message, "#FF9F0A")); }
            }
            page.Children.Add(Group("Файл: можно ли открывать",
                Item("Проверка файла", "Настоящий тип по содержимому (не по расширению), двойное расширение «.pdf.exe», цифровая подпись и издатель, " +
                     "откуда файл скачан, отпечаток для VirusTotal. Файл никуда не отправляется. То же — правым кликом по файлу в Проводнике (включи в «Настройки → Windows»).", Safety.Safe,
                     UI.Pill("Выбрать файл…", () =>
                     {
                         var dlg = new Microsoft.Win32.OpenFileDialog();
                         if (dlg.ShowDialog(this) == true) RunFile(dlg.FileName);
                     })),
                fileRes));
            if (Osint.PendingFile != null) { var pf = Osint.PendingFile; Osint.PendingFile = null; Dispatcher.BeginInvoke(new Action(() => RunFile(pf))); }

            // письмо
            var hdrBox = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Template = Ago.PlainBox(),
                Tag = "Вставь сюда исходный текст письма (Gmail: ⋮ → «Показать оригинал»; Outlook: «Просмотреть исходный код»)",
            };
            var hdrRes = new StackPanel();
            var mailBox = UI.Box("name@example.com", 300);
            var mailRes = new StackPanel();
            page.Children.Add(Group("Письмо и почтовый адрес",
                Wide("Откуда на самом деле пришло письмо", "Разберу заголовки: настоящий отправитель, путь через серверы, IP, проверки SPF/DKIM/DMARC и подмену адреса для ответа.",
                     UI.Col(hdrBox, Act("Разобрать", () =>
                     {
                         hdrRes.Children.Clear();
                         var (items, sig) = Osint.EmailHeaders(hdrBox.Text);
                         if (items.Count > 0) hdrRes.Children.Add(Table(items));
                         foreach (var (b, t) in sig) hdrRes.Children.Add(Info((b ? "⚠ " : "✓ ") + t, b ? "#FF9F0A" : null).M(14, 1, 14, 1));
                         return Task.FromResult<string>(null);
                     }, null, true).HA(HorizontalAlignment.Left).M(0, 6, 0, 0))),
                hdrRes,
                Wide("Почтовый адрес", "Существует ли домен и принимает ли он почту, не одноразовый ли ящик, защищён ли домен от подделки писем и сколько ему лет.",
                     UI.Row(mailBox, Act("Проверить", async () =>
                     {
                         mailRes.Children.Clear();
                         mailRes.Children.Add(Loading());
                         try { var r = await Osint.EmailCheck(mailBox.Text); mailRes.Children.Clear(); mailRes.Children.Add(Table(r)); }
                         catch (Exception e) { mailRes.Children.Clear(); mailRes.Children.Add(Info(I18n.T("Не получилось: ") + Integrations.Reason(e), "#FF9F0A")); }
                         return null;
                     }, null, true).M(8, 0, 0, 0))),
                mailRes));

            // сеть: порты и MAC
            var portBox = UI.Box("IP или домен — пусто: мой роутер", 300);
            var portRes = new StackPanel();
            var macBox = UI.Box("3C:22:FB:12:34:56", 220);
            var macRes = Info("");
            page.Children.Add(Group("Сеть: порты и устройства",
                Wide("Открытые порты", "Проверю 25 популярных портов одного адреса: удалённый доступ, общие папки, базы данных, камеры. Полезно для своего роутера и сервера — " +
                     "открытый наружу RDP или SMB легко взломать. Проверяй только свои устройства.",
                     UI.Row(portBox, Act("Проверить", async () =>
                     {
                         if (!string.IsNullOrWhiteSpace(portBox.Text) && !Osint.LooksLikeHost(portBox.Text)) { portRes.Children.Clear(); portRes.Children.Add(Info("Это не похоже на IP или домен", "#FF9F0A")); return null; }
                         portRes.Children.Clear();
                         portRes.Children.Add(Loading("Проверяю порты…"));
                         try { var r = await Osint.Ports(portBox.Text); portRes.Children.Clear(); portRes.Children.Add(Table(r)); }
                         catch (Exception e) { portRes.Children.Clear(); portRes.Children.Add(Info(I18n.T("Не получилось: ") + Integrations.Reason(e), "#FF9F0A")); }
                         return null;
                     }, null, true).M(8, 0, 0, 0))),
                portRes,
                Wide("Производитель по MAC-адресу", "Кто сделал устройство из списка «Устройства в сети»: телефон, камера, роутер, умная розетка.",
                     UI.Row(macBox, Act("Узнать", async () =>
                     {
                         try { macRes.Text = await Osint.MacVendor(macBox.Text); macRes.Foreground = Brushes.White; }
                         catch (Exception e) { macRes.Text = I18n.T("Не получилось: ") + (e is InvalidOperationException ? I18n.T(e.Message) : Integrations.Reason(e)); macRes.Foreground = UI.Hex("#FF9F0A"); }
                         return null;
                     }, null, true).M(8, 0, 0, 0))),
                macRes));

            // текст
            var txtBox = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12.5, Template = Ago.PlainBox(), Tag = "Вставь текст, ссылку или логин…",
            };
            var txtRes = new StackPanel();
            page.Children.Add(Group("Текст: невидимые символы и подмена букв",
                Wide("Проверка текста", "Найду невидимые символы, разворот текста и слова, где латинские буквы подменяют кириллицу («аррlе», «рауpal») — так подделывают ссылки и логины и метят текст.",
                     UI.Col(txtBox, Act("Проверить", () =>
                     {
                         txtRes.Children.Clear();
                         var r = Osint.HiddenChars(txtBox.Text);
                         foreach (var f in r.Found) txtRes.Children.Add(Info(f, f.EndsWith("✓") ? "#30D158" : "#FF9F0A").M(14, 1, 14, 1));
                         if (r.Clean != txtBox.Text)
                             txtRes.Children.Add(UI.Pill("Скопировать очищенный текст", () => { ClipboardService.I.CopyBack(r.Clean); App.Island?.Toast("", "Очищенный текст скопирован", null); }, true).HA(HorizontalAlignment.Left).M(14, 4, 0, 8));
                         return Task.FromResult<string>(null);
                     }, null, true).HA(HorizontalAlignment.Left).M(0, 6, 0, 0))),
                txtRes));
            return page;
        }
    }
}
