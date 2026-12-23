using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Плагины для чата и Slipstream. Форматы — общепринятые, поэтому подходит то, что уже есть у людей:
    /// сервер MCP (адрес или команда), папка плагина Claude Code (.claude-plugin, skills/*/SKILL.md, .mcp.json) и просто папка с plugin.json, где инструмент — запрос или команда.
    /// </summary>
    public static class Plugins
    {
        /// <param name="Reads">Только читает. Danger — удаляет, платит или отправляет.</param>
        sealed record Ready(PluginCfg P, string Name, string Title, string Desc, JsonObject Schema, bool Reads, bool Danger, Func<string, CancellationToken, Task<object>> Run);
        public sealed record Skill(PluginCfg P, string Name, string Desc, string File);

        static List<PluginCfg> All => Store.Settings.Plugins ??= new();
        static readonly Dictionary<string, McpLink> Links = new();
        static readonly Dictionary<string, (long Stamp, List<Ready> Tools, List<Skill> Skills, string Say)> Folders = new();
        static readonly object Gate = new();
        public static event Action Changed;
        static void Tell() { Store.SaveSettings(); Changed?.Invoke(); }

        /// <summary>Готовый набор: официальные серверы, которым не нужен ключ.</summary>
        public static readonly (string Name, string Url, string About)[] Known =
        {
            ("DeepWiki", "https://mcp.deepwiki.com/mcp", "Вопросы по любому открытому проекту на GitHub"),
            ("Context7", "https://mcp.context7.com/mcp", "Свежая документация библиотек"),
            ("Microsoft Learn", "https://learn.microsoft.com/api/mcp", "Справка Microsoft: Windows, Office, Azure"),
            ("Hugging Face", "https://huggingface.co/mcp", "Модели, наборы данных и статьи"),
            ("Exa", "https://mcp.exa.ai/mcp", "Поиск в интернете"),
        };

        // ---- добавить и убрать

        public static string Slug(string s)
        {
            const string ru = "абвгґдеєёжзиіїйклмнопрстуфхцчшщъыьэюя"; var la = "a b v g g d e e e zh z i i i y k l m n o p r s t u f h c ch sh sch _ y _ e yu ya".Split(' ');
            var b = new StringBuilder();
            foreach (var c in (s ?? "").ToLowerInvariant()) { int i = ru.IndexOf(c); b.Append(i >= 0 ? la[i].Trim('_') : c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c.ToString() : "_"); }
            var res = Regex.Replace(b.ToString(), "_+", "_").Trim('_');
            return res == "" ? "plugin" : res.Length > 20 ? res[..20].Trim('_') : res;
        }

        /// <summary>what — адрес, команда, папка или кусок настроек «mcpServers» из инструкции. Возвращает добавленные.</summary>
        public static async Task<List<PluginCfg>> Add(string name, string what, string key, CancellationToken ct = default)
        {
            what = (what ?? "").Trim().Trim('"');
            var made = new List<PluginCfg>();
            if (what == "") throw new InvalidOperationException("Вставь адрес, команду, папку или настройки mcpServers");
            if (what.StartsWith('{')) made.AddRange(FromConfig(what, null));
            else if (Directory.Exists(what)) made.Add(new PluginCfg { Name = name, Kind = "folder", Dir = Path.GetFullPath(what) });
            else if (Regex.IsMatch(what, "^https?://", RegexOptions.IgnoreCase)) made.Add(new PluginCfg { Name = name, Kind = "http", Url = what, Headers = Seal(string.IsNullOrWhiteSpace(key) ? "" : key.Contains(": ") ? key : "Authorization: Bearer " + Regex.Replace(key.Trim(), "^Bearer ", "", RegexOptions.IgnoreCase)) });
            else
            {
                var words = Words(what);
                made.Add(new PluginCfg { Name = name, Kind = "stdio", Command = words[0], Args = words.Skip(1).ToArray(), Env = Seal(key) });
            }
            if (made.Count == 0) throw new InvalidOperationException("Не нашёл в этом ни одного сервера");
            foreach (var p in made)
            {
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Kind == "folder" ? Path.GetFileName(p.Dir.TrimEnd('\\')) : p.Kind == "http" ? new Uri(p.Url).Host.Replace("www.", "").Replace("mcp.", "") : p.Args.LastOrDefault(a => !a.StartsWith('-')) ?? p.Command;
                var id = Slug(p.Name); for (int i = 2; All.Any(x => x.Id == id); i++) id = Slug(p.Name) + i;
                p.Id = id;
                All.Add(p);
            }
            Tell();
            await Task.WhenAll(made.Select(p => Refresh(p, ct)));
            return made;
        }

        public static void Remove(PluginCfg p) { Drop(p); All.Remove(p); Tell(); }
        public static void Update(PluginCfg p, Action<PluginCfg> change) { change(p); Tell(); }
        static void Drop(PluginCfg p) { lock (Gate) { if (Links.Remove(p.Id, out var l)) l.Dispose(); Folders.Remove(p.Id); } }
        public static void Stop() { lock (Gate) { foreach (var l in Links.Values) l.Dispose(); Links.Clear(); } }

        /// <summary>Ключи в заголовках и переменных лежат на диске зашифрованными, как и ключи нейросетей.</summary>
        static string Seal(string s) => string.IsNullOrWhiteSpace(s) ? "" : Secret.Protect(s.Trim());
        static Dictionary<string, string> Lines(string sealed_, char by)
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in (string.IsNullOrEmpty(sealed_) ? "" : Secret.Unprotect(sealed_) ?? "").Split('\n')) if (l.IndexOf(by) is > 0 and var i) res[l[..i].Trim()] = l[(i + 1)..].Trim();
            return res;
        }

        /// <summary>«npx -y пакет "папка с пробелом"» → слова.</summary>
        internal static string[] Words(string s) => Regex.Matches(s, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToArray();

        /// <summary>Настройки в общем виде: {"mcpServers":{"имя":{command,args,env} или {url,headers}}}; у VS Code — "servers".</summary>
        internal static List<PluginCfg> FromConfig(string json, string root)
        {
            var res = new List<PluginCfg>();
            if (Ai.Mend(json) is not JsonObject o) throw new InvalidOperationException("Это не похоже на настройки: нужен JSON с «mcpServers»");
            var list = o["mcpServers"] as JsonObject ?? o["servers"] as JsonObject ?? (o.All(x => x.Value is JsonObject v && (v["command"] ?? v["url"]) != null) ? o : null);
            foreach (var (name, v) in list ?? new())
            {
                if (v is not JsonObject c || name is "n-island") continue;
                string Text(JsonNode n) => ((string)n ?? "").Replace("${CLAUDE_PLUGIN_ROOT}", root ?? "");
                string Pairs(string k, string by) => string.Join("\n", (c[k] as JsonObject)?.Select(x => x.Key + by + Text(x.Value)) ?? Array.Empty<string>());
                if ((string)(c["url"] ?? c["serverUrl"] ?? c["httpUrl"]) is { Length: > 0 } url) res.Add(new PluginCfg { Name = name, Kind = "http", Url = url, Headers = Seal(Pairs("headers", ": ")) });
                else if ((string)c["command"] is { Length: > 0 }) res.Add(new PluginCfg { Name = name, Kind = "stdio", Command = Text(c["command"]), Args = (c["args"] as JsonArray)?.Select(Text).ToArray() ?? Array.Empty<string>(), Env = Seal(Pairs("env", "=")), Dir = root });
            }
            return res;
        }

        /// <summary>Файлы настроек, где у человека уже могут быть серверы MCP. Читаем только по его нажатию.</summary>
        public static List<(string From, PluginCfg P)> Elsewhere()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var res = new List<(string, PluginCfg)>();
            foreach (var (from, file) in new[] { ("Claude", roam + @"\Claude\claude_desktop_config.json"), ("Claude Code", home + @"\.claude.json"), ("Cursor", home + @"\.cursor\mcp.json"), ("VS Code", roam + @"\Code\User\mcp.json"), ("Windsurf", home + @"\.codeium\windsurf\mcp_config.json"), ("Gemini CLI", home + @"\.gemini\settings.json"), ("LM Studio", home + @"\.lmstudio\mcp.json") })
                try
                {
                    if (!File.Exists(file)) continue;
                    foreach (var p in FromConfig(File.ReadAllText(file), null)) if (!All.Any(x => x.Name == p.Name) && !res.Any(x => x.Item2.Name == p.Name)) res.Add((from, p));
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { }
            return res;
        }
        public static async Task Take(IEnumerable<PluginCfg> list)
        {
            var mine = list.ToList();
            foreach (var p in mine) { var id = Slug(p.Name); for (int i = 2; All.Any(x => x.Id == id); i++) id = Slug(p.Name) + i; p.Id = id; All.Add(p); }
            Tell();
            await Task.WhenAll(mine.Select(p => Refresh(p)));
        }

        // ---- подключение

        static McpLink Link(PluginCfg p)
        {
            lock (Gate)
            {
                if (Links.TryGetValue(p.Id, out var l)) return l;
                return Links[p.Id] = new McpLink(p.Name, p.Kind == "http" ? p.Url : null, p.Command, p.Args, Lines(p.Env, '='), Lines(p.Headers, ':'), p.Dir);
            }
        }

        /// <summary>Узнать у плагина, что он умеет. Список запоминаем: при запуске острова чужие программы не стартуют, пока не понадобятся.</summary>
        public static async Task Refresh(PluginCfg p, CancellationToken ct = default)
        {
            try
            {
                if (p.Kind == "folder") { lock (Gate) Folders.Remove(p.Id); var f = Folder(p); p.Count = f.Tools.Count + f.Skills.Count; p.Error = p.Count == 0 ? "В папке нет ни plugin.json, ни SKILL.md, ни .mcp.json" : ""; }
                else
                {
                    Drop(p);
                    var tools = await Link(p).Tools(ct);
                    p.Tools = tools.Select(t => new PluginTool { Name = t.Name, Title = t.Title, Desc = t.Desc.Length > 900 ? t.Desc[..900] : t.Desc, Schema = t.Schema.ToJsonString(Ai.Raw), Reads = t.Reads, Danger = t.Danger }).ToList();
                    p.Count = tools.Count; p.Error = "";
                }
            }
            catch (Exception e) { p.Error = e.Message; Log.Info("plugin " + p.Id + ": " + e.Message); }
            Tell();
        }

        // ---- папка плагина

        static (List<Ready> Tools, List<Skill> Skills, string Say) Folder(PluginCfg p)
        {
            if (!Directory.Exists(p.Dir)) return (new(), new(), "");
            long stamp = 17;
            var files = new[] { "plugin.json", @".claude-plugin\plugin.json", "SKILL.md", ".mcp.json", "mcp.json" }.Select(f => Path.Combine(p.Dir, f)).Where(File.Exists).ToList();
            var skills = Path.Combine(p.Dir, "skills");
            if (Directory.Exists(skills)) files.AddRange(Directory.GetDirectories(skills).Select(d => Path.Combine(d, "SKILL.md")).Where(File.Exists));
            foreach (var f in files) stamp = stamp * 31 + File.GetLastWriteTimeUtc(f).Ticks + f.Length;
            lock (Gate) if (Folders.TryGetValue(p.Id, out var was) && was.Stamp == stamp) return (was.Tools, was.Skills, was.Say);
            var tools = new List<Ready>(); var know = new List<Skill>(); string say = "";
            foreach (var f in files)
                try
                {
                    var text = File.ReadAllText(f);
                    if (f.EndsWith("SKILL.md")) { know.Add(Read(p, f, text)); continue; }
                    if (Ai.Mend(text) is not JsonObject o) continue;
                    if (f.EndsWith("plugin.json"))
                    {
                        say = (string)o["instructions"] ?? say;
                        foreach (var t in (o["tools"] as JsonArray ?? new()).OfType<JsonObject>()) if (Own(p, t) is { } made) tools.Add(made);
                    }
                    if ((o["mcpServers"] ?? o["servers"]) is JsonObject)
                        foreach (var s in FromConfig(text, p.Dir)) { s.Id = p.Id + "_" + Slug(s.Name); s.Trust = p.Trust; if (p.Inner?.FirstOrDefault(x => x.Id == s.Id) is { } known) s.Tools = known.Tools; else { _ = Learn(p, s); } tools.AddRange(Of(s)); }
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or JsonException or UnauthorizedAccessException) { Log.Info("plugin " + p.Id + " " + Path.GetFileName(f) + ": " + e.Message); }
            lock (Gate) Folders[p.Id] = (stamp, tools, know, say);
            return (tools, know, say);
        }

        /// <summary>Сервер из папки плагина: спросить инструменты один раз и запомнить.</summary>
        static async Task Learn(PluginCfg owner, PluginCfg inner)
        {
            await Task.Delay(50);
            try
            {
                var tools = await Link(inner).Tools(default);
                inner.Tools = tools.Select(t => new PluginTool { Name = t.Name, Title = t.Title, Desc = t.Desc, Schema = t.Schema.ToJsonString(Ai.Raw), Reads = t.Reads, Danger = t.Danger }).ToList();
                owner.Inner = (owner.Inner ?? new()).Where(x => x.Id != inner.Id).Append(inner).ToList();
                lock (Gate) Folders.Remove(owner.Id);
                var f = Folder(owner); owner.Count = f.Tools.Count + f.Skills.Count;
            }
            catch (Exception e) { owner.Error = e.Message; }
            Tell();
        }

        static Skill Read(PluginCfg p, string file, string text)
        {
            var head = Regex.Match(text, @"\A\uFEFF?---\s*\n([\s\S]*?)\n---").Groups[1].Value;
            string Field(string k) => Regex.Match(head, "^" + k + @":\s*(?:[>|]-?\s*\n)?((?:.*)(?:\n[ \t]+.*)*)", RegexOptions.Multiline).Groups[1].Value.Trim().Trim('"', '\'');
            var name = Field("name"); var about = Regex.Replace(Field("description"), @"\s+", " ");
            return new Skill(p, name != "" ? name : Path.GetFileName(Path.GetDirectoryName(file)), about.Length > 300 ? about[..300] + "…" : about, file);
        }

        /// <summary>
        /// Инструмент из plugin.json: {"name","description","parameters":{…},"http":{"method","url","headers","body"}} или {"run":{"command","args":[…]}}.
        /// {имя} — параметр модели, ${ИМЯ} — сохранённый ключ плагина. Адрес сервера параметром подменить нельзя, команда идёт без оболочки.
        /// </summary>
        static Ready Own(PluginCfg p, JsonObject t)
        {
            if ((string)t["name"] is not { Length: > 0 } name) return null;
            var schema = t["parameters"] as JsonObject ?? t["inputSchema"] as JsonObject ?? new JsonObject();
            if (schema["properties"] == null)
            {
                // короткая запись: {"город":"что это"} — все строковые и обязательные
                var props = new JsonObject(); var need = new JsonArray();
                foreach (var (k, v) in schema) { props[k] = v is JsonObject o ? o.DeepClone() : new JsonObject { ["type"] = "string", ["description"] = (string)v }; need.Add(k); }
                schema = new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = need };
            }
            else schema = (JsonObject)schema.DeepClone();
            var keys = Lines(p.Env, '=');
            string Keys(string s) => Regex.Replace(s ?? "", @"\$\{(\w+)\}", m => keys.GetValueOrDefault(m.Groups[1].Value, ""));
            string Put(string s, JsonObject a, Func<string, string> esc) => Regex.Replace(s ?? "", @"\{(\w+)\}", m => a[m.Groups[1].Value] is { } v ? esc(v is JsonValue x && x.TryGetValue<string>(out var str) ? str : v.ToJsonString(Ai.Raw)) : "");
            Func<string, CancellationToken, Task<object>> run;
            bool reads = false;
            if (t["http"] is JsonObject h)
            {
                var method = ((string)h["method"] ?? "GET").ToUpperInvariant();
                var url = (string)h["url"] ?? "";
                if (!Uri.TryCreate(Regex.Replace(url, @"\$?\{\w+\}", "x"), UriKind.Absolute, out var home) || home.Scheme is not ("http" or "https") || url.IndexOf('{') is > 0 and var br && br < url.IndexOf('/', 8)) return null;
                reads = method == "GET";
                run = async (args, ct) =>
                {
                    var a = (JsonObject)JsonNode.Parse(args);
                    var at = new Uri(Keys(Put(Regex.Replace(url, @"\$\{(\w+)\}", "\u0001$1\u0002"), a, Uri.EscapeDataString).Replace("\u0001", "${").Replace("\u0002", "}")));
                    if (at.Host != home.Host) throw new InvalidOperationException("Адрес сервера менять нельзя");
                    using var req = new HttpRequestMessage(new HttpMethod(method), at);
                    if (h["body"] is { } body) req.Content = new StringContent(Keys(body is JsonValue bv && bv.TryGetValue<string>(out var plain) ? Put(plain, a, x => x) : Fill(body, a).ToJsonString(Ai.Raw)), Encoding.UTF8, body is JsonValue ? "text/plain" : "application/json");
                    foreach (var (k, v) in h["headers"] as JsonObject ?? new()) { var val = Keys((string)v); if (Regex.IsMatch(k, "auth|key|token", RegexOptions.IgnoreCase)) Ai.NoPlainKey(at.ToString(), val); if (!req.Headers.TryAddWithoutValidation(k, val) && req.Content != null) { req.Content.Headers.Remove(k); req.Content.Headers.TryAddWithoutValidation(k, val); } }
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(30_000);
                    using var res = await Web.SendAsync(req, limit.Token);
                    var text = await res.Content.ReadAsStringAsync(limit.Token);
                    if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Ответ {(int)res.StatusCode}: " + (text.Length > 300 ? text[..300] : text));
                    return text;
                };
            }
            else if (t["run"] is JsonObject r && (string)r["command"] is { Length: > 0 } cmd)
                run = async (args, ct) =>
                {
                    var a = (JsonObject)JsonNode.Parse(args);
                    var file = Agents.Which(cmd) ?? Path.Combine(p.Dir, cmd);
                    if (!File.Exists(file)) throw new InvalidOperationException($"Нет программы «{cmd}»");
                    if (Regex.IsMatch(file, @"\.(cmd|bat)$", RegexOptions.IgnoreCase)) throw new InvalidOperationException("Файлы .cmd и .bat плагинам запускать нельзя: параметр мог бы стать командой. Укажи программу, например powershell или python");
                    var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = p.Dir, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                    foreach (var x in r["args"] as JsonArray ?? new()) psi.ArgumentList.Add(Put((string)x, a, v => v));
                    foreach (var (k, v) in keys) psi.Environment[k] = v;
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(60_000);
                    using var pr = Process.Start(psi); pr.StandardInput.Close();
                    var o = pr.StandardOutput.ReadToEndAsync(); var e = pr.StandardError.ReadToEndAsync();
                    try { await pr.WaitForExitAsync(limit.Token); } catch (OperationCanceledException) { try { pr.Kill(true); } catch (InvalidOperationException) { } throw new InvalidOperationException("Не уложился в минуту"); }
                    var text = (await o).Trim();
                    return pr.ExitCode == 0 ? text == "" ? "Готово" : text : throw new InvalidOperationException($"Код {pr.ExitCode}: " + (await e).Trim());
                };
            else return null;
            return new Ready(p, name, (string)t["title"] ?? name.Replace('_', ' '), (string)t["description"] ?? "", schema, reads, !reads, run);
        }
        static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 8 << 20 };

        /// <summary>Подставить параметры в тело-JSON: значение «{имя}» целиком сохраняет свой тип.</summary>
        static JsonNode Fill(JsonNode n, JsonObject a) => n switch
        {
            JsonObject o => new JsonObject(o.Select(x => KeyValuePair.Create(x.Key, Fill(x.Value, a)))),
            JsonArray m => new JsonArray(m.Select(x => Fill(x, a)).ToArray()),
            JsonValue v when v.TryGetValue<string>(out var s) => Regex.Match(s, @"\A\{(\w+)\}\z") is { Success: true } whole ? a[whole.Groups[1].Value]?.DeepClone() : Regex.Replace(s, @"(?<!\$)\{(\w+)\}", x => a[x.Groups[1].Value]?.ToString() ?? ""),
            _ => n?.DeepClone(),
        };

        // ---- для модели

        static IEnumerable<Ready> Of(PluginCfg p) => (p.Tools ?? new()).Select(t => new Ready(p, t.Name, t.Title, t.Desc, JsonNode.Parse(t.Schema) as JsonObject, t.Reads, t.Danger, async (a, ct) => await Link(p).Call(t.Name, a, ct)));

        /// <summary>Инструменты всех включённых плагинов. Чужие действия спрашивают разрешения, пока человек не скажет «доверяю».</summary>
        public static List<AiTool> Tools()
        {
            var res = new List<AiTool>();
            var seen = new HashSet<string>();
            foreach (var p in All.Where(x => x.On).ToList())
                foreach (var t in p.Kind == "folder" ? Folder(p).Tools : Of(p))
                {
                    if ((p.Off ?? "").Split('|').Contains(t.Name) || t.Schema == null) continue;
                    var name = p.Id + "__" + Regex.Replace(t.Name, @"[^\w\-]", "_", RegexOptions.ECMAScript);
                    if (name.Length > 64) name = name[..64];
                    if (!seen.Add(name)) continue;
                    bool danger = t.Danger || Regex.IsMatch(t.Name, "delete|remove|drop|send|pay|purchase|transfer|publish|deploy|execute", RegexOptions.IgnoreCase);
                    int risk = p.Trust ? danger ? 2 : t.Reads ? 0 : 1 : t.Reads ? 1 : 2;
                    var run = t.Run;
                    if (t.Schema["type"] == null) t.Schema["type"] = "object";
                    if (t.Schema["properties"] == null) t.Schema["properties"] = new JsonObject();
                    res.Add(new AiTool(name, p.Name + ": " + t.Title, "[" + p.Name + "] " + t.Desc, risk, t.Schema, a => run(a.GetRawText(), AiAgent.Asking.Token)));
                }
            if (Skills().Count > 0)
                res.Add(new AiTool("skill", "Навык", "Прочитать навык целиком: указания, как делать этот вид работы. Имена — в списке навыков.", 0, McpServer.Schema(("name", "string", "имя навыка", true), ("file", "string", "другой файл из папки навыка", false)), a => Task.Run<object>(() => Open(AiAgent.Str(a, "name"), AiAgent.Str(a, "file")))));
            return res;
        }

        public static List<Skill> Skills() => All.Where(x => x.On && x.Kind == "folder").SelectMany(p => Folder(p).Skills).ToList();

        static string Open(string name, string file)
        {
            var s = Skills().FirstOrDefault(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("Нет такого навыка: " + name);
            var dir = Path.GetDirectoryName(s.File);
            var full = file.Trim() == "" ? s.File : Path.GetFullPath(Path.Combine(dir, file));
            if (!full.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Файл вне папки навыка");
            if (!File.Exists(full)) throw new InvalidOperationException("Нет файла " + file);
            var text = File.ReadAllText(full);
            if (file.Trim() != "") return text;
            var more = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => f != s.File).Take(40).Select(f => Path.GetRelativePath(dir, f)).ToList();
            return "Папка навыка: " + dir + (more.Count > 0 ? "\nДругие файлы: " + string.Join(", ", more) : "") + "\n\n" + Regex.Replace(text, @"\A\uFEFF?---[\s\S]*?\n---\s*", "");
        }

        /// <summary>Что добавить в системные указания: список навыков и слова самих плагинов.</summary>
        public static string Say()
        {
            var sb = new StringBuilder();
            var skills = Skills();
            if (skills.Count > 0) sb.Append("\n\n# Навыки\nЕсли просьба подходит под навык, сначала прочитай его инструментом skill и следуй ему.\n").Append(string.Join("\n", skills.Take(40).Select(s => "- " + s.Name + ": " + s.Desc)));
            foreach (var p in All.Where(x => x.On && x.Kind == "folder")) if (Folder(p).Say is { Length: > 0 } say) sb.Append("\n\nПлагин «" + p.Name + "»: " + (say.Length > 1500 ? say[..1500] : say));
            return sb.ToString();
        }
    }
}
