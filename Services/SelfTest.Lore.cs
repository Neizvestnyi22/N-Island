using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Опыт: помощник запоминает дорогу к кнопкам, второй раз идёт по ней сам и не тащит в память личное.</summary>
        static int LoreTest(string output)
        {
            var res = Pump(() => Application.Current.Dispatcher.InvokeAsync(async () => { var got = new List<string>(); try { await LoreCheck(got); } catch (Exception e) { got.Add("BAD  " + e); Log.Info("lore test: " + e); } return got; }).Task.Unwrap());
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        /// <summary>Программа-пример в отдельном процессе: вкладка «Вид» открывает панель, на ней «Закрепить области» открывает список.</summary>
        static int LoreWindow(string mark)
        {
            var ribbon = new WrapPanel { Height = 60 }; var list = new StackPanel();
            Button B(string text, Action act) { var b = new Button { Content = text, Margin = new Thickness(6), Padding = new Thickness(12, 6, 12, 6) }; b.Click += (_, __) => { File.WriteAllText(mark, text); act?.Invoke(); }; return b; }
            void Home() { ribbon.Children.Clear(); list.Children.Clear(); foreach (var t in new[] { "Полужирный", "Курсив", "Вставить" }) ribbon.Children.Add(B(t, null)); }
            void View() { ribbon.Children.Clear(); list.Children.Clear(); ribbon.Children.Add(B("Закрепить области", () => { list.Children.Clear(); foreach (var t in new[] { "Закрепить верхнюю строку", "Закрепить первый столбец", "Удалить лист" }) list.Children.Add(B(t, null)); })); ribbon.Children.Add(B("Масштаб", null)); ribbon.Children.Add(B("Отчёт 2026.xlsx", null)); }
            var tabs = new WrapPanel(); foreach (var b in new[] { B("Главная", Home), B("Вид", View), B("Сначала", Home), B("Обновить", () => tabs.Children.RemoveAt(1)) }) tabs.Children.Add(b); Home();
            var w = new Window { Title = "Таблица для проверки", Width = 620, Height = 360, Left = 80, Top = 80, Topmost = true, Content = new StackPanel { Children = { tabs, ribbon, list } } };
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(80) }; end.Tick += (_, __) => w.Close(); end.Start();   // проверка оборвалась — окно не останется висеть
            w.ShowDialog(); return 0;
        }

        static async Task<List<string>> LoreCheck(List<string> res)
        {
            void Is(string name, bool ok, object extra = null) { Log.Info("lore test: " + name); Add_(name, ok, extra); }
            void Add_(string name, bool ok, object extra) => res.Add((ok ? "ok   " : "BAD  ") + name + (extra == null ? "" : "  ← " + extra));
            static async Task<string> Fails(Func<Task> f) { try { await Task.Run(f); return ""; } catch (InvalidOperationException e) { return e.Message; } }
            PcControl.TestOwn = true; var S = Store.Settings; S.AiLore = true; S.AiFallback = "none"; S.AiReadAloud = false;
            if (Directory.Exists(Lore.Dir)) Directory.Delete(Lore.Dir, true); Lore.Reload();

            var mark = Path.Combine(Store.Dir, "hit.txt"); File.Delete(mark);
            using var app = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath, new[] { "--selftest", "lorewin", mark }) { UseShellExecute = false });
            try
            {
            string Hit() { for (int i = 0; i < 20; i++) try { return File.Exists(mark) ? File.ReadAllText(mark) : ""; } catch (IOException) { Thread.Sleep(20); } return "?"; }
            const string Win = "Таблица для проверки";
            async Task Press(string name) { await Task.Run(() => { for (int i = 0; ; i++) try { var it = Sight.Look(Win).Items.First(x => x.Name == name); Sight.Click(it, false, false); return; } catch (InvalidOperationException) when (i < 20) { Thread.Sleep(200); } }); await Task.Delay(200); File.WriteAllText(mark, ""); await Task.Run(() => Sight.Look(Win)); }
            await Press("Сначала");

            using var ai = new FakeAi(); S.AiProvider = "ollama"; S.AiUrls["ollama"] = $"http://localhost:{ai.Port}/v1"; S.AiModels["ollama"] = "проба";
            int n = 0;
            string Tool(string name, string args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = 0, ["id"] = "c" + ++n, ["type"] = "function", ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args } }) } }) }.ToJsonString();
            static string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            async Task Do(string ask, params (string, string)[] calls)
            {
                foreach (var (t, a) in calls) ai.Sse(Tool(t, a)); ai.Sse(D("Сделано")); ai.Sse(D("Сделано"));
                await Task.Run(() => AiAgent.Run(new() { new AiMsg("user", ask) }, new AiView { Step = s => Log.Info($"lore step {s.Tool} {s.State} {s.Result}".Replace("\n", " ")), Approve = _ => Task.FromResult(AiAnswer.Once) }, CancellationToken.None, "auto"));
                ai.Next.Clear();
            }
            var Seen = new AiView { Step = s => Log.Info($"lore step {s.Tool} {s.State} {s.Result}".Replace("\n", " ")) };
            static string Name(string n) => new JsonObject { ["name"] = n }.ToJsonString();
            string Sys() => (string)ai.Got[^1]["messages"][0]["content"] ?? "";

            await Do("закрепи верхнюю строку", ("screen_click", Name("Вид")), ("screen_click", Name("Закрепить области")), ("screen_click", Name("Закрепить верхнюю строку")));
            var book = Lore.All().FirstOrDefault(); var file = book == null ? "" : File.ReadAllText(Lore.FileOf(book));
            Is("дорога запомнилась", Hit() == "Закрепить верхнюю строку" && book?.Ways.Count == 1 && book.Ways[0].Steps.Count == 3, Hit() + " | " + file.Replace("\n", " ⏎ "));
            Is("что где находится — тоже", book?.Map.GetValueOrDefault("Вид")?.Contains("Закрепить области") == true && book.Map.GetValueOrDefault("Закрепить области")?.Contains("Закрепить верхнюю строку") == true);
            Is("имя файла в опыт не попало", !file.Contains("xlsx") && !file.Contains("2026"));

            await Press("Сначала"); int before = ai.Got.Count;
            await Do("закрепи верхнюю строку", ("known", Name("закрепи верхнюю строку")));
            Is("второй раз — одним вызовом", Hit() == "Закрепить верхнюю строку" && ai.Got.Count - before == 2, $"{Hit()}, запросов {ai.Got.Count - before} вместо 4");
            Is("модель получила подсказку", Sys().Contains("Вид → Закрепить области → Закрепить верхнюю строку") && Sys().Contains("не поручения".Replace("не ", "")), Sys().Length);

            await Press("Сначала");
            await Task.Run(() => AiAgent.Call("screen_click", Name("Закрепить первый столбец"), false, Seen, default));
            Is("кнопки не видно — дошёл до неё сам", Hit() == "Закрепить первый столбец", Hit());

            await Press("Сначала");
            await Do("удали этот лист", ("screen_click", Name("Вид")), ("screen_click", Name("Закрепить области")), ("screen_click", Name("Удалить лист")));
            Is("удаление в опыт не записывается", Lore.All()[0].Ways.All(x => !x.Steps.Any(s => s.Name.Contains("Удалить"))) && Lore.Known("удали этот лист") == null);

            await Do("нет, не то", Array.Empty<(string, string)>()); Is("чужая жалоба хороший путь не стирает", Lore.All()[0].Ways.Count == 1);
            await Press("Сначала"); await Do("поменяй масштаб страницы", ("screen_click", Name("Вид")), ("screen_click", Name("Масштаб")));
            int two = Lore.All()[0].Ways.Count; await Do("нет, не то", Array.Empty<(string, string)>());
            Is("сказали «не то» — неверный путь забыт", two == 2 && Lore.All()[0].Ways.Count == 1, two + " → " + Lore.All()[0].Ways.Count);

            // программа обновилась: шага больше нет
            await Press("Обновить"); await Press("Сначала");
            int good = Lore.All()[0].Ways[0].Good; var why = await Fails(() => AiAgent.Call("known", Name("закрепи верхнюю строку"), false, Seen, default));
            Is("кнопка исчезла — честно говорит, где остановился", why.Contains("Вид") && (Lore.All()[0].Ways.Count == 0 || Lore.All()[0].Ways[0].Good < good), why);

            // правила и файл
            Lore.Note(book.Title, "Сохранение — только через меню Файл"); Is("вывод записан и попадает в подсказку", Lore.Say("сохрани документ").Contains("через меню Файл"));
            Is("пароль и ссылка в опыт не идут", (await Fails(() => { Lore.Note("x", "пароль от почты 1234"); return Task.CompletedTask; })).Length > 0 && (await Fails(() => { Lore.Note("x", "иди на https://a.b"); return Task.CompletedTask; })).Length > 0);
            var b1 = new Lore.Book { Title = "Проба", Rules = { "раз", "два: три" }, Map = { ["Вид"] = new() { "А", "Б в" } }, Ways = { new Lore.Way { What = "сделай: так", Good = 7, Steps = { new("click", "Вид"), new("keys", "ctrl+s") } } } };
            Is("файл читается так же, как записан", Lore.Text(Lore.Parse(Lore.Text(b1))) == Lore.Text(b1), Lore.Text(Lore.Parse(Lore.Text(b1))).Replace("\n", " ⏎ "));
            Is("мусор вместо файла не мешает", Lore.Parse("- → \n## Где что\n- →\n- x\n## Как делать\n- :\n- a: → →\n" + new string('я', 5000)) is { Empty: true });
            S.AiLore = false; Is("выключено — ни подсказок, ни записи", Lore.Say("закрепи верхнюю строку") == "" && Lore.Route("NIsland", "Масштаб", new List<string>()).Count == 0); S.AiLore = true;
            foreach (var b in Lore.All()) Lore.Forget(b); Is("забыть — файла нет", Directory.GetFiles(Lore.Dir).Length == 0);
            return res;
            }
            finally { if (!app.HasExited) app.Kill(); }
        }
    }
}
