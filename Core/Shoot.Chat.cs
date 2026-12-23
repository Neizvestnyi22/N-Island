using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using NIsland.Services;

namespace NIsland.Core
{
    static partial class Shoot
    {
        internal const string Rich1 = """
            # Заголовок
            Обычный, **жирный**, *курсив*, ***оба***, ~~зачёркнутый~~, ++подчёркнутый++, ==выделенный==, ||скрытый||, H~2~O, x^2^, <kbd>Ctrl</kbd> + <kbd>C</kbd>, `код`, :rocket: и сноска[^1].

            1. Первый пункт с $E = mc^2$
               - вложенный
                 - ещё глубже

               Продолжение пункта
            2. Второй
            - [x] сделано
            - [ ] осталось

            > Простая цитата
            > в две строки

            > [!WARNING] Осторожно
            > - пункт в выноске
            > - **второй**

            > [!TIP]
            > Совет одной строкой.

            | Слева | По центру | Справа |
            |:--|:-:|--:|
            | молоко | 2 | 84,50 |
            | хлеб с отрубями | 1 | 1 031,00 |

            <details><summary>Подробнее о **ценах**</summary>
            внутри
            </details>

            Термин
            : объяснение термина

            ![Картинка](https://example.com/a.png)

            [^1]: Текст сноски.
            """;
        internal const string Rich2 = """
            $$x_{1,2} = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}, \quad \sum_{i=1}^{n} i^2 = \frac{n(n+1)(2n+1)}{6}$$
            $$\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}, \qquad \lim_{x \to 0} \frac{\sin x}{x} = 1$$
            $$A = \begin{pmatrix} 1 & 2 \\ 3 & 4 \end{pmatrix}, \quad f(x) = \begin{cases} x^2, & x \ge 0 \\ -x, & \text{иначе} \end{cases}$$
            $$\begin{aligned} (a+b)^2 &= (a+b)(a+b) \\ &= a^2 + 2ab + b^2 \end{aligned}$$
            $$\left( \frac{\partial u}{\partial t} \right)^2 + \overline{z} \cdot \vec{v} + \hat{x} = \underbrace{1 + 1 + \dots + 1}_{n} \in \mathbb{R}, \ \sqrt[3]{\frac{1}{1+\frac{1}{x}}}$$
            Скорость $v = \frac{s}{t}$ в строке, а также $\alpha_i^2 \ne \beta$ и \(\sum_{k} a_k\).

            ```diff
            - было
            + стало
            ```
            """;
        internal const string Rich3 = """
            ```mermaid
            graph TD
              A([Начало]) --> B{Есть интернет?}
              B -->|да| C[Скачать обновление]
              B -->|нет| D[Подождать минуту]
              D --> B
              C --> E[(Проверить файл)] --> F((Готово))
              C -.-> G[Записать в журнал]
            ```
            ```mermaid
            sequenceDiagram
              participant П as Пользователь
              participant О as Островок
              П->>О: Включи музыку
              О->>О: Ищет песню
              О-->>П: Играет
              Note over П,О: Всё на этом ПК
            ```
            ```mermaid
            pie title Время
              "Работа" : 45
              "Сон" : 30
              "Игры" : 25
            ```
            ```mermaid
            xychart-beta
              title "Продажи"
              x-axis [янв, фев, мар, апр]
              bar [12, 25, 18, 31]
              line [10, 20, 20, 28]
            ```
            """;

        /// <summary>Снимки чата с придуманным разговором: окно, узкое окно, островок, настройки голоса.</summary>
        static async Task ShootChat(string dir)
        {
            var d = Chats.New();
            d.Messages.Add(new AiMessage("user", "Сравни три редактора кода и покажи, как поставить лучший") { At = DateTime.Now });
            d.Messages.Add(new AiMessage("assistant", "## Коротко\nДля начала подойдёт **VS Code**: бесплатный, лёгкий и с тысячами расширений.\n\n| Редактор | Цена | Память |\n|---|---|---|\n| VS Code | бесплатно | ~400 МБ |\n| Rider | от $15 | ~2 ГБ |\n| Zed | бесплатно | ~200 МБ |\n\nКак поставить:\n\n1. Открой `PowerShell`\n2. Выполни команду:\n\n```powershell\n# ставит редактор для текущего пользователя\nwinget install --id Microsoft.VisualStudioCode\n```\n\n- [x] проверил цены на [сайте](https://code.visualstudio.com)\n- [ ] осталось выбрать тему\n\n> Rider удобнее для больших проектов на C#.")
            {
                At = DateTime.Now, Model = "Groq · llama-3.3-70b", Ms = 2350, In = 812, Out = 244, Star = true,
                Steps = new() { new AiStep { Tool = "web_search", Title = "Поиск в интернете", What = "лучшие редакторы кода 2026", State = "ok", Result = "1. …", Ms = 640 }, new AiStep { Tool = "web_page", Title = "Чтение страницы", What = "code.visualstudio.com", State = "ok", Ms = 910 } },
                Next = new[] { "Поставь VS Code сам", "Какие расширения нужны для C#?" },
            });
            Chats.Save(d);
            foreach (var t in new[] { "Рецепт борща на четверых", "Почему ноутбук греется", "Письмо в поддержку" }) { var x = new AiMessage("user", t); var y = Chats.Branch(d, 0); y.Title = t; y.Messages.Add(x); Chats.Save(y); }
            Chats.AddFolder("Диплом"); foreach (var x in Chats.All.Where(x => x.Id != "main" && x != d).Take(2)) x.Folder = "Диплом";
            d.Messages[1] = d.Messages[1] with { Others = new() { new AiMessage("assistant", "Возьми VS Code.") }, Place = 1 };
            ChatWindow.Open(null, d);
            var w = Application.Current.Windows.OfType<ChatWindow>().First();
            await Task.Delay(1200);
            Save((FrameworkElement)w.Content, Color.FromRgb(0x16, 0x16, 0x17), Path.Combine(dir, "c-chat.png"));
            w.Width = 560; await Task.Delay(500);
            Save((FrameworkElement)w.Content, Color.FromRgb(0x16, 0x16, 0x17), Path.Combine(dir, "c-chat-narrow.png"));
            w.Width = 1040; await Task.Delay(200);
            var S = Store.Settings;
            async Task Look(string name, string theme, string main, string back, string shape, string width, string font, bool panel)
            {
                (S.ChatTheme, S.ChatMain, S.ChatBack, S.ChatShape, S.ChatWidth, S.ChatFont) = (theme, main, back, shape, width, font); ChatLook.Renew(); w.ShowLook(panel); await Task.Delay(450);
                Save((FrameworkElement)w.Content, ((SolidColorBrush)w.Background).Color, Path.Combine(dir, $"c-look-{name}.png"));
            }
            w.Width = 1240;
            await Look("snow", "snow", "", "none", "bubble", "normal", "", true); await Look("paper", "paper", "", "lines", "card", "normal", "serif", false);
            await Look("night", "night", "", "light", "bubble", "wide", "", true); await Look("forest", "forest", "#D9A65C", "dots", "plain", "normal", "", false); await Look("own", "own", "#DB8A78", "none", "card", "normal", "", true);
            S.AiReadAloud = false; (S.ChatTheme, S.ChatMain, S.ChatShape) = ("fog", "", "bubble"); ChatLook.Renew(); w.ShowLook(false); Services.Readout.Make = (_, _, _) => Task.FromResult<Services.Tongue.Voice>(null); Services.Readout.Play = (_, _, ct) => Task.Delay(3000, ct); Services.Readout.Start(d.Messages[1], d.Messages[1].Text);
            await Look("fog", "fog", "#7DB58A", "dots", "bubble", "normal", "clear", false); Services.Readout.Stop();
            await Look("back", "graphite", "", "none", "bubble", "normal", "", false); w.Width = 1040;
            var (make, play) = (Services.Readout.Make, Services.Readout.Play);
            Services.Readout.Make = (_, _, _) => Task.FromResult<Services.Tongue.Voice>(null); Services.Readout.Play = (_, _, ct) => Task.Delay(4000, ct);
            Services.Readout.Start(d.Messages[1], d.Messages[1].Text); await Task.Delay(500);
            Save((FrameworkElement)w.Content, Color.FromRgb(0x16, 0x16, 0x17), Path.Combine(dir, "c-chat-read.png"));
            Services.Readout.Stop(); (Services.Readout.Make, Services.Readout.Play) = (make, play);
            foreach (var (n, set) in new (string, Action<Services.Call>)[] { ("listen", _ => { }), ("hear", c => c.OnWords("подскажи, какой редактор лучше для питона и что к нему поставить", false)), ("small", _ => { }) })
            {
                var c = new Services.Call(Services.ChatSession.For(d), _ => { }); c.Begin(); set(c);
                var box = CallWindow.Show(c); if (n == "small") ((Controls.CallView)((System.Windows.Controls.Border)box.Content).Child).Small = true;
                await Task.Delay(600);
                Save((FrameworkElement)box.Content, Color.FromRgb(0x30, 0x34, 0x3A), Path.Combine(dir, "c-call-" + n + ".png")); c.End(); CallWindow.Show(null); await Task.Delay(100);
            }
            ChatWindow.Open(null, Chats.New()); await Task.Delay(900);
            Save((FrameworkElement)w.Content, Color.FromRgb(0x16, 0x16, 0x17), Path.Combine(dir, "c-chat-new.png"));
            w.Close();
            // всё форматирование на одном длинном листе
            foreach (var (name, text) in new[] { ("c-md1", Rich1), ("c-md2", Rich2), ("c-md3", Rich3) })
            {
                var v = new Controls.MarkdownView(15) { Width = 760, Margin = new Thickness(24) }; v.Set(text);
                var host = new Window { Content = new System.Windows.Controls.Border { Background = new SolidColorBrush(Looks.Bg), Child = v }, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Left = -3000, Top = 0, MaxHeight = 4000, Foreground = Brushes.White, FontFamily = Looks.Font };
                host.Show(); await Task.Delay(500);
                Save((FrameworkElement)host.Content, Looks.Bg, Path.Combine(dir, name + ".png")); host.Close();
            }
            lock (Ai.Chat) Ai.Chat.AddRange(d.Messages);
            foreach (var tab in new[] { "ai", "plugins", "aiagent", "aimem", "slip" })
            {
                App.ShowSettings(tab); await Task.Delay(600);
                var sw = Application.Current.Windows.OfType<SettingsWindow>().First();
                Save((FrameworkElement)sw.PageRoot, Looks.Bg, Path.Combine(dir, "s-" + tab + ".png"));
            }
            SlipstreamPill.Wire();
            Slipstream.TestRun = (_, _) => Task.CompletedTask;
            Slipstream.TestStart();
            Slipstream.TestHear("прокрути вниз и открой ютуб", true); await Task.Delay(900);
            if (Application.Current.Windows.OfType<SlipstreamPill>().FirstOrDefault() is { } pill) Save((FrameworkElement)pill.Content, Color.FromRgb(0x40, 0x4A, 0x58), Path.Combine(dir, "c-slip.png"));
            if (Application.Current.Windows.OfType<SlipstreamPill>().FirstOrDefault() is { } bar)
            {
                bar.TestMenu(); await Task.Delay(500);
                Save((FrameworkElement)bar.Content, Color.FromRgb(0x40, 0x4A, 0x58), Path.Combine(dir, "c-slipmenu.png"));
                int n = 0;
                foreach (var kind in new[] { "circle", "box", "underline", "arrow", "check", "text" })
                {
                    Slipstream.Mark(new System.Drawing.Rectangle(500, 300, 150, 44), kind is "circle" or "arrow" or "text" ? "Включается здесь" : "", kind, new[] { null, "yellow", "red", "green", "green", null }[n]);
                    await Task.Delay(700);
                    if (SlipstreamPill.TestMark is { } mark) Save((FrameworkElement)mark.Content, Color.FromRgb(0xE8, 0xEA, 0xEE), Path.Combine(dir, $"c-mark{n}.png"));
                    n++;
                }
            }
            foreach (var (name, m) in new[]
            {
                ("step", new SlipMark(new(500, 300, 150, 44), "step", "Открой вкладку «Вставка» — на ней таблицы и рисунки", Badge: "2", Lesson: true)),
                ("spot", new SlipMark(new(500, 300, 150, 44), "spot", "Сюда")), ("path", new SlipMark(new(420, 260, 90, 34), "path", "Перетащи сюда", To: new(700, 430, 120, 60))),
            })
            {
                Slipstream.Mark(m); await Task.Delay(700);
                if (SlipstreamPill.TestMark is { } mark) Save((FrameworkElement)mark.Content, Color.FromRgb(0xE8, 0xEA, 0xEE), Path.Combine(dir, $"c-mark-{name}.png"));
            }
            using (var end = new System.Threading.CancellationTokenSource())
            {
                _ = Slipstream.Teach(I18n.T("Шаг") + " 2 " + I18n.T("из") + " 5", "Открой вкладку «Вставка» — на ней таблицы и рисунки", new[] { "Дальше", "Сделай сам", "Назад" }, end.Token);
                await Task.Delay(700);
                if (Application.Current.Windows.OfType<SlipstreamPill>().FirstOrDefault() is { } lesson) Save((FrameworkElement)lesson.Content, Color.FromRgb(0x40, 0x4A, 0x58), Path.Combine(dir, "c-lesson.png"));
                end.Cancel();
            }
            Slipstream.Stop(); Slipstream.TestRun = null;
            App.Island.Expand("ai", true); await Task.Delay(1500);
            Save(App.Island.Island, Colors.Transparent, Path.Combine(dir, "p-ai.png"));
        }

        /// <summary>Отдельные окна: погода, заметки, монитор, защита.</summary>
        static async Task ShootWindows(string dir)
        {
            Store.Data.Notes = "# Поездка в Карпаты\n- забронировать жильё\n- проверить шины\n\nСбор в **8:00** у вокзала.";
            Store.Data.NotesMore.Add("Идеи для сайта\nТёмная тема и поиск");
            foreach (var t in new[] { "завтра в 9 позвонить в банк", "купить подарок маме", "в пятницу сдать отчёт" }) Daily.AddTodo(t);
            WeatherWindow.Open(); NotesWindow.Open(); MonitorWindow.Open(); App.ShowGuard();
            await Task.Delay(9000);
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
                if (w is WeatherWindow or NotesWindow or MonitorWindow or SettingsWindow) Save((FrameworkElement)w.Content, Color.FromRgb(0x16, 0x16, 0x17), Path.Combine(dir, "c-" + w.GetType().Name + ".png"));
        }
    }
}
