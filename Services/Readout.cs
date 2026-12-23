using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Озвучка ответа по кнопке: пауза, фраза назад и вперёд, скорость. Читается одно сообщение за раз.</summary>
    public static class Readout
    {
        public enum Is { Off, Loading, Playing, Paused }
        /// <summary>Что читается: сообщение чата или ответ Slipstream.</summary>
        public static object Key { get; private set; }
        public static Is Now { get; private set; }
        public static int At { get; private set; }
        public static int Count => _all.Length;
        public static event Action Changed;

        static readonly object Gate = new();
        static string[] _all = Array.Empty<string>();
        static CancellationTokenSource _life, _one;
        static int _next;
        /// <summary>Самопроверка подставляет своё «проиграть».</summary>
        internal static Func<string, double, CancellationToken, Task<Tongue.Voice>> Make = Tongue.Best;
        internal static Func<string, Tongue.Voice, CancellationToken, Task> Play = async (text, v, ct) =>
        {
            if (v != null) { await Speaker.Play(v.Wav, ct); return; }
            await PcControl.SpeakPlain(text, null, Store.Settings.AiVoiceRate / 100.0, ct);
        };

        // ---- начало речи готовится заранее: по клику звук идёт сразу, а не через полторы секунды
        static readonly List<(string Id, Task<Tongue.Voice> Voice)> Early = new();
        internal static Func<string, double, Tongue.Voice> MakeEarly = (text, rate) => Tongue.Ahead ? Tongue.Say(text, rate, calm: true) : null;
        static string Id(string text, double rate) => $"{Store.Settings.VoiceId}|{rate}|{text}";
        static double Rate => Store.Settings.AiVoiceRate / 100.0;

        /// <summary>Человек навёл мышь на ответ или ответ только что пришёл — первая фраза уже делается.</summary>
        public static void Prepare(string text)
        {
            if (!Tongue.Ahead && MakeEarly.Target == null || string.IsNullOrWhiteSpace(text)) return;
            // начало ответа: разбирать весь длинный текст ради первой фразы незачем
            if (Ears.Phrases(text.Length > 1500 ? text[..1500] : text).FirstOrDefault() is not { } first) return;
            double rate = Rate; var id = Id(first, rate);
            lock (Early)
            {
                if (Early.Any(e => e.Id == id)) return;
                Early.Add((id, Task.Run(() => MakeEarly(first, rate))));
                if (Early.Count > 8) Early.RemoveAt(0);
            }
        }
        static Task<Tongue.Voice> Took(string text, double rate) { var id = Id(text, rate); lock (Early) return Early.FirstOrDefault(e => e.Id == id && !e.Voice.IsFaulted && !(e.Voice.IsCompleted && e.Voice.Result == null)).Voice; }

        public static bool Reads(object key) => key != null && ReferenceEquals(Key, key) && Now != Is.Off;

        public static void Toggle(object key, string text)
        {
            if (Reads(key)) { Pause(); return; }
            Start(key, text);
        }

        public static void Start(object key, string text)
        {
            Ears.Hush();
            var all = Ears.Phrases(text);
            if (all.Count == 0) return;
            CancellationToken ct;
            lock (Gate) { _life = new(); ct = _life.Token; _all = all.ToArray(); _next = 0; Key = key; At = 0; Speaker.Paused = false; }
            Set(Is.Loading);
            _ = Task.Run(() => Go(ct));
        }

        public static void Pause()
        {
            if (Now is Is.Off) return;
            Speaker.Paused = !Speaker.Paused;
            Set(Speaker.Paused ? Is.Paused : Is.Playing);
        }

        /// <summary>На фразу назад или вперёд.</summary>
        public static void Skip(int by)
        {
            lock (Gate) { if (Now == Is.Off) return; _next = Math.Clamp(At + by, 0, _all.Length); Speaker.Paused = false; _one?.Cancel(); }
        }

        public static void Stop()
        {
            lock (Gate) { if (_life == null) return; _life.Cancel(); _life = null; _all = Array.Empty<string>(); Key = null; Speaker.Paused = false; }
            Set(Is.Off);
        }

        static void Set(Is s) { Now = s; Changed?.Invoke(); }

        static async Task Go(CancellationToken ct)
        {
            // следующая фраза готовится, пока звучит эта
            var ready = new Dictionary<int, (double Rate, Task<Tongue.Voice> Voice)>();
            Task<Tongue.Voice> Get(int i, string text) { double rate = Rate; if (ready.TryGetValue(i, out var x) && x.Rate == rate && !x.Voice.IsFaulted && !x.Voice.IsCanceled) return x.Voice; var t = Took(text, rate) ?? Make(text, rate, ct); ready[i] = (rate, t); return t; }
            try
            {
                while (true)
                {
                    int i; string[] all; CancellationToken one;
                    lock (Gate)
                    {
                        ct.ThrowIfCancellationRequested();
                        i = _next; all = _all; if (i >= all.Length) break;
                        At = i; _next = i + 1; _one = CancellationTokenSource.CreateLinkedTokenSource(ct); one = _one.Token;
                    }
                    var voice = Get(i, all[i]);
                    if (!voice.IsCompleted) Set(Is.Loading);
                    var v = await voice.WaitAsync(one).ContinueWith(t => t, TaskScheduler.Default);
                    ct.ThrowIfCancellationRequested();
                    if (one.IsCancellationRequested) continue;
                    if (v.IsFaulted) throw v.Exception.InnerException;
                    if (i + 1 < all.Length) _ = Get(i + 1, all[i + 1]);
                    ready.Remove(i - 2);
                    Set(Speaker.Paused ? Is.Paused : Is.Playing);
                    Ears.Remember(all[i]);
                    await Play(all[i], v.Result, one);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { Log.Info("readout: " + e.Message); }
            if (!ct.IsCancellationRequested) Stop();
        }
    }
}
