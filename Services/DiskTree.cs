using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Карта места на диске. Обход, подсчёт и сравнение файлов — в ядре (native/src/tree.rs): диск читается один раз, а потом
    /// папки, большие файлы, дубликаты и пустые папки берутся из готовой карты. Память карты возвращается в Dispose.
    /// </summary>
    public sealed unsafe class DiskTree : IDisposable
    {
        public record Folder(int Id, long Bytes, long Files, string Name);
        public record Item(long Bytes, DateTime Changed, string Path)
        {
            public string Name => System.IO.Path.GetFileName(Path);
            public string Dir => System.IO.Path.GetDirectoryName(Path);
        }
        public record Kind(string Ext, long Bytes, long Count);

        /// <summary>Меньше этого файлы только считаются, но поимённо не запоминаются.</summary>
        const long Known = 256 << 10;

        readonly object _gate = new();
        long* _progress = (long*)NativeMemory.AllocZeroed(3, sizeof(long));   // файлов, байтов, «хватит»
        IntPtr _tree;
        bool _closed;

        public long Files { get; private set; }
        public long Bytes { get; private set; }
        public string[] Roots { get; }
        public TimeSpan Took { get; private set; }

        public DiskTree(params string[] roots) => Roots = roots;

        /// <summary>Сколько уже прочитано. Во время сравнения дубликатов байты растут дальше.</summary>
        public (long Files, long Bytes) Progress => _closed || _progress == null ? (Files, Bytes) : (System.Threading.Volatile.Read(ref _progress[0]), System.Threading.Volatile.Read(ref _progress[1]));

        public void Stop() { if (!_closed && _progress != null) System.Threading.Volatile.Write(ref _progress[2], 1); }

        /// <summary>Обойти папки. false — остановили или ядра нет.</summary>
        public Task<bool> Walk(bool hidden = true) => Task.Run(() =>
        {
            lock (_gate)
            {
                if (_closed || Roots.Length == 0) return false;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _tree = Rust.TreeWalk(string.Join('\0', Roots), Known, hidden ? 0u : (uint)(FileAttributes.Hidden | FileAttributes.System), _progress);
                Took = sw.Elapsed;
                (Files, Bytes) = (_progress[0], _progress[1]);
                return _tree != IntPtr.Zero && _progress[2] == 0;
            }
        });

        List<string[]> Ask(int what, int id, int top, int parts)
        {
            string text;
            lock (_gate)
            {
                if (_closed || _tree == IntPtr.Zero) return new();
                text = Rust.TreeAsk(_tree, what, id, top, _progress);
            }
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t', parts)).Where(p => p.Length == parts).ToList();
        }

        static DateTime When(string s) { try { return DateTime.FromFileTime(long.Parse(s)); } catch { return default; } }

        /// <summary>Папки внутри папки (0 — сами корни), самые большие первыми.</summary>
        public Task<List<Folder>> Folders(int id, int top = 80) => Task.Run(() =>
            Ask(0, id, top, 4).Select(p => new Folder(int.Parse(p[0]), long.Parse(p[1]), long.Parse(p[2]), p[3])).ToList());

        /// <summary>Большие файлы: прямо в папке или вместе с вложенными (id 0 — везде).</summary>
        public Task<List<Item>> Big(int id = 0, bool deep = true, int top = 60) => Task.Run(() =>
            Ask(deep ? 2 : 1, id, top, 3).Select(p => new Item(long.Parse(p[0]), When(p[1]), p[2])).ToList());

        public Task<List<Kind>> Kinds(int top = 40) => Task.Run(() =>
            Ask(3, 0, top, 3).Select(p => new Kind(p[2], long.Parse(p[0]), long.Parse(p[1]))).ToList());

        /// <summary>Пустые папки, вложенные раньше внешних.</summary>
        public Task<List<string>> Empty(int top = 500) => Task.Run(() => Ask(4, 0, top, 1).Select(p => p[0]).Where(d => !Guarded(d) && !Working(d)).ToList());

        /// <summary>Группы одинаковых по содержимому файлов; первый в группе — самый старый.</summary>
        public Task<List<List<Item>>> Twins(int groups = 100) => Task.Run(() =>
            Ask(5, 0, groups, 4).GroupBy(p => p[0]).Select(g => g.Select(p => new Item(long.Parse(p[1]), When(p[2]), p[3])).ToList()).ToList());

        public void Dispose()
        {
            Stop();
            // ждать обход в потоке окна нельзя: он закончится сам и сразу отпустит карту
            Task.Run(() =>
            {
                lock (_gate)
                {
                    if (_closed) return;
                    _closed = true;
                    Rust.TreeFree(_tree);
                    _tree = IntPtr.Zero;
                    NativeMemory.Free(_progress);
                    _progress = null;
                }
            });
        }

        // ------------------------------------------------------------------

        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        /// <summary>Личные папки человека: без повторов и без папок внутри друг друга.</summary>
        public static string[] Personal()
        {
            var all = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(Home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Select(d => d.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return all.Where(d => !all.Any(o => o.Length < d.Length && d.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))).ToArray();
        }

        static readonly string[] Workshop = { ".git", ".svn", ".hg", ".vs", ".idea", ".venv", "venv", "node_modules", "bin", "obj", "build", "target", "dist", "__pycache__" };

        /// <summary>Папка внутри проекта или хранилища Git: пустые там бывают нарочно, и без них что-то перестаёт работать.</summary>
        static bool Working(string path) => path.Split('\\').Any(p => p.StartsWith('.') || Workshop.Contains(p, StringComparer.OrdinalIgnoreCase));

        static readonly string[] System_ = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Path.Combine(Home, "AppData"),
        }.Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        /// <summary>Файлы Windows и программ: показываем, но кнопки «В корзину» рядом нет — без них что-нибудь сломается.</summary>
        public static bool Guarded(string path)
        {
            if (System_.Any(d => path.Equals(d, StringComparison.OrdinalIgnoreCase) || path.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))) return true;
            var rest = path[(Path.GetPathRoot(path)?.Length ?? 0)..];
            // прямо в корне системного диска: подкачка, загрузчик; служебные папки начинаются с «$»
            return rest.StartsWith('$') || rest.StartsWith("System Volume Information", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("Recovery", StringComparison.OrdinalIgnoreCase)
                || !rest.Contains('\\') && path.StartsWith(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
        }
    }
}
