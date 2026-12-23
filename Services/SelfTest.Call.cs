using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Озвучка по кнопке и звонок: без микрофона и без звука, но с настоящим чатом и сервером на этом ПК.</summary>
        static int CallTest(string output)
        {
            var res = Pump(CallCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> CallCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (ok || extra == null ? "" : "  ← " + extra));
            async Task<bool> Till(Func<bool> f, int ms = 4000) { for (int i = 0; i < ms / 20; i++) { if (f()) return true; await Task.Delay(20); } return f(); }

            // ---- фразы и звук
            var all = Ears.Phrases("# План\n\nСегодня в Киеве облачно, днём до двенадцати градусов, а вечером обещают небольшой дождь и ветер. Да. Нет. Возьми зонт.\n\n```js\nconsole.log(1)\n```\n\n| а | б |\n|---|---|\n| 1 | 2 |\n\nСмотри [сайт](https://x.y/z).");
            Is("код, ссылки и разметка не читаются", !all.Any(s => s.Contains("console") || s.Contains("http") || s.Contains('#') || s.Contains('|') || s.Contains("---")), string.Join(" / ", all));
            Is("короткие фразы вместе", all.Any(s => s.Contains("Да. Нет.")), string.Join(" / ", all));
            Is("ничего не потеряно", new[] { "План", "облачно", "ветер", "зонт", "сайт" }.All(w => string.Join(" ", all).Contains(w)));
            var quick = Ears.Phrases("Сегодня в Киеве облачно, днём до двенадцати градусов, а вечером обещают небольшой дождь и сильный ветер.");
            Is("длинное начало — коротким куском", quick.Count > 1 && quick[0].Trim().Length < 76, quick[0]);
            var chime = Speaker.Chime(440, 660); Is("разбор звука", Math.Abs(Speaker.Seconds(chime) - 0.47) < 0.01 && Speaker.Seconds(new byte[50]) == 0 && Speaker.Seconds(chime[..60]) < 0.001, Speaker.Seconds(chime));
            for (int i = 0; i < 400; i++) { var bad = (byte[])chime.Clone(); for (int k = 0; k < 4; k++) bad[Random.Shared.Next(48)] = (byte)Random.Shared.Next(256); Speaker.Seconds(bad); }
            Is("испорченный звук не роняет", true);
            var sound = Tongue.Audio(Encoding.UTF8.GetBytes("{\"steps\":[{\"type\":\"thought\"},{\"type\":\"model_output\",\"content\":[{\"type\":\"audio\",\"data\":\"" + Convert.ToBase64String(new byte[4800]) + "\"}]}]}"));
            Is("звук из ответа Gemini", Math.Abs(Speaker.Seconds(sound) - 0.1) < 0.001);

            // ---- кнопка «прочитать»
            var (make, play, early) = (Readout.Make, Readout.Play, Readout.MakeEarly);
            var played = new List<string>(); int made = 0; object key = new();
            try
            {
                Readout.Make = async (t, _, ct) => { Interlocked.Increment(ref made); await Task.Delay(30, ct); return new Tongue.Voice(chime, 0.4, 1, 8); };
                var early_ = new List<string>(); Readout.MakeEarly = (t, _) => { lock (early_) early_.Add(t); return new Tongue.Voice(chime, 0.4, 1, 8); };
                Readout.Play = async (t, _, ct) => { lock (played) played.Add(t); try { for (int i = 0; i < 15 || Speaker.Paused; i++) await Task.Delay(20, ct); } catch (OperationCanceledException) { } };
                var text = "Первая фраза про погоду в городе на сегодня и завтра, довольно длинная. Вторая фраза тоже не короткая, чтобы её не склеили с первой. Третья фраза завершает этот рассказ о погоде и обо всём.";
                Readout.Prepare(text); await Till(() => early_.Count == 1);
                Readout.Toggle(key, text);
                Is("подготовленное начало звучит сразу", await Till(() => played.Count == 1, 200) && early_.Count == 1);
                Is("читает это сообщение", Readout.Reads(key) && !Readout.Reads(new object()) && Ears.Talking);
                Readout.Toggle(key, text); Is("пауза", Readout.Now == Readout.Is.Paused && !Ears.Talking); await Task.Delay(500); Is("на паузе стоит", played.Count == 1);
                Readout.Toggle(key, text); Is("продолжает", await Till(() => played.Count == 2));
                Readout.Skip(-1); Is("фраза назад", await Till(() => played.Count == 3) && played[2] == played[0]);
                Readout.Skip(2); Is("вперёд", await Till(() => played.Count == 4) && played[3] == Ears.Phrases(text)[2], played.Count);
                Is("дочитал и выключился", await Till(() => Readout.Now == Readout.Is.Off));
                Readout.Toggle(key, text); await Till(() => Readout.Now == Readout.Is.Playing); Ears.Hush(); Is("«замолчать» останавливает", Readout.Now == Readout.Is.Off && !Readout.Reads(key));
            }
            finally { Readout.Stop(); (Readout.Make, Readout.Play, Readout.MakeEarly) = (make, play, early); }

            // ---- звонок
            Is("ждёт, если мысль не закончена", Call.Patience("открой браузер и") > 1500 && Call.Patience("который час?") < 500 && Call.Patience("я хочу чтобы") > 1500 && Call.Patience("расскажи о погоде на завтра") is > 500 and < 800);
            using var web = new HttpListener(); int port = 0;
            for (int t = 0; t < 20 && port == 0; t++) { int at = Random.Shared.Next(20000, 60000); try { web.Prefixes.Clear(); web.Prefixes.Add($"http://127.0.0.1:{at}/"); web.Start(); port = at; } catch (HttpListenerException) { } }
            var asked = new List<string>(); int slow = 0; string say = "Привет! Рад тебя слышать, как проходит день и чем тебе сегодня помочь?";
            _ = Task.Run(async () =>
            {
                while (web.IsListening)
                    try
                    {
                        var c = await web.GetContextAsync();
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync(); lock (asked) asked.Add(body);
                                await Task.Delay(slow); c.Response.ContentType = "text/event-stream";
                                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("data: {\"choices\":[{\"delta\":{\"content\":" + JsonSerializer(say) + "},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n")); c.Response.Close();
                            }
                            catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
                        });
                    }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
            });
            static string JsonSerializer(string s) => System.Text.Json.JsonSerializer.Serialize(s);
            AiCustomProvider own = null; Call call = null;
            try
            {
                await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => own = Ai.AddCustom(new AiCustomProvider { Name = "Звонок", BaseUrl = $"http://127.0.0.1:{port}/v1", Model = "m", Kind = "openai", NeedsKey = false }));
                var doc = new ChatDoc { Provider = "c:" + own.Id, Model = "m", Temporary = true, Mode = "chat" }; var s = ChatSession.For(doc);
                var said = new List<string>(); call = new Call(s, x => { lock (said) said.Add(x); }); call.Begin();
                Is("слушает", call.Now == Call.Is.Listening);
                call.OnWords("привет", false); Is("слышит", call.Now == Call.Is.Hearing && call.You == "привет");
                call.OnWords("привет как дела", true);
                Is("ответил вслух", await Till(() => said.Count > 0) && string.Join("", said).Contains("Рад тебя слышать"), string.Join("|", said));
                Is("вопрос и ответ в чате", await Till(() => doc.Messages.Count == 2) && doc.Messages[0].Text == "привет как дела", doc.Messages.Count);
                Is("просит говорить, а не писать", asked[0].Contains("как по телефону"));
                Is("снова слушает", await Till(() => call.Now == Call.Is.Listening));
                slow = 900; call.OnWords("открой настройки", true); await Till(() => call.Now == Call.Is.Thinking); call.OnWords("и сделай звук тише", true);
                Is("добавил по ходу — один вопрос целиком", await Till(() => doc.Messages.Count(m => m.Role == "user") == 2 && doc.Messages.Last(m => m.Role == "user").Text == "открой настройки и сделай звук тише"), string.Join(" | ", doc.Messages.Select(m => m.Role + ":" + m.Text)));
                await Till(() => !s.Busy && call.Now == Call.Is.Listening); slow = 0;
                int n = doc.Messages.Count; call.Mute(); call.OnWords("это не слышно", true); await Task.Delay(900); Is("микрофон выключен — не слышит", doc.Messages.Count == n && call.Muted); call.Mute();
                call.OnWords("положи трубку", true); Is("«положи трубку»", await Till(() => call.Now == Call.Is.Ended) && s.Aloud == null && doc.Messages.Count == n);
            }
            finally { call?.End(); web.Stop(); if (own != null) await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => Ai.RemoveCustom("c:" + own.Id)); }
            return res;
        }
    }
}
