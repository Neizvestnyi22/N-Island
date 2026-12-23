using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public partial class SettingsWindow
    {
        static string _voiceTab = "voice";
        static readonly Dictionary<string, (CancellationTokenSource Stop, double Part)> VoiceLoads = new();

        /// <summary>«Голос и агент»: как слышит, что умеет, что помнит, Slipstream.</summary>
        UIElement VoiceSec()
        {
            var body = new Border { Margin = new Thickness(0, 14, 0, 0) };
            void Show(string tab)
            {
                _voiceTab = tab;
                body.Child = tab switch { "agent" => AgentTab(), "memory" => MemoryTab(), "slip" => SlipTab(), _ => VoiceTab() };
            }
            var tabs = UI.Tabs(new[] { ("voice", "Голос"), ("agent", "Агент"), ("memory", "Память"), ("slip", Slipstream.Name) }, _voiceTab, Show, 32, 12.5);
            Show(_voiceTab);
            return UI.Col(((FrameworkElement)tabs).HA(HorizontalAlignment.Left), body);
        }

        static UIElement Choice(string prop, params (string Key, string Title)[] items)
        {
            var p = typeof(Settings).GetProperty(prop);
            return UI.Tabs(items, (string)p.GetValue(S), k => p.SetValue(S, k), 30, 12);
        }

        // ------------------------------------------------------------------

        UIElement VoiceTab()
        {
            var langs = new StackPanel();
            foreach (var l in Vosk.Langs) langs.Children.Add(LangRow(l.Id, l.Name));
            var status = UI.Text("", 12.5, false, UI.Dim).Wrap(); status.Own();
            var words = UI.Text("", 14).Wrap(); words.Own();
            var level = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Margin = new Thickness(0, 8, 0, 8) };
            Ears.Session s = null;
            var test = UI.Pill("Проверить микрофон", null);
            void End() { var x = s; s = null; test.Content = "Проверить микрофон"; level.Width = 0; if (x != null) Task.Run(x.Dispose); }
            test.Click += async (_, __) =>
            {
                if (s != null) { End(); return; }
                if (!Ears.Ready(out var why)) { status.Text = I18n.T(why); return; }
                try
                {
                    status.Text = I18n.T("Включаю…");
                    var x = await Task.Run(() => { var e = new Ears.Session(); if (e.Opened(out var bad)) return e; e.Dispose(); throw new InvalidOperationException(I18n.T(bad ?? "Микрофон не ответил")); });
                    if (_gone || s != null) { x.Dispose(); return; }
                    x.Words += (t, _) => Dispatcher.BeginInvoke(new Action(() => words.Text = t));
                    x.Level += (v, _) => Dispatcher.BeginInvoke(new Action(() => level.Width = Math.Min(1, v * 2.2) * 420));
                    x.Failed += t => Dispatcher.BeginInvoke(new Action(() => status.Text = t));
                    s = x; test.Content = "Остановить";
                    status.Text = I18n.T("Говори. Распознаёт: ") + Ears.Who;
                }
                catch (Exception e) { status.Text = e.Message; }
            };
            test.Unloaded += (_, __) => End();

            return Panel(
                Group("Распознавание речи без интернета",
                    Wide("Языки", "Речь разбирается на этом компьютере и никуда не отправляется. Работает сразу, пока говоришь. Можно поставить два языка — тогда выбирается подходящий", langs),
                    Row("На каком языке говоришь", null, Choice(nameof(Settings.SttLang), ("auto", "Сам поймёт"), ("ru", "RU"), ("uk", "UA"), ("en", "EN")))),
                Group("Точность",
                    Row("Чем распознавать", "«Точнее» дополнительно отправляет готовую фразу выбранному сервису: слова появляются сразу, а потом исправляются", Choice(nameof(Settings.SttEngine), ("auto", "На ПК"), ("best", "Точнее"), ("cloud", "Только сервис"))),
                    Row("Сервис", "Groq и Gemini распознают речь бесплатно, ключ — в разделе «ИИ»", Choice(nameof(Settings.SttProvider), ("", "Сам выберет"), ("groq", "Groq"), ("gemini", "Gemini"), ("openai", "OpenAI"), ("mistral", "Mistral")))),
                Group("Микрофон",
                    Wide("Проверка", null, UI.Col(test.HA(HorizontalAlignment.Left), level, words, status)),
                    Row("Приглушать музыку, пока говоришь", "Как во время звонка — помощник лучше слышит", Toggle(nameof(Settings.SttDuck))),
                    Row("Отправлять сразу после фразы", "Сказал — и вопрос ушёл, нажимать ничего не нужно", Toggle(nameof(Settings.SttSend)))),
                Group("Ответы вслух",
                    Wide("Живой голос", "Нейросеть читает ответы как человек: по-русски, по-украински и по-английски. Работает на этом компьютере, без интернета", VoiceRow()),
                    Row("Читать ответы чата вслух", null, Toggle(nameof(Settings.AiReadAloud))),
                    Row("Скорость речи", null, RateBox()),
                    Wide("Голос из интернета", "Ещё живее, но текст ответа уходит этому сервису и считается по его тарифу. Не ответил — скажет голос с ПК", CloudVoice())),
                Group("Что помощнику можно слышать",
                    Row("Звук компьютера", "Инструмент «послушать ПК»: что играет, о чём говорят в видео. Слушает только когда ты об этом просишь", Toggle(nameof(Settings.AiHearPc))),
                    Row("Микрофон", "Инструмент «послушать микрофон». Диктовка и Slipstream работают и без этого", Toggle(nameof(Settings.AiHearMic)))));
        }

        /// <summary>Чей голос из интернета, какой моделью и какой именно.</summary>
        static UIElement CloudVoice()
        {
            var box = new StackPanel();
            void Fill()
            {
                box.Children.Clear();
                var able = Ai.All.Where(p => p.Kind != "agent" && (p.Key is "gemini" or "openai" || p.Custom && p.Kind == "openai")).ToList();
                var tabs = able.Where(p => p.Custom || Ai.HasKey(p)).Take(4).Select(p => (p.Key, p.Name.Split(' ')[0])).Prepend(("", "Не нужен")).ToArray();
                if (tabs.Length > 1) box.Children.Add(((FrameworkElement)UI.Tabs(tabs, S.VoiceCloud, k => { S.VoiceCloud = k; S.VoiceModel = S.VoiceName = ""; Fill(); }, 30, 12)).HA(HorizontalAlignment.Left));
                else box.Children.Add(UI.Text("Добавь ключ Gemini или OpenAI в разделе «ИИ» — и голос появится здесь", 12, false, UI.Dim).Wrap());
                if (able.FirstOrDefault(p => p.Key == S.VoiceCloud) is not { } on) return;
                box.Children.Add(UI.Row(Field(S.VoiceModel, 210, x => S.VoiceModel = x.Trim(), Tongue.CloudModel(on)), Field(S.VoiceName, 130, x => S.VoiceName = x.Trim(), Tongue.CloudVoice(on)).M(8, 0, 0, 0)).M(0, 4, 0, 0));
                box.Children.Add(UI.Text("Модель и голос. Пусто — подходящие по умолчанию", 11.5, false, UI.Dim).M(0, 4, 0, 0));
            }
            Fill();
            return box;
        }

        /// <summary>Скачать живой голос, выбрать, послушать, убрать.</summary>
        static UIElement VoiceRow()
        {
            const string id = "tongue";
            var box = new StackPanel(); CancellationTokenSource hush = null;
            void Fill()
            {
                box.Children.Clear();
                if (VoiceLoads.TryGetValue(id, out var l))
                {
                    var stop = UI.Pill("Отменить", l.Stop.Cancel); var bar = new ProgressBar { Width = 220, Height = 4, Maximum = 1, Value = l.Part, VerticalAlignment = VerticalAlignment.Center };
                    box.Children.Add(UI.Row(bar, UI.Text($"{l.Part * 100:0}%", 12, false, UI.Dim).Own().M(12, 0, 12, 0).VA(VerticalAlignment.Center), stop)); return;
                }
                if (!Tongue.Installed)
                {
                    box.Children.Add(UI.Grid("a,*").Add(UI.Pill($"{I18n.T("Скачать")} · {Tongue.Mb} {I18n.T("МБ")}", Load), UI.Text("Пока говорит голос Windows: он не занимает места, но звучит проще", 12, false, UI.Dim).Wrap().M(12, 0, 0, 0).VA(VerticalAlignment.Center).At(0, 1))); return;
                }
                box.Children.Add(((FrameworkElement)Choice(nameof(Settings.VoiceKind), ("auto", "Живой"), ("windows", "Windows"))).HA(HorizontalAlignment.Left));
                var pick = new WrapPanel { Margin = new Thickness(0, 10, 0, 6), MaxWidth = 520 };
                foreach (var (key, name) in Tongue.Voices)
                {
                    int n = int.Parse(key); var b = UI.Pill(name, () => { S.VoiceId = n; Fill(); Hear(n); }, S.VoiceId == n); b.Margin = new Thickness(0, 0, 6, 6); pick.Children.Add(b);
                }
                box.Children.Add(pick);
                if (Tongue.Slow) box.Children.Add(UI.Text("Этот компьютер не успевает за живым голосом, поэтому сейчас говорит голос Windows", 12, false, UI.Dim).Wrap());
                box.Children.Add(UI.Row(UI.Pill("Послушать", () => Hear(S.VoiceId)), UI.Pill("Удалить", () => { try { Tongue.Remove(); } catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { App.Island?.Toast("\uE720", "Не удалилось", e.Message); } Fill(); }).M(8, 0, 0, 0), UI.Text($"{Tongue.Disk} {I18n.T("МБ на диске")}", 12, false, UI.Dim).Own().M(12, 0, 0, 0).VA(VerticalAlignment.Center)));
            }
            async void Hear(int n)
            {
                hush?.Cancel(); var ct = (hush = new()).Token;
                var (text, lang) = I18n.Current switch { "uk" => ("Привіт! Я відповідатиму цим голосом. Зараз 15:30, заряд 87%.", "uk"), "ru" => ("Привет! Я буду отвечать этим голосом. Сейчас 15:30, заряд 87%.", "ru"), _ => ("Hi! I will answer in this voice. It is 15:30, the battery is at 87%.", "en") };
                var v = await Task.Run(() => Tongue.Say(text, S.AiVoiceRate / 100.0, n, lang));
                if (ct.IsCancellationRequested) return;
                if (v == null) App.Island?.Toast("\uE720", "Голос не включился", "Попробуй скачать его заново"); else await Speaker.Play(v.Wav, ct);
            }
            async void Load()
            {
                var stop = new CancellationTokenSource(); VoiceLoads[id] = (stop, 0); Fill();
                var p = new Progress<double>(v => { if (VoiceLoads.TryGetValue(id, out var was) && v - was.Part > 0.01) { VoiceLoads[id] = (stop, v); Fill(); } });
                try { await Tongue.Install(p, stop.Token); App.Island?.Toast("\uE720", "Живой голос готов", null); }
                catch (OperationCanceledException) { }
                catch (Exception e) { App.Island?.Toast("\uE720", "Не скачалось", e.Message); }
                finally { VoiceLoads.Remove(id); stop.Dispose(); Fill(); }
            }
            Fill(); return box;
        }

        static UIElement RateBox()
        {
            var n = UI.Text(S.AiVoiceRate + "%", 12.5).Own();
            var s = UI.Slider(100); s.Width = 160; s.Value = S.AiVoiceRate - 70;
            s.ValueChanged += (_, __) => { S.AiVoiceRate = (int)Math.Round((s.Value + 70) / 5) * 5; n.Text = S.AiVoiceRate + "%"; };
            return UI.Row(s, n.VA(VerticalAlignment.Center).M(10, 0, 10, 0), UI.Pill("Послушать", () => Ears.Say(I18n.T("Так я буду отвечать."))));
        }

        UIElement LangRow(string id, string name)
        {
            var note = UI.Text("", 12, false, UI.Dim).VA(VerticalAlignment.Center); note.Own();
            var act = UI.Pill("", null).VA(VerticalAlignment.Center);
            void Fill()
            {
                bool have = Vosk.HasLang(id);
                if (VoiceLoads.TryGetValue(id, out var l)) { note.Text = $"{l.Part * 100:0}%"; act.Content = "Отменить"; }
                else { note.Text = have ? I18n.T("готов") : $"{Vosk.Size(id)} {I18n.T("МБ")}"; act.Content = have ? "Удалить" : "Скачать"; }
            }
            act.Click += async (_, __) =>
            {
                if (VoiceLoads.TryGetValue(id, out var l)) { l.Stop.Cancel(); return; }
                if (Vosk.HasLang(id)) { try { Vosk.Remove(id); } catch (Exception e) { App.Island?.Toast("\uE720", "Не удалилось", e.Message); } Fill(); return; }
                var stop = new CancellationTokenSource();
                VoiceLoads[id] = (stop, 0);
                Fill();
                var p = new Progress<double>(v => { if (VoiceLoads.ContainsKey(id)) { VoiceLoads[id] = (stop, v); Fill(); } });
                try { await Vosk.Install(id, p, stop.Token); App.Island?.Toast("\uE720", name, "Язык готов — можно говорить"); }
                catch (OperationCanceledException) { }
                catch (Exception e) { App.Island?.Toast("\uE720", "Не скачалось", e.Message); }
                finally { VoiceLoads.Remove(id); stop.Dispose(); Fill(); }
            };
            Fill();
            return UI.Grid("*,a,a").Add(UI.Text(name, 13.5).Own().VA(VerticalAlignment.Center), note.M(0, 0, 12, 0).At(0, 1), act.At(0, 2)).M(0, 4, 0, 4);
        }

        // ------------------------------------------------------------------

        UIElement AgentTab()
        {
            var groups = AiAgent.Groups.Select(g =>
            {
                var t = new CheckBox { Style = UI.St("Switch"), IsChecked = AiAgent.Enabled(g.Key) };
                t.Click += (_, __) => AiAgent.Switch(g.Key, t.IsChecked == true);
                return Row(g.Name, g.About, t);
            }).ToArray();
            return Panel(
                Group("Самостоятельность",
                    Row("В новых разговорах", "Чтение и поиск идут без вопросов. Команды Windows, отправка и удаление спрашивают всегда", Choice(nameof(Settings.AiMode), ("chat", "Только ответы"), ("ask", "Спрашивает"), ("auto", "Делает сам"))),
                    Row("Сколько действий за один ответ", "Дальше помощник останавливается и рассказывает, что успел", UI.Tabs(new[] { ("10", "10"), ("25", "25"), ("60", "60") }, S.AiSteps.ToString(), k => S.AiSteps = int.Parse(k), 30, 12)),
                    Row("Предлагать, что спросить дальше", "До трёх подсказок под ответом", Toggle(nameof(Settings.AiFollowUps)))),
                Group("Что умеет", groups),
                Group("Окно чата",
                    Row("Чат отдельным окном", "Разговоры, поиск, вложения, сравнение моделей", UI.Pill("Открыть", () => ChatWindow.Open()))));
        }

        UIElement MemoryTab()
        {
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                foreach (var f in Store.Data.AiMemory.ToList())
                    list.Children.Add(UI.Grid("*,a").Add(UI.Text(f, 13).Own().Wrap().VA(VerticalAlignment.Center), UI.IconBtn("\uE711", () => { Store.Data.AiMemory.Remove(f); Store.SaveData(); Fill(); }, 11, 28, "Забыть").At(0, 1)).M(0, 3, 0, 3));
                if (Store.Data.AiMemory.Count == 0) list.Children.Add(UI.Text("Пока пусто. Скажи в чате «запомни, что…» — и это появится здесь.", 12.5, false, UI.Dim).Wrap());
            }
            Fill();
            var add = UI.Box("Добавить: например, «я пишу на C#»");
            add.KeyDown += (_, e) => { if (e.Key != System.Windows.Input.Key.Enter || add.Text.Trim() == "") return; Store.Data.AiMemory.Add(add.Text.Trim()); Store.SaveData(); add.Text = ""; Fill(); };
            return Panel(
                Group(null, Row("Помнить между разговорами", "Коротко: как тебя зовут, что любишь, над чем работаешь. Хранится только на этом компьютере и уходит модели вместе с вопросом", Toggle(nameof(Settings.AiMemoryOn)))),
                Group("Что помощник помнит", Wide(null, null, UI.Col(list, add.M(0, 10, 0, 0)))),
                LoreRows());
        }

        UIElement SlipTab()
        {
            var routines = new StackPanel();
            void Fill()
            {
                routines.Children.Clear();
                foreach (var r in Store.Data.SlipRoutines.ToList())
                    routines.Children.Add(UI.Grid("*,a,a").Add(
                        UI.Col(UI.Text(r.Name, 13.5).Own(), UI.Text(string.Join(" → ", r.Moves.Select(m => m.Label)), 11.5, false, UI.Dim).Own().Wrap()).VA(VerticalAlignment.Center),
                        UI.Pill("Повторить", () => Slipstream.Play(r)).VA(VerticalAlignment.Center).M(8, 0, 6, 0).At(0, 1),
                        UI.IconBtn("\uE711", () => { Store.Data.SlipRoutines.Remove(r); Store.SaveData(); Fill(); }, 11, 28, "Удалить").At(0, 2)).M(0, 4, 0, 4));
                if (Store.Data.SlipRoutines.Count == 0) routines.Children.Add(UI.Text("Сделай что-нибудь голосом и скажи «запомни это как утро». Потом хватит «запусти утро».", 12.5, false, UI.Dim).Wrap());
            }
            Fill();
            var say = UI.Col(new[]
            {
                "Говори как обычно — заученных фраз нет: «что-то тихо, прибавь немного», «хочу на ютуб», «выруби эту музыку».", "Сложное тоже: «найди самое дешёвое и открой», «ответь ему, что буду в семь», «что здесь не так?», «обведи, где это включается».",
                "Можно передумать на полуслове: «нет, лучше вторую». Пока он занят, скажи следующее — учтёт.", "«Стоп» — остановить, «отмени» — вернуть как было, «не слушай» — выключить. Мышь главнее: двигаешь её — он ждёт.",
            }.Select(t => (UIElement)UI.Text(t, 13).Wrap().M(0, 3, 0, 5)).ToArray());
            var rules = UI.Box("Например: «почту открывай в Chrome», «отвечай одним предложением»");
            rules.Text = S.SlipRules; rules.AcceptsReturn = true; rules.TextWrapping = TextWrapping.Wrap; rules.MinHeight = 56; rules.MaxHeight = 140; rules.MaxLength = 1500;
            rules.LostFocus += (_, __) => S.SlipRules = rules.Text.Trim();
            return Panel(
                Group(null, Row("Управлять компьютером голосом", "Ctrl+Alt+S или кнопка в чате. Простые команды выполняются, пока ты ещё говоришь, и без интернета; остальное решает модель, глядя на открытое окно", UI.Pill("Включить / выключить", SlipstreamPill.Toggle))),
                Group("Как помогает",
                    Row("Что делать", "«Показывает» ничего не нажимает: обводит нужное место и объясняет", Choice(nameof(Settings.SlipMode), ("do", "Делает"), ("show", "Показывает"))),
                    Row("Когда откликаться", "«По имени» — начни со слова «остров», и он выполнит эту и следующую фразу. Удобно, когда в комнате говорят", Choice(nameof(Settings.SlipCall), ("all", "Всегда"), ("name", "По имени"))),
                Row("Отвечать голосом", null, Toggle(nameof(Settings.SlipVoice))),
                    Row("Как рисует", "Рамки, стрелки и подписи поверх окон", Choice(nameof(Settings.MarkStyle), ("clean", "Чисто"), ("marker", "Маркер"), ("pencil", "Карандаш"), ("chalk", "Мел"))),
                    Row("Видеть открытое окно", "Названия кнопок и текст окна уходят модели, когда просьба сложная. Банки и менеджеры паролей закрыты в любом случае", Toggle(nameof(Settings.SlipLook))),
                    Row("Добавлять снимок окна", "Нужен для картинок, игр и сайтов без подписей. Только моделям, которые видят изображения", Toggle(nameof(Settings.SlipSee))),
                    Row("Выключаться в тишине", null, UI.Tabs(new[] { ("1", "1 мин"), ("3", "3 мин"), ("10", "10 мин"), ("0", "Никогда") }, S.SlipIdle.ToString(), k => S.SlipIdle = int.Parse(k), 30, 12))),
                Group("Модель", Wide("Кто думает", "Для голоса важнее скорость: хорошо подходят Groq, Gemini Flash, Claude Haiku", ModelBox())),
                Group("Твои правила", Wide("Что учитывать всегда", null, rules)),
            Group("Что можно сказать", Wide(null, null, say)),
                Group("Сценарии", Wide(null, null, routines)));
        }

        static UIElement ModelBox()
        {
            var row = new WrapPanel();
            void Fill()
            {
                row.Children.Clear();
                foreach (var (key, name) in new[] { ("", "Как в чате") }.Concat(Ai.All.Where(p => Ai.Ready(p, out _)).Select(p => (p.Key, p.Name))))
                    row.Children.Add(UI.Pill(name, () => { if (S.SlipProvider != key) S.SlipModel = ""; S.SlipProvider = key; Fill(); }).Chosen(S.SlipProvider == key).M(0, 0, 6, 6));
                if (S.SlipProvider == "" || Ai.Find(S.SlipProvider) is not { } p) return;
                var model = UI.Pill(UI.Text(S.SlipModel == "" ? Ai.Model(p) : S.SlipModel, 12).Own(), null);
                model.Click += (_, __) => ServiceWindow.Menu(model, Ai.CachedModels(p).Take(60).Select(m => (m == S.SlipModel ? "\uE73E" : "", m, (string)null, (Action)(() => { S.SlipModel = m; Fill(); }))), false, 320);
                row.Children.Add(model.M(0, 0, 6, 6));
            }
            Fill();
            return row;
        }
    }
}
