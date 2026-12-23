using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Рефлексы Slipstream: простые просьбы выполняются по первым словам, без ИИ и без интернета, — пока человек ещё договаривает.
    /// Всё, что сложнее или с «там», «этот», «его», уходит модели: ей видно экран.
    /// </summary>
    public static partial class Reflex
    {
        /// <param name="Whole">Команда закончена сама по себе («громче»); иначе хвост ещё может дописываться («открой…»).</param>
        /// <param name="Words">Сколько слов фразы она заняла.</param>
        public sealed record Act(string Tool, JsonObject Args, string Label, bool Whole, int Words, string Undo = null);

        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Filler = new(@"^(?:(?:слушай|слухай|ну|так|э+|а|и|і|та|й|пожалуйста|будь ласка|будь добра?|давай(?:те|-ка)?|можешь|можете|можно|можеш|можна|сделай так|я хочу(?: чтобы ты)?|хочу(?: чтобы ты)?|я хотел бы|мне надо|мне нужно|мені треба|мені потрібно|помоги(?: мне)?|быстренько|быстро|сейчас|теперь|короче|кстати|значит|типа|вот|алло|эй|can you|could you|will you|would you|i want(?: you)? to|just|окей|ok|okay|please|hey|потом|затем|потім|далі|дальше|then|and|ещё|еще|ще|слипстрим|сліпстрім|slipstream|остров|острівець)\s+)+", I);
        /// <summary>Конец команды с хвостом: дальше началась следующая.</summary>
        static readonly Regex Cut = new(@"\s+(?:а потом|а затем|потом|затем|потім|після цього|после этого|и потом|і потім|then|and then)\s+", I);
        static readonly Regex CutAnd = new(@"\s+(?:и|і|та|а|and)\s+(?=(?:откр|відкр|включ|увімк|вимк|выключ|закр|найд|знайд|напиш|напеч|нажм|натисн|тисн|сдела|зроб|пост|прокр|прогор|сверн|згорн|перекл|перемк|скажи|запиш|запуст|open|close|play|find|type|click|press|turn|set|search)|(?:громче|тише|пауз|голосн|тихіш))", I);
        static readonly Regex Points = new(@"(?:^|\s)(?:там|тут|здесь|туда|сюди|туди|это|этот|эту|эти|этой|это́|цей|цю|це|ці|его|её|ее|их|його|її|їх|первый|первую|второй|вторую|последний|перший|першу|другу|останній|this|that|there|here|it|them|first|second|last)(?:\s|$)", I);

        static readonly (Regex R, string Tool, string Args, string Label, string Undo)[] Whole =
        {
            Q(@"(?:сделай\s+|зроби\s+)?(?:по)?громче|голосніше|погромче|louder|volume up|прибавь(?: громкость| звук)?|додай звук", "set_volume", "+10", "Громче", "vol"),
            Q(@"(?:сделай\s+|зроби\s+)?(?:по)?тише|тихіше|потише|quieter|volume down|убавь(?: громкость| звук)?|зменш звук", "set_volume", "-10", "Тише", "vol"),
            Q(@"(?:выключи|вимкни|убери|mute)\s*(?:звук|the sound|sound)?|без звука|без звуку", "set_volume", "{\"mute\":true}", "Без звука", "unmute"),
            Q(@"(?:включи|увімкни|верни|поверни)\s+звук|unmute", "set_volume", "{\"mute\":false}", "Звук включён", null),
            Q(@"(?:поставь\s+(?:на\s+)?|постав\s+(?:на\s+)?|сделай\s+)?пауз[ау]|на паузу|(?:поставь|постав)\s+(?:музыку|музику|песню|пісню|видео|відео|трек)\s+на\s+паузу|останови (?:музыку|видео|песню)|зупини (?:музику|відео|пісню)|pause", "media_control", "{\"action\":\"pause\"}", "Пауза", "play"),
            Q(@"(?:включи|вруби|увімкни|продолжи|продовж|play)\s*(?:музыку|музику|видео|відео|песню|пісню|music|the music)?|запусти\s+(?:музыку|музику|видео|відео|песню|пісню)", "media_control", "{\"action\":\"play\"}", "Играет", "pause"),
            Q(@"следующ(?:ая|ую|ий)(?: песн[яю]| трек)?|наступн(?:а|у|ий)(?: пісн[яю]| трек)?|дальше песню|next(?: song| track)?", "media_control", "{\"action\":\"next\"}", "Следующая", "prev"),
            Q(@"предыдущ(?:ая|ую|ий)(?: песн[яю]| трек)?|попередн(?:я|ю|ій)(?: пісн[яю]| трек)?|previous(?: song| track)?", "media_control", "{\"action\":\"prev\"}", "Предыдущая", "next"),
            Q(@"(?:прокрути|листай|промотай|прогорни|гортай|scroll)?\s*(?:вниз|ниже|нижче|down)", "screen_scroll", "{\"direction\":\"down\",\"steps\":6}", "Вниз", null),
            Q(@"(?:прокрути|листай|промотай|прогорни|гортай|scroll)?\s*(?:вверх|выше|вище|вгору|нагору|up)", "screen_scroll", "{\"direction\":\"up\",\"steps\":6}", "Вверх", null),
            Q(@"(?:в|на|до)\s+(?:самый\s+)?(?:конец|низ|кінець)(?: страницы| сторінки)?|to the bottom", "screen_scroll", "{\"direction\":\"bottom\"}", "В конец", null),
            Q(@"(?:в|на|до)\s+(?:самое\s+)?(?:начало|верх|початок)(?: страницы| сторінки)?|to the top", "screen_scroll", "{\"direction\":\"top\"}", "В начало", null),
            Q(@"(?:вернись\s+|вернуться\s+|повернись\s+|go\s+)?(?:назад|back)", "screen_keys", "{\"keys\":\"alt+left\"}", "Назад", null),
            Q(@"(?:обнови|онови|перезагрузи|refresh|reload)(?:\s+(?:страницу|сторінку|page|the page))?", "screen_keys", "{\"keys\":\"f5\"}", "Обновляю", null),
            Q(@"(?:открой\s+|відкрий\s+|open\s+(?:a\s+)?)?(?:нов[а-яі]{1,3}\s+вкладк[а-яі]|new tab)", "screen_keys", "{\"keys\":\"ctrl+t\"}", "Новая вкладка", null),
            Q(@"(?:закрой|закрий|close)\s+(?:вкладку|the tab|tab)", "screen_keys", "{\"keys\":\"ctrl+w\"}", "Вкладка закрыта", null),
            Q(@"(?:верни|открой)\s+(?:закрытую\s+)?вкладку|поверни вкладку|reopen tab", "screen_keys", "{\"keys\":\"ctrl+shift+t\"}", "Вкладка вернулась", null),
            Q(@"(?:скопируй|копировать|скопіюй|copy)(?:\s+(?:это|его|выделенное|це|виділене|this|that|it)(?!\p{L}))?", "screen_keys", "{\"keys\":\"ctrl+c\"}", "Скопировано", null),
            Q(@"(?:вставь|вставить|встав|paste)", "screen_keys", "{\"keys\":\"ctrl+v\"}", "Вставлено", "ctrl+z"),
            Q(@"(?:выдели|виділи|select)\s+(?:всё|все|all)", "screen_keys", "{\"keys\":\"ctrl+a\"}", "Выделено", null),
            Q(@"(?:сохрани|збережи|save)(?:\s+(?:файл|документ|file))?", "screen_keys", "{\"keys\":\"ctrl+s\"}", "Сохраняю", null),
            Q(@"(?:сверни|згорни|minimize)(?!\s+(?:вс|all))(?:\s+(?:окно|вікно|window))?", "window_do", "{\"action\":\"min\"}", "Свёрнуто", null),
            Q(@"(?:разверни|розгорни|maximize)(?:\s+(?:окно|вікно|window))?(?:\s+на весь [эе]кран)?|на весь [эе]кран", "window_do", "{\"action\":\"max\"}", "Развёрнуто", null),
            Q(@"(?:окно|вікно)\s+(?:влево|вліво|слева|ліворуч)", "window_do", "{\"action\":\"left\"}", "Окно слева", null),
            Q(@"(?:окно|вікно)\s+(?:вправо|справа|праворуч)", "window_do", "{\"action\":\"right\"}", "Окно справа", null),
            Q(@"(?:закрой|закрий|close)\s+(?:окно|вікно|программу|програму|window)", "window_do", "{\"action\":\"close\"}", "Закрываю", null),
            Q(@"(?:покажи|show)\s+(?:рабочий стол|робочий стіл|desktop)|сверни все(?: окна)?|згорни всі(?: вікна)?", "screen_keys", "{\"keys\":\"win+d\"}", "Рабочий стол", null),
        };
        static (Regex, string, string, string, string) Q(string rx, string tool, string args, string label, string undo) => (new Regex("^(?:" + rx + @")(?=\s|$)", I), tool, args, label, undo);

        /// <summary>Сайты, которые просят открыть голосом.</summary>
        static readonly (string Names, string Url)[] Sites =
        {
            ("ютуб youtube", "https://www.youtube.com"), ("гугл google", "https://www.google.com"), ("почту пошту gmail гмейл", "https://mail.google.com"), ("гугл диск google drive", "https://drive.google.com"), ("гугл карты google maps карты", "https://maps.google.com"),
            ("гугл документы google docs", "https://docs.google.com"), ("переводчик перекладач google translate", "https://translate.google.com"), ("чат джипити chatgpt чатгпт", "https://chatgpt.com"), ("клод claude", "https://claude.ai"), ("гитхаб github", "https://github.com"),
            ("инстаграм instagram", "https://www.instagram.com"), ("тикток tiktok тік ток", "https://www.tiktok.com"), ("твич twitch", "https://www.twitch.tv"), ("фейсбук facebook", "https://www.facebook.com"), ("твиттер икс twitter", "https://x.com"), ("реддит reddit", "https://www.reddit.com"),
            ("википедию вікіпедію wikipedia", "https://www.wikipedia.org"), ("нетфликс netflix", "https://www.netflix.com"), ("ютуб музыку youtube music", "https://music.youtube.com"), ("саундклауд soundcloud", "https://soundcloud.com"), ("пинтерест pinterest", "https://www.pinterest.com"),
            ("телеграм телеграмм telegram", "https://web.telegram.org"), ("ватсап whatsapp", "https://web.whatsapp.com"), ("розетку rozetka", "https://rozetka.com.ua"), ("олх olx", "https://www.olx.ua"),
        };
        static readonly string[] SiteNames = Sites.Select(s => s.Names).ToArray();
        /// <summary>Адрес известного сайта по названию: «ютуб», «YouTube».</summary>
        internal static string SiteOf(string name) => name.Trim().Length < 2 ? null : Rust.Best(name.Trim(), SiteNames, 0.72f) is >= 0 and var i ? Sites[i].Url : null;

        /// <summary>«Обновить страницу» — та же просьба, что «обнови страницу».</summary>
        static readonly Dictionary<string, string> Asked = ("обновить обнови|закрыть закрой|открыть открой|свернуть сверни|развернуть разверни|скопировать скопируй|вставить вставь|сохранить сохрани|" +
            "сделать сделай|включить включи|выключить выключи|поставить поставь|найти найди|нажать нажми|прокрутить прокрути|листать листай|показать покажи|выделить выдели|напечатать напечатай|запустить запусти|" +
            "вернуть верни|убрать убери|убавить убавь|прибавить прибавь|продолжить продолжи|остановить останови|загуглить загугли|переключиться переключись|перейти перейди|" +
            "оновити онови|закрити закрий|відкрити відкрий|згорнути згорни|розгорнути розгорни|скопіювати скопіюй|вставити встав|зберегти збережи|зробити зроби|увімкнути увімкни|вимкнути вимкни|" +
            "откроем открой|включим включи|сделаем сделай|зайдем зайди|зайдём зайди|найдем найди|найдём найди|закроем закрой|запустим запусти|послушаем включи|посмотрим открой|поищем найди|відкриємо відкрий|увімкнемо увімкни|зробимо зроби|" +
            "поставити постав|знайти знайди|натиснути натисни|прогорнути прогорни|показати покажи|виділити виділи|надрукувати надрукуй|запустити запусти|повернути поверни|зупинити зупини|продовжити продовж")
            .Split('|').Select(p => p.Split(' ')).ToDictionary(p => p[0], p => p[1]);

        static string[] Split(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        static int Count(string s) => Split(s).Length;
        static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json);

        /// <summary>Числа словами: распознаватель на ПК цифр не пишет.</summary>
        internal static double? Number(string s)
        {
            s = Regex.Replace(s, @"\bпів години\b", "полчаса", I);
            var m = Regex.Match(s, @"\d+(?:[.,]\d+)?");
            if (m.Success) return double.Parse(m.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            double sum = 0; bool any = false;
            foreach (var w in Split(s.ToLowerInvariant()))
            {
                double? v = Digits.FirstOrDefault(d => d.Forms.Contains(w)) is { Forms: not null } hit ? hit.Value : null;
                if (v is { } x) { sum += x; any = true; } else if (any) break;
            }
            return any ? sum : null;
        }
        static readonly (string[] Forms, double Value)[] Digits = new (string, double)[]
        {
            ("полчаса півгодини", 30), ("ноль нуль zero", 0), ("один одну одна одно one", 1), ("два две дві two", 2), ("три three", 3), ("четыре чотири four", 4), ("пять п'ять five", 5), ("шесть шість six", 6), ("семь сім seven", 7), ("восемь вісім eight", 8), ("девять дев'ять nine", 9),
            ("десять ten", 10), ("одиннадцать одинадцять", 11), ("двенадцать дванадцять", 12), ("тринадцать тринадцять", 13), ("четырнадцать чотирнадцять", 14), ("пятнадцать п'ятнадцять fifteen", 15), ("шестнадцать шістнадцять", 16), ("семнадцать сімнадцять", 17), ("восемнадцать вісімнадцять", 18), ("девятнадцать дев'ятнадцять", 19),
            ("двадцать двадцять twenty", 20), ("тридцать тридцять thirty", 30), ("сорок forty", 40), ("пятьдесят п'ятдесят fifty", 50), ("шестьдесят шістдесят sixty", 60), ("семьдесят сімдесят", 70), ("восемьдесят вісімдесят", 80), ("девяносто дев'яносто", 90), ("сто hundred", 100), ("половину половина half", 50),
        }.Select(x => (x.Item1.Split(' '), x.Item2)).ToArray();

        /// <summary>Первая команда в словах. null — это не рефлекс: дослушать и отдать модели.</summary>
        public static Act Parse(string words, IReadOnlyList<AppIndex.App> apps, bool final)
        {
            words = Clean(words);
            var lead = Filler.Match(words + " ");
            var s = lead.Success ? (words + " ")[lead.Length..].Trim() : words;
            int skip = Count(words) - Count(s);
            if (s == "") return null;
            // распознаватель часто слышит «обновить» вместо «обнови»
            var head = Split(s)[0];
            if (Asked.TryGetValue(head, out var told)) s = told + s[head.Length..];

            // громкость числом: «громкость 30», «сделай звук на сорок процентов»
            if (Regex.Match(s, @"^(?:(?:сделай|зроби|поставь|постав|set)\s+)?(?:громкость|звук|гучність|volume)\s+(?:на\s+|to\s+)?(?<n>.+)$", I) is { Success: true } vol && Number(vol.Groups["n"].Value) is { } pct)
            {
                var (body, _) = Tail(vol.Groups["n"].Value, true);
                // «звук тридцать включи музыку»: число кончилось — дальше уже другая просьба
                var own = Split(body).TakeWhile((w, i) => i == 0 || Number(w) != null || Regex.IsMatch(w, @"^(?:%|процент\p{L}*|відсотк\p{L}*|percent)$", I)).ToList(); if (own.Count < Split(body).Length) body = string.Join(' ', own);
                return new("set_volume", new JsonObject { ["percent"] = Math.Clamp(pct, 0, 100) }, $"Громкость {Math.Clamp(pct, 0, 100):0}%", final || body != vol.Groups["n"].Value, skip + Count(s[..vol.Groups["n"].Index]) + Count(body), "vol");
            }
            foreach (var (rx, tool, args, label, undo) in Whole)
                if (rx.Match(s) is { Success: true, Length: > 0 } m)
                {
                    var rest = s[m.Length..].Trim();
                    // «включи» — ещё не команда, «включи свет в комнате» — не про музыку: дальше должно начаться новое дело
                    if (tool == "media_control" && Count(m.Value) == 1 && !final && rest == "" && Regex.IsMatch(m.Value, "^(включи|вруби|запусти|увімкни|play|продолжи|продовж)$", I)) return null;
                    // «выключи…», «верни…» без продолжения — человек ещё не договорил
                    if (rest == "" && !final && Regex.IsMatch(m.Value.Trim(), @"^(выключи|вимкни|убери|верни|поверни|mute|в|на)$", I)) return null;
                    if (rest != "" && Regex.IsMatch(m.Value.Trim(), @"^(включи|вруби|запусти|увімкни|play|выключи|вимкни|убери|верни|поверни|скопируй|скопіюй|copy|вставь|встав|назад|up|down|сохрани|збережи|save|обнови|онови)$", I) && !Starts(rest)) break;
                    // «разверни… на весь экран»: одно слово ждёт четверть секунды, начатый хвост — конца
                    bool bare = tool == "window_do" && Count(m.Value) == 1 && !final;
                    if (bare && rest != "" && ("на весь экран".StartsWith(rest, StringComparison.Ordinal) || "на весь екран".StartsWith(rest, StringComparison.Ordinal))) return null;
                    if (Points.IsMatch(rest) && !Starts(rest)) break;
                    JsonObject a = args[0] == '{' ? O(args) : new JsonObject { ["percent"] = Math.Clamp(Math.Round(AudioService.I.Volume * 100) + int.Parse(args), 0, 100) };
                    return new(tool, a, label, !bare || rest != "", skip + Count(m.Value), undo);
                }

            Match V(string rx) => Regex.Match(s, "^(?:" + rx + @")\s+(?<x>.+)$", I);
            // открыть программу или сайт
            Act Open(string x, int before)
            {
                (x, bool more) = Tail(x, true);
                int w = before + Count(x);
                x = Regex.Replace(x, @"^(?:(?:мне|мені|пожалуйста|будь ласка|программу|програму|приложение|застосунок|сайт|the)\s+)+", "", I);
                x = Regex.Replace(x, @"\s+(?:пожалуйста|плиз|будь ласка|please|быстро|быстренько|сейчас|зараз|now)$", "", I);
                if (x == "" || Points.IsMatch(x) || Count(x) > 4) return null;
                int app = Rust.Best(x, apps.Select(p => p.Name).ToList(), 0.72f), site = Rust.Best(x, SiteNames, 0.72f);
                if (site >= 0 && app >= 0 && Rust.Seek(x, new[] { SiteNames[site], apps[app].Name }) is var two && two[0] > two[1] + 0.05f) app = -1;
                if (app >= 0) return new("app_open", new JsonObject { ["name"] = apps[app].Name }, "Открываю " + apps[app].Name, more, w);
                if (site >= 0) return new("open", new JsonObject { ["target"] = Sites[site].Url }, "Открываю " + new Uri(Sites[site].Url).Host.Replace("www.", ""), more, w);
                return null;
            }
            if (V("открой|открывай|открыть|запусти|запускай|включи|вруби|відкрий|увімкни|open|launch|start") is { Success: true } open) return Open(open.Groups["x"].Value, skip + Count(s[..open.Groups["x"].Index]));
            // «зайди на ютуб», «мне нужен телеграм», «хочу в гугл документы»: только если такая программа или сайт есть
            if (V("зайди (?:на|в|у)|зайди|зайти (?:на|в|у)|заходи (?:на|в)|перейти (?:на|в)|покажи|дай|мне нужен|мне нужна|мне нужно|нужен|нужна|мені потрібен|мені потрібна|потрібен|потрібна|на|в|у|go to|show me|i need") is { Success: true } want
                && Open(want.Groups["x"].Value, skip + Count(s[..want.Groups["x"].Index])) is { } there) return there;
            // переключиться на окно
            if (V("переключись на|переключи на|перейди в|перейди на|перемкнись на|перемкни на|switch to") is { Success: true } sw)
            {
                var (x, more) = Tail(sw.Groups["x"].Value, true);
                if (Points.IsMatch(x)) return null;
                var all = PcControl.ListWindows();
                int i = Rust.Best(x, all.Select(p => p.Title + " " + p.Process).ToList(), 0.6f);
                if (i < 0) return Open(sw.Groups["x"].Value, skip + Count(s[..sw.Groups["x"].Index]));
                return new("focus_window", new JsonObject { ["title"] = all[i].Title }, "Окно: " + Short(all[i].Title), more, skip + Count(s[..sw.Groups["x"].Index]) + Count(x));
            }
            // поиск: всё до «потом» — запрос
            if (V("загугли|погугли|найди в интернете|поищи в интернете|знайди в інтернеті|пошукай в інтернеті|найди в гугле|google|search for|search the web for") is { Success: true } find)
            {
                var (x, more) = Tail(find.Groups["x"].Value, false);
                return new("browser_open", new JsonObject { ["target"] = x }, "Ищу: " + Short(x), more, skip + Count(s[..find.Groups["x"].Index]) + Count(x));
            }
            // напечатать
            if (V("напечатай|напиши текст|введи|впиши|надрукуй|введи текст|type") is { Success: true } type)
            {
                var (x, more) = Tail(type.Groups["x"].Value, false);
                if (Regex.IsMatch(x, @"(?:^|\s)(?:в|во|у|in|into)\s+(?:поле|строк|рядок|пол|чат|the)", I)) return null;   // куда именно — решит модель
                return new("screen_type", new JsonObject { ["text"] = x }, "Печатаю: " + Short(x), more, skip + Count(s[..type.Groups["x"].Index]) + Count(x), "ctrl+z");
            }
            // нажать на то, что видно
            if (V("нажми на|нажми|жми на|жми|тисни на|тисни|натисни на|натисни|кликни на|кликни|клікни на|клікни|click on|click|press") is { Success: true } click)
            {
                var (x, more) = Tail(click.Groups["x"].Value, true);
                if (Points.IsMatch(x) || Count(x) > 6) return null;
                if (Regex.IsMatch(x, "^(энтер|ентер|enter|ввод)$", I)) return new("screen_keys", O("{\"keys\":\"enter\"}"), "Enter", true, skip + Count(s));
                if (Regex.IsMatch(x, "^(эскейп|escape|esc)$", I)) return new("screen_keys", O("{\"keys\":\"esc\"}"), "Esc", true, skip + Count(s));
                return new("screen_click", new JsonObject { ["name"] = x }, "Нажимаю «" + Short(x) + "»", more, skip + Count(s[..click.Groups["x"].Index]) + Count(x));
            }
            // таймер и заметка
            if (Regex.Match(s, @"^(?:поставь|постав|засеки|заведи|set)\s+(?:a\s+)?(?:таймер|timer)\s+(?:на\s+|for\s+)?(?<x>.+)$", I) is { Success: true } timer && Number(timer.Groups["x"].Value) is { } n)
            {
                var (x, more) = Tail(timer.Groups["x"].Value, true);
                double min = Regex.IsMatch(x, "час|годин|hour", I) && !Regex.IsMatch(x, "полчаса|пів ?години", I) ? n * 60 : Regex.IsMatch(x, "секунд|second", I) ? n / 60 : n;
                bool unit = Regex.IsMatch(x, "мин|хв|час|годин|сек|min|hour|sec", I);
                return !unit && !final ? null : new("timer_start", new JsonObject { ["minutes"] = min }, $"Таймер {min:0.#} мин", more || unit, skip + Count(s[..timer.Groups["x"].Index]) + Count(x));
            }
            if (V("запиши заметку|запиши нотатку|создай заметку|створи нотатку|take a note|note") is { Success: true } note)
            {
                var (x, more) = Tail(note.Groups["x"].Value, false);
                return new("note_add", new JsonObject { ["text"] = x }, "Заметка: " + Short(x), more, skip + Count(s[..note.Groups["x"].Index]) + Count(x));
            }
            return null;
        }

        static bool Starts(string rest) => CutAnd.IsMatch(" и " + Filler.Replace(rest + " ", "").Trim() + " ") || Cut.IsMatch(" " + rest + " ") || Regex.IsMatch(rest, @"^(и|і|та|а|потом|затем|потім|then|and)(\s|$)", I);
        static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;

        /// <summary>Хвост команды и закончен ли он: дальше уже началось другое дело.</summary>
        static (string Body, bool Ended) Tail(string x, bool and)
        {
            var m = Cut.Match(x);
            var n = and ? CutAnd.Match(x) : Match.Empty;
            int at = Math.Min(m.Success ? m.Index : int.MaxValue, n.Success ? n.Index : int.MaxValue);
            return at == int.MaxValue ? (x.Trim(), false) : (x[..at].Trim(), true);
        }

        public static bool Yes(string s) => Regex.IsMatch(s.Trim(), @"^(?:да|ага|угу|давай|можно|можна|так|конечно|звісно|разрешаю|дозволяю|окей|ок|отправляй|надсилай|yes|yeah|sure|ok|okay|go ahead|do it)(?:\s|$)", I);
        public static bool No(string s) => Regex.IsMatch(s.Trim(), @"^(?:нет|не надо|не нужно|нельзя|ні|не треба|отмена|скасуй|no|nope|don't|cancel)(?:\s|$)", I);
        public static bool Stop(string s) => Regex.IsMatch(s.Trim(), @"(?:^|\s)(?:стоп|хватит|остановись|перестань|замолчи|помолчи|досить|зупинись|замовкни|stop|enough|shut up)$", I);
        public static bool Off(string s) => Regex.IsMatch(s.Trim(), @"^(?:выключись|отключись|не слушай|больше не слушай|вимкнись|не слухай|stop listening|turn off)$", I);
        public static bool Undo(string s) => Regex.IsMatch(s.Trim(), @"^(?:отмени|отменить|верни как было|верни обратно|скасуй|поверни як було|undo)(?:\s+(?:это|последнее|це|останнє|that|it))?$", I);
        /// <summary>«запомни это как утро» → утро; «запусти сценарий утро» → утро.</summary>
        public static string SaveAs(string s) => Regex.Match(s.Trim(), @"^(?:запомни|запам'ятай|запамятай|сохрани|збережи|remember|save)\s+(?:это|эти действия|це|ці дії|this|that)\s+(?:как|як|as)\s+(.+)$", I) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
        public static string Routine(string s) => Regex.Match(s.Trim(), @"^(?:запусти|сделай|выполни|зроби|виконай|run|do)\s+(?:сценарий\s+|сценарій\s+|routine\s+)?(.+)$", I) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
    }
}
