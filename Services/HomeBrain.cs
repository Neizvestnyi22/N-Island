using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Своя модель на этом ПК: маленький движок llama.cpp и файл модели. Ставится и удаляется кнопкой, запускается сама, когда нужна,
    /// и сама уходит из памяти. Рассчитана на обычные ноутбуки: встроенная видеокарта помогает, если с ней и правда быстрее.
    /// </summary>
    public static class HomeBrain
    {
        public sealed record Pick(string Id, string Name, string About, string Url, long Size, string Hash, int Ram)
        {
            public int Mb => (int)(Size / 1_000_000);
            internal string File => Path.Combine(Dir, Id + ".gguf");
            public bool Here => System.IO.File.Exists(File);
        }

        const string Hf = "https://huggingface.co/";
        /// <summary>Открытые модели (Apache 2.0). Ram — сколько памяти должно быть в ПК, ГБ. Версия файла закреплена.</summary>
        public static readonly Pick[] Picks =
        {
            new("qwen3.5-2b", "Лёгкая", "Простые вопросы и команды. Для ноутбуков с 8 ГБ памяти.", Hf + "unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/Qwen3.5-2B-Q4_K_M.gguf", 1280835840, "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223", 7),
            new("gemma-4-e2b", "Обычная", "Хорошо понимает русский и украинский, отвечает быстро.", Hf + "unsloth/gemma-4-E2B-it-GGUF/resolve/0314792d7f1f7e229411f620751375812bb9faf2/gemma-4-E2B-it-Q4_0.gguf", 3041378400, "31d3a3c630d4e71a7416498c42660dd3805066948acaec76a47e1ffac7010132", 11),
            new("gemma-4-e4b", "Умная", "Лучше рассуждает и точнее в делах, но медленнее.", Hf + "google/gemma-4-E4B-it-qat-q4_0-gguf/resolve/4b4a2c1d584be7264f87aac328a1bc739ce81b6c/gemma-4-E4B_q4_0-it.gguf", 5154941280, "676c35070db6dbe52f93e9c864ee0fba4eddea94b9c875d9cb10daff453fbaee", 15),
        };

        const string Build = "b13655";
        static readonly bool Arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        static readonly (string Url, long Size, string Hash) Engine =
            ($"https://github.com/ggml-org/llama.cpp/releases/download/{Build}/llama-{Build}-bin-win-vulkan-x64.zip", 31158741, "61fe6f444d2e2e818a89f4b61a2f549ea5ecda89ad79062b342c6be85e4590e9");
        public const int EngineMb = 31;

        static Settings S => Store.Settings;
        static string Dir => Path.Combine(Store.Dir, "local");
        static string Bin => Path.Combine(Dir, "engine-" + Build);
        static string Exe => Path.Combine(Bin, "llama-server.exe");

        /// <summary>Движок собран для 64-битной Windows; на ARM и 32 битах предлагаем Ollama или LM Studio.</summary>
        public static bool Can => Environment.Is64BitOperatingSystem && !Arm;
        public static bool Installed => File.Exists(Exe) && Current != null;
        /// <summary>Выбранная модель из скачанных.</summary>
        public static Pick Current => Picks.FirstOrDefault(p => p.Id == S.LocalModel && p.Here) ?? Picks.FirstOrDefault(p => p.Here);

        /// <summary>Память ПК, ГБ. Windows показывает чуть меньше, чем стоит на самом деле.</summary>
        public static double Ram { get { var m = new Native.MEMORYSTATUSEX(); return Native.GlobalMemoryStatusEx(m) ? m.ullTotalPhys / 1073741824.0 : 8; } }
        static double Free { get { var m = new Native.MEMORYSTATUSEX(); return Native.GlobalMemoryStatusEx(m) ? m.ullAvailPhys / 1073741824.0 : 4; } }
        /// <summary>Что подойдёт этому ПК: самая умная из тех, с которыми он не начнёт тормозить.</summary>
        public static Pick Best(double ram, int cores) => Picks.LastOrDefault(p => ram >= p.Ram && (p.Ram < 15 || cores >= 6)) ?? Picks[0];

        // ------------------------------------------------------------------
        //  Установка
        // ------------------------------------------------------------------

        static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan };
        static readonly SemaphoreSlim One = new(1, 1);

        /// <summary>Скачивает движок и модель. Прерванная закачка потом продолжится с того же места.</summary>
        public static async Task Install(Pick p, IProgress<(string What, double Part)> progress, CancellationToken ct)
        {
            if (!Can) throw new InvalidOperationException("Свой движок работает только на 64-битной Windows с процессором Intel или AMD. Подойдёт Ollama или LM Studio");
            await One.WaitAsync(ct);
            try
            {
                Directory.CreateDirectory(Dir);
                long have = File.Exists(p.File + ".part") ? new FileInfo(p.File + ".part").Length : 0;
                var disk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir)));
                if (!p.Here && disk.AvailableFreeSpace < p.Size - have + (1L << 30)) throw new InvalidOperationException($"Мало места на диске: нужно ещё {(p.Size - have) / 1e9 + 1:0.#} ГБ");
                if (!File.Exists(Exe))
                {
                    var zip = Path.Combine(Dir, "engine.zip");
                    await Get(Engine.Url, zip, Engine.Size, Engine.Hash, x => progress?.Report(("Скачиваю", x * 0.02)), ct);
                    try { Unpack(zip); } finally { try { File.Delete(zip); } catch (IOException) { } }
                }
                if (!p.Here) await Get(p.Url, p.File, p.Size, p.Hash, x => progress?.Report((x >= 1 ? "Проверяю файл" : "Скачиваю", 0.02 + x * 0.96)), ct);
                S.LocalModel = p.Id;
                Stop();
                progress?.Report(("Подбираю, как быстрее", 0.99));
                await Tune(ct);
                progress?.Report(("", 1));
            }
            finally { One.Release(); }
        }

        internal static async Task Get(string url, string to, long size, string hash, Action<double> progress, CancellationToken ct)
        {
            var part = to + ".part";
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    long got = File.Exists(part) ? new FileInfo(part).Length : 0;
                    if (got > size) { File.Delete(part); got = 0; }
                    if (got < size)
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, url);
                        if (got > 0) req.Headers.Range = new(got, null);
                        using var res = await Web.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                        res.EnsureSuccessStatusCode();
                        if (got > 0 && res.StatusCode != HttpStatusCode.PartialContent) got = 0;   // сервер отдаёт заново с начала
                        using var src = await res.Content.ReadAsStreamAsync(ct);
                        using var dst = new FileStream(part, got > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
                        var buf = new byte[1 << 18];
                        while (true)
                        {
                            // минуту ни байта — связь повисла, начинаем с этого места ещё раз
                            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct); wait.CancelAfter(60_000);
                            int n; try { n = await src.ReadAsync(buf, wait.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("нет данных"); }
                            if (n == 0) break;
                            got += n; if (got > size) throw new InvalidOperationException("Файл больше ожидаемого");
                            await dst.WriteAsync(buf.AsMemory(0, n), ct);
                            progress(Math.Min(0.999, (double)got / size));
                        }
                        if (got < size) throw new IOException("связь оборвалась");
                    }
                    break;
                }
                catch (Exception e) when (e is HttpRequestException or IOException && attempt < 4 && !ct.IsCancellationRequested) { Log.Info("local: " + e.Message); await Task.Delay(1500 << attempt, ct); }
            }
            progress(1);
            string sum;
            using (var f = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous)) sum = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            if (!sum.Equals(hash, StringComparison.OrdinalIgnoreCase)) { File.Delete(part); throw new InvalidOperationException("Скачанный файл не совпал с ожидаемым. Попробуй ещё раз"); }
            File.Move(part, to, true);
        }

        /// <summary>Из архива нужны сервер и его библиотеки; остальные программы на диск не попадают.</summary>
        static void Unpack(string zip)
        {
            var tmp = Bin + ".new";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            using (var z = ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                    if (e.Name.Equals("llama-server.exe", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || e.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase))
                        e.ExtractToFile(Path.Combine(tmp, Path.GetFileName(e.Name)), true);
            if (!File.Exists(Path.Combine(tmp, "llama-server.exe"))) throw new InvalidOperationException("В архиве нет движка");
            if (Directory.Exists(Bin)) Directory.Delete(Bin, true);
            Directory.Move(tmp, Bin);
        }

        public static void Remove(Pick p)
        {
            Stop();
            foreach (var f in new[] { p.File, p.File + ".part" }) if (File.Exists(f)) File.Delete(f);
            if (!Picks.Any(x => x.Here) && Directory.Exists(Dir)) Directory.Delete(Dir, true);
        }

        // ------------------------------------------------------------------
        //  Работа
        // ------------------------------------------------------------------

        static readonly SemaphoreSlim Starting = new(1, 1);
        static Process _run; static string _what; static int _port; static readonly string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        static Timer _idle; static int _busy; static DateTime _used;
        /// <summary>Знаков в разговоре, которые модель держит в уме. Больше — заметно медленнее и тяжелее для памяти.</summary>
        public static int Context => Ram >= 11 ? 12288 : 8192;

        public static bool Running => _run is { HasExited: false };
        public static string Url => $"http://127.0.0.1:{(_port == 0 ? 1 : _port)}/v1";
        /// <summary>Чужие программы и страницы в браузере к модели не достучатся: каждый запуск — новый пропуск.</summary>
        internal static string Pass => Token;

        /// <summary>Запускает модель, если она спит, и не даёт ей уснуть, пока идёт ответ.</summary>
        internal static async Task<IDisposable> Use(CancellationToken ct)
        {
            var p = Current ?? throw new InvalidOperationException("Модель ещё не скачана: Настройки → ИИ → Встроенная");
            Interlocked.Increment(ref _busy);
            try { await Start(p, S.LocalGpu, ct); return new Hold(); }
            catch { Done(); throw; }
        }

        sealed class Hold : IDisposable { int _off; public void Dispose() { if (Interlocked.Exchange(ref _off, 1) == 0) Done(); } }
        static void Done()
        {
            _used = DateTime.UtcNow; Interlocked.Decrement(ref _busy);
            var rest = TimeSpan.FromMinutes(Ram >= 11 ? 10 : 3);
            _idle ??= new Timer(_ => { if (_busy <= 0 && Running && DateTime.UtcNow - _used > TimeSpan.FromMinutes(Ram >= 11 ? 9.5 : 2.5)) { Log.Info("local: модель простаивает, освобождаю память"); Stop(); } });
            _idle.Change(rest, rest);
        }

        /// <summary>Разогреть заранее: человек открыл чат с этой моделью и сейчас спросит.</summary>
        public static void Warm() { if (Installed && !Running) _ = Task.Run(async () => { try { (await Use(default)).Dispose(); } catch (Exception e) when (e is InvalidOperationException or IOException) { Log.Info("local: " + e.Message); } }); }

        static async Task Start(Pick p, bool gpu, CancellationToken ct)
        {
            var what = p.Id + gpu + S.LocalLoad;
            if (Running && _what == what) return;
            await Starting.WaitAsync(ct);
            try
            {
                if (Running && _what == what) return;
                Stop();
                if (Free < p.Size / 1e9 * 0.6) throw new InvalidOperationException($"Не хватает свободной памяти: модели нужно около {p.Size / 1e9 + 0.7:0.#} ГБ. Закрой лишние программы или выбери модель полегче");
                using (var s = new TcpListener(IPAddress.Loopback, 0)) { s.Start(); _port = ((IPEndPoint)s.LocalEndpoint).Port; }
                var psi = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Bin };
                foreach (var a in Args(p, gpu)) psi.ArgumentList.Add(a);
                psi.Environment["LLAMA_API_KEY"] = Token;   // не в командной строке: её видят другие программы
                var run = Process.Start(psi) ?? throw new InvalidOperationException("Модель не запустилась");
                Leash(run);
                try { run.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                var tail = new Queue<string>();
                void Line(object _, DataReceivedEventArgs e) { if (e.Data is { Length: > 0 } l) lock (tail) { tail.Enqueue(l); while (tail.Count > 12) tail.Dequeue(); } }
                run.OutputDataReceived += Line; run.ErrorDataReceived += Line; run.BeginOutputReadLine(); run.BeginErrorReadLine();
                _run = run; _what = what;
                var sw = Stopwatch.StartNew();
                try
                {
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (run.HasExited) { string why; lock (tail) why = string.Join(" | ", tail.TakeLast(3)); throw new InvalidOperationException("Модель не запустилась: " + (why.Length > 300 ? why[..300] : why)); }
                        if (sw.Elapsed > TimeSpan.FromMinutes(3)) throw new InvalidOperationException("Модель запускается слишком долго");
                        try { using var r = await Web.GetAsync($"http://127.0.0.1:{_port}/health", ct); if (r.IsSuccessStatusCode) break; } catch (HttpRequestException) { }
                        await Task.Delay(150, ct);
                    }
                }
                catch { Stop(); throw; }
                Log.Info($"local: {p.Id} {(gpu ? "видеоядро" : "процессор")} за {sw.Elapsed.TotalSeconds:0.0} с");
            }
            finally { Starting.Release(); }
        }

        /// <summary>Потоков — по числу настоящих ядер: с удвоением модель только мешает сама себе и остальным программам.
        /// Видеоядру хватает одного. Одно ядро по умолчанию остаётся человеку: медленнее на седьмую часть, зато ПК не задумывается.</summary>
        internal static int Load(bool gpu, int cores, string load, bool battery) => gpu ? Math.Clamp(load == "full" ? 2 : 1, 1, cores) : load == "full" ? Math.Clamp(cores, 2, 12) : load == "calm" || battery ? Math.Max(1, cores / 2) : Math.Clamp(cores - 1, Math.Min(2, cores), 10);
        static bool Battery => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

        internal static string[] Args(Pick p, bool gpu) => new[]
        {
            "-m", p.File, "--alias", p.Id, "--host", "127.0.0.1", "--port", _port.ToString(), "-c", Context.ToString(), "-np", "1", "--jinja",
            "--reasoning", "off", "--no-ui", "--cache-ram", "256", "-t", Load(gpu, Cores, S.LocalLoad, Battery).ToString(), "-ngl", gpu ? "99" : "0",
        }.Concat(gpu ? Array.Empty<string>() : new[] { "--device", "none" }).ToArray();

        static readonly int Cores = Math.Max(1, Environment.ProcessorCount / 2);
        public static int Threads => Cores;

        public static void Stop()
        {
            var r = _run; _run = null; _what = null;
            if (r == null) return;
            try { if (!r.HasExited) { r.Kill(true); r.WaitForExit(3000); } } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            r.Dispose();
        }

        // ------------------------------------------------------------------
        //  Что быстрее на этом ПК
        // ------------------------------------------------------------------

        /// <summary>Встроенная видеокарта обычно быстрее читает вопрос, а процессор иногда быстрее пишет ответ. Не гадаем — меряем оба раза.</summary>
        internal static async Task Tune(CancellationToken ct)
        {
            var res = new List<(bool Gpu, double Time, double Read, double Write)>();
            foreach (var gpu in new[] { true, false })
                try
                {
                    Interlocked.Increment(ref _busy);
                    await Start(Current, gpu, ct);
                    // первый ответ видеокарты медленный: она ещё готовит программы. Прогреваем и берём лучший из двух замеров
                    await Measure(ct); var one = await Measure(ct); var two = await Measure(ct); double read = Math.Max(one.Read, two.Read), write = Math.Max(one.Write, two.Write);
                    if (read > 0 && write > 0) res.Add((gpu, 900 / read + 120 / write, read, write));   // обычная просьба: длинный вопрос, короткий ответ
                }
                catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException) { Log.Info("local: " + e.Message); }
                finally { Interlocked.Decrement(ref _busy); }
            if (res.Count == 0) { Stop(); throw new InvalidOperationException("Модель скачана, но не запускается на этом ПК. Подробности — в журнале"); }
            // процессор берём, только если он заметно быстрее: видеоядро занимает ПК на 5%, а процессор — наполовину
            var best = res.MinBy(r => r.Time * (r.Gpu ? 1 : 1.6));
            S.LocalGpu = best.Gpu; S.LocalSpeed = $"{best.Read:0} {best.Write:0.0}"; Store.SaveSettings();
            Log.Info("local: " + string.Join("; ", res.Select(r => $"{(r.Gpu ? "видеоядро" : "процессор")} читает {r.Read:0}, пишет {r.Write:0.0} т/с")));
            if (!best.Gpu || res.Count == 1) await Start(Current, best.Gpu, ct); else Stop();
        }

        static async Task<(double Read, double Write)> Measure(CancellationToken ct)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct); stop.CancelAfter(TimeSpan.FromSeconds(60));
            var text = string.Join(" ", Enumerable.Range(1, 60).Select(i => $"Строка {i}: открыть окно, прочитать надпись, нажать кнопку."));
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_port}/completion") { Content = new StringContent(JsonSerializer.Serialize(new { prompt = text, n_predict = 32, cache_prompt = false, ignore_eos = true }), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new("Bearer", Token);
            try
            {
                using var res = await Web.SendAsync(req, stop.Token); res.EnsureSuccessStatusCode();
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync(stop.Token));
                var t = d.RootElement.GetProperty("timings");
                return (t.GetProperty("prompt_per_second").GetDouble(), t.GetProperty("predicted_per_second").GetDouble());
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (0, 0); }
        }

        // ------------------------------------------------------------------
        //  Что уже стоит у человека
        // ------------------------------------------------------------------

        /// <summary>Работающие на этом ПК программы с моделями и сколько в них моделей.</summary>
        public static async Task<List<(AiProvider Who, List<string> Models)>> Found(CancellationToken ct = default)
        {
            async Task<(AiProvider, List<string>)> Ask(AiProvider p)
            {
                if (!Uri.TryCreate(Ai.Url(p), UriKind.Absolute, out var u)) return (p, null);
                try
                {
                    using (var c = new TcpClient()) { using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(400); await c.ConnectAsync(u.Host, u.Port, t.Token); }
                    return (p, await Ai.ListModels(p));
                }
                catch (Exception e) when (e is SocketException or OperationCanceledException or HttpRequestException or InvalidOperationException or JsonException) { return (p, null); }
            }
            var all = await Task.WhenAll(new[] { "ollama", "lmstudio" }.Select(Ai.Find).Where(p => p != null).Select(Ask));
            return all.Where(x => x.Item2?.Count > 0).ToList();
        }

        // ------------------------------------------------------------------
        //  Поводок: закрылась или упала программа — модель не остаётся в памяти
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long PerProcess, PerJob; public uint Flags; public nuint MinSet, MaxSet; public uint Active; public nuint Affinity; public uint Priority, Scheduling;
            public ulong R1, R2, R3, R4, R5, R6; public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr a, string name);
        [DllImport("kernel32")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits l, int size);
        [DllImport("kernel32")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        static readonly Lazy<IntPtr> Job = new(() =>
        {
            var j = CreateJobObjectW(IntPtr.Zero, null); var l = new Limits { Flags = 0x2000 /*закрыть вместе с нами*/ };
            SetInformationJobObject(j, 9, ref l, Marshal.SizeOf<Limits>());
            return j;
        });
        static void Leash(Process p) { try { AssignProcessToJobObject(Job.Value, p.Handle); } catch (InvalidOperationException) { } }
    }
}
