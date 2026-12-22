using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    // 2.7: раздел «Персонаж»
    public partial class SettingsWindow
    {
        UIElement MascotSec()
        {
            var sp = new StackPanel();
            sp.Children.Add(Stage());
            sp.Children.Add(Panel(
                Group("Кто живёт в островке",
                    Wide(null, null, Looks3D(nameof(Settings.Mascot), new[] { ("none", "Нет") }.Concat(Mascot.Skins).ToArray())),
                    Row("Имя", "Как его зовут. Пусто — по облику", Input(nameof(Settings.PetName), 160)),
                    Wide("Цвет", "«Свой» — естественный цвет облика, «Обложка» — под играющий трек",
                        Seg(nameof(Settings.MascotColor), ("own", "Свой"), ("art", "Обложка"), ("accent", "Акцент"), ("#FFFFFF", "Белый"), ("#FFD60A", "Жёлтый"), ("#FF6B9B", "Розовый"), ("#B48CFF", "Сиреневый"), ("#5EE6C8", "Мятный"))),
                    Row("Размер", null, Stepper(nameof(Settings.MascotSize), 70, 140, 10, v => v + "%")),
                    Rust.On ? Row("Плоский рисунок", "Прежний вид без объёма — ещё легче для очень слабого компьютера", Toggle(nameof(Settings.MascotFlat))) : null),
                Group("Гардероб",
                    Rust.On ? Wide("Материал", "Плюш — с ворсинками, стекло — просвечивает; на маленьком персонаже разница мягче", Looks3D(nameof(Settings.MascotCoat), Mascot.Coats)) : null,
                    Row("Случайный наряд", "Шапка, очки, украшение и узор наугад — всё сочетается друг с другом", UI.Row(UI.Pill("Нарядить", () => Pet.DressUp(), true).M(0, 0, 8, 0), UI.Pill("Снять всё", Undress))),
                    Wide("На голове", "«Авто» — наушники, когда играет музыка, колпак на праздник, шапка Деда Мороза зимой", Looks3D(nameof(Settings.MascotHat), Mascot.Hats)),
                    Wide("Очки", null, Looks3D(nameof(Settings.MascotGlasses), Mascot.Glasses)),
                    Wide("На шее", null, Looks3D(nameof(Settings.MascotNeck), Mascot.Necks)),
                    Wide("Узор шёрстки", null, Looks3D(nameof(Settings.MascotPattern), Mascot.Patterns)),
                    Row("Цвет узора", "«Авто» — подходящий к узору и облику",
                        Seg(nameof(Settings.MascotPatternColor), ("auto", "Авто"), ("accent", "Акцент"), ("#FFFFFF", "Белый"), ("#FFD60A", "Жёлтый"), ("#FF6B9B", "Розовый"), ("#7A4DFF", "Фиолетовый"), ("#30D158", "Зелёный"), ("#2A2230", "Тёмный")))),
                Group("Характер",
                    Row("Нрав", "Чем занимается, когда скучно: игривый — трюками и пузырями, спокойный — чтением и кофе", Seg(nameof(Settings.MascotNature), Mascot.Natures.Select(x => ((object)x.Key, x.Name)).ToArray())),
                    Row("Настроение", "Реагирует на музыку, звонки, тревоги, батарею, ИИ и время суток. Выключи — будет просто улыбаться", Toggle(nameof(Settings.MascotMoods))),
                    Rust.On ? Row("Живые привычки", "Кот умывается, дракон пыхает огнём, сова крутит головой. Двойной щелчок по персонажу — трюк", Toggle(nameof(Settings.MascotActs))) : null,
                    Row("Живёт сам", "В покое подмигивает, машет, читает, пьёт кофе, зевает вечером", Toggle(nameof(Settings.MascotIdle))),
                    Row("Следит за курсором", "Поворачивает голову и глаза, когда мышь рядом", Toggle(nameof(Settings.MascotFollow))),
                    Row("Предметы в лапах", "Ноутбук, когда работаешь, зонт в дождь, геймпад в режиме игры, микрофон под песню", Toggle(nameof(Settings.MascotItems))),
                    Row("Танцует под музыку", "Покачивается в такт, на голове наушники, вокруг ноты", Toggle(nameof(Settings.MascotDance))),
                    Row("Реагирует на события", "Уведомления, звонки, таймеры, задачи агентов, копирование, флешки, трек в избранное", Toggle(nameof(Settings.MascotReactEvents))),
                    Row("Реагирует на компьютер", "Жарко при высокой нагрузке, грустит и плачет при низком заряде, радуется зарядке, мёрзнет в мороз, играет вместе с тобой", Toggle(nameof(Settings.MascotReactPc))),
                    Row("Спит ночью", "С полуночи до 6 утра, если ничего не играет", Toggle(nameof(Settings.MascotNight))),
                    Row("Скорость анимаций", null, Stepper(nameof(Settings.MascotSpeed), 50, 200, 25, v => v + "%"))),
                Group("Общение",
                    Row("Страница «Персонаж»", "Крупно в раскрытой чёлке: покрутить, покормить, поиграть, поговорить, переодеть", Toggle(nameof(Settings.PgPet))),
                    Row("Забота", "Сытость, бодрость и радость понемногу убывают. Ничего страшного не случится — он только попросит есть", Toggle(nameof(Settings.PetCare))),
                    Row("Тыкать в персонажа", "Клик по нему — реакция (подмигнёт, закружится, обрадуется); если тыкать часто — закружится голова", Toggle(nameof(Settings.MascotPoke))),
                    Row("Играть с персонажем", "Двойной клик — трюк, колесо мыши над ним — щекотка, поводи курсором туда-сюда — погладишь", Toggle(nameof(Settings.MascotPlay)))),
                Group("Награды", Wide(null, "Выдаются за заботу, игры и наряды. Серая — ещё впереди", BadgeWall())),
                Group("Дневник", Wide(null, "Что запомнил персонаж: задания, рекорды, праздники", Diary()))));
            return sp;
        }

        static void Undress() { S.MascotHat = "none"; S.MascotGlasses = "none"; S.MascotNeck = "none"; S.MascotPattern = "none"; S.MascotCoat = "soft"; S.MascotPatternColor = "auto"; }

        static UIElement BadgeWall()
        {
            var wrap = new WrapPanel { Tag = "wide" };
            foreach (var b in Pet.Badges)
            {
                bool has = Pet.Has(b);
                int have = Math.Clamp(b.Have(), 0, b.Goal);
                var name = UI.Text(b.Name, 12, has);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var about = UI.Text(has ? b.About : $"{I18n.T(b.About)} · {have}/{b.Goal}", 10.5, false, UI.Dim);
                about.TextWrapping = TextWrapping.Wrap; about.MaxHeight = 30;
                var text = UI.Col(name, about);
                text.Width = 192;
                wrap.Children.Add(new Border
                {
                    Width = 244, MinHeight = 52, Padding = new Thickness(8, 6, 6, 6), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(10), Background = UI.Hex(has ? "#1CFFD60A" : "#0CFFFFFF"),
                    Child = UI.Row(NIsland.Pages.PetIcons.Get(has ? "medal" : "nomedal", 26), text.M(8, 0, 0, 0)), Opacity = has ? 1 : 0.7, ToolTip = b.About,
                });
            }
            return wrap;
        }

        static UIElement Diary()
        {
            var col = new StackPanel { Tag = "wide" };
            var list = Pet.State.Diary;
            if (list.Count == 0) { col.Children.Add(UI.Text("Пока пусто. Поиграй с персонажем — и появятся первые записи.", 12, false, UI.Dim)); return col; }
            foreach (var n in list.Take(20))
            {
                var when = UI.Text(n.At.Date == DateTime.Today ? n.At.ToString("HH:mm") : n.At.ToString("d MMM", Fmt.Ru), 11.5, false, UI.Dim);
                when.Width = 64;
                var text = UI.Text(n.Text, 12.5);
                text.TextWrapping = TextWrapping.Wrap; text.MaxWidth = 480;
                col.Children.Add(UI.Row(when, text).M(0, 0, 0, 6));
            }
            return col;
        }

        /// <summary>Персонаж крупно: виден сразу результат любой настройки; потяни мышкой — повернётся, нажми — следующая эмоция.</summary>
        static UIElement Stage()
        {
            var pet = new Mascot { Width = 118, Height = 118, Shadow = true, MinFps = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16) };
            var mood = UI.Text("", 12, false, UI.Dim).HA(HorizontalAlignment.Center).VA(VerticalAlignment.Top).M(0, 10, 0, 0);
            var box = new Grid { Height = 196, Background = Brushes.Transparent, Cursor = Cursors.Hand }.Add(pet, mood);
            void Upd()
            {
                pet.Skin = S.Mascot == "none" ? "blob" : S.Mascot;
                pet.Hat = S.MascotHat; pet.Wear = Outfit.Of(S); pet.Nature = S.MascotNature; pet.Flat = S.MascotFlat; pet.Items = S.MascotItems; pet.Follow = S.MascotFollow; pet.IdleAnims = S.MascotIdle;
                pet.Speed = Math.Clamp(S.MascotSpeed, 50, 200) / 100.0;
                App.Island?.PaintMascot(pet);
                pet.Opacity = S.Mascot == "none" ? 0.25 : 1;
                mood.Text = Mascot.MoodNames.FirstOrDefault(x => x.Key == pet.Current).Name ?? "";
            }
            Upd();
            int next = 0;
            Point from = default;
            bool down = false, moved = false;
            box.MouseLeftButtonDown += (_, e) => { from = e.GetPosition(box); down = true; moved = false; box.CaptureMouse(); };
            box.MouseMove += (_, e) =>
            {
                if (!down) return;
                var p = e.GetPosition(box);
                if (!moved && Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y) < 4) return;
                moved = true;
                pet.Turn += (p.X - from.X) * 0.02; pet.Tilt = Math.Clamp(pet.Tilt + (p.Y - from.Y) * 0.012, -0.5, 0.6);
                from = p;
            };
            box.MouseLeftButtonUp += (_, __) =>
            {
                if (!down) return;
                down = false; box.ReleaseMouseCapture();
                if (moved) return;
                pet.Turn = pet.Tilt = 0;
                next = (next + 1) % Mascot.MoodNames.Length;
                pet.Flash(Mascot.MoodNames[next].Key, 5, jump: false);
                Upd();
            };
            box.ToolTip = I18n.T("Потяни — повернётся, нажми — следующая эмоция");
            box.Live(TimeSpan.FromMilliseconds(400), () => { Upd(); return System.Threading.Tasks.Task.CompletedTask; });
            return new Border
            {
                CornerRadius = new CornerRadius(12), BorderBrush = UI.Hex("#10FFFFFF"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 18), Child = box,
                Background = new RadialGradientBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF)) { Center = new Point(0.5, 0.75), GradientOrigin = new Point(0.5, 0.75), RadiusX = 0.6, RadiusY = 0.9 },
            };
        }

        /// <summary>Выбор облика или аксессуара картинками. Снимки рисуются по одному в паузах, чтобы раздел открывался сразу.</summary>
        static UIElement Looks3D(string prop, (string Key, string Name)[] items)
        {
            if (!Rust.On) return Seg(prop, items.Select(x => ((object)x.Key, x.Name)).ToArray());
            bool hats = prop != nameof(Settings.Mascot);   // примеряем на нынешний облик
            var p = P(prop);
            var wrap = new WrapPanel { Tag = "wide" };
            var cells = new List<(string Key, Border Box, Image Img)>();
            foreach (var (key, name) in items)
            {
                var img = new Image { Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center };
                var label = UI.Text(name, 11).HA(HorizontalAlignment.Center);
                label.TextAlignment = TextAlignment.Center; label.MaxWidth = 84; label.TextWrapping = TextWrapping.Wrap; label.TextTrimming = TextTrimming.None;
                var box = new Border
                {
                    Width = 92, Padding = new Thickness(4, 4, 4, 6), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, ToolTip = name,
                    Background = UI.Hex("#12FFFFFF"), Child = UI.Col(img, label), Focusable = true,
                };
                System.Windows.Automation.AutomationProperties.SetName(box, name);
                var k = key;
                void Pick() => p.SetValue(S, k);
                box.MouseLeftButtonUp += (_, __) => Pick();
                box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Pick(); e.Handled = true; } };
                cells.Add((key, box, img));
                wrap.Children.Add(box);
            }
            void Mark()
            {
                foreach (var c in cells)
                {
                    bool on = (string)p.GetValue(S) == c.Key;
                    if (on) c.Box.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); else c.Box.BorderBrush = Brushes.Transparent;
                }
            }
            string drawn = null;
            void Draw()
            {
                // снимки вещей зависят от облика: перерисовываем, когда он сменился
                var who = S.Mascot == "none" ? "blob" : S.Mascot;
                var sig = hats ? who : "skins";
                if (drawn == sig) return;
                drawn = sig;
                int i = 0;
                void Next()
                {
                    if (drawn != sig || i >= cells.Count) return;
                    var c = cells[i++];
                    if (c.Key == "none" && !hats) c.Img.Source = null;
                    else
                    {
                        var skin = hats ? who : c.Key;
                        var wear = new Outfit();
                        string hat = "none";
                        switch (prop)
                        {
                            case nameof(Settings.MascotHat): hat = c.Key == "auto" ? "headphones" : c.Key; break;
                            case nameof(Settings.MascotGlasses): wear.Glasses = c.Key; break;
                            case nameof(Settings.MascotNeck): wear.Neck = c.Key; break;
                            case nameof(Settings.MascotPattern): wear.Pattern = c.Key; break;
                            case nameof(Settings.MascotCoat): wear.Coat = c.Key; break;
                        }
                        // у снимка поля под шапки и значки — вырезаем середину, чтобы облик был крупнее
                        if (MascotRig.Shot(skin, hat, "happy", MascotRig.OwnColor(skin), Color.FromRgb(0x30, 0xD5, 0xFF), 152, wear: wear) is { } shot)
                            c.Img.Source = new System.Windows.Media.Imaging.CroppedBitmap(shot, new Int32Rect(22, 14, 108, 108));
                    }
                    wrap.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Next));
                }
                wrap.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Next));
            }
            Mark();
            wrap.Loaded += (_, __) => Draw();
            Follow(wrap, prop, Mark);
            if (hats) Follow(wrap, nameof(Settings.Mascot), Draw);
            return wrap;
        }
    }
}
