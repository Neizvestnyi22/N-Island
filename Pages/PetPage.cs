using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NIsland.Controls;
using NIsland.Core;
using NIsland.Services;

namespace NIsland.Pages
{
    /// <summary>Персонаж крупно: покрутить мышкой, покормить, поиграть, поговорить, переодеть.</summary>
    public class PetPage : PageBase
    {
        const double StageW = 176, StageH = 150;
        readonly Mascot _pet = new() { Width = 112, Height = 112, Shadow = true, MinFps = 20, Follow = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12) };
        readonly Grid _stage = new() { Width = StageW, Height = StageH, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        readonly Canvas _sky = new() { Width = StageW, Height = StageH };
        readonly TextBlock _name = UI.Text("", 15, true), _level = UI.Text("", 11.5), _say = UI.Text("", 12.5);
        readonly Border[] _fill = new Border[3];
        readonly Button _nap, _game;
        readonly DispatcherTimer _drop = new() { Interval = TimeSpan.FromMilliseconds(620) };
        static readonly Random Rnd = new();
        Point _down;
        double _turn, _tilt, _spinBack;
        bool _drag, _moved;
        int _score, _left;
        DateTime _sayUntil;
        const double BarW = 92;

        public PetPage()
        {
            _level.Foreground = UI.Dim;
            _say.TextWrapping = TextWrapping.Wrap;
            _say.MaxHeight = 34;
            _stage.Add(_pet, _sky);
            _stage.MouseLeftButtonDown += Down;
            _stage.MouseMove += Move;
            _stage.MouseLeftButtonUp += Up;
            _stage.MouseWheel += (_, e) => { _pet.Tickle(); e.Handled = true; };
            _stage.ToolTip = "Потяни — повернётся, нажми — погладишь, колесо — щекотка";

            var bars = new StackPanel { Orientation = Orientation.Horizontal };
            (string Icon, string Tip, string Color)[] b = { ("apple", "Сытость", "#FF9F0A"), ("bolt", "Бодрость", "#30D158"), ("heart", "Радость", "#FF375F") };
            for (int i = 0; i < 3; i++)
            {
                _fill[i] = new Border { CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Background = UI.Hex(b[i].Color), Width = 0 };
                var line = new Grid { Width = BarW, Height = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 12, 0) }
                    .Add(new Border { CornerRadius = new CornerRadius(2.5), Background = UI.Hex("#26FFFFFF") }, _fill[i]);
                var cell = UI.Row(PetIcons.Get(b[i].Icon, 14), line);
                cell.ToolTip = b[i].Tip;
                bars.Children.Add(cell);
            }

            var feed = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var f in Pet.Foods)
            {
                var key = f.Key;
                feed.Children.Add(Pic(key, () => Say(Pet.Feed(key)), f.Name));
            }
            _game = UI.Pill("Лови звёзды", StartGame, true, "15 секунд: нажимай на падающие звёзды");
            _nap = UI.Pill("Спать", () => Say(Pet.Nap()));
            var row1 = UI.Row(feed, _game.M(4, 0, 6, 0), UI.Pill("Играть", () => Say(Pet.Play())).M(0, 0, 6, 0), _nap);
            var row2 = UI.Row(
                UI.Pill("Поговорить", () => { var t = Pet.Talk(); _pet.Flash(Pet.TalkMood(t), 3.5, false); Say(t); }).M(0, 0, 6, 0),
                Pic("ball", () => { _pet.Flash("magic", 3, false); Say(Pet.Ball()); }, "Шар-предсказатель: загадай вопрос"),
                Pic("dice", () => { _pet.Flash("curious", 2); Say(Pet.Dice()); }, "Бросить кубик"),
                Pic("coin", () => { _pet.Flash("spin", 1.1); Say(Pet.Coin()); }, "Подбросить монетку"),
                Pic("timer", Timer5, "Таймер на 5 минут"),
                UI.IconBtn("\uE76B", () => Cycle(-1), 11, 26, "Другой облик").M(4, 0, 0, 0),
                UI.IconBtn("\uE76C", () => Cycle(1), 11, 26, "Другой облик").M(0, 0, 4, 0),
                Pic("hat", NextHat, "Другой аксессуар"),
                UI.IconBtn("\uE722", Photo, 13, 28, "Снимок персонажа — в буфер обмена"),
                UI.IconBtn("\uE713", () => App.ShowSettings("mascot"), 13, 28, "Настройки персонажа"));

            var head = UI.Row(_name, _level.M(10, 2, 0, 0));
            var sayBox = new Border { Background = UI.Res("CardBrush"), CornerRadius = new CornerRadius(4, 12, 12, 12), Padding = new Thickness(10, 5, 12, 6), Child = _say, HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 28, MaxWidth = 420 };
            var right = UI.Col(head, sayBox.M(0, 5, 0, 8), bars, row1.M(0, 10, 0, 0), row2.M(0, 7, 0, 0)).M(10, 0, 0, 0);
            Content = UI.Grid("a,*").Add(_stage, right.At(0, 1));

            _drop.Tick += (_, __) => Drop();
            Pet.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (Visible) Render(); }));
            Pet.Reacted += (m, s, bit, n) => Dispatcher.BeginInvoke(new Action(() => { if (!Visible) return; _pet.Flash(m, s, m is not ("eat" or "coffee" or "sleepy")); if (bit >= 0) _pet.Burst(bit, n, bit == 0 ? 0xFF375Fu : bit == 1 ? 0xFFD60Au : 0); }));
            this.Live(TimeSpan.FromSeconds(1), () => { Second(); return System.Threading.Tasks.Task.CompletedTask; });
        }

        public override double ExtraWidth => 110;

        public override void OnShown()
        {
            Pet.Tick();
            Render();
            _pet.Flash(Pet.Hungry ? "hungry" : "wave", 2.4, false);
            Say(Pet.Hungry ? "Я бы чего-нибудь съел…" : Pet.Talk());
        }

        public override void OnHidden() => EndGame(false);

        static Button Pic(string icon, Action click, string tip)
        {
            var b = UI.Pill(PetIcons.Get(icon, 19), click, false, tip);
            b.Padding = new Thickness(8, 4, 8, 4);
            System.Windows.Automation.AutomationProperties.SetName(b, I18n.T(tip));
            return b.M(0, 0, 5, 0);
        }

        void Say(string text) { _say.Text = text ?? ""; _sayUntil = DateTime.Now.AddSeconds(7); }

        void Second()
        {
            Mirror();
            if (DateTime.Now > _sayUntil && _left == 0 && !Pet.Napping && DateTime.Now.Second % 20 == 0) Say(Pet.Talk());
            // отпустили повёрнутым — медленно возвращается лицом
            if (!_drag && (Math.Abs(_turn) > 0.01 || Math.Abs(_tilt) > 0.01) && (DateTime.Now - _upAt).TotalSeconds > 1.5) Back();
        }

        DateTime _upAt;

        void Back()
        {
            if (_spinBack > 0) return;
            _spinBack = 1;
            double t0 = _turn = Math.IEEERemainder(_turn, Math.PI * 2), u0 = _tilt;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += (_, __) =>
            {
                _spinBack -= 0.07;
                if (_drag || _spinBack <= 0) { t.Stop(); _spinBack = 0; if (!_drag) { _turn = _tilt = 0; _pet.Turn = _pet.Tilt = 0; } return; }
                double k = _spinBack * _spinBack * (3 - 2 * _spinBack);
                _pet.Turn = _turn = t0 * k; _pet.Tilt = _tilt = u0 * k;
            };
            t.Start();
        }

        /// <summary>Тот же вид, что и у персонажа в свёрнутом островке.</summary>
        void Mirror()
        {
            var isl = App.Island;
            _pet.Skin = S.Mascot == "none" ? "blob" : S.Mascot;
            _pet.Hat = S.MascotHat; _pet.Flat = S.MascotFlat; _pet.Items = S.MascotItems; _pet.Speed = Math.Clamp(S.MascotSpeed, 50, 200) / 100.0;
            isl?.PaintMascot(_pet);
            var mood = isl?.MascotState ?? "idle";
            _pet.Mood = _left > 0 ? "curious" : Pet.Napping ? "sleep" : mood is "sleep" ? "sleepy" : mood;
            _pet.MinFps = S.LiteMode ? 8 : IsMouseOver ? 22 : 10;   // без мыши рядом плавность не нужна — процессор отдыхает
        }

        void Render()
        {
            Mirror();
            var st = Pet.State;
            _name.Text = Pet.Name;
            _level.Text = $"Уровень {Pet.Level} · {I18n.T(Pet.Title)}";
            _level.ToolTip = $"Опыт: {st.Xp} · кормили {st.Fed}, играли {st.Played}, гладили {st.Petted}";
            double[] v = { st.Food, st.Energy, st.Joy };
            for (int i = 0; i < 3; i++)
            {
                _fill[i].BeginAnimation(WidthProperty, new DoubleAnimation(Math.Max(4, BarW * (S.PetCare ? v[i] : 100) / 100), TimeSpan.FromMilliseconds(350)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                _fill[i].Opacity = S.PetCare && v[i] < 22 ? 0.65 : 1;
            }
            _nap.Content = Pet.Napping ? "Разбудить" : "Спать";
        }

        // ---- повернуть и погладить ----

        void Down(object s, MouseButtonEventArgs e)
        {
            if (_left > 0 && e.OriginalSource != _stage && e.OriginalSource != _pet) return;
            _down = e.GetPosition(_stage);
            _drag = true; _moved = false;
            _stage.CaptureMouse();
            e.Handled = true;
        }

        void Move(object s, MouseEventArgs e)
        {
            var p = e.GetPosition(_stage);
            if (!_drag) { _pet.Stroke(p.X); return; }
            double dx = p.X - _down.X, dy = p.Y - _down.Y;
            if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 4) return;
            _moved = true;
            _down = p;
            _turn += dx * 0.022;
            _tilt = Math.Clamp(_tilt + dy * 0.012, -0.5, 0.6);
            _pet.Turn = _turn; _pet.Tilt = _tilt;
        }

        void Up(object s, MouseButtonEventArgs e)
        {
            if (!_drag) return;
            _drag = false;
            _upAt = DateTime.Now;
            _stage.ReleaseMouseCapture();
            if (!_moved)
            {
                if (e.ClickCount >= 2) _pet.DoublePoke(); else Say(Pet.Stroke());
            }
            else if (Math.Abs(_turn) > Math.PI * 3) { _pet.Flash("dizzy", 2.5, false); Say("Ой, голова кружится!"); }
            e.Handled = true;
        }

        // ---- лови звёзды ----

        void StartGame()
        {
            if (_left > 0) { EndGame(true); return; }
            _score = 0;
            _left = 24;
            _game.Content = "Хватит";
            Say("Лови!");
            _drop.Start();
            Mirror();
            Drop();
        }

        void Drop()
        {
            if (_left <= 0) { if (_sky.Children.Count == 0) EndGame(true); return; }
            _left--;
            bool gold = Rnd.Next(7) == 0;
            var star = new Border { Cursor = Cursors.Hand, Background = Brushes.Transparent, Padding = new Thickness(4), Child = PetIcons.Get(gold ? "gold" : "star", gold ? 25 : 21) };
            Canvas.SetLeft(star, 4 + Rnd.NextDouble() * (StageW - 40));
            _sky.Children.Add(star);
            var fall = new DoubleAnimation(-26, StageH - 12, TimeSpan.FromSeconds(gold ? 1.5 : 2.1 + Rnd.NextDouble() * 0.6));
            fall.Completed += (_, __) => _sky.Children.Remove(star);
            star.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (!_sky.Children.Contains(star)) return;
                _sky.Children.Remove(star);
                _score += gold ? 3 : 1;
                _pet.Flash("excited", 0.8, _score % 3 == 0);
                _pet.Burst(1, gold ? 8 : 3, 0xFFD60A);
                Say($"Поймано: {_score}");
            };
            star.BeginAnimation(Canvas.TopProperty, fall);
        }

        void EndGame(bool count)
        {
            bool was = _drop.IsEnabled;
            _drop.Stop();
            _left = 0;
            _sky.Children.Clear();
            _game.Content = "Лови звёзды";
            if (was && count) Say(Pet.Caught(_score));
        }

        // ---- прочее ----

        void Timer5()
        {
            var t = TimerService.I;
            if (t.Running) { t.Add(5); Say("Прибавил ещё 5 минут."); }
            else { t.SetMinutes(5); t.Start(); Say("Засёк 5 минут, скажу, когда выйдут."); }
            _pet.Flash("guard", 2.4, false);
        }

        void Cycle(int d)
        {
            var k = Mascot.Skins;
            int i = Array.FindIndex(k, x => x.Key == S.Mascot);
            S.Mascot = k[((i < 0 ? 0 : i + d) % k.Length + k.Length) % k.Length].Key;
            _pet.Flash("spin", 1.0);
            Render();
            Say(Mascot.Skins.First(x => x.Key == S.Mascot).Name);
        }

        void NextHat()
        {
            var k = Mascot.Hats;
            int i = Array.FindIndex(k, x => x.Key == S.MascotHat);
            S.MascotHat = k[(i + 1) % k.Length].Key;
            _pet.Flash("proud", 1.8);
            Render();
            Say(k[(i + 1) % k.Length].Name);
        }

        void Photo()
        {
            var shot = MascotRig.Shot(_pet.Skin, S.MascotHat, "happy", _pet.Tint, _pet.Accent, 512);
            if (shot == null) { Say("Снимок доступен только объёмному персонажу."); return; }
            try
            {
                // прозрачный фон понимают не все программы: кладём и PNG, и обычную картинку на тёмном фоне
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(shot));
                var png = new MemoryStream();
                enc.Save(png);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) { dc.DrawRectangle(UI.Hex("#16161C"), null, new Rect(0, 0, 512, 512)); dc.DrawImage(shot, new Rect(0, 0, 512, 512)); }
                var flat = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
                flat.Render(dv);
                var d = new DataObject();
                d.SetData("PNG", png, false);
                d.SetImage(flat);
                Clipboard.SetDataObject(d, true);
                _pet.Flash("photo", 2.2, false);
                Say("Снимок в буфере обмена — вставь куда угодно.");
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or IOException) { Say("Буфер обмена занят другой программой."); }
        }
    }
}
