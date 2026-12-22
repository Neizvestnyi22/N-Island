using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Текущее подключение Wi-Fi.</summary>
    public record WifiLink(string Ssid, string Bssid, string Profile, int Signal, int Rssi, int Channel, string Band, string Standard,
                           double RxMbps, double TxMbps, string Security, string Adapter, int Width = 0);

    /// <summary>Точка доступа рядом (одна строка на каждый BSSID).</summary>
    public record WifiAp(string Ssid, string Bssid, int Rssi, int Signal, int Channel, string Band, string Standard, string Security, bool Current, bool Wps = false, int Width = 20, int Stations = -1, int Busy = -1);

    /// <summary>Загрузка канала: сколько сетей и насколько сильно они мешают.</summary>
    public record ChannelLoad(int Channel, string Band, int Networks, double Load, bool Current, bool Best);

    /// <summary>Пункт проверки сети: 0 — хорошо, 1 — стоит обратить внимание, 2 — проблема.</summary>
    public record HealthItem(int Level, string Title, string Advice);

    /// <summary>Устройство в локальной сети.</summary>
    public record LanDevice(string Ip, string Mac, string Name, string Kind, double Ms);

    /// <summary>Итог проверки качества связи: до роутера и до интернета.</summary>
    public record LinkQuality(double GwMs, double GwJitter, double GwLoss, double NetMs, double NetJitter, double NetLoss, double DnsMs, string Verdict, string Advice);

    /// <summary>
    /// Wi-Fi через официальный Native Wifi API Windows (wlanapi.dll): текущее подключение, сканирование сетей рядом,
    /// подбор свободного канала, проверка качества (роутер против интернета), устройства в сети, переподключение.
    /// Данные не зависят от языка Windows (в отличие от вывода netsh). Права администратора не нужны.
    /// </summary>
    public static partial class WifiTools
    {
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int ver, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr handle, ref Guid iface, IntPtr ssid, IntPtr ie, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool secure, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanDeleteProfile(IntPtr handle, ref Guid iface, string name, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        /// <summary>Открыть клиент WLAN, взять подключённый беспроводной адаптер (нет такого — первый) и выполнить действие.</summary>
        static T With<T>(Func<IntPtr, Guid, string, T> f, T fallback)
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0) return fallback;
            try
            {
                if (WlanEnumInterfaces(h, IntPtr.Zero, out var list) != 0) return fallback;
                try
                {
                    int n = Marshal.ReadInt32(list);
                    if (n == 0) return fallback;
                    // WLAN_INTERFACE_INFO: GUID (16) + описание WCHAR[256] (512) + состояние (4) = 532 байта, список начинается с 8-го байта
                    var pick = list + 8;
                    for (int i = 0; i < n; i++) if (Marshal.ReadInt32(list + 8 + i * 532 + 528) == 1) { pick = list + 8 + i * 532; break; }
                    var guid = Marshal.PtrToStructure<Guid>(pick);
                    var desc = Marshal.PtrToStringUni(pick + 16) ?? "";
                    return f(h, guid, desc);
                }
                finally { WlanFreeMemory(list); }
            }
            catch (Exception e) { Log.Info("wifi: " + e.Message); return fallback; }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        public static bool HasAdapter => With((h, g, d) => true, false);

        static string Ssid(IntPtr p)
        {
            int len = Math.Clamp(Marshal.ReadInt32(p), 0, 32);
            var bytes = new byte[len];
            Marshal.Copy(p + 4, bytes, 0, len);
            return Encoding.UTF8.GetString(bytes);
        }

        static string Mac(IntPtr p)
        {
            var b = new byte[6];
            Marshal.Copy(p, b, 0, 6);
            return string.Join(":", b.Select(x => x.ToString("x2")));
        }

        static string Phy(int t) => t switch
        {
            4 => "802.11a", 5 => "802.11b", 6 => "802.11g", 7 => "Wi-Fi 4 (n)", 8 => "Wi-Fi 5 (ac)", 10 => "Wi-Fi 6 (ax)", 11 => "Wi-Fi 7 (be)", _ => "Wi-Fi",
        };

        static string Auth(int a) => a switch
        {
            1 => "Открытая", 2 => "WEP", 3 => "WPA", 4 => "WPA-Personal", 6 => "WPA2-Enterprise", 7 => "WPA2-Personal",
            8 or 11 => "WPA3-Enterprise", 9 => "WPA3-Personal", 10 => "OWE", _ => "—",
        };

        static (int Channel, string Band) FromFreq(int khz)
        {
            int mhz = khz / 1000;
            if (mhz >= 2400 && mhz < 2500) return (mhz == 2484 ? 14 : (mhz - 2407) / 5, Band24);
            if (mhz >= 5000 && mhz < 5925) return ((mhz - 5000) / 5, Band5);
            if (mhz >= 5925 && mhz < 7200) return (mhz == 5935 ? 2 : (mhz - 5950) / 5, Band6);
            return (0, "");
        }

        const string Band24 = "2,4 ГГц", Band5 = "5 ГГц", Band6 = "6 ГГц";

        static string BandOf(int ch) => ch is >= 1 and <= 14 ? Band24 : ch >= 32 ? Band5 : "";

        /// <summary>Уровень сигнала в процентах по RSSI (как в Windows: −100 dBm = 0 %, −50 dBm = 100 %).</summary>
        public static int Percent(int rssi) => Math.Clamp(2 * (rssi + 100), 0, 100);

        // ------------------------------------------------------------------
        //  Текущее подключение
        // ------------------------------------------------------------------

        public static Task<WifiLink> Current() => Task.Run(() => With<WifiLink>((h, g, desc) =>
        {
            // wlan_intf_opcode_current_connection = 7 → WLAN_CONNECTION_ATTRIBUTES
            if (Check(WlanQueryInterface(h, ref g, 7, IntPtr.Zero, out _, out var p, IntPtr.Zero)) != 0) return null;
            try
            {
                int state = Marshal.ReadInt32(p);
                if (state != 1) return null;   // wlan_interface_state_connected
                var profile = Marshal.PtrToStringUni(p + 8) ?? "";
                var a = p + 520;                                  // WLAN_ASSOCIATION_ATTRIBUTES
                var ssid = Ssid(a);
                var bssid = Mac(a + 40);
                int phy = Marshal.ReadInt32(a + 48);
                int quality = Marshal.ReadInt32(a + 56);
                double rx = (uint)Marshal.ReadInt32(a + 60) / 1000.0, tx = (uint)Marshal.ReadInt32(a + 64) / 1000.0;
                int auth = Marshal.ReadInt32(p + 596);
                int channel = Query(h, g, 8);                    // wlan_intf_opcode_channel_number
                int rssi = Query(h, g, 0x10000102);              // wlan_intf_opcode_rssi
                if (rssi == int.MinValue || rssi >= 0) rssi = quality / 2 - 100;
                // номер канала не говорит о диапазоне (канал 5 есть и на 2,4, и на 6 ГГц) — частоту берём из списка точек
                var ap = Bss(h, g).FirstOrDefault(x => x.Bssid == bssid);
                return new WifiLink(ssid, bssid, profile, quality, rssi, ap?.Channel ?? (channel == int.MinValue ? 0 : channel), ap?.Band ?? BandOf(channel), Phy(phy), rx, tx, Auth(auth), desc, ap?.Width ?? 0);
            }
            finally { WlanFreeMemory(p); }
        }, null));

        static int Query(IntPtr h, Guid g, int opcode)
        {
            if (WlanQueryInterface(h, ref g, opcode, IntPtr.Zero, out _, out var p, IntPtr.Zero) != 0) return int.MinValue;
            try { return Marshal.ReadInt32(p); }
            finally { WlanFreeMemory(p); }
        }

        // ------------------------------------------------------------------
        //  Сети рядом
        // ------------------------------------------------------------------

        /// <summary>Просим адаптер пересканировать эфир (результат появляется через 2–4 с).</summary>
        public static Task<bool> Rescan() => Task.Run(() => With((h, g, d) => WlanScan(h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0, false));

        public static Task<List<WifiAp>> Nearby(bool scan = true) => Task.Run(async () =>
        {
            if (scan && await Rescan()) await Task.Delay(3500);
            var cur = await Current();
            return With((h, g, d) => Bss(h, g).Select(a => a with { Current = cur != null && cur.Bssid == a.Bssid })
                .OrderByDescending(a => a.Current).ThenByDescending(a => a.Rssi).ToList(), new List<WifiAp>());
        });

        /// <summary>Точки доступа, которые адаптер уже видел (без нового сканирования).</summary>
        static List<WifiAp> Bss(IntPtr h, Guid g)
        {
            var res = new List<WifiAp>();
            // dot11_BSS_type_any = 3
            if (Check(WlanGetNetworkBssList(h, ref g, IntPtr.Zero, 3, false, IntPtr.Zero, out var list)) != 0) return res;
            try
            {
                int n = Marshal.ReadInt32(list + 4);
                for (int i = 0; i < n; i++)
                {
                    var e = list + 8 + i * 360;                 // WLAN_BSS_ENTRY — 360 байт
                    var ssid = Ssid(e);
                    int rssi = Marshal.ReadInt32(e + 56), caps = (ushort)Marshal.ReadInt16(e + 88);
                    var ie = new byte[Math.Clamp(Marshal.ReadInt32(e + 356), 0, 8192)];
                    Marshal.Copy(e + Marshal.ReadInt32(e + 352), ie, 0, ie.Length);
                    var (ch, band) = FromFreq(Marshal.ReadInt32(e + 92));
                    var info = Beacon(ie, (caps & 0x10) != 0);
                    res.Add(new WifiAp(ssid.Trim('\0') == "" ? Hidden : ssid, Mac(e + 40), rssi, Percent(rssi), ch, band, Phy(Marshal.ReadInt32(e + 52)), info.Security, false, info.Wps, info.Width, info.Stations, info.Busy));
                }
            }
            finally { WlanFreeMemory(list); }
            return res;
        }

        internal const string Hidden = "(скрытая сеть)";

        /// <summary>Совет по каналу: насколько занят текущий и какой свободнее (2,4 ГГц — только 1/6/11, 5 ГГц — без DFS).</summary>
        public static (string Now, string Best) ChannelAdvice(List<WifiAp> aps, WifiLink link)
        {
            if (link == null || link.Channel == 0) return ("", "");
            var table = ChannelTable(aps, link).Where(c => c.Band == link.Band).ToList();
            var (mine, top) = (table.FirstOrDefault(c => c.Current), table.FirstOrDefault(c => c.Best));
            if (mine == null || top == null) return ("", "");
            int others = mine.Networks;
            string now = others == 0 ? $"На канале {link.Channel} кроме тебя никого — отлично" : $"На канале {link.Channel} ещё сетей: {others}";
            string adv = top.Load + 0.3 < mine.Load
                ? $"Свободнее канал {top.Channel} — его можно выбрать в настройках роутера"
                : "Канал выбран удачно, менять не нужно";
            return (now, adv);
        }

        /// <summary>Та же коробка: у одного роутера сети 2,4/5 ГГц, гостевая и скрытая отличаются только первым и последним байтом BSSID.</summary>
        public static bool SameRouter(string a, string b)
        {
            if (a == null || b == null || a.Length != 17 || b.Length != 17) return false;
            return string.Equals(a[3..14], b[3..14], StringComparison.OrdinalIgnoreCase);
        }

        static bool Neighbor(WifiAp a, WifiLink link) => link == null || (a.Bssid != link.Bssid && !SameRouter(a.Bssid, link.Bssid));

        static readonly int[] Ch24 = Enumerable.Range(1, 13).ToArray();
        static readonly int[] Ch5 = { 36, 40, 44, 48, 52, 56, 60, 64, 100, 104, 108, 112, 116, 120, 124, 128, 132, 136, 140, 144, 149, 153, 157, 161, 165 };
        static readonly int[] Ch6 = Enumerable.Range(0, 24).Select(i => 1 + 4 * i).ToArray();   // 1–93: эту часть 6 ГГц разрешают и в Европе, и в Америке
        static bool Dfs(int ch) => ch is >= 52 and <= 144;

        /// <summary>Каналы, которые стоит выбирать: 1/6/11, 5 ГГц без радарных, на 6 ГГц — основные (каждый четвёртый): телефоны ищут сети на них.</summary>
        static bool Pick(string band, int ch) => band == Band24 ? ch is 1 or 6 or 11 : band == Band5 ? !Dfs(ch) && ch != 165 : ch % 16 == 5;

        /// <summary>Загрузка каждого канала: на 2,4 ГГц соседние каналы перекрываются (±4), на 5 и 6 ГГц широкая сеть занимает сразу несколько каналов.
        /// «Лучший» — свободнее всех среди тех, что стоит выбирать. 6 ГГц показываем, только если его видно.</summary>
        public static List<ChannelLoad> ChannelTable(List<WifiAp> aps, WifiLink link)
        {
            var res = new List<ChannelLoad>();
            foreach (var (chs, band) in new[] { (Ch24, Band24), (Ch5, Band5), (Ch6, Band6) })
            {
                if (band == Band6 && link?.Band != Band6 && !aps.Any(a => a.Band == Band6)) continue;
                var others = aps.Where(a => a.Band == band && Neighbor(a, link)).ToList();
                double Load(int ch) => others.Sum(a => (band == Band24 ? Math.Max(0, 1 - Math.Abs(a.Channel - ch) / 5.0) : Occupies(a, ch) ? 1 : 0) * (a.Signal / 100.0 + 0.2));
                int best = chs.Where(c => Pick(band, c)).OrderBy(Load).ThenBy(c => c).First();
                foreach (var ch in chs)
                    res.Add(new ChannelLoad(ch, band, others.Count(a => Occupies(a, ch)), Math.Round(Load(ch), 2), link?.Band == band && link.Channel == ch, ch == best));
            }
            return res;
        }

        /// <summary>Свободные каналы одной строкой: «2,4 ГГц: 1, 11 · 5 ГГц: 40, 44, 149…».</summary>
        public static string FreeChannels(List<ChannelLoad> table)
        {
            var parts = table.Where(c => Pick(c.Band, c.Channel) && c.Load < 0.15).GroupBy(c => c.Band).Select(g => g.Key + ": " + string.Join(", ", g.Select(c => c.Channel).Take(8))).ToList();
            return parts.Count > 0 ? string.Join(" · ", parts) : I18n.T("все заняты");
        }

        /// <summary>Время ответа DNS-сервера (настоящий UDP-запрос), мс; -1 — не ответил.</summary>
        public static async Task<double> DnsSpeed(IPAddress server, string name = "www.wikipedia.org")
        {
            var q = new List<byte> { 0, 0, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var label in name.Split('.')) { q.Add((byte)label.Length); q.AddRange(Encoding.ASCII.GetBytes(label)); }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            var times = new List<double>();
            var id = new byte[2];
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    using var udp = new UdpClient(server.AddressFamily);
                    udp.Connect(server, 53);
                    Random.Shared.NextBytes(id);
                    (q[0], q[1]) = (id[0], id[1]);
                    var sw = Stopwatch.StartNew();
                    using var cts = new CancellationTokenSource(2000);
                    await udp.SendAsync(q.ToArray(), cts.Token);
                    while (true)
                    {
                        var r = await udp.ReceiveAsync(cts.Token);
                        if (r.Buffer.Length > 3 && r.Buffer[0] == id[0] && r.Buffer[1] == id[1]) break;   // опоздавший ответ на прошлый вопрос не считаем
                    }
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
                catch (Exception e) when (e is SocketException or OperationCanceledException) { }
            }
            return times.Count == 0 ? -1 : times.OrderBy(t => t).ElementAt(times.Count / 2);
        }

        /// <summary>DNS-серверы текущего подключения (IPv4, а если их нет — IPv6).</summary>
        public static List<IPAddress> CurrentDns()
        {
            var all = Nic()?.GetIPProperties().DnsAddresses.Where(a => !a.IsIPv6SiteLocal).ToList() ?? new();
            var v4 = all.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList();
            return v4.Count > 0 ? v4 : all;
        }

        /// <summary>Драйвер Wi-Fi адаптера: версия и дата (через WMI).</summary>
        public static (string Version, DateTime? Date) Driver(string adapter)
        {
            try
            {
                using var s = new System.Management.ManagementObjectSearcher("SELECT DeviceName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver WHERE DeviceClass='NET'");
                foreach (System.Management.ManagementObject o in s.Get())
                    using (o)
                    {
                        if (!string.Equals(o["DeviceName"] as string, adapter, StringComparison.OrdinalIgnoreCase)) continue;
                        DateTime? d = o["DriverDate"] is string ds && ds.Length >= 8 && DateTime.TryParseExact(ds[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
                        return (o["DriverVersion"] as string ?? "", d);
                    }
            }
            catch { }
            return ("", null);
        }

        /// <summary>Сеть помечена как лимитная (Windows экономит трафик: не качает обновления, приложения в фоне).</summary>
        public static bool? Metered()
        {
            try
            {
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (p == null) return null;
                return p.GetConnectionCost().NetworkCostType is Windows.Networking.Connectivity.NetworkCostType.Fixed or Windows.Networking.Connectivity.NetworkCostType.Variable;
            }
            catch { return null; }
        }

        /// <summary>Какой стандарт умеет адаптер — по его названию (AX201 → Wi-Fi 6, BE200 → Wi-Fi 7…).</summary>
        static int AdapterGen(string desc)
        {
            var d = (desc ?? "").ToUpperInvariant();
            if (d.Contains("WI-FI 7") || Regex.IsMatch(d, @"\bBE\d{3}|RTL8922|MT792[57]|WCN78|NCM8|FASTCONNECT 7")) return 7;
            if (d.Contains("WI-FI 6") || Regex.IsMatch(d, @"\bAX\d{3}|RTL885|MT792[12]|QCA6390|QCNFA765|WCN68|FASTCONNECT 6") || d.Contains("802.11AX")) return 6;
            if (d.Contains("WI-FI 5") || Regex.IsMatch(d, @"\bAC\s?\d{4}|\b\d{4}AC\b|8265|8260|7265|3165|3168") || d.Contains("802.11AC")) return 5;
            return 0;
        }

        static int LinkGen(string standard) => standard.Contains("7") ? 7 : standard.Contains("6") ? 6 : standard.Contains("5") ? 5 : standard.Contains("4") ? 4 : 0;

        /// <summary>
        /// Полная проверка сети: сигнал, диапазон, канал, защита и WPS, стандарт роутера против адаптера, задержки и потери,
        /// скорость DNS (свой против Cloudflare и Google), драйвер, лимитное подключение. По каждому пункту — вывод и совет.
        /// </summary>
        public static async Task<(List<HealthItem> Items, List<ChannelLoad> Channels, LinkQuality Quality)> Health(Action<string> progress = null)
        {
            var items = new List<HealthItem>();
            void Add(int lvl, string title, string advice) => items.Add(new HealthItem(lvl, title, advice));
            progress?.Invoke("Сканирую эфир…");
            var link = await Current();
            var aps = await Nearby();
            var table = ChannelTable(aps, link);
            if (link == null)
            {
                bool wired = Nic() is { NetworkInterfaceType: not NetworkInterfaceType.Wireless80211 }, online = Gateway() != null;
                if (Denied)
                {
                    Add(1, "Windows скрывает данные Wi-Fi", "Начиная с Windows 11 24H2 сигнал, канал и сети рядом видны, только если включено местоположение: Параметры → Конфиденциальность → Расположение → включи «Службы определения местоположения» и доступ для классических приложений. Само местоположение N-Island не спрашивает.");
                    if (online) await NetChecks(items, progress);
                    return (items, table, null);
                }
                Add(wired ? 0 : 2, wired ? "Подключение по кабелю (или Wi-Fi выключен)" : "Wi-Fi не подключён",
                    wired ? "Проверяю интернет, DNS и задержки." : HasAdapter ? "Подключись к сети, чтобы проверить её." : "На этом компьютере нет Wi-Fi адаптера или он выключен в Диспетчере устройств.");
                if (wired) await NetChecks(items, progress);
                return (items, table, null);
            }

            // сигнал
            if (link.Rssi >= -60) Add(0, $"Сигнал отличный ({link.Rssi} dBm)", "Расстояние до роутера в самый раз.");
            else if (link.Rssi >= -70) Add(1, $"Сигнал средний ({link.Rssi} dBm)", "Видео пойдёт, но скорость не максимальная. Ближе к роутеру или без стен по пути будет лучше.");
            else Add(2, $"Сигнал слабый ({link.Rssi} dBm)", "Подойди ближе, подними роутер повыше и подальше от микроволновки и металла. Помогут репитер или mesh-система.");

            // диапазон: есть ли 5 ГГц у того же роутера
            if (link.Band.StartsWith("2"))
            {
                string Root(string s) => Regex.Replace(s.ToLowerInvariant(), @"[\s_\-]*[56]\s?(g|ghz|ггц)$|[_\-]5$", "");
                var five = aps.FirstOrDefault(a => a.Band is Band5 or Band6 && (a.Ssid == link.Ssid || Root(a.Ssid) == Root(link.Ssid)));
                Add(1, "Подключение на 2,4 ГГц", five != null
                    ? $"У твоего роутера есть быстрая сеть {five.Band} — «{five.Ssid}» (сигнал {five.Signal}%). Подключись к ней: скорость будет в 2–5 раз выше, помех меньше."
                    : "2,4 ГГц дальнобойнее, но медленнее и шумнее. Если роутер умеет 5 ГГц — включи её в его настройках.");
            }
            else Add(0, $"Диапазон {link.Band}", "Быстрый диапазон с малым количеством помех.");

            // канал
            var mine = table.FirstOrDefault(c => c.Current);
            var best = table.FirstOrDefault(c => c.Best && c.Band == link.Band);
            int same = mine?.Networks ?? aps.Count(a => a.Band == link.Band && Neighbor(a, link) && a.Channel == link.Channel);
            if (mine != null && best != null && best.Channel != link.Channel && best.Load + 0.4 < mine.Load)
                Add(1, $"Канал {link.Channel} загружен (сетей рядом: {same})", $"Свободнее канал {best.Channel}. Поменяй его в настройках роутера (раздел Wi-Fi / Беспроводная сеть → Канал).");
            else Add(0, $"Канал {link.Channel}", same == 0 ? "На твоём канале больше никого — помех нет." : $"Соседей на канале: {same}, но это лучший вариант из доступных.");
            if (aps.FirstOrDefault(a => a.Current) is { Busy: >= 0 } load)
                Add(load.Busy > 70 ? 1 : 0, $"Эфир занят на {load.Busy}%", load.Busy > 70 ? "Так говорит сам роутер: почти всё время в эфире кто-то передаёт. Смени канал или перейди на 5 ГГц." : $"По данным роутера. Устройств на этой точке: {load.Stations}.");
            // вторая сеть того же роутера на 2,4 ГГц на «перекрывающемся» канале (2–5, 7–10, 12–13)
            var own24 = aps.FirstOrDefault(a => a.Band == Band24 && a.Channel > 0 && (a.Bssid == link.Bssid || SameRouter(a.Bssid, link.Bssid)));
            if (own24 != null && own24.Channel is not (1 or 6 or 11))
            {
                var free24 = table.Where(c => c.Band == Band24 && c.Channel is 1 or 6 or 11).OrderBy(c => c.Load).First();
                Add(1, $"Сеть 2,4 ГГц роутера («{own24.Ssid}») на канале {own24.Channel}",
                    $"На 2,4 ГГц ставь только 1, 6 или 11 — остальные каналы перекрывают соседей и ловят их помехи. Свободнее всего сейчас канал {free24.Channel}.");
            }
            if (link.Band.StartsWith("5") && Dfs(link.Channel))
                Add(1, $"Канал {link.Channel} — радарный (DFS)", "На таких каналах роутер обязан уходить при сигнале радаров — бывают короткие обрывы. Каналы 36–48 и 149–161 стабильнее.");

            // защита
            var curAp = aps.FirstOrDefault(a => a.Current);
            if (link.Security is "Открытая" or "WEP")
                Add(2, $"Защита: {link.Security}", "Сеть не защищена — соседи могут подключиться и видеть незашифрованный трафик. Включи в роутере WPA2 или WPA3 с длинным паролем.");
            else if (link.Security.StartsWith("WPA3")) Add(0, "Защита WPA3", "Самая современная защита Wi-Fi.");
            else Add(0, $"Защита {link.Security}", "Надёжно при длинном пароле (от 12 символов). Если роутер и все устройства умеют WPA3 — можно включить её.");
            if (curAp?.Wps == true)
                Add(1, "Включён WPS", "Подключение по кнопке/PIN-коду WPS — известная дыра: PIN подбирается за часы. Выключи WPS в настройках роутера.");

            // стандарт
            int ag = AdapterGen(link.Adapter), lg = LinkGen(link.Standard);
            if (ag > 0 && lg > 0 && ag > lg)
                Add(1, $"Роутер работает в {link.Standard}, а адаптер умеет Wi-Fi {ag}", ag >= 6 && lg <= 5
                    ? "Роутер с Wi-Fi 6 дал бы больше скорости и стабильности при многих устройствах. Если роутер уже Wi-Fi 6 — включи режим 802.11ax в его настройках."
                    : "Проверь в настройках роутера, включён ли самый новый режим.");
            else Add(0, $"Стандарт {link.Standard}", ag > 0 ? $"Адаптер и роутер используют лучший общий стандарт." : "");

            // скорость соединения
            double expected = link.Band.StartsWith("2") ? 72 : 200;
            if (link.Rssi >= -65 && Math.Max(link.RxMbps, link.TxMbps) < expected)
                Add(1, $"Низкая скорость соединения ({Math.Max(link.RxMbps, link.TxMbps):0} Мбит/с) при хорошем сигнале", link.Width is > 0 and <= 40 && !link.Band.StartsWith("2")
                    ? $"Роутер вещает узким каналом — {link.Width} МГц. Включи в его настройках 80 МГц для 5 ГГц: скорость вырастет в 2–4 раза." : "Похоже на помехи: смени канал или сядь ближе к роутеру.");
            else Add(0, $"Скорость соединения {Math.Max(link.RxMbps, link.TxMbps):0} Мбит/с", "Это скорость между ноутбуком и роутером — реальный интернет зависит от тарифа.");

            // качество: роутер и интернет
            progress?.Invoke("Проверяю задержки и потери…");
            var q = await TestQuality(progress);
            int ql = q.Verdict.StartsWith("Отлично") || q.Verdict.StartsWith("Хорошо") ? 0 : q.Verdict.Contains("DNS") ? 1 : 2;
            Add(ql, $"Связь: {q.Verdict.ToLowerInvariant()} (" + (q.GwLoss >= 0 ? $"роутер {q.GwMs:0} мс, " : "") + $"интернет {q.NetMs:0} мс, потери {Math.Max(q.GwLoss, q.NetLoss):0}%)", q.Advice);

            // DNS
            progress?.Invoke("Сравниваю DNS-серверы…");
            var dns = CurrentDns();
            if (dns.Count > 0)
            {
                var mineMs = await DnsSpeed(dns[0]);
                var cf = await DnsSpeed(IPAddress.Parse("1.1.1.1"));
                var gg = await DnsSpeed(IPAddress.Parse("8.8.8.8"));
                double bestPublic = new[] { cf, gg }.Where(x => x > 0).DefaultIfEmpty(-1).Min();
                string fastest = cf > 0 && (gg < 0 || cf <= gg) ? "Cloudflare (1.1.1.1)" : "Google (8.8.8.8)";
                if (mineMs < 0) Add(2, $"DNS {dns[0]} не отвечает", "Сайты могут не открываться. Поставь DNS Cloudflare или Google в разделе «Интернет и Wi-Fi».");
                else if (bestPublic > 0 && mineMs > bestPublic * 2 && mineMs - bestPublic > 25)
                    Add(1, $"DNS медленный: {mineMs:0} мс (у {fastest} — {bestPublic:0} мс)", "Смени DNS в разделе «Интернет и Wi-Fi» — сайты начнут открываться быстрее.");
                else Add(0, $"DNS {dns[0]} отвечает за {mineMs:0} мс", bestPublic > 0 ? $"Публичные: Cloudflare {cf:0} мс, Google {gg:0} мс — менять не нужно." : "");
            }

            await NetChecks(items, progress);

            // драйвер
            var (ver, date) = Driver(link.Adapter);
            if (date is DateTime d && (DateTime.Now - d).TotalDays > 730)
                Add(1, $"Драйвер Wi-Fi от {d:dd.MM.yyyy}", "Драйверу больше двух лет. Новый с сайта производителя ноутбука или адаптера часто чинит обрывы и ускоряет связь.");
            else if (date != null) Add(0, $"Драйвер Wi-Fi {ver}", $"от {date:dd.MM.yyyy} — свежий.");

            // лимитное подключение
            if (Metered() == true)
                Add(1, "Сеть помечена как лимитная", "Windows экономит трафик: не скачивает обновления и ограничивает фоновые приложения. Для домашнего безлимита выключи: Параметры → Wi-Fi → свойства сети → «Лимитное подключение».");

            return (items, table, q);
        }

        // ------------------------------------------------------------------
        //  Интернет глубже: страница входа, подмена DNS, IPv6, лаги под нагрузкой, MTU, часы
        // ------------------------------------------------------------------

        static readonly System.Net.Http.HttpClient Probe = new(new System.Net.Http.SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(6) }) { Timeout = TimeSpan.FromSeconds(30) };

        static async Task NetChecks(List<HealthItem> items, Action<string> progress)
        {
            void Add(int lvl, string title, string advice) => items.Add(new HealthItem(lvl, title, advice));

            bool online = false;

            // 1. настоящий ли это интернет (кафе, отели, метро подсовывают страницу входа)
            progress?.Invoke("Проверяю, нет ли страницы входа…");
            try
            {
                using var r = await Probe.GetAsync("http://www.msftconnecttest.com/connecttest.txt");
                var body = await r.Content.ReadAsStringAsync();
                if ((int)r.StatusCode is >= 300 and < 400 || body.Trim() != "Microsoft Connect Test")
                    if ((int)r.StatusCode >= 400) online = true;   // сервер проверки сломался сам — о сети это ничего не говорит
                    else Add(2, "Сеть просит войти (страница входа)", "Это сеть кафе, отеля или провайдера с авторизацией: открой любой сайт в браузере и войди. До этого интернет не работает или работает частично.");
                else { online = true; Add(0, "Интернет настоящий", "Сеть не подменяет страницы и не требует входа."); }
            }
            catch { Add(2, "Нет доступа в интернет", "До роутера связь есть, а дальше — нет. Перезагрузи роутер; если не поможет — проблема у провайдера."); }

            // 2. подмена ответов DNS: несуществующий сайт должен давать «не найдено», а не рекламу провайдера
            try
            {
                var fake = "nisland-check-" + Guid.NewGuid().ToString("N")[..10] + ".com";
                var addrs = await Dns.GetHostAddressesAsync(fake);
                if (addrs.Length > 0)
                    Add(1, "DNS подменяет ответы", $"Несуществующий адрес открылся как {addrs[0]} — провайдер или роутер перенаправляет ошибки на свою страницу (часто с рекламой). Поставь DNS Cloudflare или Google в разделе «Интернет и Wi-Fi».");
                else Add(0, "DNS честный", "Несуществующие сайты не перенаправляются на рекламу.");
            }
            catch (SocketException e) when (online && e.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData) { Add(0, "DNS честный", "Несуществующие сайты не перенаправляются на рекламу."); }
            catch { }

            // 3. IPv6
            try
            {
                using var tcp = new TcpClient(AddressFamily.InterNetworkV6);
                using var limit = new CancellationTokenSource(3000);
                await tcp.ConnectAsync(IPAddress.Parse("2606:4700:4700::1111"), 443, limit.Token);
                bool v6 = tcp.Connected;
                Add(0, v6 ? "IPv6 работает" : "IPv6 нет", v6 ? "Новый протокол интернета доступен — некоторые сайты и игры работают через него быстрее." : "Провайдер или роутер не даёт IPv6. Ничего страшного — почти всё работает по IPv4.");
            }
            catch { Add(0, "IPv6 нет", "Провайдер или роутер не даёт IPv6. Ничего страшного — почти всё работает по IPv4."); }

            // 4. MTU: самый большой пакет без дробления
            try
            {
                using var ping = new Ping();
                int lo = 1200, hi = 1472, best = 0;
                var opts = new PingOptions(64, true);
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    var r = await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 1500, new byte[mid], opts);
                    for (int again = 0; again < 2 && r.Status == IPStatus.TimedOut; again++) r = await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 1500, new byte[mid], opts);   // пропал один пакет — ещё не «не пролез»
                    if (r.Status == IPStatus.Success) { best = mid; lo = mid + 1; } else hi = mid - 1;
                }
                if (best > 0)
                {
                    int mtu = best + 28;
                    if (mtu >= 1500) Add(0, "MTU 1500", "Пакеты идут без дробления — оптимально.");
                    else if (mtu >= 1400) Add(0, $"MTU {mtu}", "Немного меньше 1500 — обычно из-за PPPoE у провайдера или VPN. Это нормально.");
                    else Add(1, $"MTU {mtu} — маленький", "Часть сайтов может открываться долго или «висеть». Проверь настройки MTU в роутере (для PPPoE обычно 1492).");
                }
            }
            catch { }

            // 5. часы: сильно сбитое время ломает HTTPS («сертификат недействителен»)
            try
            {
                using var r = await Probe.SendAsync(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head, "https://www.cloudflare.com/"));
                if (r.Headers.Date is DateTimeOffset srv)
                {
                    var diff = (DateTimeOffset.UtcNow - srv).TotalSeconds;
                    if (Math.Abs(diff) > 120) Add(1, $"Часы ПК сбиты на {Math.Abs(diff) / 60:0} мин", "Из-за этого сайты пишут «соединение не защищено». Параметры → Время и язык → «Синхронизировать сейчас».");
                    else Add(0, "Часы ПК точные", $"Расхождение с интернетом {Math.Abs(diff):0} с.");
                }
            }
            catch { }

            // 6. лаги под нагрузкой (bufferbloat) и скорость загрузки
            progress?.Invoke("Качаю тестовый файл и меряю задержку под нагрузкой…");
            try
            {
                var idle = await PingSeries(IPAddress.Parse("1.1.1.1"), 6);
                var dl = Task.Run(async () =>
                {
                    var sw = Stopwatch.StartNew();
                    long total = 0;
                    using var resp = await Probe.GetAsync("https://speed.cloudflare.com/__down?bytes=40000000", System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                    using var s = await resp.Content.ReadAsStreamAsync();
                    var buf = new byte[81920];
                    int n;
                    while ((n = await s.ReadAsync(buf)) > 0 && sw.Elapsed.TotalSeconds < 12) total += n;
                    return total * 8 / Math.Max(0.1, sw.Elapsed.TotalSeconds) / 1e6;
                });
                await Task.Delay(800);
                var load = await PingSeries(IPAddress.Parse("1.1.1.1"), 10);
                double mbps = await dl;
                if (idle.Loss == 100 || load.Loss == 100) { Add(0, $"Скорость загрузки ≈ {mbps:0} Мбит/с", "Быстрый тест через Cloudflare. Точнее — «Тест скорости» в этом разделе."); return; }
                double extra = load.Avg - idle.Avg;
                string grade = extra < 20 ? "A" : extra < 60 ? "B" : extra < 150 ? "C" : "D";
                Add(0, $"Скорость загрузки ≈ {mbps:0} Мбит/с", "Быстрый тест через Cloudflare. Точнее — «Тест скорости» в этом разделе.");
                if (grade is "A" or "B") Add(0, $"Лаги под нагрузкой: {grade} (+{Math.Max(0, extra):0} мс)", "Когда кто-то качает файлы, задержка почти не растёт — игры и звонки не лагают.");
                else Add(grade == "C" ? 1 : 2, $"Лаги под нагрузкой: {grade} (+{extra:0} мс)",
                    "Пока что-то скачивается, задержка сильно растёт — в играх и звонках будут лаги (bufferbloat). Включи в роутере SQM / Smart QoS или ограничь скорость загрузки на 10% ниже тарифа.");
            }
            catch (Exception e) { Log.Info("bufferbloat: " + e.Message); }
        }

        // ------------------------------------------------------------------
        //  Качество связи: роутер против интернета
        // ------------------------------------------------------------------

        public static IPAddress Gateway() => GatewayOf(Nic());

        static async Task<(double Avg, double Jitter, double Loss)> PingSeries(IPAddress ip, int count, Action<int> progress = null)
        {
            var times = new List<double>();
            int lost = 0;
            using var ping = new Ping();
            for (int i = 0; i < count; i++)
            {
                try
                {
                    var r = await ping.SendPingAsync(ip, 1000);
                    if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++;
                }
                catch { lost++; }
                progress?.Invoke(i + 1);
                await Task.Delay(150);
            }
            double avg = times.Count > 0 ? times.Average() : 0;
            double jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            return (avg, jitter, 100.0 * lost / count);
        }

        /// <summary>20 пингов до роутера и до интернета параллельно + время DNS — и понятный вывод, где проблема.</summary>
        public static async Task<LinkQuality> TestQuality(Action<string> progress = null)
        {
            var gw = Gateway();
            int done = 0;
            void Tick(int _) { Interlocked.Increment(ref done); progress?.Invoke($"Проверяю… {Math.Min(100, done * 100 / (gw != null ? 40 : 20))}%"); }
            var gwTask = gw != null ? PingSeries(gw, 20, Tick) : Task.FromResult((0.0, 0.0, 100.0));
            var netTask = PingSeries(IPAddress.Parse("1.1.1.1"), 20, Tick);
            double dns = -1;
            try
            {
                var sw = Stopwatch.StartNew();
                await Dns.GetHostAddressesAsync("www.microsoft.com");
                dns = sw.Elapsed.TotalMilliseconds;
            }
            catch { }
            var (ga, gj, gl) = await gwTask;
            var (na, nj, nl) = await netTask;
            if (nl == 100)
            {
                // некоторые сети не пропускают ping, хотя интернет есть, — меряем обычным соединением
                var tcp = new List<double>();
                for (int i = 0; i < 4; i++) tcp.Add(await WifiTools2.TcpMs("1.1.1.1", 443, 1));
                var ok = tcp.Where(x => x >= 0).ToList();
                if (ok.Count > 0) (na, nj, nl) = (ok.Average(), ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Average(), 100.0 * (4 - ok.Count) / 4);
            }
            bool silent = gw != null && gl == 100 && nl < 100;   // роутер молчит на ping, но интернет через него идёт — так он настроен
            if (silent) (ga, gj, gl) = (-1, 0, -1);
            bool wifi = Nic()?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;

            string verdict, advice;
            if (gw == null) { verdict = "Нет подключения к роутеру"; advice = "Проверь, подключён ли Wi-Fi."; }
            else if (gl == 100) { verdict = "Связи нет"; advice = "Не отвечают ни роутер, ни интернет. Переподключись к сети или перезагрузи роутер."; }
            else if (gl >= 10 || ga > 40 || gj > 25)
            {
                verdict = wifi ? "Слабое место — Wi-Fi" : "Слабое место — сеть до роутера";
                advice = !wifi ? "Связь с роутером нестабильна: проверь кабель и порт роутера, попробуй другой кабель. Провайдер тут ни при чём." : "Связь с роутером нестабильна: подойди ближе, убери преграды, попробуй 5 ГГц или другой канал. Провайдер тут ни при чём.";
            }
            else if (nl >= 5 || na > 120 || nj > 40)
            {
                verdict = "Слабое место — интернет (провайдер)";
                advice = nl == 100 ? "Роутер отвечает, а интернета за ним нет. Перезагрузи роутер; если не поможет — это к провайдеру." : silent ? "Роутер не отвечает на проверку (так настроен), а в интернете задержки или потери. Перезагрузи роутер; если не поможет — это к провайдеру." : "До роутера всё отлично, а дальше — задержки или потери. Перезагрузи роутер; если не поможет — это к провайдеру.";
            }
            else if (dns > 250) { verdict = "Связь хорошая, но DNS медленный"; advice = "Сайты открываются с задержкой — смени DNS на Cloudflare или Google в разделе «Интернет и Wi-Fi»."; }
            else if (ga < 8 && na < 60) { verdict = "Отлично"; advice = "И Wi-Fi, и интернет работают быстро и стабильно."; }
            else { verdict = "Хорошо"; advice = "Связь в норме: подходит для видео и звонков."; }
            return new LinkQuality(ga, gj, gl, na, nj, nl, dns, verdict, advice);
        }

        // ------------------------------------------------------------------
        //  Устройства в сети
        // ------------------------------------------------------------------

        /// <summary>Кто подключён к той же сети: опрос адресов подсети и таблица ARP. Только чтение, ничего не меняет.</summary>
        public static async Task<List<LanDevice>> Devices(Action<string> progress = null)
        {
            var (own, mask) = OwnIp();
            if (own == null) return new();
            var b = own.GetAddressBytes();
            var m = mask.GetAddressBytes();
            // не больше /24: в больших сетях сканируем 254 адреса вокруг своего
            var baseAddr = new byte[] { (byte)(b[0] & m[0]), (byte)(b[1] & m[1]), (byte)(b[2] & m[2]), 0 };
            if (m[2] != 255) baseAddr = new byte[] { b[0], b[1], b[2], 0 };
            var gw = Gateway();
            var times = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();
            using var gate = new SemaphoreSlim(48);
            int done = 0;
            var tasks = Enumerable.Range(1, 254).Select(async i =>
            {
                var ip = new IPAddress(new byte[] { baseAddr[0], baseAddr[1], baseAddr[2], (byte)i });
                await gate.WaitAsync();
                try
                {
                    using var p = new Ping();
                    var r = await p.SendPingAsync(ip, 700);
                    if (r.Status == IPStatus.Success) times[ip.ToString()] = r.RoundtripTime;
                }
                catch { }
                finally { gate.Release(); progress?.Invoke($"Ищу устройства… {Interlocked.Increment(ref done) * 100 / 254}%"); }
            });
            await Task.WhenAll(tasks);

            // ARP: телефоны часто не отвечают на ping, но MAC уже в таблице
            var arp = await Task.Run(() => Maint.RunCmd("arp", "-a"));
            var macs = new Dictionary<string, string>();
            foreach (Match x in Regex.Matches(arp, @"(\d+\.\d+\.\d+\.\d+)\s+([0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})"))
            {
                var ip = x.Groups[1].Value;
                if (!ip.StartsWith($"{baseAddr[0]}.{baseAddr[1]}.{baseAddr[2]}.") || ip.EndsWith(".255")) continue;
                var mac = x.Groups[2].Value.Replace('-', ':').ToLowerInvariant();
                if (mac.StartsWith("ff:ff") || mac.StartsWith("01:00:5e")) continue;
                macs[ip] = mac;
            }
            var ips = times.Keys.Union(macs.Keys).Distinct().ToList();
            var list = new List<LanDevice>();
            var names = await Task.WhenAll(ips.Select(async ip =>
            {
                try
                {
                    var host = await Osint.HostName(ip, 1500);
                    if (host != "" && host != ip) return (ip, host.Split('.')[0]);
                }
                catch { }
                return (ip, "");
            }));
            foreach (var (ip, name) in names)
            {
                macs.TryGetValue(ip, out var mac);
                string kind = ip == own.ToString() ? "Этот компьютер"
                    : gw != null && ip == gw.ToString() ? "Роутер"
                    : mac != null && (Convert.ToByte(mac[..2], 16) & 0x02) != 0 ? "Телефон или ноутбук (случайный MAC)"
                    : "Устройство";
                if (ip == own.ToString()) mac ??= OwnMac();
                list.Add(new LanDevice(ip, mac ?? "", name, kind, times.TryGetValue(ip, out var ms) ? ms : -1));
            }
            return list.OrderBy(d => d.Kind == "Роутер" ? 0 : d.Kind == "Этот компьютер" ? 1 : 2).ThenBy(d => Version.TryParse(d.Ip, out var v) ? v : new Version()).ToList();
        }

        /// <summary>MAC соседа по сети из таблицы Windows. Роутер там есть всегда, пока есть связь.</summary>
        public static Task<string> MacOf(string ip) => Task.Run(() =>
        {
            var m = Regex.Match(Maint.RunCmd("arp", "-a " + ip) ?? "", Regex.Escape(ip) + @"\s+([0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})");
            return m.Success ? m.Groups[1].Value.Replace('-', ':').ToLowerInvariant() : null;
        });

        static (IPAddress Ip, IPAddress Mask) OwnIp()
        {
            var a = Nic()?.GetIPProperties().UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            return (a?.Address, a?.IPv4Mask);
        }

        static string OwnMac() => Nic() is { } n ? string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(x => x.ToString("x2"))) : null;

        // ------------------------------------------------------------------
        //  Действия
        // ------------------------------------------------------------------

        /// <summary>Переподключиться к текущей сети — помогает, когда Wi-Fi «подвис».</summary>
        public static async Task<string> Reconnect()
        {
            var cur = await Current();
            if (cur == null) return "Wi-Fi не подключён";
            await Task.Run(() => Maint.RunCmd("netsh", "wlan disconnect"));
            await Task.Delay(1500);
            await Task.Run(() => Maint.RunCmd("netsh", $"wlan connect name=\"{cur.Profile.Replace("\"", "")}\""));
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(500);
                if (await Current() is { } now) return "Переподключено к «" + now.Ssid + "» ✓";
            }
            return "Не удалось переподключиться — выбери сеть вручную в трее Windows";
        }

        /// <summary>Забыть сохранённую сеть (Windows перестанет к ней подключаться и удалит пароль).</summary>
        public static Task<string> Forget(string profile) => Task.Run(() => With((h, g, d) =>
        {
            int r = WlanDeleteProfile(h, ref g, profile, IntPtr.Zero);
            return r == 0 ? "Сеть «" + profile + "» забыта" : r == 5 ? "Эту сеть может удалить только администратор" : "Не удалось (код " + r + ")";
        }, "Wi-Fi адаптер не найден"));

        /// <summary>Страница настроек роутера (адрес шлюза).</summary>
        public static void OpenRouter()
        {
            var gw = Gateway();
            if (gw != null) SystemService.Run("http://" + gw);
        }

        public static string Bars(int signal) => signal >= 75 ? "▂▄▆█" : signal >= 50 ? "▂▄▆" : signal >= 25 ? "▂▄" : "▂";

        public static string SignalWord(int rssi) => rssi >= -55 ? "отличный" : rssi >= -67 ? "хороший" : rssi >= -75 ? "средний" : "слабый";
    }
}
