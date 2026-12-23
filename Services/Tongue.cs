using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Живой голос прямо на этом ПК: нейросеть Supertonic 3 (русский, украинский, английский) на движке sherpa-onnx. Интернет и ключ не нужны.
    /// Скачивается по кнопке и убирается кнопкой. Память занята, только пока голос нужен; на слабом ПК синтез сам упрощается, а если и так не успевает — говорит голос Windows.
    /// </summary>
    public static partial class Tongue
    {
        sealed record Pack(string Id, string Url, long Size, string Hash, string[] Files);

        static readonly string Arch = RuntimeInformation.ProcessArchitecture switch { Architecture.X86 => "win-x86", Architecture.Arm64 => "win-arm64", _ => "win-x64" };
        static readonly Pack Engine = new("sherpa", $"https://github.com/k2-fsa/sherpa-onnx/releases/download/v1.13.8/sherpa-onnx-v1.13.8-{Arch}-shared-MD-Release-lib.tar.bz2",
            Arch switch { "win-x86" => 6370119, "win-arm64" => 7062508, _ => 7383373 },
            Arch switch { "win-x86" => "b72a1cbeb04223ecd9a6224944681276b9697ea600cfb23c7964e4847c3a3fda", "win-arm64" => "d90895499e89f718cd96638fe447dc19d614c4e907a073928a6139fdfa9a3f7b", _ => "3c43d1efba780d7ae7f5d64cae08803dcecf417109a5f593684e536f3cbd5cf1" },
            new[] { "onnxruntime.dll", "sherpa-onnx-c-api.dll" });
        static readonly Pack Model = new("supertonic3", "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2",
            0, "82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427",
            new[] { "duration_predictor.int8.onnx", "text_encoder.int8.onnx", "vector_estimator.int8.onnx", "vocoder.int8.onnx", "tts.json", "unicode_indexer.bin", "voice.bin", "LICENSE" });

        /// <summary>Сколько скачать и сколько это займёт на диске, МБ.</summary>
        public const int Mb = 135, Disk = 166;

        static Settings S => Store.Settings;
        static string Home(Pack p) => Path.Combine(Store.Dir, "voice", p.Id);
        static bool Has(Pack p) => p.Files.All(f => File.Exists(Path.Combine(Home(p), f)));
        public static bool Installed => Has(Engine) && Has(Model);
        /// <summary>Этот ПК не успевает синтезировать речь быстрее, чем она звучит.</summary>
        public static bool Slow { get; private set; }
        public static bool On => S.VoiceKind != "windows" && Installed && !Slow;

        /// <summary>Женские — 0…4, мужские — 5, 7, 8, 9: шестой говорит на одной ноте и звучит как робот.</summary>
        public static readonly (string Key, string Name)[] Voices = new[] { 0, 1, 2, 3, 4, 5, 7, 8, 9 }.Select(i => (i.ToString(), i < 5 ? $"Женский {i + 1}" : $"Мужской {Math.Max(1, i - 5)}")).ToArray();
        /// <summary>Сами по себе голоса говорят с разной скоростью, и почти все — медленно: приводим к живой речи, около пяти с половиной слогов в секунду.</summary>
        static readonly float[] Pace = { 1.26f, 1.2f, 1.32f, 1.09f, 1.23f, 1.27f, 1.25f, 1.06f, 1.2f, 1.27f };

        // ------------------------------------------------------------------
        //  Установка
        // ------------------------------------------------------------------

        static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        static readonly SemaphoreSlim One = new(1, 1);

        public static async Task Install(IProgress<double> progress, CancellationToken ct)
        {
            await One.WaitAsync(ct);
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Store.Dir)));
                if (drive.AvailableFreeSpace < 400L << 20) throw new InvalidOperationException("Мало места на диске: нужно 400 МБ, из них половина — только на время установки");
                if (!Has(Engine)) await Get(Engine, x => progress?.Report(x * 0.06), ct);
                if (!Has(Model)) await Get(Model, x => progress?.Report(0.06 + x * 0.94), ct);
                Slow = false; _steps = 0;
                progress?.Report(1);
            }
            finally { One.Release(); }
        }

        static async Task Get(Pack p, Action<double> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.Combine(Store.Dir, "voice"));
            string zip = Home(p) + ".part", tmp = Home(p) + ".new";
            try
            {
                using (var res = await Http.GetAsync(p.Url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    res.EnsureSuccessStatusCode();
                    long size = res.Content.Headers.ContentLength ?? 130L << 20, got = 0;
                    using var src = await res.Content.ReadAsStreamAsync(ct);
                    using var dst = File.Create(zip);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buf = new byte[1 << 17];
                    for (int n; (n = await src.ReadAsync(buf, ct)) > 0;)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct); sha.AppendData(buf, 0, n); got += n;
                        if (got > 200L << 20) throw new InvalidOperationException("Архив больше ожидаемого");
                        progress(Math.Min(0.93, got * 0.93 / size));
                    }
                    if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(p.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Скачанный файл не совпал с ожидаемым. Попробуй ещё раз");
                }
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(tmp);
                // распаковывает tar из самой Windows; архив уже сверен по контрольной сумме
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                foreach (var a in new[] { "-xjf", zip, "-C", tmp }) psi.ArgumentList.Add(a);
                using (var t = Process.Start(psi) ?? throw new InvalidOperationException("Не запустился tar"))
                {
                    var err = t.StandardError.ReadToEndAsync(ct);
                    try { await t.WaitForExitAsync(ct); } catch (OperationCanceledException) { t.Kill(true); throw; }
                    if (t.ExitCode != 0) throw new InvalidOperationException("Архив не распаковался: " + (await err).Trim());
                }
                if (Directory.Exists(Home(p))) Directory.Delete(Home(p), true);
                Directory.CreateDirectory(Home(p));
                // берём только нужные файлы, лишнее не остаётся на диске
                foreach (var f in p.Files)
                    File.Move(Directory.EnumerateFiles(tmp, f, SearchOption.AllDirectories).FirstOrDefault() ?? throw new InvalidOperationException("В архиве нет " + f), Path.Combine(Home(p), f));
                progress(1);
            }
            finally { try { File.Delete(zip); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }

        public static void Remove()
        {
            Ears.Hush();
            lock (Gate) Drop();
            foreach (var p in new[] { Model, Engine })
                // загруженную библиотеку Windows отдаст только после перезапуска приложения
                try { if (Directory.Exists(Home(p))) Directory.Delete(Home(p), true); } catch (Exception e) when (p == Engine && e is IOException or UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------
        //  Движок
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)] struct Vits { public IntPtr A, B, C, D; public float E, F, G; public IntPtr H; }
        [StructLayout(LayoutKind.Sequential)] struct Matcha { public IntPtr A, B, C, D, E; public float F, G; public IntPtr H; }
        [StructLayout(LayoutKind.Sequential)] struct Kokoro { public IntPtr A, B, C, D; public float E; public IntPtr F, G, H; }
        [StructLayout(LayoutKind.Sequential)] struct Kitten { public IntPtr A, B, C, D; public float E; }
        [StructLayout(LayoutKind.Sequential)] struct Zip { public IntPtr A, B, C, D, E, F; public float G, H, I, J; }
        [StructLayout(LayoutKind.Sequential)] struct Pocket { public IntPtr A, B, C, D, E, F, G; public int H; }
        [StructLayout(LayoutKind.Sequential)] struct Super { public IntPtr Duration, Text, Vector, Vocoder, Json, Index, Voice; }
        [StructLayout(LayoutKind.Sequential)] struct Config
        {
            public Vits V; public int Threads, Debug; public IntPtr Provider; public Matcha M; public Kokoro K; public Kitten T; public Zip Z; public Pocket P; public Super S;
            public IntPtr Fsts; public int Most; public IntPtr Fars; public float Silence;
        }
        [StructLayout(LayoutKind.Sequential)] struct How { public float Silence, Speed; public int Sid; public IntPtr Audio; public int AudioLen, AudioRate; public IntPtr AudioText; public int Steps; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Sound { public IntPtr Samples; public int N, Rate; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr New(ref Config c);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Step(IntPtr samples, int n, float part, IntPtr arg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Make(IntPtr tts, byte[] text, ref How how, Step step, IntPtr arg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Free(IntPtr p);

        static readonly object Gate = new();
        static IntPtr _lib, _tts;
        static int _steps;
        static Timer _idle;

        static T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));

        static void Drop() { if (_tts != IntPtr.Zero) { Fn<Free>("SherpaOnnxDestroyOfflineTts")(_tts); _tts = IntPtr.Zero; } }

        static void Load()
        {
            if (_tts != IntPtr.Zero) return;
            if (Maint.AvailableRam() is > 0 and < 500L << 20) throw new InvalidOperationException("мало свободной памяти");
            if (_lib == IntPtr.Zero)
            {
                // сначала своя onnxruntime: в папке Windows бывает старая с тем же именем
                NativeLibrary.Load(Path.Combine(Home(Engine), "onnxruntime.dll"));
                _lib = NativeLibrary.Load(Path.Combine(Home(Engine), "sherpa-onnx-c-api.dll"));
            }
            var hold = new List<IntPtr>();
            IntPtr P(string s) { var p = Marshal.StringToCoTaskMemUTF8(s); hold.Add(p); return p; }
            try
            {
                var at = Vosk.Plain(Home(Model));
                IntPtr F(string f) => P(Path.Combine(at, f));
                // два потока: четыре почти не быстрее, а игре и музыке мешают
                var c = new Config { Threads = Environment.ProcessorCount > 2 ? 2 : 1, Provider = P("cpu"), Most = 1, Silence = 0.2f };
                c.S = new Super { Duration = F("duration_predictor.int8.onnx"), Text = F("text_encoder.int8.onnx"), Vector = F("vector_estimator.int8.onnx"), Vocoder = F("vocoder.int8.onnx"), Json = F("tts.json"), Index = F("unicode_indexer.bin"), Voice = F("voice.bin") };
                _tts = Fn<New>("SherpaOnnxCreateOfflineTts")(ref c);
                if (_tts == IntPtr.Zero) throw new InvalidOperationException("голос не загрузился");
            }
            finally { foreach (var p in hold) Marshal.FreeCoTaskMem(p); }
        }

        /// <summary>Загрузить заранее, чтобы первое слово прозвучало сразу.</summary>
        public static void Warm() { if (On) Task.Run(() => { try { lock (Gate) { Load(); Rest(); } } catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or BadImageFormatException) { Log.Info("voice: " + e.Message); } }); }

        /// <summary>Помолчали — память возвращается системе: на слабом ПК через минуту, на обычном через пять.</summary>
        static void Rest() { _idle ??= new Timer(_ => { lock (Gate) Drop(); }); _idle.Change(Roomy.Value ? 300_000 : 60_000, Timeout.Infinite); }
        /// <summary>Памяти достаточно, чтобы держать голос наготове дольше минуты.</summary>
        static readonly Lazy<bool> Roomy = new(() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes > 7L << 30);

        /// <summary>Язык фразы. Украинский без своих букв («Готово», «Добре») узнаём по языку приложения и предыдущей фразе.</summary>
        internal static string Lang(string s, string before = null)
        {
            if (s.Any(c => "іїєґІЇЄҐ".Contains(c))) return "uk";
            if (s.Any(c => "ыэёъЫЭЁЪ".Contains(c))) return "ru";
            if (s.Any(c => c is >= 'А' and <= 'я')) return before is "ru" or "uk" ? before : I18n.Current == "uk" ? "uk" : "ru";
            return s.Any(char.IsLetter) ? "en" : before ?? (I18n.Current is "uk" or "ru" ? I18n.Current : "en");
        }

        static string _before;

        /// <summary>Готовая речь; null — пусть скажет голос Windows.</summary>
        public static Voice Say(string text, double rate, int? voice = null, string lang = null, bool calm = false)
        {
            if (!Installed || Slow || string.IsNullOrWhiteSpace(text)) return null;
            lang ??= Lang(text, _before); _before = lang;
            var words = Rust.Spoken(text, lang) ?? text;
            if (!words.Any(char.IsLetterOrDigit)) return null;
            try
            {
                lock (Gate)
                {
                    Load();
                    if (_steps == 0) _steps = Environment.ProcessorCount > 4 ? 8 : 5;
                    // первую фразу готовим быстрее, чтобы ответ начался сразу; следующие, пока звучит она, — чище
                    int steps = !calm && Environment.TickCount64 - _said > 5000 ? Math.Min(_steps, 4) : _steps;
                    int sid = Math.Clamp(voice ?? S.VoiceId, 0, 9);
                    var extra = Marshal.StringToCoTaskMemUTF8($"{{\"lang\":\"{lang}\"}}");
                    var how = new How { Silence = 0.2f, Speed = (float)Math.Clamp(rate, 0.6, 2) * Pace[sid] * (text.Trim().Length < 14 ? 0.78f : 1f),   // одно слово модель глотает: даём ему время
                        Sid = sid, Steps = steps, Extra = extra };
                    var sw = Stopwatch.StartNew();
                    IntPtr r;
                    try { r = Fn<Make>("SherpaOnnxOfflineTtsGenerateWithConfig")(_tts, Encoding.UTF8.GetBytes(words + "\0"), ref how, null, IntPtr.Zero); }
                    finally { Marshal.FreeCoTaskMem(extra); Rest(); }
                    if (r == IntPtr.Zero) return null;
                    var a = Marshal.PtrToStructure<Sound>(r);
                    var x = new float[Math.Max(0, a.N)];
                    if (a.N > 0) Marshal.Copy(a.Samples, x, 0, a.N);
                    Fn<Free>("SherpaOnnxDestroyOfflineTtsGeneratedAudio")(r);
                    if (x.Length == 0) return null;
                    double sec = x.Length / (double)a.Rate, load = sw.Elapsed.TotalSeconds / sec;
                    Tune(load * _steps / steps, sec); _said = Environment.TickCount64;
                    var wav = Wav(x, a.Rate, Breath(text));
                    return new Voice(wav, Speaker.Seconds(wav), (int)sw.ElapsedMilliseconds, steps);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or IOException) { Log.Info("voice: " + e.Message); return null; }
        }

        public sealed record Voice(byte[] Wav, double Seconds, int Ms, int Steps);

        static int _late; static long _said = -9999;
        /// <summary>load — сколько секунд работы ушло на секунду речи. Меньше трёх шагов нельзя: слова становятся неразборчивыми.</summary>
        internal static void Tune(double load, double sec)
        {
            if (sec < 2) return;   // на коротком слове замер неточный
            // больше шагов — живее голос и чище числа; шагов меньше, только если ПК занят или слабый
            if (load > 0.9 && _steps > 3) _steps = 3;
            else if (load > 0.65 && _steps > 5) _steps = 5;
            else if (load < 0.35 && _steps < 8) _steps = _steps < 5 ? 5 : 8;
            _late = load > 1.15 && _steps <= 3 ? _late + 1 : 0;
            if (_late >= 2) { Slow = true; Log.Info("voice: ПК не успевает, говорит голос Windows"); }
        }

        /// <summary>Пауза после фразы, секунды: точка короче абзаца, запятая почти без паузы.</summary>
        static double Breath(string text) => text.EndsWith('\n') ? 0.32 : text.TrimEnd() is { Length: > 0 } s ? s[^1] switch { '.' => 0.16, '!' or '?' => 0.2, '…' => 0.28, ',' or ';' or ':' or '—' => 0.06, _ => 0.12 } : 0;

        /// <summary>Ровная громкость и без хрипа: тихое подтягиваем, пики мягко прижимаем.</summary>
        internal static byte[] Wav(float[] x, int rate, double pause = 0)
        {
            double sum = 0; int loud = 0;
            foreach (var v in x) if (Math.Abs(v) > 0.01f) { sum += v * v; loud++; }
            float k = loud == 0 ? 1 : (float)Math.Clamp(0.14 / Math.Sqrt(sum / loud), 0.3, 4);
            // гул ниже голоса убираем, края без щелчка, в конце — вдох перед следующей фразой
            float low = 0, a = 1 - MathF.Exp(-2 * MathF.PI * 65 / rate); int from = 0, to = x.Length;
            while (from < to && Math.Abs(x[from]) < 0.004f) from++;
            while (to > from && Math.Abs(x[to - 1]) < 0.004f) to--;
            from = Math.Max(0, from - rate / 50); to = Math.Min(x.Length, to + rate / 25);
            int edge = Math.Min(rate / 200, Math.Max(1, (to - from) / 2));
            var y = new short[to - from + (int)(rate * pause)];
            for (int i = from; i < to; i++)
            {
                low += a * (x[i] - low);
                float v = (x[i] - low) * k * Math.Min(1f, Math.Min(i - from + 1, to - i) / (float)edge), top = Math.Abs(v);
                if (top > 0.7f) v = Math.Sign(v) * (0.7f + 0.27f * MathF.Tanh((top - 0.7f) / 0.27f));
                y[i - from] = (short)(v * 32767);
            }
            return Speaker.Pcm(y, rate);
        }
    }
}
