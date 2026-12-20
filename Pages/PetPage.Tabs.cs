using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    // 2.8: вкладки страницы персонажа — забота, игры, гардероб, задания
    public partial class PetPage
    {
        static readonly (string Key, string Name)[] TabNames = { ("care", "Забота"), ("play", "Игры"), ("wear", "Гардероб"), ("day", "Задания") };
        readonly Dictionary<string, (Button Tab, FrameworkElement Panel)> _tabs = new();
        readonly StackPanel _menu = new(), _rps = new() { Visibility = Visibility.Collapsed }, _paws = new() { Visibility = Visibility.Collapsed };
        readonly TextBlock _score2 = UI.Text("", 12.5, true), _pawScore = UI.Text("", 12.5, true), _badges = UI.Text("", 12);
        readonly StackPanel _quests = new();
        readonly List<(TextBlock Text, Func<string> Name)> _wearNames = new();
        Button _gift;
        string _tab = "care";
        int _mine, _his, _pawWin, _pawAll;

        UIElement Tabs()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (key, name) in TabNames)
            {
                var t = UI.Pill(name, () => Show(key));
                t.Padding = new Thickness(9, 2, 9, 3); t.FontSize = 11.5; t.MinHeight = 0;
                _tabs[key] = (t, null);
                row.Children.Add(t);
            }
            return row;
        }

        FrameworkElement Body()
        {
            var g = new Grid { Height = 76, HorizontalAlignment = HorizontalAlignment.Left };
            void Put(string key, FrameworkElement p) { _tabs[key] = (_tabs[key].Tab, p); p.VerticalAlignment = VerticalAlignment.Top; g.Children.Add(p); }
            Put("care", CareTab());
            Put("play", PlayTab());
            Put("wear", WearTab());
            Put("day", DayTab());
            Show("care");
            return g;
        }

        void Show(string key)
        {
            if (key != "play") { StopRps(); StopPaws(); }
            _tab = key;
            foreach (var (k, (tab, panel)) in _tabs)
            {
                bool on = k == key;
                if (panel != null) panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                tab.Background = on ? UI.Hex("#22FFFFFF") : System.Windows.Media.Brushes.Transparent;
                tab.Opacity = on ? 1 : 0.6;
            }
            if (IsLoaded) Render();
        }

        // ---- забота ----

        FrameworkElement CareTab()
        {
            var feed = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var f in Pet.Foods)
            {
                var key = f.Key;
                feed.Children.Add(Pic(key, () => Say(Pet.Feed(key)), f.Name));
            }
            _gift = Pic("gift", () => { Say(Pet.Gift()); Render(); }, "Подарок дня");
            return UI.Col(
                UI.Row(feed, UI.Pill("Погладить", () => Say(Pet.Stroke())).M(4, 0, 6, 0), _nap),
                UI.Row(
                    UI.Pill("Поговорить", () => { var t = Pet.Talk(); Pet.Did("talk"); _pet.Flash(Pet.TalkMood(t), 3.5, false); Say(t); }).M(0, 0, 6, 0),
                    _gift,
                    Pic("ball", () => { _pet.Flash("magic", 3, false); Say(Pet.Ball()); }, "Шар-предсказатель: загадай вопрос"),
                    Pic("dice", () => { _pet.Flash("curious", 2); Say(Pet.Dice()); }, "Бросить кубик"),
                    Pic("coin", () => { _pet.Flash("spin", 1.1); Say(Pet.Coin()); }, "Подбросить монетку"),
                    Pic("timer", Timer5, "Таймер на 5 минут"),
                    UI.IconBtn("\uE722", Photo, 13, 28, "Снимок персонажа — в буфер обмена"),
                    UI.IconBtn("\uE713", () => App.ShowSettings("mascot"), 13, 28, "Настройки персонажа")).M(0, 7, 0, 0));
        }

        // ---- игры ----

        FrameworkElement PlayTab()
        {
            _menu.Children.Add(UI.Row(
                _game.M(0, 0, 6, 0),
                UI.Pill("Камень, ножницы, бумага", StartRps).M(0, 0, 6, 0),
                UI.Pill("Где монетка?", StartPaws)));
            _menu.Children.Add(UI.Row(
                Named("trick", "Покажи трюк", () => Say(Pet.Trick()), "Сальто, жонглирование, пузыри… каждый раз новый").M(0, 0, 6, 0),
                UI.Pill("Просто поиграть", () => Say(Pet.Play()))).M(0, 7, 0, 0));

            var hands = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var b = Named(Pet.Hands[i].Key, Pet.Hands[i].Name, () => Throw(k), null);
                hands.Children.Add(b.M(0, 0, 6, 0));
            }
            _rps.Children.Add(hands);
            _rps.Children.Add(UI.Row(UI.Pill("Хватит", StopRps).M(0, 0, 10, 0), _score2).M(0, 7, 0, 0));

            _paws.Children.Add(UI.Row(UI.Pill("← Левая", () => PickPaw(true), true).M(0, 0, 6, 0), UI.Pill("Правая →", () => PickPaw(false), true)));
            _paws.Children.Add(UI.Row(UI.Pill("Хватит", StopPaws).M(0, 0, 10, 0), _pawScore).M(0, 7, 0, 0));
            return new Grid().Add(_menu, _rps, _paws);
        }

        static Button Named(string icon, string name, Action click, string tip)
        {
            var b = UI.Pill(UI.Row(PetIcons.Get(icon, 18), UI.Text(name, 12.5, true).M(6, 0, 0, 0)), click, false, tip);
            System.Windows.Automation.AutomationProperties.SetName(b, I18n.T(name));
            return b;
        }

        void Screen(StackPanel on) { foreach (var p in new[] { _menu, _rps, _paws }) p.Visibility = p == on ? Visibility.Visible : Visibility.Collapsed; }

        /// <summary>Показать итог после того, как лапы сделали своё.</summary>
        void After(double sec, Func<bool> still, Action go)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(sec) };
            t.Tick += (_, __) => { t.Stop(); if (Visible && still()) go(); };
            t.Start();
        }

        bool _throwing;

        void StartRps()
        {
            EndGame(false);
            _mine = _his = 0; _throwing = false;
            Screen(_rps);
            _score2.Text = "0 : 0";
            _pet.Flash("excited", 1.2);
            Say("Раз, два, три… выбирай!");
        }

        void Throw(int mine)
        {
            if (_throwing) return;
            _throwing = true;
            var (_, text, win) = Pet.Rps(mine);
            Say("Раз, два, три!");
            After(1.2, () => _rps.Visibility == Visibility.Visible, () =>
            {
                if (win > 0) _mine++; else if (win < 0) _his++;
                _score2.Text = $"{_mine} : {_his}";
                Say(text);
            });
            After(2.5, () => _rps.Visibility == Visibility.Visible, () => { _throwing = false; if (win != 0) _pet.Flash(win > 0 ? "grumpy" : "laugh", 1.5, false); });
        }

        void StopRps() { if (_rps.Visibility != Visibility.Visible) return; _throwing = false; Screen(_menu); }

        void StartPaws()
        {
            EndGame(false);
            _pawWin = _pawAll = 0;
            Screen(_paws);
            _pawScore.Text = "Нажми на лапу или выбери кнопкой";
            Say(Pet.PawHide());
        }

        void PickPaw(bool left)
        {
            if (!Pet.PawWaiting || _paws.Visibility != Visibility.Visible) return;
            var (text, win) = Pet.PawPick(left);
            _pawAll++; if (win > 0) _pawWin++;
            _pawScore.Text = $"Угадано: {_pawWin} из {_pawAll}";
            Say(text);
            After(2.4, () => _paws.Visibility == Visibility.Visible && !Pet.PawWaiting, () => Say(Pet.PawHide()));
        }

        void StopPaws()
        {
            if (_paws.Visibility != Visibility.Visible) return;
            Screen(_menu);
            Pet.PawStop();
        }

        // ---- гардероб ----

        FrameworkElement WearTab()
        {
            FrameworkElement Cycle(string tip, (string Key, string Name)[] list, Func<string> get, Action<string> set)
            {
                var name = UI.Text("", 11.5);
                name.Width = 88; name.TextAlignment = TextAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
                _wearNames.Add((name, () => list.FirstOrDefault(x => x.Key == get()).Name ?? list[0].Name));
                void Go(int d)
                {
                    int i = Math.Max(0, Array.FindIndex(list, x => x.Key == get()));
                    set(list[(i + d + list.Length) % list.Length].Key);
                    Pet.Dressed();
                    Render();
                }
                var row = UI.Row(UI.IconBtn("\uE76B", () => Go(-1), 10, 24, tip), name, UI.IconBtn("\uE76C", () => Go(1), 10, 24, tip));
                name.VerticalAlignment = VerticalAlignment.Center;
                return new Border { Background = UI.Hex("#12FFFFFF"), CornerRadius = new CornerRadius(12), Child = row, Margin = new Thickness(0, 0, 6, 0), Height = 28, ToolTip = tip };
            }
            return UI.Col(
                UI.Row(Cycle("Облик", Mascot.Skins, () => S.Mascot, v => S.Mascot = v), Cycle("Шапка", Mascot.Hats, () => S.MascotHat, v => S.MascotHat = v), Cycle("Очки", Mascot.Glasses, () => S.MascotGlasses, v => S.MascotGlasses = v)),
                UI.Row(Cycle("На шее", Mascot.Necks, () => S.MascotNeck, v => S.MascotNeck = v), Cycle("Узор", Mascot.Patterns, () => S.MascotPattern, v => S.MascotPattern = v),
                    Pic("dress", () => { Say(Pet.DressUp()); Render(); }, "Случайный наряд"),
                    UI.IconBtn("\uE722", Photo, 13, 28, "Снимок персонажа — в буфер обмена"),
                    UI.IconBtn("\uE713", () => App.ShowSettings("mascot"), 13, 28, "Весь гардероб — в настройках")).M(0, 7, 0, 0));
        }

        // ---- задания ----

        FrameworkElement DayTab()
        {
            _quests.Width = 270;
            return UI.Row(_quests, UI.Col(_badges, UI.Pill("Награды и дневник", () => App.ShowSettings("mascot"), false, "Все награды и записи — в настройках персонажа").M(0, 8, 0, 0)).M(14, 2, 0, 0));
        }

        void RenderTabs()
        {
            _gift.Visibility = Pet.GiftReady ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (t, n) in _wearNames) { t.Text = n(); t.ToolTip = t.Text; }
            if (_tab != "day") return;
            _badges.Text = $"Наград: {Pet.State.Badges.Count} из {Pet.Badges.Length}";
            _quests.Children.Clear();
            if (!S.PetCare) { _quests.Children.Add(UI.Text("Задания появятся, когда в настройках включена «Забота».", 12, false, UI.Dim)); return; }
            foreach (var q in Pet.Quests())
            {
                bool done = q.Have >= q.Goal;
                var text = UI.Text(q.Text, 12);
                text.TextTrimming = TextTrimming.CharacterEllipsis; text.MaxWidth = 190; text.Opacity = done ? 0.55 : 1;
                _quests.Children.Add(UI.Row(PetIcons.Get(done ? "done" : "todo", 14), text.M(7, 0, 8, 0), UI.Text(done ? $"+{q.Xp}" : $"{q.Have}/{q.Goal}", 11.5, false, UI.Dim)).M(0, 0, 0, 5));
            }
        }
    }
}
