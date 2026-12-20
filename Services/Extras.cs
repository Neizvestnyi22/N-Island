using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    // =====================================================================
    //  История буфера обмена (только текст; на диск — только если разрешено)
    // =====================================================================
    public sealed class ClipboardService
    {
        public static ClipboardService I { get; } = new();

        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
        public const int WM_CLIPBOARDUPDATE = 0x031D;

        public ObservableCollection<ClipItem> Items { get; private set; } = new();
        public event Action<ClipItem> Copied;
        IntPtr _hwnd;
        string _selfText;

        public void Start(IntPtr hwnd)
        {
            _hwnd = hwnd;
            if (Store.Settings.ClipSave) Items = Store.Data.Clips;
            Apply();
        }

        public void Apply()
        {
            if (_hwnd == IntPtr.Zero) return;
            RemoveClipboardFormatListener(_hwnd);
            if (Store.Settings.ClipWatch) AddClipboardFormatListener(_hwnd);
            // сохранять на диск только с разрешения
            if (Store.Settings.ClipSave) { Store.Data.Clips = Items; Store.SaveData(); }
            else if (Store.Data.Clips != Items || Store.Data.Clips.Count > 0)
            {
                Store.Data.Clips = new ObservableCollection<ClipItem>();
                Store.SaveData();
            }
        }

        public void OnUpdate()
        {
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Read));
        }

        /// <summary>
        /// Менеджеры паролей (KeePass, Bitwarden, 1Password, браузеры) помечают скопированный пароль этими форматами —
        /// такое не попадает ни в историю буфера Windows, ни в нашу (иначе пароль оказался бы в истории, на диске и в Telegram /cliphist).
        /// </summary>
        public static bool IsSensitive()
        {
            try
            {
                var d = Clipboard.GetDataObject();
                if (d == null) return false;
                if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")) return true;
                foreach (var f in new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                    if (d.GetDataPresent(f) && d.GetData(f) is System.IO.MemoryStream ms && ms.Length >= 4)
                    {
                        var b = ms.ToArray();
                        if (BitConverter.ToInt32(b, 0) == 0) return true;
                    }
            }
            catch { }
            return false;
        }

        void Read()
        {
            string text = null;
            for (int i = 0; i < 3 && text == null; i++)
            {
                try { if (Clipboard.ContainsText()) { if (IsSensitive()) return; text = Clipboard.GetText(); } else return; }
                catch { System.Threading.Thread.Sleep(30); }
            }
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20000) return;
            if (text == _selfText) { _selfText = null; return; }
            var existing = Items.FirstOrDefault(x => x.Text == text);
            if (existing != null) Items.Remove(existing);
            var item = new ClipItem { Text = text, Pinned = existing?.Pinned ?? false };
            Items.Insert(0, item);
            while (Items.Count > 40)
            {
                var old = Items.LastOrDefault(x => !x.Pinned);
                if (old == null) break;
                Items.Remove(old);
            }
            if (Store.Settings.ClipSave) Store.SaveData();
            Copied?.Invoke(item);
        }

        public void CopyBack(string text)
        {
            _selfText = text;
            try { Clipboard.SetText(text); } catch { }
        }

        public void Clear()
        {
            foreach (var x in Items.Where(x => !x.Pinned).ToList()) Items.Remove(x);
            if (Store.Settings.ClipSave) Store.SaveData();
        }
    }

    // =====================================================================
    //  Таймер, секундомер и «сон» для музыки
    // =====================================================================
    public sealed class TimerService
    {
        public static TimerService I { get; } = new();
        readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(250) };

        // таймер
        public TimeSpan Set { get; set; } = TimeSpan.FromMinutes(5);
        public bool Running { get; private set; }
        public bool Paused => !Running && _left > TimeSpan.Zero && _left < Set;
        DateTime _endsAt;
        TimeSpan _left;
        public TimeSpan Left => Running ? Max0(_endsAt - DateTime.Now) : (_left > TimeSpan.Zero ? _left : Set);
        public double Progress => Set.TotalSeconds <= 0 ? 0 : Math.Clamp(1 - Left.TotalSeconds / Set.TotalSeconds, 0, 1);
        public bool Active => Running || Paused;

        // секундомер
        public bool SwRunning { get; private set; }
        DateTime _swStart;
        TimeSpan _swAcc;
        public TimeSpan SwElapsed => _swAcc + (SwRunning ? DateTime.Now - _swStart : TimeSpan.Zero);
        public List<TimeSpan> Laps { get; } = new();

        // сон музыки
        public DateTime? SleepAt { get; private set; }

        public event Action Changed;
        public event Action Finished;
        public event Action SleepFired;

        TimerService() { _t.Tick += (_, __) => Tick(); }

        static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

        void Kick()
        {
            if (Running || SwRunning || SleepAt != null) _t.Start(); else _t.Stop();
            Changed?.Invoke();
        }

        public void SetMinutes(double m) { if (!Running) { Set = TimeSpan.FromMinutes(Math.Clamp(m, 0.5, 600)); _left = TimeSpan.Zero; Changed?.Invoke(); } }
        public void Add(int minutes)
        {
            if (Running)
            {
                _endsAt = _endsAt.AddMinutes(minutes);
                if (_endsAt < DateTime.Now.AddSeconds(5)) _endsAt = DateTime.Now.AddSeconds(5);
                var total = Set + TimeSpan.FromMinutes(minutes);
                Set = total < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : total;
                if (Left > Set) Set = Left;
            }
            else SetMinutes(Math.Max(1, Set.TotalMinutes + minutes));
            Changed?.Invoke();
        }

        public void Start()
        {
            var left = _left > TimeSpan.Zero ? _left : Set;
            _endsAt = DateTime.Now + left;
            Running = true;
            Kick();
        }

        public void Pause()
        {
            if (!Running) return;
            _left = Max0(_endsAt - DateTime.Now);
            Running = false;
            Kick();
        }

        public void Toggle() { if (Running) Pause(); else Start(); }
        public void Reset() { Running = false; _left = TimeSpan.Zero; Kick(); }

        public void SwToggle()
        {
            if (SwRunning) { _swAcc += DateTime.Now - _swStart; SwRunning = false; }
            else { _swStart = DateTime.Now; SwRunning = true; }
            Kick();
        }

        public void SwLap() { if (SwRunning) { Laps.Insert(0, SwElapsed); if (Laps.Count > 20) Laps.RemoveAt(20); Changed?.Invoke(); } }
        public void SwReset() { SwRunning = false; _swAcc = TimeSpan.Zero; Laps.Clear(); Kick(); }

        public void SetSleep(int minutes)
        {
            SleepAt = minutes <= 0 ? null : DateTime.Now.AddMinutes(minutes);
            SleepAfterTrack = false;
            Kick();
        }

        /// <summary>Пауза, когда закончится текущий трек (MediaService ставит паузу при смене трека).</summary>
        public bool SleepAfterTrack { get; private set; }

        public void SetSleepAfterTrack(bool on)
        {
            SleepAfterTrack = on;
            if (on) SleepAt = null;
            Kick();
        }

        void Tick()
        {
            if (Running && DateTime.Now >= _endsAt)
            {
                Running = false;
                _left = TimeSpan.Zero;
                Finished?.Invoke();
            }
            if (SleepAt is DateTime s && DateTime.Now >= s)
            {
                SleepAt = null;
                SleepFired?.Invoke();
            }
            Kick();
        }
    }

    // =====================================================================
    //  Погода (open-meteo.com, без ключей) и мировые часы
    // =====================================================================
    public class WeatherNow
    {
        public string City;
        public double Lat, Lon;
        public double Temp, Feels, Wind, Humidity;
        public int Code;
        public List<(DateTime Day, double Max, double Min, int Code)> Days = new();
        public DateTime At;
        /// <summary>На сколько часы города отличаются от часов ПК: прогноз приходит в местном времени города.</summary>
        public TimeSpan Shift;
        public DateTime Now => DateTime.Now + Shift;
        // 1.7: подробности
        public double Gusts, Pressure, Precip;
        public bool IsDay = true;
        public List<int> DayRain = new();                 // вероятность осадков по дням, %
        public List<double> DayUv = new();
        public DateTime? Sunrise, Sunset;
        public List<(DateTime T, double Temp, int Rain, int Code)> Hours = new();
        public List<(DateTime T, double Mm)> Minutes = new();   // осадки по 15 минут на 2 часа вперёд
        public int? Aqi;
        public double? Pm25;
        // 1.8: ещё подробности
        public double DewPoint, Visibility = -1, Cloud, WindDir;
        public double? YesterdayMax;
        public List<double> DayGust = new(), DayPrecip = new();
        /// <summary>Пыльца, зёрен/м³ (только Европа): берёза, злаки, амброзия, ольха, полынь.</summary>
        public Dictionary<string, double> Pollen = new();
    }

    public static class WeatherService
    {
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
        static WeatherNow _cache;
        static string _cacheKey;

        public static WeatherNow Cached => _cache;
        public static event Action Updated;

        /// <summary>Город по умолчанию — из часового пояса Windows (без определения по IP).</summary>
        public static string DefaultCity()
        {
            try
            {
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) && iana.Contains('/'))
                    return iana.Split('/').Last().Replace('_', ' ') switch { "Kiev" => "Kyiv", var c => c };
            }
            catch { }
            return "Kyiv";
        }

        public static string City => string.IsNullOrWhiteSpace(Store.Settings.WeatherCity) ? DefaultCity() : Store.Settings.WeatherCity.Trim();

        /// <summary>Почему погоды нет: город не найден или нет связи (для страницы погоды).</summary>
        public static string LastError { get; private set; }

        static readonly Dictionary<string, (double Lat, double Lon, string Name)> GeoCache = new(StringComparer.OrdinalIgnoreCase);
        static Task<WeatherNow> _inflight;

        /// <summary>
        /// Координаты города. Ищем на нескольких языках (украинское «Миколаїв» на русском поиске не находится),
        /// из найденного берём самый крупный город — в первую очередь в стране из настроек Windows
        /// (иначе на «Mykolaiv» первым приходит село во Львовской области).
        /// </summary>
        static async Task<(double Lat, double Lon, string Name)?> Geocode(string city)
        {
            if (GeoCache.TryGetValue(city, out var hit)) return hit;
            var langs = new List<string>();
            if (city.IndexOfAny("їЇєЄіІґҐ".ToCharArray()) >= 0) langs.Add("uk");
            langs.AddRange(new[] { I18n.Current, "ru", "uk", "en" });
            string region = "";
            try { region = new RegionInfo(CultureInfo.CurrentCulture.Name).TwoLetterISORegionName; } catch { }
            // результаты со всех языков вместе: на одном языке «Mykolaiv» находит только сёла «Николаевка», на другом — сам город
            var all = new List<(double Lat, double Lon, string Name, long Pop, bool Home, int Lang)>();
            int li = 0;
            foreach (var lang in langs.Distinct())
            {
                li++;
                try
                {
                    using var g = JsonDocument.Parse(await Http.GetStringAsync(
                        $"https://geocoding-api.open-meteo.com/v1/search?count=10&language={lang}&name=" + Uri.EscapeDataString(city)));
                    if (!g.RootElement.TryGetProperty("results", out var res)) continue;
                    foreach (var r in res.EnumerateArray())
                        all.Add((r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), r.TryGetProperty("name", out var n) ? n.GetString() : city,
                                 r.TryGetProperty("population", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0,
                                 r.TryGetProperty("country_code", out var cc) && string.Equals(cc.GetString(), region, StringComparison.OrdinalIgnoreCase), li));
                }
                catch (HttpRequestException) { }
                // крупный город уже нашёлся на первом языке — остальные не спрашиваем
                if (all.Any(a => a.Pop >= 100_000)) break;
            }
            // нашлись только сёла — пробуем другие латинские написания (Mykolaiv → Mykolayiv, Kyiv → Kiev и т. п.)
            if (!all.Any(a => a.Pop >= 50_000) && city.All(c => c < 128))
            {
                var low = city.ToLowerInvariant();
                var variants = new[] { low.Replace("ai", "ayi"), low.Replace("ayi", "ai"), low.Replace("iv", "yiv"), low.Replace("yi", "i"), low.Replace("kh", "h"), low.Replace("h", "kh"),
                                       low.Replace("ia", "iya"), low.Replace("ie", "iye"), low.Replace("y", "i"), low.Replace("i", "y") }
                    .Where(v => v != low).Distinct().Take(6);
                foreach (var v in variants)
                {
                    try
                    {
                        using var g = JsonDocument.Parse(await Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=10&language=" + I18n.Current + "&name=" + Uri.EscapeDataString(v)));
                        if (!g.RootElement.TryGetProperty("results", out var res)) continue;
                        foreach (var r in res.EnumerateArray())
                            all.Add((r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), r.TryGetProperty("name", out var n) ? n.GetString() : city,
                                     r.TryGetProperty("population", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0,
                                     r.TryGetProperty("country_code", out var cc) && string.Equals(cc.GetString(), region, StringComparison.OrdinalIgnoreCase), 9));
                    }
                    catch (HttpRequestException) { }
                    if (all.Any(a => a.Pop >= 50_000)) break;
                }
            }
            if (all.Count == 0) return null;
            var best = all.OrderByDescending(x => x.Home && x.Pop > 0).ThenByDescending(x => x.Pop).ThenBy(x => x.Lang).First();
            // имя — на языке интерфейса, если город нашёлся и на нём
            var sameName = all.Where(a => Math.Abs(a.Lat - best.Lat) < 0.05 && Math.Abs(a.Lon - best.Lon) < 0.05).OrderBy(a => a.Lang).First().Name;
            var found = (best.Lat, best.Lon, sameName);
            GeoCache[city] = found;
            return found;
        }

        public static Task<WeatherNow> Get(bool force = false)
        {
            var key = City;
            if (!force && _cache != null && _cacheKey == key && (DateTime.Now - _cache.At).TotalMinutes < 20) return Task.FromResult(_cache);
            // уже грузим — ждём ту же загрузку, а не отвечаем «нет погоды»
            if (_inflight != null && !_inflight.IsCompleted) return _inflight;
            return _inflight = Load(key);
        }

        static async Task<WeatherNow> Load(string key)
        {
            try
            {
                var geo = await Geocode(key);
                if (geo == null) { LastError = $"Город «{key}» не найден. Напиши его по-другому, например по-английски, в «Настройки → Погода и часы»."; return _cache; }
                var (lat, lon, name) = geo.Value;
                var url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}" +
                    "&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,wind_gusts_10m,weather_code,surface_pressure,precipitation,is_day,wind_direction_10m,dew_point_2m,visibility,cloud_cover" +
                    "&hourly=temperature_2m,precipitation_probability,weather_code&forecast_hours=25" +
                    "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset,uv_index_max,wind_gusts_10m_max,precipitation_sum" +
                    "&minutely_15=precipitation&forecast_minutely_15=9&timezone=auto&past_days=1&forecast_days=7&wind_speed_unit=ms",
                    lat, lon);
                var aqTask = AirQuality(lat, lon);
                using var d = JsonDocument.Parse(await Http.GetStringAsync(url));
                var cur = d.RootElement.GetProperty("current");
                var w = new WeatherNow
                {
                    City = name,
                    Lat = lat,
                    Lon = lon,
                    Temp = cur.GetProperty("temperature_2m").GetDouble(),
                    Feels = cur.GetProperty("apparent_temperature").GetDouble(),
                    Humidity = cur.GetProperty("relative_humidity_2m").GetDouble(),
                    Wind = cur.GetProperty("wind_speed_10m").GetDouble(),
                    Code = cur.GetProperty("weather_code").GetInt32(),
                    At = DateTime.Now,
                };
                if (d.RootElement.TryGetProperty("utc_offset_seconds", out var off) && off.TryGetInt32(out int offSec))
                    w.Shift = TimeSpan.FromSeconds(offSec) - TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
                var daily = d.RootElement.GetProperty("daily");
                var times = daily.GetProperty("time");
                // первый день — вчерашний: нужен только для «теплее, чем вчера»
                int first = times.GetArrayLength() > 7 ? 1 : 0;
                if (first == 1) w.YesterdayMax = Num(daily, "temperature_2m_max", 0);
                for (int i = first; i < times.GetArrayLength(); i++)
                {
                    w.Days.Add((DateTime.Parse(times[i].GetString(), CultureInfo.InvariantCulture),
                        daily.GetProperty("temperature_2m_max")[i].GetDouble(),
                        daily.GetProperty("temperature_2m_min")[i].GetDouble(),
                        daily.GetProperty("weather_code")[i].GetInt32()));
                    w.DayRain.Add(Int(daily, "precipitation_probability_max", i));
                    w.DayUv.Add(Num(daily, "uv_index_max", i));
                    w.DayGust.Add(Num(daily, "wind_gusts_10m_max", i));
                    w.DayPrecip.Add(Num(daily, "precipitation_sum", i));
                }
                w.DewPoint = Num(cur, "dew_point_2m");
                w.Visibility = cur.TryGetProperty("visibility", out var vis) && vis.ValueKind == JsonValueKind.Number ? vis.GetDouble() / 1000 : -1;
                w.Cloud = Num(cur, "cloud_cover");
                w.WindDir = Num(cur, "wind_direction_10m");
                w.Gusts = Num(cur, "wind_gusts_10m");
                w.Pressure = Num(cur, "surface_pressure") * 0.750062;   // гПа → мм рт. ст.
                w.Precip = Num(cur, "precipitation");
                w.IsDay = Num(cur, "is_day") > 0.5 || !cur.TryGetProperty("is_day", out _);
                if (daily.TryGetProperty("sunrise", out var sr) && DateTime.TryParse(sr[first].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var r0)) w.Sunrise = r0;
                if (daily.TryGetProperty("sunset", out var ss) && DateTime.TryParse(ss[first].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var s0)) w.Sunset = s0;
                if (d.RootElement.TryGetProperty("hourly", out var hourly))
                {
                    var ht = hourly.GetProperty("time");
                    for (int i = 0; i < ht.GetArrayLength(); i++)
                        w.Hours.Add((DateTime.Parse(ht[i].GetString(), CultureInfo.InvariantCulture), Num(hourly, "temperature_2m", i), Int(hourly, "precipitation_probability", i), Int(hourly, "weather_code", i)));
                }
                if (d.RootElement.TryGetProperty("minutely_15", out var mins))
                {
                    var mt = mins.GetProperty("time");
                    for (int i = 0; i < mt.GetArrayLength(); i++)
                        w.Minutes.Add((DateTime.Parse(mt[i].GetString(), CultureInfo.InvariantCulture), Num(mins, "precipitation", i)));
                }
                (w.Aqi, w.Pm25, w.Pollen) = await aqTask;
                _cache = w;
                _cacheKey = key;
                LastError = null;
                Updated?.Invoke();
                return w;
            }
            catch (Exception e)
            {
                Log.Info("weather: " + e.Message);
                LastError = "Нет связи с сервисом погоды — попробую ещё раз через несколько минут.";
                return _cache;
            }
        }

        static double Num(JsonElement o, string k, int i = -1)
        {
            if (!o.TryGetProperty(k, out var v)) return 0;
            if (i >= 0) { if (v.ValueKind != JsonValueKind.Array || i >= v.GetArrayLength()) return 0; v = v[i]; }
            return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        }

        static int Int(JsonElement o, string k, int i) => (int)Math.Round(Num(o, k, i));

        static readonly (string Key, string Name)[] PollenKinds =
        {
            ("birch_pollen", "берёза"), ("grass_pollen", "злаки"), ("ragweed_pollen", "амброзия"), ("alder_pollen", "ольха"), ("mugwort_pollen", "полынь"), ("olive_pollen", "олива"),
        };

        static async Task<(int?, double?, Dictionary<string, double>)> AirQuality(double lat, double lon)
        {
            var pollen = new Dictionary<string, double>();
            try
            {
                using var d = JsonDocument.Parse(await Http.GetStringAsync(string.Format(CultureInfo.InvariantCulture,
                    "https://air-quality-api.open-meteo.com/v1/air-quality?latitude={0}&longitude={1}&current=european_aqi,pm2_5," + string.Join(",", PollenKinds.Select(p => p.Key)), lat, lon)));
                var c = d.RootElement.GetProperty("current");
                foreach (var (key, name) in PollenKinds)
                    if (c.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() > 0) pollen[name] = v.GetDouble();
                return (c.TryGetProperty("european_aqi", out var a) && a.ValueKind == JsonValueKind.Number ? (int)a.GetDouble() : null,
                        c.TryGetProperty("pm2_5", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null, pollen);
            }
            catch { return (null, null, pollen); }
        }

        /// <summary>Пыльца словами: самая активная и уровень (null — нет или вне сезона).</summary>
        public static (string Text, string Color)? PollenText(WeatherNow w)
        {
            if (w?.Pollen == null || w.Pollen.Count == 0) return null;
            var top = w.Pollen.OrderByDescending(p => p.Value).First();
            if (top.Value < 10) return null;
            var (lvl, col) = top.Value < 50 ? ("низкий", "#A4D65E") : top.Value < 200 ? ("средний", "#FFD60A") : top.Value < 500 ? ("высокий", "#FF9F0A") : ("очень высокий", "#FF453A");
            return ($"пыльца: {top.Key} — {lvl}", col);
        }

        /// <summary>Фаза Луны: значок, название и освещённость (по средней длине лунного месяца — точность ±1 день).</summary>
        public static (string Icon, string Name, int Lit) Moon(DateTime when)
        {
            double days = (when.ToUniversalTime() - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays;
            double age = ((days % 29.530588853) + 29.530588853) % 29.530588853, f = age / 29.530588853;
            int lit = (int)Math.Round((1 - Math.Cos(2 * Math.PI * f)) / 2 * 100);
            var (icon, name) = f switch
            {
                < 0.03 or >= 0.97 => ("🌑", "новолуние"), < 0.22 => ("🌒", "растущий серп"), < 0.28 => ("🌓", "первая четверть"), < 0.47 => ("🌔", "растущая луна"),
                < 0.53 => ("🌕", "полнолуние"), < 0.72 => ("🌖", "убывающая луна"), < 0.78 => ("🌗", "последняя четверть"), _ => ("🌘", "убывающий серп"),
            };
            return (icon, name, lit);
        }

        /// <summary>«Завтра теплее на 4°» — если разница заметная.</summary>
        public static string Tomorrow(WeatherNow w)
        {
            if (w == null || w.Days.Count < 2) return null;
            double d = w.Days[1].Max - w.Days[0].Max;
            string rain = w.DayRain.Count > 1 && w.DayRain[1] >= 60 && (w.DayRain.Count == 0 || w.DayRain[0] < 40) ? ", с осадками" : "";
            if (Math.Abs(d) < 3) return rain != "" ? "Завтра осадки" : null;
            return (d > 0 ? $"Завтра теплее на {Math.Round(d)}°" : $"Завтра холоднее на {Math.Round(-d)}°") + rain;
        }

        /// <summary>Сравнение с вчерашним днём (null — почти так же или неизвестно).</summary>
        public static string VersusYesterday(WeatherNow w)
        {
            if (w?.YesterdayMax is not double y || w.Days.Count == 0) return null;
            double d = w.Days[0].Max - y;
            return Math.Abs(d) < 2 ? "Почти как вчера" : d > 0 ? $"Теплее, чем вчера, на {Math.Round(d)}°" : $"Холоднее, чем вчера, на {Math.Round(-d)}°";
        }

        /// <summary>Лучшее время выйти: самый приятный двухчасовой промежуток до конца дня (сухо, слабее осадки, ближе к 20°). Вечером и ночью — null.</summary>
        public static string BestWalk(WeatherNow w)
        {
            if (w == null) return null;
            var now = w.Now;
            var h = w.Hours.Where(x => x.T > now.AddMinutes(-30) && x.T.Date == now.Date && x.T.Hour is >= 8 and <= 21).ToList();
            if (h.Count < 4 || h.Max(x => x.Rain) < 30) return null;   // весь день сухо — выбирать нечего
            int best = -1; double score = double.MaxValue;
            for (int i = 0; i + 1 < h.Count; i++)
            {
                double s = h[i].Rain + h[i + 1].Rain + Math.Abs((h[i].Temp + h[i + 1].Temp) / 2 - 20) * 1.5 + (h[i].Code >= 95 || h[i + 1].Code >= 95 ? 200 : 0);
                if (s < score) { score = s; best = i; }
            }
            if (best < 0 || h[best].Rain >= 50) return null;
            return $"Лучше выйти с {h[best].T:HH:mm} до {h[best].T.AddHours(2):HH:mm}";
        }

        /// <summary>Убрать значок-эмодзи в начале строки: на самой странице погоды он лишний.</summary>
        public static string NoEmoji(string s)
        {
            int i = 0;
            while (i < (s ?? "").Length && !char.IsLetterOrDigit(s[i])) i++;
            return i == 0 ? s : s[i..];
        }

        // другие города — свой маленький кэш, основной город не трогаем
        static readonly Dictionary<string, (DateTime At, double Temp, int Code, string Name)> Others = new(StringComparer.OrdinalIgnoreCase);

        public static async Task<(double Temp, int Code, string Name)?> Brief(string city)
        {
            if (Others.TryGetValue(city, out var c) && (DateTime.Now - c.At).TotalMinutes < 30) return (c.Temp, c.Code, c.Name);
            try
            {
                var geo = await Geocode(city);
                if (geo == null) return null;
                using var d = JsonDocument.Parse(await Http.GetStringAsync(string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,weather_code&timezone=auto", geo.Value.Lat, geo.Value.Lon)));
                var cur = d.RootElement.GetProperty("current");
                var r = (DateTime.Now, Num(cur, "temperature_2m"), (int)Num(cur, "weather_code"), geo.Value.Name);
                Others[city] = r;
                return (r.Item2, r.Item3, r.Item4);
            }
            catch { return null; }
        }

        /// <summary>Качество воздуха по европейскому индексу: словами и цветом.</summary>
        public static (string Text, string Color) AqiText(int aqi) => aqi switch
        {
            <= 20 => ("отличный", "#30D158"), <= 40 => ("хороший", "#A4D65E"), <= 60 => ("средний", "#FFD60A"),
            <= 80 => ("плохой", "#FF9F0A"), <= 100 => ("очень плохой", "#FF453A"), _ => ("опасный", "#BF5AF2"),
        };

        /// <summary>
        /// Осадки в ближайшие 2 часа по 15-минутному прогнозу: «Дождь начнётся около 14:30» / «Дождь закончится около 15:15».
        /// null — сухо.
        /// </summary>
        public static string Nowcast(WeatherNow w)
        {
            if (w?.Minutes == null || w.Minutes.Count == 0) return null;
            string what = w.Temp <= 0 ? "Снег" : "Дождь";
            var now = w.Now;
            var next = w.Minutes.Where(m => m.T.AddMinutes(15) > now).ToList();
            if (next.Count == 0) return null;
            bool wetNow = next[0].Mm >= 0.05 || w.Precip >= 0.1;
            if (wetNow)
            {
                var dry = next.FirstOrDefault(m => m.Mm < 0.05);
                return dry.T == default ? $"{what} ещё минимум 2 часа" : $"{what} закончится около {dry.T:HH:mm}";
            }
            var start = next.FirstOrDefault(m => m.Mm >= 0.1);
            if (start.T != default) return $"{what} начнётся около {(start.T < now ? now : start.T):HH:mm}";
            var soon = w.Hours.Where(h => h.T > now && h.T < now.AddHours(4) && h.Rain >= 60).Select(h => (DateTime?)h.T).FirstOrDefault();
            return soon is DateTime s ? $"Вероятность осадков {w.Hours.First(h => h.T == s).Rain}% к {s:HH:mm}" : null;
        }

        /// <summary>Короткий совет: как одеться и что взять с собой.</summary>
        public static List<string> Advice(WeatherNow w)
        {
            var list = new List<string>();
            if (w == null) return list;
            int todayRain = w.DayRain.Count > 0 ? w.DayRain[0] : 0;
            if (Nowcast(w) is { } nc && !nc.StartsWith("Вероятность")) list.Add("☔ " + nc + " — возьми зонт");
            else if (todayRain >= 50) list.Add($"☔ Днём осадки до {todayRain}% — зонт пригодится");
            if (w.Feels <= -10) list.Add("🧣 Очень холодно — шапка, перчатки, тёплая куртка");
            else if (w.Feels <= 3) list.Add("🧥 Холодно — тёплая куртка");
            else if (w.Feels <= 12) list.Add("🧥 Прохладно — куртка или худи");
            else if (w.Feels >= 30) list.Add("🥵 Жарко — вода и лёгкая одежда");
            if (w.Gusts >= 14) list.Add($"💨 Сильный ветер, порывы до {Wx.Wind(w.Gusts)}");
            double uv = w.DayUv.Count > 0 ? w.DayUv[0] : 0;
            if (uv >= 6) list.Add($"🧴 UV {uv:0} — нужен крем от солнца и очки");
            if (w.Aqi is int a && a > 60) list.Add($"😷 Воздух {AqiText(a).Text} — меньше гуляй, проветривай реже");
            if (Math.Abs(w.Pressure - 760) >= 12 && w.Pressure > 0) list.Add($"🌡 Давление {(w.Pressure > 760 ? "повышенное" : "пониженное")}: {Wx.Pressure(w.Pressure)}");
            if (w.Days.Count > 0 && w.Days[0].Min <= 0 && w.Temp > 0) list.Add($"🧊 Ночью заморозок до {Wx.T(w.Days[0].Min)} — гололёд утром");
            if (w.Visibility >= 0 && w.Visibility < 1) list.Add($"🌫 Туман: видимость {w.Visibility * 1000:0} м — осторожно на дороге");
            if (PollenText(w) is { } pl && pl.Color is "#FF9F0A" or "#FF453A") list.Add("🤧 Высокая " + pl.Text.Replace("пыльца: ", "пыльца ") + " — аллергикам лучше реже выходить");
            if (Tomorrow(w) is { } tm) list.Add("📅 " + tm);
            return list;
        }

        /// <summary>Опасная погода в ближайшие часы: гроза, сильный ветер, заморозок, жара, высокий УФ (null — ничего).</summary>
        public static (string Key, string Title, string Sub)? Danger(WeatherNow w)
        {
            if (w == null) return null;
            var now = w.Now;
            var soon = w.Hours.Where(h => h.T > now && h.T < now.AddHours(3)).ToList();
            if (soon.Any(h => h.Code >= 95)) return ("storm", "⛈ Скоро гроза", "В ближайшие 3 часа — гроза. Убери вещи с балкона, выключи из розетки чувствительную технику");
            if (w.DayGust.Count > 0 && w.DayGust[0] >= 17 && now.Hour < 20) return ("wind", $"💨 Сегодня штормовой ветер до {Wx.Wind(w.DayGust[0])}", "Держись подальше от деревьев и рекламных щитов");
            if (now.Hour is >= 17 and < 22 && w.Days.Count > 1 && w.Days[1].Min <= -1 && w.Temp > 0) return ("frost", $"🧊 Ночью заморозок до {Wx.T(w.Days[1].Min)}", "Утром гололёд — осторожно на дороге и тротуаре");
            if (now.Hour is >= 8 and < 13 && w.Days.Count > 0 && w.Days[0].Max >= 33) return ("heat", $"🥵 Жара до {Wx.T(w.Days[0].Max)}", "Пей больше воды, в 12–16 лучше в тени");
            if (now.Hour is >= 9 and < 12 && w.DayUv.Count > 0 && w.DayUv[0] >= 8) return ("uv", $"☀ Очень высокий УФ: {w.DayUv[0]:0}", "Крем SPF 30+, очки и головной убор");
            return null;
        }

        // ------------------------------------------------------------------
        //  Предупреждения: скоро дождь, утренняя сводка
        // ------------------------------------------------------------------

        static System.Windows.Threading.DispatcherTimer _watch;
        static string _rainSaid;

        public static void Start()
        {
            _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            int tick = 0;
            _watch.Tick += async (_, __) =>
            {
                var s = Store.Settings;
                if (!s.WeatherRainAlert && !s.WeatherMorning && !s.WeatherAlerts) return;
                tick++;
                if (_cache == null || (DateTime.Now - _cache.At).TotalMinutes >= 15) { if (tick % 5 != 1 && _cache != null) return; await Get(true); }
                var w = _cache;
                if (w == null) return;
                if (s.WeatherAlerts && Danger(w) is { } dg)
                {
                    var key = DateTime.Today.ToString("yyyyMMdd") + dg.Key;
                    if (!_dangerSaid.Contains(key))
                    {
                        _dangerSaid.Add(key);
                        App.Island?.ShowActivity(new Activity { Kind = "alert", Glyph = dg.Title[..2].Trim(), GlyphFont = "Segoe UI Emoji", Title = dg.Title[2..].Trim(), Sub = dg.Sub, Seconds = 10, Wide = true, Page = "weather" });
                        Integrations.Publish("alert", dg.Title, w.City + " · " + dg.Sub);
                    }
                }
                if (s.WeatherRainAlert && Nowcast(w) is { } nc && nc.Contains("начнётся"))
                {
                    var key = DateTime.Today.ToString("yyyyMMdd") + nc[..Math.Min(nc.Length, 12)];
                    // раз в 3 часа, не чаще: одна туча — одно предупреждение
                    if (_rainSaid == null || !_rainSaid.StartsWith(DateTime.Today.ToString("yyyyMMdd")) || (DateTime.Now - _rainAt).TotalHours > 3)
                    {
                        _rainSaid = key; _rainAt = DateTime.Now;
                        App.Island?.ShowActivity(new Activity { Kind = "event", Glyph = "☔", GlyphFont = "Segoe UI Emoji", Title = nc, Sub = w.City + " · возьми зонт", Seconds = 8, Wide = true, Page = "weather" });
                        Integrations.Publish("reminder", nc, w.City);
                    }
                }
                if (s.WeatherMorning && DateTime.Now.Hour is >= 7 and < 12 && s.WeatherMorningDay != DateTime.Today.ToString("yyyyMMdd") && w.Days.Count > 0)
                {
                    s.WeatherMorningDay = DateTime.Today.ToString("yyyyMMdd");
                    var d = w.Days[0];
                    var adv = Advice(w);
                    App.Island?.ShowActivity(new Activity
                    {
                        Kind = "event", Glyph = Describe(d.Code).Icon, GlyphFont = "Segoe UI Emoji", Title = $"Сегодня {Wx.T(d.Max)} / {Wx.T(d.Min)} · {Describe(d.Code).Text}",
                        Sub = adv.Count > 0 ? adv[0] : w.City, Seconds = 9, Wide = true, Page = "weather",
                    });
                }
            };
            _watch.Start();
        }

        static DateTime _rainAt;
        static readonly HashSet<string> _dangerSaid = new();

        /// <summary>Значок (Segoe UI Emoji) и описание по коду WMO.</summary>
        public static (string Icon, string Text) Describe(int code) => code switch
        {
            0 => ("☀", "Ясно"),
            1 => ("🌤", "Почти ясно"),
            2 => ("⛅", "Переменная облачность"),
            3 => ("☁", "Пасмурно"),
            45 or 48 => ("☁", "Туман"),
            51 or 53 or 55 or 56 or 57 => ("🌦", "Морось"),
            61 or 63 or 65 or 66 or 67 => ("🌧", "Дождь"),
            71 or 73 or 75 or 77 => ("❄", "Снег"),
            80 or 81 or 82 => ("🌧", "Ливень"),
            85 or 86 => ("🌨", "Снегопад"),
            95 or 96 or 99 => ("⛈", "Гроза"),
            _ => ("🌡", "—"),
        };

        /// <summary>Города из списка по умолчанию — на языке интерфейса; свои названия остаются как написаны.</summary>
        static string CityName(string s) => (I18n.Current, s) switch
        {
            ("ru", _) => s,
            ("uk", "Токио") => "Токіо",
            ("uk", _) => s,
            (_, "Москва") => "Moscow", (_, "Лондон") => "London", (_, "Нью-Йорк") => "New York", (_, "Токио") => "Tokyo",
            _ => s,
        };

        public static List<(string Name, DateTime Time)> WorldClocks()
        {
            var list = new List<(string, DateTime)>();
            foreach (var part in (Store.Settings.WorldClocks ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('|');
                try
                {
                    var tz = TimeZoneInfo.FindSystemTimeZoneById(kv[0].Trim());
                    list.Add((kv.Length > 1 ? CityName(kv[1].Trim()) : kv[0].Split('/').Last().Replace('_', ' '), TimeZoneInfo.ConvertTime(DateTime.Now, tz)));
                }
                catch { }
            }
            return list;
        }
    }

    // =====================================================================
    //  Раскладка клавиатуры и Caps Lock
    // =====================================================================
    public sealed class KeyboardWatch
    {
        public static KeyboardWatch I { get; } = new();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern short GetKeyState(int key);

        readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(250) };
        IntPtr _lastFg;
        int _lastLang = -1;
        bool? _caps;

        public event Action<string, string> LayoutChanged; // (короткое, полное)
        public event Action<bool> CapsChanged;

        public void Start()
        {
            _t.Tick += (_, __) => Poll();
            Apply();
        }

        public void Apply()
        {
            var s = Store.Settings;
            if (s.HudKeyboard || s.HudCaps) _t.Start(); else _t.Stop();
        }

        void Poll()
        {
            var s = Store.Settings;
            if (s.HudCaps)
            {
                bool caps = (GetKeyState(0x14) & 1) != 0;
                if (_caps != null && caps != _caps) CapsChanged?.Invoke(caps);
                _caps = caps;
            }
            if (s.HudKeyboard)
            {
                var fg = GetForegroundWindow();
                int lang = (int)((long)GetKeyboardLayout(GetWindowThreadProcessId(fg, IntPtr.Zero)) & 0xFFFF);
                // смена окна с другой раскладкой — не событие; смена раскладки в том же окне — да
                if (fg == _lastFg && _lastLang >= 0 && lang != _lastLang && lang != 0)
                {
                    try
                    {
                        var ci = new CultureInfo(lang);
                        LayoutChanged?.Invoke(ci.TwoLetterISOLanguageName.ToUpperInvariant(), Fmt.Cap(ci.NativeName.Split(' ', '(')[0]));
                    }
                    catch { }
                }
                _lastFg = fg;
                if (lang != 0) _lastLang = lang;
            }
        }
    }

    // =====================================================================
    //  Скорость сети
    // =====================================================================
    public static class NetSpeed
    {
        static long _rx, _tx;
        static DateTime _at;
        static readonly object Gate = new();
        // полный список адаптеров собирается около 20 мс — держим его готовым, а опрашиваем только счётчики
        static NetworkInterface[] _nics;
        static DateTime _nicsAt;
        static int _listing;

        static NetSpeed()
        {
            NetworkChange.NetworkAddressChanged += (_, __) => _nicsAt = default;
        }

        static void List()
        {
            if (System.Threading.Interlocked.Exchange(ref _listing, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var now = DateTime.Now;
                    var all = NetworkInterface.GetAllNetworkInterfaces()
                        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).ToArray();
                    lock (Gate)
                    {
                        // другой набор адаптеров — другая сумма: сравнивать её с прежней нельзя
                        if (_nics == null || !_nics.Select(n => n.Id).SequenceEqual(all.Select(n => n.Id))) _at = default;
                        _nics = all; _nicsAt = now;
                    }
                }
                catch (NetworkInformationException) { }
                finally { _listing = 0; }
            });
        }
        public static double Down { get; private set; }
        public static double Up { get; private set; }

        public static void Sample()
        {
            if (_nics == null || (DateTime.Now - _nicsAt).TotalSeconds > 60) List();
            lock (Gate)
            {
            if (_nics == null) return;
            long rx = 0, tx = 0;
            try
            {
                foreach (var n in _nics)
                {
                    var st = n.GetIPStatistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
            }
            catch { _nicsAt = default; return; }   // адаптер исчез — список соберётся заново
            var now = DateTime.Now;
            double sec = (now - _at).TotalSeconds;
            if (_at != default && sec > 0.2)
            {
                Down = Math.Max(0, (rx - _rx) / sec);
                Up = Math.Max(0, (tx - _tx) / sec);
            }
            _rx = rx; _tx = tx; _at = now;
            }
        }

        public static string Fmt(double bps) =>
            bps >= 1024 * 1024 ? (bps / 1024 / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " МБ/с"
            : bps >= 1024 ? (bps / 1024).ToString("0", CultureInfo.InvariantCulture) + " КБ/с"
            : bps.ToString("0", CultureInfo.InvariantCulture) + " Б/с";
    }

    // =====================================================================
    //  Пипетка: цвет под курсором → HEX в буфер
    // =====================================================================
    public sealed class ColorPicker
    {
        public static ColorPicker I { get; } = new();

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MSLL { public POINT pt; public uint data, flags, time; public IntPtr extra; }
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);

        IntPtr _hook;
        HookProc _proc;
        readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(70) };
        DateTime _until;

        public bool Active => _hook != IntPtr.Zero;
        public event Action<System.Windows.Media.Color> Preview;
        public event Action<System.Windows.Media.Color?> Done; // null — отмена

        ColorPicker() { _t.Tick += (_, __) => { if (DateTime.Now > _until) Finish(null); else Preview?.Invoke(Under()); }; }

        public void Start()
        {
            if (Active) return;
            _swallowUp = false;
            _proc = Hook;
            _hook = SetWindowsHookEx(14 /*WH_MOUSE_LL*/, _proc, GetModuleHandle(null), 0);
            _until = DateTime.Now.AddSeconds(20);
            _t.Start();
        }

        bool _swallowUp;

        IntPtr Hook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                int msg = w.ToInt32();
                if (msg is 0x0201 or 0x0204 && !_swallowUp) // кнопка нажата: левая — взять цвет, правая — отмена
                {
                    _swallowUp = true;
                    System.Windows.Media.Color? c = msg == 0x0201 ? Under() : null;
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => Finish(c)));
                    return new IntPtr(1);
                }
                if (msg is 0x0202 or 0x0205 && _swallowUp) // отпускание того же клика тоже глотаем
                {
                    _swallowUp = false;
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(_hook, code, w, l);
        }

        static System.Windows.Media.Color Under()
        {
            GetCursorPos(out var p);
            var dc = GetDC(IntPtr.Zero);
            uint c = GetPixel(dc, p.X, p.Y);
            ReleaseDC(IntPtr.Zero, dc);
            return System.Windows.Media.Color.FromRgb((byte)(c & 0xFF), (byte)((c >> 8) & 0xFF), (byte)((c >> 16) & 0xFF));
        }

        void Finish(System.Windows.Media.Color? c)
        {
            if (!Active) return;
            _t.Stop();
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            if (c is { } col)
            {
                try { Clipboard.SetText(Hex(col)); } catch { }
            }
            Done?.Invoke(c);
        }

        public static string Hex(System.Windows.Media.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    // =====================================================================
    //  Центр уведомлений (в памяти, последние 60)
    // =====================================================================
    public class LogItem
    {
        public string App, AppId, Title, Body;
        public DateTime Time = DateTime.Now;
        public bool IsCall;
    }

    public static class NotificationLog
    {
        public static ObservableCollection<LogItem> Items { get; } = new();
        public static int Unread { get; private set; }
        public static event Action Changed;

        public static void Add(Toast t)
        {
            Items.Insert(0, new LogItem { App = t.Site ?? t.App, AppId = t.AppId, Title = t.Title, Body = t.Body, IsCall = t.IsCall });
            while (Items.Count > 60) Items.RemoveAt(Items.Count - 1);
            Unread++;
            Changed?.Invoke();
        }

        public static void MarkRead() { if (Unread == 0) return; Unread = 0; Changed?.Invoke(); }
        public static void Remove(LogItem i) { if (Items.Remove(i)) Changed?.Invoke(); }
        public static void Clear() { Items.Clear(); Unread = 0; Changed?.Invoke(); }
    }

    // =====================================================================
    //  Калькулятор для строки запуска
    // =====================================================================
    public static class Calc
    {
        static readonly Regex Allowed = new(@"^[\d\s\.,\+\-\*/%\(\)\^]+$", RegexOptions.Compiled);

        public static string TryEval(string expr)
        {
            if (string.IsNullOrWhiteSpace(expr) || !Allowed.IsMatch(expr) || !Regex.IsMatch(expr, @"\d\s*[\+\-\*/%\^]\s*[\d\(]")) return null;
            try
            {
                var p = new Parser(expr.Replace(',', '.'));
                double v = p.Expr();
                if (p.Pos < p.S.Length || double.IsNaN(v) || double.IsInfinity(v)) return null;
                return Math.Round(v, 10).ToString("G12", CultureInfo.InvariantCulture);
            }
            catch { return null; }
        }

        /// <summary>Маленький рекурсивный разбор: + - * / % ^ и скобки.</summary>
        class Parser
        {
            public readonly string S;
            public int Pos;
            public Parser(string s) { S = s.Replace(" ", ""); }
            char Peek => Pos < S.Length ? S[Pos] : '\0';

            public double Expr()
            {
                double v = Term();
                while (Peek is '+' or '-') { char op = S[Pos++]; double r = Term(); v = op == '+' ? v + r : v - r; }
                return v;
            }

            double Term()
            {
                double v = Power();
                while (Peek is '*' or '/' or '%') { char op = S[Pos++]; double r = Power(); v = op == '*' ? v * r : op == '/' ? v / r : v % r; }
                return v;
            }

            double Power()
            {
                double v = Unary();
                if (Peek == '^') { Pos++; v = Math.Pow(v, Power()); }
                return v;
            }

            double Unary()
            {
                if (Peek == '-') { Pos++; return -Unary(); }
                if (Peek == '+') { Pos++; return Unary(); }
                if (Peek == '(') { Pos++; double v = Expr(); if (Peek != ')') throw new FormatException(); Pos++; return v; }
                int start = Pos;
                while (char.IsDigit(Peek) || Peek == '.') Pos++;
                return double.Parse(S[start..Pos], CultureInfo.InvariantCulture);
            }
        }
    }
}
