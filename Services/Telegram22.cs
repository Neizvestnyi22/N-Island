using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// 3.0: карточки-картинки (погода, итоги музыки, темы, цвета обложки), разделы «Погода», «Мой день», «Остров»,
    /// «Отслеживание», «Музыка — ещё», поиск по командам, подсказка при опечатке и порядок при быстрых нажатиях.
    /// </summary>
    public sealed partial class TelegramHub
    {
        static readonly (string Cmd, string Desc)[] Commands9 =
        {
            ("saved", "Сохранённое: песни, клипы и видео"), ("peak", "Перейти к припеву"),
            ("forecast", "Погода картинкой: небо как за окном"), ("day", "Мой день: дела, привычки, вода"), ("recap", "Итоги музыки картинкой: /recap 30"),
            ("findsong", "Найти песню по словам: /findsong строчка"), ("palette", "Цвета обложки текущей песни"), ("noise", "Фоновые звуки: дождь, волны, костёр"),
            ("themes", "Темы острова картинкой: /themes 3"), ("skin", "Сменить персонажа: /skin кот"), ("coat", "Шёрстка персонажа"), ("trick", "Попросить персонажа сделать трюк"),
            ("island", "Внешний вид острова"), ("habits", "Привычки на сегодня"), ("tracking", "Всё, что остров записывает"), ("cmds", "Найти команду: /cmds звук"),
        };

        static readonly (string Html, object Keys)? Sent9 = (null, null);

        async Task<(string Html, object Keys)?> Command9(string cmd, string arg)
        {
            string no;
            arg = (arg ?? "").Trim();
            switch (cmd)
            {
                case "forecast": case "wx": await WeatherPhoto(arg.StartsWith("нед", StringComparison.OrdinalIgnoreCase) || arg is "7" or "week"); return Sent9;
                case "day": case "today": case "habits": return DayMenu();
                case "saved": case "favorites": return SavedMenu("saved");
                case "peak": case "chorus": return (await ToPeak(), null);
                case "tracking": case "stats": return await Menu("track");
                case "island": case "look": return await Menu("look");
                case "noise": case "ambience": return await Menu("noise");

                case "recap":
                    await MusicPhoto(int.TryParse(arg, out var days) ? Math.Clamp(days, 1, 365) : 7);
                    return Sent9;

                case "findsong":
                    if (arg == "") { Await("findsong"); return ("🔎 Напиши строчку из песни — найду, что это. «отмена» — передумать", null); }
                    return await FindSong(arg);

                case "palette": return await PalettePhoto() ? Sent9 : ("🎨 Сейчас ничего не играет или у песни нет обложки", null);

                case "themes":
                    if (arg == "") { await ThemesPhoto(); return Sent9; }
                    if ((no = Need("control")) != null) return (no, null);
                    var th = PickTheme(arg);
                    if (th == null) return ("Такой темы нет. /themes — все темы картинкой", null);
                    await Ui(() => Presets.Apply(th));
                    return ($"🎨 {T("Тема острова")}: <b>{H(T(th.Name))}</b>", K(Row(B("🎨 Все темы", "do:themes"), B("🏝 Остров", "nav:look"))));

                case "skin":
                    if (arg == "") return await Menu("skins");
                    if ((no = Need("control")) != null) return (no, null);
                    var sk = Controls.Mascot.Skins.FirstOrDefault(s => Near(arg, s.Key, s.Name));
                    if (sk.Key == null) return ("Такого персонажа нет. /skin — весь список", null);
                    await SetSkin(sk.Key);
                    return Sent9;

                case "coat":
                    if (arg == "") return await Menu("coats");
                    if ((no = Need("control")) != null) return (no, null);
                    var ct = Controls.Mascot.Coats.FirstOrDefault(s => Near(arg, s.Key, s.Name));
                    if (ct.Key == null) return ("Такой шёрстки нет. /coat — весь список", null);
                    await Ui(() => Store.Settings.MascotCoat = ct.Key);
                    await PetPhoto("happy");
                    return Sent9;

                case "trick": return (await Trick(), K(Row(B("🤸 Ещё раз", "n9:trick"), B("🐾 Персонаж", "do:pet"))));

                case "cmds": case "commands":
                    if (arg == "") { Await("cmds"); return ("🔎 Что нужно сделать? Напиши словом: звук, экран, погода…", null); }
                    return FindCommand(arg);
            }
            return null;
        }

        static bool Near(string word, string key, string name)
        {
            word = word.ToLowerInvariant();
            return key == word || name.StartsWith(word, StringComparison.OrdinalIgnoreCase) || T(name).StartsWith(word, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------
        //  Разделы
        // ------------------------------------------------------------------

        async Task<(string, object)?> Menu3(string name)
        {
            var s = Store.Settings;
            switch (name)
            {
                case "weather":
                    return (await WeatherText(), K(
                        Row(B("🖼 По часам", "n9:wh"), B("🗓 На неделю", "n9:wd")),
                        Row(B("🧩 Виджет", "wg:weather"), B("🔄", "nav:weather")),
                        Back("day")));

                case "day": return DayMenu();

                case "track":
                    return ("📈 <b>Журналы</b>\nОстров записывает это сам и хранит только на ПК", K(
                        Row(B("🖥 Экранное время", "n9:go.screentime"), B("📆 Неделя", "n9:go.week")),
                        Row(B("🧾 Отчёт за день", "n9:go.report"), B("🕰 Лента дня", "n9:go.timeline")),
                        Row(B("🎧 Итоги музыки", "do:recap"), B("🔋 Журнал батареи", "n9:go.batlog")),
                        Row(B("📶 Трафик", "n9:go.traffic"), B("🚀 Замеры скорости", "n9:go.speedlog")),
                        Row(B("🌡 Температуры", "n9:go.temps"), B("🧮 Память", "n9:go.ramtop")),
                        Row(B("📥 Загрузки", "n9:go.downloads"), B("🔔 Уведомления", "n9:go.notifstats")),
                        Row(B("🔌 USB", "n9:go.usblog"), B("🌐 Адреса IP", "n9:go.iplog"), B("🚪 Сеансы", "n9:go.sessions")),
                        Back("sys")));

                case "look":
                {
                    var p = Presets.All.FirstOrDefault(x => x.Key == s.Preset);
                    var skin = Controls.Mascot.Skins.FirstOrDefault(x => x.Key == s.Mascot).Name ?? "выключен";
                    string On(bool v) => v ? "✅ " : "▫️ ";
                    return ($"🏝 <b>{T("Остров")}</b>\n{T("Тема")}: {H(T(p?.Name ?? "своя"))}\n{T("Персонаж")}: {H(T(skin))}\n{T("Шёрстка")}: {H(T(Controls.Mascot.Coats.FirstOrDefault(x => x.Key == s.MascotCoat).Name ?? "Мягкий"))}", K(
                        Row(B("🎨 Темы", "do:themes"), B("🐾 Персонаж", "nav:skins"), B("🧥 Шёрстка", "nav:coats")),
                        Row(B("📸 Портрет", "do:petphoto"), B("🤸 Трюк", "n9:trick"), B("🍪 Забота", "do:pet")),
                        Row(B("💬 Написать на нём", "ask:say"), B("🗣 Сказать вслух", "ask:speak")),
                        Row(B("🌙 Режим", "nav:modes"), B("🎲 Игры", "game:menu")),
                        Row(B(On(s.SceneWeather) + T("Небо за окном"), "n9:sky"), B(On(s.LivePages) + T("Живые страницы"), "n9:live")),
                        Row(B("🔄", "nav:look"), B("⬅️ Назад", "nav:main"))));
                }

                case "skins":
                {
                    var rows = Grid(Controls.Mascot.Skins.Select(x => B((x.Key == s.Mascot ? "✅ " : "") + T(x.Name), "n9:s." + x.Key)), 3).ToList();
                    rows.Add(Back("look"));
                    return ("🐾 <b>Кто живёт на острове</b>\nНажми — персонаж сменится и пришлёт портрет", K(rows.ToArray()));
                }

                case "coats":
                {
                    var rows = Grid(Controls.Mascot.Coats.Select(x => B((x.Key == s.MascotCoat ? "✅ " : "") + T(x.Name), "n9:c." + x.Key)), 3).ToList();
                    rows.Add(Back("look"));
                    return ("🧥 <b>Шёрстка персонажа</b>", K(rows.ToArray()));
                }

                case "musicmore":
                    return ("🎧 <b>Музыка — ещё</b>", K(
                        Row(B("🏆 Итоги недели", "n9:r7"), B("📆 За месяц", "n9:r30")),
                        Row(B("🔎 Песня по словам", "n9:findsong"), B("🎨 Цвета обложки", "do:palette")),
                        Row(B("🕘 Что играло", "nav:history"), B("🌧 Фоновые звуки", "nav:noise")),
                        Back("music")));

                case "noise":
                {
                    var on = await Ui(() => Ambience.On.ToHashSet());
                    var rows = Grid(Ambience.All.Select(x => B((on.Contains(x.Key) ? "🔊 " : "▫️ ") + T(x.Name), "n9:n." + x.Key)), 3).ToList();
                    if (on.Count > 0) rows.Add(Row(B("⏹ Выключить всё", "n9:n.")));
                    rows.Add(Back("musicmore"));
                    return ("🌧 <b>Фоновые звуки</b>\nЗвуки можно смешивать, играют на ПК", K(rows.ToArray()));
                }
            }
            return null;
        }

        (string, object) DayMenu()
        {
            var today = DateTime.Today;
            var todos = Store.Data.Todos.ToList();
            var open = todos.Where(t => !t.Done).ToList();
            var habits = Store.Data.Habits.ToList();
            var sb = new StringBuilder($"🗓 <b>{H(Fmt.Cap(DateTime.Now.ToString("dddd, d MMMM", Fmt.Ru)))}</b>\n");
            sb.Append($"{T("Дел в списке")}: {open.Count}\n");
            if (habits.Count > 0) sb.Append($"{T("Привычки")}: {habits.Count(h => h.DoneOn(today))} {T("из")} {habits.Count}\n");
            sb.Append($"{T("Вода")}: {Water.TodayMl} {T("из")} {Store.Settings.WaterGoal} {T("мл")} {Bar(Water.Progress)}\n");
            sb.Append($"{T("Помодоро")}: {PomodoroService.TodayCount}\n");
            var ev = Daily.On(today).Take(6).ToList();
            if (ev.Count > 0) sb.Append($"\n<b>{T("События")}</b>\n" + string.Join("\n", ev.Select(e => "• " + (e.At is DateTime a ? a.ToString("HH:mm") + " " : "") + H(Cut(e.Title, 80)))) + "\n");
            if (open.Count > 0) sb.Append($"\n<b>{T("Дела")}</b>\n" + string.Join("\n", open.Take(8).Select(t => "• " + H(Cut(t.Text, 90)))));
            var rows = Grid(habits.Take(10).Select(h => B((h.DoneOn(today) ? "✅ " : "▫️ ") + Cut(h.Name, 22) + (Daily.Streak(h) is > 1 and var n ? " · " + n : ""), "n9:h." + h.Id)), 2).ToList();
            rows.Add(Row(B("💧 +250 мл", "n9:w250"), B("💧 +500 мл", "n9:w500")));
            rows.Add(Row(B("✅ Задачи", "nav:todo"), B("📝 Заметки", "do:notes"), B("⏱ Таймер", "nav:timer")));
            rows.Add(Row(B("🌦 Погода", "nav:weather"), B("📋 Буфер ПК", "nav:clips"), B("📦 Посылки", "do:ttn")));
            rows.Add(Row(B("🔄", "nav:day"), B("⬅️ Назад", "nav:main")));
            return (sb.ToString().TrimEnd(), K(rows.ToArray()));
        }

        async Task<string> Tap9(string rest, long msgId)
        {
            string no;
            async Task Show(string menu)
            {
                var (h, k) = await Menu(menu);
                await Edit(msgId, h, k);
                TrackMenu(menu, msgId);
            }
            switch (rest)
            {
                case "wh": await WeatherPhoto(false); return "";
                case "wd": await WeatherPhoto(true); return "";
                case "r7": await MusicPhoto(7); return "";
                case "r30": await MusicPhoto(30); return "";
                case "trick": return await Trick();
                case "findsong": Await("findsong"); await Message("🔎 Напиши строчку из песни — найду, что это. «отмена» — передумать"); return "";
                case "cmds": Await("cmds"); await Message("🔎 Что нужно сделать? Напиши словом: звук, экран, погода…"); return "";
            }
            if (rest == "peak") return await ToPeak();
            if (rest.StartsWith("sv", StringComparison.Ordinal)) return await SavedTap(rest);
            if (rest.StartsWith("go.", StringComparison.Ordinal))   // ответ команды — в этом же сообщении
            {
                var cmd = rest[3..];
                if (!AllCommands.Any(c => c.Cmd == cmd)) return "";
                if (WithWay(cmd, "", await Command(cmd, "")) is { Html: { } html } a) await Edit(msgId, html, a.Keys);
                return "";
            }
            if ((no = Need("control")) != null) return no;
            switch (rest)
            {
                case "w250": case "w500":
                    await Ui(() => Water.Drink(int.Parse(rest[1..])));
                    await Show("day");
                    return $"💧 {Water.TodayMl} {T("мл")}";
                case "sky": await Ui(() => Store.Settings.SceneWeather = !Store.Settings.SceneWeather); await Show("look"); return "";
                case "live": await Ui(() => Store.Settings.LivePages = !Store.Settings.LivePages); await Show("look"); return "";
            }
            if (rest.Length < 2 || rest[1] != '.') return "";
            var v = rest[2..];
            switch (rest[0])
            {
                case 'h':
                    if (Store.Data.Habits.FirstOrDefault(x => x.Id == v) is not { } habit) { await Show("day"); return "Этой привычки уже нет"; }
                    await Ui(() => Daily.Check(habit, DateTime.Today));
                    await Show("day");
                    return habit.DoneOn(DateTime.Today) ? "✅" : "";
                case 'n':
                    await Ui(() => { if (v == "") Ambience.Stop(); else if (Ambience.All.Any(a => a.Key == v)) Ambience.Toggle(v); });
                    await Show("noise");
                    return "";
                case 's':
                    if (!Controls.Mascot.Skins.Any(x => x.Key == v)) return "";
                    await SetSkin(v);
                    await Show("skins");
                    return "";
                case 'c':
                    if (!Controls.Mascot.Coats.Any(x => x.Key == v)) return "";
                    await Ui(() => Store.Settings.MascotCoat = v);
                    await Show("coats");
                    await PetPhoto("happy");
                    return "";
                case 't':
                    if (PickTheme(v) is not { } p) return "";
                    await Ui(() => Presets.Apply(p));
                    return "🎨 " + T(p.Name);
            }
            return "";
        }

        async Task SetSkin(string key)
        {
            await Ui(() => Store.Settings.Mascot = key);
            await Task.Delay(TestSink == null ? 250 : 0);
            await PetPhoto("happy");
        }

        async Task<string> Trick() => await Ui(() =>
        {
            if (Store.Settings.Mascot == "none") return "🐾 Персонаж выключен. /skin — выбрать, кто будет жить на острове";
            App.Island?.MascotTrick();
            return "🤸 " + T(Tricks[Random.Shared.Next(Tricks.Length)]);
        });

        static readonly string[] Tricks = { "Смотри, как умею!", "Оп!", "Это я долго репетировал", "И ещё разок?", "Поклон публике" };

        // ------------------------------------------------------------------
        //  Картинки
        // ------------------------------------------------------------------

        async Task WeatherPhoto(bool days)
        {
            await Action("upload_photo");
            var w = await WeatherService.Get();
            if (w == null) { await Message(await WeatherText()); return; }
            byte[] png = null;
            try { png = await Task.Run(() => PhotoCard.Weather(w, days)); } catch (Exception e) { Log.Error(e); }
            if (png == null) { await Message(await WeatherText()); return; }
            var tips = WeatherService.Advice(w).Take(3).Select(a => H(T(a))).ToList();
            if (WeatherService.Nowcast(w) is { } soon) tips.Insert(0, "☔ " + H(soon));
            var cap = $"{WeatherService.Describe(w.Code).Icon} <b>{H(w.City)} · {Wx.T(w.Temp)}</b>" + (tips.Count > 0 ? "\n" + string.Join("\n", tips) : "");
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "weather.png", cap,
                K(Row(days ? B("🖼 По часам", "n9:wh") : B("🗓 На неделю", "n9:wd"), B("🌦 Подробно", "nav:weather"))));
        }

        async Task MusicPhoto(int days)
        {
            await Action("upload_photo");
            var t = await Ui(() => TrackBook.I.Total(days));
            if (t.Seconds < 60) { await Message("🎧 За это время музыки почти не было. Включи что-нибудь — остров запомнит исполнителей, песни и любимый час", K(Row(B("🎵 Музыка", "nav:music")))); return; }
            string period = days == 1 ? T("Сегодня") : $"{T("Последние дни")}: {days}";
            var png = await Task.Run(() => PhotoCard.Music(t, period));
            var cap = $"🎧 <b>{T("Моя музыка")}</b> · {H(period)}" + (t.Artists.Count > 0 ? $"\n{T("Чаще всего")}: {H(t.Artists[0].Name)}" : "");
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "music.png", cap, K(Row(B("7", "n9:r7"), B("30", "n9:r30"), B("🎵 Музыка", "nav:music"))));
        }

        static StylePreset PickTheme(string arg) =>
            int.TryParse(arg, out var n) ? (n > 0 && n <= Presets.All.Length ? Presets.All[n - 1] : null) : Presets.All.FirstOrDefault(p => Near(arg, p.Key, p.Name));

        async Task ThemesPhoto()
        {
            await Action("upload_photo");
            var png = await Task.Run(() => PhotoCard.Themes(Presets.All, Store.Settings.Preset));
            var rows = Grid(Presets.All.Select((p, i) => B((i + 1).ToString(), "n9:t." + (i + 1))), 8).ToList();
            rows.Add(Row(B("🏝 Остров", "nav:look")));
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "themes.png", $"🎨 <b>{T("Темы острова")}</b>\n{T("Нажми номер — тема сменится сразу")}", K(rows.ToArray()));
        }

        async Task<bool> PalettePhoto()
        {
            var m = MediaService.I;
            var made = await Ui(() =>
            {
                if (m.Art == null) return null;
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(m.Art));
                using var ms = new System.IO.MemoryStream();
                enc.Save(ms);
                return ms.ToArray();
            });
            if (made == null) return false;
            var (png, hex) = await Task.Run(() =>
            {
                using var src = new System.Drawing.Bitmap(new System.IO.MemoryStream(made));
                var c = PhotoCard.Colors(src);
                return (PhotoCard.Palette(src, c), c.Select(x => $"#{x.R:X2}{x.G:X2}{x.B:X2}").ToList());
            });
            await Upload("sendPhoto", "photo", Bytes(png, "image/png"), "palette.png", $"🎨 <b>{H(m.Title)}</b> — {H(m.Artist)}\n" + string.Join(" · ", hex.Select(x => $"<code>{x}</code>")), K(Row(B("🎵 Музыка", "nav:music"))));
            return true;
        }

        async Task<(string, object)> FindSong(string words)
        {
            await Action("typing");
            List<LyricsService.SongHit> hits;
            try { hits = await LyricsService.FindByWords(Cut(words, 160)); }
            catch (Exception e) { return ($"🔎 {T("Поиск песен не ответил")}: {H(Integrations.Reason(e))}", null); }
            if (hits == null || hits.Count == 0) return ("🔎 Не нашёл такую песню. Попробуй другую строчку — пять-шесть слов подряд", K(Row(B("🔎 Ещё раз", "n9:findsong"))));
            var sb = new StringBuilder($"🔎 <b>{T("Похоже на это")}</b>\n");
            int i = 0;
            foreach (var h in hits.Take(6))
                sb.Append($"\n{++i}. <b>{H(h.Title)}</b> — {H(h.Artist)}{(string.IsNullOrEmpty(h.Year) ? "" : " · " + H(h.Year))}" + (string.IsNullOrWhiteSpace(h.Line) ? "" : $"\n<i>{H(Cut(h.Line, 70))}</i>"));
            return (sb.ToString(), K(Row(B("🔎 Ещё песня", "n9:findsong"), B("🎵 Музыка", "nav:music"))));
        }

        // ------------------------------------------------------------------
        //  Поиск команд и опечатки
        // ------------------------------------------------------------------

        /// <summary>Команды, которые работают давно, но в меню Telegram не помещаются.</summary>
        static readonly (string Cmd, string Desc)[] Untold =
        {
            ("disk", "Место на дисках"), ("battery", "Заряд и износ батареи"), ("wifi", "Сигнал и скорость Wi-Fi"), ("ping", "Задержка до сайтов"), ("uptime", "Сколько ПК включён"),
            ("mute", "Выключить или вернуть звук"), ("mic", "Микрофон вкл/выкл"), ("mixer", "Громкость каждой программы"), ("eq", "Эквалайзер"), ("lyrics", "Текст песни"),
            ("theme", "Светлая или тёмная тема Windows"), ("mouse", "Мышь с телефона"), ("ls", "Содержимое папки"), ("sleep", "Усыпить ПК"), ("hibernate", "Гибернация"),
            ("restart", "Перезагрузить ПК"), ("shutdown", "Выключить ПК"), ("logoff", "Выйти из Windows"), ("cancel", "Отменить выключение"), ("kill", "Закрыть программу: /kill имя"),
            ("open", "Открыть программу: /open notepad"), ("brightness", "Яркость: /brightness 70"), ("dns", "Сбросить кэш DNS"), ("ram", "Освободить память"),
        };

        static (string Cmd, string Desc)[] _allCommands;
        static (string Cmd, string Desc)[] AllCommands => _allCommands ??= Commands.Concat(Commands2).Concat(Commands3).Concat(Commands4).Concat(Commands5)
            .Concat(Commands6).Concat(Commands7).Concat(Commands8).Concat(Commands9).Concat(Untold).DistinctBy(c => c.Cmd).ToArray();

        (string, object) FindCommand(string words)
        {
            var parts = words.ToLowerInvariant().Split(new[] { ' ', ',', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 5 ? w[..5] : w).ToArray();
            var hits = AllCommands.Select(c => (c, n: parts.Count(p => c.Cmd.StartsWith(p) || c.Desc.Contains(p, StringComparison.OrdinalIgnoreCase) || T(c.Desc).Contains(p, StringComparison.OrdinalIgnoreCase))))
                .Where(x => x.n > 0).OrderByDescending(x => x.n).Take(14).Select(x => x.c).ToList();
            if (hits.Count == 0) return ("🔎 Такой команды не нашлось. Попробуй другое слово или открой пульт", K(Row(B("🔎 Ещё раз", "n9:cmds"), B("🎛 Пульт", "nav:main"))));
            return ($"🔎 <b>{T("Подходящие команды")}</b>\n" + string.Join("\n", hits.Select(c => $"/{c.Cmd} — {H(T(c.Desc))}")), K(Row(B("🔎 Ещё раз", "n9:cmds"), B("🎛 Пульт", "nav:main"))));
        }

        /// <summary>Ответ на незнакомую команду: ближайшие по написанию.</summary>
        static (string, object) Unknown(string cmd)
        {
            cmd = Cut(cmd, 30);
            var near = AllCommands.Select(c => (c.Cmd, c.Desc, d: c.Cmd.StartsWith(cmd) || cmd.Length > 3 && cmd.StartsWith(c.Cmd) ? 1 : Typos(cmd, c.Cmd)))
                .Where(x => x.d <= Math.Max(1, cmd.Length / 3)).OrderBy(x => x.d).Take(4).ToList();
            return ("Не знаю такой команды" + (near.Count > 0 ? $"\n{T("Возможно")}:\n" + string.Join("\n", near.Select(x => $"/{x.Cmd} — {H(T(x.Desc))}")) : ""),
                K(Row(B("🔎 Найти команду", "n9:cmds"), B("🎛 Пульт", "nav:main"))));
        }

        /// <summary>Сколько правок отделяет одно слово от другого.</summary>
        internal static int Typos(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diag = row[0]; row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int up = row[j];
                    row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diag + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diag = up;
                }
            }
            return row[b.Length];
        }

        // ------------------------------------------------------------------
        //  Порядок при быстрых нажатиях
        // ------------------------------------------------------------------

        static long _pressN;
        static readonly AsyncLocal<long> _press = new();
        static readonly ConcurrentDictionary<long, long> _lastPress = new();     // сообщение → последний переход по меню в нём
        static readonly ConcurrentDictionary<string, long> _running = new();     // кнопка → когда начала работать

        /// <summary>Пока грузился этот экран, в том же сообщении уже открыли другой — старый не показываем.</summary>
        static bool Outdated(long msgId) => _press.Value != 0 && _lastPress.TryGetValue(msgId, out var last) && last > _press.Value;

        /// <summary>
        /// Нажатие кнопки. Долгое дело (снимок, скорость сети, диагностика) сразу получает отклик, а его итог приходит сообщением:
        /// Telegram принимает ответ на нажатие считаные секунды. Повторное нажатие, пока дело идёт, второй раз его не запускает.
        /// </summary>
        async Task Pressed(string queryId, string data, long msgId)
        {
            async Task Say(string text)
            {
                text = T(text ?? "");
                try { await Call("answerCallbackQuery", new { callback_query_id = queryId, text = Cut(text, 190), show_alert = text.Length > 70 }); } catch { }
            }
            var key = msgId + "|" + data;
            long now = Environment.TickCount64;
            if (_running.TryGetValue(key, out var since) && now - since is > 700 and < 60000) { await Say("⏳ Уже делаю"); return; }
            _running[key] = now;
            if (data?.StartsWith("nav:", StringComparison.Ordinal) == true)
            {
                _press.Value = Interlocked.Increment(ref _pressN);
                if (_lastPress.Count > 500) _lastPress.Clear();
                _lastPress[msgId] = _press.Value;
            }
            try
            {
                var work = Callback(data, msgId);
                bool slow = await Task.WhenAny(work, Task.Delay(5000)) != work;
                if (slow) await Say("⏳ Делаю, нужно немного времени");
                string answer;
                try { answer = await work; }
                catch (Exception e) { answer = "⚠️ " + Cut(e.Message, 180); Log.Info("telegram button: " + e.Message); }
                if (!slow) await Say(answer);
                else if (answer?.Length > 3) try { await Message(H(T(answer)), silent: true, translate: false); } catch (Exception e) { Log.Info("telegram button: " + e.Message); }
            }
            finally { _running.TryRemove(key, out _); }
        }
    }
}
