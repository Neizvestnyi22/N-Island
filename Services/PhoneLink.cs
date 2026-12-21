// N-Island ↔ телефон: часть для компьютера. Один файл без пакетов, подключается в N-Island для Windows.
// Протокол — docs/SYNC.md. Шифрование — встроенные в .NET ECDH P-256, HKDF-SHA256, AES-256-GCM.
// Компьютер слушает TCP 47820 и отвечает на поиск по UDP 47821. Принимаются только адреса своей сети.

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace NIsland.Link;

/// <summary>Что телефону разрешено делать на компьютере. Всё меняется в настройках N-Island.</summary>
public sealed class Allow
{
    public bool Media = true, Volume = true, Input = true, Power = true, Open = true, Find = true, Clip = true, Lock = true, Screen = true, Files = true;
}

/// <summary>Подключённый телефон.</summary>
public sealed class Phone
{
    public string Id = "", Name = "", Address = "";
    public int Battery = -1; public bool Charging;
    public string Title = "", Artist = ""; public bool Playing;
    internal volatile int Fps, Width, Quality, Unacked; internal volatile bool Streaming;
    internal readonly Dictionary<string, (FileStream f, string path, long size, long got)> Incoming = [];
    internal Func<JsonObject, bool>? Send;
    /// <summary>Отправить телефону сообщение типа <paramref name="type"/>.</summary>
    public bool Post(string type, JsonObject? body = null) { body ??= new JsonObject(); body["t"] = type; return Send?.Invoke(body) ?? false; }
}

public sealed class PhoneLink : IDisposable
{
    public const int Version = 1, Port = 47820, FindPort = 47821, Max = 1 << 20;

    public string Id { get; }
    public string Name { get; set; } = Environment.MachineName;
    public Allow Allow { get; } = new();
    /// <summary>Только записывать команды в журнал, ничего не делать на компьютере (для проверки).</summary>
    public bool DryRun { get; set; }

    /// <summary>Первая встреча: показать код человеку и вернуть его ответ (имя телефона, код из шести цифр).</summary>
    public Func<string, string, Task<bool>> AskCode { get; set; } = (_, _) => Task.FromResult(false);
    public Action<string>? SetClipboard { get; set; }
    public Func<string?>? GetClipboard { get; set; }
    /// <summary>Тип сообщения и само сообщение — всё, что пришло с телефона (уведомления, музыка, заряд, текст).</summary>
    public event Action<Phone, string, JsonObject>? Got;
    public event Action<Phone>? Joined;
    public event Action<Phone>? Left;
    /// <summary>Журнал: что произошло и что выполнено.</summary>
    public event Action<string>? Log;
    /// <summary>Кадр экрана телефона (JPEG, ширина, высота) — показать в окне. Окно есть готовое: PhoneScreenWindow.</summary>
    public event Action<Phone, byte[], int, int>? PhoneScreen;
    /// <summary>Файл с телефона принят и сохранён: путь к нему.</summary>
    public event Action<Phone, string>? FileSaved;
    /// <summary>Куда класть файлы с телефона. По умолчанию — «Загрузки\N-Island».</summary>
    public string Inbox { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "N-Island");

    readonly string _dir;
    readonly ConcurrentDictionary<string, Phone> _on = new();
    // Защита от чужих устройств в той же сети: одно окно с кодом за раз, пауза после отказа
    // для этого адреса и не больше 8 соединений, ещё не прошедших проверку ключа.
    readonly SemaphoreSlim _asking = new(1, 1);
    readonly ConcurrentDictionary<string, long> _cool = new();
    int _pending;
    public const int PairCooldownMs = 60_000, MaxPending = 8;
    public bool Cooling(IPAddress ip) => _cool.TryGetValue(ip.ToString(), out var until) && Environment.TickCount64 < until;
    readonly CancellationTokenSource _stop = new();
    TcpListener? _tcp; UdpClient? _udp;

    /// <param name="dataDir">Папка для ключа компьютера и списка знакомых телефонов.</param>
    public PhoneLink(string dataDir)
    {
        _dir = dataDir; Directory.CreateDirectory(dataDir);
        var f = Path.Combine(dataDir, "link-id.txt");
        Id = File.Exists(f) && File.ReadAllText(f).Trim() is { Length: 32 } s ? s : Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        File.WriteAllText(f, Id);
    }

    public IReadOnlyCollection<Phone> Phones => _on.Values.ToList();

    /// <summary>Начать слушать. <paramref name="bind"/> — обычно IPAddress.Any; для проверки на эмуляторе — Loopback.</summary>
    public void Start(IPAddress? bind = null)
    {
        bind ??= IPAddress.Any;
        _tcp = new TcpListener(bind, Port); _tcp.Start();
        _ = Task.Run(Accept);
        try { _udp = new UdpClient(new IPEndPoint(bind, FindPort)) { EnableBroadcast = true }; _ = Task.Run(Answer); } catch (Exception e) { Say("поиск в сети недоступен: " + e.Message); }
        _ = Task.Run(Pulse);
        Say($"слушаю {bind}:{Port}");
    }

    /// <summary>Отправить всем подключённым телефонам.</summary>
    public void Broadcast(string type, JsonObject? body = null) { foreach (var p in _on.Values) p.Post(type, body?.DeepClone().AsObject()); }

    /// <summary>Забыть телефон: при следующем подключении снова понадобится код.</summary>
    public void Forget(string phoneId) { var b = Bonds(); b.Remove(phoneId); SaveBonds(b); }
    public IReadOnlyDictionary<string, string> Known => Bonds().ToDictionary(k => k.Key, v => v.Value.name);

    public void Dispose() { _stop.Cancel(); try { _tcp?.Stop(); } catch { } _udp?.Dispose(); }

    void Say(string s) => Log?.Invoke(s);

    // ------------------------------------------------------------------ своя сеть

    public static bool Local(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 169 && b[1] == 254;
        }
        return a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal;
    }

    async Task Answer()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var r = await _udp!.ReceiveAsync(_stop.Token);
                if (!Local(r.RemoteEndPoint.Address) || r.Buffer.Length > 512) continue;
                var j = JsonNode.Parse(r.Buffer) as JsonObject;
                if ((string?)j?["t"] != "who") continue;
                var a = Encoding.UTF8.GetBytes(new JsonObject { ["t"] = "here", ["v"] = Version, ["name"] = Name }.ToJsonString());
                await _udp.SendAsync(a, r.RemoteEndPoint, _stop.Token);
            }
            catch (OperationCanceledException) { return; }
            catch { }
        }
    }

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _tcp!.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            var ip = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
            if (!Local(ip)) { Say("отказ: чужая сеть " + ip); c.Dispose(); continue; }
            if (_on.Count >= 4) { c.Dispose(); continue; }
            if (Interlocked.Increment(ref _pending) > MaxPending) { Interlocked.Decrement(ref _pending); c.Dispose(); continue; }
            _ = Task.Run(() => Serve(c, ip));
        }
    }

    // ------------------------------------------------------------------ одно подключение

    async Task Serve(TcpClient c, IPAddress ip)
    {
        using var _ = c; c.NoDelay = true;
        var s = c.GetStream(); s.ReadTimeout = 15000;
        Phone? me = null; bool counted = true;
        void Done() { if (counted) { counted = false; Interlocked.Decrement(ref _pending); } }
        try
        {
            var hi = JsonNode.Parse(Read(s))!.AsObject();
            if ((string?)hi["t"] != "hi" || (int?)hi["v"] != Version) { Say("старая версия телефона"); return; }
            string pid = (string?)hi["id"] ?? "", pname = Clean((string?)hi["name"] ?? "Телефон", 60);
            if (pid.Length != 32) return;
            var bonds = Bonds(); bonds.TryGetValue(pid, out var known);
            bool pair = known.bond == null || (bool?)hi["pair"] == true;
            using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var mine = ec.ExportSubjectPublicKeyInfo();
            Write(s, Encoding.UTF8.GetBytes(new JsonObject { ["t"] = "hi", ["v"] = Version, ["id"] = Id, ["name"] = Name, ["pub"] = Convert.ToBase64String(mine), ["pair"] = pair }.ToJsonString()));
            var deal = Deal(ec, Convert.FromBase64String((string?)hi["pub"] ?? ""), mine, pid, Id, pair ? [] : known.bond!);
            var box = new Box(deal.ToPhone, deal.ToPc, (byte)'C', (byte)'P');
            bool yes = true;
            if (pair)
            {
                if (Cooling(ip) || !await _asking.WaitAsync(0)) { Say($"«{pname}» ({ip}): уже идёт подключение или недавно был отказ"); yes = false; }
                else
                {
                    try
                    {
                        s.ReadTimeout = 120000;
                        Say($"новый телефон «{pname}» ({ip}), код {deal.Code}");
                        yes = await AskCode(pname, deal.Code).WaitAsync(TimeSpan.FromSeconds(90)).ContinueWith(t => t.IsCompletedSuccessfully && t.Result);
                        if (!yes) _cool[ip.ToString()] = Environment.TickCount64 + PairCooldownMs;
                    }
                    finally { _asking.Release(); }
                }
            }
            Write(s, box.Seal(Encoding.UTF8.GetBytes(new JsonObject { ["t"] = yes ? "yes" : "no" }.ToJsonString())));
            if (!yes) { Say($"«{pname}»: подключение отменено"); return; }
            var answer = box.Open(Read(s));
            if (!yes || answer == null || (string?)JsonNode.Parse(answer)?["t"] != "yes") { Say(answer == null ? $"«{pname}» не прошёл проверку ключа" : $"«{pname}»: подключение отменено"); return; }
            if (pair) { bonds[pid] = (pname, deal.Bond); SaveBonds(bonds); }

            Done();
            me = new Phone { Id = pid, Name = pname, Address = ip.ToString() };
            var gate = new object();
            me.Send = j => { try { lock (gate) Write(s, box.Seal(Encoding.UTF8.GetBytes(j.ToJsonString()))); return true; } catch { return false; } };
            if (_on.TryRemove(pid, out var old)) old.Send = null;
            _on[pid] = me; Joined?.Invoke(me); Say($"подключён «{pname}» ({ip})");
            me.Post("status", Status());
            s.ReadTimeout = 60000;
            while (!_stop.IsCancellationRequested)
            {
                var m = box.Open(Read(s)) ?? throw new IOException("подделанный кадр");
                JsonObject j; try { j = JsonNode.Parse(m)!.AsObject(); } catch { continue; }
                Take(me, j);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or InvalidDataException or CryptographicException or FormatException or System.Text.Json.JsonException) { }
        catch (Exception e) { Say("ошибка: " + e.Message); }
        finally { Done(); if (me != null && _on.TryGetValue(me.Id, out var p) && p == me) { _on.TryRemove(me.Id, out var _); Left?.Invoke(me); Say($"отключён «{me.Name}»"); } }
    }

    // ------------------------------------------------------------------ что пришло

    void Take(Phone p, JsonObject j)
    {
        var t = (string?)j["t"] ?? "";
        switch (t)
        {
            case "ping": p.Post("pong"); return;
            case "status": p.Battery = (int?)j["battery"] ?? -1; p.Charging = (bool?)j["charging"] ?? false; break;
            case "media": p.Title = Clean((string?)j["title"], 120); p.Artist = Clean((string?)j["artist"], 120); p.Playing = (bool?)j["playing"] ?? false; break;
            case "clip": if (Allow.Clip) { var x = Clean((string?)j["text"], 100_000); if (x.Length > 0) { if (!DryRun) SetClipboard?.Invoke(x); Say("буфер обмена с телефона: " + Short(x)); } } break;
            case "open": Open((string?)j["url"]); break;
            case "cmd": Do(p, j); return;
            case "found": break;
            case "pframe":
                if (!Allow.Screen) return;
                try { var img = Convert.FromBase64String((string?)j["img"] ?? ""); p.Post("pframe.ok", new JsonObject { ["n"] = (long?)j["n"] ?? 0 }); PhoneScreen?.Invoke(p, img, (int?)j["w"] ?? 0, (int?)j["h"] ?? 0); } catch (FormatException) { }
                return;
            case "frame.ok": if (p.Unacked > 0) p.Unacked--; return;
            case "file.begin": case "file.part": case "file.end": TakeFile(p, t, j); return;
        }
        foreach (var k in new[] { "title", "text", "app", "who", "artist", "say" }) if (j[k] is JsonValue v && v.TryGetValue<string>(out var sv)) j[k] = Clean(sv, 4000);
        Got?.Invoke(p, t, j);
    }

    void Do(Phone p, JsonObject j)
    {
        var d = (string?)j["do"] ?? "";
        bool ok(bool allowed) { if (!allowed) p.Post("ack", new JsonObject { ["do"] = d, ["ok"] = false, ["why"] = "Выключено в N-Island на компьютере" }); return allowed; }
        if (d != "mouse.at" || DryRun) Say((DryRun ? "[проба] " : "") + "команда " + d + (j.Count > 2 && d != "mouse.at" ? " " + j.ToJsonString() : ""));
        switch (d)
        {
            case "media.play": if (ok(Allow.Media)) Win.Key(0xB3); break;
            case "media.next": if (ok(Allow.Media)) Win.Key(0xB0); break;
            case "media.prev": if (ok(Allow.Media)) Win.Key(0xB1); break;
            case "vol.up": if (ok(Allow.Volume)) Win.Key(0xAF); break;
            case "vol.down": if (ok(Allow.Volume)) Win.Key(0xAE); break;
            case "vol.mute": if (ok(Allow.Volume)) Win.Key(0xAD); break;
            case "mouse.move": if (ok(Allow.Input)) Win.Move(Math.Clamp((int?)j["dx"] ?? 0, -3000, 3000), Math.Clamp((int?)j["dy"] ?? 0, -3000, 3000)); break;
            case "mouse.click": if (ok(Allow.Input)) Win.Click((string?)j["b"] == "right"); break;
            case "mouse.scroll": if (ok(Allow.Input)) Win.Wheel(-Math.Clamp((int?)j["dy"] ?? 0, -50, 50) * 40); break;
            case "key": if (ok(Allow.Input)) Win.Named((string?)j["k"] ?? ""); break;
            case "type": if (ok(Allow.Input)) Win.Type(Clean((string?)j["text"], 2000)); break;
            case "lock": if (ok(Allow.Lock)) Win.Lock(); break;
            case "screen.off": if (ok(Allow.Lock)) Win.ScreenOff(); break;
            case "sleep": if (ok(Allow.Power)) Win.Sleep(); break;
            case "shutdown": if (ok(Allow.Power)) Win.Shutdown(false, Math.Clamp((int?)j["sec"] ?? 30, 10, 600)); break;
            case "restart": if (ok(Allow.Power)) Win.Shutdown(true, Math.Clamp((int?)j["sec"] ?? 30, 10, 600)); break;
            case "cancel": if (ok(Allow.Power)) Win.Cancel(); break;
            case "find": if (ok(Allow.Find)) Got?.Invoke(p, "find", j); break;
            case "screen.start": if (ok(Allow.Screen)) { p.Fps = Math.Clamp((int?)j["fps"] ?? 8, 1, 15); p.Width = Math.Clamp((int?)j["w"] ?? 1280, 320, 1920); p.Quality = Math.Clamp((int?)j["q"] ?? 60, 20, 90); if (!p.Streaming) { p.Streaming = true; p.Unacked = 0; _ = Task.Run(() => Stream(p)); } } break;
            case "screen.stop": p.Streaming = false; break;
            case "mouse.at": if (ok(Allow.Input)) Win.At((double?)j["x"] ?? 0.5, (double?)j["y"] ?? 0.5, (string?)j["b"]); break;
            case "clip.get": if (ok(Allow.Clip)) p.Post("clip.got", new JsonObject { ["text"] = Clean(GetClipboard?.Invoke(), 100_000) }); break;
            default: p.Post("ack", new JsonObject { ["do"] = d, ["ok"] = false, ["why"] = "Обновите N-Island на компьютере" }); break;
        }
    }

    void Open(string? url)
    {
        url = Clean(url, 2000).Trim();
        if (!Allow.Open || !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) || !Uri.TryCreate(url, UriKind.Absolute, out _)) return;
        Say("открыть ссылку: " + url);
        if (!DryRun) try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    // ------------------------------------------------------------------ экран компьютера на телефон

    /// <summary>Кадры главного экрана, не больше двух неподтверждённых: медленная сеть не копит очередь.
    /// В режиме проверки (DryRun) вместо рабочего стола — нарисованная проверочная картинка.</summary>
    async Task Stream(Phone p)
    {
        Say($"экран → «{p.Name}», {p.Fps} к/с, до {p.Width} точек");
        long n = 0;
        try
        {
            while (p.Streaming && p.Send != null && !_stop.IsCancellationRequested)
            {
                var t0 = Environment.TickCount64;
                if (p.Unacked < 2)
                {
                    var (jpg, w, h) = DryRun ? Win.Pattern(p.Width, p.Quality, n) : Win.Shot(p.Width, p.Quality);
                    if (jpg.Length > 0 && p.Post("frame", new JsonObject { ["img"] = Convert.ToBase64String(jpg), ["w"] = w, ["h"] = h, ["n"] = n++ })) p.Unacked++;
                }
                var wait = 1000 / Math.Max(1, p.Fps) - (int)(Environment.TickCount64 - t0);
                await Task.Delay(Math.Max(5, wait));
            }
        }
        catch (Exception e) { Say("экран: " + e.Message); }
        p.Streaming = false; Say($"экран → «{p.Name}» остановлен");
    }

    // ------------------------------------------------------------------ файлы

    const long MaxFile = 4L << 30;   // 4 ГБ
    void TakeFile(Phone p, string t, JsonObject j)
    {
        var id = (string?)j["id"] ?? ""; if (id.Length is 0 or > 40) return;
        try
        {
            if (t == "file.begin")
            {
                if (!Allow.Files) { p.Post("file.no", new JsonObject { ["id"] = id, ["why"] = "Выключено в N-Island на компьютере" }); return; }
                long size = (long?)j["size"] ?? -1; if (size < 0 || size > MaxFile || p.Incoming.Count >= 3) { p.Post("file.no", new JsonObject { ["id"] = id }); return; }
                var dir = DryRun ? Path.Combine(_dir, "inbox") : Inbox; Directory.CreateDirectory(dir);
                var path = FreeName(dir, SafeName((string?)j["name"]));
                p.Incoming[id] = (new FileStream(path + ".part", FileMode.CreateNew, FileAccess.Write), path, size, 0);
                p.Post("file.ok", new JsonObject { ["id"] = id, ["got"] = 0 });
            }
            else if (p.Incoming.TryGetValue(id, out var x))
            {
                if (t == "file.part")
                {
                    var b = Convert.FromBase64String((string?)j["data"] ?? "");
                    if (x.got + b.Length > x.size) throw new InvalidDataException("больше заявленного");
                    x.f.Write(b); x.got += b.Length; p.Incoming[id] = x; p.Post("file.ok", new JsonObject { ["id"] = id, ["got"] = x.got });
                }
                else
                {
                    x.f.Dispose(); p.Incoming.Remove(id);
                    if (x.got != x.size) { File.Delete(x.path + ".part"); return; }
                    var dest = File.Exists(x.path) ? FreeName(Path.GetDirectoryName(x.path)!, Path.GetFileName(x.path)) : x.path;
                    File.Move(x.path + ".part", dest);
                    Say($"файл с «{p.Name}»: {dest} ({x.size / 1024.0:0.#} КБ)"); FileSaved?.Invoke(p, dest); p.Post("file.done", new JsonObject { ["id"] = id });
                }
            }
        }
        catch (Exception e) when (e is IOException or FormatException or InvalidDataException or UnauthorizedAccessException)
        {
            if (p.Incoming.Remove(id, out var x)) { x.f.Dispose(); try { File.Delete(x.path + ".part"); } catch { } }
            p.Post("file.no", new JsonObject { ["id"] = id });
        }
    }
    /// <summary>Имя без папок, устройств и запрещённых знаков: «..\..\x» станет «x».</summary>
    public static string SafeName(string? n)
    {
        n = Clean((n ?? "").Replace('\\', '/').Split('/').Last(), 120);
        foreach (var c in Path.GetInvalidFileNameChars().Append(':')) n = n.Replace(c, '_');
        n = n.Trim(' ', '.'); if (n.Length == 0) return "file";
        var stem = Path.GetFileNameWithoutExtension(n).ToUpperInvariant();
        if (n.Length == 0 || stem is "CON" or "PRN" or "AUX" or "NUL" || System.Text.RegularExpressions.Regex.IsMatch(stem, "^(COM|LPT)[0-9]$")) n = "file_" + n;
        return n.Length == 0 ? "file" : n;
    }
    static string FreeName(string dir, string name)
    {
        var p = Path.Combine(dir, name); if (!File.Exists(p) && !File.Exists(p + ".part")) return p;
        for (int i = 2; ; i++) { var q = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}"); if (!File.Exists(q) && !File.Exists(q + ".part")) return q; }
    }
    /// <summary>Отправить файл на телефон кусками по 256 КБ; каждый кусок ждёт подтверждения.</summary>
    public async Task<bool> SendFile(Phone p, string path, IProgress<double>? progress = null)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)); var size = new FileInfo(path).Length;
        var got = System.Threading.Channels.Channel.CreateUnbounded<long>();
        void on(Phone q, string t, JsonObject j) { if (q == p && (string?)j["id"] == id) got.Writer.TryWrite(t == "file.ok" ? (long?)j["got"] ?? 0 : -1); }
        Got += on;
        try
        {
            p.Post("file.begin", new JsonObject { ["id"] = id, ["name"] = Path.GetFileName(path), ["size"] = size });
            if (await Next() != 0) return false;
            await using var f = File.OpenRead(path); var buf = new byte[256 * 1024]; long sent = 0; int k;
            while ((k = await f.ReadAsync(buf)) > 0)
            {
                p.Post("file.part", new JsonObject { ["id"] = id, ["data"] = Convert.ToBase64String(buf, 0, k) }); sent += k;
                if (await Next() != sent) return false; progress?.Report((double)sent / Math.Max(1, size));
            }
            p.Post("file.end", new JsonObject { ["id"] = id }); Say($"файл → «{p.Name}»: {Path.GetFileName(path)}"); return true;
        }
        finally { Got -= on; }
        async Task<long> Next() { using var c = new CancellationTokenSource(30000); try { return await got.Reader.ReadAsync(c.Token); } catch { return -1; } }
    }

    // ------------------------------------------------------------------ состояние компьютера раз в 5 секунд

    async Task Pulse()
    {
        var t = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try { while (await t.WaitForNextTickAsync(_stop.Token)) if (!_on.IsEmpty) Broadcast("status", Status()); } catch { }
    }
    /// <summary>Свежие цифры: загрузка процессора, память, батарея ноутбука. Громкость N-Island может дописать сам.</summary>
    public Func<JsonObject, JsonObject>? AddStatus { get; set; }
    JsonObject Status()
    {
        var j = new JsonObject { ["name"] = Name, ["cpu"] = Win.Cpu(), ["ram"] = Win.Ram() };
        var (bat, ch) = Win.Battery(); if (bat >= 0) { j["battery"] = bat; j["charging"] = ch; }
        return AddStatus?.Invoke(j) ?? j;
    }

    // ------------------------------------------------------------------ ключи

    public sealed record DealResult(byte[] ToPc, byte[] ToPhone, string Code, byte[] Bond);

    /// <summary>То же, что Wire.deal на телефоне: общий секрет, ключи на два направления, код для сверки, секрет пары.</summary>
    public static DealResult Deal(ECDiffieHellman mine, byte[] phonePub, byte[] pcPub, string phoneId, string pcId, byte[] bond)
    {
        using var other = ECDiffieHellman.Create();
        other.ImportSubjectPublicKeyInfo(mine.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(phonePub) ? pcPub : phonePub, out _);
        if (other.KeySize != 256) throw new CryptographicException("не P-256");
        var z = mine.DeriveRawSecretAgreement(other.PublicKey);
        var salt = SHA256.HashData(Concat(Encoding.UTF8.GetBytes("nisland-sync"), [(byte)Version], Encoding.UTF8.GetBytes(phoneId), [0], Encoding.UTF8.GetBytes(pcId), [0], phonePub, pcPub));
        var ikm = Concat(z, bond);
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 96, salt, Encoding.UTF8.GetBytes("nisland keys"));
        var n = ((uint)k[64] << 24 | (uint)k[65] << 16 | (uint)k[66] << 8 | k[67]) % 1_000_000;
        return new(k[..32], k[32..64], n.ToString("D6"), HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, Encoding.UTF8.GetBytes("nisland bond")));
    }
    static byte[] Concat(params byte[][] a) { var o = new byte[a.Sum(x => x.Length)]; int i = 0; foreach (var x in a) { x.CopyTo(o, i); i += x.Length; } return o; }

    /// <summary>Шифр одного направления. Номер кадра в nonce растёт; повтор или подделка — null.</summary>
    public sealed class Box(byte[] outKey, byte[] inKey, byte outTag, byte inTag)
    {
        readonly AesGcm _o = new(outKey, 16), _i = new(inKey, 16);
        long _sent, _seen = -1;
        public byte[] Seal(byte[] plain)
        {
            var f = new byte[12 + plain.Length + 16]; f[0] = outTag; var n = _sent++;
            for (int i = 0; i < 8; i++) f[4 + i] = (byte)(n >> (56 - 8 * i));
            _o.Encrypt(f.AsSpan(0, 12), plain, f.AsSpan(12, plain.Length), f.AsSpan(12 + plain.Length, 16));
            return f;
        }
        public byte[]? Open(byte[] f)
        {
            if (f.Length < 28 || f[0] != inTag) return null;
            long n = 0; for (int i = 0; i < 8; i++) n = n << 8 | f[4 + i];
            if (n <= _seen) return null;
            var p = new byte[f.Length - 28];
            try { _i.Decrypt(f.AsSpan(0, 12), f.AsSpan(12, p.Length), f.AsSpan(f.Length - 16), p); } catch (CryptographicException) { return null; }
            _seen = n; return p;
        }
    }

    static byte[] Read(Stream s)
    {
        var h = new byte[4]; s.ReadExactly(h);
        int n = h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3];
        if (n < 1 || n > Max) throw new InvalidDataException("кадр " + n);
        var b = new byte[n]; s.ReadExactly(b); return b;
    }
    static void Write(Stream s, byte[] b)
    {
        var f = new byte[4 + b.Length]; f[0] = (byte)(b.Length >> 24); f[1] = (byte)(b.Length >> 16); f[2] = (byte)(b.Length >> 8); f[3] = (byte)b.Length; b.CopyTo(f, 4);
        s.Write(f); s.Flush();
    }

    // знакомые телефоны: «id → имя и секрет пары». Файл в папке пользователя.
    Dictionary<string, (string name, byte[]? bond)> Bonds()
    {
        var d = new Dictionary<string, (string, byte[]?)>();
        try { if (JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "phones.json"))) is JsonObject o) foreach (var (k, v) in o) d[k] = ((string?)v?["name"] ?? "", Convert.FromBase64String((string?)v?["bond"] ?? "")); } catch { }
        return d;
    }
    void SaveBonds(Dictionary<string, (string name, byte[]? bond)> d)
    {
        var o = new JsonObject(); foreach (var (k, v) in d) o[k] = new JsonObject { ["name"] = v.name, ["bond"] = Convert.ToBase64String(v.bond ?? []) };
        var f = Path.Combine(_dir, "phones.json"); File.WriteAllText(f + ".new", o.ToJsonString()); File.Move(f + ".new", f, true);
    }

    /// <summary>Убрать невидимые знаки подмены (направление письма, нулевая ширина, управляющие коды) и обрезать. Так же, как link.rs на телефоне.</summary>
    public static string Clean(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder(Math.Min(s.Length, max)); int nl = 0;
        foreach (var r in s.EnumerateRunes())
        {
            if (b.Length >= max) break;
            int c = r.Value == 0x0D ? 0x0A : r.Value;
            if (c < 0x20 && c != 0x0A && c != 0x09 || c >= 0x7F && c <= 0x9F || c >= 0x200B && c <= 0x200F || c >= 0x202A && c <= 0x202E || c >= 0x2060 && c <= 0x2069 || c == 0x061C || c == 0xFEFF || c >= 0xFFF9 && c <= 0xFFFB || c == 0x180E) continue;
            if (c == 0x0A) { if (++nl > 2) continue; } else nl = 0;
            b.Append(char.ConvertFromUtf32(c));
        }
        return b.ToString();
    }
    static string Short(string s) => s.Length > 60 ? s[..60] + "…" : s.Replace('\n', ' ');

    // ------------------------------------------------------------------ Windows

    /// <summary>Действия на компьютере. При DryRun не вызываются: команды только пишутся в журнал.</summary>
    internal static class Win
    {
        internal static bool Dry;
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public int data; public uint flags, time; public nint extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; }
        [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MOUSEINPUT m; [FieldOffset(0)] public KEYBDINPUT k; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern bool PostMessage(nint h, uint m, nint w, nint l);
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)] struct MEM { public uint len, load; public ulong total, free, tp, fp, tv, fv, ext; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEM m);
        [StructLayout(LayoutKind.Sequential)] struct POWER { public byte ac, flag, percent, saver; public uint life, full; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out POWER p);

        static void Send(params INPUT[] i) { if (!Dry) SendInput((uint)i.Length, i, Marshal.SizeOf<INPUT>()); }
        static INPUT K(ushort vk, bool up, ushort scan = 0, uint extra = 0) => new() { type = 1, u = new U { k = new KEYBDINPUT { vk = vk, scan = scan, flags = (up ? 2u : 0u) | extra } } };
        static INPUT M(uint flags, int dx = 0, int dy = 0, int data = 0) => new() { type = 0, u = new U { m = new MOUSEINPUT { dx = dx, dy = dy, data = data, flags = flags } } };

        public static void Key(ushort vk) => Send(K(vk, false), K(vk, true));
        public static void Move(int dx, int dy) => Send(M(0x0001, dx, dy));
        public static void Click(bool right) => Send(M(right ? 0x0008u : 0x0002u), M(right ? 0x0010u : 0x0004u));
        public static void Wheel(int d) => Send(M(0x0800, data: d));
        public static void Type(string s) { var l = new List<INPUT>(); foreach (var ch in s) { if (ch == '\n') { l.Add(K(0x0D, false)); l.Add(K(0x0D, true)); continue; } l.Add(K(0, false, ch, 4)); l.Add(K(0, true, ch, 4)); } if (l.Count > 0) Send([.. l]); }
        static readonly Dictionary<string, ushort[]> Keys = new()
        {
            ["esc"] = [0x1B], ["left"] = [0x25], ["up"] = [0x26], ["right"] = [0x27], ["down"] = [0x28], ["enter"] = [0x0D], ["space"] = [0x20], ["tab"] = [0x09],
            ["backspace"] = [0x08], ["f5"] = [0x74], ["win"] = [0x5B], ["alt+tab"] = [0x12, 0x09], ["win+d"] = [0x5B, 0x44], ["pageup"] = [0x21], ["pagedown"] = [0x22],
        };
        public static void Named(string k)
        {
            if (!Keys.TryGetValue(k, out var v)) return;
            var l = new List<INPUT>(); foreach (var x in v) l.Add(K(x, false)); for (int i = v.Length - 1; i >= 0; i--) l.Add(K(v[i], true)); Send([.. l]);
        }
        /// <summary>Курсор в точку главного экрана (x, y — доли 0…1), при <paramref name="b"/> — щелчок там.</summary>
        public static void At(double x, double y, string? b)
        {
            int ax = (int)(Math.Clamp(x, 0, 1) * 65535), ay = (int)(Math.Clamp(y, 0, 1) * 65535);
            var l = new List<INPUT> { M(0x8001, ax, ay) };
            if (b == "left" || b == "right") { var r = b == "right"; l.Add(M(r ? 0x0008u : 0x0002u)); l.Add(M(r ? 0x0010u : 0x0004u)); }
            Send([.. l]);
        }
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        static ImageCodecInfo? _jpeg;
        static byte[] Jpeg(Bitmap b, int q)
        {
            _jpeg ??= ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
            using var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)q);
            using var m = new MemoryStream(); b.Save(m, _jpeg, ps); return m.ToArray();
        }
        /// <summary>Снимок главного экрана, уменьшенный до ширины <paramref name="maxW"/>.</summary>
        public static (byte[], int, int) Shot(int maxW, int q)
        {
            int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1); if (sw <= 0 || sh <= 0) return ([], 0, 0);
            using var full = new Bitmap(sw, sh, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(full)) g.CopyFromScreen(0, 0, 0, 0, new Size(sw, sh));
            if (sw <= maxW) return (Jpeg(full, q), sw, sh);
            int w = maxW, h = (int)((long)sh * maxW / sw);
            using var small = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(full, 0, 0, w, h); }
            return (Jpeg(small, q), w, h);
        }
        /// <summary>Проверочная картинка вместо рабочего стола: полосы, номер кадра и время.</summary>
        public static (byte[], int, int) Pattern(int maxW, int q, long n)
        {
            int w = Math.Min(maxW, 1280), h = w * 9 / 16;
            using var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(28, 44, 78), Color.FromArgb(12, 14, 22), 35f); g.FillRectangle(bg, 0, 0, w, h);
                var cols = new[] { Color.FromArgb(255, 69, 58), Color.FromArgb(255, 159, 10), Color.FromArgb(255, 214, 10), Color.FromArgb(48, 209, 88), Color.FromArgb(10, 132, 255), Color.FromArgb(191, 90, 242) };
                for (int i = 0; i < cols.Length; i++) { using var br = new SolidBrush(cols[i]); g.FillRectangle(br, w / 10 + i * w * 8 / 60, h * 5 / 8, w * 8 / 60 - 6, h / 10); }
                var x = (int)(n * 9 % (w - 80)); using (var dot = new SolidBrush(Color.White)) g.FillEllipse(dot, 40 + x, h / 2 - 20, 40, 40);
                using var f = new Font("Segoe UI", h / 14f, FontStyle.Bold); using var f2 = new Font("Segoe UI", h / 28f);
                g.DrawString("N-Island · экран компьютера", f, Brushes.White, w / 10f, h / 8f);
                g.DrawString($"проверочная картинка · кадр {n} · {DateTime.Now:HH:mm:ss}", f2, Brushes.Gainsboro, w / 10f, h / 8f + h / 9f);
            }
            return (Jpeg(b, q), w, h);
        }
        public static void Lock() { if (!Dry) LockWorkStation(); }
        public static void ScreenOff() { if (!Dry) PostMessage(0xFFFF, 0x0112, 0xF170, 2); }
        public static void Sleep() { if (!Dry) SetSuspendState(false, false, false); }
        public static void Shutdown(bool restart, int sec) { if (!Dry) Run("shutdown.exe", $"{(restart ? "/r" : "/s")} /t {sec} /c \"N-Island: команда с телефона. Отменить — shutdown /a\""); }
        public static void Cancel() { if (!Dry) Run("shutdown.exe", "/a"); }
        static void Run(string f, string a) { try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, f), a) { CreateNoWindow = true, UseShellExecute = false }); } catch { } }

        static long _idle, _all;
        public static int Cpu()
        {
            if (!GetSystemTimes(out var i, out var k, out var u)) return -1;
            long all = k + u, di = i - _idle, da = all - _all; _idle = i; _all = all;
            return da <= 0 ? 0 : (int)Math.Clamp(100 - di * 100 / da, 0, 100);
        }
        public static int Ram() { var m = new MEM { len = (uint)Marshal.SizeOf<MEM>() }; return GlobalMemoryStatusEx(ref m) ? (int)m.load : -1; }
        public static (int, bool) Battery() => GetSystemPowerStatus(out var p) && p.flag != 128 && p.percent <= 100 ? (p.percent, p.ac == 1) : (-1, false);
    }

    /// <summary>Сразу и для Win: DryRun выключает все действия на компьютере.</summary>
    public PhoneLink Dry(bool on) { DryRun = on; Win.Dry = on; return this; }
}

/// <summary>Окно с экраном телефона: держит пропорции, закрывается само, когда телефон перестаёт показывать.</summary>
public sealed class PhoneScreenWindow : System.Windows.Forms.Form
{
    /// <summary>Перевод надписей окна: программа подставляет свой (в N-Island — I18n.T).</summary>
    public static Func<string, string> Tr { get; set; } = s => s;
    Image? _img; readonly System.Windows.Forms.Timer _idle = new() { Interval = 4000 }; long _last; readonly string _phone;
    public PhoneScreenWindow(string phone)
    {
        _phone = phone; Text = Tr("Экран телефона") + " — " + phone; BackColor = Color.Black; DoubleBuffered = true; ClientSize = new Size(380, 800); StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
        _idle.Tick += (_, _) => { var t = Tr("Экран телефона") + " — " + (Environment.TickCount64 - _last > 6000 ? Tr("нет новых кадров") : _phone); if (Text != t) Text = t; }; _idle.Start();
    }
    /// <summary>Показать кадр. Можно звать из любого потока.</summary>
    public void Show(byte[] jpeg)
    {
        if (IsDisposed) return;
        Image img; try { img = Image.FromStream(new MemoryStream(jpeg)); } catch { return; }
        BeginInvoke(() => { var old = _img; _img = img; old?.Dispose(); _last = Environment.TickCount64; Invalidate(); });
    }
    protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
    {
        if (_img == null) return;
        float k = Math.Min((float)ClientSize.Width / _img.Width, (float)ClientSize.Height / _img.Height); float w = _img.Width * k, h = _img.Height * k;
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; e.Graphics.DrawImage(_img, (ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d) { _idle.Dispose(); _img?.Dispose(); } base.Dispose(d); }
}
