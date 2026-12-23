using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NIsland.Services
{
    public static partial class Ai
    {
        /// <summary>Как разные модели называют одно и то же действие: у них свои привычки из обучения.</summary>
        static readonly Dictionary<string, string> Habits = new()
        {
            ["search"] = "web_search", ["google"] = "web_search", ["google_search"] = "web_search", ["search_web"] = "web_search", ["browser_search"] = "web_search", ["internet_search"] = "web_search",
            ["fetch"] = "web_page", ["web_fetch"] = "web_page", ["read_url"] = "web_page", ["open_app"] = "app_open", ["launch_app"] = "app_open", ["start_app"] = "app_open", ["run_app"] = "app_open", ["open_application"] = "app_open",
            ["open_url"] = "open", ["open_website"] = "open", ["volume"] = "set_volume", ["change_volume"] = "set_volume", ["volume_set"] = "set_volume", ["play_music"] = "media_control", ["media"] = "media_control", ["music_control"] = "media_control",
            ["bash"] = "run_command", ["shell"] = "run_command", ["execute_command"] = "run_command", ["terminal"] = "run_command", ["read_file"] = "file_read", ["write_file"] = "file_write", ["list_files"] = "file_list", ["list_directory"] = "file_list", ["find_file"] = "file_find", ["find_files"] = "file_find", ["search_files"] = "file_find",
            ["reminder"] = "reminder_add", ["add_reminder"] = "reminder_add", ["create_reminder"] = "reminder_add", ["set_reminder"] = "reminder_add", ["remind"] = "reminder_add", ["timer"] = "timer_start", ["set_timer"] = "timer_start", ["start_timer"] = "timer_start", ["add_note"] = "note_add", ["create_note"] = "note_add", ["add_todo"] = "todo_add", ["create_todo"] = "todo_add", ["add_task"] = "todo_add",
            ["get_weather"] = "weather", ["ask"] = "ask_user", ["click"] = "screen_click", ["type"] = "screen_type", ["type_text"] = "screen_type", ["press_key"] = "screen_keys", ["scroll"] = "screen_scroll", ["look"] = "screen_look", ["take_screenshot"] = "screenshot",
        };

        /// <summary>Имя инструмента, как его написала модель → имя из списка; null — такого нет.</summary>
        internal static string ToolName(string name, ICollection<string> names)
        {
            name = Regex.Replace((name ?? "").Trim(), @"^(functions?|tools?|default_api|default|namespace)[.:/]", "");
            name = Regex.Replace(name, @":\d+$", "");
            if (names.Contains(name)) return name;
            var low = Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", "_").Replace('-', '_').Replace('.', '_').ToLowerInvariant();
            return names.FirstOrDefault(n => n.Replace('-', '_').Equals(low, StringComparison.OrdinalIgnoreCase)) ?? (Habits.TryGetValue(low, out var usual) && names.Contains(usual) ? usual : null);
        }

        /// <summary>
        /// Почти правильный JSON → правильный. Небольшие модели забывают закрыть скобку, пишут True, одинарные кавычки,
        /// путь с одиночными «\» и переносы строк прямо внутри кавычек. null — спасти нечего.
        /// </summary>
        internal static JsonNode Mend(string s)
        {
            s = Regex.Replace((s ?? "").Trim(), @"\A```\w*\s*|\s*```\z", "").Trim();
            if (s == "") return null;
            static JsonNode Try(string x) { try { return JsonNode.Parse(x, documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); } catch (JsonException) { return null; } }
            // C:\new\table — законный JSON, но «\n» и «\t» внутри пути были бы переводом строки и табуляцией
            var path = Regex.Replace(s, @"(?<="")[A-Za-z]:\\(?!\\)[^""]*", m => Regex.Replace(m.Value, @"(?<!\\)\\(?!\\)", @"\\"));
            if (Try(path) is { } fine) return fine;
            var b = new StringBuilder();
            var open = new Stack<char>();
            char quote = '\0';
            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                if (quote != '\0')
                {
                    if (c == '\\' && i + 1 < path.Length)
                    {
                        char n = path[++i];
                        if (n == '\'') b.Append('\''); else if ("\"\\/bfnrtu".Contains(n)) b.Append('\\').Append(n); else b.Append(@"\\").Append(n);
                    }
                    else if (c == quote || quote == '“' && c == '”') { b.Append('"'); quote = '\0'; }
                    else if (c == '"') b.Append("\\\"");
                    else if (c == '\n') b.Append("\\n");
                    else if (c == '\r') { }
                    else if (c == '\t') b.Append("\\t");
                    else b.Append(c);
                    continue;
                }
                if (c is '"' or '\'' or '“') { quote = c; b.Append('"'); }
                else if (c is '{' or '[') { open.Push(c == '{' ? '}' : ']'); b.Append(c); }
                else if (c is '}' or ']')
                {
                    if (open.Count == 0) break;   // лишняя скобка в конце
                    b.Append(open.Pop());
                    if (open.Count == 0) break;
                }
                else if (char.IsLetter(c))
                {
                    int j = i; while (j < path.Length && (char.IsLetterOrDigit(path[j]) || path[j] == '_')) j++;
                    var word = path[i..j]; i = j - 1;
                    b.Append(word switch { "True" or "true" => "true", "False" or "false" => "false", "None" or "null" or "undefined" => "null", _ => char.IsDigit(b.Length > 0 ? b[^1] : ' ') ? word : "\"" + word + "\"" });
                }
                else b.Append(c);
            }
            if (quote != '\0') b.Append('"');
            var tail = Regex.Replace(b.ToString().TrimEnd(), @"[,:]\z", m => m.Value == ":" ? ":null" : "");
            while (open.Count > 0) tail += open.Pop();
            return Try(tail);
        }

        /// <summary>
        /// Текст ответа с вызовами внутри. Наш вид — «&lt;call&gt;{…}&lt;/call&gt;», но модели часто пишут так, как их учили: Qwen, GLM, DeepSeek, Kimi, Mistral, Llama, gpt-oss — у каждой своя разметка,
        /// и при любом сбое на сервере она приходит прямо в тексте. Пользователю показываем только слова; вызов отдаём, как только он закрылся.
        /// </summary>
        internal sealed class TextCalls
        {
            /// <summary>Close = null — до конца ответа.</summary>
            static readonly (string Open, string Close)[] Marks =
            {
                ("<call>", "</call>"), ("<tool_call>", "</tool_call>"), ("<function_call>", "</function_call>"), ("<function=", "</function>"), ("<invoke ", "</invoke>"),
                ("<｜DSML｜invoke ", "</｜DSML｜invoke>"), ("<|DSML|invoke ", "</|DSML|invoke>"), ("[TOOL_CALLS]", null), ("<|python_tag|>", null), ("<|tool_call_begin|>", "<|tool_call_end|>"), ("<｜tool▁call▁begin｜>", "<｜tool▁call▁end｜>"),
                ("<|channel|>commentary to=", "<|call|>"), ("```tool_call\n", "```"), ("```json\n{\"tool\"", "```"), ("```json\n{\n  \"tool\"", "```"), ("```json\n{\"name\"", "```"), ("```json\n{\n  \"name\"", "```"), ("```\n{\"tool\"", "```"),
            };
            /// <summary>Обёртки вокруг вызовов: сами по себе ничего не значат.</summary>
            static readonly string[] Noise =
            {
                "<function_calls>", "</function_calls>", "<｜DSML｜function_calls>", "</｜DSML｜function_calls>", "<｜DSML｜tool_calls>", "</｜DSML｜tool_calls>", "<|DSML|function_calls>", "</|DSML|function_calls>", "<|tool_calls_section_begin|>", "<|tool_calls_section_end|>",
                "<｜tool▁calls▁begin｜>", "<｜tool▁calls▁end｜>", "<｜end▁of▁sentence｜>", "<|im_end|>", "<|eot_id|>",
            };
            readonly HashSet<string> _names;
            readonly Action<string> _say;
            readonly Action<AiCall> _call;
            readonly StringBuilder _shown = new();
            string _tail = "";
            int _made;
            public TextCalls(HashSet<string> names, Action<string> say, Action<AiCall> call) { _names = names; _say = say; _call = call; }

            void Say(string s) { if (s == "") return; _shown.Append(s); _say?.Invoke(s); }

            public void Add(string piece)
            {
                if (_names.Count == 0) { Say(piece); return; }
                _tail += piece;
                while (_tail != "")
                {
                    // весь ответ — один голый JSON: ждём, пока закончится, и только потом решаем, вызов это или текст
                    if (_shown.Length == 0 && _made == 0 && Regex.IsMatch(_tail, @"\A\s*(\{\s*(""(tool|name)?\w{0,4}""?)?|\{\s*""(tool|name)""[\s\S]*)\z")) return;
                    if (_made == 0 && Edge && Bare(_tail)) return;
                    int at = -1; string close = null, open = null; bool noise = false;
                    foreach (var (o, c) in Marks) { int i = _tail.IndexOf(o, StringComparison.Ordinal); if (i >= 0 && (at < 0 || i < at)) (at, open, close, noise) = (i, o, c, false); }
                    foreach (var o in Noise) { int i = _tail.IndexOf(o, StringComparison.Ordinal); if (i >= 0 && (at < 0 || i < at)) (at, open, close, noise) = (i, o, null, true); }
                    if (at < 0)
                    {
                        // хвост может оказаться началом метки — придержим его до следующего куска
                        int keep = Hold(_tail);
                        Say(_tail[..keep]);
                        _tail = _tail[keep..];
                        return;
                    }
                    Say(_tail[..at]);
                    _tail = _tail[at..];
                    if (noise) { _tail = _tail[open.Length..]; continue; }
                    int end = close == null ? -1 : _tail.IndexOf(close, open.Length, StringComparison.Ordinal);
                    if (end < 0) return;
                    var whole = _tail[..(end + close.Length)];
                    var inside = _tail[open.Length..end];
                    _tail = _tail[whole.Length..];
                    Take(open, inside, whole);
                }
            }

            /// <summary>Маленькие модели иногда пишут вызов просто словом: «set_volume{percent:30}». Ответ, который так начинается, придержим до конца.</summary>
            bool Edge => _shown.ToString().TrimEnd(' ') is var s && (s == "" || ".!?:…\n".Contains(s[^1]));
            bool Bare(string s)
            {
                var m = Regex.Match(s, @"\A\s*(?:call:)?([a-z_]{2,40})(\s*[{(])?"); if (!m.Success) return s.Trim() is "" or "c" ;
                return m.Groups[2].Success ? _names.Contains(m.Groups[1].Value) : m.Length == s.Length && _names.Any(n => n.StartsWith(m.Groups[1].Value, StringComparison.Ordinal) || "call".StartsWith(m.Groups[1].Value));
            }

            /// <summary>Ответ целиком из таких вызовов, по одному или подряд. Есть что-то ещё — это обычный текст.</summary>
            List<(string Name, JsonNode Args)> Plain(string s)
            {
                var res = new List<(string, JsonNode)>(); s = s.Replace("<|\"|>", "\"").Trim();
                while (s != "")
                {
                    var m = Regex.Match(s, @"\A(?:call:)?([a-z_]{2,40})\s*([{(])"); if (!m.Success || !_names.Contains(m.Groups[1].Value)) return null;
                    char open = m.Groups[2].Value[0], shut = open == '{' ? '}' : ')'; int i = m.Length, deep = 1; bool quoted = false;
                    for (; i < s.Length && deep > 0; i++) { if (s[i] == '"' && s[i - 1] != '\\') quoted = !quoted; else if (!quoted) deep += s[i] == open ? 1 : s[i] == shut ? -1 : 0; }
                    var inside = s[m.Length..(deep == 0 ? i - 1 : i)].Trim(); var args = Mend("{" + inside + "}") as JsonObject;
                    if (args == null)
                    {
                        // значения без кавычек: name: гугл диск, percent=30
                        args = new JsonObject(); foreach (Match p in Regex.Matches(inside, @"(\w+)\s*[:=]\s*(""[^""]*""|[\s\S]*?)\s*(?=,\s*\w+\s*[:=]|\z)")) args[p.Groups[1].Value] = Value(p.Groups[2].Value.Trim('"', '\''), false);
                        if (args.Count == 0 && inside != "") return null;
                    }
                    res.Add((m.Groups[1].Value, args)); s = s[i..].TrimStart(' ', '\n', '\r', ';', ',');
                }
                return res;
            }

            /// <summary>С какого места хвост похож на начало метки.</summary>
            int Hold(string s)
            {
                // «Сейчас сделаю. app_open{name:Блокнот}»: вызов словом после законченной фразы
                if (_made == 0) foreach (Match m in Regex.Matches(s, @"(?<=[.!?:…\n]\s*)(?:call:)?[a-z_]{2,40}(?:\s*[{(]|\z)")) if (Bare(s[m.Index..])) return m.Index;
                for (int i = Math.Max(0, s.Length - 34); i < s.Length; i++)
                {
                    if (s[i] is not ('<' or '[' or '`')) continue;
                    var end = s[i..];
                    if (Marks.Any(m => m.Open.StartsWith(end, StringComparison.Ordinal)) || Noise.Any(m => m.StartsWith(end, StringComparison.Ordinal))) return i;
                }
                return s.Length;
            }

            void Take(string open, string inside, string whole)
            {
                var got = Read(open, inside);
                // пример кода с похожим JSON — это текст ответа, а не вызов
                if (open.StartsWith("```") && !got.Any(x => ToolName(x.Name, _names) != null)) { Say(whole); return; }
                if (got.Count == 0) { Send("?", null); return; }
                foreach (var (name, args) in got) Send(name, args);
            }

            public bool Empty => _shown.Length == 0 && _tail == "" && _made == 0;

            void Send(string name, JsonNode args)
            {
                _made++;
                if (args is JsonValue v && v.TryGetValue<string>(out var inner)) args = Mend(inner) ?? (inner.Trim() == "" ? new JsonObject() : null);
                _call(new AiCall("t" + Guid.NewGuid().ToString("N")[..8], ToolName(name, _names) ?? name, args is JsonObject ? args.ToJsonString(Raw) : "{}", Broken: args is not JsonObject));
            }

            static List<(string Name, JsonNode Args)> Read(string open, string s)
            {
                var res = new List<(string, JsonNode)>();
                Match m;
                if (open == "[TOOL_CALLS]")
                {
                    foreach (var one in s.Split("[TOOL_CALLS]", StringSplitOptions.RemoveEmptyEntries))
                        if (one.TrimStart().StartsWith('[')) FromJson(Mend(one), res);
                        else if ((m = Regex.Match(one, @"\A\s*([\w.\-]+)\s*(?:\[CALL_ID\]\w+)?\s*(?:\[ARGS\])?\s*(\{[\s\S]*)")).Success) res.Add((m.Groups[1].Value, Mend(m.Groups[2].Value)));
                }
                else if (open == "<|python_tag|>") { foreach (var one in Regex.Split(s.Replace("<|eom_id|>", ""), @"(?<=\})\s*;\s*(?=\{)")) FromJson(Mend(one), res); }
                else if (open.StartsWith("<|channel|>")) { if ((m = Regex.Match(s, @"\A\s*([\w.\-]+)[\s\S]*?<\|message\|>([\s\S]*)")).Success) res.Add((m.Groups[1].Value, Mend(m.Groups[2].Value))); }
                else if (open == "<|tool_call_begin|>") { if ((m = Regex.Match(s, @"\A\s*([\w.\-]+)(?::\d+)?\s*<\|tool_call_argument_begin\|>([\s\S]*)")).Success) res.Add((m.Groups[1].Value, Mend(m.Groups[2].Value))); }
                else if (open.Contains("tool▁call"))
                {
                    var two = s.Split("<｜tool▁sep｜>", 2);
                    if (two.Length == 2 && two[0].Trim() is not ("" or "function")) res.Add((two[0].Trim(), Mend(two[1])));
                    else if ((m = Regex.Match(two[^1], @"\A\s*([\w.\-]+)\s*([\s\S]*)")).Success) res.Add((m.Groups[1].Value, Mend(m.Groups[2].Value)));
                }
                else if (open.Contains("invoke"))
                {
                    if (!(m = Regex.Match(s, @"\A\s*name\s*=\s*""?([^"">]+)""?[^>]*>?([\s\S]*)")).Success) return res;
                    var o = new JsonObject();
                    foreach (Match p in Regex.Matches(m.Groups[2].Value, @"<(?:[｜|]DSML[｜|])?parameter\s+name\s*=\s*""([^""]+)""([^>]*)>([\s\S]*?)</(?:[｜|]DSML[｜|])?parameter>")) o[p.Groups[1].Value] = Value(p.Groups[3].Value, p.Groups[2].Value.Contains("string=\"true\""));
                    res.Add((m.Groups[1].Value, o.Count == 0 && m.Groups[2].Value.Trim().StartsWith('{') ? Mend(m.Groups[2].Value) : o));
                }
                else if (open == "<function=" || s.Contains("<function="))
                {
                    if (open != "<function=") s = s[(s.IndexOf("<function=", StringComparison.Ordinal) + 10)..];
                    int gt = s.IndexOf('>');
                    if (gt < 0) return res;
                    var body = s[(gt + 1)..].Replace("</function>", "");
                    var o = new JsonObject();
                    foreach (Match p in Regex.Matches(body, @"<parameter=([^>]+)>([\s\S]*?)(?:</parameter>|(?=<parameter=)|\z)")) o[p.Groups[1].Value.Trim()] = Value(p.Groups[2].Value, false);
                    res.Add((s[..gt].Trim(), o.Count > 0 ? o : body.Trim() == "" ? new JsonObject() : Mend(body)));
                }
                else if (s.Contains("<arg_key>"))
                {
                    var o = new JsonObject();
                    foreach (Match p in Regex.Matches(s, @"<arg_key>([\s\S]*?)</arg_key>\s*<arg_value>([\s\S]*?)</arg_value>")) o[p.Groups[1].Value.Trim()] = Value(p.Groups[2].Value, false);
                    res.Add((s[..s.IndexOf("<arg_key>", StringComparison.Ordinal)].Trim(), o));
                }
                else FromJson(Mend(open.StartsWith("```") ? open[(open.IndexOf('\n') + 1)..] + s : s), res);
                return res;
            }

            static JsonNode Value(string s, bool text)
            {
                s = s.Trim('\r', '\n');
                if (!text && s.Trim() is { Length: > 0 } t && (t[0] is '{' or '[' or '-' || char.IsDigit(t[0]) || t is "true" or "false" or "null")) try { return JsonNode.Parse(t); } catch (JsonException) { }
                return s;
            }

            /// <summary>{"tool":"имя","args":{…}}, а также name/arguments/parameters, {"function":{…}} и список вызовов.</summary>
            static void FromJson(JsonNode n, List<(string, JsonNode)> res)
            {
                if (n is JsonArray many) { foreach (var x in many) FromJson(x, res); return; }
                if (n is not JsonObject o) return;
                if (o["function"] is JsonObject f) o = f;
                var name = new[] { "tool", "name", "function", "tool_name", "recipient_name" }.Select(k => o[k] as JsonValue).Select(v => v != null && v.TryGetValue<string>(out var s) ? s : null).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                if (name == null) return;
                var args = new[] { "args", "arguments", "parameters", "input", "tool_input" }.Select(k => o[k]).FirstOrDefault(x => x != null);
                if (args == null)
                {
                    // параметры прямо рядом с именем: {"tool":"open","target":"…"}
                    var rest = new JsonObject();
                    foreach (var (k, v) in o) if (k is not ("tool" or "name" or "tool_name" or "recipient_name" or "id" or "type")) rest[k] = v?.DeepClone();
                    args = rest;
                }
                res.Add((name, args));
            }

            public string End()
            {
                if (_names.Count > 0 && _tail != "")
                {
                    // модель забыла закрыть метку — если внутри целый JSON, вызов всё равно понятен
                    var tail = _tail; _tail = "";
                    var mark = Marks.FirstOrDefault(m => tail.StartsWith(m.Open, StringComparison.Ordinal));
                    if (mark.Open != null) Take(mark.Open, tail[mark.Open.Length..], tail);
                    else if (_made == 0 && Edge && Plain(tail) is { Count: > 0 } plain) foreach (var (name, args) in plain) Send(name, args);
                    else if (tail.TrimStart().StartsWith('{') && _shown.Length == 0)
                    {
                        var got = new List<(string Name, JsonNode Args)>();
                        FromJson(Mend(tail), got);
                        if (got.Count == 1 && ToolName(got[0].Name, _names) != null) Send(got[0].Name, got[0].Args); else Say(tail);
                    }
                    else if (!Marks.Any(m => m.Open.StartsWith(tail, StringComparison.Ordinal) && tail.Length > 3)) Say(tail);
                }
                return _shown.ToString().Trim();
            }
        }
    }
}
