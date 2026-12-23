using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    public static partial class Ai
    {
        /// <summary>
        /// Установленный агент вместо ключа: думает он (на своей подписке или своём ключе), а действует остров своими инструментами и со своими разрешениями.
        /// Разговор уходит агенту через стандартный ввод, в пустой папке и без его собственных инструментов, где он это позволяет.
        /// </summary>
        /// <param name="Args">Ключи запуска; {model} — выбранная модель, без неё пара «ключ значение» убирается.</param>
        /// <param name="Json">Ответ строками JSON; иначе — простой текст.</param>
        sealed record Brain(string Key, string Name, string[] Args, bool Json, string[] Models);
        static readonly Brain[] Brains =
        {
            new("claude", "Claude Code", new[] { "-p", "--safe-mode", "--tools", "", "--no-session-persistence", "--output-format", "stream-json", "--verbose", "--include-partial-messages", "--system-prompt", "Follow the instructions in the message exactly.", "--model", "{model}" }, true, new[] { "sonnet", "opus", "haiku" }),
            new("codex", "Codex CLI", new[] { "exec", "--skip-git-repo-check", "--sandbox", "read-only", "--json", "--model", "{model}", "-" }, true, Array.Empty<string>()),
            new("gemini", "Gemini CLI", new[] { "--model", "{model}" }, false, new[] { "gemini-2.5-flash", "gemini-2.5-pro" }),
            new("qwen", "Qwen Code", new[] { "--model", "{model}" }, false, Array.Empty<string>()),
            new("opencode", "OpenCode", new[] { "run", "--model", "{model}" }, false, Array.Empty<string>()),
        };

        /// <summary>Найденные агенты в списке провайдеров. Путь помним, чтобы после перезапуска выбранный агент не сменился на бесплатную службу.</summary>
        static IEnumerable<AiProvider> AgentProviders => (S.AiBrains ?? new()).ToList().Where(x => Brains.Any(b => b.Key == x.Key) && File.Exists(x.Value)).Select(x =>
            new AiProvider("a:" + x.Key, Brains.First(b => b.Key == x.Key).Name, "agent", x.Value, "", false, null, "Думает установленный агент — на своей подписке или своём ключе, отдельный ключ не нужен. Отвечает медленнее обычной модели: на каждый ход запускается программа.", Group: "Агенты на этом ПК"));

        public static void SetBrains(IEnumerable<AgentFound> found)
        {
            var now = found.Where(a => a.Path != null && Brains.Any(b => b.Key == a.Kind.Key)).GroupBy(a => a.Kind.Key).ToDictionary(g => g.Key, g => g.First().Path);
            if (now.Count == (S.AiBrains?.Count ?? 0) && now.All(x => S.AiBrains.GetValueOrDefault(x.Key) == x.Value)) return;
            S.AiBrains = now;
            Store.SaveSettings();
        }

        static async Task<AiReply> AgentTurn(AiProvider p, string model, IReadOnlyList<AiMsg> msgs, string system, IReadOnlyList<AiTool> tools, Action<string> onText, Action<AiCall> onCall, CancellationToken ct)
        {
            var b = Brains.First(x => "a:" + x.Key == p.Key);
            bool want = tools?.Count > 0;
            var ask = new StringBuilder(system);
            if (want) ask.Append(TextTools(tools)).Append("\nДругих инструментов у тебя здесь нет: файлы, команды и экран — только через список выше.");
            ask.Append("\n\n# Разговор\n");
            foreach (var m in Messages(p, msgs, "", false, false, false).Skip(1)) ask.Append((string)m["role"] == "user" ? "\n[Пользователь]\n" : "\n[Ты]\n").Append((string)m["content"]).Append('\n');
            ask.Append("\n[Ты]\n");

            var names = want ? tools.Select(t => t.Name).ToHashSet() : new HashSet<string>();
            var reply = new AiReply { Model = model };
            var text = new TextCalls(names, onText, c => { reply.Calls.Add(c); onCall?.Invoke(c); });
            var args = new List<string>();
            for (int i = 0; i < b.Args.Length; i++)
                if (i + 1 < b.Args.Length && b.Args[i + 1] == "{model}") { if (Regex.IsMatch(model ?? "", @"\A[\w.\-:/\[\]]+\z")) { args.Add(b.Args[i]); args.Add(model); } i++; }
                else args.Add(b.Args[i]);
            var (code, err, bad) = await Agent(p.BaseUrl, args, ask.ToString(), b.Json, text, reply, ct);
            // старая версия не знает новых ключей: без них он просто ответит целиком
            if (reply.Calls.Count == 0 && text.Empty && bad == null && b.Key == "claude" && Regex.IsMatch(err, "unknown option|unknown argument", RegexOptions.IgnoreCase)) (code, err, bad) = await Agent(p.BaseUrl, new() { "-p", "--tools", "" }, ask.ToString(), false, text, reply, ct);
            reply.Text = StripThink(text.End());
            if (reply.Text == "" && reply.Calls.Count == 0) throw new InvalidOperationException($"«{p.Name}»: " + (bad ?? (err.Trim() != "" ? Last(err) : code != 0 ? "закрылся с кодом " + code : "ничего не ответил")) + (Regex.IsMatch((bad ?? "") + err, "log(ged)? ?in|login|auth|credential|api key", RegexOptions.IgnoreCase) ? " — открой его в терминале и войди в аккаунт" : ""));
            return reply;
            static string Last(string s) { var l = s.Trim().Split('\n').Last(x => x.Trim() != "").Trim(); return l.Length > 220 ? l[..220] : l; }
        }

        static async Task<(int Code, string Err, string Bad)> Agent(string file, List<string> args, string input, bool json, TextCalls text, AiReply reply, CancellationToken ct)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Store.Dir, "agent-empty")).FullName;
            bool script = Regex.IsMatch(file, @"\.(cmd|bat)$", RegexOptions.IgnoreCase);
            var psi = new ProcessStartInfo(script ? Sys.Exe("cmd.exe") : file)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            if (script) psi.Arguments = "/d /s /c \"\"" + file + "\" " + string.Join(' ', args.Select(a => a != "" && !a.Contains(' ') ? a : "\"" + a + "\"")) + "\"";
            else foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
            foreach (var k in new[] { "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT" }) psi.Environment.Remove(k);
            using var p = Process.Start(psi);
            using var stop = ct.Register(() => { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
            var err = p.StandardError.ReadToEndAsync(CancellationToken.None);
            // пишем и читаем одновременно: длинный разговор не помещается в буфер канала
            var feed = Task.Run(async () => { try { await p.StandardInput.WriteAsync(input); p.StandardInput.Close(); } catch (IOException) { } }, CancellationToken.None);
            string bad = null; bool pieces = false; string whole = "";
            void Json(JsonObject o)
            {
                switch ((string)o["type"])
                {
                    case "stream_event":   // Claude Code: те же события, что у Messages API
                        if ((o["event"] as JsonObject)?["delta"] is JsonObject d && (string)d["type"] == "text_delta") { pieces = true; text.Add((string)d["text"] ?? ""); }
                        break;
                    case "result":
                        reply.In = (int?)o["usage"]?["input_tokens"] ?? 0; reply.Out = (int?)o["usage"]?["output_tokens"] ?? 0;
                        if (o["is_error"] is JsonValue v && v.TryGetValue<bool>(out var f) && f) bad = (string)o["result"] ?? "ошибка"; else whole = (string)o["result"] ?? "";
                        break;
                    case "item.completed" when o["item"] is JsonObject it && (string)it["type"] == "agent_message": pieces = true; text.Add((string)it["text"] ?? ""); break;   // Codex
                    case "turn.completed": reply.In = (int?)o["usage"]?["input_tokens"] ?? 0; reply.Out = (int?)o["usage"]?["output_tokens"] ?? 0; break;
                    case "turn.failed": bad = (string)o["error"]?["message"] ?? "ошибка"; break;
                    case "error": bad = (string)o["message"] ?? "ошибка"; break;
                }
            }
            if (json)
            {
                while (await p.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line) if (Parsed(line) is { } o) Json(o);
            }
            else
            {
                var buf = new char[512]; int n;
                while ((n = await p.StandardOutput.ReadAsync(buf, CancellationToken.None)) > 0) text.Add(new string(buf, 0, n));
            }
            ct.ThrowIfCancellationRequested();
            await feed;
            await p.WaitForExitAsync(ct);
            if (!pieces && whole != "") text.Add(whole);
            string e2 = ""; try { e2 = await err.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None); } catch (TimeoutException) { }
            return (p.ExitCode, e2, bad);
        }
    }
}
