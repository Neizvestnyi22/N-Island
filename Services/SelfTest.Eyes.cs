using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Модели без зрения: узнаём их до запроса и вместо картинки даём слова.</summary>
        static int EyesTest(string output)
        {
            var res = Pump(EyesCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> EyesCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (ok || extra == null ? "" : "  ← " + extra));
            var groq = Ai.Find("groq");
            foreach (var (m, want) in new[] { ("deepseek-chat", false), ("openai/gpt-oss-120b", false), ("llama-3.3-70b-versatile", false), ("qwen/qwen3-32b", false), ("moonshotai/kimi-k2-instruct", false), ("glm-4.6", false), ("mistral-7b-instruct", false), ("codestral-latest", false), ("phi-4-mini", false), ("gemma3:1b", false), ("gpt-3.5-turbo", false),
                ("gemini-2.5-flash", true), ("gpt-4o-mini", true), ("gpt-5.4", true), ("claude-opus-5-6", true), ("meta-llama/llama-4-scout-17b", true), ("qwen2.5-vl:7b", true), ("llava:13b", true), ("gemma3:4b", true), ("glm-4.5v", true), ("pixtral-12b", true), ("deepseek-vl2", true), ("llama-3.2-11b-vision-preview", true), ("moondream", true), ("minicpm-v:8b", true) })
                Is(m + (want ? " видит" : " не видит"), Ai.Eyes(groq, m) == want, Ai.Eyes(groq, m));

            // картинка словами
            byte[] png;
            using (var b = new Bitmap(900, 500))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); using var f = new Font("Segoe UI", 30); g.DrawString("Счёт номер 4821", f, Brushes.Black, 40, 30); g.DrawString("Итого 1250 грн", f, Brushes.Black, 520, 400); g.FillRectangle(Brushes.Red, 60, 180, 300, 200); }
                using var ms = new MemoryStream(); b.Save(ms, System.Drawing.Imaging.ImageFormat.Png); png = ms.ToArray();
            }
            var words = Ai.ReadPicture(new AiPart("image", "image/png", png, "", "чек.png"));
            Is("размер, цвета и текст по местам", words.Contains("900×500") && words.Contains("красный") && words.Contains("4821") && words.Contains("1250") && words.IndexOf("вверху") is >= 0 and var up && words.IndexOf("внизу справа") > up, words);
            Is("битая картинка не роняет", Ai.ReadPicture(new AiPart("image", "image/png", new byte[] { 1, 2, 3 }, "")).Contains("не вышло"));

            // запрос к серверу: слепой модели уходит текст без картинки и инструменты без координат, зрячей — картинка
            using var web = new HttpListener(); int port = 0;
            for (int t = 0; t < 20 && port == 0; t++) { int at = Random.Shared.Next(20000, 60000); try { web.Prefixes.Clear(); web.Prefixes.Add($"http://127.0.0.1:{at}/"); web.Start(); port = at; } catch (HttpListenerException) { } }
            var seen = new List<string>(); bool refuse = false;
            _ = Task.Run(async () =>
            {
                while (web.IsListening)
                    try
                    {
                        var c = await web.GetContextAsync(); var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync(); lock (seen) seen.Add(body);
                        bool no = refuse && body.Contains("image_url"); c.Response.StatusCode = no ? 400 : 200; c.Response.ContentType = no ? "application/json" : "text/event-stream";
                        await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(no ? "{\"error\":{\"message\":\"this model does not support image input\"}}" : "data: {\"choices\":[{\"delta\":{\"content\":\"да\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n")); c.Response.Close();
                    }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
            });
            AiProvider Own(string model) => new("custom-eyes", "Проверка", "openai", $"http://127.0.0.1:{port}/v1", model, false, null, "") { Custom = true };
            var click = new AiTool("screen_click", "Нажать", "Нажать на элемент", 1, McpServer.Schema(("id", "integer", "номер", false), ("x", "integer", "место", false), ("y", "integer", "место", false)), null);
            async Task<string> Ask(string model) { lock (seen) seen.Clear(); await Ai.Talk(new List<AiMsg> { new("user", "Что тут?") { Parts = new() { new("image", "image/png", png, "(старая заметка)", "чек.png") } } }, "Кратко", new[] { click }, null, null, CancellationToken.None, Own(model), model); lock (seen) return seen.LastOrDefault() ?? ""; }
            try
            {
                var blind = await Ask("deepseek-chat");
                Is("слепой — слова, без картинки", !blind.Contains("image_url") && blind.Contains("4821") && !blind.Contains("старая заметка"), blind[..Math.Min(400, blind.Length)]);
                Is("слепой — инструмент без координат", blind.Contains("screen_click") && !blind.Contains("\"x\""));
                Is("помнит, что отвечает слепая", !Ai.Seeing);
                var sees = await Ask("gpt-4o"); Is("зрячей — сама картинка и координаты", sees.Contains("image_url") && sees.Contains("\"x\"") && Ai.Seeing);
                refuse = true; var learned = await Ask("новая-модель"); await Settled();
                Is("сервер отказался от картинки — переспросили словами", !learned.Contains("image_url") && learned.Contains("4821"));
                Is("и запомнили", Ai.Eyes(Own("новая-модель"), "новая-модель") == false, Store.Settings.AiSight);
                refuse = false; Ai.Sight(Own("deepseek-chat"), "deepseek-chat", true); await Settled(); Is("человек может поправить", (await Ask("deepseek-chat")).Contains("image_url"));
            }
            finally { Ui(() => Store.Settings.AiSight = ""); web.Stop(); }
            return res;
            static void Ui(Action a) => System.Windows.Application.Current.Dispatcher.Invoke(a);
        }
    }
}
