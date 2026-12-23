using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Проверка настроек Windows (только чтение) и возврат файлов из карантина прошлых версий.</summary>
        static int SafetyTest(string output)
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (ok || extra == null ? "" : "  ← " + extra));
            var audit = Task.Run(WinSafety.Audit).GetAwaiter().GetResult();
            Is("настройки Windows прочитаны", audit.Count >= 4 && audit.All(a => a.Title.Length > 3 && a.Level is >= 0 and <= 2), audit.Count);
            Is("путь из команды автозагрузки", WinSafety.ExeFromCommand("\"C:\\A b\\c.exe\" -x") == @"C:\A b\c.exe" && WinSafety.ExeFromCommand(@"C:\t\d.exe /q") == @"C:\t\d.exe");

            var root = Directory.CreateTempSubdirectory("ni-old-q").FullName; var was = OldQuarantine.Root;
            try
            {
                OldQuarantine.Root = Path.Combine(root, "av"); var q = Path.Combine(OldQuarantine.Root, "quarantine"); Directory.CreateDirectory(q);
                var key = Encoding.ASCII.GetBytes("N-Island quarantine: not executable"); var data = new byte[300_001]; new Random(4).NextBytes(data);
                var home = Path.Combine(root, "мой файл.txt");
                void Put(string id, bool list)
                {
                    File.WriteAllBytes(Path.Combine(q, id + ".q"), data.Select((b, i) => (byte)(b ^ key[i % key.Length])).ToArray());
                    var it = new { Id = id, Original = home, Sha256 = "x", Reason = "проверка", At = DateTime.Now, Size = data.Length };
                    File.WriteAllText(Path.Combine(q, list ? "index.json" : id + ".json"), list ? JsonSerializer.Serialize(new[] { it }) : JsonSerializer.Serialize(it));
                }
                Put("a1", false); Put("b2", true); File.WriteAllText(Path.Combine(q, "bad.json"), "{"); File.WriteAllText(Path.Combine(q, "..x.json"), "{\"Id\":\"..\\\\x\"}");
                File.WriteAllText(Path.Combine(OldQuarantine.Root, "hashes.txt"), "1");
                OldQuarantine.Tidy();
                Is("лишняя база удалена, карантин цел", !File.Exists(Path.Combine(OldQuarantine.Root, "hashes.txt")) && OldQuarantine.All().Count == 2, OldQuarantine.All().Count);
                Is("файл вернулся целым", OldQuarantine.Restore("a1") == null && File.ReadAllBytes(home).SequenceEqual(data));
                Is("занятое имя не затирается", OldQuarantine.Restore("b2") == null && File.ReadAllBytes(Path.Combine(root, "мой файл (1).txt")).SequenceEqual(data));
                Is("карантин пуст", OldQuarantine.All().Count == 0 && OldQuarantine.Restore("a1") != null);
            }
            finally { OldQuarantine.Root = was; Directory.Delete(root, true); }
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
