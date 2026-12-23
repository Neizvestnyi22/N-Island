using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>
        /// Речь на настоящем движке: записи из папки NISLAND_SAY (list.txt — «инструменты|фраза», NN-голос.wav, 16 кГц) проходят через
        /// распознаватель и рефлексы. Микрофон не нужен, команды не выполняются. Движок и язык должны лежать в voice папки данных.
        /// </summary>
        static int VoiceTest(string output)
        {
            var res = new List<string>();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () => { try { await VoiceCheck(res); } catch (Exception e) { res.Add("BAD  " + e); } finally { frame.Continue = false; } }));
            Dispatcher.PushFrame(frame);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static short[] Wav(string file)
        {
            var b = File.ReadAllBytes(file);
            int at = 12;
            while (at + 8 < b.Length && System.Text.Encoding.ASCII.GetString(b, at, 4) != "data") at += 8 + BitConverter.ToInt32(b, at + 4);
            var x = new short[(b.Length - at - 8) / 2];
            Buffer.BlockCopy(b, at + 8, x, 0, x.Length * 2);
            return x;
        }

        static async Task VoiceCheck(List<string> res)
        {
            var dir = Environment.GetEnvironmentVariable("NISLAND_SAY");
            if (dir == null || !Vosk.HasLang("ru")) { res.Add("ok   пропущено: нет записей или движка"); return; }
            var list = File.ReadAllLines(Path.Combine(dir, "list.txt")).Where(l => l.Contains('|')).Select(l => l.Split('|')).ToList();
            for (int i = 0; i < 50 && AppIndex.Apps.Count == 0; i++) await Task.Delay(100);
            var apps = AppIndex.Apps;
            var sw = Stopwatch.StartNew();
            await Task.Run(() => { using var warm = new Vosk.Listener(new[] { "ru" }); });
            res.Add($"ok   язык открыт за {sw.ElapsedMilliseconds} мс");

            const int Step = Mic.Rate / 20;   // 50 мс
            int total = 0, good = 0, same = 0;
            double busy = 0, sound = 0;
            var early = new List<double>();
            // второй круг — та же речь с шумом комнаты (тише голоса примерно в 5 раз)
            int noisy = 0, noisyGood = 0;
            foreach (var (file, noise) in Directory.GetFiles(dir, "*.wav").OrderBy(f => f).SelectMany(f => new[] { (f, false), (f, true) }))
            {
                var row = list[int.Parse(Path.GetFileName(file)[..2])];
                var x = Wav(file);
                if (noise)
                {
                    var rnd = new Random(7);
                    double loud = Math.Sqrt(x.Average(v => (double)v * v)) * 0.2 * Math.Sqrt(3);
                    for (int i = 0; i < x.Length; i++) x[i] = (short)Math.Clamp(x[i] + (rnd.NextDouble() * 2 - 1) * loud, -32768, 32767);
                }
                int voice = Array.FindLastIndex(x, v => Math.Abs((int)v) > 500);
                x = x[..(voice + 1)].Concat(new short[Mic.Rate * 7 / 10]).ToArray();
                var did = new List<string>();
                int done = 0, from = 0; Reflex.Act last = null; double first = -1; string text = "", heard = ""; int since = 0;
                void Try(string t, bool final, bool still, int at)
                {
                    var w = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    done = Reflex.Grown(w, from, done, last, apps, final);
                    while (done < w.Length)
                    {
                        var act = Reflex.Parse(string.Join(' ', w.Skip(done)), apps, final);
                        if (act == null || !act.Whole && !final && !still) break;
                        from = done; last = act;
                        done += Math.Max(1, act.Words);
                        did.Add(act.Tool == "app_open" ? "open" : act.Tool == "browser_open" ? "browser" : act.Tool == "timer_start" ? "timer" : act.Tool);
                        if (first < 0) first = (at - voice) * 1000.0 / Mic.Rate;
                    }
                    if (final && done < w.Length && !Reflex.Empty(string.Join(' ', w.Skip(done)))) did.Add(Reflex.Loose(string.Join(' ', w.Skip(done))) is { } free ? free.Tool : "ai");
                    if (final) { heard = (heard + " " + t).Trim(); done = 0; last = null; }
                }
                sw.Restart();
                using (var l = new Vosk.Listener(new[] { "ru" }))
                {
                    for (int i = 0; i + Step <= x.Length; i += Step)
                    {
                        if (l.Push(x[i..(i + Step)], Step) is { } said) { if (said.Final) { Try(said.Text, true, true, i); text = ""; } else { text = said.Text; since = i; Try(text, false, false, i); } }
                        else if (text != "" && i - since > Mic.Rate * 26 / 100) Try(text, false, true, i);
                    }
                    if (l.Finish() is { Length: > 0 } end) Try(end, true, true, x.Length);
                }
                busy += sw.Elapsed.TotalSeconds; sound += (double)x.Length / Mic.Rate;
                if (noise) { noisy++; if (string.Join(' ', did) == row[0]) noisyGood++; continue; }
                total++;
                bool ok = string.Join(' ', did) == row[0];
                if (ok) { good++; if (first > -1) early.Add(first); }
                if (heard == row[1]) same++;
                if (!ok || heard != row[1]) res.Add($"{(ok ? "ok  " : "МИМО")} «{row[1]}» → «{heard}» [{string.Join(' ', did)}]");
            }
            res.Add($"{(good >= total * 0.9 ? "ok  " : "BAD ")} команды поняты: {good} из {total}, слово в слово: {same}");
            res.Add($"{(noisyGood >= noisy * 0.8 ? "ok  " : "BAD ")} с шумом комнаты: {noisyGood} из {noisy}");
            if (early.Count > 0) res.Add($"ok   первая команда через {early.Average():0} мс от конца речи в среднем (минус — раньше), у {early.Count(e => e <= 0)} из {early.Count} — раньше конца фразы");
            res.Add($"{(busy < sound / 3 ? "ok  " : "BAD ")} распознавание занимает {busy / sound * 100:0}% длительности речи");

            // весь путь целиком, в темпе живой речи
            var ran = new List<(string Tool, long At)>();
            var clock = Stopwatch.StartNew();
            Slipstream.TestRun = (t, a) => { lock (ran) ran.Add((t, clock.ElapsedMilliseconds)); return Task.CompletedTask; };
            Store.Settings.SlipVoice = false; Store.Settings.SlipKnown = true; Store.Settings.AiFallback = "none"; Store.Settings.SlipSee = false; Store.Settings.SlipProvider = "none";
            Slipstream.TestStart();
            var lag = new List<long>();
            foreach (var n in new[] { "00-0", "04-1", "06-0", "09-1", "12-0", "15-1", "20-0", "25-1" })
            {
                var x = Wav(Path.Combine(dir, n + ".wav"));
                int voice = Array.FindLastIndex(x, v => Math.Abs((int)v) > 500);
                x = x[..(voice + 1)].Concat(new short[Mic.Rate * 7 / 10]).ToArray();
                lock (ran) ran.Clear();
                long t0 = clock.ElapsedMilliseconds;
                await Task.Run(async () =>
                {
                    using var l = new Vosk.Listener(new[] { "ru" });
                    for (int i = 0; i + Step <= x.Length; i += Step)
                    {
                        while (clock.ElapsedMilliseconds - t0 < i * 1000L / Mic.Rate) await Task.Delay(5);
                        if (l.Push(x[i..(i + Step)], Step) is { } said) Slipstream.TestHear(said.Text, said.Final);
                    }
                    if (l.Finish() is { Length: > 0 } end) Slipstream.TestHear(end, true);
                });
                await Task.Delay(120); await Slipstream.TestIdle;
                long tail = t0 + voice * 1000L / Mic.Rate;
                lock (ran) if (ran.Count > 0) lag.Add(ran[^1].At - tail); else res.Add("МИМО в живом темпе: " + list[int.Parse(n[..2])][1]);
            }
            Slipstream.TestRun = null; Slipstream.Stop();
            res.Add($"{(lag.Count >= 7 ? "ok  " : "BAD ")} живой темп: {lag.Count} из 8, последняя команда через {(lag.Count == 0 ? 0 : lag.Average()):0} мс после конца речи (от {lag.DefaultIfEmpty().Min()} до {lag.DefaultIfEmpty().Max()})");
        }
    }
}
