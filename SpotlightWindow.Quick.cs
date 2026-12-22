using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland
{
    /// <summary>Короткие команды быстрого поиска: «громкость 40», «вода 250», «событие завтра 15:00 врач», «песня …», «тема океан».</summary>
    public partial class SpotlightWindow
    {
        static readonly Regex
            Level = new(@"^(громкость|звук|яркость|volume|brightness)\s+(\d{1,3})\s*%?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Drink = new(@"^(вода|выпил|water)\s*(\d{2,4})?\s*(мл|ml)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Event = new(@"^(событие|встреча|event)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Sleep = new(@"^(музыка стоп|стоп музыка|сон|sleep)\s+(\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Hush = new(@"^(тише|заглушить|mute)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Secret = new(@"^(пароль|password)\s*(\d{1,2})?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Dice = new(@"^(случайное|рандом|random)\s*(\d{1,9})?\s*(?:-|\.\.|до)?\s*(\d{1,9})?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Until = new(@"^(дней до|до|days to)\s+(\d{1,2})[./](\d{1,2})(?:[./](\d{4}))?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            Song = new(@"^(песня|song)\s+(.{3,})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static IEnumerable<Hit> Quick(string q, string ql)
        {
            var m = Level.Match(q);
            if (m.Success)
            {
                int v = Math.Min(100, int.Parse(m.Groups[2].Value));
                bool light = ql.StartsWith("я") || ql.StartsWith("b");
                yield return new Hit
                {
                    Title = (light ? "Яркость" : "Громкость") + $" {v}%", Sub = "Enter — применить", Glyph = light ? "\uE706" : "\uE767", Score = 200,
                    Run = () => { if (light) SystemService.I.SetBrightness(v); else AudioService.I.SetVolume(v / 100.0); },
                };
            }
            m = Drink.Match(q);
            if (m.Success)
            {
                int ml = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 250;
                yield return Do($"Выпил воды: {ml} мл", $"Сегодня {Water.TodayMl} мл", "\uEB42", () => { Water.Drink(ml); return $"{Water.TodayMl} мл"; });
            }
            m = Event.Match(q);
            if (m.Success)
            {
                var text = m.Groups[2].Value;
                var w = When.Parse(text, DateTime.Now);
                yield return Do("Новое событие: " + text, w.At is DateTime at ? at.ToString("dd.MM · H:mm") : I18n.T("Сегодня"), "\uE787", () => Daily.AddEvent(text, DateTime.Today)?.Title);
            }
            m = Sleep.Match(q);
            if (m.Success)
            {
                int min = int.Parse(m.Groups[2].Value);
                yield return Do($"Остановить музыку через {min} мин", "Таймер сна", "\uE708", () => { TimerService.I.SetSleep(min); return DateTime.Now.AddMinutes(min).ToString("H:mm"); });
            }
            m = Hush.Match(q);
            if (m.Success)
            {
                var want = m.Groups[2].Value;
                var app = NotificationLog.Items.Select(i => i.App).FirstOrDefault(a => a != null && Match(a, want.ToLowerInvariant()) > 0) ?? want;
                yield return Do($"Тише на час: {app}", "Уведомления этого приложения не всплывают", "\uE7ED", () => { IslandWindow.Mute(app, TimeSpan.FromHours(1)); return app; });
            }
            m = Secret.Match(q);
            if (m.Success)
            {
                int len = m.Groups[2].Success ? Math.Clamp(int.Parse(m.Groups[2].Value), 8, 64) : 18;
                yield return new Hit { Title = $"Новый пароль · {len}", Sub = "Enter — создать и скопировать", Glyph = "\uE8D7", Score = 190, Run = () => Copy(ApiTools.Password(len)) };
            }
            m = Dice.Match(q);
            if (m.Success)
            {
                int a = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 100, b = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 1;
                var n = Random.Shared.Next(Math.Min(a, b), Math.Max(a, b) + 1).ToString();
                yield return new Hit { Title = n, Sub = $"Случайное число {Math.Min(a, b)}–{Math.Max(a, b)} · Enter — скопировать", Glyph = "\uE8B1", Score = 190, Run = () => Copy(n) };
            }
            m = Until.Match(q);
            if (m.Success && DateTime.TryParseExact($"{m.Groups[2].Value}.{m.Groups[3].Value}.{(m.Groups[4].Success ? m.Groups[4].Value : DateTime.Today.Year)}", "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                if (!m.Groups[4].Success && day < DateTime.Today) day = day.AddYears(1);
                int left = (day - DateTime.Today).Days;
                yield return new Hit { Title = $"{left} {I18n.T("дн.")}", Sub = day.ToString("dd.MM.yyyy"), Glyph = "\uE787", Score = 190, Run = () => Copy(left.ToString()) };
            }
            if (ql is "монетка" or "орёл или решка" or "орел или решка" or "coin")
                yield return new Hit { Title = Random.Shared.Next(2) == 0 ? "Орёл" : "Решка", Sub = "Монетка", Glyph = "\uE8B1", Score = 190, KeepOpen = true, Run = () => { } };
            if ((ql.StartsWith("погода") || ql.StartsWith("weather")) && WeatherService.Cached is { } wx)
            {
                int d = ql.Contains("завтра") || ql.Contains("tomorrow") ? 1 : 0;
                if (d < wx.Days.Count)
                    yield return new Hit
                    {
                        Title = (d == 0 ? $"{Wx.T(wx.Temp)} · " : "") + $"{Wx.T(wx.Days[d].Max)} / {Wx.T(wx.Days[d].Min)}", Glyph = "\uE9CA", Score = 188,
                        Sub = I18n.T(d == 0 ? "Сегодня" : "Завтра") + " · " + I18n.T(WeatherService.Describe(wx.Days[d].Code).Text) + " · " + wx.City, Run = () => App.Island.Expand("weather", true),
                    };
            }
            if (q.Length < 3) yield break;

            foreach (var h in Store.Data.Habits.Where(h => !h.DoneOn(DateTime.Today)))
                if (Match(h.Name, ql) is > 0 and var s) yield return new Hit { Title = "Отметить привычку: " + h.Name, Sub = $"{I18n.T("Дней подряд")}: {Daily.Streak(h)}", Glyph = "\uE73E", Score = s, Key = "habit:" + h.Id, Run = () => Daily.Check(h, DateTime.Today) };
            foreach (var p in Presets.All)
                if (Looks("тема", p.Name) is > 0 and var s) yield return new Hit { Title = $"{I18n.T("Тема")}: {I18n.T(p.Name)}", Sub = "Оформление острова", Glyph = "\uE790", Score = s, Key = "theme:" + p.Key, Run = () => Presets.Apply(p) };
            foreach (var k in Mascot.Skins)
                if (Looks("персонаж", k.Name) is > 0 and var s) yield return new Hit { Title = $"{I18n.T("Персонаж")}: {I18n.T(k.Name)}", Sub = "Сменить персонажа", Glyph = "\uE76E", Score = s, Key = "skin:" + k.Key, Run = () => S.Mascot = k.Key };
            foreach (var a in Ambience.All)
                if (Looks("шум", a.Name) is > 0 and var s) yield return new Hit { Title = $"{I18n.T("Фоновый звук")}: {I18n.T(a.Name)}", Sub = Ambience.On.Contains(a.Key) ? "Играет · Enter — выключить" : "Enter — включить", Glyph = a.Glyph, Score = s, Key = "noise:" + a.Key, Run = () => Ambience.Toggle(a.Key) };

            // тема, персонаж и шум находятся по слову «тема …» или по своему названию (чуть ниже программ)
            double Looks(string word, string name) => Math.Max(Match(word + " " + name, ql), Math.Max(Match(word + " " + I18n.T(name), ql), Match(name, ql) - 22));
        }

        static Hit Do(string title, string sub, string glyph, Func<string> run) => new()
        {
            Title = title, Sub = sub, Glyph = glyph, Score = 200,
            Run = () => { var res = run(); if (res != null) App.Island?.Toast(glyph, "Готово", res); },
        };

        /// <summary>«песня строчка из песни» — ищет по словам в каталоге текстов.</summary>
        void SongSearch(string q, int gen)
        {
            var m = Song.Match(q);
            if (!m.Success) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(350);   // ждём, пока допишут
                    if (gen != _gen) return;
                    var found = await LyricsService.FindByWords(m.Groups[2].Value);
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (gen != _gen || found == null) return;
                        foreach (var h in found.Take(4).Reverse())
                            Prepend(new Hit
                            {
                                Title = h.Title + " — " + h.Artist, Sub = string.IsNullOrWhiteSpace(h.Line) ? I18n.T("Песня") + (string.IsNullOrEmpty(h.Year) ? "" : " · " + h.Year) : h.Line.Trim(), Glyph = "\uE8D6", Score = 210,
                                Run = () => SystemService.Run("https://music.youtube.com/search?q=" + Uri.EscapeDataString(h.Artist + " " + h.Title)),
                            });
                    }));
                }
                catch (Exception e) { Log.Info("spotlight song: " + e.Message); }
            });
        }

        /// <summary>Для самопроверки: заголовки, которые дают короткие команды.</summary>
        internal static List<string> TestQuick(string q) => Quick(q, q.ToLowerInvariant()).OrderByDescending(h => h.Score).Select(h => h.Title + " | " + h.Sub).ToList();
    }
}
