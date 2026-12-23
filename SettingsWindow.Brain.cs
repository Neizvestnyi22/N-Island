using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    public partial class SettingsWindow
    {
        static (string Id, CancellationTokenSource Stop, string What, double Part)? _brainLoad;   // закачка переживает уход со страницы
        static Action _brainShow;

        /// <summary>Встроенная модель: совет для этого ПК, скачать одной кнопкой, остальное — по желанию.</summary>
        List<UIElement> BrainRows()
        {
            var rows = new List<UIElement>();
            if (!HomeBrain.Can) { rows.Add(Wide("Встроенная модель", "На этом процессоре свой движок не работает. Поставь Ollama или LM Studio — N-Island найдёт их сам.", null)); return rows; }
            var best = HomeBrain.Best(HomeBrain.Ram, HomeBrain.Threads); var now = HomeBrain.Installed ? HomeBrain.Current : null;
            rows.Add(Wide(now != null ? "Работает без интернета" : "Своя нейросеть без интернета",
                now != null ? "Вопросы и файлы не покидают этот ПК. Модель просыпается при первом вопросе и сама освобождает память." : "Без ключей, оплаты и лимитов: вопросы и файлы не покидают этот ПК. Отвечает медленнее и проще облачных.", null));
            if (now != null && Speed() is { } speed) rows.Add(Wide("Скорость на этом ПК", speed, null));
            if (now != null) rows.Add(Row("Нагрузка на ПК", "Тихо — модель занимает меньше ядер и отвечает медленнее. От батареи так всегда, кроме «Быстро»", UI.Tabs(new[] { ("calm", "Тихо"), ("auto", "Обычно"), ("full", "Быстро") }, S.LocalLoad, k => S.LocalLoad = k)));

            foreach (var p in HomeBrain.Picks.OrderByDescending(p => p == best))
            {
                var note = UI.Text("", 12, false, UI.Dim).Wrap(); var act = UI.Pill("", null).VA(VerticalAlignment.Center);
                bool heavy = HomeBrain.Ram < p.Ram;
                void Show()
                {
                    var load = _brainLoad is { } l && l.Id == p.Id ? _brainLoad : null;
                    act.Content = I18n.T(load != null ? "Остановить" : !p.Here ? "Скачать" : p == HomeBrain.Current ? "Выбрана" : "Выбрать");
                    act.IsEnabled = load != null || _brainLoad == null && !(p.Here && p == HomeBrain.Current);
                    note.Text = load is { } x ? I18n.T(x.What) + (x.What == "Скачиваю" ? $" · {x.Part * 100:0}%" : "…") : I18n.T(p.About) + $" {(p.Size / 1e9).ToString("0.#", CultureInfo.CurrentCulture)} {I18n.T("ГБ")}." + (heavy ? " " + I18n.T("Для этого ПК тяжеловата.") : "");
                }
                act.Click += async (_, __) =>
                {
                    if (_brainLoad is { } l && l.Id == p.Id) { l.Stop.Cancel(); return; }
                    if (p.Here) { S.LocalModel = p.Id; HomeBrain.Stop(); Open("ai"); return; }
                    var stop = new CancellationTokenSource(); _brainLoad = (p.Id, stop, "Скачиваю", 0); _brainShow?.Invoke();
                    try
                    {
                        await HomeBrain.Install(p, new Progress<(string What, double Part)>(v => { if (_brainLoad != null) { _brainLoad = (p.Id, stop, v.What, v.Part); _brainShow?.Invoke(); } }), stop.Token);
                        App.Island?.Toast("\uE950", "Своя нейросеть готова", "Работает без интернета — можно спрашивать");
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception e) { App.Island?.Toast("\uE950", "Не установилось", e.Message); }
                    finally { _brainLoad = null; stop.Dispose(); }
                    if (_current == "ai") Open("ai"); else _brainShow?.Invoke();
                };
                var del = p.Here ? UI.IconBtn("\uE74D", () => { try { HomeBrain.Remove(p); } catch (IOException e) { App.Island?.Toast("\uE950", "Не удалилось", e.Message); } Open("ai"); }, 13, 30, "Удалить с этого ПК").VA(VerticalAlignment.Center) : null;
                var name = UI.Text("", 13.5, true); name.Text = I18n.T(p.Name) + (p == best ? " · " + I18n.T("советую для этого ПК") : "");
                rows.Add(UI.Grid("*,a,a").Add(UI.Col(name, note.M(0, 3, 0, 0)), del?.At(0, 1), act.M(8, 0, 0, 0).At(0, 2)).M(14, 10, 14, 10));
                if (p == best) _brainShow = null;
                _brainShow += Show; Show();
            }

            var found = new StackPanel();
            rows.Add(found);
            async void Look()
            {
                foreach (var (who, models) in await HomeBrain.Found())
                    found.Children.Add(Row(who.Name, $"{I18n.T("Уже есть на этом ПК. Моделей:")} {models.Count}", UI.Pill("Использовать", () =>
                    {
                        if (!models.Contains(Ai.Model(who))) Ai.SetModel(who, models[0]);
                        S.AiProvider = who.Key; Open("ai");
                    })));
            }
            Look();
            return rows;

            // токен русского текста — около половины слова
            static string Speed() => S.LocalSpeed?.Split(' ') is { Length: 2 } s && double.TryParse(s[0], CultureInfo.InvariantCulture, out var read) && double.TryParse(s[1], CultureInfo.InvariantCulture, out var write)
                ? $"{I18n.T("Пишет слов в секунду:")} {Math.Max(1, write * 0.55):0}. {I18n.T("Страницу текста читает за")} {Math.Max(1, 700 / Math.Max(1, read)):0} {I18n.T("с")}. {I18n.T(S.LocalGpu ? "Считает видеокарта, процессор почти свободен." : "Считает процессор: на этом ПК так быстрее.")}" : null;
        }
    }
}
