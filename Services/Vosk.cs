using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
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
    /// Распознавание речи прямо на этом ПК (Vosk, Apache 2.0): текст появляется, пока человек ещё говорит, звук никуда не уходит.
    /// Движок и языки скачиваются только по кнопке — в установщик они не входят.
    /// </summary>
    public static class Vosk
    {
        /// <param name="Mb">Сколько скачивать, МБ.</param>
        /// <param name="Hash">SHA-256 архива: подменённый файл не распакуем.</param>
        public sealed record Pack(string Id, string Name, string Url, int Mb, string Hash);

        static readonly Pack Engine = Environment.Is64BitProcess
            ? new("engine", "Движок", "https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip", 15, "f1dcc9cca460630f81ea8f71794f69c80bed6556d2a4e6237b5785e1d2dff34b")
            : new("engine", "Движок", "https://github.com/alphacep/vosk-api/releases/download/v0.3.42/vosk-win32-0.3.42.zip", 9, "");

        public static readonly Pack[] Langs =
        {
            new("ru", "Русский", "https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip", 46, "961d5ff98a17f4aa6de69864d0aa71fa5bac682301d2b5d17a3f24c5c99a46d4"),
            new("uk", "Українська", "https://alphacephei.com/vosk/models/vosk-model-small-uk-v3-nano.zip", 78, ""),
            new("en", "English", "https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip", 41, ""),
        };

        static string Dir => Path.Combine(Store.Dir, "voice");
        static string Home(Pack p) => Path.Combine(Dir, p.Id);
        static bool Has(Pack p) => File.Exists(Path.Combine(Home(p), p.Id == "engine" ? "libvosk.dll" : "am/final.mdl")) || p.Id != "engine" && File.Exists(Path.Combine(Home(p), "final.mdl"));

        public static bool HasLang(string id) => Has(Engine) && Langs.Any(l => l.Id == id && Has(l));
        public static List<string> Installed => Has(Engine) ? Langs.Where(Has).Select(l => l.Id).ToList() : new();
        public static bool Any => Installed.Count > 0;
        public static int Size(string id) => (Has(Engine) ? 0 : Engine.Mb) + Langs.First(l => l.Id == id).Mb;

        static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        static readonly SemaphoreSlim One = new(1, 1);

        /// <summary>Скачивает язык и движок, если его ещё нет. progress — 0…1.</summary>
        public static async Task Install(string id, IProgress<double> progress, CancellationToken ct)
        {
            await One.WaitAsync(ct);
            try
            {
                var need = new[] { Engine, Langs.First(l => l.Id == id) }.Where(p => !Has(p)).ToList();
                double all = Math.Max(1, need.Sum(p => p.Mb)), done = 0;
                foreach (var p in need)
                {
                    double from = done;
                    await Get(p, x => progress?.Report((from + x * p.Mb) / all), ct);
                    done += p.Mb;
                }
                progress?.Report(1);
            }
            finally { One.Release(); }
        }

        static async Task Get(Pack p, Action<double> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Dir);
            var zip = Path.Combine(Dir, p.Id + ".part");
            var tmp = Path.Combine(Dir, p.Id + ".new");
            try
            {
                using (var res = await Http.GetAsync(p.Url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    res.EnsureSuccessStatusCode();
                    long size = res.Content.Headers.ContentLength ?? p.Mb * 1_048_576L;
                    using var src = await res.Content.ReadAsStreamAsync(ct);
                    using var dst = File.Create(zip);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buf = new byte[1 << 17];
                    long got = 0;
                    int n;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        sha.AppendData(buf, 0, n);
                        got += n;
                        if (got > 400L << 20) throw new InvalidOperationException("Архив больше ожидаемого");
                        progress(Math.Min(0.95, got * 0.95 / size));
                    }
                    if (p.Hash != "" && !Convert.ToHexString(sha.GetHashAndReset()).Equals(p.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Скачанный файл не совпал с проверенным — не устанавливаю");
                }
                await Task.Run(() =>
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                    ZipFile.ExtractToDirectory(zip, tmp);
                    // в архиве всё лежит в одной папке с версией в имени
                    var root = Directory.GetFiles(tmp).Length == 0 && Directory.GetDirectories(tmp) is { Length: 1 } one ? one[0] : tmp;
                    if (Directory.Exists(Home(p))) Directory.Delete(Home(p), true);
                    Directory.Move(root, Home(p));
                }, ct);
            }
            finally
            {
                try { File.Delete(zip); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { }
            }
            if (!Has(p)) throw new InvalidOperationException("В архиве нет нужных файлов");
        }

        /// <summary>Убирает язык с диска; вместе с последним — и движок.</summary>
        public static void Remove(string id)
        {
            Free();
            var p = Langs.First(l => l.Id == id);
            if (Directory.Exists(Home(p))) Directory.Delete(Home(p), true);
            // загруженную библиотеку Windows не даст удалить до перезапуска — тогда оставим
            if (!Langs.Any(Has)) try { if (Directory.Exists(Home(Engine))) Directory.Delete(Home(Engine), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------------
        //  Библиотека
        // ------------------------------------------------------------------

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ModelNew([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr RecNew(IntPtr model, float rate);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Accept(IntPtr rec, short[] data, int n);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Text(IntPtr rec);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Do(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Set(IntPtr p, int v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void LogLevel(int v);

        static IntPtr _lib;
        static T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));
        static readonly Dictionary<string, IntPtr> Models = new();
        static readonly object Gate = new();
        static int _users;
        static Timer _idle;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetShortPathName(string path, StringBuilder o, int n);

        /// <summary>Движок открывает файлы без Юникода: папку с кириллицей в имени пользователя отдаём её коротким именем.</summary>
        internal static string Plain(string path)
        {
            if (path.All(ch => ch < 128)) return path;
            var sb = new StringBuilder(512);
            GetShortPathName(path, sb, sb.Capacity);
            var s = sb.ToString();
            return s != "" && s.All(ch => ch < 128) ? s : throw new InvalidOperationException("Папка данных содержит нелатинские буквы, а короткие имена в Windows отключены — распознавание на ПК не сможет открыть файлы");
        }

        static IntPtr Model(string lang)
        {
            if (_lib == IntPtr.Zero)
            {
                _lib = NativeLibrary.Load(Path.Combine(Home(Engine), "libvosk.dll"));
                Fn<LogLevel>("vosk_set_log_level")(-1);
            }
            if (!Models.TryGetValue(lang, out var m))
            {
                m = Fn<ModelNew>("vosk_model_new")(Plain(Home(Langs.First(l => l.Id == lang))));
                if (m == IntPtr.Zero) throw new InvalidOperationException("Не удалось открыть язык распознавания — установи его заново");
                Models[lang] = m;
            }
            return m;
        }

        /// <summary>Модели занимают память (~100 МБ каждая): отпускаем, когда минуту никто не говорит.</summary>
        static void Free()
        {
            lock (Gate)
            {
                if (_users > 0 || _lib == IntPtr.Zero) return;
                foreach (var m in Models.Values) Fn<Do>("vosk_model_free")(m);
                Models.Clear();
            }
        }

        /// <summary>Один слушатель. Если установлено несколько языков и язык не выбран — слушает сразу на двух и берёт тот, в котором уверен больше.</summary>
        public sealed class Listener : IDisposable
        {
            sealed class One { public string Lang; public IntPtr Rec; public string Now = ""; }
            readonly List<One> _all = new();
            readonly Accept _accept;
            readonly Text _partial, _result, _final;
            readonly Do _reset;
            One _lead;
            static string _spoke;
            public string Lang => _lead?.Lang;

            public Listener(IEnumerable<string> langs)
            {
                lock (Gate)
                {
                    foreach (var l in langs)
                    {
                        var rec = Fnew(Model(l));
                        Fn<Set>("vosk_recognizer_set_words")(rec, 1);
                        // уверенность по словам на лету (partial_words) не включать: с ней движок молчит до конца фразы
                        _all.Add(new One { Lang = l, Rec = rec });
                    }
                    _users++;
                }
                _lead = _all.Find(o => o.Lang == _spoke) ?? _all[0];
                _accept = Fn<Accept>("vosk_recognizer_accept_waveform_s");
                _partial = Fn<Text>("vosk_recognizer_partial_result");
                _result = Fn<Text>("vosk_recognizer_result");
                _final = Fn<Text>("vosk_recognizer_final_result");
                _reset = Fn<Do>("vosk_recognizer_reset");
            }
            static IntPtr Fnew(IntPtr model) => Fn<RecNew>("vosk_recognizer_new")(model, Mic.Rate) is var r && r != IntPtr.Zero ? r : throw new InvalidOperationException("Распознавание не запустилось");

            static (string Text, double Sure) Read(IntPtr p)
            {
                using var d = JsonDocument.Parse(Marshal.PtrToStringUTF8(p) ?? "{}");
                var o = d.RootElement;
                var text = o.TryGetProperty("text", out var t) ? t.GetString() : o.TryGetProperty("partial", out t) ? t.GetString() : "";
                double sum = 0; int n = 0;
                if (o.TryGetProperty("result", out var words) && words.ValueKind == JsonValueKind.Array)
                    foreach (var w in words.EnumerateArray()) if (w.TryGetProperty("conf", out var c)) { sum += c.GetDouble(); n++; }
                return (text ?? "", n == 0 ? 0 : sum / n);
            }

            /// <summary>Возвращает текст фразы и закончилась ли она; null — нового нет.</summary>
            public (string Text, bool Final)? Push(short[] x, int n)
            {
                bool end = false;
                var was = _lead.Now;
                if (_all.Count == 1) end = Feed(_all[0], x, n);
                else Parallel.ForEach(_all, o => { if (Feed(o, x, n) && o == _lead) end = true; });
                if (end) return Close(_result) is { Length: > 0 } said ? (said, true) : null;
                // какой язык звучит, ясно в конце фразы (Close); на лету показываем тот, на котором говорили в прошлый раз
                return _lead.Now != was && _lead.Now != "" ? (_lead.Now, false) : null;
            }

            bool Feed(One o, short[] x, int n)
            {
                if (_accept(o.Rec, x, n) != 0) return true;
                o.Now = Read(_partial(o.Rec)).Text;
                return false;
            }

            string Close(Text how)
            {
                var res = _all.Select(o => (o, r: Read(how(o.Rec)))).ToList();
                var (one, text) = res.MaxBy(x => x.r.Text == "" ? -1 : x.r.Sure);
                foreach (var o in _all) { o.Now = ""; if (_all.Count > 1) _reset(o.Rec); }
                if (text.Text != "") { _lead = one; _spoke = one.Lang; }
                return text.Text;
            }

            /// <summary>Человек замолчал: дописать фразу сейчас, не дожидаясь паузы движка.</summary>
            public string Finish() => Close(_final);

            public void Dispose()
            {
                lock (Gate)
                {
                    if (_all.Count == 0) return;
                    foreach (var o in _all) Fn<Do>("vosk_recognizer_free")(o.Rec);
                    _all.Clear();
                    _users--;
                    _idle ??= new Timer(_ => Free());
                    _idle.Change(60_000, Timeout.Infinite);
                }
            }
        }
    }
}
