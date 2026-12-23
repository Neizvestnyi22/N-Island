using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Controls;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class SelfTest
    {
        /// <summary>Рисунки в ответах: разбор SVG, стили, обрыв на полуслове, опасные и сломанные файлы.</summary>
        static int DrawTest(string path)
        {
            var res = new List<string>(); void Is(string n, bool ok, object got = null) => res.Add((ok ? "ok   " : "BAD  ") + n + (got == null ? "" : "  ← " + got));
            try
            {
                Is("ядро для ручных стилей", Rust.Hatch(new float[] { 0, 0, 90, 0, 90, 90, 0, 90 }, 5, 0.5f).Length > 40);
                const string house = """
                    <svg viewBox="0 0 400 300" xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8ec5ff"/><stop offset="100%" stop-color="#e8f4ff"/></linearGradient><style>.w{fill:#ffe9b0;stroke:#5a4632;stroke-width:3}</style></defs>
                    <rect width="400" height="300" fill="url(#sky)"/><circle cx="330" cy="60" r="28" fill="#ffd23f"/><rect y="230" width="400" height="70" fill="#7dbb5a"/>
                    <g transform="translate(100 120)"><rect class="w" width="160" height="110"/><path d="M-15 0L80-70l95 70z" fill="#b5483a" stroke="#5a2a22" stroke-width="3"/><rect x="62" y="50" width="36" height="60" fill="#6b4a2f"/><rect x="16" y="30" width="32" height="32" fill="#bfe3ff" stroke="#5a4632" stroke-width="2"/></g>
                    <text x="200" y="285" text-anchor="middle" font-size="16" fill="#223">Дом у леса</text></svg>
                    """;
                var p = SvgPic.Read(house); Is("фигуры и надпись", p.Shapes.Count == 8, p.Shapes.Count); Is("поле", p.Box == new Rect(0, 0, 400, 300), p.Box); Is("закончен", !p.Partial);
                Is("переход цвета", p.Shapes[0].Fill is LinearGradientBrush); Is("цвет из стиля", p.Shapes[3].Fill is SolidColorBrush { Color.R: 0xff, Color.G: 0xe9 } && p.Shapes[3].Width == 3);
                var roof = p.Shapes[4].Area.Bounds; roof.Transform(p.Shapes[4].Turn); Is("крыша на месте", roof == new Rect(85, 50, 190, 70), roof);
                Is("слитные числа и дуги", SvgPic.Path("m1 1a5 5 0 0110 0.5.5h3-3z").StartsWith("m1 1 a5 5 0 0 1 10 0.5 "), SvgPic.Path("m1 1a5 5 0 0110 0.5.5h3-3z"));
                Is("цвета", SvgPic.Shade("#f00") == Colors.Red && SvgPic.Shade("rgb(0, 128 0)") == Colors.Green && SvgPic.Shade("hsl(240,100%,50%)") == Colors.Blue && SvgPic.Shade("rgba(0,0,0,.5)") is { A: 128 } && SvgPic.Shade("чепуха") == null && SvgPic.Shade("none") == null);
                // ответ приходит по кускам: рисунок растёт и ни разу не падает
                int most = 0; bool grows = true; for (int i = 5; i < house.Length; i += 23) { var part = SvgPic.Read(house[..i]); if (part == null) continue; if (part.Shapes.Count < most) grows = false; most = part.Shapes.Count; if (part.Shapes.Count > 0) _ = new SketchView(part, "pencil"); } Is("растёт по мере ответа", grows && most == 8, most);
                foreach (var (n, bad) in new[] { ("сценарий", "<svg><script>alert(1)</script><rect width='9' height='9' onclick='x()'/></svg>"), ("чужой файл", "<!DOCTYPE svg [<!ENTITY x SYSTEM 'file:///c:/windows/win.ini'>]><svg><text>&x;</text><rect width='9' height='9'/></svg>"), ("картинка снаружи", "<svg><image href='http://example.com/a.png' width='9' height='9'/><rect width='9' height='9'/></svg>"), ("бомба", "<!DOCTYPE s [<!ENTITY a 'aaaaaaaaaa'><!ENTITY b '&a;&a;&a;&a;&a;&a;&a;&a;'>]><svg><rect width='9' height='9'/><text>&b;&b;</text></svg>"), ("пустые числа", "<svg viewBox='0 0 0 0'><circle r='1e99'/><path d='M'/><path d='L5 5'/><polygon points='1'/><rect width='9' height='9' transform='scale(0)'/><rect width='NaN' height='9'/><rect width='9' height='9'/></svg>") })
                { var b = SvgPic.Read(bad); foreach (var (k, _) in SketchView.Styles) if (b != null) _ = new SketchView(b, k).Png(); Is(n + " — без вреда", b == null || b.Shapes.Count < 3 && b.Shapes.All(s => s.Text == null || s.Text.Length < 20), b?.Shapes.Count); }
                Is("не рисунок", SvgPic.Read("<div>1</div>") == null && SvgPic.Read(null) == null);
                var dir = Path.Combine(Store.Dir, "draw"); Directory.CreateDirectory(dir); var seen = new HashSet<int>();
                foreach (var (k, name) in SketchView.Styles) { var w = Stopwatch.StartNew(); var png = new SketchView(p, k).Png(); File.WriteAllBytes(Path.Combine(dir, k + ".png"), png); seen.Add(png.Length); Is("стиль «" + name + "»", png.Length > 5000, png.Length / 1024 + " КБ, " + w.ElapsedMilliseconds + " мс"); }
                Is("стили разные", seen.Count == SketchView.Styles.Length);
                var a = new SketchView(p, "pencil").Png(); Is("повтор — тот же рисунок", a.SequenceEqual(new SketchView(p, "pencil").Png()));
                var md = new MarkdownView(14); md.Set("Вот дом:\n\n```svg\n" + house + "\n```\n\nГотово."); IEnumerable<DependencyObject> Down(DependencyObject o) { yield return o; foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) foreach (var x in Down(c)) yield return x; }
                Is("в ответе — рисунком, а не кодом", Down(md).OfType<SketchView>().Count() == 1 && md.Children.Count == 3, md.Children.Count);
                md.Set("```html\n<div>привет</div>\n```"); Is("обычный html остаётся кодом", !Down(md).OfType<SketchView>().Any());
                md.Set("```svg\n<svg><rect"); Is("ещё нечего рисовать — код", !Down(md).OfType<SketchView>().Any());
                // картинка в переписке: видна сразу, переживает перезапуск, чужой путь из файла не открывается
                var keep = Gallery.Keep(a); var step = new AiStep { Tool = "picture_make", Title = "Картинка по описанию", State = "ok", Shown = keep };
                var again = System.Text.Json.JsonSerializer.Deserialize<AiStep>(System.Text.Json.JsonSerializer.Serialize(step)); Is("картинка осталась после перезапуска", Gallery.Load(again.Shown)?.Length == a.Length && Shots.Make(again, ChatLook.Chat, false) != null);
                Is("видна в строке действия", Down(new StepRow(again, ChatLook.Chat, true)).OfType<Border>().Any(b => b.Background is ImageBrush));
                Is("чужой путь не открывается", Gallery.Load("..\\settings.json") == null && Gallery.Load("C:\\Windows\\win.ini") == null && Gallery.Load(null) == null && Shots.Make(new AiStep { Shown = "0123456789abcdef0123456789abcdef.png" }, ChatLook.Chat, false) == null);
                Is("битый файл не роняет", Shots.Make(new AiStep { Shown = Gallery.Keep(new byte[] { 0x89, 1, 2, 3 }) }, ChatLook.Chat, false) == null);
                Is("адрес картинки", Gallery.Address("a cat & a dog/\n #1", "wide", 7).Contains("a%20cat%20%26%20a%20dog%2F%20%231?width=1280&height=720&seed=7"), Gallery.Address("a cat & a dog/\n #1", "wide", 7));
                if (Environment.GetEnvironmentVariable("NISLAND_TEST_NET") == "1") Pump(async () => { var w = Stopwatch.StartNew(); var b = await Gallery.Paint("a red apple on a wooden table, soft window light", "square", default); File.WriteAllBytes(Path.Combine(dir, "net.jpg"), b); Is("настоящая картинка из сети", b.Length > 9000, b.Length / 1024 + " КБ, " + w.ElapsedMilliseconds + " мс"); return 0; });
            }
            catch (Exception e) { res.Add("BAD  " + e); }
            File.WriteAllLines(path, res); return res.Any(r => r.StartsWith("BAD")) ? 1 : 0;
        }
    }
}
