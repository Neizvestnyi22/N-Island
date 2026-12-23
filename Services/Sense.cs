using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>То, что компьютер знает точно и без нейросети: числа словами, время, проценты, простые команды.
    /// Маленькой модели это помогает не ошибиться, а процессору — не считать лишнего.</summary>
    public static class Sense
    {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // начало слова → число; падежи, порядковые и три языка сразу
        static readonly (Regex Rx, long N)[] Words = new (string, long)[]
        {
            ("ноль|нуль|нуля|ноля|zero", 0), ("один|одн[аоуи]|одного|одной|одним|одн[іи]єї|одну|перв(?:ый|ого|ом|ой)|перш(?:ий|ого|ої|ій)|one", 1), ("дв[аеі]|двух|двум|двумя|двох|двом|втор(?:ой|ого|ом)|другій|другої|two", 2),
            ("три|тр[её]х|тр[её]м|трьох|трьом|третьего|третьем|третьей|третій|третьої|three", 3), ("четыр(?:е|[её]х|[её]м)|чотири|чотирьох|четв[её]рт(?:ый|ого|ом|ой)|четверт(?:ій|ої)|four", 4),
            ("пят(?:ь|и|ью|ый|ого|ом|ой)|п'ят(?:ь|и|ій|ої)|five", 5), ("шест(?:ь|и|ью|ой|ого|ом)|шість|шести|шост(?:ій|ої)|six", 6), ("семь|семи|сім|седьм(?:ой|ого|ом)|сьом(?:ій|ої)|seven", 7), ("восемь|восьми|вісім|восьм(?:ой|ого|ом|ій|ої)|eight", 8),
            ("девят(?:ь|и|ью|ый|ого|ом|ой)|дев'ят(?:ь|и|ій|ої)|nine", 9), ("десят(?:ь|и|ью|ый|ого|ом|ой|ій|ої)|ten", 10), ("одиннадцат\\w+|одинадцят\\w+|eleven", 11), ("двенадцат\\w+|дванадцят\\w+|twelve", 12), ("тринадцат\\w+|тринадцят\\w+|thirteen", 13),
            ("четырнадцат\\w+|чотирнадцят\\w+|fourteen", 14), ("пятнадцат\\w+|п'ятнадцят\\w+|fifteen", 15), ("шестнадцат\\w+|шістнадцят\\w+|sixteen", 16), ("семнадцат\\w+|сімнадцят\\w+|seventeen", 17), ("восемнадцат\\w+|вісімнадцят\\w+|eighteen", 18),
            ("девятнадцат\\w+|дев'ятнадцят\\w+|nineteen", 19), ("двадцат\\w+|двадцят\\w+|twenty", 20), ("тридцат\\w+|тридцят\\w+|thirty", 30), ("сорок|сорока|forty", 40), ("пятьдесят|пятидесяти|п'ятдесят\\w*|fifty", 50), ("шестьдесят|шестидесяти|шістдесят\\w*|sixty", 60),
            ("семьдесят|семидесяти|сімдесят\\w*|seventy", 70), ("восемьдесят|восьмидесяти|вісімдесят\\w*|eighty", 80), ("девяносто|девяноста|дев'яност\\w+|ninety", 90), ("сто|ста", 100), ("двести|двухсот|двісті|двохсот", 200), ("триста|тр[её]хсот|трьохсот", 300),
            ("четыреста|четыр[её]хсот|чотириста|чотирьохсот", 400), ("пятьсот|пятисот|п'ятсот|п'ятисот", 500), ("шестьсот|шестисот|шістсот", 600), ("семьсот|семисот|сімсот", 700), ("восемьсот|восьмисот|вісімсот", 800), ("девятьсот|девятисот|дев'ятсот", 900),
        }.Select(x => (new Regex("^(?:" + x.Item1 + ")$", I), x.Item2)).ToArray();
        static readonly Regex Thousand = new("^(?:тысяч\\w*|тисяч\\w*|thousand)$", I), Million = new("^(?:миллион\\w*|мільйон\\w*|million)$", I), Hundred = new("^hundred$", I);

        /// <summary>«две тысячи четыреста» → «2400», «о дев'ятій» → «о 9». Остальное остаётся как было.</summary>
        public static string Digits(string text)
        {
            text = (text ?? "").Replace('ʼ', '\'').Replace('’', '\'');
            return Regex.Replace(text, @"[\p{L}']+(?:[ -]+[\p{L}']+)*", run =>
            {
                var words = Regex.Matches(run.Value, @"[\p{L}']+|[ -]+").Select(m => m.Value).ToList(); var res = new System.Text.StringBuilder();
                for (int i = 0; i < words.Count;)
                {
                    long all = 0, part = 0, step = long.MaxValue; int j = i, end = i;
                    for (; j < words.Count; j += 2)
                    {
                        var w = words[j]; long? n = null;
                        foreach (var (rx, v) in Words) if (rx.IsMatch(w)) { n = v; break; }
                        if (n is { } x) { long size = x >= 100 ? 100 : x >= 20 ? 10 : 1; if (size >= step || x is >= 10 and < 20 && step <= 10) break; part += x; step = x is >= 10 and < 20 || x == 0 ? 1 : size; }
                        else if (Hundred.IsMatch(w) && part is > 0 and < 10) { part *= 100; step = 100; }
                        else if (Thousand.IsMatch(w) && (part > 0 || j == i)) { all += Math.Max(1, part) * 1000; part = 0; step = long.MaxValue; }
                        else if (Million.IsMatch(w) && (part > 0 || j == i)) { all += Math.Max(1, part) * 1_000_000; part = 0; step = long.MaxValue; }
                        else break;
                        end = j + 1;
                    }
                    if (end > i) { res.Append((all + part).ToString(CultureInfo.InvariantCulture)); i = end; } else res.Append(words[i++]);
                }
                return res.ToString();
            });
        }

        static readonly Regex Share = new(@"(\d[\d ]*(?:[.,]\d+)?)\s*(?:%|процент\w*|відсотк\w*|percent)\s*(?:от|від|of)\s*(\d[\d ]*(?:[.,]\d+)?)", I);
        static readonly Regex Much = new(@"^(?:а |ну |и )?(?:сколько будет|скільки буде|посчитай|порахуй|вычисли|обчисли|how much is|what is|what's|calculate)\s+(.+?)[?.!]*$", I);

        /// <summary>Точный ответ на арифметику: («17% от 2400», «408»). Не арифметика — null.</summary>
        public static (string What, string Value)? Sum(string ask)
        {
            var s = Regex.Replace(Digits(Plain(ask)), @"(?<=\d)\s(?=\d{3}\b)", "").Trim(); if (Much.Match(s) is not { Success: true } m) return null;
            static double Num(string x) => double.Parse(x.Replace(" ", "").Replace(',', '.'), CultureInfo.InvariantCulture);
            if (Share.Match(m.Groups[1].Value) is { Success: true } p && p.Length == m.Groups[1].Length) return ($"{p.Groups[1].Value.Trim()}% × {p.Groups[2].Value.Trim()}", Show(Num(p.Groups[1].Value) * Num(p.Groups[2].Value) / 100));
            var e = m.Groups[1].Value.ToLowerInvariant();
            foreach (var (from, to) in new[] { (@"\b(?:плюс|plus)\b", "+"), (@"\b(?:минус|мінус|minus)\b", "-"), (@"\b(?:умножить на|помножити на|times|на)\b", "*"), (@"\b(?:разделить на|делить на|поделить на|поділити на|divided by)\b", "/") }.OrderByDescending(x => x.Item1.Length)) e = Regex.Replace(e, from, to);
            e = e.Replace('×', '*').Replace('х', '*').Replace('x', '*').Replace(':', '/').Replace('÷', '/').Trim();
            return Calc.TryEval(e) is { } v ? (e, v) : null;
        }
        static string Show(double v) => Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>Просьба без приписок о том, что сейчас на экране.</summary>
        internal static string Plain(string ask)
        {
            ask ??= ""; if (ask.IndexOf("[Экран сейчас", StringComparison.Ordinal) is > 0 and var cut) ask = ask[..cut];
            foreach (var tail in new[] { "\nТолько что сделано: ", "\n\nНа экран смотреть", "\n\nОкно посмотреть нельзя" }) if (ask.IndexOf(tail, StringComparison.Ordinal) is > 0 and var end) ask = ask[..end];
            return ask.Replace("Человек сказал: ", "").Trim();
        }

        /// <summary>Время напоминания берём из слов человека: маленькие модели путают «завтра в девять» с «через 24 минуты».</summary>
        internal static string Timed(string args, string ask, DateTime now)
        {
            if (When.Parse(Digits(Plain(ask)), now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute))) is not { At: { } at, HasTime: true, Repeat: null }) return args;
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return args; }
            if (o == null) return args;
            o.Remove("minutes"); o.Remove("at");
            if (Regex.IsMatch(ask, @"(?<!\p{L})(?:через|за|in)(?!\p{L})", I) && (at - now).TotalMinutes is > 0 and < 60 * 24 and var min) o["minutes"] = Math.Max(1, Math.Round(min));
            else o["at"] = at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return o.ToJsonString(Ai.Raw);
        }

        /// <summary>«Впиши сумму 125 и 340»: модель пишет «125 + 340», а нужно 465. Сам пример просили вписать — не трогаем.</summary>
        internal static string Summed(string args, string ask)
        {
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return args; }
            if (o?["text"] is not JsonValue v || !v.TryGetValue<string>(out var text) || Calc.TryEval(text) is not { } sum || !Regex.IsMatch(Plain(ask), @"(?<!\p{L})(?:сумм|разност|различи|произведени|посчита|порахуй|сум[аиу]|різниц|добут|sum|total|difference|product)", I)) return args;
            o["text"] = sum; return o.ToJsonString(Ai.Raw);
        }

        /// <summary>«Если холодно — напомни»: сначала посмотреть, потом решать.</summary>
        internal static bool Depends(string ask) => Regex.IsMatch(Plain(ask), @"(?<!\p{L})(?:если|якщо|коли буде|if|unless)(?!\p{L})", I);

        /// <summary>«Какие у меня дела» — это точно к помощнику, а не разговор рядом.</summary>
        internal static bool Mine(string ask) => Regex.IsMatch(Plain(ask), @"(?<!\p{L})(?:у меня|в мене|мои|мои[хм]|мої|моїх|my)(?!\p{L})", I);

        /// <summary>Просьба целиком — «покажи мой список»: ответ уже лежит в приложении.</summary>
        internal static string Lists(string ask)
        {
            var s = Regex.Replace(Plain(ask).ToLowerInvariant(), @"[.!?]+$", "").Trim();
            const string when = @"(?:\s+(?:сегодня|на сегодня|сьогодні|на сьогодні|today|сейчас|зараз))?";
            if (Regex.IsMatch(s, "^(?:покажи |а )?(?:какие у меня (?:дела|задачи)|мои (?:дела|задачи)|список (?:дел|задач|справ)|які (?:в|у) мене (?:справи|завдання)|мої (?:справи|завдання)|my (?:tasks|to-?dos?)|what are my tasks)" + when + "$", I)) return "todos_list";
            return Regex.IsMatch(s, "^(?:покажи |а )?(?:какие у меня напоминания|мои напоминания|які (?:в|у) мене нагадування|мої нагадування|my reminders|what are my reminders)" + when + "$", I) ? "reminders_list" : null;
        }

        /// <summary>«Включи…», «сделай…» — просьба к помощнику: молчать в ответ нельзя, даже если он такого не умеет.</summary>
        internal static bool Order(string ask) => Regex.IsMatch(Plain(ask), @"^(?:пожалуйста |будь ласка )?(?:включи|выключи|увімкни|вимкни|нажми|натисни|отмени|скасуй|напиши|press|сделай|зроби|открой|відкрий|найди|знайди|покажи|запиши|закрой|закрий|поставь|постав|turn|open|find|make|show|close)(?!\p{L})", I);

        /// <summary>Подсказка рядом с прочитанным: сравнение чисел маленькая модель часто путает, а мы — нет. No — условие точно не выполнено.</summary>
        internal static (string Hint, bool No) Weigh(string ask, string data)
        {
            var s = Digits(Plain(ask)); static double D(string x) => double.Parse(x.Replace('−', '-').Replace(',', '.').Replace("+", ""), CultureInfo.InvariantCulture);
            if (Depends(s) && Regex.Match(s, @"(?<up>теплее|тепліше|выше|вище|больше|більше|warmer|above|over)|(?<down>холоднее|холодніше|ниже|нижче|меньше|менше|colder|below|under)", I) is { Success: true } way
                && Regex.Match(s[way.Index..], @"^\S+\s+(?:чем |ніж |than )?(минус |мінус |minus |-)?(\d+)(?!\s*(?:час|годин|мин|хв|hour|min))", I) is { Success: true } lim && Regex.Match(data, @"""temp""\s*:\s*(-?\d+(?:\.\d+)?)|([+\-−]?\d+(?:[.,]\d+)?)\s*°") is { Success: true } now)
            {
                double have = D(now.Groups[1].Success ? now.Groups[1].Value : now.Groups[2].Value), want = D(lim.Groups[2].Value) * (lim.Groups[1].Success ? -1 : 1); bool ok = way.Groups["up"].Success ? have > want : have < want;
                return (ok ? $"[Сейчас {have:0.#}°, условие выполнено — делай.]" : $"[Сейчас {have:0.#}°, условие НЕ выполнено. Ничего не вызывай, скажи, что сейчас {have:0.#}° и делать не нужно.]", !ok);
            }
            if (Depends(s)) return ("[Сравни эти данные с условием просьбы. Условие выполнено — делай. Не выполнено — ничего больше не вызывай, так и скажи.]", false);
            if (Regex.IsMatch(s, @"дешев|дешёв|недорог|cheap", I))
            {
                var all = Regex.Split(data, @"\n|(?<=\))\s").Select(l => (Line: l.Trim(), M: Regex.Match(l, @"(\d[\d\s]*(?:[.,]\d+)?)\s*(?:грн|₴|руб|₽|\$|€|usd|eur|uah)|(?:\$|€)\s*(\d+(?:[.,]\d+)?)", I))).Where(x => x.M.Success)
                    .Select(x => (x.Line, Price: D(Regex.Replace(x.M.Groups[1].Success ? x.M.Groups[1].Value : x.M.Groups[2].Value, @"\s", "")))).Where(x => x.Price > 0).OrderBy(x => x.Price).ToList();
                if (all.Count > 1) return ($"[Самое дешёвое из найденного: {(all[0].Line.Length > 160 ? all[0].Line[..160] : all[0].Line)}. Назови его и цену.]", false);
            }
            return ("[Ответь по этим данным конкретно: названия, числа, цены.]", false);
        }

        static readonly Regex Press = new(@"^(?:пожалуйста |будь ласка )?(?:нажми|натисни|тисни|кликни|клікни|щёлкни|click|press|tap)(?:\s+(?:на|по|on))?(?:\s+(?:кнопку|вкладку|кнопці|button|the))?\s+[«""]?(.+?)[»""]?[.!]*$", I);

        /// <summary>Одно и то же действие разными словами и языками: на кнопке «Удалить», а говорят «сотри» или «видали».</summary>
        static readonly string[][] Verbs = new[]
        {
            "удали удалить сотри стереть убери видали видалити прибери delete remove erase", "открой открыть відкрий відкрити open", "измени изменить исправь зміни змінити редагуй редагувати отредактируй редактировать edit change",
            "сохрани сохранить збережи зберегти save", "закрой закрыть закрий закрити close", "позвони позвонить набери подзвони зателефонуй зателефонувати call", "найди найти знайди знайти find search поиск",
            "напечатай печать распечатай друк надрукуй роздрукуй print", "скопируй копировать скопіюй копіювати copy", "отправь отправить надішли відправ надіслати send", "добавь добавить додай додати add", "отмени отменить скасуй скасувати cancel",
            "обнови обновить онови оновити refresh reload", "вставь вставить встав вставити paste", "вырежь вырезать виріж вирізати cut", "настройки параметры налаштування settings options", "скачай скачать завантаж завантажити download", "поделись поделиться share",
            "очисти очистить очистити clear", "выбери выбрать выдели выделить вибери вибрати виділи виділити select choose", "купи купить купити придбай buy", "продай продать продати sell", "сравни сравнить порівняй порівняти compare", "подпишись подписаться підпишись підписатися subscribe", "ответь ответить відповісти reply", "войди войти увійди увійти login", "выйди выйти вийти logout", "воспроизведи воспроизвести відтвори відтворити play", "закрепи закрепить закріпи закріпити pin freeze", "покажи показать show показати", "скрой скрыть сховай сховати hide", "отсортируй сортировка відсортуй сортування sort",
        }.Select(g => g.Replace('ё', 'е').Split(' ')).ToArray();

        /// <summary>Каким словам просьбы какое дело соответствует. Только однозначное: спорное здесь хуже, чем ничего.</summary>
        static readonly (Regex Say, string[] Tools, bool Screen)[] Duties =
        {
            (new(@"^(?:напиши|впиши|введи|напечатай|вбей|надрукуй|type)\s.*(?:[«""“]|(?<!\p{L})слово\s|в поле|в ячейк|у клітинк|у поле|\bword\s)", I), new[] { "screen_type", "screen_keys" }, true),
            (new(@"^(?:сохрани|збережи|save)(?!\p{L})", I), new[] { "screen_click", "screen_keys" }, true),
            (new(@"^(?:нажми|натисни|кликни|клікни|press|click)\s", I), new[] { "screen_click", "screen_keys", "known" }, true),
            (new(@"^(?:напомни|нагадай|remind)(?!\p{L})", I), new[] { "reminder_add", "timer_start" }, false),
            (new(@"^(?:поставь|постав|запусти|set)\s+(?:a\s+)?(?:таймер|timer)", I), new[] { "timer_start", "reminder_add" }, false),
            (new(@"^(?:запиши|добавь|сохрани|додай|занеси|write|save|add)\s.*(?:в заметк|у нотатк|до нотаток|to (?:my )?notes)", I), new[] { "note_add" }, false),
            (new(@"^(?:сделай|поставь|зроби|set)\s+(?:звук|громкость|гучність|volume)", I), new[] { "set_volume" }, false),
            (new(@"^(?:включи|увімкни|выключи|вимкни|поставь на паузу|play|pause)\s+(?:музык|музик|песн|пісн|трек|music)", I), new[] { "media_control", "set_volume", "web_play", "open", "app_open" }, false),
        };

        /// <summary>Просьба по частям: «сделай звук тридцать, включи музыку и напомни через час» — три.</summary>
        internal static List<string> Parts(string ask) => Regex.Split(Regex.Replace(Plain(ask).Trim(), @"[«""“][^»""”]*[»""”]", m => m.Value.Replace(',', '\u0001').Replace(' ', '\u0002')), @"\s*[,;.]\s+(?:а\s+|и\s+|та\s+)?(?:потом\s+|затем\s+|потім\s+|далі\s+|then\s+)?|\s+(?:и|а|та|і|й|and)\s+(?:потом\s+|затем\s+|после этого\s+|потім\s+|then\s+)?|\s+(?:потом|затем|потім|then)\s+", I)
            .Select(x => x.Replace('\u0001', ',').Replace('\u0002', ' ').Trim()).Where(x => x != "").ToList();

        /// <summary>Что из просьбы осталось несделанным; пусто — всё на месте. done — удавшиеся действия.</summary>
        internal static List<string> Missing(string ask, IReadOnlyCollection<string> done, IReadOnlyDictionary<string, AiTool> tools)
        {
            var res = new List<string>(); if (Depends(ask) || Teach(Plain(ask))) return res;
            bool screen = ask.Contains("[Экран сейчас", StringComparison.Ordinal);
            foreach (var part in Parts(ask))
                foreach (var (say, need, on) in Duties)
                    if (say.IsMatch(part)) { if ((!on || screen) && need.Any(tools.ContainsKey) && !need.Any(done.Contains)) res.Add(part); break; }
            return res;
        }

        /// <summary>«Кто написал Кобзаря»: спрашивают явно у помощника, даже без вопросительного знака.</summary>
        internal static bool Question(string ask) => Regex.IsMatch(Plain(ask).Trim(), @"^(?:а\s+)?(?:кто|хто|что такое|що таке|когда|коли|где|де|какая|какой|какое|какие|яка|який|яке|які|сколько|скільки|почему|чому|зачем|навіщо|как|як|who|what|when|where|which|why|how)\s+\S+\s+\S", I);

        /// <summary>«Запиши, когда откроют мост» — а в заметку идёт сам вопрос вместо ответа.</summary>
        internal static bool Echoes(string args, string ask)
        {
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return false; }
            var text = o?["text"]?.ToString() ?? ""; if (!Regex.IsMatch(text.Trim(), @"^(?:когда|коли|кто|хто|что|що|где|де|куда|куди|сколько|скільки|какой|какая|какое|какие|який|яка|яке|які|почему|чому|when|who|what|where|how|which|why)(?!\p{L})", I)) return false;
            var own = Sight.Split(Plain(ask)); return Sight.Split(text).All(w => own.Any(x => Sight.Alike(x, w)));
        }

        static readonly Regex Say1 = new(@"^(?:а\s+)?(?:как|як)\s+(?:сказать\s+|сказати\s+|будет\s+|буде\s+)?по[- ](\p{L}+(?:ски|цки|ськи|цьки))\s+(?:сказать\s+|сказати\s+|будет\s+|буде\s+)?[«""]?(.+?)[»""]?\??$", I), Say2 = new(@"^(?:а\s+)?(?:как|як)\s+(?:сказать\s+|сказати\s+|будет\s+|буде\s+)?[«""]?(.+?)[»""]?\s+(?:будет\s+|буде\s+)?по[- ](\p{L}+(?:ски|цки|ськи|цьки))\??$", I);
        /// <summary>«Как по-немецки спасибо» маленькая модель понимает плохо, а «Переведи по-немецки: „спасибо“» — хорошо. null — просьба не такая.</summary>
        internal static string Translate(string ask)
        {
            var s = Plain(ask).Trim(); var m = Say1.Match(s); string to = m.Groups[1].Value, what = m.Groups[2].Value;
            if (!m.Success) { m = Say2.Match(s); if (!m.Success) return null; to = m.Groups[2].Value; what = m.Groups[1].Value; }
            return $"Переведи слово или фразу «{what}» на язык: по-{to}. Напиши только перевод.";
        }

        /// <summary>Одной просьбы мало: подходит несколько строк — вот что спросить у человека.</summary>
        internal static string Which(string refuse) => refuse != null && refuse.StartsWith(Several) ? I18n.T("Подходит несколько, какая нужна?") + " " + refuse[Several.Length..].Split(". Ничего")[0].Trim() : null;
        const string Several = "Подходит несколько строк:";

        /// <summary>Одни и те же слова интерфейса на русском, украинском и английском: просят на одном языке, программа — на другом.</summary>
        static readonly string[][] Same = new[]
        {
            "файл file", "правка изменить редагування edit", "вид вигляд view", "вставка вставлення insert", "справка помощь довідка допомога help", "назад back", "вперед вперёд forward", "далее дальше далі next", "готово done", "вікно окно window", "новый новая новое новий нова нове new", "шрифт font", "размер розмір size", "цвет цвета колір кольори color colors colour", "система system", "звук sound audio", "дисплей экран екран display screen", "сеть мережа network", "интернет інтернет internet", "приложения программы програми застосунки apps applications", "персонализация персоналізація personalization", "обновления оновлення update updates", "память хранилище сховище пам'ять storage memory", "масштаб zoom scale", "язык мова language", "учетные облікові accounts", "конфиденциальность конфіденційність privacy", "кисть кисти пензель пензлі brush brushes", "ластик гумка eraser", "заливка заповнення fill", "линия лінія line", "карандаш олівець pencil", "прямоугольник прямокутник rectangle", "овал эллипс еліпс oval ellipse", "текст text", "рисунок изображение малюнок зображення image picture", "таблица таблиця table", "ячейка клітинка cell", "лист аркуш sheet", "равно дорівнює equals", "плюс plus", "минус мінус minus", "умножить помножити multiply", "разделить поділити ділити divide", "выбрать виділити вибрати выделить select", "все усе всё всі all", "нет ні no", "да так yes", "играть грати play start", "продолжить продовжити continue resume", "выход вихід exit quit", "магазин крамниця store shop", "заказы замовлення orders", "корзина кошик cart basket", "избранное обране favorites favourites wishlist", "главная головна home", "каталог catalog catalogue", "доставка delivery", "оплата payment", "сервис обслуживание сервіс service", "о программе про система about", "уровень рівень level", "сложность складність difficulty", "легко легкий легкая easy", "сложно сложный складний складно hard", "ход хід move turn", "управление керування controls"
        }.Select(g => g.Replace('ё', 'е').Split(' ')).ToArray();
        static readonly Dictionary<string, HashSet<int>> Kin = Verbs.Concat(Same).SelectMany((g, i) => g.Select(w => (w, i))).GroupBy(x => x.w).ToDictionary(g => g.Key, g => g.Select(x => x.i).ToHashSet());

        /// <summary>То же слово: с другим окончанием, на другом языке или числом («семь» — «Сім» — «7»).</summary>
        static bool Pair(string own, string w)
        {
            if (Sight.Alike(own, w)) return true;
            if (Kin.TryGetValue(w, out var a)) { if (Kin.TryGetValue(own, out var b) ? a.Overlaps(b) : own.Length > 4 && a.Any(i => Group(i).Any(x => Sight.Alike(own, x)))) return true; }
            var one = Digits(own); return one != own && one.All(char.IsDigit) ? one == Digits(w) : own.All(char.IsDigit) && Digits(w) == own;
        }
        static string[] Group(int i) => i < Verbs.Length ? Verbs[i] : Same[i - Verbs.Length];

        /// <summary>Элемент с таким же названием на другом языке; null — нет или их несколько.</summary>
        internal static Sight.Item Foreign(string name, IEnumerable<Sight.Item> items)
        {
            var said = Sight.Split(name); if (said.Count is 0 or > 5) return null;
            var fit = items.Where(i => i.Name != "" && Sight.Split(i.Name) is { Count: > 0 } own && own.Count == said.Count && own.All(o => said.Any(w => Pair(o, w))) && said.All(w => own.Any(o => Pair(o, w)))).Take(2).ToList();
            return fit.Count == 1 ? fit[0] : null;
        }

        /// <summary>К словам просьбы — другие названия того же действия.</summary>
        internal static List<string> Widen(List<string> words) => words.Concat(words.SelectMany(w => Kin.TryGetValue(w, out var g) ? g.SelectMany(Group) : Enumerable.Empty<string>())).Distinct().ToList();

        static readonly HashSet<string> Noise = new("на по пожалуйста будь ласка запись запис строку рядок карточку картку контакт клиента клієнта кнопку кнопці значок иконку іконку вкладку the button icon record row on please мне мені this for".Split(' '));
        static readonly Regex Line = new(@"^\[(\d+)\] (?!строка|ветка|поле)(\S+)(?: «([^»\n]+)»| — (?:значок )?«?([^»\n(]+)»?)([^\n]*)", RegexOptions.Multiline);

        /// <summary>
        /// Просьба, у которой на экране ровно одно место: «удали Мороз Лев», «нажми на шестерёнку», «очисти фильтр». Каждое слово нашло пару и второго такого места нет — модель не нужна.
        /// Любое сомнение — null.
        /// </summary>
        internal static int? Aim(string ask)
        {
            var plain = Plain(ask).Trim(); if (plain.Length is < 4 or > 70 || plain.Contains('\n') || Depends(plain) || Teach(plain) && !Press.IsMatch(plain) || Regex.IsMatch(plain, @"[?]|(?<!\p{L})(?:не|нет|ні|потом|потім|затем|then)(?!\p{L})", I)) return null;
            bool press = Press.IsMatch(plain); var said = Sight.Split(press ? Press.Match(plain).Groups[1].Value : plain); if (said.Count is 0 or > 6) return null;
            bool Knows(string w) => Verbs.Any(g => g.Contains(w)); if (!press && !Knows(said[0]) && !Regex.IsMatch(said[0], "^(?:выбери|обери|включи|увімкни|перейди|зайди|select|choose)$", I)) return null;
            // «открой доставку», «добавь в избранное»: глагол общий, на самой кнопке его может не быть
            bool soft = Regex.IsMatch(said[0], "^(?:откр|відкр|open|добав|додай|выбери|обери|включи|увімкни|перейди|зайди|select|choose|add)", I);
            var whole = new List<(int Id, double Fit)>(); var shut = new HashSet<int>(); var rows = new List<(int Id, int Exact)>();
            foreach (Match m in Line.Matches(ask))
            {
                if (m.Groups[5].Value.Contains("пароль")) continue;
                var row = Regex.Match(m.Groups[5].Value, @"\((?:в строке|в карточке) «([^»]+)»\)"); int id = int.Parse(m.Groups[1].Value); if (Regex.IsMatch(m.Groups[5].Value, "недоступ|выключен|неактив")) shut.Add(id);
                foreach (var name in m.Groups[3].Success ? new[] { m.Groups[3].Value } : m.Groups[4].Value.Split(','))
                {
                    var own = Sight.Split(name); if (own.Count == 0 || !own.All(o => said.Any(w => Pair(o, w)))) continue;
                    var left = said.Where(w => !own.Any(o => Pair(o, w))).ToList(); var need = left.Where(w => !Noise.Contains(w) && !(soft && w == said[0])).ToList();
                    if (need.Count == 0) { whole.Add((id, own.Average(o => said.Max(w => o == w ? 3 : Sight.Alike(o, w) ? 2 : Pair(o, w) ? 1 : 0)) + (m.Groups[3].Success ? 0.5 : 0))); break; }
                    if (!row.Success) continue;
                    var label = Sight.Split(row.Groups[1].Value); if (need.All(w => label.Any(l => Pair(l, w)))) { rows.Add((id, need.Count(label.Contains))); break; }
                }
            }
            // «сохранить» словом точнее, чем значок дискеты
            if (whole.Count > 0) { var fit = whole.Max(x => x.Fit); var first = whole.Where(x => x.Fit > fit - 0.4).ToList(); return first.Count == 1 && !shut.Contains(first[0].Id) ? first[0].Id : null; }
            if (rows.Count == 0) return null;
            int top = rows.Max(r => r.Exact); var best = rows.Where(r => r.Exact == top).ToList(); return best.Count == 1 && !shut.Contains(best[0].Id) ? best[0].Id : null;
        }

        static readonly Regex Till = new(@"^(?:пожалуйста |будь ласка )?(?:прокрути|промотай|пролистай|долистай|листай|докрути|спустись|прогорни|прокрутити|гортай|scroll)(?:\s+(?:страницу|сторінку|the page|page|вниз|ниже|вверх|выше|вгору|down|up))*\s+(?:до|к|ко|до самого|to)\s+(?:раздела\s+|розділу\s+|кнопки\s+|the\s+)?[«""]?(.+?)[»""]?[.!]*$", I);
        /// <summary>«Прокрути до отзывов»: до чего; null — просьба не об этом. «До конца» — это просто низ.</summary>
        internal static string ScrollTo(string ask) => Till.Match(Plain(ask)) is { Success: true } m && !Regex.IsMatch(m.Groups[1].Value, @"^(?:конца|самого|низа|верха|начала|кінця|низу|верху|початку|bottom|top|end)(?!\p{L})", I) && m.Groups[1].Value.Length < 60 ? m.Groups[1].Value : null;

        /// <summary>«Нажми X», а X на экране нет: пусть инструмент сразу ищет его ниже. null — есть похожее или просьба не об этом.</summary>
        internal static string Below(string ask)
        {
            if (Press.Match(Plain(ask)) is not { Success: true } m || m.Groups[1].Value.Split(' ').Length > 5 || Plain(ask).Contains(',') || Teach(m.Groups[1].Value)) return null;
            var all = Regex.Matches(ask, @"^\[\d+\][^«\n]*«([^»\n]+)»", RegexOptions.Multiline).Select(x => x.Groups[1].Value).ToList();
            return all.Count > 0 && Rust.Best(m.Groups[1].Value, all, 0.55f) < 0 ? m.Groups[1].Value : null;
        }

        /// <summary>«Нажми на данные», а модель целится в «Сохранить»: есть на экране нужное — берём его, нет — не нажимаем ничего.</summary>
        internal static (string Args, string Refuse) Target(string args, string ask)
        {
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return (args, null); }
            if (o != null && Aim(ask) is { } sure) { o.Remove("name"); o.Remove("near"); o.Remove("x"); o.Remove("y"); o["id"] = sure; return (o.ToJsonString(Ai.Raw), null); }
            // тридцать кнопок «Удалить»: проверяем, что выбрана та строка, которую назвали
            var rows = Regex.Matches(ask, @"^\[(\d+)\] (.+?) \((?:в строке|в карточке) «([^»\n]+)»\)", RegexOptions.Multiline).Select(x => (Id: x.Groups[1].Value, Same: x.Groups[2].Value, Row: x.Groups[3].Value)).ToList();
            if (o?["id"]?.ToString() is { } took && rows.FirstOrDefault(r => r.Id == took) is { Id: { } } now)
            {
                var plain = Plain(ask); var same = rows.Where(r => r.Same == now.Same).Select(r => (r.Id, r.Row, Fit: Sight.Overlap(r.Row, plain))).OrderByDescending(r => r.Fit).ToList(); double mineFit = same.First(r => r.Id == took).Fit;
                if (same[0].Fit > mineFit + 0.01 && (same.Count == 1 || same[1].Fit < same[0].Fit - 0.01)) { o["id"] = int.Parse(same[0].Id); return (o.ToJsonString(Ai.Raw), null); }
                if (same[0].Fit > 0 && same.Count > 1 && same[1].Fit >= same[0].Fit - 0.01 && same[0].Fit > mineFit - 0.01) return (args, Several + " " + string.Join("; ", same.TakeWhile(r => r.Fit >= same[0].Fit - 0.01).Take(4).Select(r => r.Row)) + ". Ничего не нажимай, спроси, какая нужна.");
                return (args, null);
            }
            if (Press.Match(Plain(ask)) is not { Success: true } m || Count(m.Groups[1].Value) > 4) return (args, null);
            var all = Regex.Matches(ask, @"^\[(\d+)\][^«\n]*«([^»\n]+)»", RegexOptions.Multiline).Select(x => (Id: int.Parse(x.Groups[1].Value), Name: x.Groups[2].Value)).ToList();
            var what = m.Groups[1].Value; if (o == null || all.Count == 0) return (args, null);
            int best = Rust.Best(what, all.Select(x => x.Name).ToList(), 0.6f);
            // на экране нет — инструмент сам поищет ниже на странице, а не найдёт — честно скажет
            if (best < 0) return (new JsonObject { ["name"] = what }.ToJsonString(Ai.Raw), null);
            int id = int.TryParse(o["id"]?.ToString(), out var had) ? had : -1; var mine = all.FirstOrDefault(x => x.Id == id).Name ?? o["name"]?.ToString();
            if (mine != null && Rust.Seek(what, new[] { mine, all[best].Name }) is var two && two[0] >= two[1] - 0.02f) return (args, null);
            o["id"] = all[best].Id; o["name"] = all[best].Name; return (o.ToJsonString(Ai.Raw), null);
            static int Count(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }

        /// <summary>«Напиши слово итого»: маленькая модель роняет буквы, а точные слова человек уже назвал.</summary>
        internal static string Typed(string args, string ask)
        {
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return args; }
            if (o?["text"] is not JsonValue v || !v.TryGetValue<string>(out var text) || text == "") return args;
            var m = Regex.Match(Plain(ask), @"[«""“]([^»""”]{1,200})[»""”]|(?<!\p{L})(?:слово|word)\s+([\p{L}\d-]+)", I); if (!m.Success) return args;
            var exact = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            // правим только описку, а не то, что модель сочинила по просьбе
            if (text == exact || Math.Abs(text.Length - exact.Length) > 2 || Rust.Seek(exact, new[] { text })[0] < 0.6f) return args;
            o["text"] = exact; return o.ToJsonString(Ai.Raw);
        }

        /// <summary>«В ячейке B2»: адрес ячейки человек назвал сам.</summary>
        internal static string Cell(string args, string ask)
        {
            var all = Regex.Matches(Plain(ask), @"(?<!\p{L})(?:ячейк\p{L}*|клітинк\p{L}*|cell)\s+([a-zа-яії]{1,2}\s?\d{1,5})(?!\d)", I); if (all.Count != 1) return args;
            JsonObject o; try { o = JsonNode.Parse(args) as JsonObject; } catch (System.Text.Json.JsonException) { return args; }
            if (o == null) return args; o.Remove("id"); o.Remove("name"); o["cell"] = Sight.CellName(all[0].Groups[1].Value); return o.ToJsonString(Ai.Raw);
        }

        /// <summary>Адрес сайта, который человек назвал сам.</summary>
        internal static string Page(string ask)
        {
            var all = Regex.Matches(Plain(ask), @"(?:https?://)?((?:[a-z0-9-]+\.)+[a-z]{2,}(?:/[^\s,]*)?)", I); return all.Count == 1 ? all[0].Groups[1].Value.TrimEnd('.', ')') : null;
        }

        /// <summary>Перевод слова или фразы: модель знает его сама, интернет только мешает.</summary>
        internal static bool Language(string ask) => Regex.IsMatch(Plain(ask), @"(?<!\p{L})(?:как|як)\s.*(?:по-(?:английски|украински|немецки|русски|французски|испански|польски)|(?:англійською|українською|німецькою|польською|французькою|іспанською))|(?<!\p{L})(?:переведи|переклади|translate|how do you say)(?!\p{L})", I)
            && !Regex.IsMatch(Plain(ask), @"страниц|сторінк|экран|екран|сайт|page|screen|файл|file", I);

        /// <summary>«Сохрани документ» — это сделать, а «как сохранить документ» и «покажи, где сохранить» — научить.</summary>
        internal static bool Teach(string ask) => Regex.IsMatch(Plain(ask), @"(?<!\p{L})(?:как|як|где|де|покажи|показать|научи|навчи|объясни|поясни|урок|куда|куди|how|where|show|teach|explain)(?!\p{L})", I);

        /// <summary>Вся просьба целиком из простых команд — модель для неё не нужна. Осталось хоть слово непонятое — null.</summary>
        internal static List<Reflex.Act> Quick(string ask)
        {
            var s = Plain(ask); if (s.Length is < 3 or > 90 || s.Contains('\n')) return null;
            // «плохо слышно, что он там поёт»
            if (Regex.IsMatch(s, @"^(?:мне |мені |что-то |щось )?(?:очень |дуже )?(?:плохо слышно|еле слышно|не слышно|ничего не слышно|погано чути|ледь чути|не чути|нічого не чути|(?:i )?can'?t hear)(?!\p{L})", I)) return Reflex.Parse("громче", AppIndex.Apps, true) is { } up ? new() { up } : null;
            // «дальше, эта песня надоела», «не нравится этот трек, давай следующий»
            if (s.Length < 60 && Regex.IsMatch(s, @"(?<!\p{L})(?:песн|пісн|трек|song|track)", I) && Regex.IsMatch(s, @"^(?:дальше|далі|next|skip)(?!\p{L})|(?<!\p{L})(?:надоел|набридл)", I) && !Regex.IsMatch(s, @"\?|(?<!\p{L})(?:звук|громк|гучн|почему|зачем|чому|why|и|та|and|потом|потім|then|найди|включи|какая|який|название)(?!\p{L})", I)) return new() { new("media_control", new JsonObject { ["action"] = "next" }, "Следующий трек", true, 0) };
            // «сделай двадцать, нет, лучше тридцать», «если…», «не то, а это» — тут нужно понимать, а не выполнять
            if (Depends(s) || Teach(s) || Regex.IsMatch(s, @"(?<!\p{L})(?:не|нет|ні|лучше|краще|no|not|rather|instead)(?!\p{L})", I)) return null;
            var words = Regex.Replace(s, @"[,.!?;]+(?=\s|$)", "").Split(' ', StringSplitOptions.RemoveEmptyEntries); var res = new List<Reflex.Act>();
            for (int at = 0; at < words.Length;)
            {
                var left = string.Join(' ', words.Skip(at)); if (res.Count > 0 && Reflex.Empty(left)) break;
                var act = Reflex.Parse(left, AppIndex.Apps, true);
                if (act == null || act.Words <= 0 || res.Count > 4 || act.Tool is not ("set_volume" or "media_control" or "app_open" or "open") && !(act.Tool is "screen_scroll" or "screen_keys" && ask.Contains("[Экран сейчас"))) return null;
                res.Add(act); at += act.Words;
            }
            return res.Count > 0 ? res : null;
        }
    }
}
