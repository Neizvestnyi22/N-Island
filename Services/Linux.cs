using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Компьютер агента: маленький Linux внутри приложения. Необязательный — пока его не поставили, ничего не скачано и не запущено.
    /// Процессор, память и диск свои (native/src/box): права администратора и виртуализация не нужны.
    /// Файлов Windows он не видит, портов не открывает; в интернет ходит только через <see cref="Gate"/>.
    /// </summary>
    static partial class Linux
    {
        const string Url = "https://github.com/Neizvestnyi22/N-Island/releases/download/linux-1/linux-1.nibox";
        /// <summary>Отпечаток пакета: подменённый или недокачанный не распакуется.</summary>
        const string Hash = "b0c789f8558090eb030befb6a12e9092cef6dfa1aa2d744b4a85e34ada227e65";
        public const int Mb = 51;
        const int DiskMb = 4096;

        static string Dir => Path.Combine(Store.Dir, "linux");
        static string Base => Path.Combine(Dir, "base");
        static string Mine => Path.Combine(Dir, "disk");
        static string NapFile => Path.Combine(Dir, "nap");
        static Settings S => Store.Settings;

        public static bool Installed => File.Exists(Path.Combine(Dir, "ready"));
        /// <summary>Можно ли им пользоваться агенту.</summary>
        /// <summary>Эмулятор пишет код под 64-битный процессор: в 32-битной сборке его нет.</summary>
        public static bool Can => Environment.Is64BitProcess;
        public static bool On => Can && S.LinuxOn && Installed && Rust.On;

        public enum State { Off, Starting, On, Stopping }
        public static State Now { get; private set; }
        public static event Action Changed;
        /// <summary>Что сейчас выполняется — для окна и острова.</summary>
        public static string Doing { get; private set; } = "";

        static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        static readonly SemaphoreSlim One = new(1, 1);
        static readonly ConcurrentDictionary<uint, Channel<byte[]>> Lines = new();
        static Box _h;
        static Drive _disk;
        static TaskCompletionSource _hello;
        static Task _pump;
        static int _id, _busy;
        static DateTime _used;
        static Timer _idle;

        static void Set(State s) { Now = s; Changed?.Invoke(); }

        // ---- установка

        public static async Task Install(IProgress<double> progress, CancellationToken ct)
        {
            await One.WaitAsync(ct);
            var part = Path.Combine(Dir, "pack.part");
            try
            {
                if (Installed) return;
                if (!Rust.On) throw new InvalidOperationException("Быстрое ядро не загрузилось, а компьютер работает на нём");
                Directory.CreateDirectory(Dir);
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir))!).AvailableFreeSpace < 1L << 30) throw new InvalidOperationException("На диске нужен хотя бы 1 ГБ свободного места");
                if (Environment.GetEnvironmentVariable("NISLAND_LINUX_PACK") is { Length: > 0 } local) await Unpack(local, progress, 0, ct);
                else
                {
                    using (var res = await Http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException("Пакет ещё не выложен — попробуй после обновления приложения");
                        res.EnsureSuccessStatusCode();
                        long size = res.Content.Headers.ContentLength ?? (long)Mb << 20, got = 0;
                        using var src = await res.Content.ReadAsStreamAsync(ct);
                        using var dst = File.Create(part);
                        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        var buf = new byte[1 << 17];
                        int n;
                        while ((n = await src.ReadAsync(buf, ct)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, n), ct);
                            sha.AppendData(buf, 0, n);
                            if ((got += n) > 200L << 20) throw new InvalidOperationException("Архив больше ожидаемого");
                            progress?.Report(Math.Min(0.8, got * 0.8 / size));
                        }
                        if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Скачанный файл не совпал с ожидаемым — установка отменена");
                    }
                    await Unpack(part, progress, 0.8, ct);
                }
                File.WriteAllText(Path.Combine(Dir, "ready"), "1");
                progress?.Report(1);
                Changed?.Invoke();
            }
            finally { try { File.Delete(part); } catch (IOException) { } One.Release(); }
        }

        static readonly Regex Piece = new(@"^(kernel|start|base/\d{4})\z");

        /// <summary>Пакет: подпись, затем имя, длина и содержимое каждого файла; всё вместе сжато Brotli.</summary>
        static Task Unpack(string file, IProgress<double> progress, double from, CancellationToken ct) => Task.Run(() =>
        {
            Directory.CreateDirectory(Base);
            using var src = File.OpenRead(file);
            using var br = new BrotliStream(src, CompressionMode.Decompress);
            var head = new byte[8];
            br.ReadExactly(head, 0, 7);
            if (Encoding.ASCII.GetString(head, 0, 7) != "NIBOX1\n") throw new InvalidOperationException("Это не пакет компьютера");
            var buf = new byte[1 << 20];
            long all = 0;
            while (true)
            {
                br.ReadExactly(head, 0, 2);
                int n = BinaryPrimitives.ReadUInt16LittleEndian(head);
                if (n == 0) break;
                if (n > 32) throw new InvalidOperationException("Пакет повреждён");
                var name = new byte[n];
                br.ReadExactly(name);
                var path = Encoding.ASCII.GetString(name);
                // имена только из списка: пакет не может записать файл в другое место
                if (!Piece.IsMatch(path)) throw new InvalidOperationException("Пакет повреждён");
                br.ReadExactly(head, 0, 8);
                long left = BinaryPrimitives.ReadInt64LittleEndian(head);
                if (left < 0 || (all += left) > 2L << 30) throw new InvalidOperationException("Пакет повреждён");
                using var dst = File.Create(Path.Combine(Dir, path));
                while (left > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int k = (int)Math.Min(left, buf.Length);
                    br.ReadExactly(buf, 0, k);
                    dst.Write(buf, 0, k);
                    left -= k;
                }
                progress?.Report(from + (0.99 - from) * src.Position / src.Length);
            }
        }, ct);

        /// <summary>Сколько места занято на самом деле, МБ.</summary>
        public static int Used()
        {
            try { return Directory.Exists(Dir) ? (int)(new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) >> 20) : 0; }
            catch (IOException) { return 0; }
        }

        /// <summary>Вернуть как было после установки: всё, что агент натворил внутри, пропадёт.</summary>
        public static async Task Reset()
        {
            await Stop(false);
            await One.WaitAsync();
            try { CloseDisk(); Drop(Mine); File.Delete(NapFile); }
            finally { One.Release(); }
            Changed?.Invoke();
        }

        public static async Task Remove()
        {
            await Stop(false);
            await One.WaitAsync();
            try { CloseDisk(); File.Delete(Path.Combine(Dir, "ready")); Drop(Dir); }
            finally { One.Release(); }
            Changed?.Invoke();
        }
        /// <summary>Сон записан под прежний объём памяти — после смены он не подойдёт.</summary>
        public static void Forget() { try { File.Delete(NapFile); } catch (IOException) { } }
        static void Drop(string dir) { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        static void CloseDisk() { _disk?.Dispose(); _disk = null; }

        // ---- включение и сон

        public static async Task Start(CancellationToken ct = default)
        {
            _used = DateTime.UtcNow;
            if (Now == State.On) return;
            await One.WaitAsync(ct);
            try
            {
                if (Now == State.On) return;
                if (!Installed) throw new InvalidOperationException("Компьютер агента не установлен: Настройки → ИИ → Компьютер агента");
                Set(State.Starting);
                bool woke = false;
                try
                {
                    await Task.Run(() =>
                    {
                        if (_disk is not { IsInvalid: false }) _disk = box_disk(Base, Base.Length, Mine, Mine.Length, DiskMb);
                        if (_disk.IsInvalid) throw new InvalidOperationException("Диск компьютера занят другим окном N-Island");
                        byte[] kernel = File.ReadAllBytes(Path.Combine(Dir, "kernel")), start = File.ReadAllBytes(Path.Combine(Dir, "start")), nap = null;
                        // сон одноразовый: диск дальше изменится, и старая память к нему уже не подойдёт
                        try { if (File.Exists(NapFile)) { nap = File.ReadAllBytes(NapFile); File.Delete(NapFile); } } catch (IOException) { nap = null; }
                        ulong seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
                        uint mb = (uint)Math.Clamp(S.LinuxMb, 128, 1024);
                        Box h = null;
                        if (nap != null) { h = box_start(mb, kernel, kernel.Length, start, start.Length, _disk, nap, nap.Length, seed, 0); woke = !h.IsInvalid; }
                        if (!woke) h = box_start(mb, kernel, kernel.Length, start, start.Length, _disk, null, 0, seed, 0);
                        if (h.IsInvalid) throw new InvalidOperationException("Компьютер не включился: не хватает памяти");
                        _h = h;
                    }, ct);
                    _id = RandomNumberGenerator.GetInt32(1, 1 << 20) * 2;
                    _hello = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    var h = _h;
                    _pump = Task.Factory.StartNew(() => Pump(h), TaskCreationOptions.LongRunning);
                    if (!woke) await _hello.Task.WaitAsync(TimeSpan.FromSeconds(60), ct);
                    // часы и свежая случайность: после сна у него всё прошлое
                    await Ask($"wake\n{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}\n{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}", null, null, ct).WaitAsync(TimeSpan.FromSeconds(20), ct);
                }
                catch { var log = Log(); if (log != "") Core.Log.Info("linux: " + log); Halt(null); Set(State.Off); throw; }
                Set(State.On);
                _idle ??= new Timer(_ => Idle(), null, 30_000, 30_000);
            }
            catch (TimeoutException) { throw new InvalidOperationException("Компьютер не ответил вовремя — попробуй ещё раз"); }
            finally { One.Release(); }
        }

        static void Idle()
        {
            if (Now == State.On && _busy == 0 && DateTime.UtcNow - _used > TimeSpan.FromMinutes(Math.Clamp(S.LinuxNap, 1, 240))) _ = Stop(true);
        }

        /// <summary>Усыпить (всё открытое сохранится) или выключить.</summary>
        public static async Task Stop(bool nap)
        {
            if (Now != State.On) return;
            await One.WaitAsync();
            try
            {
                if (Now != State.On || nap && _busy > 0) return;
                Set(State.Stopping);
                foreach (var l in Lines.Keys.ToList()) Close(l);
                try { await Ask(nap ? "nap" : "off", null, null, default).WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (Exception e) when (e is TimeoutException or IOException) { nap = false; }
                await Task.Run(() => Halt(nap ? NapFile : null));
            }
            finally { Set(State.Off); One.Release(); }
        }

        static void Halt(string nap)
        {
            var h = _h;
            if (h == null) return;
            box_stop(h, nap, nap?.Length ?? 0);
            // цикл событий увидит выключение и закончится сам; только потом освобождаем
            try { _pump?.Wait(5000); } catch (AggregateException) { }
            _h = null;
            h.Dispose();   // если кто-то ещё внутри вызова, память освободится после него
        }

        /// <summary>При выходе из приложения: усыпить быстро, чтобы завтра продолжить с того же места.</summary>
        public static void Bye()
        {
            try { if (Now == State.On) Task.Run(() => Stop(_busy == 0)).Wait(4000); } catch (AggregateException) { }
        }

        static string Log() { var b = new byte[4000]; int n = _h is { } h ? box_log(h, b, b.Length) : 0; return Encoding.UTF8.GetString(b, 0, Math.Max(0, n)).Trim(); }

        // ---- потоки

        static void Pump(Box h)
        {
            var b = new byte[16 * 1024];
            while (true)
            {
                int n = box_next(h, 1000, out uint kind, out uint id, b, b.Length);
                if (n < 0) continue;
                if (kind == 0)
                {
                    foreach (var l in Lines.Keys.ToList()) if (Lines.TryRemove(l, out var dead)) dead.Writer.TryComplete(new IOException("Компьютер выключился"));
                    if (Now == State.On) { Core.Log.Info("linux: выключился сам"); Task.Run(() => { Halt(null); Set(State.Off); }); }
                    return;
                }
                if (kind == 1 && id == 0) { _hello?.TrySetResult(); continue; }
                if (kind == 1) { var line = Open(id); _ = Task.Run(() => Gate.Serve(id, line.Reader)); continue; }
                if (!Lines.TryGetValue(id, out var c)) continue;
                if (kind == 2) c.Writer.TryWrite(b[..n]);
                else if (kind == 3) { Lines.TryRemove(id, out _); c.Writer.TryComplete(); }
            }
        }

        static Channel<byte[]> Open(uint id) => Lines[id] = Channel.CreateUnbounded<byte[]>();
        static void Close(uint id) { if (Lines.TryRemove(id, out var c)) c.Writer.TryComplete(new OperationCanceledException()); if (_h is { } h) box_send(h, 3, id, null, 0); }
        static bool Send(uint id, byte[] b, int n) => _h is { } h && box_send(h, 2, id, b, (nuint)n) != 0;
        static void Ate(uint id, int n) { if (_h is { } h) box_send(h, 4, id, null, (nuint)n); }

        /// <summary>Одна просьба: заголовок, тело (если есть), ответ кусками. Возвращает код.</summary>
        static async Task<int> Ask(string head, Stream body, Action<byte, ReadOnlyMemory<byte>> got, CancellationToken ct)
        {
            uint id = (uint)Interlocked.Add(ref _id, 2);
            var line = Open(id);
            var first = Encoding.UTF8.GetBytes(head);
            if (_h is not { } h || box_send(h, 1, id, first, (nuint)first.Length) == 0) { Lines.TryRemove(id, out _); throw new IOException("Компьютер выключен"); }
            using var stop = ct.Register(() => Close(id));
            _ = Task.Run(async () =>
            {
                try
                {
                    var b = new byte[64 * 1024];
                    int n;
                    if (body != null) while ((n = await body.ReadAsync(b, ct)) > 0) if (!Send(id, b, n)) return;
                    Send(id, null, 0);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { Close(id); }
            }, CancellationToken.None);
            int code = -1;
            string error = null;
            try
            {
                await foreach (var d in line.Reader.ReadAllAsync(CancellationToken.None))
                {
                    if (d.Length > 0)
                    {
                        if (d[0] == 3 && d.Length >= 5) code = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(1));
                        else if (d[0] == 4) error = Encoding.UTF8.GetString(d, 1, d.Length - 1);
                        else got?.Invoke(d[0], d.AsMemory(1));
                    }
                    Ate(id, d.Length);
                }
            }
            catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); throw new IOException("Компьютер выключился"); }
            if (code == -1 && error != null) throw new IOException(error);
            if (error != null) got?.Invoke(4, Encoding.UTF8.GetBytes("\n" + error));
            return code;
        }

        static async Task<T> Work<T>(string doing, Func<Task<T>> f, CancellationToken ct)
        {
            Interlocked.Increment(ref _busy);
            try { await Start(ct); Doing = doing; Changed?.Invoke(); return await f(); }
            finally { _used = DateTime.UtcNow; if (Interlocked.Decrement(ref _busy) == 0) Doing = ""; Changed?.Invoke(); }
        }

        // ---- что умеет

        /// <summary>Папка, где остановилась прошлая команда.</summary>
        public static string Here { get; private set; } = Home;
        public const string Home = "/root";

        /// <summary>Выполнить сценарий. live получает вывод по мере появления; в ответе — начало и конец, если вывод огромный.</summary>
        public static Task<(int Code, string Text)> Run(string script, int seconds, Action<string> live, CancellationToken ct) => Work(First(script), async () =>
        {
            var text = new StringBuilder();
            var dec = new[] { Encoding.UTF8.GetDecoder(), Encoding.UTF8.GetDecoder() };
            bool cut = false;
            var off = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now);
            // в POSIX знак наоборот: восток от Гринвича — минус
            var tz = $"UTC{(off < TimeSpan.Zero ? '+' : '-')}{off:h\\:mm}";
            var body = Encoding.UTF8.GetBytes("trap 'pwd > /tmp/.here' EXIT\n" + script.Replace("\r\n", "\n") + "\n");
            int code = await Ask($"run\n{Math.Clamp(seconds, 1, 3600)}\n{Here}\n{tz}", new MemoryStream(body), (kind, d) =>
            {
                var span = d.Span;
                var ch = new char[Encoding.UTF8.GetMaxCharCount(span.Length)];
                var s = Clean(new string(ch, 0, dec[kind == 2 ? 1 : 0].GetChars(span, ch, false)));
                if (s == "") return;
                live?.Invoke(s);
                lock (text)
                {
                    text.Append(s);
                    // из середины длинного вывода пользы нет, а память он съест
                    if (text.Length > 400_000) { text.Remove(100_000, text.Length - 250_000); cut = true; }
                }
            }, ct);
            try { var m = new MemoryStream(); if (await Ask("get\n/tmp/.here", null, (k, d) => m.Write(d.Span), ct) == 0 && Encoding.UTF8.GetString(m.ToArray()).Trim() is { Length: > 0 } p && p.StartsWith('/') && !p.Contains('\n')) Here = p; } catch (IOException) { }
            return (code, cut ? text.ToString(0, 100_000) + "\n…\n" + text.ToString(100_000, text.Length - 100_000) : text.ToString());
        }, ct);

        static string First(string s) { var l = s.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x != "" && !x.StartsWith('#')) ?? ""; return l.Length > 60 ? l[..60] + "…" : l; }

        static readonly Regex Ansi = new(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[@-_])", RegexOptions.Compiled);
        /// <summary>Без цветов и движений курсора; строка, которую переписывали (ход загрузки), остаётся одна.</summary>
        internal static string Clean(string s)
        {
            if (s.IndexOf('\x1B') >= 0) s = Ansi.Replace(s, "");
            s = s.Replace("\r\n", "\n");
            if (s.IndexOf('\r') >= 0) s = Regex.Replace(s, @"[^\n]*\r(?=[^\n])", "");
            return s.Replace("\r", "");
        }

        /// <summary>Путь внутри компьютера: относительный — от текущей папки.</summary>
        public static string Full(string p) => (p ?? "").Trim() is { Length: > 0 } t ? t.StartsWith('/') ? t : t == "~" ? Home : t.StartsWith("~/") ? Home + t[1..] : Here.TrimEnd('/') + "/" + t : throw new InvalidOperationException("Не указан путь");

        public static Task<bool> Put(string path, Stream data, CancellationToken ct) => Work("запись " + Name(path), async () => { if (Full(path).Contains('\n')) throw new InvalidOperationException("Недопустимое имя"); await Ask("put\n" + Full(path), data, null, ct); return true; }, ct);

        public static Task<long> Get(string path, Stream to, long most, CancellationToken ct) => Work("чтение " + Name(path), async () =>
        {
            if (Full(path).Contains('\n')) throw new InvalidOperationException("Недопустимое имя");
            long n = 0;
            using var own = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try { await Ask("get\n" + Full(path), null, (k, d) => { if ((n += d.Length) > most) own.Cancel(); else to.Write(d.Span); }, own.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"Файл больше {most >> 20} МБ"); }
            return n;
        }, ct);

        static string Name(string p) => p.TrimEnd('/').Split('/')[^1];

        public record Item(string Name, bool Folder, long Size, DateTime When);
        public static async Task<List<Item>> List(string dir, CancellationToken ct)
        {
            var m = new StringBuilder();
            await Work("", async () => await Ask($"run\n20\n{Full(dir)}\nUTC0", new MemoryStream(Encoding.UTF8.GetBytes("for f in *; do [ -e \"$f\" ] && stat -c '%F|%s|%Y|%n' -- \"$f\"; done; true\n")), (k, d) => { if (k == 1) m.Append(Encoding.UTF8.GetString(d.Span)); }, ct), ct);
            return m.ToString().Split('\n').Select(l => l.Split('|', 4)).Where(x => x.Length == 4 && long.TryParse(x[1], out _) && long.TryParse(x[2], out _))
                .Select(x => new Item(x[3], x[0] == "directory", long.Parse(x[1]), DateTimeOffset.FromUnixTimeSeconds(long.Parse(x[2])).LocalDateTime)).OrderBy(x => !x.Folder).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Сколько команд процессора выполнено и сколько времени он был занят — для окна.</summary>
        public static (double Load, double Speed) Pulse()
        {
            if (_h is not { } h || Now != State.On) return default;
            var v = new ulong[4];
            box_stat(h, v);
            var t = DateTime.UtcNow;
            var (pt, pd, pb) = _pulse;
            _pulse = (t, v[0], v[1]);
            double ms = (t - pt).TotalMilliseconds;
            return ms is < 50 or > 10_000 ? default : (Math.Min(1, (v[1] - pb) / 1000.0 / ms), (v[0] - pd) / 1000.0 / ms);
        }
        static (DateTime, ulong, ulong) _pulse;

        /// <summary>Включённый компьютер. SafeHandle не даст освободить его, пока другой поток внутри вызова.</summary>
        sealed class Box : SafeHandleZeroOrMinusOneIsInvalid { public Box() : base(true) { } protected override bool ReleaseHandle() { box_free(handle); return true; } }
        sealed class Drive : SafeHandleZeroOrMinusOneIsInvalid { public Drive() : base(true) { } protected override bool ReleaseHandle() { box_disk_free(handle); return true; } }

        const string Dll = Rust.Dll;
        [DllImport(Dll, CharSet = CharSet.Unicode, ExactSpelling = true)] static extern Drive box_disk(string from, nint fl, string path, nint pl, uint mb);
        [DllImport(Dll, ExactSpelling = true)] static extern void box_disk_free(IntPtr d);
        [DllImport(Dll, ExactSpelling = true)] static extern Box box_start(uint mb, byte[] kernel, nint kl, byte[] start, nint sl, Drive disk, byte[] nap, nint nl, ulong seed, int setup);
        [DllImport(Dll, ExactSpelling = true)] static extern int box_send(Box h, uint kind, uint id, byte[] b, nuint n);
        [DllImport(Dll, ExactSpelling = true)] static extern int box_next(Box h, uint ms, out uint kind, out uint id, byte[] b, nint cap);
        [DllImport(Dll, ExactSpelling = true)] static extern void box_stat(Box h, ulong[] v);
        [DllImport(Dll, ExactSpelling = true)] static extern int box_log(Box h, byte[] b, nint cap);
        [DllImport(Dll, CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int box_stop(Box h, string path, nint pl);
        [DllImport(Dll, ExactSpelling = true)] static extern void box_free(IntPtr h);
    }
}
