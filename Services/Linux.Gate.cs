using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class Linux
    {
        /// <summary>
        /// Ворота в интернет. Сетевой карты у компьютера нет: программы внутри просят соединение, а открывает его приложение — или не открывает.
        /// Домашняя сеть, роутер и сам этот компьютер закрыты всегда, что бы ни было в настройках.
        /// </summary>
        internal static class Gate
        {
            /// <summary>Откуда ставятся программы: Alpine, Python, Node, исходники.</summary>
            static readonly string[] Shops = { "alpinelinux.org", "pypi.org", "pythonhosted.org", "npmjs.org", "github.com", "githubusercontent.com", "crates.io", "rubygems.org", "golang.org", "debian.org" };

            public record Visit(string Host, bool Open, DateTime When);
            static readonly LinkedList<Visit> _log = new();
            /// <summary>Куда ходили в последнее время — человек видит это в окне.</summary>
            public static List<Visit> Seen { get { lock (_log) return _log.ToList(); } }
            static void Note(string host, bool open)
            {
                lock (_log)
                {
                    for (var n = _log.First; n != null; n = n.Next) if (n.Value.Host == host && n.Value.Open == open) { _log.Remove(n); break; }
                    _log.AddFirst(new Visit(host, open, DateTime.Now));
                    while (_log.Count > 40) _log.RemoveLast();
                }
            }

            /// <summary>Пускать ли к этому имени: "off" — никуда, "shops" — только за программами, "all" — в открытый интернет.</summary>
            internal static bool Allowed(string host, string mode)
            {
                host = host.TrimEnd('.').ToLowerInvariant();
                return mode switch { "all" => true, "shops" => Shops.Any(s => host == s || host.EndsWith("." + s, StringComparison.Ordinal)), _ => false };
            }

            internal static bool TryHost(string s, int usual, out string host, out int port)
            {
                host = s; port = usual;
                int i = s.LastIndexOf(':');
                if (i > 0 && !s.EndsWith(']')) { if (!int.TryParse(s.AsSpan(i + 1), out port) || port is < 1 or > 65535) return false; host = s[..i]; }
                host = host.Trim('[', ']');
                return host.Length is > 0 and < 254 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
            }

            /// <summary>Соединение по проверенному адресу: имя разбираем сами и подключаемся именно к тому, что проверили.</summary>
            static async Task<Socket> Dial(string host, int port, CancellationToken ct)
            {
                var ips = IPAddress.TryParse(host, out var one) ? new[] { one } : await Dns.GetHostAddressesAsync(host, ct);
                var good = ips.Where(ip => !Osint.IsPrivate(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)).OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
                if (good.Length == 0) throw new InvalidOperationException("адрес домашней сети закрыт");
                Exception last = null;
                foreach (var ip in good.Take(4))
                {
                    var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try { using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(8000); await s.ConnectAsync(new IPEndPoint(ip, port), t.Token); return s; }
                    catch (Exception e) when (e is SocketException or OperationCanceledException) { s.Dispose(); last = e; }
                }
                throw new IOException(last?.Message);
            }

            public static async Task Serve(uint id, ChannelReader<byte[]> from)
            {
                using var stop = new CancellationTokenSource();
                try
                {
                    var (head, rest) = await Head(id, from);
                    if (head == null) return;
                    var first = head[..head.IndexOf("\r\n", StringComparison.Ordinal)].Split(' ');
                    if (first.Length < 3) { Refuse(id, 400, "непонятный запрос"); return; }
                    bool tunnel = first[0] == "CONNECT", tls = false;
                    string at = first[1], path = "/";
                    if (!tunnel)
                    {
                        tls = at.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                        if (!tls && !at.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { Refuse(id, 400, "нужен полный адрес"); return; }
                        at = at[(at.IndexOf("//", StringComparison.Ordinal) + 2)..];
                        int cut = at.IndexOfAny(new[] { '/', '?' });
                        if (cut >= 0) { path = at[cut] == '/' ? at[cut..] : "/" + at[cut..]; at = at[..cut]; }
                    }
                    if (!TryHost(at, tunnel || tls ? 443 : 80, out var host, out int port)) { Refuse(id, 400, "непонятный адрес"); return; }
                    if (!Allowed(host, S.LinuxNet)) { Note(host, false); Refuse(id, 403, S.LinuxNet == "shops" ? "этот сайт закрыт: открыт только интернет для установки программ" : "интернет для компьютера агента выключен"); return; }
                    // почта и чужие службы компьютеру агента ни к чему
                    if (port is not (80 or 443 or 22 or 9418 or 8080 or 8443)) { Note(host + ":" + port, false); Refuse(id, 403, $"порт {port} закрыт"); return; }
                    using var sock = await Dial(host, port, stop.Token);
                    Note(host, true);
                    Stream net = new NetworkStream(sock, false);
                    if (tls) { var safe = new SslStream(net); await safe.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, stop.Token); net = safe; }
                    if (tunnel) Say(id, "HTTP/1.1 200 OK\r\n\r\n");
                    else await net.WriteAsync(Encoding.Latin1.GetBytes(Plain(first[0], path, head)), stop.Token);
                    if (rest.Length > 0) await net.WriteAsync(rest, stop.Token);
                    var down = Task.Run(async () =>
                    {
                        var b = new byte[16 * 1024];
                        try { int n; while ((n = await net.ReadAsync(b, stop.Token)) > 0) if (!Send(id, b, n)) return; Send(id, null, 0); }
                        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
                        finally { try { sock.Shutdown(SocketShutdown.Receive); } catch (SocketException) { } }
                    });
                    try
                    {
                        await foreach (var d in from.ReadAllAsync(stop.Token))
                        {
                            if (d.Length == 0) { if (!tls) sock.Shutdown(SocketShutdown.Send); break; }
                            await net.WriteAsync(d, stop.Token);
                            Ate(id, d.Length);
                        }
                        // своё сказал — дослушиваем ответ, пока поток не закроют
                        _ = Task.Run(async () => { try { await from.Completion; } catch (Exception) { } await stop.CancelAsync(); });
                        await down;
                    }
                    finally { stop.Cancel(); }
                }
                catch (InvalidOperationException e) { Refuse(id, 403, e.Message); }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { Refuse(id, 502, "сайт не ответил"); }
                finally { Close(id); }
            }

            /// <summary>Обычный запрос к посреднику превращаем в запрос к самому сайту; служебные строки посредника дальше не уходят.</summary>
            internal static string Plain(string verb, string path, string head)
            {
                var lines = head.Split("\r\n").Skip(1).Where(l => l != "" && !l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) && !l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase));
                // одно соединение — один запрос: иначе второй ушёл бы без проверки адреса
                return $"{verb} {path} HTTP/1.1\r\n{string.Join("\r\n", lines)}\r\nConnection: close\r\n\r\n";
            }

            static async Task<(string Head, byte[] More)> Head(uint id, ChannelReader<byte[]> from)
            {
                var all = new MemoryStream();
                while (await from.WaitToReadAsync())
                    while (from.TryRead(out var d))
                    {
                        if (d.Length == 0) return default;
                        all.Write(d);
                        Ate(id, d.Length);
                        var b = all.GetBuffer().AsSpan(0, (int)all.Length);
                        int end = b.IndexOf("\r\n\r\n"u8);
                        if (end >= 0) return (Encoding.Latin1.GetString(b[..(end + 2)]), b[(end + 4)..].ToArray());
                        if (all.Length > 64 * 1024) { Refuse(id, 431, "слишком длинный запрос"); return default; }
                    }
                return default;
            }

            static void Say(uint id, string s) { var b = Encoding.UTF8.GetBytes(s); Send(id, b, b.Length); }
            static void Refuse(uint id, int code, string why) { var t = "N-Island: " + I18n.T(why) + "\n"; Say(id, $"HTTP/1.1 {code} N-Island\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(t)}\r\nConnection: close\r\n\r\n{t}"); Send(id, null, 0); }
        }
    }
}
