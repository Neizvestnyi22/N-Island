using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Короткий вид просьбы — для моделей поменьше: бесплатных без ключа и тех, что работают на самом компьютере.
    /// Длинные правила и сотня инструментов сбивают их с толку: они начинают рассказывать вместо того, чтобы делать.
    /// Оставляем суть, несколько подходящих инструментов и только нужное с экрана — выходит и точнее, и быстрее.
    /// </summary>
    static partial class Ai
    {
        /// <summary>0 — как есть, 1 — коротко, 2 — всё вместе в тысячу знаков (OVH без ключа длиннее не принимает).</summary>
        internal static int Small(AiProvider p, string model = null)
        {
            if (p.Key == "ovh" && !HasKey(p)) return 2;
            if (p.Key is "free" or "llm7") return 1;
            if (!Local(p)) return 0;
            return Size(model ?? Model(p)) is > 0 and < 20 ? 1 : 0;
        }

        /// <summary>Сколько в модели миллиардов параметров, если это видно из названия; 0 — неизвестно.</summary>
        internal static double Size(string model)
        {
            var m = Regex.Match((model ?? "").ToLowerInvariant(), @"(?:^|[^a-z0-9.])e?(\d{1,3}(?:\.\d+)?)\s*b(?![a-z0-9])");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        }

        /// <summary>Правила покороче для этой работы; пусто — обычные.</summary>
        internal static readonly AsyncLocal<string> ShortRules = new();
        const string Do = "Ты управляешь компьютером человека. Просьбу выполняй вызовом инструмента, а не словами. Несколько дел — несколько вызовов. Не выдумывай результат. Отвечай одной короткой фразой на языке человека.";
        internal const string DoAloud = "Ты слышишь человека и управляешь его компьютером. Просьбу выполняй вызовом инструмента, а не словами. Несколько дел — несколько вызовов. Говорят не с тобой (другому человеку, обрывок) — ничего не вызывай, ответь «—». «Покажи», «как сделать» — guide. Отвечай одной короткой фразой.";

        /// <summary>Что инструмент делает — в двух словах, и по каким словам просьбы он нужен.</summary>
        static readonly Dictionary<string, (string About, string Words)> Gist = new()
        {
            ["set_volume"] = ("громкость ПК 0–100; тише и громче — примерно на 15", "слышно|чути|громк|громч|тише|тихо|звук|гучн|голосн|тихіш|убавь|прибавь|volume|loud|quiet|mute|turn (?:it |this |that )?(?:up|down)"),
            ["media_control"] = ("плеер: next — следующая (skip), previous — предыдущая, pause, play", "skip|музык|трек|песн|пісн|пауз|плеер|включи что|следующ|предыдущ|наступн|попередн|music|song|track|pause|next|play"),
            ["app_open"] = ("открыть программу", "откро|відкр|запуст|калькулятор|блокнот|open|launch|start"),
            ["browser_open"] = ("открыть сайт или видео", "сайт|браузер|ютуб|youtube|google|вкладк|видео|відео"),
            ["picture_make"] = ("нарисовать картинку по описанию", "нарисуй|намалюй|картинк|иллюстрац|ілюстрац|draw|picture of"),
            ["web_search"] = ("поиск в интернете: цены, новости, факты", "найди|знайди|интернет|інтернет|поищ|пошук|цен|цін|сколько стоит|скільки кошту|новост|новин|билет|квит|курс|search|find|price|news"),
            ["web_page"] = ("прочитать страницу", "https?:|страниц|сторінк"),
            ["weather"] = ("погода", "погод|дождь|дощ|температур|weather|rain"),
            ["reminder_add"] = ("напоминание через minutes минут", "напомн|нагада|разбуд|через .*(минут|час|хвил|годин)|remind"),
            ["timer_start"] = ("таймер", "таймер|засек|timer"),
            ["note_add"] = ("записать заметку", "запиш|заметк|нотатк|note"),
            ["todo_add"] = ("добавить дело в список", "задач|список дел|завдан|купить|todo|task"),
            ["todos_list"] = ("показать список дел", "какие.*дел|мои дел|мої справ|які.*справ|список дел|что у меня|що в мене|план|my tasks|to-?do list|agenda"),
            ["reminders_list"] = ("показать напоминания", "какие.*напомин|мои напомин|які.*нагадув|what reminders"),
            ["window_do"] = ("окно: minimize, maximize, close, left, right", "окно|вікно|сверни|розгорни|разверни|згорни|закрой|закрий|window|close|minimize"),
            ["guide"] = ("урок на экране: куда нажимать, по шагам", "покажи|как |як |научи|навчи|где |де |how|show me|where"),
            ["app_help"] = ("узнать, как сделать это в программе", "как |як |где |де |how"),
            ["screen_click"] = ("нажать элемент экрана по id", "нажми|натисни|кликни|клікни|выбери|вибери|переключи|перейди на|click|press"),
            ["screen_type"] = ("напечатать текст в поле", "напечатай|надрукуй|введи|напиши|впиши|type|write"),
            ["screen_scroll"] = ("прокрутить: down, up", "прокрут|пролист|листай|гортай|вниз|вверх|scroll"),
            ["screen_keys"] = ("нажать клавиши: сохранить ctrl+s, отменить действие ctrl+z, копировать ctrl+c", "клавиш|ctrl|скопируй|вставь|отмени|сохрани|копіюй|збережи|save|copy|undo"),
            ["file_find"] = ("найти файл", "файл|документ|папк|file|folder"),
            ["song_info"] = ("что за песня играет", "что за песн|кто поёт|что играет|що грає|хто співає|what song"),
            ["settings_set"] = ("настройка островка", "настройк|налаштуван|тема|setting"),
            ["ask_user"] = ("уточнить у человека", ""),
            ["linux_run"] = ("команда или Python в отдельном Linux", "посчитай|порахуй|вычисл|график|графік|python|код|code|calculate|chart|plot"),
        };
        static readonly string[] Usual = { "app_open", "web_search", "set_volume", "media_control", "browser_open", "reminder_add", "note_add", "guide", "weather", "window_do" };

        /// <summary>Похоже ли это на просьбу что-то сделать: тогда ответ без единого вызова — пустые слова.</summary>
        internal static bool Wants(string ask) { var low = ask.ToLowerInvariant(); return Gist.Any(g => g.Key is not ("app_help" or "guide" or "web_search" or "file_find" or "settings_set") && g.Value.Words != "" && Regex.IsMatch(low, @"(?:^|[^а-яёіїєґa-z])(?:" + g.Value.Words + ")")); }

        /// <summary>Инструменты под просьбу, самые вероятные первыми.</summary>
        internal static List<AiTool> Likely(IReadOnlyList<AiTool> tools, string ask, int most)
        {
            var low = ask.ToLowerInvariant();
            // просят сделать, а не научить: урок и справка только собьют
            if (!Sense.Teach(ask) && tools.Any(t => t.Name == "screen_click")) tools = tools.Where(t => t.Name is not ("guide" or "app_help" or "screen_tour" or "screen_draw")).ToList();
            var near = Rust.Seek(ask, tools.Select(t => t.Title + " " + t.Desc).ToList());
            double Score(int i)
            {
                var n = tools[i].Name;
                double s = near[i];
                if (Gist.TryGetValue(n, out var g) && g.Words != "" && Regex.IsMatch(low, g.Words)) s += 3;
                int u = Array.IndexOf(Usual, n);
                return s + (u >= 0 ? 0.9 - u * 0.05 : 0);
            }
            return Enumerable.Range(0, tools.Count).Where(i => tools[i].Name != "more_tools").Select(i => (i, s: Score(i))).OrderByDescending(x => x.s).Take(most).Select(x => tools[x.i]).ToList();
        }

        /// <summary>Начало списка всегда одинаковое, под просьбу меняется только хвост: своя модель помнит прочитанное и не читает его заново — ответ быстрее, нагрузка меньше.</summary>
        static readonly string[] Same = { "app_open", "browser_open", "media_control", "set_volume", "web_search" };
        static readonly string[] Seen = { "screen_click", "screen_keys", "screen_type", "screen_scroll" };
        internal static List<AiTool> Steady(List<AiTool> likely, IReadOnlyList<AiTool> all, bool screen = false)
        {
            var head = (screen ? Seen : Same).Select(n => all.FirstOrDefault(t => t.Name == n)).Where(t => t != null).ToList();
            return head.Concat(likely.Where(t => !head.Contains(t)).Take(9 - head.Count)).ToList();
        }

        /// <summary>Инструмент с одной строкой описания и без необязательных мелочей.</summary>
        static AiTool Lean(AiTool t)
        {
            var schema = new JsonObject { ["type"] = "object" };
            var props = new JsonObject(); var req = (t.Schema["required"] as JsonArray)?.Select(x => (string)x).ToHashSet() ?? new();
            foreach (var (k, v) in (t.Schema["properties"] as JsonObject ?? new()).ToList())
            {
                var c = v.DeepClone().AsObject();
                if ((string)c["description"] is { Length: > 70 } d) c["description"] = d[..70];
                props[k] = c;
            }
            schema["properties"] = props;
            if (req.Count > 0) schema["required"] = new JsonArray(req.Select(x => (JsonNode)x).ToArray());
            return t with { Desc = Gist.TryGetValue(t.Name, out var g) ? g.About : Cut(t.Desc, 90), Schema = schema };
        }

        static string Cut(string s, int most) => s.Length <= most ? s : s[..most].TrimEnd() + "…";

        static string Signature(AiTool t)
        {
            var req = (t.Schema["required"] as JsonArray)?.Select(x => (string)x).ToHashSet() ?? new();
            var ps = (t.Schema["properties"] as JsonObject)?.Select(x => x.Key).ToList() ?? new();
            var main = ps.Where(k => req.Contains(k) || k is "percent" or "minutes" or "id" or "action").ToList();
            if (main.Count == 0) main = ps.Take(1).ToList();
            return $"{t.Name}({string.Join(",", main)}) {(Gist.TryGetValue(t.Name, out var g) ? g.About : t.Title.ToLowerInvariant())}";
        }

        /// <summary>
        /// Просьба человека отдельно от описания экрана: первая часть важна целиком, из второй хватит строк, похожих на просьбу.
        /// </summary>
        internal static string Near(string text, int most)
        {
            if (text.Length <= most) return text;
            int at = text.IndexOf("[Экран сейчас", StringComparison.Ordinal);
            if (at < 0) return text[..(most * 2 / 3)] + " … " + text[^(most / 3 - 3)..];
            var ask = text[..at].Trim();
            if (ask.Length > most) return ask[..most];
            var lines = text[at..].Split('\n').Skip(1).Where(l => l.Trim() != "").ToList();
            var near = Rust.Seek(ask, lines);
            var take = new HashSet<int>(); int left = most - ask.Length - 12;
            foreach (var i in Enumerable.Range(0, lines.Count).OrderByDescending(i => i == 0 ? 99 : near[i])) if (lines[i].Length + 1 <= left) { take.Add(i); left -= lines[i].Length + 1; }
            return take.Count == 0 ? ask : ask + "\nЭкран:\n" + string.Join("\n", lines.Where((_, i) => take.Contains(i)));
        }

        /// <summary>Просили ли вообще об этом: «разогрей суп» — не про громкость.</summary>
        internal static bool Fits(string tool, string ask) => !Gist.TryGetValue(tool, out var g) || Regex.IsMatch(Sense.Digits(ask).ToLowerInvariant(), g.Words + @"|\d");

        /// <summary>Собирает короткий вид. null — не поместилось: пусть ответит другая служба.</summary>
        internal static (string System, List<AiMsg> Msgs, List<AiTool> Tools, bool Text)? Pack(int small, IReadOnlyList<AiMsg> msgs, IReadOnlyList<AiTool> tools, string memory)
        {
            int last = -1;
            for (int i = msgs.Count - 1; i >= 0; i--) if (msgs[i].Role == "user" && !msgs[i].Service) { last = i; break; }
            if (last < 0) return null;
            var ask = msgs[last].Text;
            var plain = ask.IndexOf("[Экран сейчас", StringComparison.Ordinal) is > 0 and var cut ? ask[..cut] : ask;
            var rules = Sense.Language(plain) ? "Ты переводчик. Напиши только сам перевод на названный язык, больше ничего." : ShortRules.Value ?? Do;
            if (tools != null && Sense.Language(plain)) tools = null;
            // перевод: ни экран, ни инструменты, ни правила помощника не нужны
            if (Sense.Translate(plain) is { } easy) return (rules, new() { new("user", easy) }, null, false);
            // программа уже перед глазами: «сохрани документ» — это нажать, а не открыть её ещё раз
            if (tools != null && ask.Length > plain.Length && !Regex.IsMatch(plain.ToLowerInvariant(), Gist["app_open"].Words + "|" + Gist["browser_open"].Words + "|включи|увімкни")) tools = tools.Where(t => t.Name is not ("app_open" or "browser_open" or "open" or "screen_look")).ToList();
            if (tools is not { Count: > 0 })
            {
                if (small == 1) return null;
                // просто разговор: сколько последних реплик влезет
                const string talk = "Отвечай по делу и на языке человека.";
                if (ask.Length > 800) return null;
                var keep = new List<AiMsg> { new("user", ask) }; int room = 950 - talk.Length - ask.Length;
                for (int i = last - 1; i >= 0 && msgs[i].Text.Length < room; i--) if (msgs[i].Text != "" && msgs[i].Role is "user" or "assistant") { keep.Insert(0, new AiMsg(msgs[i].Role, msgs[i].Text)); room -= msgs[i].Text.Length; }
                return (talk, keep, null, false);
            }
            if (small == 1)
            {
                var few = Steady(Likely(tools, plain, 12), tools, ask.Length > plain.Length && !tools.Any(t => t.Name == "app_open") && !Sense.Teach(plain)).Select(Lean).ToList();
                // разговор до просьбы — последние реплики; вызовы и ответы этой просьбы — все, но короче
                var past = msgs.Take(last).Where(m => m.Role is "user" or "assistant" && m.Calls is not { Count: > 0 } && m.Text != "").TakeLast(4).Select(m => new AiMsg(m.Role, Cut(m.Text, 500)));
                var now = msgs.Skip(last + 1).Select(m => m.Text.Length <= 2600 ? m : new AiMsg(m.Role, m.Text[..2600] + "…") { Calls = m.Calls, CallId = m.CallId, Tool = m.Tool, Failed = m.Failed, Parts = m.Parts, Raw = m.Raw, RawKind = m.RawKind });
                return (rules + memory, past.Append(new AiMsg("user", Near(ask, 1800)) { Parts = msgs[last].Parts }).Concat(now).ToList(), few, false);
            }
            const string how = " Вызов — строка <call>{\"tool\":\"имя\",\"args\":{…}}</call>, больше ничего не пиши.\n";
            var did = new StringBuilder();
            foreach (var m in msgs.Skip(last + 1)) if (m.Role == "tool") did.Append('\n').Append(m.Tool).Append(" → ").Append(m.Text.Replace('\n', ' '));
            // сделанное длиннее — это уже чтение, а не простая команда
            if (did.Length > 330 || plain.Length > 420) return null;
            var sys = new StringBuilder(rules).Append(how);
            var body = Near(ask.Replace("Человек сказал: ", "").Replace("\n\nНа экран смотреть не разрешено.", ""), did.Length > 0 ? 260 : 400);
            if (did.Length > 0) body += "\nУже сделано:" + did + "\nНичего больше не нужно — ответь словами.";
            if (msgs.Skip(last + 1).Any(m => m.Service)) body += "\nТы ещё ничего не вызвал — вызови сейчас.";
            var use = new List<AiTool>();
            var likely = Likely(tools, plain, 12);
            if (likely[0].Name is "guide" or "app_help" or "file_write" or "linux_run") return null;   // тут нужны подробности
            foreach (var t in likely) { var s = Signature(t); if (sys.Length + s.Length + 1 + body.Length > 960) continue; sys.Append(s).Append('\n'); use.Add(t); }
            return use.Count < 3 ? null : (sys.ToString(), new() { new AiMsg("user", body) }, use, true);
        }
    }
}
