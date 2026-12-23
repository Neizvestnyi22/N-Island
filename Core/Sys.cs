using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// Библиотеки Windows берём только из System32: подложенная рядом с exe (например, в «Загрузках») user32.dll или amsi.dll не загрузится.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace NIsland.Core
{
    /// <summary>Полные пути к утилитам Windows: по короткому имени Windows сначала ищет файл рядом с программой и в текущей папке.</summary>
    public static class Sys
    {
        /// <summary>
        /// 32-битной программе на 64-битной Windows вместо System32 подсовывают SysWOW64: PowerShell там без списка программ, powercfg — без отчётов.
        /// Только для запуска без прав администратора: служба, которая их выдаёт, папки Sysnative не видит.
        /// </summary>
        public static string Native(string name)
        {
            if (Environment.Is64BitProcess || !Environment.Is64BitOperatingSystem) return Exe(name);
            var p = Exe(name).Replace(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative"), StringComparison.OrdinalIgnoreCase)
                .Replace(Environment.SystemDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative"), StringComparison.OrdinalIgnoreCase);
            return File.Exists(p) ? p : Exe(name);
        }

        public static string Exe(string name)
        {
            if (string.IsNullOrEmpty(name) || Path.IsPathRooted(name)) return name;
            var file = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var p in new[]
            {
                file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? Path.Combine(win, file) : null,
                file.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", file) : null,
                Path.Combine(Environment.SystemDirectory, file),
                Path.HasExtension(name) ? Path.Combine(Environment.SystemDirectory, name) : null,   // devmgmt.msc и другие оснастки
                // winget и прочие программы из Microsoft Store
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", file),
            })
                if (p != null && File.Exists(p)) return p;
            return name;
        }

        /// <summary>Этот ПК или домашняя сеть: туда можно и по http, наружу — только https.</summary>
        public static bool IsLocalNet(string host)
        {
            host = (host ?? "").Trim('[', ']').ToLowerInvariant();
            if (host == "") return false;
            if (!System.Net.IPAddress.TryParse(host, out var ip))
                return !host.Contains('.') || new[] { ".local", ".lan", ".home", ".internal", ".home.arpa", ".localhost", ".test", ".ts.net" }.Any(host.EndsWith);
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (System.Net.IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return true;
            var b = ip.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127);
        }
    }
}
