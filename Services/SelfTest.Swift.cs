using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Размытие, быстрый поиск и подбор текста песен: ядро на Rust и запасной код C# отвечают одинаково, и насколько ядро быстрее.</summary>
        static int SwiftTest(string output)
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra) => res.Add((ok ? "ok   " : "BAD  ") + name + "  ← " + extra);
            double Time(Action f)
            {
                f(); f();
                var all = new List<double>();
                for (int k = 0; k < 15; k++) { var sw = Stopwatch.StartNew(); int n = 0; do { f(); n++; } while (sw.ElapsedMilliseconds < 12); all.Add(sw.Elapsed.TotalMilliseconds * 1000 / n); }
                all.Sort(); return all[7];
            }
            string Gain(double slow, double fast) => $"C# {slow:0.#} мкс, Rust {fast:0.#} мкс — в {slow / fast:0.0} раза";
            if (!Rust.On) { File.WriteAllText(output, "BAD  ядра нет: " + Rust.Why); return 1; }

            // быстрый поиск
            for (int i = 0; i < 50 && AppIndex.Apps.Count == 0; i++) System.Threading.Thread.Sleep(100);
            var names = AppIndex.Apps.Select(a => a.Name).Concat(new[] { "Telegram Desktop", "Visual Studio Code", "Диспетчер задач", "Bluetooth и устройства", "Wi-Fi", "«Кавычки» (скобки)", "Ёлка-Иголка", "Панель керування" }).ToList();
            var asks = new[] { "tel", "телеграм", "ntktuhfv", "vsc", "vscode", "code", "диспетчер", "блю", "wi", "-", "ёлка", "скобки", "dbpjhc", "зщцукырудд", "п", "настр", "chrome", "хром" };
            int off = 0; string first = "";
            foreach (var q in asks)
            {
                var r = Rust.Find(q, names, false);
                for (int i = 0; i < names.Count; i++) { double s = SpotlightWindow.MatchSlow(names[i], q); if (Math.Abs(s - r[i]) > 0.01) { off++; if (first == "") first = $"«{q}» / «{names[i]}»: {s:0.##} и {r[i]:0.##}"; } }
            }
            Is("быстрый поиск: ответы совпадают", off == 0, off == 0 ? $"{asks.Length * names.Count} сравнений" : $"{off} отличий, {first}");
            int at = 0;
            Is("быстрый поиск: одна буква", true, Gain(Time(() => { var q = asks[at++ % asks.Length]; foreach (var n in names) SpotlightWindow.MatchSlow(n, q); }), Time(() => Rust.Find(asks[at++ % asks.Length], names, true))) + $" на {names.Count} названий");
            Is("опечатка находится", Rust.Find("телегарм", new[] { "Telegram" }, true)[0] > 0, "телегарм → Telegram");

            // тексты песен
            var songs = new (string T, string A, double D)[] { ("Numb", "Linkin Park", 187), ("Numb (Live)", "LINKIN PARK feat. Jay-Z", 205), ("Кукушка", "Кино", 399), ("Kukushka", "Kino", 398), ("Кукушка", "Полина Гагарина", 180), ("Déjà Vu", "Beyoncé", 240), ("Deja vu", "Beyonce & JAY-Z", 241),
                ("Їхали козаки", "Козак Систем", 200), ("Йога", "Земфира", 150), ("Хочешь?", "Zemfira", 190), ("Хочешь", "Земфира", 191), ("Stan", "Eminem, Dido", 404), ("Stan [HD]", "eminem", 0), ("", "", 0), ("X", "x", 60), ("夜に駆ける", "YOASOBI", 261), ("One More Time", "Daft Punk", 320), ("One More Time (Radio Edit", "Daft  Punk / Romanthony", 235), ("Featherweight", "Fleet Foxes", 260) };
            off = 0; first = "";
            foreach (var w in songs) foreach (var g in songs)
            {
                bool a = true, b = true;
                double x = LyricsService.ScoreSlow(w.T, w.A, w.D, g.T, g.A, g.D, ref a);
                var r = Rust.Song(w.T, w.A, w.D, g.T, g.A, g.D).Value; b = r.Synced;
                if (Math.Abs(x - r.Score) > 0.01 || a != b) { off++; if (first == "") first = $"«{w.T}» {w.A} / «{g.T}» {g.A}: {x:0.##} {a} и {r.Score:0.##} {b}"; }
            }
            Is("тексты песен: ответы совпадают", off == 0, off == 0 ? $"{songs.Length * songs.Length} пар" : $"{off} отличий, {first}");
            bool sync = true;
            Is("тексты песен: 19 кандидатов", true, Gain(Time(() => { foreach (var g in songs) LyricsService.ScoreSlow("Numb", "Linkin Park", 187, g.T, g.A, g.D, ref sync); }), Time(() => { foreach (var g in songs) Rust.Song("Numb", "Linkin Park", 187, g.T, g.A, g.D); })));

            // размытие
            var rnd = new Random(3);
            var pic = Enumerable.Range(0, 96 * 96).Select(_ => rnd.Next(0x1000000)).ToArray();
            int[] p1 = (int[])pic.Clone(), p2 = (int[])pic.Clone();
            Rust.Soft(p1, 96, 96, 7, 3, 1.55); Backdrop.SoftenSlow(p2, 96, 96, 7, 1.55);
            int far = p1.Zip(p2, (a, b) => Math.Max(Math.Abs((a >> 16 & 255) - (b >> 16 & 255)), Math.Max(Math.Abs((a >> 8 & 255) - (b >> 8 & 255)), Math.Abs((a & 255) - (b & 255))))).Max();
            Is("размытие: та же картинка", far <= 1, $"наибольшая разница цвета {far} из 255");
            Is("размытие обложки", true, Gain(Time(() => Backdrop.SoftenSlow((int[])pic.Clone(), 96, 96, 7, 0)), Time(() => Rust.Soft((int[])pic.Clone(), 96, 96, 7, 3, 0))));

            // тающие края
            const int n = 800 * 450;
            var src = Enumerable.Range(0, n).Select(_ => { uint a = (uint)rnd.Next(256); return a << 24 | (uint)rnd.Next((int)a + 1) << 16 | (uint)rnd.Next((int)a + 1) << 8 | (uint)rnd.Next((int)a + 1); }).ToArray();
            byte[] e = new byte[n], pool = new byte[n]; rnd.NextBytes(e); rnd.NextBytes(pool);
            uint[] m1 = new uint[n], m2 = new uint[n];
            Rust.Melt(src, m1, e, pool, 0x112233, 215); NIsland.Controls.Visualizer.MeltSlow(src, m2, e, pool, 0x112233, 215);
            Is("тающие края: та же картинка", m1.AsSpan().SequenceEqual(m2), "800×450");
            Is("тающие края, кадр плеера", true, Gain(Time(() => NIsland.Controls.Visualizer.MeltSlow(src, m2, e, pool, 0x112233, 215)), Time(() => Rust.Melt(src, m1, e, pool, 0x112233, 215))));

            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
