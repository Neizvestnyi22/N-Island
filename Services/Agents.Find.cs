using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Поиск ИИ-агентов и программ с ИИ. Команда в PATH — только один из способов поставить агента: ещё бывают приложения
    /// (OpenCode, Cursor, Claude), магазин Microsoft и расширения VS Code со своим движком внутри. Смотрим везде, ничего не запуская,
    /// кроме «--version» у консольных программ.
    /// </summary>
    public static partial class Agents
    {
        public static readonly AgentKind[] Known =
        {
            new("claude", "Claude Code", "claude", "winget install --id Anthropic.ClaudeCode -e", "https://claude.com/claude-code", "-p")
                { Ext = new[] { "anthropic.claude-code" }, ExtExe = @"resources\native-binary\claude.exe", Mcp = "mcp add --scope user n-island -- {exe} --mcp", Hooks = true },
            new("codex", "Codex CLI", "codex", "npm i -g @openai/codex", "https://github.com/openai/codex", "exec")
                { Apps = new[] { "Codex" }, Store = "OpenAI.Codex", Ext = new[] { "openai.chatgpt" }, ExtExe = @"bin\windows-x86_64\codex.exe", Mcp = "mcp add n-island -- {exe} --mcp", Hooks = true },
            new("opencode", "OpenCode", "opencode", "npm i -g opencode-ai", "https://opencode.ai", "run", "--prompt")
                { Apps = new[] { "OpenCode", "OpenCode Beta" }, AppExe = "opencode-cli.exe", Dirs = new[] { @"~\.opencode\bin" }, Mcp = "mcp add n-island -- {exe} --mcp" },
            new("antigravity", "Antigravity CLI", "agy", null, "https://antigravity.google/docs/cli", "-p", "-i")
                { Dirs = new[] { @"%LOCALAPPDATA%\agy\bin" } },
            new("gemini", "Gemini CLI", "gemini", "npm i -g @google/gemini-cli", "https://github.com/google-gemini/gemini-cli", "-p", "-i")
                { Mcp = "mcp add -s user n-island {exe} --mcp", Hooks = true },
            new("qwen", "Qwen Code", "qwen", "npm i -g @qwen-code/qwen-code", "https://github.com/QwenLM/qwen-code", "-p", "-i")
                { Mcp = "mcp add -s user n-island {exe} --mcp", Hooks = true },
            new("copilot", "GitHub Copilot CLI", "copilot", "npm i -g @github/copilot", "https://github.com/github/copilot-cli", "-p", "-i"),
            new("cursor", "Cursor Agent", "cursor-agent", null, "https://cursor.com/cli", "-p"),
            new("kimi", "Kimi Code", "kimi", "npm i -g @moonshot-ai/kimi-code", "https://github.com/MoonshotAI/kimi-code", "-p") { Dirs = new[] { @"~\.kimi-code\bin" } },
            new("cline", "Cline", "cline", "npm i -g cline", "https://cline.bot", "false") { Pre = new[] { "--auto-approve" }, Ext = new[] { "saoudrizwan.claude-dev" } },
            new("kilo", "Kilo Code", "kilo", "npm i -g @kilocode/cli", "https://kilo.ai", "run") { Ext = new[] { "kilocode.kilo-code" } },
            new("crush", "Crush", "crush", "winget install charmbracelet.crush", "https://github.com/charmbracelet/crush", "run"),
            new("goose", "Goose", "goose", null, "https://github.com/block/goose", "-t") { Pre = new[] { "run" }, Apps = new[] { "Goose" } },
            new("aider", "Aider", "aider", "python -m pip install aider-install && aider-install", "https://aider.chat", "--message", "--message"),
            new("droid", "Factory Droid", "droid", "npm i -g droid", "https://docs.factory.ai/cli", "exec") { Apps = new[] { "Factory" } },
            new("kiro", "Kiro CLI", "kiro-cli", null, "https://kiro.dev/cli", "--no-interactive") { Pre = new[] { "chat" } },
            new("vibe", "Mistral Vibe", "vibe", "uv tool install mistral-vibe", "https://github.com/mistralai/mistral-vibe", "-p"),
            new("amp", "Amp", "amp", "npm i -g @sourcegraph/amp", "https://ampcode.com", "-x") { Ext = new[] { "sourcegraph.amp" } },
            new("auggie", "Auggie", "auggie", "npm i -g @augmentcode/auggie", "https://docs.augmentcode.com/cli/overview", "--print") { Ext = new[] { "augment.vscode-augment" } },
            new("continue", "Continue", "cn", "npm i -g @continuedev/cli", "https://continue.dev", "-p") { Ext = new[] { "continue.continue" } },
            new("codebuddy", "CodeBuddy", "codebuddy", "npm i -g @tencent-ai/codebuddy-code", "https://www.codebuddy.ai", "-p"),
            new("pi", "Pi", "pi", "npm i -g @earendil-works/pi-coding-agent", "https://pi.dev", "-p"),
            new("openhands", "OpenHands", "openhands", "uv tool install openhands", "https://github.com/OpenHands/OpenHands-CLI", "-t") { Pre = new[] { "--headless" } },
        };

        /// <summary>Программы с окном: не для заданий из острова, но их тоже видно и можно открыть.</summary>
        public static readonly AgentKind[] Programs =
        {
            App("claude-app", "Claude", "https://claude.com/download", "Claude"),
            App("chatgpt", "ChatGPT", "https://chatgpt.com/download", "OpenAI.ChatGPT", "ChatGPT"),
            App("vscode", "Visual Studio Code", "https://code.visualstudio.com", null, "Microsoft Visual Studio Code", "Microsoft Visual Studio Code (User)", "Visual Studio Code"),
            App("cursor-app", "Cursor", "https://cursor.com", null, "Cursor", "Cursor (User)"),
            App("windsurf", "Windsurf", "https://windsurf.com", null, "Windsurf", "Windsurf (User)"),
            App("antigravity-app", "Antigravity", "https://antigravity.google", null, "Antigravity", "Antigravity (User)", "Antigravity IDE"),
            App("kiro-app", "Kiro", "https://kiro.dev", null, "Kiro", "Kiro (User)"),
            App("trae", "Trae", "https://trae.ai", null, "Trae", "Trae (User)"),
            App("zed", "Zed", "https://zed.dev", null, "Zed"),
            App("lmstudio", "LM Studio", "https://lmstudio.ai", null, "LM Studio"),
            App("ollama", "Ollama", "https://ollama.com", null, "Ollama"),
            App("jan", "Jan", "https://jan.ai", null, "Jan"),
        };
        static AgentKind App(string key, string name, string site, string store, params string[] names) => new(key, name, null, null, site, null) { Apps = names, Store = store };

        // ---------------- консольные команды ----------------

        /// <summary>Папки, куда кладут команды npm, pnpm, bun, uv, pipx, cargo, scoop, winget и установщики самих агентов. Их часто нет в PATH.</summary>
        static List<string> CommandDirs()
        {
            string roaming = Env("APPDATA"), local = Env("LOCALAPPDATA");
            var dirs = new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }
                .SelectMany(t => { try { return (Environment.GetEnvironmentVariable("PATH", t) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); } catch { return Array.Empty<string>(); } })
                .Select(d => d.Trim('"')).ToList();
            dirs.AddRange(new[]
            {
                Path.Combine(Home, ".local", "bin"), Path.Combine(roaming, "npm"), Path.Combine(Home, ".claude", "local"), Path.Combine(local, "pnpm"), Path.Combine(Home, ".bun", "bin"),
                Path.Combine(Home, ".cargo", "bin"), Path.Combine(Home, "go", "bin"), Path.Combine(Home, "scoop", "shims"), Path.Combine(local, "Microsoft", "WinGet", "Links"),
                Path.Combine(Home, ".volta", "bin"), Path.Combine(local, "Yarn", "bin"), Path.Combine(Env("ProgramData"), "chocolatey", "bin"), Path.Combine(Env("ProgramFiles"), "nodejs"),
            });
            foreach (var py in new[] { Path.Combine(roaming, "Python"), Path.Combine(local, "Programs", "Python"), Path.Combine(local, "Python") })
                dirs.AddRange(Sub(py).Select(d => Path.Combine(d, "Scripts")));
            // своя папка глобальных пакетов npm: строка prefix в .npmrc
            try
            {
                var rc = Path.Combine(Home, ".npmrc");
                if (File.Exists(rc) && File.ReadLines(rc).Select(l => Regex.Match(l, @"^\s*prefix\s*=\s*(.+?)\s*$")).FirstOrDefault(m => m.Success) is { } m) dirs.Add(Environment.ExpandEnvironmentVariables(m.Groups[1].Value.Trim('"')).Replace("~", Home));
            }
            catch (IOException) { }
            return dirs.Where(d => d.Length > 2).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        static string Env(string name) => HomeOverride == null ? Environment.GetEnvironmentVariable(name) ?? "" : name switch { "APPDATA" => Path.Combine(Home, "AppData", "Roaming"), "LOCALAPPDATA" => Path.Combine(Home, "AppData", "Local"), _ => Environment.GetEnvironmentVariable(name) ?? "" };
        static IEnumerable<string> Sub(string dir) { try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); } }
        static string Full(string dir) => Environment.ExpandEnvironmentVariables(dir).Replace("~", Home);

        internal static string Which(string cmd, IEnumerable<string> more = null)
        {
            foreach (var d in CommandDirs().Concat((more ?? Array.Empty<string>()).Select(Full)))
                foreach (var e in new[] { ".exe", ".cmd", ".bat" })   // .ps1 и файлы без расширения (обёртки npm для Linux) напрямую не запускаются
                    try { var p = Path.Combine(d, cmd + e); if (File.Exists(p) && !p.Contains("copilot-shim")) return p; } catch (ArgumentException) { }
            return cmd == "claude" ? ClaudeFromDesktopApp() : null;
        }

        // ---------------- приложения ----------------

        sealed record Installed(string Name, string Version, string Folder, string Exe);

        /// <summary>Список «Установленные приложения» Windows плюс ярлыки меню «Пуск» и рабочего стола: портативные программы есть только там.</summary>
        static List<Installed> InstalledApps()
        {
            var res = new List<Installed>();
            foreach (var (root, path) in new[] { (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"), (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"), (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall") })
                try
                {
                    using var list = root.OpenSubKey(path);
                    foreach (var name in list?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        using var k = list.OpenSubKey(name);
                        if (k?.GetValue("DisplayName") is not string title) continue;
                        var icon = Regex.Replace((k.GetValue("DisplayIcon") as string ?? "").Trim('"'), @"""?,-?\d+$", "");
                        res.Add(new(title.Trim(), k.GetValue("DisplayVersion") as string, (k.GetValue("InstallLocation") as string ?? "").Trim('"'), icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) ? icon : null));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            foreach (var dir in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }.Select(Environment.GetFolderPath))
                try
                {
                    if (dir == "" || !Directory.Exists(dir)) continue;
                    foreach (var f in Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }))
                        res.Add(new(Path.GetFileNameWithoutExtension(f), null, null, f));
                }
                catch (IOException) { }
            return res;
        }

        static readonly string[] Editors = { ".vscode", ".vscode-insiders", ".vscode-oss", ".cursor", ".windsurf", ".antigravity", ".trae", ".kiro" };

        /// <summary>Расширения VS Code и его родственников: «издатель.имя» → папка самой новой версии.</summary>
        static Dictionary<string, (string Dir, string Version)> Extensions()
        {
            var res = new Dictionary<string, (string Dir, string Version)>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in Editors.Select(e => Path.Combine(Home, e, "extensions")))
            {
                string gone = "";
                try { var o = Path.Combine(root, ".obsolete"); if (File.Exists(o)) gone = File.ReadAllText(o); } catch (IOException) { }
                foreach (var d in Sub(root))
                {
                    var name = Path.GetFileName(d);
                    if (gone.Contains("\"" + name + "\"", StringComparison.OrdinalIgnoreCase)) continue;   // удалено, папка ждёт перезапуска редактора
                    if (Regex.Match(name, @"^(.+?)-(\d+(?:\.\d+)+)") is not { Success: true } m) continue;
                    if (!res.TryGetValue(m.Groups[1].Value, out var was) || Newer(m.Groups[2].Value, was.Version)) res[m.Groups[1].Value] = (d, m.Groups[2].Value);
                }
            }
            return res;
        }
        static bool Newer(string a, string b) => Version.TryParse(a, out var x) && (!Version.TryParse(b, out var y) || x > y);

        static List<(string Name, string Version, string Family)> StoreApps()
        {
            var res = new List<(string, string, string)>();
            try
            {
                foreach (var p in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(""))
                    try { var v = p.Id.Version; res.Add((p.Id.Name, $"{v.Major}.{v.Minor}.{v.Build}", p.Id.FamilyName)); } catch (Exception) { }
            }
            catch (Exception e) { Log.Info("store apps: " + e.Message); }
            return res;
        }

        // ---------------- всё вместе ----------------

        /// <summary>Агенты, которым можно дать задание (есть команда).</summary>
        public static async Task<List<AgentFound>> Detect() { var all = (await Look()).Where(a => a.Path != null).ToList(); if (HomeOverride == null) Ai.SetBrains(all); return all; }

        /// <summary>Всё, что нашлось: и команды, и приложения, и расширения.</summary>
        public static Task<List<AgentFound>> Look() => Task.Run(() =>
        {
            // три перебора независимы: реестр и ярлыки, магазин, расширения
            var apps = Task.Run(InstalledApps); var store = Task.Run(StoreApps); var ext = Task.Run(Extensions);
            Task.WaitAll(apps, store, ext);
            // «--version» у программ на node отвечает по секунде-две: спрашиваем нескольких сразу
            return Known.Concat(Programs).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(k => Find(k, apps.Result, store.Result, ext.Result)).Where(a => a != null).ToList();
        });

        static AgentFound Find(AgentKind k, List<Installed> apps, List<(string Name, string Version, string Family)> store, Dictionary<string, (string Dir, string Version)> ext)
        {
            string path = k.Command == null ? null : Which(k.Command, k.Dirs), where = path != null ? "команда" : null, app = null, version = null;
            // у приложения в реестре есть версия и папка, у ярлыка — только путь: реестр важнее
            var hits = apps.Where(a => k.Apps.Contains(a.Name, StringComparer.OrdinalIgnoreCase)).OrderByDescending(a => a.Version != null).ToList();
            if (hits.Count > 0)
            {
                app = hits.Select(h => h.Exe).FirstOrDefault(e => e != null);
                version = hits[0].Version;
                if (path == null && k.AppExe != null)
                {
                    path = hits.SelectMany(h => new[] { h.Folder, h.Exe == null || h.Exe.EndsWith(".lnk") ? null : Path.GetDirectoryName(h.Exe) }).Where(d => !string.IsNullOrEmpty(d))
                        .SelectMany(d => new[] { Path.Combine(d, k.AppExe), Path.Combine(d, "resources", k.AppExe) }).FirstOrDefault(File.Exists);
                    if (path != null) where = "внутри приложения";
                }
                where ??= "приложение";
            }
            if (k.Store != null && store.FirstOrDefault(s => s.Name.Equals(k.Store, StringComparison.OrdinalIgnoreCase)) is { Name: not null } pack)
            {
                app ??= @"shell:AppsFolder\" + pack.Family + "!App";
                version ??= pack.Version;
                where ??= "приложение из магазина";
            }
            foreach (var id in k.Ext)
                if (ext.TryGetValue(id, out var e))
                {
                    if (path == null && k.ExtExe != null && Path.Combine(e.Dir, k.ExtExe) is var inside && File.Exists(inside)) { path = inside; where = "внутри расширения VS Code"; }
                    where ??= "расширение VS Code";
                    version ??= e.Version;
                    break;
                }
            if (where == null) return null;
            if (path != null)
            {
                var v = Run(path, "--version")?.Split('\n').FirstOrDefault()?.Trim();
                if (!string.IsNullOrEmpty(v)) version = Regex.Match(v, @"\d+(\.\d+)+[\w.-]*") is { Success: true } m ? m.Value : v.Length > 40 ? v[..40] : v;
            }
            return new AgentFound(k, path, version ?? "?") { App = app, Where = where };
        }

        /// <summary>Открыть окно программы (не терминал).</summary>
        public static string OpenApp(AgentFound a)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(a.App) { UseShellExecute = true })?.Dispose(); return null; }
            catch (Exception e) { return e.Message; }
        }

        /// <summary>Команда, которая подключает к агенту инструменты острова (музыка, окна, заметки…) через MCP.</summary>
        public static string McpCommand(AgentFound a) => a.Kind.Mcp == null || a.Path == null ? null
            : Quote(a.Path) + " " + a.Kind.Mcp.Replace("{exe}", Quote(Environment.ProcessPath ?? "NIsland.exe"));
    }
}
