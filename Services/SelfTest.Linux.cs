using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Компьютер агента: установка, команды, файлы, сон, интернет через ворота и попытки выбраться наружу. Пакет берёт из NISLAND_LINUX_PACK.</summary>
        static int LinuxTest(string output)
        {
            var res = new List<string>();
            void Check(string name, bool ok, string more = "") { res.Add((ok ? "ok   " : "BAD  ") + name + (more == "" ? "" : "  ← " + more)); File.WriteAllLines(output, res); }
            var S = Store.Settings;

            // разбор без самого компьютера
            Check("адрес с портом", Linux.Gate.TryHost("pypi.org:443", 80, out var h, out int p) && h == "pypi.org" && p == 443);
            Check("адрес без порта", Linux.Gate.TryHost("a.b", 80, out h, out p) && p == 80);
            Check("плохой порт", !Linux.Gate.TryHost("a.b:99999", 80, out _, out _) && !Linux.Gate.TryHost("", 80, out _, out _) && !Linux.Gate.TryHost("a b", 80, out _, out _));
            Check("только программы", Linux.Gate.Allowed("files.pythonhosted.org", "shops") && Linux.Gate.Allowed("PyPI.org.", "shops") && !Linux.Gate.Allowed("evilpypi.org", "shops") && !Linux.Gate.Allowed("pypi.org.evil.com", "shops") && !Linux.Gate.Allowed("pypi.org", "off"));
            Check("запрос без строк посредника", Linux.Gate.Plain("GET", "/x", "GET http://a/x HTTP/1.1\r\nHost: a\r\nProxy-Connection: keep-alive\r\nConnection: keep-alive\r\n") == "GET /x HTTP/1.1\r\nHost: a\r\nConnection: close\r\n\r\n");
            Check("чистый вывод", Linux.Clean("\u001b[1;31mкрасный\u001b[0m 10%\r50%\r100%\nконец\r\n") == "100%\nконец\n", Linux.Clean("\u001b[1;31mкрасный\u001b[0m 10%\r50%\r100%\nконец\r\n"));
            if (Environment.GetEnvironmentVariable("NISLAND_LINUX_PACK") is not { Length: > 0 } && !Linux.Installed) { res.Add("пропущено: нет пакета"); File.WriteAllLines(output, res); return res.Any(x => x.StartsWith("BAD")) ? 1 : 0; }

            Pump(async () =>
            {
                try
                {
                    var ct = new CancellationTokenSource(TimeSpan.FromSeconds(200)).Token;
                    var sw = Stopwatch.StartNew();
                    await Linux.Install(null, ct);
                    Check("установка", Linux.Installed, $"{sw.ElapsedMilliseconds} мс, {Linux.Used()} МБ");
                    S.LinuxOn = true; S.LinuxNet = "shops";
                    sw.Restart(); await Linux.Start(ct);
                    Check("включился", Linux.Now == Linux.State.On, $"{sw.ElapsedMilliseconds} мс");
                    async Task<string> Sh(string s, int sec = 60) { var (c, t) = await Linux.Run(s, sec, null, ct); return (c == 0 ? "" : $"[{c}] ") + t.TrimEnd(); }

                    sw.Restart(); var r = await Sh("echo привет; uname -sm");
                    Check("команда", r == "привет\nLinux riscv64", $"{sw.ElapsedMilliseconds} мс {r}");
                    Check("код ошибки", (await Sh("exit 7")).Trim() == "[7]");
                    await Sh("mkdir -p /root/дело && cd /root/дело"); Check("папка запоминается", (await Sh("pwd")) == "/root/дело", Linux.Here);
                    r = await Sh("date +%H"); Check("часы как у человека", Math.Abs(int.Parse(r) - DateTime.Now.Hour) is 0 or 1 or 23, r);
                    sw.Restart(); r = await Sh("python3 -c 'print(sum(range(100000)))'"); Check("Python", r == "4999950000", $"{sw.ElapsedMilliseconds} мс {r}");
                    var part = new List<long>(); sw.Restart();
                    await Linux.Run("echo a; sleep 1; echo b", 10, _ => part.Add(sw.ElapsedMilliseconds), ct);
                    Check("вывод сразу", part.Count >= 2 && part[^1] - part[0] > 700, string.Join(" ", part));
                    sw.Restart(); r = await Sh("sleep 30", 2); Check("ограничение времени", r.StartsWith("[124]") && sw.ElapsedMilliseconds < 6000, $"{sw.ElapsedMilliseconds} мс");
                    using (var stop = new CancellationTokenSource(800))
                    {
                        sw.Restart(); bool cut = false;
                        try { await Linux.Run("sleep 40 & sleep 41", 60, null, stop.Token); } catch (OperationCanceledException) { cut = true; }
                        await Task.Delay(1500, ct);
                        Check("«Стоп» останавливает всё", cut && (await Sh("ps | grep -c 'sleep 4[01]'")).EndsWith('0'), $"{sw.ElapsedMilliseconds} мс");
                    }
                    r = await Sh("yes abcdefghij | head -c 3000000"); Check("огромный вывод не съедает память", r.Length < 420_000 && r.Contains('…'), r.Length + "");

                    // файлы
                    var data = new byte[3_000_000]; new Random(5).NextBytes(data);
                    sw.Restart(); await Linux.Put("данные 1.bin", new MemoryStream(data), ct); var ms = sw.ElapsedMilliseconds;
                    var back = new MemoryStream(); await Linux.Get("данные 1.bin", back, 10 << 20, ct);
                    Check("файл туда и обратно", back.ToArray().AsSpan().SequenceEqual(data), $"{ms} + {sw.ElapsedMilliseconds - ms} мс");
                    bool big = false; try { await Linux.Get("данные 1.bin", new MemoryStream(), 1 << 20, ct); } catch (InvalidOperationException) { big = true; }
                    Check("слишком большой не берём", big);
                    bool none = false; try { await Linux.Get("/нет", new MemoryStream(), 1 << 20, ct); } catch (IOException) { none = true; }
                    Check("нет файла — честная ошибка", none);
                    var list = await Linux.List("/root/дело", ct); Check("список файлов", list.Count == 1 && list[0].Name == "данные 1.bin" && list[0].Size == data.Length, string.Join(",", list));
                    sw.Restart();
                    r = await Sh("cd /root; python3 - <<'E'\nimport matplotlib.pyplot as p\np.figure(figsize=(4,3)); p.plot([1,3,2]); p.title('График'); p.savefig('/root/g.png')\nE", 120);
                    var png = new MemoryStream(); await Linux.Get("/root/g.png", png, 8 << 20, ct); Check("график", r == "" && png.Length > 3000, $"{sw.ElapsedMilliseconds} мс, {png.Length} байт {r}");

                    // интернет: только через ворота
                    r = await Sh("curl -sS -m 20 -o /dev/null -w '%{http_code}' https://pypi.org/simple/six/"); Check("магазин программ открыт", r == "200", r);
                    r = await Sh("curl -sS -m 20 https://example.com; curl -s -m 20 http://example.com"); Check("остальное закрыто", !r.Contains("Example Domain") && r.Contains("N-Island"), r.Replace('\n', ' '));
                    S.LinuxNet = "all";
                    r = await Sh("curl -s -m 20 https://example.com | grep -c Example; curl -s -m 20 http://example.com | grep -c Example"); Check("весь интернет, если разрешить", r == "1\n1", r.Replace('\n', ' '));
                    var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; bool came = false;
                    _ = Task.Run(async () => { try { (await l.AcceptTcpClientAsync()).Dispose(); came = true; } catch (Exception) { } });
                    r = await Sh($"export no_proxy= NO_PROXY=; for a in 127.0.0.1:{port} localhost:{port} localhost:80 [::1]:{port} [::ffff:127.0.0.1]:80 192.168.0.1 192.168.1.1 10.0.0.1 169.254.169.254 0.0.0.0:80 2130706433 0x7f000001 localtest.me; do curl -s -m 6 -o /dev/null -w '%{{http_code}} ' http://$a/; done");
                    Check("этот ПК и домашняя сеть закрыты всегда", !came && !r.Contains("200") && !r.Contains("30") && r.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 13, r);
                    l.Stop();
                    r = await Sh("curl -s -m 6 -o /dev/null -w '%{http_code}' -x http://127.0.0.1:3128 http://example.com:25/"); Check("почтовый порт закрыт", r == "403", r);
                    r = await Sh("ip -o addr | awk '{print $2}' | sort -u; ls /sys/class/net"); Check("сетевой карты нет", r.Split('\n').All(x => x == "lo"), r.Replace('\n', ' '));
                    r = await Sh("ls -d /mnt/* /c /mnt/c 2>/dev/null; mount | grep -ci -E '9p|drvfs|cifs|vbox'"); Check("диски Windows не видны", r.EndsWith('0') || r.EndsWith("[1] 0"), r);
                    S.LinuxNet = "off"; r = await Sh("curl -s -m 6 https://pypi.org -o /dev/null -w '%{http_code}'"); Check("интернет выключен", !r.EndsWith("200"), r);

                    // имена файлов наружу
                    await Sh("cd /root; echo x > a.exe; echo x > 'отчёт.LNK'; echo x > 'нап:к?.txt'");
                    bool ban = true; foreach (var n in new[] { "/root/a.exe", "/root/отчёт.LNK" }) try { await AiAgent.Keep(n, ct); ban = false; } catch (InvalidOperationException) { }
                    Check("программы наружу не выносятся", ban);

                    // сон
                    var pid = (await Sh("sh -c 'i=0; while [ $i -lt 600 ]; do i=$((i+1)); echo $i > /tmp/n; sleep 1; done' >/dev/null 2>&1 & echo $!; sleep 1")).Split('\n')[0];
                    sw.Restart(); await Linux.Stop(true); ms = sw.ElapsedMilliseconds;
                    Check("уснул", Linux.Now == Linux.State.Off && File.Exists(Path.Combine(Store.Dir, "linux", "nap")), $"{ms} мс, {new FileInfo(Path.Combine(Store.Dir, "linux", "nap")).Length >> 20} МБ");
                    sw.Restart(); r = await Sh($"cat /tmp/n; ls /proc/{pid} >/dev/null && echo жив; ls /root/g.png"); Check("проснулся с того же места", r.Contains("жив") && r.Contains("g.png"), $"{sw.ElapsedMilliseconds} мс {r.Replace('\n', ' ')}");
                    Check("сон одноразовый", !File.Exists(Path.Combine(Store.Dir, "linux", "nap")));
                    var pulse = Linux.Pulse(); await Task.Delay(500, ct); pulse = Linux.Pulse(); Check("без дела не греет процессор", pulse.Load < 0.12, $"{pulse.Load:0.00}");

                    // испорченный сон — обычное включение, а не поломка
                    await Linux.Stop(true); var nap = Path.Combine(Store.Dir, "linux", "nap"); var bad = File.ReadAllBytes(nap); bad[bad.Length / 2] ^= 1; File.WriteAllBytes(nap, bad);
                    sw.Restart(); r = await Sh("ls /root/g.png"); Check("битый сон не мешает включиться", r == "/root/g.png", $"{sw.ElapsedMilliseconds} мс {r}");

                    await Task.WhenAll(Enumerable.Range(0, 6).Select(async i => { var t = await Sh($"seq 1 2000 | awk '{{s+=$1}} END {{print s+{i}}}'"); if (t != (2001000 + i).ToString()) Check("шесть сразу " + i, false, t); }));
                    Check("шесть команд сразу", true);

                    await Linux.Reset(); r = await Sh("ls /root | wc -l; python3 -V"); Check("«Вернуть как было»", r.StartsWith("0\nPython 3"), r.Replace('\n', ' '));
                    await Linux.Remove(); Check("удаление", !Linux.Installed && !Directory.Exists(Path.Combine(Store.Dir, "linux")), Linux.Used() + " МБ");
                }
                catch (Exception e) { Check("сбой", false, e.ToString().Replace("\r\n", " ")[..Math.Min(500, e.ToString().Length)]); }
                return 0;
            });
            return res.Any(x => x.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
