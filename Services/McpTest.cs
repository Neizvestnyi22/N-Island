using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Самопроверка MCP-сервера: NIsland.exe --selftest mcp &lt;выход&gt; — настоящие HTTP-запросы на тестовый порт.</summary>
    static class McpTest
    {
        public static int Run(string output)
        {
            var sb = new StringBuilder();
            var task = Task.Run(() => Body(sb));
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            if (task.Exception != null) sb.AppendLine("FATAL " + task.Exception);
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        static async Task Body(StringBuilder sb)
        {
            var s = Store.Settings;
            s.McpOn = true; s.McpPort = 7399; s.McpLevel = 1;
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(McpServer.Apply);
            sb.AppendLine("running=" + McpServer.Running + " err=" + McpServer.Error);
            // сервер закрывает соединение без токена через 15 с — не берём из запаса то, что вот-вот закроется
            using var http = new HttpClient(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromSeconds(5) });
            async Task<string> Post(string json, string token = null, string origin = null, string host = null)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:7399/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + (token ?? McpServer.Token));
                if (origin != null) req.Headers.TryAddWithoutValidation("Origin", origin);
                if (host != null) req.Headers.Host = host;
                using var r = await http.SendAsync(req);
                var body = await r.Content.ReadAsStringAsync();
                return $"{(int)r.StatusCode} {(body.Length > 700 ? body[..700] + "…" : body)}";
            }
            int id = 0;
            string Call(string tool, string args = "{}") => $"{{\"jsonrpc\":\"2.0\",\"id\":{++id},\"method\":\"tools/call\",\"params\":{{\"name\":\"{tool}\",\"arguments\":{args}}}}}";
            sb.AppendLine("initialize: " + await Post("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}"));
            sb.AppendLine("initialized: " + await Post("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
            var list = await Post("{\"jsonrpc\":\"2.0\",\"id\":99,\"method\":\"tools/list\"}");
            sb.AppendLine("tools/list: " + list.Length + " chars, has island_notify=" + list.Contains("island_notify") + ", has settings_set=" + list.Contains("settings_set"));
            sb.AppendLine("status: " + await Post(Call("island_status")));
            sb.AppendLine("now playing: " + await Post(Call("media_now_playing")));
            sb.AppendLine("settings_list: " + await Post(Call("settings_list", "{\"filter\":\"Mascot\"}")));
            sb.AppendLine("settings_set (level 1): " + await Post(Call("settings_set", "{\"name\":\"VizStyle\",\"value\":\"galaxy\"}")));
            s.McpLevel = 2;
            sb.AppendLine("settings_set (level 2): " + await Post(Call("settings_set", "{\"name\":\"VizStyle\",\"value\":\"galaxy\"}")));
            sb.AppendLine("settings_set forbidden: " + await Post(Call("settings_set", "{\"name\":\"AiKeys\",\"value\":\"x\"}")));
            sb.AppendLine("unknown tool: " + await Post(Call("nope")));
            sb.AppendLine("batch: " + await Post("[{\"jsonrpc\":\"2.0\",\"id\":201,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"notifications/x\"}]"));
            sb.AppendLine("bad token: " + await Post(Call("island_status"), token: "wrong"));
            sb.AppendLine("evil origin: " + await Post(Call("island_status"), origin: "https://evil.example"));
            sb.AppendLine("lookalike origin: " + await Post(Call("island_status"), origin: "http://localhost.evil.example"));
            sb.AppendLine("local origin: " + (await Post(Call("island_status"), origin: "http://localhost:3000"))[..3]);
            sb.AppendLine("rebinding host: " + await Post(Call("island_status"), host: "evil.example:7399"));
            s.McpLevel = 1;
            sb.AppendLine("open program at level 1: " + await Post(Call("open", "{\"target\":\"calc.exe\"}")));
            s.McpLevel = 2;
            using (var g = await http.GetAsync("http://127.0.0.1:7399/mcp")) sb.AppendLine("GET (no auth): " + (int)g.StatusCode);
            using (var g = await http.GetAsync("http://127.0.0.1:7399/health")) sb.AppendLine("health: " + (int)g.StatusCode);
            // тело частями (так шлют MCP-клиенты на .NET) и заголовок Expect
            async Task<string> Raw(string text)
            {
                using var raw = new System.Net.Sockets.TcpClient("127.0.0.1", 7399);
                var net = raw.GetStream();
                await net.WriteAsync(Encoding.UTF8.GetBytes(text));
                raw.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
                using var limit = new System.Threading.CancellationTokenSource(8000);
                using var rd = new StreamReader(net, Encoding.UTF8);
                try { return (await rd.ReadToEndAsync(limit.Token)).Replace("\r\n", " | "); } catch (Exception e) { return e.GetType().Name; }
            }
            var auth = "POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:7399\r\nAuthorization: Bearer " + McpServer.Token + "\r\n";
            sb.AppendLine("chunked: " + await Raw(auth + "Transfer-Encoding: chunked\r\n\r\nf\r\n{\"jsonrpc\":\"2.0\r\n19;x=y\r\n\",\"id\":5,\"method\":\"ping\"}\r\n0\r\n\r\n"));
            sb.AppendLine("chunked, bad size: " + await Raw(auth + "Transfer-Encoding: chunked\r\n\r\nzz\r\n{}\r\n0\r\n\r\n") + "(closed)");
            sb.AppendLine("chunked + length: " + await Raw(auth + "Content-Length: 2\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n") + "(closed)");
            sb.AppendLine("expect: " + await Raw(auth + "Expect: 100-continue\r\nContent-Length: 40\r\n\r\n{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"ping\"}"));
            sb.AppendLine("self-check button: " + await McpServer.SelfCheck());
            // без токена: большое тело не читаем, молчащее соединение закрываем через 15 с
            foreach (var (what, head) in new[] { ("big body", "POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:7399\r\nContent-Length: 3000000\r\n\r\n"), ("silent", "POST /mcp HTTP/1.1\r\n") })
            {
                using var raw = new System.Net.Sockets.TcpClient("127.0.0.1", 7399);
                var net = raw.GetStream();
                await net.WriteAsync(Encoding.ASCII.GetBytes(head));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var limit = new System.Threading.CancellationTokenSource(20000);
                string end; try { end = await net.ReadAsync(new byte[16], limit.Token) == 0 ? "closed" : "ANSWERED"; } catch (OperationCanceledException) { end = "STILL OPEN"; } catch (System.IO.IOException) { end = "closed"; }
                sb.AppendLine($"no token, {what}: {end} after {clock.Elapsed.TotalSeconds:0} s");
            }
            sb.AppendLine("screenshot: " + (await Post(Call("screenshot", "{\"window\":true}"))).Substring(0, 120));
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(McpServer.Stop);
        }
    }
}
