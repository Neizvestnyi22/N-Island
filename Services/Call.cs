using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Звонок помощнику из чата: говоришь без кнопок, он отвечает вслух, перебить можно в любой момент. Работает с любой моделью —
    /// слова распознаёт и произносит сам ПК, а разговор остаётся в чате обычным текстом.
    /// </summary>
    public sealed class Call : IDisposable
    {
        public enum Is { Dialing, Listening, Hearing, Thinking, Talking, Asking, Ended }

        public static Call Active { get; private set; }
        /// <summary>Звонок начался или закончился.</summary>
        public static event Action Switched;

        public ChatSession Session { get; }
        public Is Now { get; private set; } = Is.Dialing;
        /// <summary>Что говорит человек и что говорит помощник — подписи под разговором.</summary>
        public string You { get; private set; } = "";
        public string Me { get; private set; } = "";
        public string Error { get; private set; } = "";
        public DateTime Since { get; private set; } = DateTime.Now;
        /// <summary>Громкость того, кто говорит.</summary>
        public float Level => Ears.Talking ? Speaker.Level : Muted ? 0 : _level;
        public bool Muted { get; private set; }
        /// <summary>С каждой фразой помощник получает окно под чатом.</summary>
        public Func<Task<ChatFile>> Screen { get; set; }
        public event Action Changed;

        readonly object _gate = new();
        readonly CancellationTokenSource _life = new();
        readonly Action<string> _say;
        readonly bool _test;
        Ears.Session _ears;
        string _done = "", _partial = "";
        long _heard, _quiet = Environment.TickCount64;
        float _level; bool _voice, _sending;
        AiStep _asked; string _question;

        internal Call(ChatSession s, Action<string> say = null) { Session = s; _test = say != null; _say = say ?? Ears.Say; }

        /// <summary>Позвонить. Ошибка — словами, null — на связи.</summary>
        public static async Task<string> Start(ChatSession s)
        {
            if (Active != null) return null;
            if (!Ears.Ready(out var why)) return why;
            if (Slipstream.On) Slipstream.Stop();   // микрофон один, и отвечать должен кто-то один
            var c = new Call(s);
            Active = c; Switched?.Invoke();
            Tongue.Warm();
            try
            {
                var ears = await Task.Run(() => new Ears.Session());
                if (!await Task.Run(() => ears.Opened(out _))) { ears.Opened(out var bad); ears.Dispose(); throw new InvalidOperationException(I18n.T(bad ?? "Микрофон не ответил")); }
                if (c.Now == Is.Ended) { ears.Dispose(); return null; }
                ears.Words += c.OnWords; ears.Level += c.OnLevel;
                ears.Failed += e => { c.Error = e; c.Tell(); };
                c._ears = ears;
            }
            catch (Exception e) { c.End(); return e.Message; }
            c.Begin();
            _ = Speaker.Play(Speaker.Chime(523.25, 783.99), CancellationToken.None);
            return null;
        }

        internal void Begin()
        {
            Since = DateTime.Now; _quiet = Environment.TickCount64;
            Session.Aloud = Speak; Session.Changed += Look;
            Set(Is.Listening);
            _ = Pulse(_life.Token);
        }

        public void End()
        {
            if (Now == Is.Ended) return;
            Now = Is.Ended;
            _life.Cancel();
            Session.Changed -= Look; Session.Aloud = null;
            if (!_test) Ears.Hush();
            var e = _ears; _ears = null;
            if (e != null) Task.Run(e.Dispose);
            if (Active == this) { Active = null; _ = Speaker.Play(Speaker.Chime(659.25, 440), CancellationToken.None); }
            Changed?.Invoke(); Switched?.Invoke();
        }
        public void Dispose() => End();

        public void Mute() { Muted = !Muted; if (_ears is { } e) e.Mute = Muted; lock (_gate) { _done = _partial = ""; } You = ""; Tell(); }
        /// <summary>Замолчать и слушать дальше.</summary>
        public void Interrupt() { if (!_test) Ears.Hush(); if (Session.Busy) Session.Stop(); Me = ""; Set(Is.Listening); }

        void Tell() => Changed?.Invoke();
        void Set(Is s) { if (Now == Is.Ended || Now == s) return; Now = s; Tell(); }

        // ------------------------------------------------------------------
        //  Человек говорит
        // ------------------------------------------------------------------

        internal void OnLevel(float v, bool on) { _level = v; _voice = on; if (on) _quiet = Environment.TickCount64; }

        static readonly Regex Bye = new(@"^(?:всё\s+)?(?:положи трубку|заверши(?:ть)? (?:звонок|разговор)|закончи(?:ть)? (?:звонок|разговор)|поклади слухавку|заверши дзвінок|закінчи (?:дзвінок|розмову)|hang up|end (?:the )?call)[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal void OnWords(string text, bool final)
        {
            if (Now is Is.Ended or Is.Dialing || Muted || string.IsNullOrWhiteSpace(text)) return;
            if (!_test && Ears.Echo(text)) return;   // собственный голос из колонок
            _quiet = _heard = Environment.TickCount64;
            text = text.Trim();
            int words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (Now == Is.Talking)
            {
                // «угу» не перебивает, а два слова или «стоп» — уже да
                if (words < 2 && !Reflex.Stop(text)) return;
                bool stop = Reflex.Stop(text) && words <= 3;
                Interrupt();
                if (stop) { lock (_gate) { _done = _partial = ""; } You = ""; Tell(); return; }
            }
            if (final && Bye.IsMatch(text)) { Task.Run(End); return; }
            if (Now == Is.Asking && Reply(text, final)) return;
            lock (_gate)
            {
                if (final) { _done = (_done + " " + text).Trim(); _partial = ""; } else _partial = text;
                You = (_done + " " + _partial).Trim();
            }
            if (Now == Is.Listening) Set(Is.Hearing); else Tell();
        }

        /// <summary>Сколько ждать продолжения: на «и», «потому что», «в» человек ещё не закончил, а вопрос ясен сразу.</summary>
        internal static int Patience(string s)
        {
            s = s.Trim().ToLowerInvariant();
            if (Regex.IsMatch(s, @"(?:^|\s)(?:и|а|но|или|что|чтобы|потому|если|когда|как|в|на|с|к|у|о|для|от|до|по|за|из|про|мне|мой|это|ну|э+|і|й|але|або|що|щоб|якщо|коли|як|з|до|та|це|мені|and|or|but|the|a|to|of|in|for|with|if|that|because|um+|uh+)[,.…]*$")) return 1700;
            if (s.EndsWith('?')) return 450;
            return s.Split(' ').Length <= 2 ? 900 : 650;
        }

        async Task Pulse(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(50, ct); } catch (OperationCanceledException) { return; }
                try
                {
                    string all; bool more;
                    lock (_gate) { all = _done; more = _partial != ""; }
                    if (all != "" && !more && !_voice && !_sending && Now != Is.Asking && Environment.TickCount64 - _heard > Patience(all)) { lock (_gate) _done = ""; await Hear(all); }
                    // движок не закрыл фразу сам, а человек уже молчит
                    else if (more && !_voice && Environment.TickCount64 - _heard > 1600) lock (_gate) { _done = (_done + " " + _partial).Trim(); _partial = ""; }
                    if (Now is Is.Thinking or Is.Talking)
                    {
                        if (Ears.Talking && !_test) { Me = Ears.Spoken; if (Now == Is.Thinking) Set(Is.Talking); }
                        else if (!Session.Busy && !_sending && (_test || Ears.Finished)) { _quiet = Environment.TickCount64; Set(Is.Listening); }
                    }
                    if (Now == Is.Listening && Environment.TickCount64 - _quiet > 5 * 60_000) { End(); return; }
                }
                catch (Exception e) { Log.Info("call: " + e.Message); Error = e.Message; _sending = false; Set(Is.Listening); }
            }
        }

        async Task Hear(string text)
        {
            _sending = true; Error = "";
            try
            {
                var files = new List<ChatFile>();
                if (Screen is { } shot) try { if (await shot() is { } f) files.Add(f); } catch (Exception e) { Error = e.Message; }
                if (Session.Busy)
                {
                    // добавил по ходу: если ответ ещё не начат, это тот же вопрос целиком
                    bool fresh = Session.Live == "" && Session.Steps.Count == 0;
                    var was = fresh ? Session.Doc.Messages.LastOrDefault(m => m.Role == "user") : null;
                    Session.Stop();
                    for (int i = 0; i < 100 && Session.Busy; i++) await Task.Delay(30, _life.Token);
                    if (was != null)
                    {
                        int at; lock (Session.Doc.Messages) at = Session.Doc.Messages.FindIndex(m => ReferenceEquals(m, was));
                        text = was.Text + " " + text;   // вопрос без ответа чат мог уже убрать — тогда он уходит заново целиком
                        if (at >= 0) { Me = ""; Now = Is.Thinking; Tell(); Watch(Session.Edit(at, text)); return; }
                    }
                }
                Me = ""; Now = Is.Thinking; Tell();
                Watch(Session.Send(text, files.Count > 0 ? files : null));
            }
            finally { _sending = false; }
        }

        async void Watch(Task answer)
        {
            try { await answer; } catch (Exception e) { Log.Info("call: " + e.Message); }
            if (Now == Is.Ended) return;
            You = "";
            if (Session.Error is { Length: > 0 } bad) { Error = bad; _say(I18n.T("Не получилось ответить.")); }
            Tell();
        }

        // ------------------------------------------------------------------
        //  Помощник говорит и спрашивает
        // ------------------------------------------------------------------

        void Speak(string s) { if (Now == Is.Ended) return; if (_test) Me = s; _say(s); if (_test) Set(Is.Talking); }

        /// <summary>Чат ждёт разрешения или ответа — спрашиваем вслух.</summary>
        void Look()
        {
            var step = Session.Waiting; var q = Session.Question;
            if (step == null && q == null) { if (_asked != null || _question != null) { _asked = null; _question = null; Set(Is.Thinking); } Tell(); return; }
            if (step != null && ReferenceEquals(step, _asked) || step == null && q == _question) return;
            _asked = step; _question = step == null ? q : null;
            Set(Is.Asking);
            var ask = step != null ? I18n.T("Разрешить?") + " " + I18n.T(step.Title) + (step.What == "" ? "" : ": " + step.What) : q + (Session.Options.Length > 0 ? " " + string.Join(", ", Session.Options) : "");
            Me = ask; _say(ask); Tell();
        }

        bool Reply(string text, bool final)
        {
            if (_asked != null)
            {
                // разрешение — только ясное «да» целой фразой, на обрывках не соглашаемся
                if (!final) { You = text; Tell(); return true; }
                if (Reflex.No(text)) { Session.Allow(AiAnswer.No); return true; }
                if (Reflex.Yes(text) && text.Split(' ').Length <= 4) { Session.Allow(AiAnswer.Once); return true; }
                _say(I18n.T("Скажи «да» или «нет».")); return true;
            }
            You = text; Tell();
            if (final) Session.Say(text);
            return true;
        }

        /// <summary>Как отвечать в разговоре вслух.</summary>
        internal const string Manner = "\n\nСейчас вы говорите голосом, как по телефону. Отвечай коротко, живой разговорной речью: обычно одно-три предложения, без разметки, списков, таблиц, ссылок и смайлов. " +
            "Числа и сокращения пиши так, как их произносят. Подробности предлагай, а не вываливай. Слова распознаны на слух — ошибки понимай по смыслу, а если не ясно, переспроси.";
    }
}
