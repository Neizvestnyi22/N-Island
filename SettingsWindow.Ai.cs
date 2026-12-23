using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    // Настройки → ИИ: провайдеры по группам, ключи, модели из обновляемого списка, запасной провайдер, свои провайдеры
    public partial class SettingsWindow
    {
        static string _aiFilter = "";

        static (string Key, string Text, bool Ok)? _aiNote;   // итог «Добавить и проверить» — для страницы, которая откроется следом

        static readonly (string Key, string Name)[] Protocols = { ("openai", "Chat Completions"), ("responses", "Responses API"), ("anthropic", "Anthropic (Claude)") };

        /// <summary>Точка у имени: бесплатно, платно, лимит, подписка.</summary>
        static string PriceWord(AiPrice x) => I18n.T(x.Kind switch { "free" => "бесплатно", "paid" => "платно", "tier" => "бесплатный лимит", "plan" => "подписка", _ => "цена неизвестна" });

        /// <summary>Сколько стоит выбранная модель, откуда это известно и сколько уже потрачено.</summary>
        UIElement[] MoneyRows(AiProvider cur)
        {
            var price = Ai.Price(cur);
            var rows = new List<UIElement>();
            var head = PriceWord(price) + (price.Known ? $" · {Ai.Money(price.Rates[0])} {I18n.T("вход")}, {Ai.Money(price.Rates[1])} {I18n.T("ответ за млн токенов")}" : "");
            var seg = new[] { ("auto", "Определять"), ("free", "Бесплатный"), ("paid", "Платный") };
            if (cur.Kind != "agent")
                rows.Add(Row(head, I18n.T(price.Why), UI.Tabs(seg, S.AiPaid.GetValueOrDefault(cur.Key, "auto"), k => { if (k == "auto") S.AiPaid.Remove(cur.Key); else S.AiPaid[cur.Key] = k; Store.SaveSettings(); Open("ai"); }, 30, 12)));
            else rows.Add(Row(head, I18n.T(price.Why), null));
            if (cur.Custom && !price.Known && price.Kind != "free" && !Ai.Local(cur) || S.AiRates.ContainsKey(cur.Key))
                rows.Add(Row("Своя цена", "Доллары за миллион токенов: вход и ответ. Например: 0.4 1.6", Field(S.AiRates.GetValueOrDefault(cur.Key, ""), 120, v => { if (v.Trim() == "") S.AiRates.Remove(cur.Key); else S.AiRates[cur.Key] = v.Trim(); Store.SaveSettings(); }, "0.4 1.6")));
            if (Ai.Left(cur) is { Length: > 0 } left) rows.Add(Row("Лимит", null, UI.Text(left, 12, false, UI.Dim).Own()));
            var day = Ai.SpentBy(cur.Key, 1); var month = Ai.SpentBy(cur.Key, 30);
            string Sum(AiSpent x) => (x.Cost > 0 ? Ai.Money(x.Cost) + " · " : "") + $"{x.In + x.Out:N0} {I18n.T("ток.")}";
            var note = month.Read > 0 && month.In > 0 ? $"{I18n.T("Из кэша взято")} {100.0 * month.Read / month.In:0}% {I18n.T("входа")}. " : "";
            if (month.Blind > 0) note += $"{I18n.T("Ответов без известной цены:")} {month.Blind}.";
            rows.Add(Row("Расход", note.Trim(), UI.Text($"{I18n.T("сегодня")} {Sum(day)}\n{I18n.T("за 30 дней")} {Sum(month)}", 12, false, UI.Dim).Own()));
            rows.Add(Row("Беречь токены", "Только там, где за них платят: короче список инструментов, меньше лишнего из страниц и файлов, начало разговора читается из кэша", Toggle(nameof(Settings.AiSave))));
            rows.Add(Row("Лимит в день", "Когда расход дойдёт до него, платные запросы остановятся, а отвечать будет запасной бесплатный", UI.Tabs(new[] { ("0", "Нет"), ("0.5", "$0.5"), ("1", "$1"), ("3", "$3"), ("10", "$10") }, S.AiDayLimit.ToString(System.Globalization.CultureInfo.InvariantCulture), k => S.AiDayLimit = double.Parse(k, System.Globalization.CultureInfo.InvariantCulture), 30, 12)));
            return rows.ToArray();
        }

        UIElement AiSec()
        {
            var cur = Ai.Current;

            // ---------------- список провайдеров с поиском ----------------
            var list = new StackPanel();
            var search = UI.Box("Найти провайдера…", 260);
            search.Text = _aiFilter;
            void FillList()
            {
                list.Children.Clear();
                var q = search.Text.Trim();
                foreach (var g in Ai.All.Where(p => q == "" || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Key.Contains(q, StringComparison.OrdinalIgnoreCase))
                                        .GroupBy(p => p.Group))
                {
                    list.Children.Add(UI.Text(g.Key, 11, true, UI.Dim).M(4, 8, 0, 4));
                    var wrap = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -5, 0) };
                    foreach (var p in g)
                    {
                        var prov = p;
                        bool on = p.Key == cur.Key;
                        bool ready = Ai.Ready(p, out _);
                        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                            Fill = ready ? UI.Hex("#30D158") : p.NeedsKey ? UI.Hex("#FF9F0A") : UI.Hex("#8E8E93") };
                        var card = new Border
                        {
                            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 5, 5), Cursor = Cursors.Hand,
                            Background = UI.Hex(on ? "#22FFFFFF" : "#0EFFFFFF"),
                            BorderBrush = on ? UI.Res("AccentBrush") : UI.Hex("#10FFFFFF"), BorderThickness = new Thickness(1.5),
                            ToolTip = ready ? I18n.T("Готов к работе") : I18n.T(p.NeedsKey ? "Нужен ключ" : "Не настроен"),
                            Child = UI.Grid("a,*").Add(dot, UI.Col(
                                new TextBlock { Text = p.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                                new TextBlock { Text = PriceWord(Ai.Price(p)) + (Ai.Model(p) == "" ? "" : " · " + Ai.Model(p)), FontSize = 10.5, Foreground = UI.Dim, TextTrimming = TextTrimming.CharacterEllipsis }).At(0, 1)),
                        };
                        card.MouseLeftButtonUp += (_, __) => { _aiFilter = search.Text; S.AiProvider = prov.Key; Open("ai"); };
                        wrap.Children.Add(card);
                    }
                    list.Children.Add(wrap);
                }
            }
            search.TextChanged += (_, __) => FillList();
            FillList();

            // ---------------- ключ ----------------
            var keyBox = new PasswordBox { Width = 300 };
            var keyState = UI.Text(Ai.HasKey(cur) ? "Ключ сохранён (зашифрован Windows). Введи новый, чтобы заменить." : "Ключ хранится только на этом ПК, в зашифрованном виде.", 11, false, UI.Dim);
            // адрес, протокол и «нужен ключ» своего провайдера правят на этой же странице — запрос идёт с тем, что в полях сейчас
            AiProvider Now() => Ai.Find(cur.Key) ?? cur;
            Action reload = null;   // список моделей ниже: он появится позже поля ключа
            void SaveKey()
            {
                if (keyBox.Password.Trim() == "") { keyBox.Clear(); return; }
                Ai.SetKey(cur, keyBox.Password);
                keyBox.Clear();
                keyState.Text = I18n.T("Ключ сохранён ✓");
                FillList();
                // страницу не пересобираем: ключ сохраняется и от клика по «Проверить» — этот клик должен сработать
                reload?.Invoke();
            }
            keyBox.LostFocus += (_, __) => SaveKey();
            keyBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveKey(); };
            var keyRow = UI.Col(UI.Row(keyBox,
                    UI.Pill("Удалить", () => { Ai.SetKey(cur, null); keyBox.Clear(); keyState.Text = I18n.T("Ключ удалён"); FillList(); }).M(6, 0, 0, 0),
                    cur.KeyUrl != null ? UI.Pill("Получить ключ", () => SystemService.Run(cur.KeyUrl)).M(6, 0, 0, 0) : null),
                keyState.M(0, 4, 0, 0));

            // ---------------- модель: обновляемый список с поиском ----------------
            // поле + отфильтрованные «чипсы» моделей: печатаешь часть имени — список сужается, клик — выбрать
            var modelBox = Field(Ai.Model(cur), 320, null, cur.DefaultModel);
            var modelInfo = UI.Text("", 11, false, UI.Dim);
            var chips = new WrapPanel();
            var chipsScroll = new ScrollViewer { Content = chips, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            List<string> all = Ai.CachedModels(cur);
            void FillModels(string filter)
            {
                chips.Children.Clear();
                var sel = Ai.Model(cur);
                var items = all.Where(m => string.IsNullOrEmpty(filter) || filter == sel || m.Contains(filter, StringComparison.OrdinalIgnoreCase)).Take(120).ToList();
                foreach (var id in items)
                {
                    var mid = id;
                    var chip = UI.Pill(id, () => { Ai.SetModel(cur, mid); modelBox.Text = mid; FillModels(null); Info(); });
                    chip.Padding = new Thickness(8, 2, 8, 2); chip.FontSize = 10.5; chip.Margin = new Thickness(0, 3, 4, 0);
                    if (id == sel) { chip.Background = UI.Res("AccentBrush"); chip.SetResourceReference(Control.ForegroundProperty, "AccentTextBrush"); }
                    chips.Children.Add(chip);
                }
            }
            void Info()
            {
                var at = Store.Data.AiModelCacheAt.TryGetValue(cur.Key, out var t) ? t : (DateTime?)null;
                modelInfo.Text = all.Count == 0
                    ? I18n.T("Список моделей ещё не загружен — нажми «Обновить список» или впиши имя модели вручную.")
                    : I18n.T("Моделей: ") + all.Count + (at != null ? I18n.T(" · обновлено ") + at.Value.ToString("d MMM, HH:mm", Fmt.Ru) : "") +
                      (all.Contains(Ai.Model(cur)) ? "" : I18n.T(" · ⚠ выбранной модели нет в списке"));
            }
            async System.Threading.Tasks.Task RefreshModels(bool force)
            {
                modelInfo.Text = I18n.T("Загружаю список моделей…");
                try
                {
                    all = await Ai.Models(Now(), force);
                    FillModels(null);
                    Info();
                }
                catch (Exception e) { modelInfo.Text = I18n.T("Не удалось загрузить: ") + I18n.T(e.Message); }
            }
            reload = () => _ = RefreshModels(true);
            FillModels(null);
            Info();
            modelBox.TextChanged += (_, __) => { if (modelBox.IsKeyboardFocused) FillModels(modelBox.Text.Trim()); };
            void CommitModel(bool enter)
            {
                var typed = modelBox.Text.Trim();
                // клик по найденной модели: поле теряет фокус раньше, чем сработает сам клик, — не перестраиваем список под курсором
                if (!enter && chipsScroll.IsMouseOver) return;
                // «gpt» в поле — это поиск по списку, а не имя модели; своё имя, которого нет в списке, сохраняем
                bool search = !enter && !all.Contains(typed) && all.Any(m => m.Contains(typed, StringComparison.OrdinalIgnoreCase));
                if (typed != "" && !search && typed != Ai.Model(cur)) Ai.SetModel(cur, typed);
                if (modelBox.Text != Ai.Model(cur)) modelBox.Text = Ai.Model(cur);
                FillModels(null);
                Info();
            }
            modelBox.LostFocus += (_, __) => CommitModel(false);
            modelBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitModel(true); };
            // список устарел — тихо обновим при открытии
            if (Ai.Ready(cur, out _) && Ai.ModelsStale(cur) && cur.Group != "На этом ПК") _ = RefreshModels(true);
            modelBox.Width = double.NaN;
            var modelRow = UI.Col(UI.Grid("*,a,a").Add(modelBox,
                    UI.Pill("Обновить список", () => _ = RefreshModels(true)).M(6, 0, 0, 0).At(0, 1),
                    UI.Pill("По умолчанию", () => { Ai.SetModel(cur, ""); modelBox.Text = cur.DefaultModel; FillModels(null); Info(); }).M(6, 0, 0, 0).At(0, 2)),
                modelInfo.M(0, 4, 0, 0), chipsScroll.M(0, 2, 0, 0));

            // ---------------- проверка ----------------
            var test = UI.Text("", 11.5, false, UI.Dim);
            test.TextWrapping = TextWrapping.Wrap;
            if (_aiNote is { } note && note.Key == cur.Key) { test.Text = note.Text; test.Foreground = UI.Hex(note.Ok ? "#30D158" : "#FF9F0A"); }
            _aiNote = null;
            var testBtn = UI.Pill("Проверить", async () =>
            {
                test.Foreground = UI.Dim;
                test.Text = I18n.T("Отправляю тестовый запрос…");
                var sw = Stopwatch.StartNew();
                try
                {
                    var ans = await Ai.Ask(new[] { new AiMessage("user", "Ответь одним коротким предложением: ты на связи?") }, null, default, Now());
                    test.Foreground = UI.Hex("#30D158");
                    test.Text = $"{I18n.T("Работает ✓")} {sw.Elapsed.TotalSeconds:0.0} {I18n.T("с")} · {Ai.Model(cur)}\n{ans.Trim()}";
                }
                catch (Exception e) { test.Foreground = UI.Hex("#FF9F0A"); test.Text = I18n.T("Ошибка: ") + e.Message; }
            }, true);
            bool probing = false;
            var full = UI.Pill("Полная проверка", async () =>
            {
                if (probing) return;
                probing = true;
                test.Foreground = UI.Dim;
                var lines = new List<string>();
                test.Text = I18n.T("Проверяю ответ, действия, картинки…");
                try
                {
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(4));
                    var all = await Ai.Probe(Now(), c => Dispatcher.BeginInvoke(new Action(() => { lines.Add($"{(c.Mark == "ok" ? "✓" : c.Mark == "no" ? "–" : "✕")} {I18n.T(c.Name)}: {c.Say}"); test.Text = string.Join("\n", lines); })), cts.Token);
                    test.Foreground = UI.Hex(all.All(c => c.Mark != "bad") ? "#30D158" : "#FF9F0A");
                }
                catch (OperationCanceledException) { test.Text += "\n" + I18n.T("Проверка заняла слишком много времени"); }
                probing = false;
            });
            full.ToolTip = I18n.T("Шесть коротких запросов: ответ, скорость, действия, результат, картинки, цена");
            var testAll = UI.Pill("Проверить все настроенные", async () =>
            {
                test.Foreground = UI.Dim;
                var lines = new List<string>();
                foreach (var p in Ai.All.Where(x => Ai.Ready(x, out _) && (x.Key is "free" or "llm7" or "ovh" || Ai.HasKey(x) || x.Custom)).ToList())
                {
                    test.Text = string.Join("\n", lines.Append(p.Name + " …"));
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(40));
                        await Ai.Ask(new[] { new AiMessage("user", "Ответь одним словом: да") }, null, cts.Token, p);
                        lines.Add($"✓ {p.Name} — {sw.Elapsed.TotalSeconds:0.0} {I18n.T("с")}");
                    }
                    catch (Exception e) { lines.Add($"✕ {p.Name} — {(e.Message.Length > 90 ? e.Message[..90] + "…" : e.Message)}"); }
                    test.Text = string.Join("\n", lines);
                }
            });

            // ---------------- подключение выбранного ----------------
            var conn = new List<UIElement> { Row(cur.Name, cur.Note, null) };
            if (cur.NeedsKey || cur.Custom || cur.Key == "llm7") conn.Add(Wide("API-ключ", cur.Key == "llm7" ? "Необязательно: без ключа работает модель default." : null, keyRow));
            if (cur.Key == "own") conn = BrainRows();
            else conn.Add(Wide("Модель", cur.Kind == "anthropic"
                ? "По умолчанию claude-opus-5-6. Можно выбрать claude-sonnet-5-6 или claude-haiku-5-5 — быстрее и дешевле."
                : "Начни печатать — список отфильтруется. Список обновляется сам раз в 3 дня.", modelRow));
            if (!cur.Custom && cur.Key != "own")
                conn.Add(Wide("Адрес сервера", cur.Kind == "anthropic" ? "Пусто — официальный api.anthropic.com. Можно указать свой прокси." : "Базовый адрес API (…/v1). Можно вставить и полный адрес с /chat/completions — он поправится сам.",
                    Field(Ai.Url(cur), 420, v => { Ai.SetUrl(cur, v); }, cur.BaseUrl)));
            if (cur.Key != "own" || HomeBrain.Installed) conn.Add(Wide("Проверка", null, UI.Col(UI.Row(testBtn, full.M(6, 0, 0, 0), testAll.M(6, 0, 0, 0)), test.M(0, 6, 0, 0))));

            // ---------------- редактирование своего провайдера ----------------
            UIElement edit = null;
            if (cur.Custom)
            {
                var c = S.AiCustom.First(x => "c:" + x.Id == cur.Key);
                var eName = Field(c.Name, 260, v => Ai.UpdateCustom(cur.Key, x => x.Name = v.Trim() == "" ? x.Name : v.Trim()));
                var eUrl = Field(c.BaseUrl, 420, v => Ai.UpdateCustom(cur.Key, x => x.BaseUrl = v), "https://api.example.com/v1");
                var eHeaders = new TextBox { AcceptsReturn = true, Height = 54, Template = NIsland.Pages.Ago.PlainBox(), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12, Text = Ai.Headers(c) };
                eHeaders.LostFocus += (_, __) => Ai.UpdateCustom(cur.Key, x => Ai.SetHeaders(x, eHeaders.Text));
                var eKind = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var (k, label) in Protocols)
                {
                    var kk = k;
                    var rb = new RadioButton { Style = UI.St("Segment"), Content = label, GroupName = "editkind", IsChecked = c.Kind == k };
                    rb.Checked += (_, __) => Ai.UpdateCustom(cur.Key, x => x.Kind = kk);
                    eKind.Children.Add(rb);
                }
                var eNeed = new CheckBox { Style = UI.St("Switch"), IsChecked = c.NeedsKey };
                eNeed.Click += (_, __) => Ai.UpdateCustom(cur.Key, x => x.NeedsKey = eNeed.IsChecked == true);
                edit = Group("Этот провайдер",
                    Wide("Название", null, eName),
                    Wide("Протокол", null, UI.Rail(eKind)),
                    Wide("Адрес API", "Вставь как в документации — «/chat/completions» и лишний «/» уберутся сами", eUrl),
                    Wide("Доп. заголовки", "По строке «Имя: значение». {key} — подставить ключ, например «api-key: {key}» для Azure (тогда «Bearer» не добавляется)", eHeaders),
                    Wide("Не отвечает?", "Найдёт верный адрес, протокол и модель сам — несколькими короткими запросами", Fix(cur.Key)),
                    Row("Нужен API-ключ", null, eNeed),
                    Row("Удалить этого провайдера", null, UI.PillSure("Удалить", () => { Ai.RemoveCustom(cur.Key); Open("ai"); })));
            }

            // ---------------- новый свой провайдер ----------------
            var nName = Field("", 260, null, "Название, например «Мой сервер»");
            var nUrl = Field("", 420, null, "https://api.example.com/v1");
            var nModel = Field("", 260, null, "имя модели (можно выбрать позже из списка)");
            var nHeaders = new TextBox { AcceptsReturn = true, Height = 54, Template = NIsland.Pages.Ago.PlainBox(), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12 };
            var nKey = new PasswordBox { Width = 300 };
            bool chosen = false;   // протокол выбрал человек — не перебираем остальные
            string kind = "openai";
            var kindBy = new Dictionary<string, RadioButton>();
            var kindSeg = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (k, label) in Protocols)
            {
                var kk = k;
                var rb = new RadioButton { Style = UI.St("Segment"), Content = label, GroupName = "newkind", IsChecked = k == "openai" };
                rb.Checked += (_, __) => { kind = kk; if (rb.IsMouseOver || rb.IsKeyboardFocused) chosen = true; };
                kindBy[k] = rb;
                kindSeg.Children.Add(rb);
            }
            // пример из документации (curl, Python, .env) разбираем сами: адрес, ключ, модель, протокол
            DataObject.AddPastingHandler(nUrl, (_, e) =>
            {
                if (e.DataObject.GetData(DataFormats.UnicodeText) is not string s || !s.Trim().Any(char.IsWhiteSpace) || Ai.Recipe(s) is not { } got) return;
                e.CancelCommand();
                nUrl.Text = Ai.Normalize(got.Url, "openai");
                if (got.Key != null) nKey.Password = got.Key;
                if (got.Model != null) nModel.Text = got.Model;
                if (got.Headers != "") nHeaders.Text = got.Headers;
                if (got.Kind != null) kindBy[got.Kind].IsChecked = true;
            });
            var addState = UI.Text("", 11.5, false, UI.Dim);
            addState.TextWrapping = TextWrapping.Wrap;
            bool adding = false;
            var add = UI.Pill("Добавить и проверить", async () =>
            {
                if (adding) return;   // второй клик, пока сервер отвечает, завёл бы второго провайдера
                if (string.IsNullOrWhiteSpace(nUrl.Text)) { nUrl.Focus(); addState.Text = I18n.T("Укажи адрес API"); return; }
                if (!Uri.TryCreate(Ai.Normalize(nUrl.Text, kind), UriKind.Absolute, out var at) || at.Scheme is not ("http" or "https") || at.Host == "")
                { nUrl.Focus(); addState.Text = I18n.T("Это не похоже на адрес. Пример: https://api.example.com/v1"); return; }
                adding = true;
                var name = string.IsNullOrWhiteSpace(nName.Text) ? at.Host : nName.Text.Trim();
                var c = Ai.AddCustom(new AiCustomProvider
                {
                    Name = name, Kind = kind, BaseUrl = nUrl.Text.Trim(), Model = nModel.Text.Trim(), NeedsKey = nKey.Password.Trim() != "",
                });
                Ai.UpdateCustom("c:" + c.Id, x => Ai.SetHeaders(x, nHeaders.Text));
                var p = Ai.Find("c:" + c.Id);
                if (c.NeedsKey) Ai.SetKey(p, nKey.Password);
                addState.Text = I18n.T("Ищу верный адрес, протокол и модель…");
                try
                {
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(120));
                    var (ok, say) = await System.Threading.Tasks.Task.Run(() => Ai.Detect(p.Key, cts.Token, !chosen));
                    if (ok)
                    {
                        addState.Text = I18n.T("Отправляю тестовый запрос…");
                        var ans = await Ai.Ask(new[] { new AiMessage("user", "Ответь одним словом: да") }, null, cts.Token, Ai.Find(p.Key) ?? p);
                        _aiNote = (p.Key, $"{I18n.T("Работает ✓")} · {Protocols.First(x => x.Key == c.Kind).Name} · {c.BaseUrl} · {c.Model}\n{ans.Trim()}", true);
                    }
                    else _aiNote = (p.Key, I18n.T("Провайдер добавлен, но не отвечает: ") + I18n.T(say), false);
                }
                catch (OperationCanceledException) { _aiNote = (p.Key, I18n.T("Провайдер добавлен, но не ответил вовремя. Проверь адрес и модель."), false); }
                catch (Exception e) { _aiNote = (p.Key, I18n.T("Провайдер добавлен, но не отвечает: ") + I18n.T(e.Message), false); }
                S.AiProvider = "c:" + c.Id;
                adding = false;
                if (_current == "ai") Open("ai");   // пока ждали сервер, могли уйти на другую страницу
            }, true);

            var fallbackOpts = new List<(object, string)> { ("auto", "Авто (бесплатный)"), ("none", "Нет") };
            fallbackOpts.AddRange(Ai.All.Where(p => p.Key != cur.Key && (Ai.HasKey(p) || p.Custom)).Take(4).Select(p => ((object)p.Key, p.Name.Split(' ')[0])));

            return Panel(
                UI.Grid("*,a").M(4, 0, 0, 2).Add(UI.Text("Нейросеть", 12, true, UI.Dim), search.At(0, 1)),
                list.M(0, 0, 0, 12),
                Group("Подключение", conn.ToArray()),
                edit,
                cur.Key == "own" ? null : Group("Расход", MoneyRows(cur)),
                Group("Надёжность",
                    Row("Запасной провайдер", "Если основной не ответил (нет связи, лимит, ошибка) — ответит этот. «Авто» — бесплатный Pollinations или LLM7",
                        Seg(nameof(Settings.AiFallback), fallbackOpts.ToArray())),
                    Row("Модель видит картинки", "«Авто» — по имени модели и по опыту. Модель без зрения получает экран и картинки словами",
                        UI.Tabs(new[] { ("auto", "Авто · " + I18n.T(Ai.Sees(cur) ? "видит" : "не видит")), ("yes", "Да"), ("no", "Нет") }, Ai.Told(cur) switch { true => "yes", false => "no", _ => "auto" }, k => Ai.Sight(cur, Ai.Model(cur), k == "auto" ? null : k == "yes"), 28, 12)),
                    Row("Картинки для модели без зрения", "Текст с картинки читается прямо на ПК. Другая модель опишет точнее, но картинка уйдёт и ей",
                        Seg(nameof(Settings.AiEyes), Ai.All.Where(p => p.Key != cur.Key && (Ai.HasKey(p) || p.Custom) && Ai.Sees(p)).Take(3).Select(p => ((object)p.Key, p.Name.Split(' ')[0])).Prepend(("", "Текст на ПК")).ToArray())),
                    Row("Сам подбирать модель", "Если провайдер убрал выбранную модель — взять похожую из его списка и запомнить", Toggle(nameof(Settings.AiAutoModel))),
                    Row("Тайм-аут", null, Stepper(nameof(Settings.AiTimeout), 10, 900, 10, v => v + " с"))),
                Group("Параметры ответа",
                    Row("Длина ответов", null, Seg(nameof(Settings.AiLength), ("short", "Коротко"), ("auto", "Как выйдет"), ("long", "Подробно"))),
                    Row("Знает, что на ПК", "Вместе с вопросом отправляет текущий трек, погоду, заряд и число задач — можно спросить «что за песня играет» или «брать ли зонт». Эти данные уходят провайдеру ИИ", Toggle(nameof(Settings.AiContext))),
                    Row("Температура", "Выше — креативнее, ниже — точнее. «Авто» — как решит модель (для Claude не используется)",
                        Stepper(nameof(Settings.AiTemperature), -10, 200, 10, v => v < 0 ? "авто" : (v / 100.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))),
                    Row("Максимум токенов ответа", "0 — по умолчанию", Stepper(nameof(Settings.AiMaxTokens), 0, 64000, 512, v => v == 0 ? "авто" : v.ToString())),
                    Row("Усилие (Claude)", "Насколько глубоко думать: low — быстро, max — тщательно",
                        Seg(nameof(Settings.AiEffort), ("default", "Авто"), ("low", "Low"), ("medium", "Med"), ("high", "High"), ("xhigh", "XHigh"), ("max", "Max"))),
                    Row("Память диалога", "Сколько последних сообщений отправлять", Stepper(nameof(Settings.AiHistory), 2, 100, 2, v => v + " сообщ.")),
                    Row("Потоковый ответ", "Текст появляется по мере генерации", Toggle(nameof(Settings.AiStream))),
                    Row("Показывать рассуждения", "Блок <think> у DeepSeek R1, Qwen и других «думающих» моделей", Toggle(nameof(Settings.AiShowReasoning)))),
                Group("Чат",
                    Row("Сохранять диалог", "Переписка остаётся после перезапуска", Toggle(nameof(Settings.AiKeepChat))),
                    Row("Общий диалог с Telegram-ботом", "Вопросы из бота (/ai) и ответы видны в чате острова, и наоборот — один разговор", Toggle(nameof(Settings.AiShareTelegram))),
                    Row("Оформление чата", "Тема, фон, ширина и шрифт — с живым просмотром в самом чате", UI.Pill("Настроить", () => ChatWindow.OpenLook())),
                    Row("Размер текста", null, Stepper(nameof(Settings.AiFontSize), 10, 18, 1, v => v + " pt")),
                    Row("Очистить диалог", null, UI.Pill("Очистить", () => Ai.ClearChat()))),
                Group("Характер",
                    Row("Роль", null, Seg(nameof(Settings.AiPersona), Ai.Personas.Select(x => ((object)x.Key, x.Name)).ToArray())),
                    Wide("Свои инструкции", "Добавляются к системному промпту. Например: «Обращайся на ты», «Отвечай с эмодзи».",
                        InputMulti(nameof(Settings.AiSystem), 70)),
                    Wide("Быстрые действия", "Кнопки под чатом. Формат: «Название | текст запроса», {clip} — текст из буфера обмена. Каждое с новой строки.",
                        InputMulti(nameof(Settings.AiActions), 110))),
                Group("Свой провайдер",
                    Wide("Адрес API", "Любой сервер: vLLM, LocalAI, Jan, LiteLLM, корпоративный прокси, Azure. Можно вставить пример из документации целиком (curl, Python) — разберу сам", nUrl),
                    Wide("Протокол", "Можно не выбирать: определится сам", UI.Rail(kindSeg)),
                    Wide("Название", "Необязательно — возьмём имя сайта", nName),
                    Wide("API-ключ", "Необязательно", nKey),
                    Wide("Модель", "Необязательно — возьмём первую из списка сервера", nModel),
                    Wide("Доп. заголовки", "Необязательно. По строке: «Имя: значение», {key} — ключ", nHeaders),
                    Wide(null, null, UI.Col(add.HA(HorizontalAlignment.Left), addState.M(0, 6, 0, 0)))),
                Note("Ctrl+Alt+A — открыть чат. Claude подключается через официальный SDK Anthropic. Для Claude Opus 5 включена серверная резервная модель: " +
                     "если фильтр безопасности отклонит запрос, ответ продолжит подходящая модель в том же вызове."));
        }

        /// <summary>«Не отвечает?»: заново найти адрес, протокол и модель своего сервера.</summary>
        UIElement Fix(string key)
        {
            var btn = UI.Pill("Определить заново", null);
            btn.Click += async (_, __) =>
            {
                btn.IsEnabled = false;
                try
                {
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(120));
                    var (ok, say) = await System.Threading.Tasks.Task.Run(() => Ai.Detect(key, cts.Token));
                    var c = S.AiCustom.FirstOrDefault(x => "c:" + x.Id == key);
                    if (c != null) _aiNote = (key, ok ? $"{I18n.T("Работает ✓")} · {Protocols.First(x => x.Key == c.Kind).Name} · {c.BaseUrl} · {c.Model}" : I18n.T(say), ok);
                }
                catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { _aiNote = (key, I18n.T(e.Message), false); }
                btn.IsEnabled = true;
                if (_current == "ai") Open("ai");
            };
            return btn.HA(HorizontalAlignment.Left);
        }
    }
}
