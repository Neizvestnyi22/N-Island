using System;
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
        /// <summary>Живой голос: установка, все три языка, скорость, память, отмена и удаление. Звук не проигрывается.</summary>
        static int TongueTest(string output)
        {
            var dir = Path.GetDirectoryName(output);
            var sb = new StringBuilder(); int bad = 0;
            void Is(string what, bool good, object got = null) { if (!good) bad++; sb.AppendLine((good ? "ok   " : "BAD  ") + what + (got == null ? "" : "  ← " + got)); }
            Is("числа словами", Rust.Spoken("Заряд 87%, 15:30", "ru") == "Заряд восемьдесят семь процентов, пятнадцать тридцать", Rust.Spoken("Заряд 87%, 15:30", "ru"));
            Is("язык", Tongue.Lang("Відкрив") == "uk" && Tongue.Lang("Открыл объект") == "ru" && Tongue.Lang("Done") == "en" && Tongue.Lang("Готово", "uk") == "uk" && Tongue.Lang("Готово", "ru") == "ru");
            Is("без скачанного голоса молчит, а не падает", Tongue.Installed || Tongue.Say("Привет", 1) == null);
            var loud = Tongue.Wav(Enumerable.Range(0, 44100).Select(i => 2f * MathF.Sin(i * 0.03f)).ToArray(), 44100); int top = 0; for (int i = 44; i + 1 < loud.Length; i += 2) top = Math.Max(top, Math.Abs((int)BitConverter.ToInt16(loud, i)));
            Is("пики не хрипят", top is > 3000 and < 32500, top);
            Pump(async () =>
            {
                using (var early = new CancellationTokenSource(300))
                    try { await Tongue.Install(null, early.Token); Is("отмена", Tongue.Installed); } catch (OperationCanceledException) { Is("отмена не оставляет мусора", Directory.GetFileSystemEntries(Path.Combine(Store.Dir, "voice"), "*.part").Length == 0); }
                var sw = System.Diagnostics.Stopwatch.StartNew(); await Tongue.Install(new Progress<double>(), default);
                long size = new DirectoryInfo(Path.Combine(Store.Dir, "voice")).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.DirectoryName.Contains("sherpa") || f.DirectoryName.Contains("supertonic")).Sum(f => f.Length);
                Is("установка", Tongue.Installed, $"{sw.Elapsed.TotalSeconds:0} с, на диске {size / 1_000_000} МБ"); Is("заявленный размер верный", Math.Abs(size / 1_000_000 - Tongue.Disk) <= 4, Tongue.Disk);
                foreach (var (lang, text) in new[] { ("ru", "Открыл настройки. Теперь нажми на кнопку «Параметры» справа вверху."), ("uk", "Відкрив налаштування. Тепер натисни кнопку «Параметри» праворуч угорі."), ("en", "I opened the settings. Now press the Options button at the top right."), ("ru", "Готово.") })
                {
                    var v = await Task.Run(() => Tongue.Say(text, 1.1, 0, lang));
                    Is("речь " + lang, v != null && v.Seconds > 0.4, v == null ? null : $"{v.Seconds:0.0} с речи за {v.Ms} мс, шагов {v.Steps}");
                    if (v != null) File.WriteAllBytes(Path.Combine(dir, $"tongue-{lang}-{text.Length}.wav"), v.Wav);
                }
                foreach (var odd in new[] { "", "…", "🎉", new string('а', 900), "a\0b", "<b>\"{}[]" }) await Task.Run(() => Tongue.Say(odd, 1));
                Is("странный текст не роняет", true);
                Tongue.Remove(); Is("удаляется", !Tongue.Installed); return 0;
            });
            File.WriteAllText(output, sb.ToString());
            return bad;
        }
    }
}
