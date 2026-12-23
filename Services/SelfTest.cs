using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Самопроверка без интерфейса: NIsland.exe --selftest lyrics &lt;вход&gt; &lt;выход&gt;.
    /// Настройки и данные не читаются и не пишутся (Store.UseDefaults), кеш текстов выключен.
    /// Строка входа: «название|исполнитель|альбом|длительность, с|1 — из браузера».
    /// </summary>
    internal static partial class SelfTest
    {
        public static int Run(string[] args)
        {
            Store.UseDefaults();
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            try
            {
                return args[1] switch
                {
                    "lyrics" => Task.Run(() => Lyrics(args[2], args[3])).GetAwaiter().GetResult(),
                    "hub" => Task.Run(() => { args2 = args.Length > 3 ? args[3].Split(',') : null; return Hub(args[2]); }).GetAwaiter().GetResult(),
                    "dedupe" => DedupeTest(args[2]),
                    "net" => Task.Run(() => NetTest(args[2])).GetAwaiter().GetResult(),
                    "audio" => AudioTest(args[2]),
                    "osint2" => Task.Run(() => Osint2Test(args[2])).GetAwaiter().GetResult(),
                    "tgbot" => TgBotTest.Run(args[2], args.Length > 3 && int.TryParse(args[3], out var part) ? part : 0),
                    "rec" => Task.Run(() => RecTest(args[2])).GetAwaiter().GetResult(),
                    "viz" => VizBench(args[2]),
                    "scenes" => Scenes(args[2]),
                    "sync" => Task.Run(() => SyncTest(args[2])).GetAwaiter().GetResult(),
                    "mix" => Task.Run(() => MixTest(args[2])).GetAwaiter().GetResult(),
                    "chat" => ChatTest(args[2]),
                    "slip" => SlipTest(args[2]),
                    "voice" => VoiceTest(args[2]),
                    "tongue" => TongueTest(args[2]),
                    "marks" => MarksTest(args[2]),
                    "press" => PressTest(args[2]),
                    "rooms" => RoomsTest(args[2]),
                    "lore" => LoreTest(args[2]), "lorewin" => LoreWindow(args[2]), "draw" => DrawTest(args[2]), "sense" => SenseTest(args[2]), "crowd" => CrowdTest(args[2]), "guard" => GuardTest(args[2]), "matrix" => MatrixTest(args[2]), "apps" => AppsTest(args[2]), "crowdwin" => CrowdWindow(args[2]),
                    "home" => HomeTest(args[2]),
                    "eyes" => EyesTest(args[2]),
                    "call" => CallTest(args[2]),
                    "free" => FreeTest(args[2]),
                    "api" => ApiTest(args[2]),
                    "money" => MoneyTest(args[2]),
                    "coach" => CoachTest(args[2]),
                    "linux" => LinuxTest(args[2]),
                    "find" => FindTest(args[2]),
                    "plugins" => PluginsTest(args[2]),
                    "model" => ModelTest(args[2]),
                    "swift" => SwiftTest(args[2]),
                    "fonts" or "fonts-all" => FontsTest(args[1] == "fonts-all", args[2]),
                    "when" => WhenTest(args[2]),
                    "rust" => RustTest(args[2]),
                    "sound" => SoundTest(args[2]),
                    "mascot" => MascotSheet(args[2]),
                    "icon" => MascotForIcon(args[2]),
                    "acts" => MascotFilm(args[2]),
                    "pet" => PetLife(args[2]),
                    "elev" => ElevBench(args[2]),
                    "safety" => SafetyTest(args[2]),
                    "update" => Task.Run(() => UpdateTest(args[2])).GetAwaiter().GetResult(),
                    "lite" => Task.Run(() => LiteTest(args[2], args.Skip(3).ToArray())).GetAwaiter().GetResult(),
                    "eq" => Task.Run(() => EqTest(args[2])).GetAwaiter().GetResult(),
                    "custom" => Task.Run(() => CustomTest(args[2])).GetAwaiter().GetResult(),
                    "mcp" => McpTest.Run(args[2]),
                    "fields" => FieldsTest(args[2]),
                    "controls" => ControlsTest(args[2]),
                    "health" => Task.Run(() => HealthTest(args[2])).GetAwaiter().GetResult(),
                    "agents" => Task.Run(() => AgentsTest(args[2])).GetAwaiter().GetResult(),
                    "weather" => Task.Run(() => WeatherTest(args[2])).GetAwaiter().GetResult(),
                    "parse" => Task.Run(() => ParseTest(args[2])).GetAwaiter().GetResult(),
                    "osint" => Task.Run(() => OsintTest(args[2])).GetAwaiter().GetResult(),
                    "wifi2" => Task.Run(() => Wifi2Test(args[2])).GetAwaiter().GetResult(),
                    _ => 2,
                };
            }
            catch (Exception e) { File.WriteAllText(args[^1], e.ToString()); return 1; }
        }

        /// <summary>Новые инструменты сети — только чтение: ничего не переключает и не чинит.</summary>
        static async Task<int> Wifi2Test(string output)
        {
            var sb = new StringBuilder();
            async Task T(string name, Func<Task<string>> f)
            {
                var sw = Stopwatch.StartNew();
                try { sb.AppendLine($"== {name} ({sw.ElapsedMilliseconds} ms)\n" + await f()); }
                catch (Exception e) { sb.AppendLine($"== {name} FAIL {e.GetType().Name}: {e.Message}"); }
            }
            await T("adapter", () => Task.FromResult(string.Join("\n", WifiTools2.AdapterInfo().Select(r => r.K + ": " + r.V))));
            await T("hotspot", () => Task.FromResult(WifiTools2.HotspotState() is { } h ? $"включена: {h.On}, подключено {h.Clients}/{h.Max}, пароль: {h.Pass.Length} знаков" : "null"));
            await T("link", async () => { var l = await WifiTools.Current(); return l == null ? "нет, скрыто: " + WifiTools.Denied : $"{l.Band} канал {l.Channel} ширина {l.Width} {l.Standard} {l.Security} {l.Rssi} dBm"; });
            await T("nearby", async () => string.Join("\n", (await WifiTools.Nearby()).Select(a => $"{a.Band} {a.Channel} {a.Width} МГц {a.Standard} {a.Security} wps={a.Wps} устройств {a.Stations} занят {a.Busy}% {a.Rssi}")));
            await T("encoding", () => Task.FromResult(string.Join(" · ", Maint.PowerPlans().Select(p => p.Name))));
            await T("wifi info", Maint.WifiInfo);
            await T("audit", async () => string.Join("\n", (await WinSafety.Audit()).Select(a => a.Level + " " + a.Title)));
            await T("profiles", async () => { var l = await WifiTools.Profiles(); var p = await Task.WhenAll(l.Select(WifiTools.Profile)); return $"сетей {l.Count}, с паролем {p.Count(x => x?.Password != null)}, открытых {p.Count(x => x?.Open == true)}, прочитано {p.Count(x => x != null)}"; });
            await T("journal", async () => { var j = await WifiTools.Journal(14); return $"{j.Count}\n" + string.Join("\n", j.GroupBy(x => x.Kind + ": " + x.Reason).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Count() + " × " + g.Key)); });
            await T("dns", async () => string.Join("\n", (await WifiTools2.DnsBenchmark()).Select(d => $"{d.Name} {d.Ip} {d.Ms:0}")));
            await T("trace", async () => string.Join("\n", (await WifiTools2.Trace("google.com")).Select(h => $"{h.Hop} {h.Ip} {h.Host} {h.Ms:0}")));
            await T("regions", async () => string.Join("\n", await Task.WhenAll(WifiTools2.Regions.Select(async r => r.Name + " " + (await WifiTools2.TcpMs(r.Host)).ToString("0")))));
            await T("security", async () => string.Join("\n", WifiTools2.Security(await WifiTools.Nearby()).Select(x => x.Level + " " + x.Title)));
            await T("stability10s", async () => { var r = await WifiTools2.Stability(10, null); return $"{r.Verdict} avg={r.Avg:0} jit={r.Jitter:0} lost={r.Lost}"; });
            await T("password", () => Task.FromResult(WifiTools2.StrongPassword() + " " + WifiTools2.Strength(WifiTools2.StrongPassword()) + " / 12345678 " + WifiTools2.Strength("12345678")));
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        static async Task<int> WeatherTest(string output)
        {
            Store.Settings.WeatherCity = "Mykolaiv";
            var w = await WeatherService.Get(true);
            var sb = new StringBuilder();
            if (w == null) sb.AppendLine("null: " + WeatherService.LastError);
            else
            {
                sb.AppendLine($"{w.City} {w.Temp}° feels {w.Feels} dew {w.DewPoint} vis {w.Visibility} cloud {w.Cloud} aqi {w.Aqi}");
                sb.AppendLine("pollen: " + string.Join(", ", w.Pollen.Select(p => p.Key + "=" + p.Value)) + " → " + WeatherService.PollenText(w));
                sb.AppendLine("gusts/day: " + string.Join(" ", w.DayGust) + " precip: " + string.Join(" ", w.DayPrecip));
                sb.AppendLine("moon: " + WeatherService.Moon(DateTime.Now));
                sb.AppendLine("tomorrow: " + WeatherService.Tomorrow(w));
                sb.AppendLine("danger: " + WeatherService.Danger(w));
                foreach (var a in WeatherService.Advice(w)) sb.AppendLine("advice: " + a);
            }
            sb.AppendLine("Lviv: " + await WeatherService.Brief("Lviv"));
            sb.AppendLine("Nowhere: " + await WeatherService.Brief("Qwxzzz"));
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        static async Task<int> AgentsTest(string output)
        {
            var sb = new StringBuilder();
            foreach (var a in await Agents.Look()) sb.AppendLine($"found {a.Kind.Name} {a.Version} [{a.Where}] {a.Path ?? a.App}");
            foreach (var r in await Agents.Running()) sb.AppendLine($"running {r.Pid} {r.Agent} {r.Started:HH:mm} {r.CommandLine}");
            var u = await Agents.ClaudeUsageToday();
            sb.AppendLine($"usage today: sessions {u.Sessions} in {u.In} out {u.Out} cache {u.Cache}");
            sb.AppendLine("parse: " + Agents.ParseForTest("claude", "{\"hook_event_name\":\"Notification\",\"message\":\"Claude needs your permission to use Bash\",\"cwd\":\"C:\\\\Proj\\\\app\"}"));
            sb.AppendLine("parse: " + Agents.ParseForTest("claude", "{\"hook_event_name\":\"Stop\",\"cwd\":\"C:\\\\Proj\\\\app\"}"));
            sb.AppendLine("parse: " + Agents.ParseForTest("codex", "{\"type\":\"agent-turn-complete\",\"last-assistant-message\":\"Fixed 3 tests\"}"));
            // хуки — на временной папке вместо настоящей домашней
            var tmp = Path.Combine(Path.GetTempPath(), "nisland-agents-test-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(Path.Combine(tmp, ".claude"));
            Directory.CreateDirectory(Path.Combine(tmp, ".codex"));
            File.WriteAllText(Path.Combine(tmp, ".claude", "settings.json"), "{\n  \"model\": \"opus\",\n  \"hooks\": { \"Stop\": [ { \"hooks\": [ { \"type\": \"command\", \"command\": \"echo mine\" } ] } ] }\n}");
            File.WriteAllText(Path.Combine(tmp, ".codex", "config.toml"), "model = \"gpt-5\"\n\n[profiles.fast]\nmodel = \"o4-mini\"\n");
            Agents.HomeOverride = tmp;
            sb.AppendLine("hook claude: " + (Agents.Hook("claude", true) ?? "ok") + " hooked=" + Agents.Hooked("claude"));
            sb.AppendLine(File.ReadAllText(Path.Combine(tmp, ".claude", "settings.json")));
            sb.AppendLine("unhook claude: " + (Agents.Hook("claude", false) ?? "ok") + " hooked=" + Agents.Hooked("claude"));
            sb.AppendLine(File.ReadAllText(Path.Combine(tmp, ".claude", "settings.json")));
            sb.AppendLine("hook codex: " + (Agents.Hook("codex", true) ?? "ok") + " hooked=" + Agents.Hooked("codex"));
            sb.AppendLine(File.ReadAllText(Path.Combine(tmp, ".codex", "config.toml")));
            sb.AppendLine("unhook codex: " + (Agents.Hook("codex", false) ?? "ok") + " hooked=" + Agents.Hooked("codex"));
            Agents.HomeOverride = null;
            Directory.Delete(tmp, true);
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>Здоровье ПК — только чтение (турбо, обновления и удаление не вызываются).</summary>
        static async Task<int> HealthTest(string output)
        {
            var sb = new StringBuilder();
            async Task T(string name, Func<Task<string>> f)
            {
                var sw = Stopwatch.StartNew();
                string r;
                try { r = await f(); } catch (Exception e) { r = "FAIL " + e.GetType().Name + ": " + e.Message; }
                sb.AppendLine($"== {name} ({sw.ElapsedMilliseconds} ms)");
                sb.AppendLine(r);
            }
            await T("score", async () => { var (s, i) = await PcHealth.Score(_ => { }); return s + "\n" + string.Join("\n", i.Select(x => $"-{x.Penalty} {x.Title} | {x.Advice}")); });
            await T("raw", () => Task.FromResult(Maint.RunCmd("wevtutil", "qe Application /q:\"*[System[(EventID=1000)]]\" /c:2 /rd:true /f:xml") is var raw ? raw.Length + " " + (raw.Length > 300 ? raw[..300] : raw) : ""));
            await T("crashes", async () => string.Join("\n", (await PcHealth.Crashes(30)).Take(12).Select(c => $"{c.At:dd.MM HH:mm} {c.Kind} {c.App} {c.Detail}")));
            await T("devices", async () => string.Join("\n", (await PcHealth.ProblemDevices()).Select(d => $"{d.Name} {d.Code} {d.Meaning}")));
            await T("cpu", async () => (await PcHealth.Cpu()).ToString());
            await T("wu", async () => (await PcHealth.WindowsUpdate()).ToString() + " trim=" + PcHealth.TrimState());
            await T("disk", async () => string.Join("\n", (await PcHealth.DiskUsage()).Select(d => $"{d.Name} {Maint.Size(d.Bytes)}")));
            await T("tree", async () =>
            {
                var t = new DiskTree(DiskTree.Personal());
                try
                {
                    if (!await t.Walk(false)) return "PROBLEM: карта не построилась";
                    var big = await t.Big(top: 5);
                    var twins = await t.Twins(200);
                    var folders = await t.Folders(0);
                    if (folders.Count != t.Roots.Length || folders.Sum(f => f.Bytes) != t.Bytes) return $"PROBLEM: папки {folders.Sum(f => f.Bytes)}, всего {t.Bytes}";
                    if (twins.Any(g => g.Count < 2 || g.Any(x => x.Bytes != g[0].Bytes))) return "PROBLEM: в группе разные файлы";
                    // «пустая» папка обязана быть пустой: вложенные идут раньше внешних
                    var empty = await t.Empty();
                    var wrong = empty.Where(d => Directory.EnumerateFiles(d).Any()).ToList();
                    if (wrong.Count > 0) return "PROBLEM: не пустых " + wrong.Count;
                    return $"{t.Files} файлов, {Maint.Size(t.Bytes)}, {t.Took.TotalMilliseconds:0} мс, больших {big.Count}, групп одинаковых {twins.Count}, пустых {empty.Count}, типов {(await t.Kinds()).Count}";
                }
                finally { t.Dispose(); }
            });
            await T("winget", async () => { var (l, e) = await PcHealth.WingetUpgrades(); return (e ?? "") + $" count {l.Count}\n" + string.Join("\n", l.Take(8).Select(u => $"{u.Name} | {u.Id} | {u.Current} -> {u.Available}")); });
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        static async Task<int> CustomTest(string output)
        {
            var sb = new StringBuilder();
            async Task Try(CustomHub h)
            {
                for (int round = 1; round <= 2; round++)
                {
                    try { await h.Poll(); sb.AppendLine($"{h.Name} #{round}: {h.Status}"); foreach (var r in h.Rows.Take(3)) sb.AppendLine($"   · {r.Title} | {r.Sub} | {r.Url}"); }
                    catch (Exception e) { sb.AppendLine($"{h.Name} #{round}: FAIL {e.GetType().Name}: {e.Message}"); }
                }
            }
            foreach (var name in new[] { "Биткоин (CoinGecko)", "Hacker News по слову", "Погода по координатам (Open-Meteo)", "Новые вопросы Stack Overflow по тегу" })
                await Try(CustomHubs.Create(CustomHubs.Templates.First(t => t.Name == name)));
            var page = CustomHubs.Create(CustomHubs.Templates.First(t => t.Kind == "page"), "Пример страницы");
            Integrations.SetValue(page, "url", "https://example.com");
            await Try(page);
            var page2 = CustomHubs.Create(CustomHubs.Templates.First(t => t.Kind == "page"), "Заголовок страницы");
            Integrations.SetValue(page2, "url", "https://example.com"); Integrations.SetValue(page2, "regex", "<h1>(.*?)</h1>");
            await Try(page2);
            var st = CustomHubs.Create(CustomHubs.Templates.First(t => t.Kind == "status"), "Несуществующий сайт");
            Integrations.SetValue(st, "url", "https://nonexistent.invalid");
            await Try(st);
            var bad = CustomHubs.Create(CustomHubs.Templates.First(t => t.Kind == "list"), "Неверный путь");
            Integrations.SetValue(bad, "url", "https://hn.algolia.com/api/v1/search?query=x"); Integrations.SetValue(bad, "items", "nope"); Integrations.SetValue(bad, "title", "title");
            await Try(bad);
            sb.AppendLine("path test: " + CustomHub.Path(System.Text.Json.JsonDocument.Parse("{\"a\":{\"b\":[{\"c\":5}]}}").RootElement, "a.b[0].c"));
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>Обновление без установки: скачать файл последнего релиза (прямо и через API), сверить SHA-256, проверить 504.</summary>
        static async Task<int> UpdateTest(string output)
        {
            var sb = new StringBuilder();
            try { sb.AppendLine("result: " + (await Updater.TestDownload(l => sb.AppendLine(l)) ?? "ok")); }
            catch (Exception e) { sb.AppendLine("FATAL " + e); }
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>
        /// Обновление lite: выбор файла, поиск .NET, пробный запуск. Ничего не ставит и не скачивает.
        /// Дополнительно: «bad=путь» — exe, который здесь запускаться не должен, «good=путь» — который должен.
        /// </summary>
        static async Task<int> LiteTest(string output, string[] exes)
        {
            var sb = new StringBuilder();
            int bad = 0;
            void Ok(bool cond, string what) { sb.AppendLine((cond ? "ok   " : "FAIL ") + what); if (!cond) bad++; }
            var root = Path.Combine(Path.GetTempPath(), "NIsland-lite-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                ReleaseAsset A(string name) => new(name, "u", "a", 1);
                var all = new[] { A("NIsland-2.9.0-win-x64.zip"), A("NIsland-2.9.0-win-x86.zip"), A("NIsland-2.9.0-win-x64-lite-net10.exe"), A("SHA256SUMS.txt") };
                Ok(Updater.Pick(all, true, "x64", _ => false)?.Name == all[2].Name && all[2].Net == 10, "lite takes -lite-net10.exe and knows it needs .NET 10");
                Ok(Updater.Pick(all, false, "x64", null) == all[0] && Updater.Pick(all, false, "x86", null) == all[1], "full x64 / x86 take their zip");
                Ok(Updater.Pick(all, true, "x86", _ => true) == null, "no lite for x86 — the release page is offered");
                Ok(!all.Any(a => a.Name.EndsWith("-win-x64-lite.exe", StringComparison.OrdinalIgnoreCase)), "2.8.0 and older find no lite file, so they never replace themselves");
                var two = all.Append(A("NIsland-3.0.0-win-x64-lite-net12.exe")).ToArray();
                Ok(Updater.Pick(two, true, "x64", n => n == 10)?.Net == 10 && Updater.Pick(two, true, "x64", _ => true)?.Net == 12, "two lite files: the one whose .NET is installed wins");

                void Fx(string fx, string ver, string file) { var d = Path.Combine(root, "shared", fx, ver); Directory.CreateDirectory(d); if (file != null) File.WriteAllText(Path.Combine(d, file), ""); }
                Ok(!Updater.HasDesktopNet(root, 10), "no dotnet folder — not installed");
                Fx("Microsoft.NETCore.App", "8.0.34", "System.Private.CoreLib.dll"); Fx("Microsoft.WindowsDesktop.App", "8.0.34", "PresentationFramework.dll");
                Ok(Updater.HasDesktopNet(root, 8) && !Updater.HasDesktopNet(root, 10), "only .NET 8 — .NET 10 is missing");
                Fx("Microsoft.NETCore.App", "10.0.16", "System.Private.CoreLib.dll");
                Ok(!Updater.HasDesktopNet(root, 10), ".NET 10 without the desktop part is not enough");
                Fx("Microsoft.WindowsDesktop.App", "10.0.0-rc.1.1", "PresentationFramework.dll"); Fx("Microsoft.WindowsDesktop.App", "10.0.16", null);
                Ok(!Updater.HasDesktopNet(root, 10), "a preview and an empty folder do not count");
                Fx("Microsoft.WindowsDesktop.App", "10.0.16", "PresentationFramework.dll");
                Ok(Updater.HasDesktopNet(root, 10) && !Updater.HasDesktopNet(root, 1), ".NET 10 Desktop Runtime is found");

                var self = new UpdateInfo("9.9.9", "", "", "x", "u", 1, "s") { Net = 99 };
                Ok(Updater.MissingNet(self) == (Updater.IsLite ? 99 : 0) && Updater.MissingNet(self with { Net = Environment.Version.Major }) == 0, $"this copy (lite={Updater.IsLite}, .NET {Environment.Version}) answers correctly");
                var junk = Path.Combine(root, "junk.exe"); File.WriteAllText(junk, "not an exe");
                Ok(await Updater.Probe(junk) != null, "a damaged exe is refused");
                foreach (var x in exes)
                {
                    var exe = x[(x.IndexOf('=') + 1)..];
                    bool wantBad = x.StartsWith("bad=");
                    Ok(await Updater.Probe(exe) != null == wantBad, $"probe {Path.GetFileName(exe)}: {(wantBad ? "refused" : "starts")}");
                }
            }
            catch (Exception e) { bad++; sb.AppendLine("FATAL " + e); }
            finally { try { Directory.Delete(root, true); } catch { } }
            sb.AppendLine(bad == 0 ? "ALL OK" : $"FAILED: {bad}");
            File.WriteAllText(output, sb.ToString());
            return bad == 0 ? 0 : 1;
        }

        /// <summary>Встроенный эквалайзер: установщик внутри exe и его SHA-256, последняя версия на сайте, сравнение версий, предусилитель. Ничего не ставит.</summary>
        static async Task<int> EqTest(string output)
        {
            var sb = new StringBuilder();
            int bad = 0;
            void Ok(bool cond, string what) { sb.AppendLine((cond ? "ok   " : "FAIL ") + what); if (!cond) bad++; }
            try
            {
                Ok(Equalizer.Bundled, "installer is bundled in the exe");
                Ok(Equalizer.TestBundledHashOk(), "bundled installer SHA-256 matches the official one");
                sb.AppendLine("installed: " + (Equalizer.Installed ? Equalizer.InstalledVersion : "no") + " · dir " + (Equalizer.InstallDir ?? "—"));
                var rel = await Equalizer.Latest();
                Ok(rel != null && System.Version.TryParse(rel.Version, out _), "latest release parsed: " + rel?.Version + " " + rel?.Url);
                Ok(rel?.Sha256?.Length == 64, "latest release has SHA-256");
                Ok(Equalizer.IsNewer("1.4.10", "1.4.2") && !Equalizer.IsNewer("1.4.2", "1.4.2") && !Equalizer.IsNewer("1.3", "1.4.2") && Equalizer.IsNewer("1.5", "?"), "version compare");
                var s = Store.Settings;
                s.EqKeepLevel = false; s.EqAutoGain = true; s.EqBoost = 0;
                Ok(Equalizer.Preamp(new[] { 6.0, 3, 0 }) == -3, "preamp keeps loudness: +6 dB → −3 dB");
                s.EqBoost = 4;
                Ok(Equalizer.Preamp(new[] { 6.0, 3, 0 }) == 1, "volume boost +4 dB → +1 dB");
                s.EqAutoGain = false; s.EqBoost = 0;
                Ok(Equalizer.Preamp(new[] { 6.0, 3, 0 }) == -6.5, "old safe mode → −6.5 dB");
                Ok(Equalizer.Preamp(new[] { 0.0, -3 }) == 0, "flat/cut curve: no unnecessary attenuation");
                s.EqKeepLevel=true;Ok(Equalizer.Preamp(new[] { 6.0, 3, 0 }) == 0,"explicit keep-level mode");
            }
            catch (Exception e) { sb.AppendLine("FATAL " + e); bad++; }
            sb.AppendLine($"problems={bad}");
            File.WriteAllText(output, sb.ToString());
            return bad == 0 ? 0 : 3;
        }

        /// <summary>Лист превью персонажа: все настроения × облики и все аксессуары (PNG рядом с выходным файлом).</summary>
        /// <summary>Капля в тёмных очках для значка (tools/IconArt): точки BGRA подряд, крупно, ровно та же, что в островке.</summary>
        static int MascotForIcon(string output)
        {
            const int S = 2048;
            if (!Rust.On) { File.WriteAllText(output + ".txt", Rust.Why ?? "выключено"); return 1; }
            foreach (var mood in new[] { "idle", "happy", "cool" })
            {
                var rtb = NIsland.Controls.MascotRig.Shot("blob", "shades", mood, NIsland.Controls.MascotRig.OwnColor("blob"), System.Windows.Media.Color.FromRgb(0x30, 0xD5, 0xFF), S, 1.15, winter: false, shadow: false);
                var px = new byte[S * S * 4];
                new System.Windows.Media.Imaging.FormatConvertedBitmap(rtb, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(px, S * 4, 0);
                File.WriteAllBytes(output + "-" + mood + ".raw", px);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var f = File.Create(output + "-" + mood + ".png");
                enc.Save(f);
            }
            return 0;
        }

        static int MascotSheet(string output)
        {
            const int S = 72;
            var moods = NIsland.Controls.Mascot.MoodNames;
            var skins = NIsland.Controls.Mascot.Skins;
            var hats = NIsland.Controls.Mascot.Hats;
            int cols = moods.Length, rows = skins.Length + 1;
            var dv = new System.Windows.Media.DrawingVisual();
            var sb = new StringBuilder();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.Black, null, new System.Windows.Rect(0, 0, cols * S, rows * S + 20));
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                    {
                        if (r == skins.Length && c >= hats.Length) continue;
                        var m = new NIsland.Controls.Mascot { Width = S - 12, Height = S - 12, Skin = r < skins.Length ? skins[r].Key : "blob", Hat = r < skins.Length ? "none" : hats[c].Key, IdleAnims = false, Flat = true };
                        m.Mood = r < skins.Length ? moods[c].Key : "idle";
                        m.Measure(new System.Windows.Size(S - 12, S - 12));
                        m.Arrange(new System.Windows.Rect(0, 0, S - 12, S - 12));
                        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(S - 12, S - 12, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        try { rtb.Render(m); } catch (Exception e) { sb.AppendLine($"ERROR {m.Skin}/{m.Mood}/{m.Hat}: {e.Message}"); }
                        dc.DrawImage(rtb, new System.Windows.Rect(c * S + 6, r * S + 14, S - 12, S - 12));
                        var label = r < skins.Length ? (r == 0 ? moods[c].Key : null) : hats[c].Key;
                        if (label != null)
                            dc.DrawText(new System.Windows.Media.FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                                new System.Windows.Media.Typeface("Segoe UI"), 10, System.Windows.Media.Brushes.Gray, 1), new System.Windows.Point(c * S + 3, r * S + (r == 0 ? 0 : 2)));
                    }
            }
            var img = new System.Windows.Media.Imaging.RenderTargetBitmap(cols * S, rows * S + 20, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            img.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
            using (var fs = File.Create(Path.ChangeExtension(output, null) + "-flat.png")) enc.Save(fs);
            sb.AppendLine($"moods={moods.Length} skins={skins.Length} hats={hats.Length}");
            SolidSheet(output, sb);
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>Трёхмерный персонаж: все настроения и шапки, переходы между настроениями, время кадра.</summary>
        static void SolidSheet(string output, StringBuilder sb)
        {
            const int S = 170, cols = 10;
            var moods = NIsland.Controls.Mascot.MoodNames;
            var skins = NIsland.Controls.Mascot.Skins;
            var hats = NIsland.Controls.Mascot.Hats;
            var accent = System.Windows.Media.Color.FromRgb(0x30, 0xD5, 0xFF);
            if (!Rust.On) { sb.AppendLine("PROBLEM: ядра нет — " + Rust.Why); return; }
            void Sheet(string name, (string Skin, string Hat, string Mood, string Label)[] list, Func<int, NIsland.Controls.Outfit> wear = null)
            {
                int rows = (list.Length + cols - 1) / cols;
                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x12, 0x12, 0x18)), null, new System.Windows.Rect(0, 0, cols * S, rows * (S + 14)));
                    for (int i = 0; i < list.Length; i++)
                    {
                        var it = list[i];
                        var img = NIsland.Controls.MascotRig.Shot(it.Skin, it.Hat, it.Mood, NIsland.Controls.MascotRig.OwnColor(it.Skin), accent, S, 1.15 + i % 3 * 0.12, winter: false, wear: wear?.Invoke(i));
                        double x = i % cols * S, y = i / cols * (S + 14);
                        if (img == null) { sb.AppendLine($"PROBLEM: не нарисован {it.Skin}/{it.Hat}/{it.Mood}"); continue; }
                        var px = new int[S * S];
                        img.CopyPixels(px, S * 4, 0);
                        int solid = px.Count(v => (uint)v >> 24 > 200);
                        if (solid < S * S / 10) sb.AppendLine($"PROBLEM: почти пусто {it.Skin}/{it.Hat}/{it.Mood}: {solid}");
                        dc.DrawImage(img, new System.Windows.Rect(x, y + 14, S, S));
                        dc.DrawText(new System.Windows.Media.FormattedText(it.Label, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                            new System.Windows.Media.Typeface("Segoe UI"), 12, System.Windows.Media.Brushes.Gray, 1), new System.Windows.Point(x + 6, y + 2));
                    }
                }
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(cols * S, rows * (S + 14), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.ChangeExtension(output, null) + name);
                enc.Save(fs);
            }
            Sheet("-moods.png", moods.Select((m, i) => (skins[i % skins.Length].Key, "auto", m.Key, m.Key)).ToArray());
            Sheet("-hats.png", hats.Skip(1).SelectMany((h, i) => new[] { (skins[(i * 3) % skins.Length].Key, h.Key, "idle", h.Key), (skins[(i * 3 + 5) % skins.Length].Key, h.Key, "happy", h.Key) }).ToArray());

            // 2.8: наряды целиком и позы мини-игр
            var glasses = NIsland.Controls.Mascot.Glasses; var necks = NIsland.Controls.Mascot.Necks; var patterns = NIsland.Controls.Mascot.Patterns;
            var poses = new[] { "flip", "handstand", "juggle", "bubbles", "meditate", "birthday", "paws", "coinl", "coinr", "rock", "scissors", "paper", "eat", "eat", "eat", "eat" };
            Sheet("-wear.png", Enumerable.Range(0, 60).Select(i =>
                (skins[(i + i / 15) % skins.Length].Key, i < poses.Length ? "none" : hats[1 + i % (hats.Length - 1)].Key, i < poses.Length ? poses[i] : new[] { "idle", "happy", "wave", "love" }[i % 4], i < poses.Length ? poses[i] : patterns[i % patterns.Length].Key)).ToArray(),
                i =>
                {
                    NIsland.Controls.MascotRig.Meal = i switch { 13 => 23, 14 => 21, 15 => 22, _ => 12 };
                    return i < poses.Length ? null : new NIsland.Controls.Outfit { Pattern = patterns[i % patterns.Length].Key, Glasses = glasses[i % glasses.Length].Key, Neck = necks[i % necks.Length].Key };
                });
            NIsland.Controls.MascotRig.Meal = 12;

            // переходы: случайная череда настроений на размере островка — кадр всегда есть и персонаж не пропадает
            var rnd = new Random(5);
            var rig = new NIsland.Controls.MascotRig(3) { Accent = accent };
            int w = 44, h = 38, bad = 0, frames = 0;
            var buf = new int[w * h];
            var times = new System.Collections.Generic.List<double>();
            for (int i = 0; i < 160; i++)
            {
                var mood = moods[rnd.Next(moods.Length)].Key;
                rig.Skin = skins[rnd.Next(skins.Length)].Key;
                rig.Jump = rnd.NextDouble(); rig.Spin = rnd.Next(3) == 0 ? rnd.NextDouble() : 0; rig.Level = rnd.NextDouble();
                if (i % 9 == 0) rig.Burst(0, 20);
                for (int k = 0; k < 6; k++)
                {
                    rig.Step(k == 3 ? 0.25 : 0.033, mood);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    bool ok = rig.Draw(buf, w, h, 11, 22, 24, out _);
                    times.Add(sw.Elapsed.TotalMilliseconds);
                    frames++;
                    if (!ok || buf.Count(v => (uint)v >> 24 > 200) < 120) { bad++; if (bad < 5) sb.AppendLine($"PROBLEM: кадр {rig.Skin}/{mood} ok={ok}"); }
                }
            }
            times.Sort();
            sb.AppendLine($"solid: frames={frames} bad={bad} median={times[times.Count / 2]:0.00} ms p95={times[times.Count * 95 / 100]:0.00} ms");
        }

        /// <summary>Задание администратора: хеш, вложения, запуск cmd (без UAC — в обычном процессе), подмена файла.</summary>
        static int ElevBench(string output)
        {
            var sb = new StringBuilder();
            var dir = Path.Combine(Path.GetTempPath(), "ni-elev-test");
            Directory.CreateDirectory(dir);
            var outFile = Path.Combine(dir, "out.txt");
            var job = new NIsland.Services.Elevated.ScriptJob("@echo off\r\ntype \"%NI_DIR%\\a.txt\" > \"" + outFile + "\"\r\nexit /b 7\r\n",
                new Dictionary<string, string> { ["a.txt"] = "привет" }, null);
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(job);
            var jf = Path.Combine(dir, "t.job.json");
            File.WriteAllBytes(jf, bytes);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            int code = NIsland.Services.Elevated.RunScriptJob(new[] { "--elevated-script", jf, hash });
            sb.AppendLine($"run: code={code} out={(File.Exists(outFile) ? File.ReadAllText(outFile).Trim() : "(none)")}");
            File.AppendAllText(jf, " ");
            int bad = NIsland.Services.Elevated.RunScriptJob(new[] { "--elevated-script", jf, hash });
            sb.AppendLine($"tampered: code={bad}");
            var bad2 = new NIsland.Services.Elevated.ScriptJob("echo", new Dictionary<string, string> { ["..\\x.cmd"] = "x" }, null);
            var b2 = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bad2);
            File.WriteAllBytes(jf, b2);
            sb.AppendLine($"bad name: code={NIsland.Services.Elevated.RunScriptJob(new[] { "--elevated-script", jf, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b2)) })}");
            try { Directory.Delete(dir, true); } catch { }
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>Ядро на Rust против запасного кода C#: одинаковый результат и выигрыш во времени. Только чтение.</summary>
        static int RustTest(string output)
        {
            var sb = new StringBuilder();
            bool on = Rust.On;
            sb.AppendLine("core: " + (on ? "on" : "off — " + Rust.Why + "  PROBLEM"));
            if (on)
            {
                double Time(Action f, int n) { f(); var sw = Stopwatch.StartNew(); for (int i = 0; i < n; i++) f(); return sw.Elapsed.TotalMilliseconds * 1000 / n; }
                // какая доля пикселей отличается больше, чем на limit, и наибольшая разница канала
                (int Max, double Share) Diff(int[] a, int[] b, int limit)
                {
                    int max = 0, bad = 0;
                    for (int i = 0; i < a.Length; i++)
                    {
                        int d = 0;
                        for (int s = 0; s < 32; s += 8) d = Math.Max(d, Math.Abs((a[i] >> s & 255) - (b[i] >> s & 255)));
                        max = Math.Max(max, d);
                        if (d > limit) bad++;
                    }
                    return (max, 100.0 * bad / a.Length);
                }
                void Row(string name, double cs, double rs, (int Max, double Share) d) =>
                    sb.AppendLine($"{name,-13} C# {cs,8:0.0} us   Rust {rs,8:0.0} us   x{cs / rs:0.0}   diff max {d.Max}, beyond limit {d.Share:0.00}%{(d.Share > 0.5 ? "  PROBLEM" : "")}");

                var rnd = new Random(3);
                int[] Px(System.Windows.Media.Imaging.BitmapSource b) { var p = new int[b.PixelWidth * b.PixelHeight]; b.CopyPixels(p, b.PixelWidth * 4, 0); return p; }
                var shotPx = new int[400 * 130];
                for (int i = 0; i < shotPx.Length; i++) shotPx[i] = (int)(0xFF000000u | (uint)((i % 400) * 255 / 400) << 16 | (uint)((i / 400) * 255 / 130) << 8 | (uint)(((i / 8) & 1) * 200 + rnd.Next(30)));
                var shot = System.Windows.Media.Imaging.BitmapSource.Create(400, 130, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, shotPx, 1600);
                foreach (bool flat in new[] { true, false })
                {
                    System.Windows.Media.Imaging.BitmapSource Bend() => GlassLens.Bend(shot, new System.Windows.Rect(-60, -6, 1200, 390), 1080, 330, 34, flat, 18, 24, 0.12, 0.35, System.Windows.Media.Color.FromRgb(20, 22, 30), 0.3);
                    Rust.Off = true; double c = Time(() => Bend(), 20); var a = Px(Bend());
                    Rust.Off = false; double r = Time(() => Bend(), 20); var b = Px(Bend());
                    Row(flat ? "lens flat" : "lens", c, r, Diff(a, b, 1));
                }
                {
                    Rust.Off = true; double c = Time(() => IslandWindow.Vibrant(shot, 1.6, 6), 60); var a = Px(IslandWindow.Vibrant(shot, 1.6, 6));
                    Rust.Off = false; double r = Time(() => IslandWindow.Vibrant(shot, 1.6, 6), 60); var b = Px(IslandWindow.Vibrant(shot, 1.6, 6));
                    Row("vibrant", c, r, Diff(a, b, 1));
                }
                {
                    using var full = new System.Drawing.Bitmap(1920, 1080, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    using var small = new System.Drawing.Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    var buf = new byte[1280 * 720 * 4];
                    double c = Time(() => { using var g = System.Drawing.Graphics.FromImage(small); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g.DrawImage(full, new System.Drawing.Rectangle(0, 0, 1280, 720)); }, 10);
                    bool ok = true;
                    double r = Time(() =>
                    {
                        var d = full.LockBits(new System.Drawing.Rectangle(0, 0, 1920, 1080), System.Drawing.Imaging.ImageLockMode.ReadOnly, full.PixelFormat);
                        try { ok &= Rust.ShrinkFlip(d.Scan0, 1920, 1080, d.Stride, buf, 1280, 720); } finally { full.UnlockBits(d); }
                    }, 10);
                    sb.AppendLine($"shrink frame  GDI {c / 1000,7:0.0} ms   Rust {r / 1000,8:0.0} ms   x{c / r:0.0}{(ok ? "" : "  PROBLEM")}");
                }
                sb.AppendLine(AudioCapture.Compare());
                // папка Windows\System32\drivers: много файлов, читается без прав администратора
                foreach (var dir in new[] { Path.Combine(Environment.SystemDirectory, "drivers"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
                {
                    Rust.Off = true; PcHealth.DirSize(dir, 60000, out _); var sw = Stopwatch.StartNew(); long a = PcHealth.DirSize(dir, 60000, out _); double c = sw.Elapsed.TotalMilliseconds;
                    Rust.Off = false; sw.Restart(); long b = PcHealth.DirSize(dir, 60000, out _); double r = sw.Elapsed.TotalMilliseconds;
                    sb.AppendLine($"folder size   C# {c,8:0.0} ms   Rust {r,8:0.0} ms   x{c / r:0.0}   {a} / {b}{(Math.Abs(a - b) > a / 1000 ? "  PROBLEM" : "")}");
                }
            }
            File.WriteAllText(output, sb.ToString());
            return sb.ToString().Contains("PROBLEM") ? 3 : 0;
        }

        static int VizBench(string output)
        {
            bool big = Environment.GetEnvironmentVariable("NISLAND_BENCH_BIG") == "1";   // размер окна визуализатора — для замеров скорости
            File.WriteAllText(output, NIsland.Controls.Visualizer.Bench(big ? 800 : 320, big ? 450 : 180, Path.ChangeExtension(output, ".png")));
            return 0;
        }

        /// <summary>Какие интеграции проверять (selftest hub out ключ1,ключ2) — по умолчанию все из списка.</summary>
        static string[] args2;

        /// <summary>Захват звука 4 секунды: кадры, частота, громкость, удары, спектр по полосам.</summary>
        /// <summary>Запись экрана: 3 секунды в MP4 рядом с отчётом; проверяет размер, длину и то, что кадры не пустые и не перевёрнуты.</summary>
        static async Task<int> RecTest(string output)
        {
            var mp4 = System.IO.Path.ChangeExtension(System.IO.Path.GetFullPath(output), ".mp4");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var err = await ScreenRecorder.Record(1, 3, mp4);
            var sb = new System.Text.StringBuilder($"error: {err ?? "none"}\ntook: {sw.ElapsedMilliseconds} ms\n");
            if (err == null)
            {
                var f = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(mp4);
                var v = await f.Properties.GetVideoPropertiesAsync();
                sb.AppendLine($"size: {new System.IO.FileInfo(mp4).Length}  {v.Width}x{v.Height}  {v.Duration.TotalSeconds:0.00} s  {v.Bitrate / 1000} kbps");
                if (v.Duration.TotalSeconds is < 2 or > 5) err = "duration";
                File.WriteAllText(output, sb.ToString());   // чтобы было видно, что за файл, если кадр не достанется
                // кадр из середины — картинкой, чтобы посмотреть глазами
                var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(f);
                var comp = new global::Windows.Media.Editing.MediaComposition(); comp.Clips.Add(clip);
                global::Windows.Graphics.Imaging.ImageStream th = null;
                for (int i = 0; th == null; i++)   // под нагрузкой Windows иногда отдаёт кадр не с первого раза
                    try { th = await comp.GetThumbnailAsync(System.TimeSpan.FromSeconds(1.5), 960, 0, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame); } catch (ArgumentException) when (i < 3) { await Task.Delay(500); }
                using var thDone = th;
                using var src = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(th);
                // верх кадра должен совпасть с верхом настоящего экрана: иначе видео перевёрнуто
                using var frame = new System.Drawing.Bitmap(src);
                using var ms = new System.IO.MemoryStream(PcControl.Screenshot(1, false));
                using var real = new System.Drawing.Bitmap(ms);
                double Diff(bool flip)
                {
                    double s = 0; int n = 0;
                    for (int y = 1; y < 40; y++)
                        for (int x = 1; x < 60; x++)
                        {
                            var a = frame.GetPixel(frame.Width * x / 60, frame.Height * (flip ? 40 - y : y) / 40); var b = real.GetPixel(real.Width * x / 60, real.Height * y / 40);
                            s += System.Math.Abs(a.R - b.R) + System.Math.Abs(a.G - b.G) + System.Math.Abs(a.B - b.B); n += 3;
                        }
                    return s / n;
                }
                double up = Diff(false), down = Diff(true);
                sb.AppendLine($"orientation: straight {up:0.0}, flipped {down:0.0}");
                if (up > down) err = "upside down";
            }
            System.IO.File.WriteAllText(output, sb.ToString());
            return err == null ? 0 : 3;
        }

        static int AudioTest(string output)
        {
            var sb = new StringBuilder();
            using (AudioCapture.I.Use())
            {
                var bands = new float[AudioCapture.BandCount];
                double maxLevel = 0;
                for (int i = 0; i < 40; i++)
                {
                    System.Threading.Thread.Sleep(100);
                    maxLevel = Math.Max(maxLevel, AudioCapture.I.Level);
                }
                AudioCapture.I.Read(bands, null, null);
                sb.AppendLine($"running={AudioCapture.I.Running} rate={AudioCapture.I.SampleRate} frames={AudioCapture.I.Frame} maxLevel={maxLevel:0.00} beats={AudioCapture.I.Beats} bpm={AudioCapture.I.Bpm} error={AudioCapture.I.Error}");
                sb.AppendLine("bands: " + string.Join(" ", bands.Select(b => ((int)(b * 9)).ToString())));
            }
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        static async Task<int> Osint2Test(string output)
        {
            var sb = new StringBuilder();
            async Task T(string name, Func<Task<string>> f)
            {
                try { sb.AppendLine($"== {name}\n{await f()}"); }
                catch (Exception e) { sb.AppendLine($"== {name} FAIL {e.Message}"); }
            }
            string Tab(IEnumerable<(string K, string V)> r) => string.Join("\n", r.Select(x => $"  {x.K}: {x.V}"));
            await T("file exe", () => Task.FromResult(Tab(Osint.CheckFile(Environment.ProcessPath).Items) + "\n" + string.Join("\n", Osint.CheckFile(Environment.ProcessPath).Signals)));
            await T("file notepad", () => Task.FromResult(Tab(Osint.CheckFile(@"C:\Windows\System32\notepad.exe").Items)));
            await T("email", async () => Tab(await Osint.EmailCheck("test@gmail.com")));
            await T("email disposable", async () => Tab(await Osint.EmailCheck("x@mailinator.com")));
            await T("tech", async () => Tab(await Osint.SiteTech("wordpress.org")));
            await T("ports", async () => Tab(await Osint.Ports("scanme.nmap.org")));
            await T("mac", async () => await Osint.MacVendor("3C:22:FB:00:00:00"));
            await T("hidden", () => Task.FromResult(string.Join("\n", Osint.HiddenChars("pаypal\u200B.com тест").Found)));
            var hdr = "Received: from mail-sor-f41.google.com (mail-sor-f41.google.com [209.85.220.41])\n by mx.example.com with SMTPS id x; Tue, 03 Nov 2026 10:00:05 +0000\n" +
                      "Received: from [10.0.0.5] by smtp.gmail.com; Tue, 03 Nov 2026 10:00:01 +0000\nAuthentication-Results: mx.example.com; spf=pass smtp.mailfrom=x@gmail.com; dkim=pass; dmarc=fail\n" +
                      "From: =?UTF-8?B?0J/RgNC40LLQtdGC?= <a@gmail.com>\nReply-To: <b@evil.xyz>\nSubject: Hello\nDate: Tue, 03 Nov 2026 10:00:00 +0000\n\nbody";
            await T("headers", () => { var (i, s) = Osint.EmailHeaders(hdr); return Task.FromResult(Tab(i) + "\n" + string.Join("\n", s)); });
            File.WriteAllText(output, sb.ToString());
            return 0;
        }

        /// <summary>Интеграции на живых сервисах: открытые — должны работать, с ключами — понятная ошибка при неверном токене.</summary>
        static async Task<int> Hub(string output)
        {
            var sb = new StringBuilder();
            void Cfg(string key, params (string F, string V)[] values)
            {
                var it = Integrations.Get(key);
                foreach (var (f, v) in values) Integrations.SetValue(it, f, v);
                it.Cfg.Enabled = true;
            }
            Cfg("ntfy", ("topic", "nisland-selftest-" + Guid.NewGuid().ToString("N")[..10]));
            Cfg("rates", ("base", "UAH"), ("cur", "USD, EUR"), ("crypto", "bitcoin"));
            Cfg("novaposhta", ("ttn", "20400048799000"));
            Cfg("uptime", ("urls", "https://example.com\nhttps://nonexistent.invalid"));
            Cfg("rss", ("feeds", "https://www.pravda.com.ua/rss/view_news/\nhttps://hnrss.org/frontpage"));
            Cfg("ics", ("urls", "https://calendar.google.com/calendar/ical/uk.ukrainian%23holiday%40group.v.calendar.google.com/public/basic.ics"));
            Cfg("telegram", ("token", "123456:WRONG"));
            Cfg("github", ("token", "ghp_wrong"));
            Cfg("todoist", ("token", "wrong"));
            Cfg("listenbrainz", ("token", "wrong"));
            Cfg("ha", ("url", "http://127.0.0.1:59999"), ("token", "x"), ("entities", "light.kitchen"));
            Cfg("discord", ("url", "https://discord.com/api/webhooks/0/wrong"));
            Cfg("stocks", ("symbols", "AAPL, ^GSPC, EURUSD=X"));
            Cfg("hn", ("score", "300"));
            Cfg("mail", ("host", "imap.gmail.com"), ("user", "nisland.selftest@gmail.com"), ("password", "wrong"));
            Cfg("toggl", ("token", "wrong"));
            Cfg("linear", ("key", "wrong"));
            Cfg("bluesky", ("handle", "nisland-selftest.bsky.social"), ("password", "wrong-wrong"));
            Cfg("releases", ("repos", "Neizvestnyi22/N-Island\nobsproject/obs-studio\nnot/existing-repo-xyz"));
            Cfg("deals", ("max", "5"), ("watch", "Hollow Knight"));
            Cfg("games"); Cfg("quakes", ("radius", "20000")); Cfg("kp"); Cfg("apod"); Cfg("onthisday");
            Cfg("youtube", ("channels", "@Google\nhttps://www.youtube.com/channel/UCBR8-60-B28hp2BmDPdntcQ\n@no-such-channel-xyz-000"), ("shorts", "1"));
            Cfg("launches"); Cfg("f1"); Cfg("holidays", ("country", "UA")); Cfg("feargreed"); Cfg("status", ("pages", "discord\ngithub\nclaude\nexample.com"));
            {
                var n = Integrations.Get("ntfy");
                var sw0 = Stopwatch.StartNew();
                try { await n.Send(new HubEvent("test", "N-Island подключён ✓", "Проверка")); sb.AppendLine($"ntfy send {sw0.ElapsedMilliseconds} ms"); }
                catch (Exception e) { sb.AppendLine($"ntfy send FAIL {sw0.ElapsedMilliseconds} ms {e.GetType().Name}: {e.Message} {e.InnerException?.Message}"); }
                sw0.Restart();
                try { await n.Poll(); sb.AppendLine($"ntfy poll {sw0.ElapsedMilliseconds} ms"); }
                catch (Exception e) { sb.AppendLine($"ntfy poll FAIL {sw0.ElapsedMilliseconds} ms {e.GetType().Name}: {e.Message} {e.InnerException?.Message}"); }
            }
            foreach (var key in args2 ?? new[] { "ntfy", "rates", "novaposhta", "uptime", "rss", "ics", "telegram", "github", "todoist", "listenbrainz", "ha", "discord",
                                                 "stocks", "hn", "mail", "toggl", "linear", "bluesky" })
            {
                var it = Integrations.Get(key);
                var sw = Stopwatch.StartNew();
                try
                {
                    var msg = await it.Test();
                    sb.AppendLine($"OK   {key,-13} {sw.ElapsedMilliseconds,5} ms  {msg}");
                    foreach (var r in it.Rows.Take(3)) sb.AppendLine($"       · {r.Title} | {r.Sub}");
                }
                catch (Exception e) { sb.AppendLine($"ERR  {key,-13} {sw.ElapsedMilliseconds,5} ms  {Integrations.Reason(e)}"); }
            }
            // календарь: разбор повторов и часовых поясов на своём примере
            var ics = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART;TZID=Europe/Kyiv:20261102T090000\nDTEND;TZID=Europe/Kyiv:20261102T093000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nSUMMARY:Планёрка\nEND:VEVENT\n" +
                      "BEGIN:VEVENT\nDTSTART:20261105T120000Z\nDTEND:20261105T130000Z\nSUMMARY:Созвон\\, важный\nLOCATION:Zoom\nEND:VEVENT\nBEGIN:VEVENT\nDTSTART;VALUE=DATE:20261110\nSUMMARY:Отпуск\nEND:VEVENT\nEND:VCALENDAR";
            foreach (var e in Ics.Parse(ics, new DateTime(2026, 11, 1), new DateTime(2026, 11, 12)))
                sb.AppendLine($"ics  {e.Start:ddd dd.MM HH:mm}–{e.End:HH:mm} {e.Title} {(e.AllDay ? "(весь день)" : "")} {e.Where}");
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        /// <summary>«Без дублей» в тестовой ветке HKCU\Software\NIsland-SelfTest: выключили → вернули ровно как было.</summary>
        static int DedupeTest(string output)
        {
            const string root = @"Software\NIsland-SelfTest";
            var sb = new StringBuilder();
            var backup = Path.Combine(Path.GetTempPath(), "nisland-dedupe-selftest.json");
            try
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, false);
                using (var n = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + @"\Notifications\Settings"))
                {
                    n.CreateSubKey("Telegram.TelegramDesktop").Dispose();                                                  // баннер включён (значения нет)
                    using (var k = n.CreateSubKey("Chrome")) k.SetValue("ShowBanner", 0, Microsoft.Win32.RegistryValueKind.DWord);   // пользователь сам выключил
                    using (var k = n.CreateSubKey("Discord")) k.SetValue("ShowBanner", 1, Microsoft.Win32.RegistryValueKind.DWord);  // явно включён
                    n.CreateSubKey("Windows.SystemToast.SecurityAndMaintenance").Dispose();                                  // системное — не трогаем
                }
                using (var a = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + @"\AutoplayHandlers")) a.SetValue("DisableAutoplay", 0, Microsoft.Win32.RegistryValueKind.DWord);
                string Dump()
                {
                    using var n = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(root + @"\Notifications\Settings");
                    using var a = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(root + @"\AutoplayHandlers");
                    return string.Join(", ", n.GetSubKeyNames().OrderBy(x => x).Select(x => { using var k = n.OpenSubKey(x); return $"{x.Split('.')[0]}={k.GetValue("ShowBanner") ?? "—"}"; }))
                           + $" | autoplay={a.GetValue("DisableAutoplay") ?? "—"}";
                }
                Dedupe.UseSandbox(root, backup);
                Store.Settings.DedupeBanners = true;
                var before = Dump();
                sb.AppendLine("до:        " + before);
                Dedupe.ApplyBanners(true);
                Dedupe.ApplyAutoplay(true);
                Dedupe.OnApp("WhatsApp.Desktop");                       // новое приложение прислало уведомление
                sb.AppendLine("включено:  " + Dump() + $" | скрыто баннеров: {Dedupe.BannersHidden}");
                Dedupe.ApplyBanners(true);                              // повторное включение не должно затирать исходные значения
                Dedupe.Suspend();                                       // выход из N-Island
                var after = Dump();
                sb.AppendLine("выход:     " + after);
                // новое приложение после возврата остаётся с ключом, но без нашего значения
                sb.AppendLine(before.Replace("WhatsApp", "") == after.Replace(", WhatsApp=—", "") ? "ИТОГ: всё вернулось как было ✓" : "ИТОГ: РАСХОЖДЕНИЕ");
                sb.AppendLine("файл копии после возврата удалён: " + !File.Exists(backup));
            }
            catch (Exception e) { sb.AppendLine("ОШИБКА " + e); }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { } }
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        /// <summary>Wi-Fi и OSINT на этом ПК и в интернете — только чтение.</summary>
        static async Task<int> NetTest(string output)
        {
            var sb = new StringBuilder();
            async Task Step(string name, Func<Task<string>> f)
            {
                var sw = Stopwatch.StartNew();
                try { sb.AppendLine($"OK   {name,-12} {sw.ElapsedMilliseconds,5} ms  {await f()}"); }
                catch (Exception e) { sb.AppendLine($"ERR  {name,-12} {sw.ElapsedMilliseconds,5} ms  {e.GetType().Name}: {e.Message}"); }
            }
            string T(IEnumerable<(string K, string V)> rows) => string.Join(" | ", rows.Select(r => r.K + ": " + r.V.Replace("\n", ", ")));
            await Step("wifi-link", async () => (await WifiTools.Current()) is { } l ? $"{l.Ssid} {l.Signal}% {l.Rssi}dBm ch{l.Channel} {l.Band} {l.Standard} ↓{l.RxMbps} ↑{l.TxMbps} {l.Security} bssid {l.Bssid}" : "нет подключения");
            await Step("wifi-scan", async () =>
            {
                var aps = await WifiTools.Nearby();
                var (now, best) = WifiTools.ChannelAdvice(aps, await WifiTools.Current());
                return $"{aps.Count} AP · {now} · {best}\n       " + string.Join("\n       ", aps.Take(8).Select(a => $"{a.Ssid} {a.Rssi}dBm ch{a.Channel} {a.Band} {a.Standard} {a.Security}{(a.Current ? " (текущая)" : "")}"));
            });
            await Step("health", async () =>
            {
                var (items, table, _) = await WifiTools.Health();
                return WifiTools.FreeChannels(table) + "\n       " + string.Join("\n       ", items.Select(i => $"[{i.Level}] {i.Title} — {i.Advice}"));
            });
            await Step("quality", async () => { var q = await WifiTools.TestQuality(); return $"{q.Verdict} · gw {q.GwMs:0}ms/{q.GwLoss:0}% · net {q.NetMs:0}ms/{q.NetLoss:0}% · dns {q.DnsMs:0}ms"; });
            await Step("devices", async () => { var d = await WifiTools.Devices(); return $"{d.Count}: " + string.Join("; ", d.Select(x => $"{x.Kind} {x.Ip} {x.Name}")); });
            await Step("link-ok", async () => { var r = await Osint.CheckLink("https://github.com"); return $"risk {r.Risk} · {r.Verdict} · " + string.Join(" / ", r.Signals.Select(s => s.Text)); });
            await Step("link-bad", async () => { var r = await Osint.CheckLink("http://paypal.com.secure-login-verify.xyz/account"); return $"risk {r.Risk} · {r.Verdict} · " + string.Join(" / ", r.Signals.Select(s => s.Text)); });
            await Step("unshorten", async () => string.Join(" → ", await Osint.Unshorten("http://github.com")));
            await Step("whois", async () => T(await Osint.Whois("github.com")));
            await Step("dns", async () => T(await Osint.DnsRecords("github.com")));
            await Step("cert", async () => T(await Osint.Certificate("github.com")));
            await Step("subdomains", async () => { var s = await Osint.Subdomains("n-island.dev"); return s.Count + " " + string.Join(", ", s.Take(5)); });
            await Step("wayback", async () => { var a = await Osint.Wayback("github.com"); return $"{a.First} … {a.Last} · {a.Count}"; });
            await Step("ip", async () => T(await Osint.Ip("1.1.1.1")));
            await Step("headers", async () => T(await Osint.Headers("github.com")));
            await Step("pwned", async () => $"'password123' найден {await Osint.PasswordLeaks("password123")} раз; случайный — {await Osint.PasswordLeaks(Guid.NewGuid().ToString())}");
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        static async Task<int> Lyrics(string input, string output)
        {
            var sb = new StringBuilder();
            int found = 0, synced = 0, total = 0;
            foreach (var raw in File.ReadAllLines(input))
            {
                if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("#")) continue;
                var p = raw.Split('|');
                string title = p[0], artist = p.Length > 1 ? p[1] : "", album = p.Length > 2 ? p[2] : "";
                double dur = p.Length > 3 && double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
                bool browser = p.Length > 4 && p[4] == "1";
                total++;
                var sw = Stopwatch.StartNew();
                var r = await LyricsService.Fresh(title, artist, album, dur, browser);
                sw.Stop();
                sb.AppendLine($"## {artist} — {title}  (dur {dur}, browser {browser})");
                sb.AppendLine("   query: " + LyricsService.DescribeQuery(title, artist, browser));
                if (r == null || r.Lines == null) { sb.AppendLine($"   NOT FOUND  ({sw.ElapsedMilliseconds} ms)"); continue; }
                found++;
                if (r.Synced) synced++;
                var real = r.Lines.Where(l => l.Text != "♪").ToList();
                sb.AppendLine($"   {r.Source} · synced {r.Synced} · words {r.HasWords} · instrumental {r.Instrumental} · lines {real.Count} · lrcDur {r.Duration:0.#} · {sw.ElapsedMilliseconds} ms");
                foreach (var l in real.Take(3)) sb.AppendLine($"     [{l.Time:mm\\:ss\\.ff}] {l.Text}");
            }
            sb.Insert(0, $"total {total} · found {found} · synced {synced}\n\n");
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }
    }
}
