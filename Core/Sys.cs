using System;
using System.IO;
using System.Runtime.InteropServices;

// Библиотеки Windows берём только из System32: подложенная рядом с exe (например, в «Загрузках») user32.dll или amsi.dll не загрузится.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace NIsland.Core
{
    /// <summary>Полные пути к утилитам Windows: по короткому имени Windows сначала ищет файл рядом с программой и в текущей папке.</summary>
    public static class Sys
    {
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
            })
                if (p != null && File.Exists(p)) return p;
            return name;
        }
    }
}
