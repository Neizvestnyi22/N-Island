using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        static int FontsTest(bool all, string output)
        {
            // шрифты рисуем в потоке интерфейса, а качаем в фоне — поэтому крутим очередь сообщений, пока проверка идёт
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var job = FontsCheck(all);
            job.ContinueWith(_ => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            System.IO.File.WriteAllLines(output, job.Result);
            return job.Result.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        /// <summary>Каталог шрифтов: скачать несколько семейств во временную папку и убедиться, что WPF видит одно семейство, вес и кириллицу.</summary>
        static async Task<List<string>> FontsCheck(bool all)
        {
            var log = new List<string>();
            var pick = all ? FontStore.All : FontStore.All.Where(f => f.Id is "manrope" or "press-start-2p" or "m-plus-rounded-1c" or "source-sans-3").ToArray();
            foreach (var part in pick.Chunk(6))
            {
                var errors = await Task.WhenAll(part.Select(async f => (Font: f, Error: all ? (await FontStore.Preview(f) == null ? "нет образца" : null) : await FontStore.Install(f))));
                foreach (var (f, error) in errors)
                {
                    if (error != null) { log.Add($"BAD {f.Id}: {error}"); continue; }
                    var family = all ? await FontStore.Preview(f) : FontStore.Get("store:" + f.Id);
                    foreach (var (ch, w) in new[] { ('g', 400), ('Ї', 400), ('Я', 700) })
                    {
                        // какой файл на самом деле рисует букву
                        var text = new FormattedText(ch.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, FontWeight.FromOpenTypeWeight(w), FontStretches.Normal), 40, Brushes.White, 1);
                        var plain = new FormattedText(ch.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeight.FromOpenTypeWeight(w), FontStretches.Normal), 40, Brushes.White, 1);
                        bool own = System.Math.Abs(text.WidthIncludingTrailingWhitespace - plain.WidthIncludingTrailingWhitespace) > 0.01 || text.BuildGeometry(default).ToString() != plain.BuildGeometry(default).ToString();
                        if (!own) log.Add($"BAD {f.Id}: «{ch}» {w} рисует системный шрифт");
                    }
                }
            }
            log.Add($"проверено {pick.Length}");
            return log;
        }
    }
}
