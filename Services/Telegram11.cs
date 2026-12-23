using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  Проверка встроенным Защитником Windows из Telegram.
    // =====================================================================
    public partial class TelegramHub
    {
        /// <summary>Быстрая проверка встроенным Защитником Windows по кнопке.</summary>
        string Av2()
        {
            if (Need("control") is { } no) return no;
            if (_wdScanning) return T("Проверка Защитником Windows уже идёт");
            _wdScanning = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Message(T("🛡 Защитник Windows: быстрая проверка… (обычно 2–10 минут)"));
                    var (res, _) = await WindowsDefenderScan();
                    await Message(res);
                }
                catch (Exception e) { await Message("⚠️ " + H(e.Message)); }
                finally { _wdScanning = false; }
            });
            return T("🛡 Проверка запущена");
        }

        static bool _wdScanning;

        static string MpCmdRun()
        {
            var a = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
            if (File.Exists(a)) return a;
            try
            {
                var plat = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
                return Directory.GetDirectories(plat).OrderByDescending(d => d).Select(d => Path.Combine(d, "MpCmdRun.exe")).FirstOrDefault(File.Exists);
            }
            catch { return null; }
        }

        /// <summary>Быстрая проверка встроенным Защитником Windows (MpCmdRun). Код 0 — чисто, 2 — найдены угрозы.</summary>
        static async Task<(string Text, bool Threats)> WindowsDefenderScan()
        {
            var exe = MpCmdRun();
            if (exe == null) return (T("Защитник Windows не найден (может, стоит другой антивирус)"), false);
            return await Task.Run(() =>
            {
                var psi = new System.Diagnostics.ProcessStartInfo(NIsland.Core.Sys.Exe(exe), "-Scan -ScanType 1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using var p = System.Diagnostics.Process.Start(psi);
                var outp = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(40 * 60 * 1000)) { try { p.Kill(true); } catch { } return (T("Проверка Защитником не уложилась в 40 минут"), false); }
                var text = outp.Result ?? "";
                return p.ExitCode switch
                {
                    0 => (T("🛡 Защитник Windows: угроз не найдено ✓"), false),
                    2 => (T("🔴 Защитник Windows нашёл угрозы и обработал их сам. Подробности — «Безопасность Windows → Журнал защиты» на ПК."), true),
                    _ => ("⚠️ " + T("Защитник Windows не смог проверить") + $" (код {p.ExitCode}): " + H(Cut(text.Trim(), 300)), false),
                };
            });
        }
    }
}
