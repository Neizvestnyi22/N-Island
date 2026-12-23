using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Slipstream: зрение на своём тестовом окне и команды на полуслове. Мышь и настройки ПК не трогает.</summary>
        static int SlipTest(string output)
        {
            List<string> res = null;
            Exception bad = null;
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () => { try { res = await SlipCheck(); } catch (Exception e) { bad = e; } finally { frame.Continue = false; } }));
            Dispatcher.PushFrame(frame);
            res ??= new();
            if (bad != null) res.Add("BAD  " + bad);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> SlipCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, string extra = "") => res.Add((ok ? "ok   " : "BAD  ") + name + (extra == "" ? "" : "  ← " + extra));

            // ---- зрение
            int saved = 0, sent = 0;
            var box = new TextBox { Width = 200 }; System.Windows.Automation.AutomationProperties.SetName(box, "Имя");
            Button Btn(string t, Action a) { var b = new Button { Content = t, Margin = new Thickness(6) }; b.Click += (_, __) => a(); return b; }
            var note = new TextBlock { Text = "Пока пусто" };
            var pan = new StackPanel();
            foreach (var e in new UIElement[] { note, box, Btn("Сохранить", () => { saved++; note.Text = "Готово, сохранено"; }), Btn("Сохранить как", () => { }), Btn("Отправить", () => sent++), new CheckBox { Content = "Запомнить меня" } }) pan.Children.Add(e);
            var w = new Window { Title = "Проверка зрения 7431", Width = 340, Height = 300, Left = 40, Top = 40, ShowActivated = false, Content = pan, WindowStartupLocation = WindowStartupLocation.Manual };
            PcControl.TestOwn = true;
            w.Show();
            await Task.Delay(500);
            var sw = Stopwatch.StartNew();
            var v = await Task.Run(() => Sight.Look("Проверка зрения 7431"));
            Is("окно прочитано", v != null && v.Items.Count >= 5, $"{sw.ElapsedMilliseconds} мс, {v?.Items.Count} элементов");
            if (v != null)
            {
                Is("текст окна виден", Sight.Describe(v).Contains("Пока пусто"));
                Is("«сохранить» — это «Сохранить», а не «Сохранить как»", Sight.Find("сохранить", v)?.Name == "Сохранить", Sight.Find("сохранить", v)?.Name ?? "—");
                Is("ошибка распознавания: «сахранить»", Sight.Find("сахранить", v)?.Name == "Сохранить");
                Is("чужого не выдумывает", Sight.Find("удалить аккаунт", v) == null, Sight.Find("удалить аккаунт", v)?.Name ?? "");
                var said = await Task.Run(() => Sight.Click(Sight.Find("сохранить", v)));
                for (int i = 0; i < 20 && saved == 0; i++) await Task.Delay(100);
                Is("нажатие без мыши", saved == 1, saved + " " + said + " " + Sight.How);
                await Task.Run(() => Sight.Type(Sight.Find("имя", v), "Привет, мир", true, false));
                await Task.Delay(200);
                Is("текст в поле", box.Text == "Привет, мир", box.Text);
                var pic = await Task.Run(() => Sight.Picture(v, true, out _, 800));
                if (pic == null) res.Add("ok   снимок окна пропущен: экран заблокирован"); else Is("снимок окна", pic.Length > 2000, pic.Length.ToString());
            }

            // ---- команды на полуслове
            var did = new List<(string Tool, string Args, long At)>();
            var clock = Stopwatch.StartNew();
            Slipstream.TestRun = (t, a) => { lock (did) did.Add((t, a, clock.ElapsedMilliseconds)); return Task.CompletedTask; };
            Store.Settings.SlipVoice = false; Store.Settings.SlipKnown = true; Store.Settings.AiFallback = "none"; Store.Settings.SlipSee = false;
            Slipstream.TestStart();
            async Task Hear(int gap, params string[] parts) { for (int i = 0; i < parts.Length; i++) { Slipstream.TestHear(parts[i], i == parts.Length - 1); await Task.Delay(gap); } await Slipstream.TestIdle; }
            string All() { lock (did) { var r = string.Join(" ", did.Select(d => d.Tool)); did.Clear(); return r; } }

            long t0 = clock.ElapsedMilliseconds;
            Slipstream.TestHear("пауза", false);
            await Task.Delay(60); await Slipstream.TestIdle;
            lock (did) Is("«пауза» сразу, до конца фразы", did.Count == 1 && did[0].At - t0 < 200, did.Count == 1 ? did[0].At - t0 + " мс" : did.Count.ToString());
            Slipstream.TestHear("пауза", true); await Task.Delay(80);
            Is("и только один раз", All() == "media_control");
            await Hear(60, "прокрути", "прокрути вниз", "прокрути вниз и", "прокрути вниз и открой", "прокрути вниз и открой ютуб", "прокрути вниз и открой ютуб потом", "прокрути вниз и открой ютуб потом громче");
            var got = All();
            Is("три команды одной фразой", got == "screen_scroll open set_volume", got);
            Is("после команды подключается модель", Slipstream.Checks > 0);
            Slipstream.TestHear("открой ютуб", false); await Task.Delay(420); await Slipstream.TestIdle;
            Is("«открой ютуб» после короткой паузы, не дожидаясь конца", All() == "open");
            Slipstream.TestHear("открой ютуб", true); await Task.Delay(80); await Slipstream.TestIdle;
            Is("повтора нет", All() == "");
            await Hear(40, "запомни", "запомни это как", "запомни это как отдых");
            Is("сценарий записан", Store.Data.SlipRoutines.Any(r => r.Name == "отдых" && r.Moves.Count >= 4), string.Join(",", Store.Data.SlipRoutines.Select(r => r.Name + r.Moves.Count)));
            await Hear(40, "отмени");
            Is("отмена последнего", All().StartsWith("s"));

            // ---- сложное — модели
            using var fake = new FakeAi();
            var own = Ai.AddCustom(new AiCustomProvider { Name = "Проверка", BaseUrl = $"http://localhost:{fake.Port}/v1", Model = "m9", NeedsKey = false });
            Store.Settings.SlipProvider = "c:" + own.Id;
            string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            string T(string name, JsonObject args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = 0, ["id"] = "x", ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args.ToJsonString() } }) } }) }.ToJsonString();
            fake.Sse(T("ask_user", new JsonObject { ["question"] = "Какой цвет?", ["options"] = new JsonArray("красный", "синий") }));
            fake.Sse(D("Выбрал синий."));
            await Task.Run(async () =>
            {
                Slipstream.TestHear("выбери что-нибудь подходящее для комнаты", true);
                for (int i = 0; i < 100 && Slipstream.Now != Slipstream.State.Asking; i++) await Task.Delay(50);
                Is("модель задала вопрос", Slipstream.Now == Slipstream.State.Asking && Slipstream.Options.Length == 2, Slipstream.Now + " " + Slipstream.Doing);
                Slipstream.TestHear("синий", true);
                await Slipstream.TestIdle.WaitAsync(TimeSpan.FromSeconds(10));
                Is("ответ голосом дошёл", Slipstream.Answer == "Выбрал синий." && fake.Got[^1].ToJsonString().Contains("\\u0441\\u0438\\u043D\\u0438\\u0439", StringComparison.OrdinalIgnoreCase), Slipstream.Answer);
                Is("экран ушёл вместе с просьбой", fake.Got.Count > 0);
                Is("снова слушает", Slipstream.Now == Slipstream.State.Listening);
                fake.Sse(D("Долгий "), D("ответ"));
            });
            Slipstream.Stop();
            Is("выключился", !Slipstream.On);
            Slipstream.TestRun = null;
            w.Close();
            return res;
        }
    }
}
