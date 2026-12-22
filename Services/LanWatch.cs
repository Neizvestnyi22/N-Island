using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Устройство, которое уже видели в этой сети: своё имя, производитель, когда появилось и когда было в последний раз.</summary>
    public class LanSeen
    {
        public string Name { get; set; }
        public string Vendor { get; set; }
        public DateTime First { get; set; }
        public DateTime Last { get; set; }
    }

    /// <summary>
    /// Память об устройствах домашней сети: кто чей, кто новый. Незнакомое устройство в знакомой сети — всплывашка и сообщение боту.
    /// В чужих сетях (кафе, работа) не следит: только там, где ты сам хотя бы раз нажал «Найти устройства».
    /// </summary>
    public static class LanWatch
    {
        public record Found(LanDevice Device, LanSeen Seen, bool New)
        {
            public string Title => Seen?.Name is { Length: > 0 } own ? own : Device.Name != "" ? Device.Name : Seen?.Vendor is { Length: > 0 } v ? v : Device.Ip;
        }

        static Dictionary<string, LanSeen> Known => Store.Data.LanDevices ?? new();
        static readonly System.Threading.SemaphoreSlim Gate = new(1, 1);

        /// <summary>Сеть узнаём по MAC роутера: имена «Home» и адреса 192.168.1.1 одинаковы у миллионов людей.</summary>
        static string Net(List<LanDevice> list) => list.FirstOrDefault(d => d.Kind == "Роутер")?.Mac is { Length: > 0 } m ? m : null;

        /// <summary>Отмечает найденные устройства. Новые — те, кого в этой сети раньше не было; самый первый поиск никого новым не считает.</summary>
        internal static List<Found> Mark(List<LanDevice> list, Dictionary<string, LanSeen> known, DateTime now)
        {
            var net = Net(list);
            if (net == null) return list.Select(d => new Found(d, null, false)).ToList();
            bool met = known.Keys.Any(k => k.StartsWith(net + "|"));
            var res = new List<Found>();
            foreach (var d in list)
            {
                if (d.Mac == "") { res.Add(new Found(d, null, false)); continue; }
                bool fresh = !known.TryGetValue(net + "|" + d.Mac, out var s);
                if (fresh) known[net + "|" + d.Mac] = s = new LanSeen { First = now };
                s.Last = now;
                res.Add(new Found(d, s, fresh && met));
            }
            // телефоны меняют случайный адрес — давно пропавших без своего имени не храним
            foreach (var k in known.Where(x => x.Value.Name == null && (now - x.Value.Last).TotalDays > 120).Select(x => x.Key).ToList()) known.Remove(k);
            return res;
        }

        public static async Task<List<Found>> Scan(Action<string> progress = null)
        {
            await Gate.WaitAsync();
            try
            {
                var list = await WifiTools.Devices(progress);
                var known = new Dictionary<string, LanSeen>(Known);   // копия: прежний словарь в эту секунду может записываться на диск
                var res = Mark(list, known, DateTime.Now);
                Store.Data.LanDevices = known;
                Store.SaveData();
                return res;
            }
            finally { Gate.Release(); }
        }

        public static void Rename(LanSeen seen, string name) { seen.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(); Store.SaveData(); }

        /// <summary>
        /// Производители по первым трём байтам MAC (Apple, Xiaomi, TP-Link…). В интернет уходят только эти три байта — по ним устройство не узнать.
        /// Сервис просит не чаще раза в секунду, поэтому спрашиваем по одному и запоминаем ответ.
        /// </summary>
        public static async Task Vendors(IEnumerable<Found> list, Action<Found> found)
        {
            foreach (var g in list.Where(f => f.Seen != null && f.Seen.Vendor == null && f.Device.Mac.Length == 17 && (Convert.ToByte(f.Device.Mac[..2], 16) & 2) == 0).GroupBy(f => f.Device.Mac[..8]).Take(30).ToList())
            {
                string v = Known.FirstOrDefault(k => k.Value.Vendor != null && k.Key.Split('|')[1].StartsWith(g.Key)).Value?.Vendor;
                if (v == null)
                {
                    try { v = await Osint.MacVendor(g.Key); if (v.StartsWith("Производитель не найден")) v = ""; }
                    catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return; }   // лимит или нет сети — спросим в другой раз
                    await Task.Delay(1200);
                }
                foreach (var f in g) { f.Seen.Vendor = v; if (v != "") found?.Invoke(f); }
            }
            Store.SaveData();
        }

        // ------------------------------------------------------------------
        //  Слежка за новыми
        // ------------------------------------------------------------------

        static DateTime _next = DateTime.MinValue;

        /// <summary>Раз в минуту из общего таймера: пора ли снова осмотреть сеть.</summary>
        public static async Task Tick()
        {
            int every = Store.Settings.LanAlertMinutes;
            if (every <= 0) { _next = DateTime.MinValue; return; }
            if (DateTime.Now < _next) return;
            _next = DateTime.Now.AddMinutes(every);
            try
            {
                string gw = WifiTools.Gateway()?.ToString();
                if (gw == null || Known.Count == 0) return;
                var mac = await WifiTools.MacOf(gw);
                if (mac == null || !Known.Keys.Any(k => k.StartsWith(mac + "|"))) return;   // чужая сеть
                foreach (var f in (await Scan()).Where(f => f.New).Take(5))
                {
                    await Vendors(new[] { f }, null);
                    var sub = string.Join(" · ", new[] { f.Title, f.Title == f.Device.Ip ? null : f.Device.Ip, I18n.T(f.Device.Kind) }.Where(x => !string.IsNullOrEmpty(x)));
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => App.Island?.Toast("\uE839", I18n.T("Новое устройство в сети"), sub)));
                    PcWatch.ToPhone?.Invoke("🏠 <b>" + I18n.T("Новое устройство в сети") + "</b>\n" + System.Net.WebUtility.HtmlEncode(sub) + $"\n<code>{f.Device.Mac}</code>");
                }
            }
            catch (Exception e) { Log.Info("lan watch: " + e.Message); }
        }
    }
}
