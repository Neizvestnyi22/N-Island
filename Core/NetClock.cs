using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace NIsland.Core
{
    /// <summary>
    /// Точное время по SNTP (те же серверы, что у самой Windows). Нужно виджетам Telegram: строка песни должна загореться
    /// на телефоне вовремя, а часы ПК нередко врут на полсекунды и больше.
    /// </summary>
    public static class NetClock
    {
        static readonly string[] Servers = { "time.windows.com", "time.cloudflare.com" };

        /// <summary>На сколько миллисекунд часы ПК отстают от точного времени. null — ни один сервер не ответил.</summary>
        public static async Task<long?> Offset()
        {
            foreach (var host in Servers)
            {
                (double Fix, double Trip)? best = null;
                for (int i = 0; i < 3; i++)
                {
                    var r = await Ask(host);
                    // чем короче дорога туда-обратно, тем точнее ответ
                    if (r is { } x && (best == null || x.Trip < best.Value.Trip)) best = x;
                    if (r == null && i == 0) break;
                }
                if (best is { } b) return (long)Math.Round(b.Fix);
            }
            return null;
        }

        static async Task<(double Fix, double Trip)?> Ask(string host)
        {
            try
            {
                using var udp = new UdpClient();
                udp.Connect(host, 123);
                using var stop = new CancellationTokenSource(1500);
                var q = new byte[48];
                q[0] = 0x23;   // версия 4, режим «клиент»
                var t0 = DateTime.UtcNow;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                await udp.SendAsync(q, stop.Token);
                var res = await udp.ReceiveAsync(stop.Token);
                return Parse(res.Buffer, t0, t0 + sw.Elapsed);
            }
            catch { return null; }
        }

        /// <summary>Ответ сервера → поправка и время в пути, мс. null — ответ негодный (сервер сам не знает времени).</summary>
        internal static (double Fix, double Trip)? Parse(byte[] a, DateTime sent, DateTime got)
        {
            if (a == null || a.Length < 48 || (a[0] & 7) != 4 || a[1] is 0 or > 15 || a[0] >> 6 == 3) return null;
            var rx = Time(a, 32); var tx = Time(a, 40);
            if (tx.Year < 2024 || tx < rx) return null;
            return ((((rx - sent) + (tx - got)) / 2).TotalMilliseconds, ((got - sent) - (tx - rx)).TotalMilliseconds);
        }

        static DateTime Time(byte[] a, int at)
        {
            ulong s = 0, f = 0;
            for (int i = 0; i < 4; i++) { s = s << 8 | a[at + i]; f = f << 8 | a[at + 4 + i]; }
            // счётчик секунд переполнится в 2036 году: маленькие числа — уже следующая эра
            if (s < 0x80000000) s += 0x100000000;
            return new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s).AddTicks((long)(f * 10_000_000 >> 32));
        }
    }
}
