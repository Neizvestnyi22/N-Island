using System;
using System.IO;
using System.Runtime.InteropServices;

namespace NIsland.Services
{
    /// <summary>
    /// Корзина Windows. Удаляем только так, чтобы можно было вернуть: на флешках и сетевых дисках корзины нет — Windows стёрла бы
    /// файл насовсем, поэтому туда не лезем. Если файл не помещается в корзину, Windows сама спросит, прежде чем стирать.
    /// </summary>
    public static class Trash
    {
        const uint Delete = 3;
        const ushort Silent = 0x4, NoConfirm = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WarnNuke = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Op64 { public IntPtr Hwnd; public uint Func; public string From, To; public ushort Flags; public int Aborted; public IntPtr Map; public string Title; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        struct Op32 { public IntPtr Hwnd; public uint Func; public string From, To; public ushort Flags; public int Aborted; public IntPtr Map; public string Title; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int Run64(ref Op64 op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int Run32(ref Op32 op);

        /// <summary>Отправить файл или папку в корзину. null — получилось, иначе — почему нет.</summary>
        public static string Send(string path)
        {
            if (SelfTest.Dry) return "Проверочный запуск: ничего не удаляем";
            try
            {
                path = Path.GetFullPath(path);
                if (!File.Exists(path) && !Directory.Exists(path)) return "Файла уже нет";
                var root = Path.GetPathRoot(path);
                if (path.TrimEnd('\\').Length <= root.TrimEnd('\\').Length) return "Это целый диск";
                if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed) return "На этом диске нет корзины — удали файл сам в Проводнике";
                const ushort flags = Silent | NoConfirm | AllowUndo | NoErrorUi | WarnNuke;
                int code, stopped;
                if (IntPtr.Size == 8) { var op = new Op64 { Func = Delete, From = path + "\0", Flags = flags }; code = Run64(ref op); stopped = op.Aborted; }
                else { var op = new Op32 { Func = Delete, From = path + "\0", Flags = flags }; code = Run32(ref op); stopped = op.Aborted; }
                if (stopped != 0) return "Удаление отменено";
                return code == 0 ? null : code is 0x20 or 0x21 ? "Файл занят другой программой" : code is 5 or 0x78 ? "Нет прав на этот файл" : $"Windows не смогла (код {code})";
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
