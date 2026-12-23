using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Controls;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Чат как место для работы: варианты ответа, папки, указания, команды через «/».</summary>
        static int RoomsTest(string output)
        {
            var res = Pump(RoomsCheck);
            File.WriteAllLines(output, res);
            return res.Any(l => l.StartsWith("BAD")) ? 1 : 0;
        }

        static async Task<List<string>> RoomsCheck()
        {
            var res = new List<string>();
            void Is(string name, bool ok, object extra = null) => res.Add((ok ? "ok   " : "BAD  ") + name + (ok || extra == null ? "" : "  ← " + extra));
            static string D(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text } }) }.ToJsonString();
            var S = Store.Settings; S.AiFallback = "none"; S.AiReadAloud = false; S.AiStream = true;
            using var ai = new FakeAi(); S.AiProvider = "ollama"; S.AiUrls["ollama"] = $"http://localhost:{ai.Port}/v1"; S.AiModels["ollama"] = "проба";

            // темы: всё должно читаться — в готовых, в своих и с любым главным цветом
            var bad = new List<string>(); Color C(Brush b) => ((SolidColorBrush)b).Color;
            void Look(ChatLook.Theme t, string main)
            {
                var l = ChatLook.Make(t, main);
                foreach (var (name, over, on, need) in new[] { ("текст", l.Ink, l.Back, 9.0), ("текст в пузыре", l.Ink, l.Bubble, 7), ("подпись", l.Soft, l.Back, 4.5), ("подпись на карточке", l.Soft, l.Card, 4.5), ("ссылка", l.Link, l.Card, 4.5), ("код", l.Text, l.Code, 7), ("слово", l.Word, l.Code, 4.5), ("строка", l.Str, l.Code, 4.5), ("заметка", l.Note, l.Code, 4.5), ("число", l.Num, l.Code, 4.5), ("ошибка", l.Bad, l.Code, 4.5), ("на кнопке", l.MainInk, l.Main, 4.5), ("маркер", l.Ink, l.Marker, 4.5), ("выделение", l.Ink, l.Pick, 3) })
                    if (ChatLook.Contrast(C(over), C(on)) is var k && k < need) bad.Add($"{t.Name}/{main} {name} {k:0.0}");
            }
            foreach (var t in ChatLook.Themes) foreach (var (hex, _) in ChatLook.Mains) Look(t, hex);
            Is("готовые темы читаются с любым главным цветом", bad.Count == 0, string.Join("; ", bad.Take(6)) + " · " + bad.Count); bad.Clear();
            for (int hue = 0; hue < 360; hue += 24) for (int light = 0; light <= 100; light += 5) Look(ChatLook.Own(ChatWindow.FromTone(hue, light / 100.0)), "");
            Is("свой фон любой — текст виден", bad.Count == 0, string.Join("; ", bad.Take(6)) + " · " + bad.Count);
            S.ChatTheme = "snow"; ChatLook.Renew(); Is("островок от темы чата не меняется", ChatLook.Chat.Light && !ChatLook.Island.Light && C(ChatLook.Island.Ink) == Colors.White);
            S.ChatPicture = Path.Combine(Store.Dir, "нет.jpg"); S.ChatBack = "picture"; Is("картинку удалили — просто ровный фон", ChatLook.Chat.Wall() == null);
            S.ChatTheme = "graphite"; S.ChatBack = "none"; ChatLook.Renew();

            var d = Chats.New(); var s = ChatSession.For(d); d.Mode = "chat";
            d.Rules = "Отвечай стихами"; Chats.AddFolder("Диплом"); Chats.Folders.First(f => f.Name == "Диплом").Rules = "Пиши научно"; d.Folder = "Диплом";
            ai.Sse(D("Первый")); await s.Send("Вопрос");
            Is("указания разговора и папки дошли до модели", ai.Got[^1].ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) is var sent && sent.Contains("Отвечай стихами") && sent.Contains("Пиши научно"));
            ai.Sse(D("Второй")); await s.Again(1); ai.Sse(D("Третий")); await s.Again(1);
            Is("новый ответ не стирает прежние", d.Messages.Count == 2 && d.Messages[1].Text == "Третий" && d.Messages[1].Others?.Count == 2 && d.Messages[1].Place == 2, d.Messages[^1].Text + " " + d.Messages[^1].Others?.Count);
            s.Turn(d.Messages[1], -1); var two = d.Messages[1].Text; s.Turn(d.Messages[1], -1); var one = d.Messages[1].Text; s.Turn(d.Messages[1], -1);
            Is("листается назад и не уходит за край", two == "Второй" && one == "Первый" && d.Messages[1].Text == "Первый" && d.Messages[1].Place == 0, two + " " + one);
            s.Turn(d.Messages[1], 1); s.Turn(d.Messages[1], 1);
            Is("и вперёд, порядок прежний", d.Messages[1].Text == "Третий" && string.Join(" ", ChatSession.Versions(d.Messages[1]).Select(m => m.Text)) == "Первый Второй Третий");
            ai.Sse(D("Дальше")); await s.Send("Ещё вопрос");
            Is("модель видит только выбранный вариант", !ai.Got[^1].ToString().Contains("Первый") && ai.Got[^1]["messages"].AsArray().Any(m => (string)m["content"] is { } c && c.Contains("Третий")));
            ai.Fail(500, "сломалось"); ai.Fail(500, "сломалось"); ai.Fail(500, "сломалось"); await s.Again(3);
            Is("не вышло ответить заново — прежний ответ на месте", d.Messages.Count == 4 && d.Messages[3].Text == "Дальше" && s.Error != null, d.Messages.Count + " " + s.Error);
            ai.Next.Clear();
            var disk = File.ReadAllText(Path.Combine(Store.Dir, "chats", d.Id + ".json"));
            Is("варианты и папка сохранены", disk.Contains("Первый") && disk.Contains("Диплом") && disk.Contains("Отвечай стихами"));
            Is("страница сохраняется целиком", Chats.Export(d, true) is var page && page.Contains("Третий") && page.Contains("<html") && Chats.Export(d, false).Contains("Дальше"));
            var web = Chats.Html("# План\n\n- раз\n  - внутри **жирно**\n- [x] два\n\n1. шаг\n2. ещё\n\n| а | б |\n|---|--:|\n| 1 | `x*y*z` |\n\n> цитата\n\n```js\nalert(\"<b>\")\n```\n[сайт](https://a.b/c?d=1&e=2) <script>alert(1)</script> [зло](javascript:alert(1)) 2*3*4");
            Is("разметка на странице настоящая", new[] { "<h2>План</h2>", "<ul><li>раз<ul><li>внутри <b>жирно</b></li></ul></li><li>☑ два</li></ul>", "<ol><li>шаг</li><li>ещё</li></ol>", "<th style=\"text-align:right\">б</th>", "<code>x*y*z</code>", "<blockquote><p>цитата</p></blockquote>", "<pre><code>alert(&quot;&lt;b&gt;&quot;)</code></pre>", "href=\"https://a.b/c?d=1&amp;e=2\"", "2*3*4" }.Where(x => !web.Contains(x)).ToList() is { Count: 0 }, web);
            Is("чужой код на странице не выполнится", !web.Contains("<script") && !web.Contains("href=\"javascript"));
            Chats.RenameFolder(Chats.FolderOf(d), "Учёба"); Is("папку переименовали — разговор в ней", d.Folder == "Учёба" && Chats.FolderOf(d)?.Rules == "Пиши научно");
            Chats.RenameFolder(Chats.FolderOf(d), null); Is("папку убрали — разговор остался", Chats.FolderOf(d) == null && Chats.All.Contains(d) && Chats.Folders.Count == 0);

            await await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                var hit = "";
                var c = new Composer(() => s, false) { Commands = () => new[] { new Composer.Slash("новый", "Новый разговор", null, () => hit = "новый"), new Composer.Slash("папка", "Положить в папку", null, () => hit = "папка") } };
                var w = new Window { Content = c, Width = 500, Height = 160, Left = 60, Top = 420, Title = "Проверка команд" };
                w.Show(); w.Activate(); c.Box.Focus(); await Task.Delay(300);
                void Press(Key k) => c.Box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(c.Box), 0, k) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                if (!c.Box.IsKeyboardFocusWithin) { Is("команды через «/»: окно проверки не получило фокус — пропущено", true); w.Close(); return; }
                c.Box.Text = "/пап"; Press(Key.Enter); Is("«/пап» и Enter — папка", hit == "папка" && c.Box.Text == "", hit + "|" + c.Box.Text);
                c.Box.Text = "/"; Press(Key.Down); Press(Key.Enter); Is("стрелка выбирает следующую", hit == "папка", hit);
                c.Box.Text = "/письмо"; Press(Key.Tab); Is("готовая просьба встаёт в поле, пропуск выделен", c.Box.SelectedText.StartsWith('[') && c.Box.SelectedText.EndsWith(']'), c.Box.Text);
                c.Box.Text = "/usr/bin/python — что это?"; hit = ""; int was = d.Messages.Count; ai.Sse(D("Путь")); Press(Key.Enter); await Task.Delay(900);
                Is("обычный текст со «/» отправляется как есть", hit == "" && d.Messages.Count > was, d.Messages.Count);
                w.Close();
            });
            Chats.Delete(d);
            return res;
        }
    }
}
