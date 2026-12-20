using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  2.6: КАК бот пишет в чат.
    //
    //  Telegram отключил HTML-виджеты, поэтому всё, что они умели, теперь живёт в обычных сообщениях:
    //  «карточка» — rich-сообщение (Bot API 10) с теми же данными и кнопками, которое бот правит на месте.
    //  Состояние карточки строит тот же код, что и раньше (CardState…), рисует его Core/CardRenderer.
    //
    //  Вид выбирается в настройках интеграции или прямо в боте (/style):
    //    rich    — карточки и оформление Bot API 10, кнопки внутри пузыря (по умолчанию);
    //    auto    — виджеты, если Telegram их принимает, иначе карточки;
    //    widgets — виджеты везде, где можно; отказ запоминается на час, вместо них — карточки;
    //    plain   — обычный текст с кнопками под сообщением: для старых клиентов.
    // =====================================================================
    public partial class TelegramHub
    {
        internal static readonly (string Key, string Name, string Desc)[] Styles =
        {
            ("rich", "✨ Rich-карточки", "таблицы, списки, цитаты и кнопки внутри сообщения; карточки обновляются на месте"),
            ("auto", "🪄 Авто", "виджет, если Telegram его примет, иначе rich-карточка"),
            ("widgets", "🧩 Виджеты", "мини-приложения в сообщении; пока Telegram их не принимает, вместо них приходят карточки"),
            ("plain", "📝 Обычный текст", "без нового оформления, для старых приложений Telegram"),
        };

        string StyleMode => V("style") is { } v && Styles.Any(s => s.Key == v) ? v : "rich";

        /// <summary>Кнопки внутри пузыря (Bot API 10.3); в обычном тексте — всегда под сообщением.</summary>
        bool BubbleOn => RichOn && V("btn_in") != "0";

        // ------------------------------------------------------------------
        //  Виджеты: работают ли они сейчас у Telegram
        // ------------------------------------------------------------------

        /// <summary>Telegram отказал в виджете: запоминаем, чтобы не терять время на каждое сообщение. Переживает перезапуск.</summary>
        bool WidgetsBlocked
        {
            get
            {
                if (_noWidgets) return true;
                if (!DateTime.TryParse(St("widgets_off"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)) return false;
                return (DateTime.UtcNow - at.ToUniversalTime()).TotalHours < (StyleMode == "widgets" ? 1 : 12);
            }
        }

        bool WidgetsOn => Remote == null && StyleMode is "auto" or "widgets" && !WidgetsBlocked;

        void BlockWidgets(string why)
        {
            Log.Info("telegram widgets are off: " + why);
            if (TestSink != null) { _noWidgets = true; return; }
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            OnUi(() => SetSt("widgets_off", now));
        }

        /// <summary>Отказ, который относится к самим виджетам, а не к сети, частоте или чату.</summary>
        internal static bool WidgetRefusal(int code, string message)
        {
            message ??= "";
            if (code is 429 or 401 or >= 500) return false;
            bool Has(string s) => message.Contains(s, StringComparison.OrdinalIgnoreCase);
            if (Has("chat not found") || Has("blocked by the user")) return false;
            return code == 404 || Has("widget") || Has("not_allowed") || Has("disabled") || Has("not supported") || Has("method not found");
        }

        // ------------------------------------------------------------------
        //  Карточки
        // ------------------------------------------------------------------

        /// <summary>Сообщение-карточка → отпечаток того, что в нём сейчас (чтобы не править впустую).</summary>
        readonly ConcurrentDictionary<long, string> _cards = new();
        /// <summary>В этом потоке состояние строится для карточки: без предела виджета в 1024 байта.</summary>
        static readonly AsyncLocal<bool> _asCard = new();

        bool CardMsg(long id) => _cards.ContainsKey(id);

        /// <summary>Есть ли у вида карточка: все «строчные» виды и те из «рисованных», для которых она написана ниже.</summary>
        static bool HasCard(string kind) => WK(kind) != null && (!OwnHtml.Contains(kind) && WidgetTools.Find(kind) == null || OwnCards.Contains(kind));

        /// <summary>Показывать ли вид в каталоге при текущем способе отправки.</summary>
        bool Shown(WKind k) => k.Key != "menu" && (WidgetsOn || HasCard(k.Key));

        static string CardData(string op)
        {
            var s = "cw:" + op;
            return System.Text.Encoding.UTF8.GetByteCount(s) <= 64 ? s : "cw:#" + Put(op);
        }

        CardRenderer.Card RenderCard(string kind, string state)
        {
            var c = CardRenderer.Render(state, op => CardData(kind + ":" + op), T);
            var nav = new List<object> { B("🔄 Обновить", CardData(kind + ":ref")) };
            if (kind != "menu") nav.Add(B("🧩 Все карточки", CardData(kind + ":open|menu")));
            nav.Add(B("🎛 Пульт", "nav:main"));
            c.Keys.Add(nav.ToArray());
            return c;
        }

        async Task<bool> SendCard(string kind, bool silent = false)
        {
            if (Remote != null || string.IsNullOrEmpty(V("chat")) || !HasCard(kind)) return false;
            _asCard.Value = true;
            var c = RenderCard(kind, WState(kind));
            long id = await Deliver(c.Rich, c.Plain, new { inline_keyboard = c.Keys }, silent || QuietNow());
            if (id == 0) return false;
            _cards[id] = c.Signature;
            lock (_widgets) _widgets[id] = (kind, DateTime.Now);
            SentWidget(kind, id);
            Live(id, kind);
            if (_cards.Count > 400) foreach (var old in _cards.Keys.OrderBy(x => x).Take(_cards.Count - 300)) _cards.TryRemove(old, out _);
            return true;
        }

        /// <summary>Готовая rich-разметка одним сообщением; если Telegram её не принял — обычный HTML.</summary>
        async Task<long> Deliver(string rich, string plain, object keys, bool silent)
        {
            if (RichOn && rich.Length < 32000)
            {
                var bubble = BubbleOn ? CardRenderer.Bubble(keys) : null;
                if (await SendRich(new { html = rich + bubble }, bubble != null ? null : keys, silent, 0) is long id && id != 0) return id;
            }
            var parts = Split(plain, 4000);
            var r = await Call("sendMessage", new { chat_id = V("chat"), text = parts.Count > 0 ? parts[0] : "✓", parse_mode = "HTML", link_preview_options = NoPreview, disable_notification = silent, reply_markup = keys });
            return r.ValueKind == JsonValueKind.Object && r.TryGetProperty("message_id", out var mid) ? mid.GetInt64() : 0;
        }

        /// <summary>Нарисовать карточку в уже отправленном сообщении. false — ничего не изменилось.</summary>
        async Task<bool> PaintCard(long id, string kind, string state)
        {
            var c = RenderCard(kind, state);
            if (_cards.TryGetValue(id, out var was) && was == c.Signature) return false;
            var keys = new { inline_keyboard = c.Keys };
            try
            {
                if (RichOn)
                {
                    var bubble = BubbleOn ? CardRenderer.Bubble(keys) : null;
                    try
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        await Call("editMessageText", new { chat_id = V("chat"), message_id = id, rich_message = new { html = c.Rich + bubble }, reply_markup = bubble != null ? null : (object)keys });
                        _cardLag = Math.Clamp(_cardLag * 0.7 + sw.Elapsed.TotalSeconds * 0.3, 0.1, 1.2);
                        _cards[id] = c.Signature;
                        return true;
                    }
                    catch (TgError e) when (e.Code == 400 && !e.Message.Contains("not modified") && !e.Message.Contains("not found")) { Log.Info("telegram card: " + e.Message); }
                }
                var text = c.Plain.Length > 4000 ? Split(c.Plain, 4000)[0] : c.Plain;
                await Call("editMessageText", new { chat_id = V("chat"), message_id = id, text, parse_mode = "HTML", link_preview_options = NoPreview, reply_markup = keys });
            }
            catch (TgError e) when (e.Message.Contains("not modified")) { }
            _cards[id] = c.Signature;
            return true;
        }

        /// <summary>Записать новое состояние в сообщение: карточку — правкой текста, виджет — его данными.
        /// <paramref name="make"/> вызывается уже в нужном режиме (карточке не нужен предел в 1024 байта).</summary>
        async Task PushTo(long id, string kind, Func<string> make)
        {
            if (CardMsg(id)) { _asCard.Value = true; await PaintCard(id, kind, make()); return; }
            _asCard.Value = false;
            await Call("editMessageWidgetData", new { chat_id = V("chat"), message_id = id, chat_data = make() });
        }

        /// <summary>Сообщение стало обычным меню — больше не обновлять его как карточку.</summary>
        void ForgetCard(long id)
        {
            if (!_cards.TryRemove(id, out _)) return;
            lock (_widgets) _widgets.Remove(id);
            lock (_wBack) _wBack.Remove(id);
            if (_menuWidget == id) _menuWidget = 0;
            if (_eventsMsg == id) _eventsMsg = 0;
        }

        /// <summary>Показать карточку вместо меню, в этом же сообщении.</summary>
        async Task<bool> CardInPlace(string kind, long msgId)
        {
            if (Remote != null || WidgetsOn || !HasCard(kind) || msgId == 0) return false;
            if (WFlag(kind) is { } need && !Flag(need)) return false;
            _asCard.Value = true;
            _cards[msgId] = "";
            lock (_widgets) _widgets[msgId] = (kind, DateTime.Now);
            lock (_wBack) _wBack.Remove(msgId);
            WStateDirty(kind);
            try { await PaintCard(msgId, kind, WState(kind)); }
            catch (TgError e) { Log.Info("telegram card in place: " + e.Message); ForgetCard(msgId); return false; }
            Live(msgId, kind);
            return true;
        }

        /// <summary>Нажатие кнопки карточки. Возвращает текст всплывающей подсказки.</summary>
        async Task<string> CardTap(string q, long msgId)
        {
            if (q.StartsWith('#')) { q = Get(q[1..]); if (q == null) return Stale; }
            int c = q.IndexOf(':');
            if (c <= 0) return Stale;
            string kind = q[..c], op = q[(c + 1)..];
            if (!HasCard(kind)) return Stale;
            _asCard.Value = true;
            // карточка из прошлого запуска N-Island — снова под присмотром
            _cards.TryAdd(msgId, "");
            lock (_widgets) if (!_widgets.ContainsKey(msgId)) _widgets[msgId] = (kind, DateTime.Now);
            if (op != "ref" && DoubleTap(msgId, "cw:" + q)) return "";
            string note = null;
            var st = await Serialized(msgId, async () =>
            {
                if (OwnCards.Contains(kind) && op is not "nav" && !op.StartsWith("open|"))
                {
                    note = await OwnCardOp(kind, op);
                    Live(msgId, kind);
                    return Wrap(msgId, WState(kind));
                }
                return await CardAction(q, msgId);
            });
            if (st == null) return "";
            // вид мог смениться («↗», «⬅ Назад», каталог)
            string now; lock (_widgets) now = _widgets.TryGetValue(msgId, out var w) ? w.Kind : kind;
            if (op == "ref") _cards[msgId] = "";
            await PaintCard(msgId, now, st);
            if (note == null) { using var d = JsonDocument.Parse(st); note = Integrations.S(d.RootElement, "e"); }
            return note ?? "";
        }

        // ------------------------------------------------------------------
        //  Карточки для видов, которые раньше рисовал только HTML
        // ------------------------------------------------------------------

        static readonly HashSet<string> OwnCards = new() { "remote", "pet", "sysmon", "clock", "calendar", "dice", "countdown", "counter", "score", "random", "dayprogress", "tip" };

        /// <summary>Своя память карточек: счётчик, табло, месяц календаря…</summary>
        readonly ConcurrentDictionary<string, int> _cardVars = new();

        Dictionary<string, object> OwnCard(string kind)
        {
            var sys = SystemService.I; var m = MediaService.I; var a = AudioService.I;
            int Var(string k) => _cardVars.GetValueOrDefault(k);
            Dictionary<string, object> d;
            switch (kind)
            {
                case "remote":
                {
                    var w = WeatherService.Cached;
                    d = Card(kind, "🎛 " + Cut(Environment.MachineName, 24), w != null ? $"{WeatherService.Describe(w.Code).Icon} {Wx.T(w.Temp)} · {w.City}" : null);
                    if (m.HasSession)
                    {
                        CRows(d).Add(new object[] { "T", "🎵 " + Cut(m.TrackLine, 80) });
                        if (m.HasTime) CRows(d).Add(new object[] { "p", (int)m.Position.TotalSeconds, (int)m.Duration.TotalSeconds, m.IsPlaying ? 1 : 0, m.Rate });
                    }
                    int vol = (int)Math.Round(a.Volume * 100);
                    CRows(d).Add(new object[] { "b", "⚙️ " + T("Процессор"), sys.CpuPercent() });
                    CRows(d).Add(new object[] { "b", "🧠 " + T("Память"), sys.RamPercent() });
                    if (sys.HasBattery) CRows(d).Add(new object[] { "b", (sys.Charging ? "⚡ " : "🔋 ") + T("Батарея"), sys.BatteryPercent });
                    CRows(d).Add(new object[] { "b", (a.Muted ? "🔇 " : "🔊 ") + T("Громкость"), a.Muted ? 0 : vol, null, a.Muted ? T("выкл") : vol + "%" });
                    Btns(d, Bt("⏮", "prev"), Bt(m.IsPlaying ? "⏸" : "▶", "play", "p"), Bt("⏭", "next"), Bt("♥", "like"));
                    Btns(d, Bt("🔉", "vd"), Bt(a.Muted ? "🔈" : "🔇", "mute"), Bt("🔊", "vu"), Bt(Store.Settings.Mode == "dnd" ? "🌙 ✓" : "🌙", "dnd"));
                    Btns(d, Bt("🎵 Плеер", "open|player"), Bt("🖥 Экран", "open|display"), Bt("⏻ Питание", "open|power"));
                    return d;
                }
                case "pet":
                {
                    var mood = App.Island?.MascotMood ?? "happy";
                    var st = Pet.State;
                    d = Card(kind, PetFace(mood) + " " + Pet.Name, $"{T("Уровень")} {Pet.Level} · {T(Pet.Title)} · {Cut(Environment.MachineName, 20)}");
                    CRows(d).Add(new object[] { "t", T("Сейчас") + ": " + T(Controls.Mascot.MoodNames.FirstOrDefault(x => x.Key == mood).Name ?? "спокоен") });
                    if (Store.Settings.PetCare)
                    {
                        CRows(d).Add(new object[] { "b", "🍎 " + T("Сытость"), (int)Math.Round(st.Food) });
                        CRows(d).Add(new object[] { "b", "⚡ " + T("Бодрость"), (int)Math.Round(st.Energy) });
                        CRows(d).Add(new object[] { "b", "❤️ " + T("Радость"), (int)Math.Round(st.Joy) });
                    }
                    if (Store.Settings.PetCare)
                        foreach (var q in Pet.Quests())
                            CRows(d).Add(new object[] { "k", (q.Have >= q.Goal ? "✅ " : "▫️ ") + T(q.Text), $"{q.Have}/{q.Goal}" });
                    Btns(d, Bt("🍎", "feed|apple"), Bt("🍪", "feed|cookie"), Bt("☕", "feed|coffee"), Bt("🍰", "feed|cake"), Bt("🍕", "feed|pizza"), Bt("🍉", "feed|melon"));
                    Btns(d, Bt("🎈 Играть", "play", "p"), Bt("❤️ Погладить", "stroke"), Bt(Pet.Napping ? "⏰ Разбудить" : "😴 Спать", "nap"));
                    Btns(d, Bt("💬 Поговорить", "talk"), Bt("🎱 Шар", "ball"), Bt("📸 Портрет", "photo"));
                    Btns(d, Bt("🎪 Трюк", "trick"), Bt("👗 Наряд", "dress"), Pet.GiftReady ? Bt("🎁 Подарок", "gift", "p") : Bt("🏅 Награды", "awards"));
                    if (Pet.PawWaiting) Btns(d, Bt("👈 Левая", "pawl", "p"), Bt("👉 Правая", "pawr", "p"));
                    else Btns(d, Bt("✊", "rps|0"), Bt("✌️", "rps|1"), Bt("✋", "rps|2"), Bt("🪙 Где монетка?", "paw"));
                    Btns(d, Bt("👉 Тыкнуть", "poke"), Bt("🥳", "party"), Bt("😂", "laugh"), Bt("🕺", "dance"));
                    return d;
                }
                case "sysmon":
                {
                    SampleHist();
                    int[] c, r; lock (_cpuHist) { c = _cpuHist.ToArray(); r = _ramHist.ToArray(); }
                    d = Card(kind, "📈 Нагрузка (график)", Cut(Environment.MachineName, 20));
                    CRows(d).Add(new object[] { "g", "⚙️ " + T("Процессор"), c, null, (c.Length > 0 ? c[^1] : 0) + "%", 100 });
                    CRows(d).Add(new object[] { "g", "🧠 " + T("Память"), r, null, (r.Length > 0 ? r[^1] : 0) + "%", 100 });
                    if (sys.HasBattery) CRows(d).Add(new object[] { "b", "🔋 " + T("Батарея"), sys.BatteryPercent });
                    Btns(d, Bt("📊 Кто грузит ПК", "open|apps"), Bt("🧹 Очистка", "open|cleanup"));
                    return d;
                }
                case "clock":
                    d = Card(kind, "🕐 " + DateTime.Now.ToString("HH:mm"), Fmt.Cap(DateTime.Now.ToString("dddd, d MMMM", Fmt.Ru)));
                    foreach (var z in WeatherService.WorldClocks().Take(12))
                    {
                        int diff = (int)Math.Round((z.Time - DateTime.Now).TotalHours);
                        CRows(d).Add(new object[] { "k", z.Name, z.Time.ToString("HH:mm") + (diff == 0 ? "" : $" ({(diff > 0 ? "+" : "")}{diff})") });
                    }
                    return d;
                case "calendar":
                {
                    var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(Math.Clamp(Var("cal"), -240, 240));
                    d = Card(kind, "📅 " + Fmt.Cap(first.ToString("MMMM yyyy", Fmt.Ru)));
                    var evs = Store.Data.Events.Where(e => e.Date.Year == first.Year && e.Date.Month == first.Month).OrderBy(e => e.Date).ToList();
                    bool mon = Store.Settings.CalMondayFirst;
                    int lead = mon ? ((int)first.DayOfWeek + 6) % 7 : (int)first.DayOfWeek;
                    var names = Enumerable.Range(0, 7).Select(i => Fmt.Cap(new DateTime(2024, 1, mon ? 1 : 7).AddDays(i).ToString("ddd", Fmt.Ru))).ToArray();
                    d["cal"] = new Dictionary<string, object>
                    {
                        ["lead"] = lead, ["days"] = DateTime.DaysInMonth(first.Year, first.Month), ["names"] = names,
                        ["today"] = first.Year == DateTime.Today.Year && first.Month == DateTime.Today.Month ? DateTime.Today.Day : 0,
                        ["marks"] = evs.Select(e => e.Date.Day).Distinct().ToArray(),
                    };
                    foreach (var ev in evs.Take(10)) CRows(d).Add(new object[] { "k", ev.Date.ToString("d MMM", Fmt.Ru), Cut(ev.Title, 60) });
                    Btns(d, Bt("◀", "prev"), Bt("Сегодня", "today", "p"), Bt("▶", "next"));
                    Btns(d, Bt("🗓 Ближайшие события", "open|agenda"));
                    return d;
                }
                case "dice":
                {
                    int v = Var("dice");
                    d = Card(kind, "🎲 Кубики и монетка");
                    CRows(d).Add(new object[] { "T", v == 0 ? T("Нажми — брошу") : v == 101 ? "🪙 " + T("Орёл") : v == 102 ? "🪙 " + T("Решка") : v > 10 ? $"🎲 {v / 10} + {v % 10} = {v / 10 + v % 10}" : "🎲 " + v });
                    Btns(d, Bt("🎲 Кубик", "one", "p"), Bt("🎲🎲 Два", "two"), Bt("🪙 Монетка", "coin"));
                    return d;
                }
                case "countdown":
                {
                    d = Card(kind, "⏳ Обратный отсчёт");
                    var t = DateTime.Today;
                    int toMon = ((int)DayOfWeek.Monday - (int)t.DayOfWeek + 7) % 7;
                    foreach (var (name, at) in new[] { ("До конца дня", t.AddDays(1)), ("До понедельника", t.AddDays(toMon == 0 ? 7 : toMon)), ("До Нового года", new DateTime(t.Year + 1, 1, 1)) })
                        CRows(d).Add(new object[] { "k", T(name), Du((int)(at - DateTime.Now).TotalSeconds) });
                    foreach (var ev in Store.Data.Events.Where(e => e.Date > DateTime.Now && e.Date < DateTime.Now.AddYears(20)).OrderBy(e => e.Date).Take(6))
                        CRows(d).Add(new object[] { "k", Cut(ev.Title, 34), Du((int)(ev.Date - DateTime.Now).TotalSeconds) });
                    return d;
                }
                case "counter":
                    d = Card(kind, "🔢 Счётчик");
                    CRows(d).Add(new object[] { "T", Var("count").ToString() });
                    Btns(d, Bt("−10", "-10"), Bt("−1", "-1"), Bt("+1", "+1", "p"), Bt("+10", "+10"));
                    Btns(d, Bt("Сбросить", "zero", "d"));
                    return d;
                case "score":
                    d = Card(kind, "🏆 Табло");
                    CRows(d).Add(new object[] { "T", $"🔴 {Var("s1")} : {Var("s2")} 🔵" });
                    Btns(d, Bt("🔴 +1", "a+"), Bt("🔵 +1", "b+"));
                    Btns(d, Bt("🔴 −1", "a-"), Bt("🔵 −1", "b-"), Bt("Сбросить", "zero", "d"));
                    return d;
                case "random":
                    d = Card(kind, "🎯 Случайное число");
                    CRows(d).Add(new object[] { "T", Var("rndset") == 0 ? "—" : Var("rnd").ToString() });
                    Btns(d, Bt("1–10", "10"), Bt("1–100", "100", "p"), Bt("1–1000", "1000"));
                    return d;
                case "dayprogress":
                {
                    var n = DateTime.Now;
                    double day = n.TimeOfDay.TotalDays;
                    d = Card(kind, "📆 Прогресс времени", Fmt.Cap(n.ToString("dddd, d MMMM", Fmt.Ru)));
                    void P(string name, double x) => CRows(d).Add(new object[] { "b", T(name), Math.Round(x * 100) });
                    P("День", day); P("Неделя", (((int)n.DayOfWeek + 6) % 7 + day) / 7);
                    P("Месяц", (n.Day - 1 + day) / DateTime.DaysInMonth(n.Year, n.Month)); P("Год", (n.DayOfYear - 1 + day) / (DateTime.IsLeapYear(n.Year) ? 366 : 365));
                    return d;
                }
                case "tip":
                {
                    int sum = Math.Max(0, Var("tsum")), pct = _cardVars.GetValueOrDefault("tpct", 10), ppl = Math.Max(1, Var("tppl"));
                    double total = sum * (1 + pct / 100.0);
                    d = Card(kind, "🧾 Чаевые и счёт");
                    CRows(d).Add(new object[] { "k", T("Счёт"), sum.ToString("N0", Fmt.Ru) });
                    CRows(d).Add(new object[] { "k", T("Чаевые") + $" {pct}%", (sum * pct / 100.0).ToString("N0", Fmt.Ru) });
                    CRows(d).Add(new object[] { "k", T("Итого"), total.ToString("N0", Fmt.Ru) });
                    CRows(d).Add(new object[] { "k", T("С каждого") + $" ({ppl})", Math.Ceiling(total / ppl).ToString("N0", Fmt.Ru) });
                    Btns(d, Bt("+10", "s10"), Bt("+100", "s100", "p"), Bt("+1000", "s1000"), Bt("0", "s0", "d"));
                    Btns(d, Bt("5%", "p5"), Bt("10%", "p10"), Bt("15%", "p15"), Bt("👤 +1", "n1"));
                    return d;
                }
            }
            return null;
        }

        static string PetFace(string mood) => Controls.Mascot.OldMood(mood) switch
        {
            "love" or "kiss" => "😍", "party" => "🥳", "laugh" => "😂", "dance" or "headbang" => "🕺", "sleep" => "😴", "yawn" => "🥱", "angry" => "😠", "sad" or "cry" => "😢", "curious" or "think" or "confused" => "🤔",
            "wave" => "👋", "focus" => "🧐", "cool" => "😎", "hot" => "🥵", "cold" => "🥶", "sick" => "🤒", "scared" or "alert" => "😱", "surprised" or "amazed" => "😮", "wink" => "😉", "excited" => "🤩", _ => "😊",
        };

        /// <summary>Забота о персонаже из бота. Возвращает, что он ответил; null — это не забота.</summary>
        Task<string> PetCare(string op) => op.Split('|')[0] switch
        {
            "feed" => Ui(() => "🍽 " + T(Pet.Feed(op.Contains('|') ? op.Split('|')[1] : "apple"))),
            "play" => Ui(() => "🎈 " + T(Pet.Play())),
            "stroke" => Ui(() => "❤️ " + T(Pet.Stroke())),
            "nap" => Ui(() => "😴 " + T(Pet.Nap())),
            "trick" => Ui(() => "🎪 " + T(Pet.Trick(op.Contains('|') ? op.Split('|')[1] : null))),
            "gift" => Ui(() => "🎁 " + T(Pet.Gift())),
            "dress" => Flag("control") ? Ui(() => "👗 " + T(Pet.DressUp())) : Task.FromResult(T("🔐 «Управление» выключено — включается на ПК")),
            "rps" => Ui(() => int.TryParse(op.Split('|').Last(), out var mine) ? new[] { "✊", "✌️", "✋" }[Math.Clamp(mine, 0, 2)] + " " + T(Pet.Rps(mine).Text) : T("Выбери: rps 0 — камень, 1 — ножницы, 2 — бумага")),
            "paw" => Ui(() => "🪙 " + T(Pet.PawHide())),
            "pawl" => Ui(() => "🪙 " + T(Pet.PawPick(true).Text)),
            "pawr" => Ui(() => "🪙 " + T(Pet.PawPick(false).Text)),
            "quests" => Ui(() => string.Join("\n", Pet.Quests().Select(q => (q.Have >= q.Goal ? "✅ " : "▫️ ") + T(q.Text) + $" — {q.Have}/{q.Goal}"))),
            "awards" => Ui(() => T($"Наград: {Pet.State.Badges.Count} из {Pet.Badges.Length}") + "\n" + string.Join("\n", Pet.Badges.Where(Pet.Has).Select(b => b.Emoji + " " + T(b.Name)))),
            "talk" => Ui(() => { Pet.Did("talk"); var t = Pet.Talk(); App.Island?.MascotReact(Pet.TalkMood(t), 3); return "💬 " + T(t); }),
            "ball" => Ui(() => { App.Island?.MascotReact("magic", 3); return "🎱 " + T(Pet.Ball()); }),
            _ => Task.FromResult<string>(null),
        };

        /// <summary>Объёмный портрет персонажа таким, какой он сейчас на экране.</summary>
        async Task PetPhoto(string mood = null)
        {
            await Action("upload_photo");
            var s = Store.Settings;
            var wear = Controls.Outfit.Of(s);
            string skin = s.Mascot == "none" ? "blob" : s.Mascot, now = mood ?? App.Island?.MascotMood ?? "happy";
            var tint = ColorUtil.Parse(App.Island?.MascotTintHex, Controls.MascotRig.OwnColor(skin));
            var png = await Task.Run(() => Controls.MascotRig.Portrait(skin, s.MascotHat, now == "idle" ? "happy" : now, tint, System.Windows.Media.Color.FromRgb(0x30, 0xD5, 0xFF), 720, wear));
            await Ui(() => Pet.Did("photo"));
            if (png == null) { await Message(T("Портрет умеет рисовать только объёмный персонаж — на этом ПК его ядро не запустилось.")); return; }
            var cap = $"{PetFace(now)} <b>{H(Pet.Name)}</b> · {H(T(Controls.Mascot.MoodNames.FirstOrDefault(x => x.Key == now).Name ?? "рад"))}\n{T("Уровень")} {Pet.Level} · {H(T(Pet.Title))}";
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "pet.png", cap, K(Row(B("📸 Ещё", "do:petphoto"), B("🫧 Персонаж", "do:pet"))));
        }

        async Task<string> OwnCardOp(string kind, string op)
        {
            void Add(string k, int n) => _cardVars.AddOrUpdate(k, n, (_, v) => Math.Clamp(v + n, -1_000_000, 1_000_000));
            if (op is "ref" or "") return null;
            switch (kind)
            {
                case "remote":
                    if (!Flag("control")) return T("🔐 «Управление» выключено — включается на ПК");
                    await WidgetAction("w:" + op, 0);
                    return null;
                case "pet":
                    if (op == "photo") { await PetPhoto(); return null; }
                    if (await PetCare(op) is { } said) return said;
                    await WidgetAction("p:" + op, 0);
                    return null;
                case "calendar": if (op == "today") _cardVars["cal"] = 0; else Add("cal", op == "next" ? 1 : -1); return null;
                case "dice":
                    _cardVars["dice"] = op switch { "two" => Random.Shared.Next(1, 7) * 10 + Random.Shared.Next(1, 7), "coin" => 101 + Random.Shared.Next(2), _ => Random.Shared.Next(1, 7) };
                    return null;
                case "counter":
                    if (op == "zero") _cardVars["count"] = 0;
                    else if (int.TryParse(op, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) Add("count", n);
                    return null;
                case "score":
                    if (op == "zero") { _cardVars["s1"] = 0; _cardVars["s2"] = 0; }
                    else Add(op[0] == 'a' ? "s1" : "s2", op.EndsWith('+') ? 1 : -1);
                    return null;
                case "random":
                    if (int.TryParse(op, out var max) && max is > 1 and <= 1_000_000) { _cardVars["rnd"] = Random.Shared.Next(1, max + 1); _cardVars["rndset"] = 1; }
                    return null;
                case "tip":
                    if (op == "s0") { _cardVars["tsum"] = 0; _cardVars["tppl"] = 1; }
                    else if (op[0] == 's' && int.TryParse(op[1..], out var s)) Add("tsum", s);
                    else if (op[0] == 'p' && int.TryParse(op[1..], out var p)) _cardVars["tpct"] = p;
                    else if (op == "n1") _cardVars["tppl"] = Math.Max(1, _cardVars.GetValueOrDefault("tppl", 1)) % 12 + 1;
                    return null;
            }
            return null;
        }

        // ------------------------------------------------------------------
        //  /style — вид сообщений прямо из чата
        // ------------------------------------------------------------------

        (string, object) StyleMenu()
        {
            string cur = StyleMode;
            static string On(bool v) => v ? "✅ " : "▫️ ";
            var rows = Grid(Styles.Select(s => s.Key == cur ? (object)new { text = "● " + T(s.Name), callback_data = "st:" + s.Key, style = "primary" } : B(s.Name, "st:" + s.Key)), 2).ToList();
            if (cur != "plain") rows.Add(Row(new { text = On(V("btn_in") != "0") + T("Кнопки внутри сообщения"), callback_data = "st:btn" }));
            rows.Add(Row(new { text = On(V("widgets_default") == "1") + T("Команды открывают карточки"), callback_data = "st:cards" }));
            rows.Add(Row(new { text = On(V("widgets_single") != "0") + T("Без повторов"), callback_data = "st:single" }, new { text = On(V("events_widget") != "0") + T("События одной карточкой"), callback_data = "st:events" }));
            rows.Add(Row(new { text = On(LyricsFull) + T("Текст песни целиком"), callback_data = "st:lyr" }));
            rows.Add(Row(B("👀 Показать пример", "st:demo"), B("⬅️ Назад", "nav:set")));
            return ("🎨 <b>Как бот пишет сообщения</b>\n" + string.Join("\n", Styles.Select(s => $"{T(s.Name)} — {T(s.Desc)}")) +
                    (cur is "auto" or "widgets" && WidgetsBlocked ? "\n\n⚠️ " + T("Telegram сейчас не принимает виджеты — приходят карточки. Проверю снова сам.") : ""), K(rows.ToArray()));
        }

        /// <summary>Настройка интеграции из чата: только безопасные поля оформления.</summary>
        static void SetField(Integration it, string key, string value)
        {
            if (TestSink != null) it.Cfg.Values[key] = value;
            else Integrations.SetValue(it, key, value);
        }

        async Task<string> StyleTap(string rest, long msgId)
        {
            void Flip(string k, bool on) => SetField(this, k, on ? "0" : "1");
            switch (rest)
            {
                case "btn": Flip("btn_in", V("btn_in") != "0"); break;
                case "cards": Flip("widgets_default", V("widgets_default") == "1"); break;
                case "single": Flip("widgets_single", V("widgets_single") != "0"); break;
                case "events": Flip("events_widget", V("events_widget") != "0"); break;
                case "lyr": FlipLyrics(); break;
                case "demo": await Message(StyleDemo(), K(Row(B("🎨 Вид сообщений", "nav:style"), B("🎛 Пульт", "nav:main")))); return "";
                default:
                    if (Styles.All(s => s.Key != rest)) return Stale;
                    SetField(this, "style", rest);
                    _noRich = false;                         // человек сам попросил — пробуем заново
                    if (rest is "auto" or "widgets") { _noWidgets = false; if (TestSink == null) OnUi(() => SetSt("widgets_off", "")); }
                    break;
            }
            var (h, k) = StyleMenu();
            await Edit(msgId, h, k);
            return T(Styles.First(s => s.Key == StyleMode).Name);
        }

        void FlipLyrics()
        {
            SetField(this, "lyrics_full", LyricsFull ? "0" : "1");
            Dirty(new[] { "player", "lyrics" });
        }

        static string StyleDemo() =>
            "🎨 <b>Так выглядит оформление</b>\n\n" +
            Tbl(new[] { "Что", "Как" }, new[] { new[] { T("Таблицы"), T("с рамкой и полосами") }, new[] { T("Шкалы"), "▰▰▰▰▰▰▱▱▱▱ 60%" } }) +
            "\n\n✅ " + T("чек-листы") + "\n▫️ " + T("и пустые пункты") + "\n\n1. " + T("нумерованные") + "\n2. " + T("списки") +
            "\n\n<blockquote expandable>" + T("Длинный текст прячется в цитату, которая раскрывается по нажатию.") + "\n…\n…\n…</blockquote>\n\n💡 " + T("Подсказки — цитатой") + "\n\n" +
            T("Время в твоём часовом поясе") + $" <tg-time unix=\"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\" format=\"wDT\">{DateTime.Now:HH:mm}</tg-time>";

        // самопроверка
        internal Task<bool> TestSendCard(string kind) => Task.Run(() => SendCard(kind));
        internal static bool TestHasCard(string kind) => HasCard(kind);
        internal static void TestAllowWidgets() => _noWidgets = false;
        internal string TestCardState(string kind) => Task.Run(() => { _asCard.Value = true; return WState(kind); }).GetAwaiter().GetResult();
    }
}
