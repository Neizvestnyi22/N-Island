using System;
using System.IO;
using System.Text;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Звуки без проигрывания: уровень, длина и время синтеза каждой темы, а также тихие часы, глушение и звуки приложений.</summary>
        static int SoundTest(string output)
        {
            var sb = new StringBuilder();
            int bad = 0;
            void Check(string name, bool ok) { if (!ok) bad++; sb.AppendLine((ok ? "ok " : "PROBLEM ") + name); }
            foreach (var m in Sound.Measure())
            {
                bool ok = m.Peak is > 0.5 and < 1.001 && m.Rms > 0.01 && m.Seconds < 6 && m.End < 0.01 && !double.IsNaN(m.Rms);
                if (!ok) bad++;
                sb.AppendLine($"{(ok ? "ok" : "PROBLEM")} {m.Key,-10} peak {m.Peak:0.00} rms {m.Rms:0.000} {m.Seconds:0.00} s end {m.End:0.0000} · {m.Ms} ms");
            }
            DateTime At(int h) => new(2026, 12, 22, h, 30, 0);
            Check("quiet 23-7", IslandWindow.QuietHour(At(23), 23, 7) && IslandWindow.QuietHour(At(3), 23, 7) && !IslandWindow.QuietHour(At(7), 23, 7) && !IslandWindow.QuietHour(At(12), 23, 7));
            Check("quiet 13-15", IslandWindow.QuietHour(At(13), 13, 15) && !IslandWindow.QuietHour(At(15), 13, 15) && !IslandWindow.QuietHour(At(5), 5, 5));
            IslandWindow.Mute("A=B app", TimeSpan.FromHours(1));
            IslandWindow.Mute("Old", TimeSpan.FromSeconds(-5));
            IslandWindow.Mute("Always", TimeSpan.MaxValue);
            var muted = IslandWindow.Muted();
            Check("mute", muted.ContainsKey("a=b APP") && !muted.ContainsKey("Old") && muted["Always"] == DateTime.MaxValue);
            IslandWindow.Mute("Always", null);
            Check("unmute", !IslandWindow.Muted().ContainsKey("Always"));
            Sound.SetForApp("Telegram", "drop"); Sound.SetForApp("Discord", @"file:C:\\x=1.wav"); Sound.SetForApp("Telegram", "pop");
            Check("app sounds", Sound.ForApp("telegram") == "pop" && Sound.ForApp("Discord") == @"file:C:\\x=1.wav" && Sound.ForApp("Slack") == null);
            Sound.SetForApp("Telegram", null);
            Check("app sound removed", Sound.ForApp("Telegram") == null);
            foreach (var (q, want) in new[]
            {
                ("громкость 40", "Громкость 40%"), ("яркость 130", "Яркость 100%"), ("вода", "Выпил воды: 250 мл"), ("вода 300", "Выпил воды: 300 мл"), ("событие завтра в 15:00 врач", "Новое событие"),
                ("сон 30", "Остановить музыку через 30 мин"), ("тише telegram", "Тише на час"), ("пароль 24", "Новый пароль · 24"), ("случайное 5-5", "5"), ("дней до 31.12", " "), ("монетка", ""),
                ("тема океан", "Тема: Океан"), ("персонаж лис", "Персонаж"), ("дождь", "Фоновый звук: Дождь"), ("шум волны", "Фоновый звук: Волны"),
            })
            {
                var got = SpotlightWindow.TestQuick(q);
                Check($"«{q}» → {(got.Count == 0 ? "—" : got[0])}", got.Count > 0 && got[0].StartsWith(want.Trim()));
            }
            Check("обычные слова не ловятся", SpotlightWindow.TestQuick("chrome").Count == 0 && SpotlightWindow.TestQuick("до свидания").Count == 0);
            sb.AppendLine("problems=" + bad);
            File.WriteAllText(output, sb.ToString());
            return bad;
        }
    }
}
