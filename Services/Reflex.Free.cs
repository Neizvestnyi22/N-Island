using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Та же просьба, сказанная как угодно: «что-то тихо, прибавь немного», «выруби эту музыку».
    /// Смотрит не на порядок слов, а на смысл: каждое слово фразы должно быть понятным. Осталось незнакомое — решает модель.
    /// </summary>
    public static partial class Reflex
    {
        const string Sound = "звук громкост гучн звуч колонк динамик volume sound";
        const string Music = "музык музик песн пісн трек плеер плеєр мелоди видео відео ролик music song track video";
        const string Page = "страниц сторінк сайт вкладк page site";
        const string Win = "окн вікн программ програм приложен застосун window app";
        const string On = "включ вруб верн увімкн вмик поверн вруб turn unmute";
        const string Off_ = "выключ отключ выруб убер убра вимкн вируб прибер приглуш mute turn off";

        /// <summary>Вежливость, усиления и связки: смысла команды не меняют.</summary>
        static readonly HashSet<string> Easy = new(("пожалуйста плиз прошу будь добр добра ласка можешь можете можно могла мог бы ты вы мне нам я хочу хотел хотела хотелось чтобы чтоб надо нужно немного немножко чуть чуток чуточку слегка капельку еще ещё раз совсем очень " +
            "давай давайте ка ну а и но да вот уже сейчас теперь сразу быстро быстрее быстренько эту этот это эти этой ту тот наш наша мою мой моя мое свой сделай сделать сделайте поставь поставить на в во с из для по до от у меня что то как нибудь какой какую какуюнибудь пусть будет стало было " +
            "тихо тиховато тихенько слабо обратно назад снова опять it's its is too back again " +
            "просто типа короче кстати значит слушай смотри эй алло окей ок спасибо если открытую открытый текущую текущее текущий все всё весь " +
            "зроби зробити постав треба потрібно мені трохи трішки ще цю цей це ці будь ласка можеш зараз швидко дуже хай щоб та й із з мій моя " +
            "please the a an to it this that my me you can could would will just bit little now of on for some make put set i want").Split(' '));

        static readonly (string[] Need, string Tool, string Args, string Label, string Undo)[] Sense =
        {
            N("set_volume", "{\"percent\":100}", "Громкость 100%", "vol", "максим полную повну max full", Sound),
            N("set_volume", "{\"percent\":50}", "Громкость 50%", "vol", "половин вполовин наполовин навпіл half", Sound),
            N("set_volume", "+10", "Громче", "vol", "громче погромче голосніше гучніше louder"),
            N("set_volume", "+10", "Громче", "vol", "прибав добав увелич повыс подним повыш додай збільш підніми increase raise up", Sound),
            N("set_volume", "+10", "Громче", "vol", "прибав добав увелич подним додай", "громкост гучн " + Music),
            N("set_volume", "-10", "Тише", "vol", "тише потише тихіше quieter"),
            N("set_volume", "-10", "Тише", "vol", "убав уменьш пониз сниз приглуш сбав зменш знизь стиш lower decrease reduce down", Sound + " " + Music),
            N("set_volume", "-10", "Тише", "vol", "громко гучно loud", "слишком очень так сильно занадто надто дуже too"),
            N("set_volume", "{\"mute\":true}", "Без звука", "unmute", Off_, Sound),
            N("set_volume", "{\"mute\":false}", "Звук включён", null, On, Sound),
            N("media_control", "{\"action\":\"next\"}", "Следующая песня", "prev", "следующ дальш друг переключ перемкн перемикн перелистн скип пропуст наступн інш next skip another", Music),
            N("media_control", "{\"action\":\"prev\"}", "Предыдущая песня", "next", "предыдущ прошл попередн минул previous last", Music),
            N("media_control", "{\"action\":\"pause\"}", "Пауза", "play", "останов прекрат притормоз пауз зупин припин pause stop " + Off_, Music),
            N("media_control", "{\"action\":\"play\"}", "Играет", "pause", "включ вруб запуст продолж играй заигра увімкн грай продовж play resume start", Music),
            N("screen_keys", "{\"keys\":\"ctrl+shift+t\"}", "Вкладка вернулась", null, "верн откр восстанов поверн відкр reopen restore", "закрыт закрит случайно closed", "вкладк tab"),
            N("screen_keys", "{\"keys\":\"ctrl+t\"}", "Новая вкладка", null, "нову нова нове ново чист пуст new", "вкладк tab"),
            N("screen_keys", "{\"keys\":\"ctrl+w\"}", "Вкладка закрыта", null, "закро закры закри убер прибер close", "вкладк tab"),
            N("screen_keys", "{\"keys\":\"f5\"}", "Обновляю", null, "обнов перезагруз онов перезавантаж refresh reload", Page),
            N("screen_keys", "{\"keys\":\"win+d\"}", "Рабочий стол", null, "сверн згорн спряч сховай убер прибер minimize hide", "все всё всі all", Win),
            N("screen_keys", "{\"keys\":\"win+d\"}", "Рабочий стол", null, "покаж show", "рабоч робоч desktop", "стол стіл desktop"),
            N("window_do", "{\"action\":\"min\"}", "Свёрнуто", null, "сверн згорн спряч сховай minimize hide", Win),
            N("window_do", "{\"action\":\"max\"}", "Развёрнуто", null, "разверн растян розгорн maximize", Win + " экран екран screen"),
            N("window_do", "{\"action\":\"close\"}", "Закрываю", null, "закро закры закри close", Win),
            N("screen_scroll", "{\"direction\":\"down\",\"steps\":6}", "Вниз", null, "прокрут листа пролист полист промот прогорн гортай спуст опуст scroll", "вниз ниже нижче down"),
            N("screen_scroll", "{\"direction\":\"up\",\"steps\":6}", "Вверх", null, "прокрут листа пролист полист промот прогорн гортай подним scroll", "вверх выше вище вгору нагору up"),
            N("screen_keys", "{\"keys\":\"ctrl+a\"}", "Выделено", null, "выдел виділ select", "все всё all"),
            N("screen_keys", "{\"keys\":\"ctrl+c\"}", "Скопировано", null, "скопир копир скопію copy", "выделен виділен текст text"),
            N("screen_keys", "{\"keys\":\"ctrl+s\"}", "Сохраняю", null, "сохран збереж save", "файл документ изменен зміни file document"),
        };
        static (string[], string, string, string, string) N(string tool, string args, string label, string undo, params string[] need) => (need, tool, args, label, undo);

        /// <summary>Глаголы, которые при понятном существительном ничего не добавляют: «включи другую песню», «открой новую вкладку».</summary>
        const string Verbs = "включ вруб постав верн увімкн поверн откро откры відкри созда створ зроб сдела turn put open make";

        /// <summary>Хвост без смысла: «…пожалуйста», «…обратно», «ну да».</summary>
        internal static bool Empty(string s) { var w = Split(Clean(s).Replace('ё', 'е').Replace('-', ' ')); return w.All(x => x.Length < 2 || Easy.Contains(x) || Regex.IsMatch(x, "^(?:угу|ага|э+|м+|эм|ладно|хорошо|понятно|спасибо|дякую|гаразд|добре|thanks|thank|yes|no|нет|ні|так)$")) || w.Length == 1 && Verbs.Split(' ').Any(k => w[0].StartsWith(k, StringComparison.Ordinal)); }

        /// <summary>Вопросы и рассказы — не команды, даже если слова знакомые: «почему так тихо стало», «он вчера выключил музыку».</summary>
        static readonly Regex Talk = new(@"(?:^|\s)(?:почему|зачем|отчего|когда|где|кто|чей|сколько|как|если|вчера|завтра|потом|он|она|они|мы|сказал\w*|говор\w*|думаю|кажется|чому|навіщо|коли|де|хто|скільки|якщо|вчора|він|вона|вони|ми|why|when|where|who|how|if|he|she|they|we|yesterday)(?:\s|$)|(?:^|\s)(?:не|ні|don't|not|never)\s", I);
        static readonly Regex Deaf = new(@"^(?:(?:что то|щось то|я|мне|щось|мені|совсем|вообще|почти|взагалі)\s+)*(?:ничего\s+не\s+(?:слышно|слышу)|плохо\s+слышно|не\s+слышно|тихо|тиховато|слишком\s+тихо|очень\s+тихо|нічого\s+не\s+чути|погано\s+чути|не\s+чути|занадто\s+тихо|(?:i\s+)?can't\s+hear(?:\s+(?:it|anything))?|too\s+quiet)(?:\s+(?:звук|музыку|музыка|видео|звуку|музику|відео))?$", I);

        /// <summary>Понять целую фразу по смыслу. null — просьба не из простых.</summary>
        internal static Act Loose(string words)
        {
            var s = Clean(words).Replace('ё', 'е').Replace('-', ' ');
            var w = Split(s);
            if (w.Length is 0 or > 12) return null;
            if (Quick(s) is { } said) return new("answer", new JsonObject { ["text"] = said.Text }, said.Label, true, w.Length);
            if (Deaf.IsMatch(s)) return Make("set_volume", "+10", "Громче", w.Length, "vol");
            if (Talk.IsMatch(s)) return null;
            foreach (var (need, tool, args, label, undo) in Sense)
            {
                var left = w.ToList();
                bool fits = need.All(group =>
                {
                    var stems = Split(group);
                    int i = left.FindIndex(x => stems.Any(k => k.Length <= 3 ? x == k || k == "окн" && x.StartsWith(k) : x.StartsWith(k, StringComparison.Ordinal)));
                    if (i < 0) return false;
                    left.RemoveAt(i);
                    return true;
                });
                if (!fits) continue;
                var more = Split(tool == "window_do" ? Win + " экран екран screen " + Verbs : Sound + " " + Music + " " + Verbs);
                if (left.All(x => Easy.Contains(x) || more.Any(k => x.StartsWith(k, StringComparison.Ordinal)))) return Make(tool, args, label, w.Length, undo);
            }
            return null;
        }

        /// <summary>«Обнови» уже сделано, а человек договорил «…страницу»: это та же команда. Возвращает, сколько слов она заняла теперь.</summary>
        internal static int Grown(string[] words, int from, int done, Act last, IReadOnlyList<AppIndex.App> apps, bool final) =>
            last != null && done > from && from < words.Length && Parse(string.Join(' ', words.Skip(from)), apps, final) is { } a && a.Tool == last.Tool && a.Label == last.Label ? Math.Max(done, from + a.Words) : done;

        static Act Make(string tool, string args, string label, int words, string undo) =>
            new(tool, args[0] == '{' ? O(args) : new JsonObject { ["percent"] = Math.Clamp(Math.Round(AudioService.I.Volume * 100) + int.Parse(args), 0, 100) }, label, true, words, undo);

        static string Clean(string s) => Regex.Replace(Regex.Replace(s.Trim().ToLowerInvariant(), @"[.,!?…«»""]+", " ").Trim(), @"\s+", " ");

        /// <summary>Вопросы, на которые компьютер отвечает сам и сразу.</summary>
        static (string Text, string Label)? Quick(string s)
        {
            bool Is(string rx) => Regex.IsMatch(s, @"^(?:(?:скажи|подскажи|а|ну|слушай|мне|пожалуйста|tell me|скажи мені)\s+)*(?:" + rx + @")(?:\s+(?:сейчас|зараз|сегодня|сьогодні|там|now|today|right now))?$", I);
            var ru = System.Globalization.CultureInfo.GetCultureInfo(I18n.Current);
            if (Is(@"который\s+(?:сейчас\s+)?час|сколько\s+(?:сейчас\s+)?времени|котра\s+(?:зараз\s+)?година|скільки\s+(?:зараз\s+)?часу|what(?:'s| is)?\s+(?:the\s+)?time(?:\s+is it)?")) return (DateTime.Now.ToString("H:mm"), "Время");
            if (Is(@"как(?:ое|ой)\s+(?:сегодня\s+)?(?:число|день|дата)(?:\s+недели)?|як(?:е|ий)\s+(?:сьогодні\s+)?(?:число|день)|what(?:'s| is)?\s+(?:the\s+)?(?:date|day)(?:\s+is it)?")) return (DateTime.Now.ToString("dddd, d MMMM", ru), "Дата");
            if (Is(@"(?:сколько|какой|скільки|який)\s+(?:(?:осталось|остался|у меня|залишилось|ще)\s+)*(?:заряд\w*|зарядк\w*|батаре\w*|процент\w*(?:\s+(?:зарядки|заряда|батареи))?|відсотк\w*)(?:\s+(?:осталось|батареи|ноутбука|залишилось))?|battery(?:\s+level)?|how much battery(?:\s+(?:is )?left)?"))
                return SystemService.I.HasBattery ? (SystemService.I.BatteryPercent + "%" + (SystemService.I.Charging ? ", " + I18n.T("заряжается") : ""), "Батарея") : null;
            if (Is(@"что\s+(?:сейчас\s+|это\s+)?(?:играет|поет|звучит)|что\s+(?:это\s+)?за\s+(?:песня|трек|музыка)|як[аи][яй]?\s+(?:це\s+)?пісня|що\s+(?:зараз\s+)?грає|що\s+(?:це\s+)?за\s+(?:пісня|музика)|what(?:'s| is)?\s+(?:playing|this song|song is this)"))
                return MediaService.I.Title == "" ? null : (MediaService.I.Title + (MediaService.I.Artist == "" ? "" : " — " + MediaService.I.Artist), "Что играет");
            return null;
        }
    }
}
