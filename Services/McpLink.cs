using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Клиент MCP: чужой сервер инструментов — программой на этом ПК (stdio) или по адресу (Streamable HTTP).
    /// Сначала обычное рукопожатие initialize; если сервер его уже не знает (редакция 2026-07-28 обходится без него), говорим по-новому.
    /// </summary>
    public sealed class McpLink : IDisposable
    {
        public sealed record Tool(string Name, string Title, string Desc, JsonObject Schema, bool Reads, bool Danger);

        const string Old = "2025-06-18", Fresh = "2026-07-28";
        static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

        readonly string _name, _url, _command, _dir;
        readonly string[] _args;
        readonly Dictionary<string, string> _env, _headers;
        readonly SemaphoreSlim _open = new(1);
        readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _wait = new();
        readonly object _write = new();
        readonly StringBuilder _err = new();
        Process _p;
        string _session, _version = Old;
        bool _ready, _fresh;
        int _id;
        long _used;
        Timer _idle;
        public string About { get; private set; } = "";

        public McpLink(string name, string url, string command, string[] args, Dictionary<string, string> env, Dictionary<string, string> headers, string dir = null)
        { _name = name; _url = url; _command = command; _args = args ?? Array.Empty<string>(); _env = env ?? new(); _headers = headers ?? new(); _dir = dir; }

        static JsonObject Me => new() { ["name"] = "N-Island", ["version"] = typeof(McpLink).Assembly.GetName().Version?.ToString(3) ?? "3" };

        async Task Open(CancellationToken ct)
        {
            await _open.WaitAsync(ct);
            try
            {
                if (_ready && (_p == null || !_p.HasExited)) return;
                _ready = false; _fresh = false; _session = null; _version = Old;
                if (_url == null) Start();
                JsonObject hello;
                try
                {
                    hello = await Send("initialize", new JsonObject { ["protocolVersion"] = Old, ["capabilities"] = new JsonObject(), ["clientInfo"] = Me }, ct);
                    _version = (string)hello["protocolVersion"] ?? Old;
                    await Notify("notifications/initialized", ct);
                }
                catch (McpError e) when (e.Code != 401 && e.Code != 403)
                {
                    _fresh = true; _version = Fresh; _session = null;
                    try { hello = await Send("server/discover", new JsonObject(), ct); }
                    catch (McpError) { throw e; }   // не знает ни старого, ни нового: первая причина понятнее
                }
                About = (string)hello["instructions"] ?? "";
                _ready = true;
            }
            catch { Close(); throw; }
            finally { _open.Release(); }
        }

        public async Task<List<Tool>> Tools(CancellationToken ct)
        {
            await Open(ct);
            var res = new List<Tool>();
            string next = null;
            for (int page = 0; page < 20; page++)
            {
                var r = await Send("tools/list", next == null ? new JsonObject() : new JsonObject { ["cursor"] = next }, ct);
                foreach (var t in (r["tools"] as JsonArray ?? new()).OfType<JsonObject>())
                {
                    if ((string)t["name"] is not { Length: > 0 } name) continue;
                    var schema = t["inputSchema"] as JsonObject;
                    // параметр, который сервер ждёт ещё и в заголовке, мы не повторяем: по правилам такой инструмент нужно пропустить
                    if (schema?.ToJsonString().Contains("\"x-mcp-header\"") == true) continue;
                    var hint = t["annotations"] as JsonObject;
                    static bool Yes(JsonNode n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                    res.Add(new Tool(name, (string)t["title"] ?? (string)hint?["title"] ?? name.Replace('_', ' ').Replace('-', ' '), (string)t["description"] ?? "", schema?.DeepClone() as JsonObject ?? McpServer.Schema(), Yes(hint?["readOnlyHint"]), Yes(hint?["destructiveHint"])));
                }
                next = (string)r["nextCursor"];
                if (string.IsNullOrEmpty(next)) break;
            }
            return res;
        }

        public async Task<AiRich> Call(string tool, string args, CancellationToken ct)
        {
            await Open(ct);
            JsonObject P() => new() { ["name"] = tool, ["arguments"] = JsonNode.Parse(args) };
            JsonObject r;
            try { r = await Send("tools/call", P(), ct); }
            catch (McpError e) when (e.Code == 404 && _session != null) { _ready = false; await Open(ct); r = await Send("tools/call", P(), ct); }   // сервер забыл наш сеанс
            var text = new StringBuilder(); var parts = new List<AiPart>();
            if ((string)r["resultType"] == "input_required") throw new InvalidOperationException("Сервер просит дополнительные данные, которые здесь ввести нельзя: " + r["inputRequests"]?.ToJsonString(Ai.Raw));
            foreach (var c in (r["content"] as JsonArray ?? new()).OfType<JsonObject>())
                switch ((string)c["type"])
                {
                    case "text": text.AppendLine((string)c["text"]); break;
                    case "image": try { parts.Add(new AiPart("image", (string)c["mimeType"] ?? "image/png", Convert.FromBase64String((string)c["data"] ?? ""), "(картинка от «" + _name + "»)")); } catch (FormatException) { } break;
                    case "resource": text.AppendLine((string)c["resource"]?["text"] ?? "(файл " + (string)c["resource"]?["uri"] + ")"); break;
                    case "resource_link": text.AppendLine((string)c["name"] + ": " + (string)c["uri"]); break;
                }
            if (text.Length == 0 && r["structuredContent"] is { } data) text.Append(data.ToJsonString(Ai.Raw));
            if (r["isError"] is JsonValue bad && bad.TryGetValue<bool>(out var b) && b) throw new InvalidOperationException(text.Length > 0 ? text.ToString().Trim() : "Сервер вернул ошибку без объяснения");
            return new AiRich(text.Length == 0 ? "Готово" : text.ToString().Trim(), parts.ToArray());
        }

        sealed class McpError : InvalidOperationException { public readonly int Code; public McpError(int code, string text) : base(text) => Code = code; }

        async Task<JsonObject> Send(string method, JsonObject prm, CancellationToken ct)
        {
            _used = Environment.TickCount64;
            if (_fresh) prm["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = _version, ["io.modelcontextprotocol/clientInfo"] = Me, ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject() };
            int id = Interlocked.Increment(ref _id);
            var msg = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = prm };
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(method == "tools/call" ? 180 : _url == null ? 60 : 25));   // первый запуск npx скачивает пакет
            JsonObject got;
            try { got = _url == null ? await Pipe(id, msg, limit.Token) : await Web(id, msg, method, (string)prm["name"], limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"«{_name}» не ответил вовремя" + Why()); }
            catch (HttpRequestException e) { throw new InvalidOperationException($"«{_name}»: " + I18n.T(Integrations.Reason(e))); }
            if (got["error"] is JsonObject err) throw new McpError((int?)err["code"] ?? 0, $"«{_name}»: " + ((string)err["message"] ?? err.ToJsonString()));
            return got["result"] as JsonObject ?? new JsonObject();
        }

        async Task Notify(string method, CancellationToken ct)
        {
            var msg = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
            if (_url == null) Line(msg);
            else using (await Http.SendAsync(Request(msg, method, null), ct)) { }
        }

        // ---- по адресу

        HttpRequestMessage Request(JsonObject msg, string method, string name)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, _url) { Content = new StringContent(msg.ToJsonString(), Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            if (method != "initialize") req.Headers.TryAddWithoutValidation("MCP-Protocol-Version", _version);
            if (_fresh)
            {
                req.Headers.TryAddWithoutValidation("Mcp-Method", method);
                if (name != null) req.Headers.TryAddWithoutValidation("Mcp-Name", name.All(c => c is > ' ' and < (char)127) ? name : "=?base64?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)) + "?=");
            }
            if (_session != null) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session);
            foreach (var (k, v) in _headers) { Ai.NoPlainKey(_url, v); req.Headers.TryAddWithoutValidation(k, v); }
            return req;
        }

        async Task<JsonObject> Web(int id, JsonObject msg, string method, string name, CancellationToken ct)
        {
            using var req = Request(msg, method, method == "tools/call" ? name : null);
            using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (method == "initialize" && res.Headers.TryGetValues("Mcp-Session-Id", out var sid)) _session = sid.FirstOrDefault();
            if ((res.Content.Headers.ContentType?.MediaType ?? "") == "text/event-stream")
            {
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
                var data = new StringBuilder();
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (line.StartsWith("data:")) { data.Append(line.AsSpan(5).TrimStart()); continue; }
                    if (line != "" || data.Length == 0) continue;
                    if (Mine(data.ToString(), id) is { } hit) return hit;
                    data.Clear();
                }
                return data.Length > 0 && Mine(data.ToString(), id) is { } last ? last : throw new InvalidOperationException($"«{_name}» закрыл соединение, не ответив");
            }
            var raw = await res.Content.ReadAsStringAsync(ct);
            if (Mine(raw, id) is { } one && (res.IsSuccessStatusCode || one["error"] != null)) return one;
            int code = (int)res.StatusCode;
            throw new McpError(code, $"«{_name}»: " + (code is 401 or 403 ? $"нужен ключ или вход ({code}). Добавь токен в поле «Ключ» плагина" : code is 404 or 405 ? $"по этому адресу нет сервера MCP ({code})" : $"ответ {code}: " + (raw.Length > 160 ? raw[..160] : raw)));
        }

        static JsonObject Mine(string json, int id)
        {
            JsonNode n;
            try { n = JsonNode.Parse(json); } catch (JsonException) { return null; }
            foreach (var o in n is JsonArray many ? many.OfType<JsonObject>() : new[] { n as JsonObject })
                if (o != null && (o["result"] != null || o["error"] != null) && (o["id"] is not JsonValue v || !v.TryGetValue<int>(out var i) || i == id)) return o;
            return null;
        }

        // ---- программа на этом ПК

        void Start()
        {
            Close();
            var file = Agents.Which(_command) ?? (Path.IsPathRooted(_command) && File.Exists(_command) ? _command : null)
                ?? throw new InvalidOperationException($"Нет программы «{_command}». " + (_command is "npx" or "node" ? "Установи Node.js с nodejs.org" : _command is "uvx" or "uv" ? "Установи uv: winget install astral-sh.uv" : "Проверь команду"));
            bool script = file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo(script ? Sys.Exe("cmd.exe") : file)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = _dir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            if (script) psi.Arguments = "/d /s /c \"\"" + file + "\" " + string.Join(' ', _args.Select(Quote)) + "\"";
            else foreach (var a in _args) psi.ArgumentList.Add(a);
            foreach (var (k, v) in _env) psi.Environment[k] = v;
            psi.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
            lock (_err) _err.Clear();
            var p = _p = Process.Start(psi);
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_err) { _err.AppendLine(e.Data); if (_err.Length > 4000) _err.Remove(0, _err.Length - 2000); } };
            p.BeginErrorReadLine();
            _ = Task.Run(async () =>
            {
                try { while (await p.StandardOutput.ReadLineAsync() is { } line) Got(line); } catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { }
                foreach (var w in _wait.Values) w.TrySetException(new InvalidOperationException($"«{_name}» закрылся" + Why()));
            });
            // сервером не пользуются четверть часа — незачем держать его в памяти
            _idle ??= new Timer(_ => { if (_p != null && _wait.IsEmpty && Environment.TickCount64 - _used > 900_000) Close(); }, null, 60_000, 60_000);
        }

        static string Quote(string s) => s != "" && s.All(c => char.IsLetterOrDigit(c) || "@/\\._-:=+,".Contains(c)) ? s : "\"" + s.Replace("\"", "\\\"").Replace("%", "%%") + "\"";

        /// <summary>Последние строки, которые программа написала в поток ошибок.</summary>
        string Why() { lock (_err) { var last = _err.ToString().Trim().Split('\n').LastOrDefault(l => l.Trim() != "")?.Trim(); return string.IsNullOrEmpty(last) ? "" : ": " + (last.Length > 200 ? last[..200] : last); } }

        void Line(JsonObject msg) { lock (_write) { var w = _p?.StandardInput ?? throw new InvalidOperationException($"«{_name}» закрыт"); w.Write(msg.ToJsonString() + "\n"); w.Flush(); } }

        async Task<JsonObject> Pipe(int id, JsonObject msg, CancellationToken ct)
        {
            var w = _wait[id] = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                try { Line(msg); } catch (IOException) { await Task.Delay(200, ct); throw new InvalidOperationException($"«{_name}» закрылся" + Why()); }
                return await w.Task.WaitAsync(ct);
            }
            finally { _wait.TryRemove(id, out _); }
        }

        void Got(string line)
        {
            JsonObject o;
            try { o = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { return; }   // некоторые серверы пишут в вывод и обычный текст
            if (o == null) return;
            if (o["method"] != null)
            {
                if (o["id"] == null) return;
                // сервер спрашивает нас: жив ли клиент, какие папки открыты. Своих возможностей мы не объявляли
                var ans = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = o["id"].DeepClone() };
                if ((string)o["method"] == "ping") ans["result"] = new JsonObject(); else ans["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Not supported" };
                try { Line(ans); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
                return;
            }
            if (o["id"] is JsonValue v && v.TryGetValue<int>(out var id) && _wait.TryGetValue(id, out var w)) w.TrySetResult(o);
        }

        void Close()
        {
            var p = _p; _p = null; _ready = false;
            if (p == null) return;
            try { p.StandardInput.Close(); if (!p.WaitForExit(400)) p.Kill(true); } catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
        public void Dispose() { _idle?.Dispose(); Close(); }
    }
}
