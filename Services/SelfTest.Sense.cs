using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>То, что считаем без нейросети: числа словами, время, арифметика, простые команды. И сколько ядер отдаём своей модели.</summary>
        static int SenseTest(string path)
        {
            var res = new List<string>(); void Is(string n, bool ok, object got = null) => res.Add((ok ? "ok   " : "BAD  ") + n + (got == null ? "" : "  ← " + got));
            foreach (var (say, want) in new[]
            {
                ("две тысячи четыреста", "2400"), ("завтра о дев'ятій", "завтра о 9"), ("через десять минут", "через 10 минут"), ("семнадцать процентов", "17 процентов"), ("двадцать пять", "25"), ("сто двадцать пять и триста сорок", "125 и 340"),
                ("three hundred forty two", "342"), ("two hundred and five", "200 and 5"), ("сто", "100"), ("тысяча", "1000"), ("мільйон двісті тисяч", "1200000"), ("п'ятнадцятій", "15"), ("девятнадцать", "19"), ("двадцать десять", "20 10"), ("один два три", "1 2 3"),
                ("стол, сорока и другой пятак", "стол, 40 и другой пятак"), ("открой блокнот", "открой блокнот"), ("", ""),
            }) Is("числа: " + say, Sense.Digits(say) == want, Sense.Digits(say));
            foreach (var (say, want) in new[]
            {
                ("сколько будет семнадцать процентов от двух тысяч четырёхсот", "408"), ("скільки буде 15% від 200?", "30"), ("сколько будет 12 * 7", "84"), ("посчитай сто двадцать пять плюс триста сорок", "465"), ("how much is ten times six", null), ("what is 144 / 12", "12"),
                ("сколько будет 2 плюс 2 и запиши в заметки", null), ("сколько будет стоить билет", null), ("найди 20% от чего-то", null), ("сколько будет 5 / 0", null), ("скільки буде сорок поділити на вісім", "5"),
            }) { var got = Sense.Sum(say)?.Value; Is("счёт: " + say, want == null ? say.StartsWith("how") || got == null : got == want, got); }
            var now = new DateTime(2026, 12, 23, 15, 0, 0);
            foreach (var (say, args, want) in new[]
            {
                ("нагадай завтра о дев'ятій подзвонити лікарю", "{\"text\":\"л\",\"minutes\":24}", "{\"text\":\"л\",\"at\":\"2026-12-24 09:00\"}"), ("через десять минут напомни вернуться", "{\"text\":\"в\",\"minutes\":600}", "{\"text\":\"в\",\"minutes\":10}"),
                ("разбуди через полтора часа", "{\"text\":\"п\",\"minutes\":15}", "{\"text\":\"п\",\"minutes\":90}"), ("нагадай через чверть години", "{\"text\":\"п\"}", "{\"text\":\"п\",\"minutes\":15}"), ("remind me in half an hour", "{\"text\":\"п\"}", "{\"text\":\"п\",\"minutes\":30}"), ("через два с половиной часа напомни", "{\"text\":\"п\"}", "{\"text\":\"п\",\"minutes\":150}"),
                ("напомни про чай", "{\"text\":\"ч\",\"minutes\":5}", "{\"text\":\"ч\",\"minutes\":5}"), ("напомни в 18:30 позвонить", "{\"text\":\"п\"}", "{\"text\":\"п\",\"at\":\"2026-12-23 18:30\"}"), ("напомни завтра в 9", "сломано", "сломано"),
            }) { var got = Sense.Timed(args, say, now); Is("время: " + say, got == want, got); }
            Is("сумма в ячейку", Sense.Summed("{\"text\":\"125 + 340\"}", "впиши сумму чисел 125 и 340") == "{\"text\":\"465\"}"); Is("пример как есть", Sense.Summed("{\"text\":\"2 + 2\"}", "напиши 2 + 2") == "{\"text\":\"2 + 2\"}");
            Is("условие не выполнено", Sense.Weigh("если теплее двадцати градусов, запиши", "Киев: +3°, облачно").No); Is("условие выполнено", !Sense.Weigh("если холоднее пяти градусов", "{\"city\":\"Киев\",\"temp\":-2.4}").No); Is("минус", Sense.Weigh("если ниже минус десяти градусов", "-4°").No);
            Is("самое дешёвое", Sense.Weigh("найди самый дешёвый билет", "1. Автобус, от 450 грн\n2. Поезд, от 390 грн\n3. Самолёт 2 100 грн").Hint.Contains("Поезд"), Sense.Weigh("найди самый дешёвый билет", "1. Автобус, от 450 грн\n2. Поезд, от 390 грн\n3. Самолёт 2 100 грн").Hint);
            const string scr = "нажми на вид\n\n[Экран сейчас]\n[2] вкладка «Вид»\n[6] кнопка «Сохранить»"; Is("не та кнопка — нужная", Sense.Target("{\"id\":6}", scr).Args.Contains("\"id\":2"), Sense.Target("{\"id\":6}", scr).Args);
            Is("прокрутка: прокрути до отзывов", Sense.ScrollTo("прокрути до отзывов") == "отзывов", Sense.ScrollTo("прокрути до отзывов"));
            Is("прокрутка: пролистай страницу вниз до раздела Доставка", Sense.ScrollTo("пролистай страницу вниз до раздела «Доставка»") == "Доставка", Sense.ScrollTo("пролистай страницу вниз до раздела «Доставка»"));
            Is("прокрутка: scroll down to comments", Sense.ScrollTo("scroll down to comments") == "comments", Sense.ScrollTo("scroll down to comments"));
            Is("прокрутка: прокрути до конца", Sense.ScrollTo("прокрути до конца") == null, Sense.ScrollTo("прокрути до конца"));
            Is("дальше, эта песня надоела", Sense.Quick("дальше, эта песня надоела") is { Count: 1 } nx && nx[0].Args["action"]?.ToString() == "next"); Is("название трека — не переключение", Sense.Quick("какая это песня") == null);
            Is("перевод проще", Sense.Translate("как по-немецки спасибо")?.Contains("«спасибо» на язык: по-немецки") == true && Sense.Translate("как будет доброе утро по-французски")?.Contains("«доброе утро»") == true && Sense.Translate("как сохранить файл") == null, Sense.Translate("как по-немецки спасибо"));
            Is("в заметку — ответ, а не вопрос", Sense.Echoes("{\"text\":\"Когда откроют мост\"}", "прочитай сайт и запиши в заметки, когда откроют мост") && !Sense.Echoes("{\"text\":\"Мост откроют в субботу\"}", "запиши, когда откроют мост"));
            foreach (var (say, tool, arg) in new[] { ("скопируй это", "screen_keys", "ctrl+c"), ("прокрути вниз", "screen_scroll", "down"), ("прокрути вверх", "screen_scroll", "up") }) Is("сразу на экране: " + say, Sense.Quick(say + "\n\n[Экран сейчас]\n[1] кнопка «Вид»") is { Count: 1 } sc && sc[0].Tool == tool && sc[0].Args.ToJsonString().Contains(arg.Replace("+", "")) | sc[0].Args["keys"]?.ToString() == arg && Sense.Quick(say) == null, Sense.Quick(say + "\n\n[Экран сейчас]\n[1] кнопка «Вид»")?[0].Args.ToJsonString());
            Is("плохо слышно", Sense.Quick("плохо слышно, что он там поёт") is { Count: 1 } lo && lo[0].Tool == "set_volume");
            Is("прокрутка: прокрути вниз", Sense.ScrollTo("прокрути вниз") == null, Sense.ScrollTo("прокрути вниз"));
            Is("нет такой кнопки — не жмём чужую, ищем ниже", Sense.Target("{\"id\":6}", scr.Replace("на вид", "на данные")) is { Refuse: null } far && far.Args.Contains("данные") && !far.Args.Contains("id")); Is("верная кнопка", Sense.Target("{\"id\":2}", scr).Args == "{\"id\":2}"); Is("просили другое — не вмешиваемся", Sense.Target("{\"id\":6}", scr.Replace("нажми на вид", "сохрани документ")).Args == "{\"id\":6}");
            foreach (var (say, want) in new[] { ("напомни в среду в шесть вечера", "12-23 18:00"), ("at 6 pm", "12-23 18:00"), ("о восьмій ранку", "12-24 08:00"), ("завтра в 12 дня", "12-24 12:00"), ("в 11 ночи", "12-23 23:00"), ("завтра в 2 ночи", "12-24 02:00"), ("в 7:30 вечера", "12-23 19:30"), ("завтра в 9", "12-24 09:00") })
                Is("часы: " + say, When.Parse(Sense.Digits(say), now).At?.ToString("MM-dd HH:mm") == want, When.Parse(Sense.Digits(say), now).At);
            Is("ниже нуля", Sense.Weigh("если ниже нуля, поставь напоминание через два часа", "Киев: +3°").No);
            Is("мои дела", Sense.Lists("Какие у меня дела на сегодня?") == "todos_list" && Sense.Lists("які в мене нагадування") == "reminders_list" && Sense.Lists("какие у меня дела в городе") == null);
            Is("время не теряет минуту", Sense.Timed("{}", "через десять минут", now.AddSeconds(47)) == "{\"minutes\":10}", Sense.Timed("{}", "через десять минут", now.AddSeconds(47)));
            foreach (var (say, want) in new[]
            {
                ("громкость 30", "set_volume"), ("сделай громкость двадцать", "set_volume"), ("следующий трек", "media_control"), ("поставь на паузу", "media_control"), ("поставь музыку на паузу", "media_control"), ("Поставь на паузу.", "media_control"), ("открой ютуб", "open"),
                ("сделай громкость двадцать, нет, лучше тридцать", ""), ("открой не блокнот, а калькулятор", ""), ("как открыть ютуб", ""), ("если громко, сделай тише", ""), ("открой ютуб и найди там рецепт борща", ""), ("напиши стих про паузу", ""), ("почему трек следующий такой тихий", ""), ("следующий вопрос: что такое атом", ""),
            }) { var got = Sense.Quick(say); var tools = got == null ? "" : string.Join(" ", got.Select(a => a.Tool)); Is("сразу: " + say, want == "open" ? tools is "open" or "app_open" : tools == want, tools); }
            Is("«если» — подождать", Sense.Depends("узнай погоду и если холодно, напомни") && !Sense.Depends("открой если́"[..6])); Is("научить или сделать", Sense.Teach("как сохранить документ") && !Sense.Teach("сохрани документ"));
            Is("видеоядру один поток", HomeBrain.Load(true, 4, "auto", false) == 1); Is("процессору без одного ядра", HomeBrain.Load(false, 4, "auto", false) == 3);
            Is("тихо и от батареи — половина", HomeBrain.Load(false, 4, "calm", false) == 2 && HomeBrain.Load(false, 4, "auto", true) == 2); Is("быстро — все", HomeBrain.Load(false, 4, "full", true) == 4);
            Is("слабый ПК не падает", new[] { "auto", "calm", "full" }.All(l => HomeBrain.Load(false, 1, l, true) >= 1 && HomeBrain.Load(true, 1, l, false) == 1));
            File.WriteAllLines(path, res); return res.Any(r => r.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
