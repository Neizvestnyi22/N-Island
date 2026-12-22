using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace NIsland.Services
{
    /// <summary>Сохранённая сеть: имя, пароль (null — без пароля или его не отдают) и вид защиты.</summary>
    public record WifiProfile(string Name, string Ssid, string Password, string Auth, bool Hidden)
    {
        public bool Enterprise => Auth.Contains("Enterprise", StringComparison.OrdinalIgnoreCase) || Auth is "WPA" or "WPA2" or "WPA3" or "WPA3ENT" or "WPA3ENT192";
        public bool Open => Auth.Equals("open", StringComparison.OrdinalIgnoreCase) || Auth.Equals("OWE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Запись журнала Windows: подключился, отключился (и почему) или не смог подключиться.</summary>
    public record WifiEvent(DateTime At, WifiEventKind Kind, string Ssid, string Reason);

    public enum WifiEventKind { Connected, Disconnected, Failed }

    /// <summary>Что роутер сообщает о себе в маяке: защита, WPS, ширина канала, сколько устройств подключено и насколько занят эфир (−1 — не сообщает).</summary>
    public record ApInfo(string Security, bool Wps, int Width, int Stations, int Busy);

    public static partial class WifiTools
    {
        [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr handle, ref Guid iface, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanGetProfile(IntPtr handle, ref Guid iface, string name, IntPtr reserved, out IntPtr xml, ref int flags, out int access);

        /// <summary>Windows 11 (24H2 и новее) не отдаёт данные Wi-Fi, пока программам закрыто местоположение. Это не «Wi-Fi выключен».</summary>
        public static bool Denied { get; private set; }

        static int Check(int code) { Denied = code == 5; return code; }

        // ------------------------------------------------------------------
        //  Маяк роутера
        // ------------------------------------------------------------------

        /// <summary>Разбор информационных элементов маяка (стандарт 802.11).</summary>
        internal static ApInfo Beacon(byte[] b, bool privacy)
        {
            string sec = null;
            bool wpa = false, wps = false;
            int width = 20, stations = -1, busy = -1;
            for (int i = 0; i + 2 <= b.Length;)
            {
                int id = b[i], len = b[i + 1];
                if (i + 2 + len > b.Length) break;
                var d = b.AsSpan(i + 2, len);
                switch (id)
                {
                    case 11 when len >= 5: stations = d[0] | d[1] << 8; busy = d[2] * 100 / 255; break;          // BSS Load
                    case 48: sec ??= Rsn(d); break;
                    case 61 when len >= 2: if ((d[1] & 3) is 1 or 3 && (d[1] & 4) != 0) width = Math.Max(width, 40); break;   // HT Operation
                    case 192 when len >= 3: width = Math.Max(width, d[0] switch { 0 => 20, 1 => d[2] == 0 ? 80 : 160, _ => 160 }); break;   // VHT Operation
                    case 255 when len >= 7 && d[0] == 36:                                                          // HE Operation: ширина 6 ГГц
                        int p = d[1] | d[2] << 8 | d[3] << 16, at = 7 + ((p & 1 << 14) != 0 ? 3 : 0) + ((p & 1 << 15) != 0 ? 1 : 0);
                        if ((p & 1 << 17) != 0 && len >= at + 2) width = Math.Max(width, 20 << (d[at + 1] & 3));
                        break;
                    case 255 when len >= 7 && d[0] == 106:                                                         // EHT Operation: до 320 МГц
                        if ((d[1] & 1) != 0) width = Math.Max(width, 20 << Math.Min(4, d[6] & 7));
                        break;
                    case 221 when len >= 4 && d[0] == 0x00 && d[1] == 0x50 && d[2] == 0xF2: if (d[3] == 1) wpa = true; else if (d[3] == 4) wps = true; break;
                }
                i += 2 + len;
            }
            return new ApInfo(sec ?? (wpa ? "WPA" : privacy ? "WEP" : "Открытая"), wps, width, stations, busy);
        }

        /// <summary>RSN: версия (2), групповой шифр (4), парные шифры (2 + 4N), способы входа (2 + 4N).</summary>
        static string Rsn(ReadOnlySpan<byte> d)
        {
            if (d.Length < 8) return "WPA2";
            int p = 8 + 4 * (d[6] | d[7] << 8);
            if (p + 2 > d.Length) return "WPA2";
            int n = d[p] | d[p + 1] << 8;
            bool sae = false, psk = false, ent = false, owe = false;
            for (int k = 0; k < n && p + 6 + 4 * k <= d.Length; k++)
                switch (d[p + 5 + 4 * k])
                {
                    case 8 or 9 or 24 or 25: sae = true; break;
                    case 2 or 4 or 6: psk = true; break;
                    case 1 or 3 or 5 or 11 or 12 or 13: ent = true; break;
                    case 18: owe = true; break;
                }
            return sae && psk ? "WPA2/WPA3" : sae ? "WPA3" : ent ? "WPA2-Enterprise" : owe ? "OWE" : "WPA2";
        }

        /// <summary>Занимает ли точка этот канал: сеть шириной 80 МГц на 36-м занимает и 40, и 44, и 48.</summary>
        internal static bool Occupies(WifiAp a, int channel)
        {
            if (a.Channel == channel) return true;
            if (a.Band == Band24 || a.Band == "" || a.Width <= 20) return false;
            int start = a.Band == Band6 ? 1 : a.Channel >= 149 ? 149 : a.Channel >= 100 ? 100 : 36;
            int step = a.Width / 20, block = (a.Channel - start) / 4 / step, other = channel - start;
            return other >= 0 && a.Channel >= start && (a.Channel - start) % 4 == 0 && other % 4 == 0 && other / 4 / step == block && (a.Band == Band6 || (channel >= 149 ? 149 : channel >= 100 ? 100 : 36) == start);
        }

        // ------------------------------------------------------------------
        //  Сохранённые сети — через Windows API: ответ netsh зависит от языка системы
        // ------------------------------------------------------------------

        public static Task<List<string>> Profiles() => Task.Run(() => With((h, g, d) =>
        {
            var res = new List<string>();
            if (WlanGetProfileList(h, ref g, IntPtr.Zero, out var list) != 0) return res;
            try
            {
                // WLAN_PROFILE_INFO: имя WCHAR[256] (512 байт) + флаги (4)
                for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++) if (Marshal.PtrToStringUni(list + 8 + i * 516) is { Length: > 0 } name) res.Add(name);
            }
            finally { WlanFreeMemory(list); }
            return res.Distinct().ToList();
        }, new List<string>()));

        /// <summary>Сохранённая сеть этого компьютера вместе с паролем. null — такой сети нет.</summary>
        public static Task<WifiProfile> Profile(string name) => Task.Run(() => With((h, g, d) =>
        {
            int flags = 4;   // WLAN_PROFILE_GET_PLAINTEXT_KEY
            if (WlanGetProfile(h, ref g, name, IntPtr.Zero, out var p, ref flags, out _) != 0) return null;
            try { return ParseProfile(Marshal.PtrToStringUni(p)); }
            finally { WlanFreeMemory(p); }
        }, (WifiProfile)null));

        internal static WifiProfile ParseProfile(string xml)
        {
            var x = XDocument.Parse(xml).Root;
            string V(string tag) => x.Descendants().FirstOrDefault(e => e.Name.LocalName == tag)?.Value ?? "";
            var ssid = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "SSID");
            string hex = ssid?.Elements().FirstOrDefault(e => e.Name.LocalName == "hex")?.Value, title = ssid?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value;
            if (string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(hex)) title = Encoding.UTF8.GetString(Convert.FromHexString(hex));
            var name = x.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value ?? title;
            var key = V("protected") == "true" ? "" : V("keyMaterial");   // «protected» — Windows не расшифровала пароль, показывать шифр бессмысленно
            return new WifiProfile(name, title ?? name, key == "" ? null : key, V("authentication"), V("nonBroadcast") == "true");
        }

        /// <summary>QR-код для гостей: камера телефона подключит к сети сама. Ошибка словами — если пароля нет или сеть с входом по учётной записи.</summary>
        public static async Task<(string Qr, string Ssid, string Error)> GuestQr(string profile)
        {
            var p = await Profile(profile);
            if (p == null) return (null, profile, "Windows не нашла эту сеть среди сохранённых");
            if (p.Enterprise) return (null, p.Ssid, "В эту сеть входят по учётной записи — QR-кодом её не раздать");
            if (p.Password == null && !p.Open) return (null, p.Ssid, "Windows не отдала пароль этой сети");
            return (NIsland.Services.Qr.Wifi(p.Ssid, p.Password, p.Auth.Equals("shared", StringComparison.OrdinalIgnoreCase) || p.Password?.Length is 5 or 10 && p.Open, p.Hidden), p.Ssid, null);
        }

        // ------------------------------------------------------------------
        //  Журнал обрывов: Windows сама записывает, когда и почему пропал Wi-Fi
        // ------------------------------------------------------------------

        public static Task<List<WifiEvent>> Journal(int days = 7) => Task.Run(() =>
        {
            var res = new List<WifiEvent>();
            var query = new EventLogQuery("Microsoft-Windows-WLAN-AutoConfig/Operational", PathType.LogName,
                $"*[System[(EventID=8001 or EventID=8002 or EventID=8003) and TimeCreated[timediff(@SystemTime) <= {days * 86400000L}]]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            while (res.Count < 400 && reader.ReadEvent() is { } e)
                using (e)
                {
                    var data = XDocument.Parse(e.ToXml()).Descendants().Where(x => x.Name.LocalName == "Data").ToLookup(x => (string)x.Attribute("Name") ?? "", x => x.Value);
                    string D(params string[] keys) => keys.Select(k => data[k].FirstOrDefault()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
                    res.Add(new WifiEvent(e.TimeCreated ?? DateTime.MinValue, e.Id == 8001 ? WifiEventKind.Connected : e.Id == 8003 ? WifiEventKind.Disconnected : WifiEventKind.Failed,
                        D("SSID", "ProfileName"), e.Id == 8001 ? "" : D("Reason", "FailureReason")));
                }
            return res;
        });

        // ------------------------------------------------------------------
        //  Главное подключение
        // ------------------------------------------------------------------

        /// <summary>Адаптер, через который идёт интернет: сначала Wi-Fi, потом кабель. VPN-туннели без настоящего шлюза не считаются.</summary>
        internal static NetworkInterface Nic()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && GatewayOf(n) != null)
                    .OrderBy(n => n.NetworkInterfaceType switch { NetworkInterfaceType.Wireless80211 => 0, NetworkInterfaceType.Ethernet => 1, _ => 2 }).FirstOrDefault();
            }
            catch (NetworkInformationException) { return null; }
        }

        static IPAddress GatewayOf(NetworkInterface n) =>
            n?.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
    }
}
