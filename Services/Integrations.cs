using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Поле настройки интеграции. Kind: text | secret | multi | bool | choice (варианты — Choices).</summary>
    public record HubField(string Key, string Label, string Hint = "", string Kind = "text", bool Required = true, string Default = "", (string Key, string Name, string Desc)[] Choices = null);

    /// <summary>Строка на странице «Сервисы»: запись, кнопка действия или переключатель.</summary>
    public class HubRow
    {
        public string Title, Sub, Url, ActionText;
        public Func<Task<string>> Action;
        public bool? On;
        public Func<bool, Task<string>> Toggle;
    }

    /// <summary>Событие острова, которое можно переслать наружу (Telegram, ntfy, Discord, вебхук).</summary>
    public record HubEvent(string Kind, string Title, string Text);

    public class IntegrationConfig
    {
        public bool Enabled { get; set; }
        public Dictionary<string, string> Values { get; set; } = new();
        /// <summary>Какие события пересылать (для Telegram, ntfy, Discord, вебхука). null — по умолчанию.</summary>
        public List<string> Events { get; set; }
        /// <summary>Служебное: offset Telegram, последние id, состояния.</summary>
        public Dictionary<string, string> State { get; set; } = new();
    }

    /// <summary>Подключаемый сервис. Опрос, пересылка событий и строки для страницы «Сервисы».</summary>
    public abstract class Integration
    {
        public abstract string Key { get; }
        public abstract string Name { get; }
        public abstract string Glyph { get; }
        public abstract string Color { get; }
        public abstract string Desc { get; }
        public virtual string Help => null;
        public virtual string HelpUrl => null;
        public virtual HubField[] Fields => Array.Empty<HubField>();
        /// <summary>Какие события умеет пересылать (null — не умеет).</summary>
        public virtual string[] CanSend => null;
        public virtual string[] DefaultSend => new[] { "timer", "reminder", "call", "alert" };
        /// <summary>Как часто опрашивать, с (0 — не опрашивать).</summary>
        public virtual int PollSeconds => 0;
        public virtual bool Scrobbler => false;

        public virtual IntegrationConfig Cfg => Integrations.Cfg(Key);
        public bool Enabled => Cfg.Enabled;
        public string V(string key) => Integrations.Value(this, key);
        public bool Flag(string key) => V(key) == "1";
        public bool Ready => Fields.Where(f => f.Required).All(f => !string.IsNullOrWhiteSpace(V(f.Key)));
        public IEnumerable<string> Lines(string key) => (V(key) ?? "").Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(s => s.Length > 0);
        public string St(string k) => Cfg.State.TryGetValue(k, out var v) ? v : null;
        /// <summary>Запомнить служебное значение (null — забыть). Опрос идёт из разных потоков, поэтому словарь меняем целиком, а одинаковое не пишем.</summary>
        public void SetSt(string k, string v)
        {
            lock (Integrations.StateLock)
            {
                var old = Cfg.State;
                if (old.TryGetValue(k, out var was) ? was == v : v == null) return;
                var next = new Dictionary<string, string>(old);
                if (v == null) next.Remove(k); else next[k] = v;
                Cfg.State = next;
            }
            Store.SaveSettings();
        }

        /// <summary>Список недавнего (id, ссылки) — новые впереди; старые не забываем, пока влезают: запись, которая ушла из ответа и вернулась, не покажется новой.</summary>
        protected HashSet<string> Seen(string key, char sep = '\n') => (St(key) ?? "").Split(sep, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        protected void Remember(string key, IEnumerable<string> ids, int keep = 400, char sep = '\n') =>
            SetSt(key, string.Join(sep, ids.Where(x => !string.IsNullOrEmpty(x)).Concat((St(key) ?? "").Split(sep, StringSplitOptions.RemoveEmptyEntries)).Distinct().Take(keep)));

        /// <summary>Перевод служебных слов в строках сервиса: сами строки на странице не переводятся, в них чужой текст.</summary>
        protected static string T(string s) => I18n.T(s);
        protected static string Clock => DateTime.Now.ToString("HH:mm");

        // что показать в острове и в настройках
        public string Status = "";
        public bool Ok;
        public List<HubRow> Rows = new();
        internal DateTime NextPoll;
        internal int Fails;
        /// <summary>Один опрос за раз: иначе долгий ответ сервера наложится на следующий, и команда из чата выполнится дважды.</summary>
        internal readonly System.Threading.SemaphoreSlim Gate = new(1, 1);

        /// <summary>Проверка подключения: короткий понятный результат или исключение с причиной.</summary>
        public virtual async Task<string> Test()
        {
            await Poll();
            return Rows.Count > 0 ? $"Работает ✓ Записей: {Rows.Count}" : "Работает ✓";
        }

        public virtual Task Poll() => Task.CompletedTask;
        public virtual Task Send(HubEvent e) => Task.CompletedTask;
        public virtual Task NowPlaying(Track t) => Task.CompletedTask;
        public virtual Task Scrobble(Track t) => Task.CompletedTask;

        protected static HttpClient Http => Integrations.Http;
        protected static string Esc(string s) => Uri.EscapeDataString(s ?? "");
        protected void Notify(string title, string sub, string url = null, bool important = false) => Integrations.Notify(this, title, sub, url, important);
    }

    public record Track(string Title, string Artist, string Album, double Duration, DateTime StartedUtc);

    /// <summary>Все интеграции: настройки (секреты — DPAPI), опрос по расписанию, пересылка событий, скробблинг.</summary>
    public static class Integrations
    {
        public static readonly HttpClient Http = MakeHttp();

        internal static readonly object StateLock = new();

        static HttpClient MakeHttp()
        {
            var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 64 * 1024 * 1024 };   // чужой сервер не должен забить память
            h.DefaultRequestHeaders.UserAgent.ParseAdd($"NIsland/{AppInfo.Version} (+https://github.com/Neizvestnyi22/N-Island)");
            return h;
        }

        /// <summary>Свой сервис добавлен или удалён — список меняем целиком: его в это время может читать опрос или бот.</summary>
        internal static void Add(Integration it) => All = new(All) { it };
        internal static void Drop(Integration it) => All = All.Where(i => i != it).ToList();

        public static List<Integration> All { get; private set; } = new()
        {
            new TelegramHub(), new NtfyHub(), new DiscordHub(), new WebhookHub(), new HomeAssistantHub(), new GitHubHub(), new TodoistHub(),
            new CalendarHub(), new RssHub(), new ListenBrainzHub(), new LastFmHub(), new RatesHub(), new NovaPoshtaHub(), new UptimeHub(),
            new MailHub(), new SlackHub(), new GotifyHub(), new TogglHub(), new WakaTimeHub(),
            new PushoverHub(), new PushbulletHub(), new MatrixHub(), new NotionHub(), new TrelloHub(), new LinearHub(), new JiraHub(), new GitLabHub(),
            new TwitchHub(), new SteamHub(), new MastodonHub(), new BlueskyHub(), new HackerNewsHub(), new HueHub(), new StocksHub(),
            new FreeGamesHub(), new GameDealsHub(), new QuakesHub(), new SpaceWeatherHub(), new ApodHub(), new ReleasesHub(), new OnThisDayHub(),
            new YouTubeHub(), new LaunchesHub(), new Formula1Hub(), new HolidaysHub(), new FearGreedHub(), new StatusHub(),
        };

        public static readonly (string Key, string Name)[] EventKinds =
        {
            ("timer", "Таймер и помодоро"), ("reminder", "Напоминания и календарь"), ("call", "Звонки"), ("notify", "Уведомления приложений"),
            ("track", "Сейчас играет"), ("vpn", "VPN"), ("battery", "Батарея и устройства"), ("alert", "Важное от сервисов"),
            ("net", "Интернет пропал или появился"), ("parcel", "Посылки"), ("mail", "Новые письма"), ("agent", "ИИ-агенты на ПК"),
        };

        public static event Action Changed;
        public static void RaiseChanged() => Changed?.Invoke();

        public static IntegrationConfig Cfg(string key)
        {
            var d = Store.Settings.Integrations ??= new();
            if (!d.TryGetValue(key, out var c) || c == null) d[key] = c = new IntegrationConfig();
            c.Values ??= new();
            c.State ??= new();
            return c;
        }

        public static Integration Get(string key) => All.FirstOrDefault(i => i.Key == key);

        public static string Value(Integration it, string key)
        {
            var f = it.Fields.FirstOrDefault(x => x.Key == key);
            if (!it.Cfg.Values.TryGetValue(key, out var v) || v == null) return f?.Default ?? "";
            return f?.Kind switch
            {
                "secret" => Secret.Unprotect(v) ?? "",
                "multikey" => Secret.Unprotect(v) ?? (v.Contains(':') ? v : ""),   // сохранённые до 3.0 — ещё открытым текстом
                _ => v,
            };
        }

        public static void SetValue(Integration it, string key, string value)
        {
            var f = it.Fields.FirstOrDefault(x => x.Key == key);
            value = value?.Trim() ?? "";
            // поле просто покинули, ничего не изменив, — ни записи на диск, ни лишнего опроса
            bool had = it.Cfg.Values.TryGetValue(key, out var raw) && raw != null;
            if (Value(it, key) == value && (value != "" || !had || raw == "")) return;
            it.Cfg.Values[key] = f?.Kind is "secret" or "multikey" && value != "" ? Secret.Protect(value) : value;
            it.NextPoll = DateTime.MinValue;
            it.Fails = 0;
            Store.SaveSettings();
        }

        public static void SetEnabled(Integration it, bool on)
        {
            it.Cfg.Enabled = on;
            it.NextPoll = DateTime.MinValue;
            it.Fails = 0;
            if (!on) { it.Rows = new(); it.Status = ""; it.Ok = false; }
            Store.SaveSettings();
            Changed?.Invoke();
        }

        public static IList<string> Events(Integration it) => it.Cfg.Events ?? it.DefaultSend.ToList();

        public static void SetEvent(Integration it, string kind, bool on)
        {
            var list = Events(it).ToList();
            list.Remove(kind);
            if (on) list.Add(kind);
            it.Cfg.Events = list;
            Store.SaveSettings();
        }

        public static IEnumerable<Integration> Active => All.Where(i => i.Enabled && i.Ready);

        // ------------------------------------------------------------------
        //  Опрос по расписанию
        // ------------------------------------------------------------------

        static DispatcherTimer _timer;

        public static void Start()
        {
            if (_timer != null) return;
            CustomHubs.Load();
            Ai.SealHeaders();
            // тревога и Монобанк убраны в 1.8 — их настройки (и ключ Монобанка) больше не храним
            if (Store.Settings.Integrations is { } cfg && (cfg.Remove("alerts") | cfg.Remove("monobank"))) Store.SaveSettings();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _timer.Tick += (_, __) => Tick();
            _timer.Start();
            MediaService.I.TrackChanged += OnTrack;
            MediaService.I.Changed += OnTrackMaybeStarted;
            ClipboardService.I.Copied += c => NovaPoshtaHub.OnCopied(c?.Text);
            // интернет пропал / появился — можно переслать на телефон (сообщение уйдёт, когда связь вернётся)
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (_, e) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => OnNetwork(e.IsAvailable)));
        }

        static DateTime _netLostAt;

        static void OnNetwork(bool up)
        {
            if (!up) { _netLostAt = DateTime.Now; return; }
            if (_netLostAt == default) return;
            var off = DateTime.Now - _netLostAt;
            _netLostAt = default;
            if (off.TotalSeconds < 20) return;   // короткие переподключения Wi-Fi не считаем
            // пока связи не было, сообщение всё равно не дошло бы — отправляем одно, когда она вернулась
            Publish("net", "Интернет снова есть", $"Связи не было {(off.TotalMinutes < 1 ? (int)off.TotalSeconds + " с" : (int)off.TotalMinutes + " мин")} (с {DateTime.Now - off:HH:mm})");
        }

        static void Tick()
        {
            var now = DateTime.Now;
            foreach (var it in Active.Where(i => i.PollSeconds > 0 && now >= i.NextPoll).ToList())
            {
                it.NextPoll = now.AddSeconds(it.PollSeconds);
                _ = PollOne(it);
            }
            ScrobbleTick();
        }

        public static async Task PollOne(Integration it)
        {
            if (!await it.Gate.WaitAsync(0)) return;   // предыдущий опрос ещё идёт
            try
            {
                await it.Poll();
                it.Ok = true;
                it.Fails = 0;
                if (string.IsNullOrEmpty(it.Status) || it.Status.StartsWith("Ошибка")) it.Status = "Обновлено " + DateTime.Now.ToString("HH:mm");
            }
            catch (Exception e)
            {
                it.Ok = false;
                it.Fails++;
                it.Status = "Ошибка: " + Reason(e);
                // не долбим сервис, который не отвечает: 2, 4, 8… минут, но не реже раза в полчаса
                it.NextPoll = DateTime.Now.AddSeconds(Math.Min(1800, it.PollSeconds * Math.Pow(2, Math.Min(it.Fails, 5))));
                if (it.Fails == 1) Log.Info($"hub {it.Key}: {e.Message}");
            }
            finally { it.Gate.Release(); }
            if (!it.Enabled) { it.Rows = new(); it.Status = ""; it.Ok = false; }   // выключили, пока шёл опрос
            Changed?.Invoke();
        }

        /// <summary>Кнопка «Проверить»: ждёт, пока закончится фоновый опрос, и не даёт ему начаться посреди проверки.</summary>
        public static async Task<string> TestOne(Integration it)
        {
            bool mine = await it.Gate.WaitAsync(TimeSpan.FromSeconds(20));
            try
            {
                var msg = await it.Test();
                it.Ok = true;
                it.Fails = 0;
                it.Status = msg;
                it.NextPoll = DateTime.Now.AddSeconds(it.PollSeconds);
                return msg;
            }
            catch (Exception e) { it.Ok = false; if (it.Enabled) it.Status = "Ошибка: " + Reason(e); throw; }
            finally { if (mine) it.Gate.Release(); }
        }

        /// <summary>Понятная причина ошибки без технического мусора.</summary>
        public static string Reason(Exception e)
        {
            if (e is HttpRequestException h && h.StatusCode is { } code)
                return (int)code switch
                {
                    401 or 403 => "неверный ключ или токен (" + (int)code + ")",
                    404 => "адрес не найден (404)",
                    429 => "слишком много запросов, попробую позже",
                    >= 500 => "сервис временно недоступен (" + (int)code + ")",
                    _ => "ответ " + (int)code,
                };
            if (e is OperationCanceledException) return "нет ответа (тайм-аут)";
            if (e.InnerException is System.Security.Authentication.AuthenticationException or System.Security.Cryptography.CryptographicException) return "сертификат сервера не прошёл проверку";
            if (e is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } or System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.NoData })
                return "такого адреса нет (или нет интернета)";
            if (e is System.IO.FileNotFoundException or System.IO.DirectoryNotFoundException) return "файл не найден";
            if (e is System.IO.IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) }) return "файл занят другой программой";
            if (e is HttpRequestException or System.Net.Sockets.SocketException or System.IO.IOException) return "нет связи с сервером";
            if (e is JsonException or KeyNotFoundException or System.Xml.XmlException) return "сервис прислал непонятный ответ";
            if (e is UriFormatException) return "неверный адрес";
            return e.Message.Length > 160 ? e.Message[..160] : e.Message;
        }

        /// <summary>Временная беда (нет сети, сервер упал, слишком часто) — есть смысл повторить позже.</summary>
        internal static bool Temporary(Exception e) =>
            e is OperationCanceledException or System.Net.Sockets.SocketException or System.IO.IOException
            || e is HttpRequestException h && (h.StatusCode is not { } c || (int)c >= 500 || (int)c == 429);

        /// <summary>Адрес сервера, как его вводят люди: без https:// и с лишним «/» на конце. Домашний адрес без протокола — http.</summary>
        internal static string BaseUrl(string s, string fallback = "")
        {
            s = (s ?? "").Trim().TrimEnd('/');
            if (s == "") return fallback;
            if (s.Contains("://")) return s;
            var host = s.Split('/', ':')[0];
            bool home = host == "localhost" || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) || !host.Contains('.')
                || System.Net.IPAddress.TryParse(host, out var ip) && Osint.IsPrivate(ip);
            return (home ? "http://" : "https://") + s;
        }

        /// <summary>Полный адрес, как его вставили: только добавляем протокол. Путь и «/» на конце не трогаем — для вебхука это другой адрес.</summary>
        internal static string FullUrl(string s)
        {
            s = (s ?? "").Trim().Trim('"', '\'');
            if (s == "" || System.Text.RegularExpressions.Regex.IsMatch(s, @"^[a-z][a-z0-9+.\-]*://", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return s;
            var b = BaseUrl(s);
            return s.EndsWith('/') ? b + "/" : b;
        }

        /// <summary>Число из поля настройки: «7,5», «7.5 %», «1 000».</summary>
        internal static double Num(string s, double def = 0) =>
            double.TryParse(System.Text.RegularExpressions.Regex.Replace((s ?? "").Replace(',', '.'), @"[^\d.\-]", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;

        /// <summary>Цена в долларах: крупная — без копеек, мелкие монеты — до значащих цифр (0,00001234, а не 0,0000).</summary>
        internal static string Usd(double v)
        {
            double a = Math.Abs(v);
            var us = CultureInfo.GetCultureInfo("en-US");
            if (a >= 100) return "$" + v.ToString("N0", us);
            if (a >= 1) return "$" + v.ToString("N2", us);
            if (a == 0) return "$0";
            int digits = Math.Clamp((int)Math.Ceiling(-Math.Log10(a)) + 3, 4, 14);
            return "$" + v.ToString("0." + new string('#', digits), us);
        }

        // ------------------------------------------------------------------
        //  События острова → наружу
        // ------------------------------------------------------------------

        static string _lastSig;
        static DateTime _lastAt;

        /// <summary>Вид всплывашки острова → вид события для пересылки (null — не пересылаем).</summary>
        public static string KindOf(string activityKind) => activityKind switch
        {
            "timer" or "pomodoro" => "timer",
            "event" or "water" or "eye" or "stand" or "prayer" => "reminder",
            "incall" or "callstart" => "call",
            "notif" or "notifkey" => "notify",
            "vpn" => "vpn",
            "lowbat" or "battery" or "usb" => "battery",
            "alert" => "alert",
            _ => null,
        };

        public static void Publish(string kind, string title, string text, Integration from = null)
        {
            if (kind == null) return;
            var sig = kind + "|" + title + "|" + text;
            if (sig == _lastSig && (DateTime.Now - _lastAt).TotalSeconds < 10) return;
            _lastSig = sig;
            _lastAt = DateTime.Now;
            var e = new HubEvent(kind, title ?? "", text ?? "");
            foreach (var it in Active.Where(i => i.CanSend != null && i != from && Events(i).Contains(kind)).ToList())
            {
                var target = it;
                _ = Task.Run(async () =>
                {
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            await target.Send(e);
                            if (target.Status.StartsWith("Не отправлено")) target.Status = "Отправлено " + DateTime.Now.ToString("HH:mm");
                            break;
                        }
                        catch (Exception ex)
                        {
                            // сеть моргнула — пробуем ещё дважды; тайм-аут не повторяем: сообщение могло дойти, и пришло бы второе
                            if (attempt < 2 && Temporary(ex) && ex is not OperationCanceledException) { await Task.Delay(attempt == 0 ? 4000 : 20000); continue; }
                            target.Status = "Не отправлено: " + Reason(ex);
                            Log.Info($"hub send {target.Key}: {ex.Message}");
                            break;
                        }
                    }
                });
            }
        }

        /// <summary>Только для самопроверки: видит сообщения, которые иначе ушли бы во всплывашки.</summary>
        internal static Action<Integration, string, string> Tap;

        /// <summary>Сообщение от сервиса — во всплывашку острова (и, если важное, в пересылку).</summary>
        public static void Notify(Integration it, string title, string sub, string url, bool important)
        {
            Tap?.Invoke(it, title, sub);
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (important) Sound.Play(SoundEvent.Alert);
                App.Island?.ShowActivity(new Activity
                {
                    Kind = important ? "alert" : "hub", Glyph = it.Glyph, Tint = ColorUtil.Parse(it.Color, System.Windows.Media.Colors.White),
                    Title = title, Sub = sub, Seconds = important ? 12 : 6, Wide = true,
                    OnClick = url != null ? () => SystemService.OpenWeb(url) : () => App.Island.Expand("hub"),
                });
                NotificationLog.Add(new Toast { App = it.Name, Title = title, Body = sub });
                if (important) Publish("alert", title, sub, it);
            }));
        }

        // ------------------------------------------------------------------
        //  Скробблинг (Last.fm, ListenBrainz): «сейчас играет» сразу, прослушивание — после половины трека или 4 минут
        // ------------------------------------------------------------------

        static Track _cur;
        static double _played;
        static bool _scrobbled;
        static DateTime _lastTick = DateTime.Now, _flushAt;
        static double _lastPos;

        static void OnTrackMaybeStarted()
        {
            // первый трек после запуска приходит без TrackChanged
            if (_cur == null && MediaService.I.HasSession && MediaService.I.Title != "") OnTrack();
        }

        static void OnTrack()
        {
            var m = MediaService.I;
            if (string.IsNullOrEmpty(m.Title)) return;
            var (title, artist) = LyricsService.CleanForScrobble(m.Title, m.Artist, m.FromBrowser);
            var t = new Track(title, artist, m.Album, m.Duration.TotalSeconds, DateTime.UtcNow);
            if (_cur != null && _cur.Title == t.Title && _cur.Artist == t.Artist) return;
            _cur = t;
            _played = 0;
            _lastPos = 0;
            _scrobbled = false;
            if (artist == "") return;
            Publish("track", artist + " — " + title, MediaService.I.AppName);
            foreach (var it in Active.Where(i => i.Scrobbler && (m.FromBrowser ? i.Flag("browsers") : true)).ToList())
            {
                var target = it;
                _ = Task.Run(async () => { try { await target.NowPlaying(t); } catch (Exception e) { target.Status = "Ошибка: " + Reason(e); } });
            }
        }

        static void ScrobbleTick()
        {
            var now = DateTime.Now;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            var m = MediaService.I;
            if (now >= _flushAt)
            {
                _flushAt = now.AddMinutes(5);
                foreach (var it in Active.Where(i => i.Scrobbler && i.St("queue") != null).ToList()) _ = Task.Run(() => FlushScrobbles(it));
            }
            if (_cur == null || !m.IsPlaying || dt > 30) return;
            double dur = m.Duration.TotalSeconds > 1 ? m.Duration.TotalSeconds : _cur.Duration, pos = m.Position.TotalSeconds;
            // трек на повторе: дошёл до конца и начался сначала — это новое прослушивание
            bool again = _scrobbled && dur >= 30 && _lastPos > dur - 15 && pos < 15;
            _lastPos = pos;
            if (again)
            {
                _cur = _cur with { StartedUtc = DateTime.UtcNow.AddSeconds(-pos) };
                _played = 0;
                _scrobbled = false;
            }
            if (_scrobbled) return;
            _played += dt;
            if (dur > 0 && dur < 30) return;   // меньше 30 с — по правилам Last.fm не скробблим
            double need = dur > 0 ? Math.Min(dur / 2, 240) : 240;
            if (_played < need || _cur.Artist == "") return;
            _scrobbled = true;
            var t = _cur with { Duration = dur };
            foreach (var it in Active.Where(i => i.Scrobbler && (m.FromBrowser ? i.Flag("browsers") : true)).ToList())
            {
                var target = it;
                _ = Task.Run(async () =>
                {
                    await ScrobbleOne(target, t);
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
                });
            }
        }

        static async Task ScrobbleOne(Integration it, Track t)
        {
            try
            {
                await it.Scrobble(t);
                it.Status = "Отправлено: " + t.Artist + " — " + t.Title;
                it.Ok = true;
                if (it.St("queue") != null) await FlushScrobbles(it);
            }
            catch (Exception e) when (Temporary(e))
            {
                var list = Queue(it);
                list.Add(t);
                SaveQueue(it, list);
                it.Status = $"Нет связи — отправлю позже, в очереди: {list.Count}";
                it.Ok = false;
            }
            catch (Exception e) { it.Status = "Ошибка: " + Reason(e); it.Ok = false; }
        }

        // прослушивания без интернета не пропадают: лежат в очереди и уходят со своим временем
        internal static List<Track> Queue(Integration it)
        {
            try { return JsonSerializer.Deserialize<List<Track>>(it.St("queue") ?? "[]") ?? new(); }
            catch (JsonException) { return new(); }
        }

        internal static void SaveQueue(Integration it, List<Track> list)
        {
            list = list.Where(t => DateTime.UtcNow - t.StartedUtc < TimeSpan.FromDays(13)).TakeLast(200).ToList();   // Last.fm не берёт старше двух недель
            it.SetSt("queue", list.Count == 0 ? null : JsonSerializer.Serialize(list));
        }

        internal static async Task FlushScrobbles(Integration it)
        {
            if (!await it.Gate.WaitAsync(0)) return;
            try
            {
                int sent = 0;
                while (Queue(it) is { Count: > 0 } list)
                {
                    try { await it.Scrobble(list[0]); sent++; }
                    catch (Exception e) when (Temporary(e)) { return; }
                    catch (Exception e) { it.Status = "Ошибка: " + Reason(e); it.Ok = false; if (e is InvalidOperationException or HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden }) return; }   // вход устарел — очередь подождёт
                    var first = list[0];
                    list = Queue(it);
                    if (list.Count > 0 && list[0] == first) list.RemoveAt(0);
                    SaveQueue(it, list);
                }
                if (sent > 0) { it.Status = $"Отправлено из очереди: {sent}"; it.Ok = true; }
            }
            finally { it.Gate.Release(); }
        }

        // ------------------------------------------------------------------
        //  Помощники для сервисов
        // ------------------------------------------------------------------

        internal static async Task<JsonDocument> Json(HttpRequestMessage req)
        {
            using var resp = await Http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException(Snip(body), null, resp.StatusCode);
            return JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        }

        internal static Task<JsonDocument> GetJson(string url, Action<HttpRequestMessage> setup = null)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            setup?.Invoke(req);
            return Json(req);
        }

        internal static Task<JsonDocument> PostJson(string url, object body, Action<HttpRequestMessage> setup = null)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            setup?.Invoke(req);
            return Json(req);
        }

        internal static string Snip(string s)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim();
            return s.Length > 160 ? s[..160] + "…" : s;
        }

        internal static string S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? v.ToString() : "" : "";

        internal static string Md5(string s) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    }

    // =====================================================================
    //  Пересылка: Telegram, ntfy, Discord, вебхук
    // =====================================================================

    public class NtfyHub : Integration
    {
        public override string Key => "ntfy";
        public override string Name => "ntfy (пуши с телефона)";
        public override string Glyph => "";
        public override string Color => "#338574";
        public override string Desc => "Уведомления с телефона, скриптов и серверов приходят в остров; события острова уходят тебе на телефон. Без регистрации";
        public override string Help => "Поставь приложение ntfy на телефон и подпишись на ту же тему. Тему придумай длинную и случайную — её может прочитать любой, кто её знает";
        public override string HelpUrl => "https://ntfy.sh/";
        public override HubField[] Fields => new[]
        {
            new HubField("topic", "Тема", "например nisland-7f3k9q2x"),
            new HubField("server", "Сервер", "https://ntfy.sh", Required: false, Default: "https://ntfy.sh"),
            new HubField("token", "Токен доступа", "для закрытого сервера", "secret", Required: false),
        };
        public override string[] CanSend => Integrations.EventKinds.Select(e => e.Key).ToArray();
        public override int PollSeconds => 30;

        string Url => Integrations.BaseUrl(V("server"), "https://ntfy.sh") + "/" + Esc(V("topic").Trim('/'));
        void Auth(HttpRequestMessage r) { if (V("token") != "") r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", V("token")); }

        public override async Task<string> Test()
        {
            await Send(new HubEvent("test", "N-Island подключён ✓", "Проверка связи с островом"));
            await Poll();
            return "Работает ✓ Тестовое уведомление отправлено в тему «" + V("topic") + "»";
        }

        public override async Task Send(HubEvent e)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new StringContent(e.Text == "" ? e.Title : e.Text, Encoding.UTF8) };
            req.Headers.TryAddWithoutValidation("Title", Uri.EscapeDataString(e.Title).Length == e.Title.Length ? e.Title : "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(e.Title)) + "?=");
            req.Headers.TryAddWithoutValidation("Tags", e.Kind switch { "timer" => "alarm_clock", "call" => "telephone_receiver", "alert" => "warning", "vpn" => "lock", "track" => "musical_note", _ => "bell" });
            Auth(req);
            using var doc = await Integrations.Json(req);
            Remember("mine", new[] { Integrations.S(doc.RootElement, "id") }, 60);   // свои же сообщения при опросе не показываем
            Status = "Отправлено " + Clock;
        }

        public override async Task Poll()
        {
            var since = St("since") ?? "10m";
            var req = new HttpRequestMessage(HttpMethod.Get, Url + "/json?poll=1&since=" + Esc(since));
            Auth(req);
            using var resp = await Http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync();
            string last = since;
            var mine = Seen("mine");
            var rows = Rows.ToList();
            foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using var doc = JsonDocument.Parse(line);
                var m = doc.RootElement;
                if (Integrations.S(m, "event") != "message") continue;
                last = Integrations.S(m, "id");
                if (since == "10m" || mine.Contains(last)) continue;   // первый опрос — только запоминаем, старое не показываем
                string title = Integrations.S(m, "title"), msg = Integrations.S(m, "message"), click = Integrations.S(m, "click");
                if (click == "" && m.TryGetProperty("attachment", out var att)) click = Integrations.S(att, "url");
                var at = m.TryGetProperty("time", out var tm) && tm.TryGetInt64(out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : DateTime.Now;
                rows.Insert(0, new HubRow { Title = title != "" ? title : msg, Sub = (title != "" ? msg + " · " : "") + at.ToString("HH:mm"), Url = click != "" ? click : null });
                Notify(title != "" ? title : "ntfy", msg, click != "" ? click : null, Integrations.S(m, "priority") is "5" or "4");
            }
            Rows = rows.Take(12).ToList();
            if (last != since) SetSt("since", last);
            else if (since == "10m") SetSt("since", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
            if (!Status.StartsWith("Отправлено") && !Status.StartsWith("Не отправлено")) Status = "Слушаю тему · " + Clock;
        }
    }

    public class WebhookHub : Integration
    {
        public override string Key => "webhook";
        public override string Name => "Вебхук (IFTTT, Zapier, Make, n8n)";
        public override string Glyph => "";
        public override string Color => "#FF9F0A";
        public override string Desc => "POST-запрос с JSON {event, title, text, time} на любой адрес — для автоматизаций и умного дома";
        public override HubField[] Fields => new[]
        {
            new HubField("url", "Адрес", "https://…", "secret"),
            new HubField("header", "Заголовок авторизации", "Bearer …  (необязательно)", "secret", Required: false),
        };
        public override string[] CanSend => Integrations.EventKinds.Select(e => e.Key).ToArray();

        public override async Task<string> Test()
        {
            await Send(new HubEvent("test", "N-Island подключён", "Проверка вебхука"));
            return "Работает ✓ Сервер принял запрос";
        }

        public override async Task Send(HubEvent e)
        {
            if (V("header").Any(ch => ch > 126)) throw new InvalidOperationException("в заголовках можно только латинские буквы, цифры и знаки");
            using var req = new HttpRequestMessage(HttpMethod.Post, Integrations.FullUrl(V("url")))
            {
                Content = new StringContent(JsonSerializer.Serialize(new { @event = e.Kind, title = e.Title, text = e.Text, time = DateTimeOffset.Now.ToString("o"), app = "N-Island" }), Encoding.UTF8, "application/json"),
            };
            if (V("header") != "") req.Headers.TryAddWithoutValidation("Authorization", V("header"));
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException(Integrations.Snip(await resp.Content.ReadAsStringAsync()), null, resp.StatusCode);
            Status = "Отправлено " + DateTime.Now.ToString("HH:mm");
        }
    }

    // =====================================================================
    //  Данные в острове: Home Assistant, GitHub, Todoist, календарь, RSS
    // =====================================================================

    public class HomeAssistantHub : Integration
    {
        public override string Key => "ha";
        public override string Name => "Home Assistant";
        public override string Glyph => "";
        public override string Color => "#18BCF2";
        public override string Desc => "Умный дом в острове: состояние датчиков, свет, розетки и сцены — переключаются одним нажатием";
        public override string Help => "Профиль → Безопасность → Долгосрочные токены доступа → Создать. Сущности — через запятую: light.kitchen, switch.fan, sensor.temperature, scene.movie";
        public override HubField[] Fields => new[]
        {
            new HubField("url", "Адрес", "http://homeassistant.local:8123"),
            new HubField("token", "Токен", "долгосрочный токен", "secret"),
            new HubField("entities", "Сущности", "light.kitchen, switch.fan, sensor.temp", "multi"),
        };
        public override int PollSeconds => 30;

        string Base => Integrations.BaseUrl(V("url"));
        void Auth(HttpRequestMessage r) => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", V("token"));

        public override async Task<string> Test()
        {
            using var doc = await Integrations.GetJson(Base + "/api/", Auth);
            await Poll();
            return "Работает ✓ " + Integrations.S(doc.RootElement, "message") + $" · сущностей: {Rows.Count}";
        }

        public override async Task Poll()
        {
            var ids = Lines("entities").Distinct().Take(24).ToList();
            var rows = await Task.WhenAll(ids.Select(One));
            var bad = rows.Count(r => r.Error != null);
            if (ids.Count > 0 && bad == ids.Count) throw rows[0].Error;
            Rows = rows.Select(r => r.Row).ToList();
            Status = bad > 0 ? $"Не найдено сущностей: {bad} — проверь имена" : "Обновлено " + Clock;
        }

        /// <summary>Одна сущность: опечатка в её имени не должна прятать остальные.</summary>
        async Task<(HubRow Row, Exception Error)> One(string entity)
        {
            try
            {
                using var doc = await Integrations.GetJson(Base + "/api/states/" + Esc(entity), Auth);
                var r = doc.RootElement;
                var state = Integrations.S(r, "state");
                var attrs = r.TryGetProperty("attributes", out var a) ? a : default;
                var name = Integrations.S(attrs, "friendly_name") is { Length: > 0 } fn ? fn : entity;
                var unit = Integrations.S(attrs, "unit_of_measurement");
                string domain = entity.Split('.')[0], kind = Integrations.S(attrs, "device_class");
                var sub = State(domain, kind, state) + (unit != "" ? " " + unit : "");
                if (domain == "climate" && Integrations.S(attrs, "current_temperature") is { Length: > 0 } cur)
                    sub += $" · {cur}°" + (Integrations.S(attrs, "temperature") is { Length: > 0 } want ? $" → {want}°" : "");
                if (domain == "media_player" && Integrations.S(attrs, "media_title") is { Length: > 0 } song) sub += " · " + song;
                if (domain == "light" && attrs.TryGetProperty("brightness", out var br) && br.TryGetDouble(out var b)) sub += $" · {b / 2.55:0}%";
                var row = new HubRow { Title = name, Sub = sub };
                bool dead = state is "unavailable" or "unknown";
                if (domain is "light" or "switch" or "fan" or "input_boolean" or "automation" or "media_player" or "climate" or "cover" or "humidifier" or "siren" && !dead)
                {
                    row.On = domain is "cover" ? state is "open" or "opening" : domain is "climate" or "media_player" ? state is not ("off" or "standby") : state == "on";
                    row.Toggle = async on =>
                    {
                        if (domain == "cover") await Service("cover", on ? "open_cover" : "close_cover", entity);
                        else await Service("homeassistant", on ? "turn_on" : "turn_off", entity);
                        await Task.Delay(700);   // устройству нужно время, чтобы ответить новым состоянием
                        await Poll();
                        return null;
                    };
                }
                else if (domain is "scene" or "script" or "button" or "input_button")
                {
                    row.Sub = "";
                    row.ActionText = "Запустить";
                    row.Action = async () => { await Service(domain, domain is "button" or "input_button" ? "press" : "turn_on", entity); return "Запущено"; };
                }
                return (row, null);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException)
            {
                return (new HubRow { Title = entity, Sub = T(Integrations.Reason(e)) }, e);
            }
        }

        static string State(string domain, string kind, string s) => (domain, kind, s) switch
        {
            ("binary_sensor", "door" or "window" or "garage_door" or "opening", "on") => T("открыто"),
            ("binary_sensor", "door" or "window" or "garage_door" or "opening", "off") => T("закрыто"),
            ("binary_sensor", "motion" or "occupancy" or "presence", "on") => T("есть движение"),
            ("binary_sensor", "motion" or "occupancy" or "presence", "off") => T("тихо"),
            ("binary_sensor", "moisture", "on") => T("протечка!"),
            ("binary_sensor", "smoke" or "gas", "on") => T("тревога!"),
            (_, _, "on") => T("включено"), (_, _, "off") => T("выключено"), (_, _, "open") => T("открыто"), (_, _, "closed") => T("закрыто"),
            (_, _, "opening") => T("открывается"), (_, _, "closing") => T("закрывается"), (_, _, "locked") => T("заперто"), (_, _, "unlocked") => T("не заперто"),
            (_, _, "home") => T("дома"), (_, _, "not_home") => T("не дома"), (_, _, "playing") => T("играет"), (_, _, "paused") => T("пауза"), (_, _, "idle") => T("ожидает"),
            (_, _, "heat") => T("обогрев"), (_, _, "cool") => T("охлаждение"), (_, _, "unavailable") => T("недоступно"), (_, _, "unknown") => T("неизвестно"),
            _ => s,
        };

        async Task Service(string domain, string service, string entity)
        {
            using var _ = await Integrations.PostJson($"{Base}/api/services/{domain}/{service}", new { entity_id = entity }, Auth);
        }
    }

    public class GitHubHub : Integration
    {
        public override string Key => "github";
        public override string Name => "GitHub";
        public override string Glyph => "";
        public override string Color => "#8B949E";
        public override string Desc => "Непрочитанные уведомления GitHub: ревью, issues, упоминания — с всплывашкой о новых";
        public override string Help => "Settings → Developer settings → Personal access tokens → Tokens (classic), галочка «notifications»";
        public override string HelpUrl => "https://github.com/settings/tokens/new?scopes=notifications&description=N-Island";
        public override HubField[] Fields => new[] { new HubField("token", "Токен", "ghp_…", "secret") };
        public override int PollSeconds => 120;

        void Auth(HttpRequestMessage r) { r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", V("token")); r.Headers.Accept.ParseAdd("application/vnd.github+json"); }

        public override async Task<string> Test()
        {
            using var me = await Integrations.GetJson("https://api.github.com/user", Auth);
            await Poll();
            return $"Работает ✓ {Integrations.S(me.RootElement, "login")} · непрочитанных: {Rows.Count}";
        }

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://api.github.com/notifications?per_page=30", Auth);
            var rows = new List<HubRow>();
            bool first = St("seen2") == null;
            var seen = Seen("seen2");
            var fresh = new List<(string Repo, string Title, string Url)>();
            var ids = new List<string>();
            foreach (var n in doc.RootElement.EnumerateArray())
            {
                var id = Integrations.S(n, "id");
                var subj = n.GetProperty("subject");
                string repo = Integrations.S(n.GetProperty("repository"), "full_name"), title = Integrations.S(subj, "title");
                var url = Link(repo, Integrations.S(subj, "type"), Integrations.S(subj, "url"));
                rows.Add(new HubRow
                {
                    Title = title, Sub = repo + " · " + Reason(Integrations.S(n, "reason")), Url = url, ActionText = "Прочитано", Action = async () =>
                    {
                        using var _ = await Integrations.Json(WithAuth(new HttpRequestMessage(HttpMethod.Patch, "https://api.github.com/notifications/threads/" + id)));
                        await Poll();
                        return null;
                    },
                });
                // у обсуждения один id навсегда: новое — это id вместе с временем последнего изменения
                var sig = id + "@" + Integrations.S(n, "updated_at");
                ids.Add(sig);
                if (!first && !seen.Contains(sig)) fresh.Add((repo, title, url));
            }
            Rows = rows;
            Remember("seen2", ids, 200);
            SetSt("seen", null);
            foreach (var (repo, title, url) in fresh.Take(3)) Notify("GitHub · " + repo, title, url);
            if (fresh.Count > 3) Notify("GitHub", $"И ещё новых уведомлений: {fresh.Count - 3}", "https://github.com/notifications");
            Status = rows.Count == 0 ? "Всё прочитано ✓" : "Непрочитанных: " + rows.Count;
        }

        HttpRequestMessage WithAuth(HttpRequestMessage r) { Auth(r); return r; }

        /// <summary>Адрес API → страница на сайте. У обсуждений и проверок сборки адреса API нет, у релизов в нём внутренний номер.</summary>
        internal static string Link(string repo, string type, string api)
        {
            var site = "https://github.com/" + repo;
            var last = api.Split('/')[^1];
            return type switch
            {
                "PullRequest" when api != "" => site + "/pull/" + last,
                "Issue" when api != "" => site + "/issues/" + last,
                "Commit" when api != "" => site + "/commit/" + last,
                "Release" => site + "/releases",
                "Discussion" => site + "/discussions",
                "CheckSuite" => site + "/actions",
                _ => "https://github.com/notifications",
            };
        }

        static string Reason(string r) => T(r switch
        {
            "assign" => "назначено тебе", "author" => "ты автор", "comment" => "ты комментировал", "ci_activity" => "сборка", "mention" or "team_mention" => "упоминание",
            "review_requested" => "просят ревью", "security_alert" => "уязвимость", "state_change" => "изменён статус", "subscribed" => "подписка", "invitation" => "приглашение", _ => r,
        });
    }

    public class TodoistHub : Integration
    {
        public override string Key => "todoist";
        public override string Name => "Todoist";
        public override string Glyph => "";
        public override string Color => "#E44332";
        public override string Desc => "Задачи на сегодня и просроченные — отмечай выполненными прямо в острове";
        public override string Help => "Настройки Todoist → Интеграции → Для разработчиков → API-токен";
        public override string HelpUrl => "https://app.todoist.com/app/settings/integrations/developer";
        public override HubField[] Fields => new[] { new HubField("token", "API-токен", "", "secret") };
        public override int PollSeconds => 300;

        void Auth(HttpRequestMessage r) => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", V("token"));

        public override async Task Poll()
        {
            using var doc = await Integrations.GetJson("https://api.todoist.com/api/v1/tasks/filter?query=" + Esc("today | overdue") + "&limit=30", Auth);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement : doc.RootElement.GetProperty("results");
            var rows = new List<HubRow>();
            foreach (var t in arr.EnumerateArray())
            {
                var id = Integrations.S(t, "id");
                string due = "";
                if (t.TryGetProperty("due", out var d) && d.ValueKind == JsonValueKind.Object)
                {
                    due = Integrations.S(d, "string");
                    if (DateTime.TryParse(Integrations.S(d, "date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) && on.Date < DateTime.Today) due += " · " + T("просрочено");
                }
                rows.Add(new HubRow
                {
                    Title = Integrations.S(t, "content"), Sub = due, Url = "https://app.todoist.com/app/task/" + id,
                    ActionText = "Готово", Action = async () =>
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, "https://api.todoist.com/api/v1/tasks/" + id + "/close");
                        Auth(req);
                        using var resp = await Http.SendAsync(req);
                        resp.EnsureSuccessStatusCode();
                        await Poll();
                        return "Задача выполнена ✓";
                    },
                });
            }
            Rows = rows;
            Status = rows.Count == 0 ? "На сегодня всё ✓" : "Задач на сегодня: " + rows.Count;
        }

        /// <summary>Добавить задачу обычными словами: «купить хлеб завтра в 18:00» — дату поймёт сам Todoist.</summary>
        public async Task<string> Add(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "Напиши, что добавить";
            using var doc = await Integrations.PostJson("https://api.todoist.com/api/v1/tasks/quick", new { text = text.Trim() }, Auth);
            var due = doc.RootElement.TryGetProperty("due", out var d) && d.ValueKind == JsonValueKind.Object ? Integrations.S(d, "string") : "";
            NextPoll = DateTime.MinValue;
            return "Добавлено в Todoist ✓ " + Integrations.S(doc.RootElement, "content") + (due != "" ? " · " + due : "");
        }
    }

    public class CalendarHub : Integration
    {
        public override string Key => "ics";
        public override string Name => "Календарь (Google, Outlook, iCloud)";
        public override string Glyph => "";
        public override string Color => "#FF453A";
        public override string Desc => "События из твоего календаря по ссылке iCal: ближайшие встречи в острове и напоминание перед началом";
        public override string Help => "Google: Настройки календаря → «Секретный адрес в формате iCal». Outlook: Параметры → Общий доступ → опубликовать ICS. Можно несколько ссылок";
        public override HubField[] Fields => new[] { new HubField("urls", "Ссылки iCal (.ics)", "https://calendar.google.com/…/basic.ics", "secret") };
        public override int PollSeconds => 60;

        List<(DateTime Start, DateTime End, string Title, string Where, bool AllDay)> _events = new();
        DateTime _loadedAt;
        string _loadedFrom, _partial;
        readonly HashSet<string> _reminded = new();

        public override async Task<string> Test()
        {
            _loadedAt = DateTime.MinValue;
            await Poll();
            return $"Работает ✓ Событий на 2 недели: {_events.Count}";
        }

        public override async Task Poll()
        {
            // календарь скачиваем раз в 15 минут, а напоминания проверяем каждую минуту
            if ((DateTime.Now - _loadedAt).TotalMinutes >= 15 || _loadedFrom != V("urls"))
            {
                var urls = Lines("urls").Select(u => u.StartsWith("webcal", StringComparison.OrdinalIgnoreCase) ? "https" + u[u.IndexOf(':')..] : Integrations.BaseUrl(u)).Distinct().ToList();
                var got = await Task.WhenAll(urls.Select(async u =>
                {
                    try
                    {
                        var text = await Http.GetStringAsync(u);
                        if (!text.Contains("BEGIN:VCALENDAR")) throw new InvalidOperationException("по ссылке не календарь — нужен адрес, который заканчивается на .ics");
                        return (Events: Ics.Parse(text, DateTime.Now.AddDays(-1), DateTime.Now.AddDays(14)), Error: (Exception)null);
                    }
                    catch (Exception e) { return (Events: null, Error: e); }
                }));
                var bad = got.Where(g => g.Error != null).ToList();
                if (urls.Count > 0 && bad.Count == urls.Count) throw bad[0].Error;
                _partial = bad.Count > 0 ? $"Открылось календарей: {urls.Count - bad.Count} из {urls.Count} · " + Integrations.Reason(bad[0].Error) : null;
                _events = got.Where(g => g.Events != null).SelectMany(g => g.Events).Distinct().OrderBy(e => e.Start).ToList();
                _loadedAt = DateTime.Now;
                _loadedFrom = V("urls");
            }
            var now = DateTime.Now;
            int before = Math.Clamp(Store.Settings.CalRemindBefore, 0, 120);
            // опрос раз в минуту: берём и то, что началось только что, — иначе встреча между двумя опросами осталась бы без напоминания
            foreach (var e in _events.Where(e => !e.AllDay && e.Start > now.AddSeconds(-75) && e.Start <= now.AddMinutes(before + 0.5)))
            {
                var sig = e.Start.ToString("o") + e.Title;
                if (!_reminded.Add(sig)) continue;
                double left = (e.Start - now).TotalMinutes;
                Notify(e.Title, (left < 0.6 ? "Сейчас" : $"Через {Math.Max(1, (int)Math.Round(left))} мин") + (e.Where != "" ? " · " + e.Where : ""), Meet(e.Where), true);
            }
            Rows = _events.Where(e => e.End > now).Take(8).Select(e => new HubRow
            {
                Title = e.Title, Url = Meet(e.Where),
                Sub = (e.AllDay ? Day(e.Start, now) + " · " + T("весь день") : e.Start <= now ? T("идёт до") + " " + e.End.ToString("HH:mm") : Day(e.Start, now) + " " + e.Start.ToString("HH:mm") + "–" + e.End.ToString("HH:mm"))
                      + (e.Where != "" ? " · " + e.Where : ""),
            }).ToList();
            Status = _partial ?? (Rows.Count == 0 ? "Ближайших событий нет" : "Ближайшее: " + Rows[0].Sub);
        }

        static string Day(DateTime d, DateTime now) => d.Date == now.Date ? T("сегодня") : d.Date == now.Date.AddDays(1) ? T("завтра") : Fmt.Date(d);

        /// <summary>Ссылка на созвон в месте встречи (Meet, Zoom, Teams…) — открывается нажатием.</summary>
        static string Meet(string where) => System.Text.RegularExpressions.Regex.Match(where ?? "", @"https://[^\s,;<>""]+") is { Success: true } m ? m.Value : null;
    }

    public class RssHub : Integration
    {
        public override string Key => "rss";
        public override string Name => "Новости (RSS)";
        public override string Glyph => "";
        public override string Color => "#FF9500";
        public override string Desc => "Свежие заголовки из любых сайтов и каналов с RSS или Atom — в острове, о новых сообщает всплывашка";
        public override string Help => "Адреса лент по одному в строке. YouTube-канал: https://www.youtube.com/feeds/videos.xml?channel_id=…";
        public override HubField[] Fields => new[]
        {
            new HubField("feeds", "Ленты", "https://www.pravda.com.ua/rss/", "multi"),
            new HubField("notify", "Сообщать о новых", "", "bool", Required: false, Default: "1"),
        };
        public override int PollSeconds => 900;

        public override async Task Poll()
        {
            var urls = Lines("feeds").Select(u => Integrations.BaseUrl(u)).Distinct().Take(20).ToList();
            var got = await Task.WhenAll(urls.Select(async u =>
            {
                try { return (Url: u, Items: Rss.Parse(await Http.GetByteArrayAsync(u), u), Error: (Exception)null); }
                catch (Exception e) { return (Url: u, Items: null, Error: e); }
            }));
            var bad = got.Where(g => g.Error != null).ToList();
            if (urls.Count > 0 && bad.Count == urls.Count) throw bad[0].Error;
            // записи помним коротким отпечатком; у только что добавленной ленты всё «новое» — о ней молчим
            static string Id(RssItem i) => Integrations.Md5(i.Id)[..10];
            var seen = Seen("seen2", ' ');
            var known = Seen("known", ' ');
            var ok = got.Where(g => g.Items != null).ToList();
            var fresh = ok.Where(g => known.Contains(Integrations.Md5(g.Url)[..10])).SelectMany(g => g.Items)
                .Where(i => !seen.Contains(Id(i)) && (!i.Dated || DateTime.Now - i.At < TimeSpan.FromDays(3))).OrderByDescending(i => i.At).DistinctBy(Id).ToList();
            var items = ok.SelectMany(g => g.Items).OrderByDescending(i => i.At).DistinctBy(Id).ToList();
            Remember("seen2", items.Select(Id), 2000, ' ');
            Remember("known", ok.Select(g => Integrations.Md5(g.Url)[..10]), 60, ' ');
            SetSt("seen", null);
            if (fresh.Count > 0 && Flag("notify"))
                Notify(fresh.Count == 1 ? fresh[0].Feed : $"Новых записей: {fresh.Count}", fresh[0].Title, fresh[0].Link == "" ? null : fresh[0].Link);
            Rows = items.Take(15).Select(i => new HubRow { Title = i.Title, Sub = i.Feed + (i.Dated ? " · " + Ago(i.At) : ""), Url = i.Link == "" ? null : i.Link }).ToList();
            Status = bad.Count > 0 ? $"Открылось лент: {urls.Count - bad.Count} из {urls.Count} · {new Uri(bad[0].Url).Host}: {Integrations.Reason(bad[0].Error)}" : "Обновлено " + Clock;
        }

        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalMinutes < 60 ? T($"{Math.Max(1, (int)d.TotalMinutes)} мин назад") : d.TotalHours < 24 ? T($"{(int)d.TotalHours} ч назад") : t.ToString("d MMM", Fmt.Ru);
        }
    }

    // =====================================================================
    //  Музыка: ListenBrainz и Last.fm
    // =====================================================================

    public class ListenBrainzHub : Integration
    {
        public override string Key => "listenbrainz";
        public override string Name => "ListenBrainz";
        public override string Glyph => "";
        public override string Color => "#EB743B";
        public override string Desc => "Скробблинг: всё, что ты слушаешь в любом приложении, сохраняется в твою историю ListenBrainz";
        public override string HelpUrl => "https://listenbrainz.org/settings/";
        public override string Help => "listenbrainz.org → Settings → User token";
        public override HubField[] Fields => new[]
        {
            new HubField("token", "Токен", "", "secret"),
            new HubField("browsers", "Музыка из браузера", "YouTube, VK, Яндекс в браузере", "bool", Required: false, Default: "1"),
        };
        public override bool Scrobbler => true;

        void Auth(HttpRequestMessage r) => r.Headers.Authorization = new AuthenticationHeaderValue("Token", V("token"));

        public override async Task<string> Test()
        {
            using var doc = await Integrations.GetJson("https://api.listenbrainz.org/1/validate-token", Auth);
            if (doc.RootElement.TryGetProperty("valid", out var v) && v.ValueKind == JsonValueKind.False) throw new InvalidOperationException("токен неверный");
            return "Работает ✓ Пользователь " + Integrations.S(doc.RootElement, "user_name");
        }

        // пустых полей быть не должно: на release_name = null сервер отвечает ошибкой 400
        static object Meta(Track t)
        {
            var info = new Dictionary<string, object> { ["media_player"] = "N-Island" };
            if (t.Duration > 0) info["duration_ms"] = (int)(t.Duration * 1000);
            var meta = new Dictionary<string, object> { ["artist_name"] = t.Artist, ["track_name"] = t.Title, ["additional_info"] = info };
            if (!string.IsNullOrEmpty(t.Album)) meta["release_name"] = t.Album;
            return meta;
        }

        public override async Task NowPlaying(Track t)
        {
            using var _ = await Integrations.PostJson("https://api.listenbrainz.org/1/submit-listens", new { listen_type = "playing_now", payload = new[] { new { track_metadata = Meta(t) } } }, Auth);
            Status = "Сейчас играет: " + t.Artist + " — " + t.Title;
        }

        public override async Task Scrobble(Track t)
        {
            using var _ = await Integrations.PostJson("https://api.listenbrainz.org/1/submit-listens",
                new { listen_type = "single", payload = new[] { new { listened_at = new DateTimeOffset(t.StartedUtc).ToUnixTimeSeconds(), track_metadata = Meta(t) } } }, Auth);
        }
    }

    public class LastFmHub : Integration
    {
        public override string Key => "lastfm";
        public override string Name => "Last.fm";
        public override string Glyph => "";
        public override string Color => "#D51007";
        public override string Desc => "Скробблинг в Last.fm из любого плеера и сайта: «Сейчас играет» и история прослушиваний";
        public override string Help => "Создай API-аккаунт на last.fm/api/account/create (бесплатно), вставь API key и Shared secret, логин и пароль. Пароль нужен один раз — хранится только ключ сессии";
        public override string HelpUrl => "https://www.last.fm/api/account/create";
        public override HubField[] Fields => new[]
        {
            new HubField("key", "API key"),
            new HubField("secret", "Shared secret", "", "secret"),
            new HubField("user", "Логин Last.fm"),
            new HubField("password", "Пароль", "нужен только для входа", "secret", Required: false),
            new HubField("browsers", "Музыка из браузера", "YouTube, VK, Яндекс в браузере", "bool", Required: false, Default: "1"),
        };
        public override bool Scrobbler => true;

        async Task<JsonDocument> Call(Dictionary<string, string> p)
        {
            p["api_key"] = V("key");
            var sig = Integrations.Md5(string.Concat(p.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + x.Value)) + V("secret"));
            p["api_sig"] = sig;
            p["format"] = "json";
            var req = new HttpRequestMessage(HttpMethod.Post, "https://ws.audioscrobbler.com/2.0/") { Content = new FormUrlEncodedContent(p) };
            using var resp = await Http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            JsonDocument doc;
            try { doc = JsonDocument.Parse(body); }
            catch (JsonException) { throw new HttpRequestException(Integrations.Snip(body), null, resp.StatusCode); }
            if (!doc.RootElement.TryGetProperty("error", out var err)) return doc;
            using (doc)
            {
                int code = err.TryGetInt32(out var c) ? c : 0;
                // причина приходит внутри ответа 403: ключ сессии отозван, сервер занят, слишком часто…
                if (code is 9 or 4 && p.ContainsKey("sk")) { SetSt("sk", null); throw new InvalidOperationException("вход в Last.fm устарел — введи пароль ещё раз и нажми «Проверить»"); }
                if (code is 8 or 11 or 16) throw new HttpRequestException("Last.fm", null, System.Net.HttpStatusCode.ServiceUnavailable);
                if (code == 29) throw new HttpRequestException("Last.fm", null, System.Net.HttpStatusCode.TooManyRequests);
                throw new InvalidOperationException(code switch { 4 => "неверный логин или пароль", 10 => "неверный API key", 13 => "неверный Shared secret", _ => Integrations.S(doc.RootElement, "message") + " (" + code + ")" });
            }
        }

        async Task<string> Session()
        {
            if (St("sk") is { Length: > 0 } sk && St("skuser") == V("user")) return sk;
            if (V("password") == "") throw new InvalidOperationException("введи пароль Last.fm один раз и нажми «Проверить»");
            using var doc = await Call(new() { ["method"] = "auth.getMobileSession", ["username"] = V("user"), ["password"] = V("password") });
            var key = Integrations.S(doc.RootElement.GetProperty("session"), "key");
            SetSt("sk", key);
            SetSt("skuser", V("user"));
            Integrations.SetValue(this, "password", "");   // пароль больше не нужен — не храним
            return key;
        }

        public override async Task<string> Test()
        {
            await Session();
            return "Работает ✓ Вход выполнен, пароль удалён — хранится только ключ сессии";
        }

        public override async Task NowPlaying(Track t)
        {
            var p = new Dictionary<string, string> { ["method"] = "track.updateNowPlaying", ["artist"] = t.Artist, ["track"] = t.Title, ["sk"] = await Session() };
            if (!string.IsNullOrEmpty(t.Album)) p["album"] = t.Album;
            if (t.Duration > 0) p["duration"] = ((int)t.Duration).ToString(CultureInfo.InvariantCulture);
            using var _ = await Call(p);
            Status = "Сейчас играет: " + t.Artist + " — " + t.Title;
        }

        public override async Task Scrobble(Track t)
        {
            var p = new Dictionary<string, string>
            {
                ["method"] = "track.scrobble", ["artist"] = t.Artist, ["track"] = t.Title, ["sk"] = await Session(),
                ["timestamp"] = new DateTimeOffset(t.StartedUtc).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            };
            if (!string.IsNullOrEmpty(t.Album)) p["album"] = t.Album;
            using var _ = await Call(p);
        }
    }

    // =====================================================================
    //  Полезное: курсы, воздушная тревога, Нова пошта, мониторинг сайтов
    // =====================================================================

    public class RatesHub : Integration
    {
        public override string Key => "rates";
        public override string Name => "Курсы валют и крипта";
        public override string Glyph => "";
        public override string Color => "#30D158";
        public override string Desc => "Курсы НБУ (для гривны) или open.er-api и цены CoinGecko в острове; всплывашка при резком движении крипты";
        public override HubField[] Fields => new[]
        {
            new HubField("base", "Валюта, в которой считать", "UAH", Required: false, Default: Currency.LocalCode),
            new HubField("cur", "Валюты", "USD, EUR, PLN", Required: false, Default: "USD, EUR"),
            new HubField("crypto", "Криптовалюты (id CoinGecko)", "bitcoin, ethereum", Required: false, Default: "bitcoin, ethereum"),
            new HubField("move", "Сообщать при изменении крипты за сутки, %", "0 — не сообщать", Required: false, Default: "7"),
        };
        public override int PollSeconds => 1800;

        public override async Task Poll()
        {
            var bas = (V("base") == "" ? Currency.LocalCode : V("base")).Trim().ToUpperInvariant();
            var curs = Lines("cur").Select(c => c.ToUpperInvariant()).Where(c => c.Length == 3 && c != bas).Distinct().ToList();
            var coins = Lines("crypto").Select(c => c.ToLowerInvariant()).Distinct().ToList();
            // валюты и монеты приходят из разных мест: одно не ответило — второе всё равно показываем, а старые цифры оставляем
            Exception curErr = null, coinErr = null;
            if (curs.Count == 0) _money = new();
            else try { _money = await Money(bas, curs); } catch (Exception e) when (e is not OutOfMemoryException) { curErr = e; }
            if (coins.Count == 0) _coins = new();
            else try { _coins = await Coins(coins); } catch (Exception e) when (e is not OutOfMemoryException) { coinErr = e; }
            Rows = _money.Concat(_coins).ToList();
            if (curErr != null && (coinErr != null || coins.Count == 0)) throw curErr;
            if (coinErr != null && curs.Count == 0) throw coinErr;
            Status = curErr != null ? "Курсы валют: " + Integrations.Reason(curErr) : coinErr != null ? "Криптовалюты: " + Integrations.Reason(coinErr) : "Обновлено " + Clock;
        }

        List<HubRow> _money = new(), _coins = new();

        async Task<List<HubRow>> Money(string bas, List<string> curs)
        {
            var rows = new List<HubRow>();
            if (bas == "UAH")
            {
                try
                {
                    using var nbu = await Integrations.GetJson("https://bank.gov.ua/NBUStatService/v1/statdirectory/exchange?json");
                    var all = nbu.RootElement.EnumerateArray().ToDictionary(r => Integrations.S(r, "cc"), r => r);
                    foreach (var c in curs)
                        if (all.TryGetValue(c, out var r)) rows.Add(new HubRow { Title = $"{c} · {r.GetProperty("rate").GetDouble():0.00##} ₴", Sub = T("НБУ на") + " " + Integrations.S(r, "exchangedate") });
                    if (rows.Count > 0) return rows;
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { }   // НБУ не отвечает — берём запасной источник
            }
            using var doc = await Integrations.GetJson("https://open.er-api.com/v6/latest/" + Esc(bas));
            if (!doc.RootElement.TryGetProperty("rates", out var rates)) throw new InvalidOperationException($"нет такой валюты: {bas}");
            foreach (var c in curs)
                if (rates.TryGetProperty(c, out var v) && v.GetDouble() > 0) rows.Add(new HubRow { Title = $"{c} · {1 / v.GetDouble():0.00##} {bas}", Sub = "open.er-api.com" });
            return rows;
        }

        async Task<List<HubRow>> Coins(List<string> coins)
        {
            var rows = new List<HubRow>();
            using var doc = await Integrations.GetJson("https://api.coingecko.com/api/v3/simple/price?vs_currencies=usd&include_24hr_change=true&ids=" + Esc(string.Join(",", coins)));
            double move = Integrations.Num(V("move"), 7);
            var today = DateTime.Today.ToString("yyyyMMdd");
            foreach (var c in coins)
            {
                if (!doc.RootElement.TryGetProperty(c, out var p) || !p.TryGetProperty("usd", out var u) || u.ValueKind != JsonValueKind.Number) continue;
                double usd = u.GetDouble();
                double ch = p.TryGetProperty("usd_24h_change", out var chv) && chv.ValueKind == JsonValueKind.Number ? chv.GetDouble() : 0;
                var url = "https://www.coingecko.com/en/coins/" + Esc(c);
                rows.Add(new HubRow { Title = $"{Fmt.Cap(c)} · {Integrations.Usd(usd)}", Sub = $"{(ch >= 0 ? "▲" : "▼")} {Math.Abs(ch):0.0}% " + T("за сутки"), Url = url });
                if (move <= 0 || Math.Abs(ch) < move || St("moved:" + c) == today) continue;
                SetSt("moved:" + c, today);
                Notify($"{Fmt.Cap(c)} {(ch >= 0 ? "вырос" : "упал")} на {Math.Abs(ch):0.0}%", $"{Integrations.Usd(usd)} · за сутки", url);
            }
            return rows;
        }
    }

    public class UptimeHub : Integration
    {
        public override string Key => "uptime";
        public override string Name => "Мониторинг сайтов";
        public override string Glyph => "";
        public override string Color => "#64D2FF";
        public override string Desc => "Проверяет твои сайты и серверы каждые 5 минут: сообщает, если сайт упал или поднялся, и напоминает, когда заканчивается его сертификат";
        public override HubField[] Fields => new[]
        {
            new HubField("urls", "Адреса", "https://example.com", "multi"),
            new HubField("certdays", "Предупредить о сертификате за, дней", "0 — не предупреждать", Required: false, Default: "14"),
        };
        public override int PollSeconds => 300;

        // свой клиент: заодно узнаём срок сертификата; сама проверка сертификата обычная — недействительный остаётся ошибкой
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> CertEnds = new(StringComparer.OrdinalIgnoreCase);
        static readonly HttpClient Probe = new(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(4), ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (s, cert, _, err) =>
                {
                    if (cert is System.Security.Cryptography.X509Certificates.X509Certificate2 c && s is System.Net.Security.SslStream ssl) CertEnds[ssl.TargetHostName] = c.NotAfter;
                    return err == System.Net.Security.SslPolicyErrors.None;
                },
            },
        }) { Timeout = TimeSpan.FromSeconds(12) };

        static async Task<(bool Up, string State)> Check(string url)
        {
            for (int attempt = 0; ; attempt++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string why;
                try
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd($"NIsland/{AppInfo.Version}");
                    using var resp = await Probe.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                    if ((int)resp.StatusCode < 500) return (true, $"{(int)resp.StatusCode} · {sw.ElapsedMilliseconds} {T("мс")}");
                    why = T("ответ") + " " + (int)resp.StatusCode;
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or UriFormatException or InvalidOperationException or NotSupportedException) { why = T(Integrations.Reason(e)); }
                if (attempt == 1) return (false, why);
                await Task.Delay(4000);   // одиночный сбой — ещё не «сайт упал»
            }
        }

        internal static async Task<bool> Online()
        {
            foreach (var u in new[] { "https://www.gstatic.com/generate_204", "https://cloudflare.com/cdn-cgi/trace" })
                try { using var r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead); if (r.IsSuccessStatusCode) return true; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            return false;
        }

        public override async Task Poll()
        {
            var urls = Lines("urls").Select(u => u.Contains("://") ? u : Integrations.BaseUrl(u)).Distinct().Take(25).ToList();
            var got = await Task.WhenAll(urls.Select(async u => (Url: u, Res: await Check(u))));
            // не отвечает ничего — скорее всего, интернета нет у самого ПК: о «падении» сайтов не сообщаем
            if (got.Length > 0 && got.All(g => !g.Res.Up) && !await Online()) throw new HttpRequestException("нет интернета");
            var rows = new List<HubRow>();
            int warn = (int)Integrations.Num(V("certdays"), 14), soon = 0;
            foreach (var (u, (up, state)) in got)
            {
                var name = u.Replace("https://", "").Replace("http://", "").TrimEnd('/');
                var note = "";
                if (u.StartsWith("https://") && Uri.TryCreate(u, UriKind.Absolute, out var uri) && CertEnds.TryGetValue(uri.Host, out var end))
                {
                    int left = (int)(end - DateTime.Now).TotalDays;
                    if (left <= Math.Max(30, warn)) note = " · " + (left < 0 ? T("сертификат истёк") : T("сертификат ещё") + $" {left} " + T("дн."));
                    if (warn > 0 && left <= warn)
                    {
                        soon++;
                        var mark = end.ToString("yyyyMMdd");
                        if (St("ssl:" + uri.Host) != mark) { SetSt("ssl:" + uri.Host, mark); Notify("Скоро закончится сертификат сайта", $"{uri.Host} · {(left < 0 ? "уже истёк" : $"осталось {left} дн.")}", u, true); }
                    }
                }
                rows.Add(new HubRow { Title = (up ? "● " : "○ ") + name, Sub = state + note, Url = u });
                string key = "up:" + u, prev = St(key), now = up ? "1" : "0";
                if (prev == now) continue;
                SetSt(key, now);
                var since = DateTime.TryParse(St("down:" + u), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? DateTime.UtcNow - d.ToUniversalTime() : TimeSpan.Zero;
                SetSt("down:" + u, up ? null : DateTime.UtcNow.ToString("o"));
                if (prev != null || !up) Notify(up ? "Сайт снова работает" : "Сайт недоступен", name + " · " + state + (up && since.TotalMinutes >= 1 ? $" · не работал {(since.TotalHours >= 1 ? $"{(int)since.TotalHours} ч {since.Minutes} мин" : $"{(int)since.TotalMinutes} мин")}" : ""), u, !up);
            }
            // убранные из списка адреса забываем
            foreach (var k in Cfg.State.Keys.Where(k => (k.StartsWith("up:") || k.StartsWith("down:")) && !urls.Contains(k[(k.IndexOf(':') + 1)..])).ToList()) SetSt(k, null);
            Rows = rows;
            int down = got.Count(g => !g.Res.Up);
            Status = down > 0 ? $"Не отвечает: {down} из {got.Length}" : soon > 0 ? $"Все сайты работают · скоро истекает сертификатов: {soon}" : "Все сайты работают ✓";
        }
    }
}
