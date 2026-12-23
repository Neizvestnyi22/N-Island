using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Слух: речь → текст, запись микрофона и звука ПК, описание услышанного словами.
    /// Чат, агент и Slipstream слушают через этот класс. Распознаёт этот ПК (Vosk) или провайдер ИИ со своим распознаванием.
    /// </summary>
    public static class Ears
    {
        static Settings S => Store.Settings;

        // ------------------------------------------------------------------
        //  Кто распознаёт
        // ------------------------------------------------------------------

        // whisper-подобные адреса /audio/transcriptions; Gemini слушает обычным запросом
        static readonly (string Provider, string Model)[] Cloud =
        {
            ("groq", "whisper-large-v3-turbo"), ("openai", "gpt-4o-mini-transcribe"), ("gemini", ""), ("mistral", "voxtral-mini-latest"), ("together", "openai/whisper-large-v3"),
        };

        static AiProvider CloudProvider
        {
            get
            {
                if (S.SttProvider is { Length: > 0 } key && key != "auto" && Ai.Find(key) is { } own) return Ai.Ready(own, out _) ? own : null;
                return Cloud.Select(c => Ai.Find(c.Provider)).FirstOrDefault(p => p != null && !string.IsNullOrEmpty(Ai.Key(p)));
            }
        }
        static bool Local => S.SttEngine != "cloud" && Vosk.Any;

        /// <summary>Готово ли распознавание; why — чего не хватает.</summary>
        public static bool Ready(out string why)
        {
            why = null;
            if (Local || CloudProvider != null) return true;
            why = "Чтобы понимать речь, скачай язык в «Настройки → ИИ → Голос» (от 41 МБ, работает без интернета) или добавь ключ Groq, Gemini или OpenAI";
            return false;
        }

        /// <summary>Чем сейчас распознаётся — для подписи.</summary>
        public static string Who => Local ? I18n.T("на этом ПК") + " · " + string.Join(" + ", Langs().Select(l => l.ToUpperInvariant())) : CloudProvider?.Name ?? "—";

        static List<string> Langs()
        {
            var have = Vosk.Installed;
            if (S.SttLang != "auto" && have.Contains(S.SttLang)) return new() { S.SttLang };
            // язык интерфейса первым; больше двух сразу не слушаем — это лишняя нагрузка
            return have.OrderBy(l => l == I18n.Current ? 0 : 1).Take(2).ToList();
        }

        // ------------------------------------------------------------------
        //  Диктовка
        // ------------------------------------------------------------------

        /// <summary>Слушает, пока не остановят. Все события приходят в фоновом потоке.</summary>
        public sealed class Session : IDisposable
        {
            readonly Mic _mic;
            readonly Rust.Vad _vad = new();
            readonly Vosk.Listener _local;
            readonly AiProvider _cloud;
            readonly List<short> _phrase = new();
            readonly Queue<short> _before = new();
            readonly CancellationTokenSource _cts = new();
            readonly bool _live;
            bool _was, _voiced;
            int _spoken;
            Task _tail = Task.CompletedTask;
            long _peek;

            /// <summary>Слова: ещё не закончены (false) или фраза целиком (true).</summary>
            public event Action<string, bool> Words;
            /// <summary>Громкость 0…1 и говорит ли человек.</summary>
            public event Action<float, bool> Level;
            public event Action<string> Failed;
            /// <summary>Не слушать (пока говорит сам помощник).</summary>
            public volatile bool Mute;

            /// <param name="live">Показывать слова, пока фраза не закончена (для облака это лишние запросы).</param>
            public Session(bool pc = false, bool live = true)
            {
                _live = live;
                if (!Ready(out var why)) throw new InvalidOperationException(I18n.T(why));
                if (Local) _local = new Vosk.Listener(Langs());
                if (_local == null || S.SttEngine == "best") _cloud = CloudProvider;
                _mic = new Mic(pc, Got);
            }

            public bool Opened(out string why) { bool ok = _mic.Opened(); why = _mic.Error; return ok; }

            void Got(short[] x, int n)
            {
                try
                {
                    if (Mute) { Level?.Invoke(0, false); return; }
                    _vad.Push(x, n, out var v);
                    bool on = v.Speaking == 1;
                    Level?.Invoke(v.Level, on);
                    if (_cloud != null) Keep(x, n, on);
                    if (_local != null)
                    {
                        if (_local.Push(x, n) is { } said) Say(said.Text, said.Final);
                        // пауза по нашему слуху короче, чем у движка, — фраза готова почти сразу
                        else if (_was && !on && _voiced) { if (_local.Finish() is { Length: > 0 } rest) Say(rest, true); _voiced = false; }
                    }
                    _was = on;
                }
                catch (Exception e) { Log.Info("ears: " + e.Message); Failed?.Invoke(e.Message); }
            }

            void Say(string text, bool final)
            {
                _voiced = !final;
                if (final && _cloud != null) return;   // «лучшее качество»: фразу допишет облако, местный движок показывал её на лету
                Words?.Invoke(text, final);
            }

            void Keep(short[] x, int n, bool on)
            {
                for (int i = 0; i < n; i++)
                {
                    if (on) _phrase.Add(x[i]);
                    else { _before.Enqueue(x[i]); if (_before.Count > Mic.Rate * 2 / 5) _before.Dequeue(); }
                }
                if (on && !_was) { _phrase.InsertRange(0, _before); _before.Clear(); _spoken = 0; }   // начало слова звучало до того, как мы его заметили
                if (on) _spoken += n;
                bool end = !on && _was || _phrase.Count > Mic.Rate * 55;
                if (end && _phrase.Count > 0)
                {
                    var part = _phrase.ToArray();
                    _phrase.Clear();
                    if (_spoken < Mic.Rate / 5) return;   // щелчок, а не слово
                    // по очереди: ответы облака приходят в порядке фраз
                    _tail = _tail.ContinueWith(_ => Send(part, true), TaskScheduler.Default).Unwrap();
                }
                else if (on && _live && _local == null && _spoken > Mic.Rate * 3 / 2 && Environment.TickCount64 - _peek > 1800 && _tail.IsCompleted)
                {
                    _peek = Environment.TickCount64;
                    var part = _phrase.ToArray();
                    _tail = Send(part, false);
                }
            }

            async Task Send(short[] part, bool final)
            {
                try
                {
                    var text = await Transcribe(part, _cts.Token, _cloud);
                    if (text != "" && !_cts.IsCancellationRequested) Words?.Invoke(text, final);
                }
                catch (Exception e) when (e is not OperationCanceledException) { Log.Info("ears cloud: " + e.Message); if (final) Failed?.Invoke(e.Message); }
                catch (OperationCanceledException) { }
            }

            /// <summary>Остановить и дождаться последней фразы.</summary>
            public async Task Stop()
            {
                _mic.Dispose();
                if (_local != null && _voiced && _local.Finish() is { Length: > 0 } rest) Say(rest, true);
                if (_cloud != null && _phrase.Count > Mic.Rate / 4) { var part = _phrase.ToArray(); _phrase.Clear(); _tail = _tail.ContinueWith(_ => Send(part, true), TaskScheduler.Default).Unwrap(); }
                await Task.WhenAny(_tail, Task.Delay(20_000));
            }

            public void Dispose()
            {
                _mic.Dispose();
                _cts.Cancel();
                _local?.Dispose();
                _vad.Dispose();
            }
        }

        // ------------------------------------------------------------------
        //  Запись → текст
        // ------------------------------------------------------------------

        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

        /// <summary>Записывает sec секунд с микрофона или то, что играет на ПК.</summary>
        public static async Task<short[]> Record(bool pc, double sec, CancellationToken ct)
        {
            var all = new List<short>((int)(sec * Mic.Rate) + Mic.Rate);
            using var mic = new Mic(pc, (x, n) => { lock (all) all.AddRange(new ArraySegment<short>(x, 0, n)); });
            if (!await Task.Run(() => mic.Opened(), ct)) throw new InvalidOperationException(I18n.T(mic.Error ?? "Звук недоступен"));
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(sec, 0.5, 120)), ct);
            mic.Dispose();
            lock (all) return all.ToArray();
        }

        /// <summary>Речь в записи; пустая строка — слов нет. Распознаёт ПК, а если нечем — провайдер.</summary>
        public static async Task<string> Transcribe(short[] x, CancellationToken ct, AiProvider cloud = null)
        {
            if (cloud == null && Local)
                return await Task.Run(() =>
                {
                    using var l = new Vosk.Listener(Langs());
                    var parts = new List<string>();
                    for (int at = 0; at < x.Length && !ct.IsCancellationRequested; at += 3200)
                    {
                        var chunk = x.AsSpan(at, Math.Min(3200, x.Length - at)).ToArray();
                        if (l.Push(chunk, chunk.Length) is { Final: true } f) parts.Add(f.Text);
                    }
                    parts.Add(l.Finish());
                    return string.Join(". ", parts.Where(p => p != "")).Trim();
                }, ct);
            var p = cloud ?? CloudProvider;
            if (p == null) { Ready(out var why); throw new InvalidOperationException(I18n.T(why)); }
            var model = S.SttModel is { Length: > 0 } own && S.SttProvider == p.Key ? own : Cloud.FirstOrDefault(c => c.Provider == p.Key).Model ?? "whisper-1";
            if (p.Key == "gemini")
            {
                var ask = new AiMsg("user", "Запиши дословно всё, что сказано в записи, на языке говорящего. Только текст, без пояснений. Если слов нет — ответь одним знаком «-».") { Parts = new() { new("audio", "audio/wav", Mic.Wav(x), null) } };
                var said = (await Ai.Talk(new[] { ask }, "Ты распознаёшь речь.", null, null, null, ct, p)).Text.Trim();
                return said is "-" or "—" ? "" : said;
            }
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(Mic.Wav(x));
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(file, "file", "speech.wav");
            form.Add(new StringContent(model), "model");
            if (S.SttLang != "auto") form.Add(new StringContent(S.SttLang), "language");
            using var req = Ai.Raw_(p, "/audio/transcriptions", form);
            using var res = await Http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException(Ai.Explain(p, (int)res.StatusCode, body));
            using var doc = JsonDocument.Parse(body);
            var text = doc.RootElement.TryGetProperty("text", out var t) ? t.GetString()?.Trim() ?? "" : "";
            return Ghost(text) ? "" : text;
        }

        /// <summary>Whisper на тишине и музыке «слышит» подписи из роликов, на которых его учили.</summary>
        internal static bool Ghost(string s) => Regex.IsMatch(s.Trim(' ', '.', '!', '♪', '…'), @"^(|субтитры (сделал|делал|создал|подогнал|создавал).*|редактор субтитров.*|продолжение следует|спасибо за просмотр|дякую за перегляд|thank(s| you) for watching|you|подписывайтесь на канал|\[?(музыка|music|applause|аплодисменты)\]?)$", RegexOptions.IgnoreCase);

        /// <summary>Что слышно, словами: для моделей, которые звук не принимают, и как подсказка тем, что принимают.</summary>
        public static async Task<string> Describe(short[] x, bool pc, CancellationToken ct)
        {
            var parts = new List<string>();
            string said = null;
            if (Rust.Describe(x, out var d))
            {
                parts.Add($"длительность {d.Seconds:0} с");
                if (d.Silence > 0.97f) return $"({parts[0]}) Тишина: " + (pc ? "на ПК ничего не играет." : "микрофон ничего не слышит.");
                parts.Add($"средняя громкость {d.Db:0} дБ");
                parts.Add(d.Speech > 0.62f ? "похоже на речь" : d.Music > 0.72f ? "похоже на музыку" : "речь вместе с музыкой или шумом");
                if (d.Bpm > 0 && d.Speech < 0.62f) parts.Add($"темп около {d.Bpm:0} ударов в минуту");
                if (d.Silence > 0.3f) parts.Add($"тишина {d.Silence * 100:0}% времени");
            }
            if (pc)
            {
                var m = MediaService.I;
                if (m.IsPlaying && !string.IsNullOrWhiteSpace(m.Title)) parts.Add($"Windows сообщает, что играет «{m.Title}»" + (string.IsNullOrWhiteSpace(m.Artist) ? "" : $" — {m.Artist}"));
                var h = AudioCapture.I.Heard;
                if (AudioCapture.I.Running && h.Key >= 0 && h.Sure > 0.5f) parts.Add("тональность " + MusicEar.KeyName(h.Key));
            }
            if (Ready(out _))
                try { said = await Transcribe(x, ct); }
                catch (Exception e) when (e is not OperationCanceledException) { parts.Add("речь распознать не удалось: " + e.Message); }
            else parts.Add("распознавание речи не настроено");
            return "(" + string.Join(", ", parts) + ")" + (said == null ? "" : said == "" ? " Слов не слышно." : " Слова: «" + said + "»");
        }

        // ------------------------------------------------------------------
        //  Голос помощника
        // ------------------------------------------------------------------

        static readonly object SayGate = new();
        static CancellationTokenSource _say;
        static Task _saying = Task.CompletedTask;
        static Task<Tongue.Voice> _making = Task.FromResult<Tongue.Voice>(null);
        /// <summary>Помощник сейчас говорит вслух.</summary>
        public static bool Talking => _talking || Readout.Now == Readout.Is.Playing;
        static volatile bool _talking;

        static readonly List<string> _said = new();
        static long _quiet = -9999;
        /// <summary>Колонки слышно в микрофоне: это собственные слова помощника, а не человека?</summary>
        public static bool Echo(string text)
        {
            if (!Talking && Environment.TickCount64 - _quiet > 1500) return false;
            string[] said; lock (_said) said = _said.ToArray();
            return said.Length > 0 && Rust.Seek(text, said).Max() > 0.62f;
        }

        internal static void Remember(string text) { lock (_said) { _said.Add(text.Trim()); if (_said.Count > 8) _said.RemoveAt(0); } }

        /// <summary>Разметку, код и ссылки вслух не читаем.</summary>
        internal static string Clean(string text)
        {
            text = Regex.Replace(text ?? "", @"```.*?(```|$)", " ", RegexOptions.Singleline);
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1");
            text = Regex.Replace(text, @"^\s*\|?[\s:|-]{5,}\|?\s*$", " ", RegexOptions.Multiline);
            return Regex.Replace(text, @"https?://\S+|[*_#`>|~]+", " ");
        }

        /// <summary>Готовый текст — фразами, как их прочитает помощник.</summary>
        internal static List<string> Phrases(string text)
        {
            var res = new List<string>();
            var r = new Reader(s => { if ((s = Clean(s)).Any(char.IsLetterOrDigit)) res.Add(s); });
            r.Add(text ?? ""); r.End();
            return res;
        }

        /// <summary>Говорит фразу после предыдущих; Hush — замолчать.</summary>
        public static void Say(string text)
        {
            text = Clean(text);
            if (!text.Any(char.IsLetterOrDigit)) return;
            Readout.Stop();
            Remember(text);
            lock (SayGate)
            {
                _say ??= new();
                var ct = _say.Token;
                // следующая фраза готовится, пока звучит предыдущая: между ними нет пауз
                double rate = S.AiVoiceRate / 100.0;
                var make = _making = Next(_making, text, rate, ct);
                _saying = _saying.ContinueWith(async _ =>
                {
                    if (ct.IsCancellationRequested) return;
                    try
                    {
                        var v = await make;
                        if (ct.IsCancellationRequested) return;
                        _talking = true; Spoken = text.Trim();
                        if (v != null) await Speaker.Play(v.Wav, ct); else await PcControl.SpeakPlain(text, null, rate, ct);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception e) { Log.Info("say: " + e.Message); }
                    finally { _talking = false; _quiet = Environment.TickCount64; }
                }, TaskScheduler.Default).Unwrap();
            }
        }
        static async Task<Tongue.Voice> Next(Task<Tongue.Voice> before, string text, double rate, CancellationToken ct)
        {
            try { await before.ConfigureAwait(false); } catch (Exception e) { if (e is not OperationCanceledException) Log.Info("voice: " + e.Message); }
            await Task.Yield();
            return await Tongue.Best(text, rate, ct).ConfigureAwait(false);
        }
        /// <summary>Фраза, которая звучит сейчас.</summary>
        public static string Spoken { get; private set; } = "";
        /// <summary>Всё, что просили сказать, уже сказано.</summary>
        public static bool Finished => _saying.IsCompleted;

        public static void Hush() { lock (SayGate) { _say?.Cancel(); _say = null; } Speaker.Paused = false; Readout.Stop(); }

        /// <summary>Читает ответ вслух, пока он ещё пишется: предложение за предложением.</summary>
        public sealed class Reader
        {
            string _rest = "";
            bool _code;
            readonly Action<string> _say;
            string _short = "";
            bool _first = true;
            public Reader(Action<string> say = null) { var to = say ?? Ears.Say; _say = x => Put(to, x); }

            /// <summary>Первая фраза звучит сразу, дальше короткие соединяем: вместе они читаются с живой интонацией.</summary>
            void Put(Action<string> to, string x)
            {
                x = _short + x; _short = "";
                // начинаем с короткого куска: он готов вдвое быстрее целого предложения
                if (_first && x.Trim().Length > 70 && Regex.Match(x[18..Math.Min(x.Length, 75)], @"[,;:—]\s") is { Success: true } c) { _first = false; to(x[..(18 + c.Index + 1)]); x = x[(18 + c.Index + 1)..]; }
                if (!_first && x.Trim().Length < 60 && !x.EndsWith('\n') && x.Any(char.IsLetterOrDigit)) { _short = x; return; }
                // очень длинное предложение ждать целиком незачем
                while (x.Length > 240 && Regex.Match(x[60..], @"[,;:—]\s") is { Success: true, Index: < 160 } m) { to(x[..(60 + m.Index + 1)]); x = x[(60 + m.Index + 1)..]; }
                if (x.Any(char.IsLetterOrDigit)) _first = false;
                to(x);
            }
            public void Add(string piece)
            {
                _rest += piece;
                while (true)
                {
                    int fence = _rest.IndexOf("```", StringComparison.Ordinal);
                    if (_code) { if (fence < 0) return; _rest = _rest[(fence + 3)..]; _code = false; continue; }
                    var m = Regex.Match(_rest, @"[.!?…]+[\s\n]|\n");
                    if (fence >= 0 && (!m.Success || fence < m.Index)) { _say(_rest[..fence]); _rest = _rest[(fence + 3)..]; _code = true; continue; }
                    if (!m.Success) return;
                    int end = m.Index + m.Length;
                    // «1.», «т. е.» — ещё не конец предложения
                    if (end < 12 && m.Value != "\n") { var next = Regex.Match(_rest[end..], @"[.!?…]+[\s\n]|\n"); if (!next.Success) return; end += next.Index + next.Length; }
                    _say(_rest[..end]);
                    _rest = _rest[end..];
                }
            }
            public void End() { if (!_code) _say(_rest + "\n"); else if (_short != "") _say("\n"); _rest = ""; }
        }
    }
}
