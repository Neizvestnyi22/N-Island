using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Модель на этом ПК: докачка, сверка файла, советы по железу, без тихого ухода в интернет. Живая модель — если она скачана.</summary>
        static int HomeTest(string output)
        {
            var res = Pump(HomeCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> HomeCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (extra == null ? "" : "  ← " + extra));

            // ---- сервер, который рвёт связь на полпути
            var data = RandomNumberGenerator.GetBytes(3_000_000); var hash = Convert.ToHexString(SHA256.HashData(data));
            var ranges = new List<string>(); int cut = 2;
            using var web = new HttpListener(); int port = 20000 + Environment.ProcessId % 20000; web.Prefixes.Add($"http://127.0.0.1:{port}/"); web.Start();
            _ = Task.Run(async () =>
            {
                while (web.IsListening)
                    try
                    {
                        var c = await web.GetContextAsync(); var range = c.Request.Headers["Range"]; lock (ranges) ranges.Add(range ?? "—");
                        int from = range != null ? int.Parse(range[6..^1]) : 0;
                        c.Response.StatusCode = from > 0 ? 206 : 200; c.Response.ContentLength64 = data.Length - from;
                        int to = cut-- > 0 ? Math.Min(data.Length, from + 1_000_000) : data.Length;
                        await c.Response.OutputStream.WriteAsync(data.AsMemory(from, to - from)); await c.Response.OutputStream.FlushAsync(); await Task.Delay(120);
                        if (to < data.Length) c.Response.Abort(); else c.Response.Close();
                    }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { }
            });
            var dir = Path.Combine(Store.Dir, "home-test"); Directory.CreateDirectory(dir); var file = Path.Combine(dir, "m.gguf"); double last = 0;
            await HomeBrain.Get($"http://127.0.0.1:{port}/m", file, data.Length, hash, x => last = x, default);
            Is("закачка пережила два обрыва", File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(data) && last == 1);
            Is("докачивает с места обрыва", ranges.Count >= 3 && ranges.Skip(1).All(r => r != "—" && r != "bytes=0-"), string.Join(", ", ranges));
            async Task<string> Bad(string h, long size) { try { await HomeBrain.Get($"http://127.0.0.1:{port}/m", file + "2", size, h, _ => { }, default); return "принял"; } catch (InvalidOperationException e) { return e.Message; } }
            Is("подменённый файл не принят", (await Bad(new string('0', 64), data.Length)).Contains("не совпал") && !File.Exists(file + "2") && !File.Exists(file + "2.part"));
            Is("файл больше заявленного не принят", (await Bad(hash, 1_500_000)).Contains("больше"));
            using (var stop = new CancellationTokenSource(1)) { try { await HomeBrain.Get($"http://127.0.0.1:{port}/m", file + "3", data.Length, hash, _ => { }, stop.Token); Is("отмена", false); } catch (OperationCanceledException) { Is("отмена", !File.Exists(file + "3")); } }
            web.Stop(); Directory.Delete(dir, true);

            // ---- советы по железу
            string For(double ram, int cores) => HomeBrain.Best(ram, cores).Id;
            Is("8 ГБ — лёгкая", For(7.8, 4) == "qwen3.5-2b", For(7.8, 4));
            Is("16 ГБ и 4 ядра (ноутбук со встройкой) — обычная", For(15.7, 4) == "gemma-4-e2b", For(15.7, 4));
            Is("32 ГБ и 8 ядер — умная", For(31.8, 8) == "gemma-4-e4b", For(31.8, 8));
            Is("4 ГБ — всё равно лёгкая", For(3.9, 2) == "qwen3.5-2b");
            var own = Ai.Find("own");
            foreach (var p in HomeBrain.Picks) Is(p.Id + ": короткие просьбы, без картинок", Ai.Small(own, p.Id) == 1 && Ai.Eyes(own, p.Id) == false, Ai.Size(p.Id));

            // ---- выбрал свой ПК — в интернет само не уходит
            var was = Store.Settings.AiFallback; Store.Settings.AiFallback = "auto";
            Is("не подменяется облаком молча", !Ai.Backups(own).Any() && Ai.Backups(Ai.Find("groq")).Any());
            Store.Settings.AiFallback = was;
            var args = HomeBrain.Args(HomeBrain.Picks[0], false);
            Is("сервер слышен только с этого ПК, пропуск не в командной строке", args.SkipWhile(a => a != "--host").Skip(1).First() == "127.0.0.1" && !args.Any(a => a.Contains(HomeBrain.Pass)));

            // полная установка — только по просьбе: это гигабайты
            if (Environment.GetEnvironmentVariable("NISLAND_HOME_MODEL") is { Length: > 0 } id && HomeBrain.Picks.First(p => p.Id == id) is { Here: false } want)
            {
                var t = System.Diagnostics.Stopwatch.StartNew(); double shown = -1;
                await HomeBrain.Install(want, new Progress<(string What, double Part)>(v => { if (v.Part - shown > 0.02) { shown = v.Part; Log.Info($"home: {v.What} {v.Part * 100:0}%"); } }), default);
                Is("установка целиком", HomeBrain.Installed, $"{t.Elapsed.TotalMinutes:0.0} мин, {Store.Settings.LocalSpeed}, видеокарта: {Store.Settings.LocalGpu}");
            }
            if (!HomeBrain.Installed) { Is("без модели — понятная подсказка", !Ai.Ready(own, out var why) && why.Contains("не скачана"), why); return res; }

            // ---- живая модель
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hi = await Ai.Ask(new[] { new AiMessage("user", "Столица Украины? Ответь одним словом.") }, null, default, own);
            Is("живая: отвечает коротко, без рассуждений", hi.Contains("Ки", StringComparison.OrdinalIgnoreCase) && hi.Length < 20, $"{hi.Trim()} · {sw.Elapsed.TotalSeconds:0.0} с");
            sw.Restart(); hi = await Ai.Ask(new[] { new AiMessage("user", "Скільки буде 17 + 25? Лише число.") }, null, default, own);
            Is("живая: считает", hi.Contains("42") && hi.Length < 20, $"{hi.Trim()} · {sw.Elapsed.TotalSeconds:0.0} с");
            foreach (var c in await Ai.Probe(own, _ => { }, default)) Is("живая: " + c.Name, c.Mark != "bad", c.Say);
            HomeBrain.Stop(); Is("выгружается", !HomeBrain.Running, Store.Settings.LocalSpeed);
            return res;
        }
    }
}
