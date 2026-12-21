using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Link;

namespace NIsland.Services;

/// <summary>Проверка защиты связи с телефоном (только этот ПК, 127.0.0.1, режим пробы):
/// чужое устройство в сети не может завалить экран окнами с кодом.</summary>
static class PhoneTest
{
    public static async Task<int> Run(string outPath)
    {
        var log = new List<string>(); int fail = 0;
        void Check(string what, bool ok) { log.Add((ok ? "OK   " : "FAIL ") + what); if (!ok) fail++; }
        var dir = Path.Combine(Path.GetTempPath(), "nisland-phonetest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        int asks = 0;
        using var link = new PhoneLink(dir) { DryRun = true, Name = "test" };
        link.AskCode = async (_, _) => { Interlocked.Increment(ref asks); await Task.Delay(2500); return false; };
        try
        {
            link.Start(IPAddress.Loopback);

            // два «новых телефона» почти одновременно: окно с кодом должно быть одно
            var a = Hello(); await Task.Delay(400); var b = Hello();
            var rb = await b; Check($"второй запрос во время первого отклонён без окна (окон: {asks})", rb == "closed" && asks == 1);
            var ra = await a; Check("первый запрос дошёл до окна и получил отказ", ra == "closed" && asks == 1);
            // сразу после отказа с того же адреса — пауза, окна нет
            var rc = await Hello(); Check($"после отказа новый запрос не показывает окно (окон: {asks})", rc == "closed" && asks == 1);

            // много пустых соединений не мешают
            var idle = new List<TcpClient>();
            for (int i = 0; i < 12; i++) { var t = new TcpClient(); await t.ConnectAsync(IPAddress.Loopback, PhoneLink.Port); idle.Add(t); }
            await Task.Delay(300);
            int dropped = 0; foreach (var t in idle) { try { t.Client.ReceiveTimeout = 400; if (t.Client.Receive(new byte[1]) == 0) dropped++; } catch (SocketException) { } }
            Check($"лишние пустые соединения сверх {PhoneLink.MaxPending} закрыты сразу (закрыто {dropped} из 12)", dropped >= 12 - PhoneLink.MaxPending);
            foreach (var t in idle) t.Dispose();

            Check("имя файла без папок", PhoneLink.SafeName(@"..\..\Windows\evil.exe") == "evil.exe" && PhoneLink.SafeName("CON.txt").StartsWith("file_") && PhoneLink.SafeName("a:b") == "a_b");
            Check("чужая сеть не своя", !PhoneLink.Local(IPAddress.Parse("8.8.8.8")) && PhoneLink.Local(IPAddress.Parse("192.168.1.5")));
        }
        catch (Exception e) { Check("исключение: " + e.Message, false); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        log.Add($"FAIL={fail}");
        File.WriteAllLines(outPath, log);
        return fail == 0 ? 0 : 3;
    }

    /// <summary>Подключиться как новый телефон. Ответ: "closed", когда ПК ответил и закрыл соединение.</summary>
    static async Task<string> Hello()
    {
        using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, PhoneLink.Port);
        var s = c.GetStream(); s.ReadTimeout = 10000;
        using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var hi = new JsonObject { ["t"] = "hi", ["v"] = PhoneLink.Version, ["id"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), ["name"] = "чужой", ["pub"] = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()), ["pair"] = true };
        var b = Encoding.UTF8.GetBytes(hi.ToJsonString());
        s.Write([(byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length]); s.Write(b);
        try
        {
            // кадры ПК: «hi», затем зашифрованное «no»; ответ клиента не нужен — ПК должен закрыть соединение сам
            var buf = new byte[65536];
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await s.ReadAsync(buf, cts.Token) > 0) { }
            return "closed";
        }
        catch (Exception e) { return "error " + e.GetType().Name; }
    }
}
