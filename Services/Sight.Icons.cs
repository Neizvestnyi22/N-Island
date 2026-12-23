using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Чтобы точно нажимали и модели без зрения: кнопка без подписи получает имя по рисунку значка, по служебному имени или по соседям,
    /// а каждое спорное место — слова «вверху справа, рядом с …». Координат такая модель не называет.
    /// </summary>
    public static partial class Sight
    {
        /// <summary>Значки, которые узнаём. Первое слово — главное, остальные помогают найти его по просьбе.</summary>
        static readonly (string Names, string Glyphs)[] Signs =
        {
            ("поиск, лупа, найти", "\uE721"), ("настройки, шестерёнка, параметры", "\uE713"), ("закрыть, крестик", "\uE711"), ("добавить, плюс, создать", "\uE710"),
            ("удалить, корзина", "\uE74D"), ("изменить, карандаш, редактировать", "\uE70F"), ("сохранить, дискета", "\uE74E"), ("меню, три полоски", "\uE700"),
            ("ещё, три точки", "\uE712"), ("назад, стрелка влево", "\uE72B"), ("вперёд, стрелка вправо", "\uE72A"), ("обновить", "\uE72C"), ("домой, главная", "\uE80F"),
            ("нравится, сердце, лайк", "\uEB51\uEB52"), ("избранное, звезда", "\uE734\uE735"), ("скачать, загрузить", "\uE896"), ("поделиться", "\uE72D"), ("отправить", "\uE724"),
            ("микрофон", "\uE720"), ("камера", "\uE722"), ("видео", "\uE714"), ("воспроизвести, играть, плей", "\uE768"), ("пауза", "\uE769"), ("следующий", "\uE893"), ("предыдущий", "\uE892"),
            ("громкость, звук", "\uE767"), ("без звука", "\uE74F"), ("прикрепить, скрепка", "\uE723"), ("копировать", "\uE8C8"), ("календарь", "\uE787"), ("профиль, человек", "\uE77B"),
            ("уведомления, колокольчик", "\uEA8F"), ("замок", "\uE72E"), ("папка", "\uE8B7"), ("фильтр", "\uE71C"), ("ссылка", "\uE71B"), ("печать, принтер", "\uE749"), ("корзина покупок", "\uE7BF"),
            ("позвонить, трубка", "\uE717"), ("во весь экран", "\uE740"), ("раскрыть, вниз", "\uE70D"), ("свернуть, вверх", "\uE70E"), ("влево", "\uE76B"), ("вправо", "\uE76C"), ("готово, галочка", "\uE73E"),
            ("информация", "\uE946"), ("помощь, вопрос", "\uE897"), ("смайлик", "\uE76E"), ("картинка", "\uE8B9"), ("облако", "\uE753"), ("глаз, показать", "\uE7B3"), ("закрепить", "\uE718"),
        };

        internal static string SignOf(char glyph) => Signs.FirstOrDefault(s => s.Glyphs.Contains(glyph)).Names;

        /// <summary>Образцы рисуем сами из шрифта значков Windows — в программе не лежит ни одной картинки.</summary>
        static readonly Lazy<(string[] Names, byte[] Masks)> Known = new(() =>
        {
            var names = new List<string>(); var all = new List<byte>();
            try
            {
                using var fonts = new InstalledFontCollection();
                foreach (var face in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }.Where(f => fonts.Families.Any(x => x.Name == f)))
                    using (var font = new Font(face, 60, GraphicsUnit.Pixel))
                        foreach (var (name, glyphs) in Signs)
                            foreach (var c in glyphs)
                            {
                                using var b = new Bitmap(100, 100, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                                using (var g = Graphics.FromImage(b)) { g.Clear(Color.Black); g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.DrawString(c.ToString(), font, Brushes.White, 6, 12); }
                                var m = new byte[Rust.IconSize];
                                if (Rust.Mask(Pixels(b), 100, 100, new Rectangle(0, 0, 100, 100), m)) { names.Add(name); all.AddRange(m); }
                            }
            }
            catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.ExternalException) { Log.Info("icons: " + e.Message); }
            return (names.ToArray(), all.ToArray());
        });

        /// <summary>На какой знакомый значок похоже то, что нарисовано в рамке; null — не узнали.</summary>
        internal static string Sign(byte[] px, int w, int h, Rectangle r)
        {
            var (names, masks) = Known.Value; var m = new byte[Rust.IconSize];
            if (names.Length == 0 || !Rust.Mask(px, w, h, r, m)) return null;
            int at = Rust.Alike(m, masks, names.Length, out var score);
            return at >= 0 && score >= 0.8f ? names[at] : null;
        }

        static byte[] Pixels(Bitmap b)
        {
            var a = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var px = new byte[b.Width * b.Height * 4];
            try { System.Runtime.InteropServices.Marshal.Copy(a.Scan0, px, 0, px.Length); } finally { b.UnlockBits(a); }
            return px;
        }

        /// <summary>Кнопкам без подписи даёт приметы: значок, служебное имя, соседа.</summary>
        static void Name(View v)
        {
            var bare = v.Items.Where(i => i.Name == "" && i.Hint == null).ToList();
            if (bare.Count == 0) return;
            var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen);
            byte[] px = null;
            foreach (var i in bare)
            {
                string sign = null;
                if (i.Box.Width is >= 10 and <= 90 && i.Box.Height is >= 10 and <= 90 && r.Contains(i.Box))
                {
                    px ??= v.Px ?? Grab(r, 0, 0);
                    var inner = i.Box; inner.Offset(-r.X, -r.Y); inner.Inflate(-Math.Min(3, inner.Width / 8), -Math.Min(3, inner.Height / 8));
                    sign = Sign(px, r.Width, r.Height, inner);
                }
                i.Hint = sign != null ? "значок «" + sign + "»" : i.Auto is { Length: > 2 } a ? "служебное имя " + a : "";
            }
        }

        /// <summary>Служебное имя словами: «SaveButton» → «Save». Числа и случайные коды ничего не говорят.</summary>
        internal static string Plain(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 40 || id.Count(char.IsDigit) > 2) return "";
            id = Regex.Replace(Regex.Replace(id, @"[_\-.:]+", " "), @"(?<=[a-zа-я])(?=[A-ZА-Я])", " ");
            id = Regex.Replace(id, @"\b(button|btn|icon|control|item|view|part|id|root|container)\b", " ", RegexOptions.IgnoreCase);
            return Regex.Replace(id, @"\s+", " ").Trim();
        }

        /// <summary>Где это в окне и рядом с чем.</summary>
        internal static string Place(View v, Item i)
        {
            double x = (i.Box.X + i.Box.Width / 2.0 - v.Box.X) / Math.Max(1, v.Box.Width), y = (i.Box.Y + i.Box.Height / 2.0 - v.Box.Y) / Math.Max(1, v.Box.Height);
            var s = (y < 0.33 ? "вверху" : y > 0.67 ? "внизу" : "посередине") + (x < 0.33 ? " слева" : x > 0.67 ? " справа" : "");
            (string Text, Rectangle Box, double Far) best = (null, default, 260);
            var all = v.Items.Where(o => o != i && o.Name != "").Select(o => (Text: o.Name, o.Box)).Concat(v.Texts).ToList();
            // «справа от „Изменить“» в таблице ничего не говорит: такие же есть в каждой строке. Ищем подпись, которая одна
            Repeats(v);
            bool table = i.Name != "" ? v.Common.Contains(i.Name) : !string.IsNullOrEmpty(i.Hint) && v.Items.Count(o => o.Name == "" && o.Hint == i.Hint) > 2;
            if (table)
            {
                // рядом может стоять вторая такая же таблица: её подписи — за такой же соседней кнопкой
                var twins = v.Items.Where(o => o != i && Called(o) == Called(i) && Level(o.Box, i.Box)).Select(o => o.Box).ToList();
                var free = Labels(v, i.Box); int side = Side(twins.Append(i.Box).ToList(), free.Select(x => x.Box).ToList());
                int from = side >= 0 ? twins.Where(b => b.Right <= i.Box.X).Select(b => b.Right).DefaultIfEmpty(int.MinValue).Max() : i.Box.Right - 4, to = side >= 0 ? i.Box.X + 4 : twins.Where(b => b.X >= i.Box.Right).Select(b => b.X).DefaultIfEmpty(int.MaxValue).Min();
                var line = free.Where(x => x.Box.X >= from && x.Box.Right <= to).OrderBy(x => x.Box.X).Select(x => x.Text).Distinct().Take(2).ToList();
                if (line.Count > 0) return "в строке «" + string.Join(", ", line.Select(t => t.Length > 40 ? t[..40] + "…" : t)) + "»";
                if (Card(v, i) is { Count: > 0 } card) return "в карточке «" + string.Join(", ", card.Select(t => t.Length > 40 ? t[..40] + "…" : t)) + "»";
            }
            foreach (var (t, b) in all)
            {
                if (t == i.Name || t.Length < 2 || v.Common.Contains(t) || b.Contains(i.Box) || i.Box.Contains(b)) continue;
                double far = Apart(i.Box, b); if (far < best.Far) best = (t, b, far);
            }
            if (best.Text == null) return s;
            bool row = Math.Abs(best.Box.Y + best.Box.Height / 2 - i.Box.Y - i.Box.Height / 2) < Math.Max(best.Box.Height, i.Box.Height) * 0.7;
            return s + (row ? best.Box.X < i.Box.X ? ", справа от «" : ", слева от «" : best.Box.Y < i.Box.Y ? ", под «" : ", над «") + (best.Text.Length > 30 ? best.Text[..30] + "…" : best.Text) + "»";
        }

        static bool Level(Rectangle a, Rectangle b) => Math.Abs(a.Y + a.Height / 2 - b.Y - b.Height / 2) <= Math.Max(4, Math.Min(a.Height, b.Height) * 0.6);

        /// <summary>Подписи в той же строке, которые там одни такие. Список сбоку и надписи внутри кнопок не считаем.</summary>
        static List<(string Text, Rectangle Box)> Labels(View v, Rectangle at)
        {
            var many = v.Texts.GroupBy(t => t.Text).Where(g => g.Count() > 2).Select(g => g.Key).ToHashSet();
            var free = v.Texts.Where(t => t.Text.Length > 1 && !many.Contains(t.Text) && Level(t.Box, at) && !v.Items.Any(i => i.Kind is not "ссылка" && i.Box.Contains(t.Box) && i.Box.Height < t.Box.Height * 3)).ToList();
            return free.Count > 0 ? free : v.Items.Where(i => i.Kind is "строка" or "ссылка" or "поле" && i.Name.Length > 1 && Level(i.Box, at)).Select(i => (i.Name, i.Box)).ToList();
        }

        /// <summary>Подписи, которые в окне повторяются больше двух раз: «Купить», «Удалить».</summary>
        static HashSet<string> Repeats(View v) => v.Common ??= v.Texts.Select(t => t.Text).Concat(v.Items.Select(o => o.Name)).Where(t => !string.IsNullOrEmpty(t)).GroupBy(t => t).Where(g => g.Count() > 2).Select(g => g.Key).ToHashSet();

        /// <summary>Карточка товара: название, а под ним кнопки, такие же, как у соседей. Подписи этой карточки — сверху вниз, до такой же кнопки выше.</summary>
        static List<string> Card(View v, Item i)
        {
            var twins = v.Items.Where(o => o != i && Called(o) == Called(i)).Select(o => o.Box).ToList();
            int left = twins.Where(b => Level(b, i.Box) && b.Right <= i.Box.X).Select(b => b.X).DefaultIfEmpty(int.MinValue).Max(), top = twins.Where(b => b.Bottom <= i.Box.Y && Math.Abs(b.X - i.Box.X) < 40).Select(b => b.Bottom).DefaultIfEmpty(i.Box.Y - 420).Max();
            var above = v.Texts.Concat(v.Items.Where(o => o.Kind is "ссылка" or "надпись" && o.Name.Length > 2).Select(o => (Text: o.Name, o.Box)))
                .Where(t => t.Text.Length > 1 && !Repeats(v).Contains(t.Text) && t.Box.Bottom <= i.Box.Y + 4 && t.Box.Y >= top - 4 && t.Box.X > left && t.Box.X <= i.Box.Right).ToList(); if (above.Count == 0) return null;
            // колонка — та, что ближе всего слева от кнопки
            int near = above.Where(t => i.Box.Y - t.Box.Bottom < 260).Select(t => t.Box.X).Where(x => x <= i.Box.X + 8).DefaultIfEmpty(int.MinValue).Max(); if (near == int.MinValue) return null;
            return above.Where(t => Math.Abs(t.Box.X - near) < 48).OrderByDescending(t => t.Box.Bottom).Select(t => t.Text).Distinct().Take(3).Reverse().ToList();
        }

        /// <summary>Где в таблице стоят кнопки: 1 — после подписи, −1 — перед ней, 0 — не понять.</summary>
        static int Side(List<Rectangle> buttons, List<Rectangle> labels)
        {
            if (buttons.Count == 0 || labels.Count == 0) return 0;
            bool first = buttons.Min(b => b.X) < labels.Min(b => b.X), last = buttons.Max(b => b.Right) > labels.Max(b => b.Right);
            return first == last ? 0 : last ? 1 : -1;
        }

        /// <summary>Расстояние между рамками; сосед в той же строке ближе, чем сверху или снизу.</summary>
        static double Apart(Rectangle a, Rectangle b)
        {
            double dx = Math.Max(0, Math.Max(a.Left - b.Right, b.Left - a.Right)), dy = Math.Max(0, Math.Max(a.Top - b.Bottom, b.Top - a.Bottom));
            return dx + dy * 2.2;
        }

        /// <summary>«Удалить» рядом с «Иван»: из одинаковых кнопок берём ту, что стоит у названного места.</summary>
        internal static Item Near(string name, string near)
        {
            var v = Last ?? Look();
            var spots = v.Items.Where(i => i.Name != "").Select(i => (Text: i.Name, i.Box)).Concat(v.Texts.Select(t => (t.Text, t.Box))).ToList();
            if (spots.Count == 0) throw new InvalidOperationException("Не вижу подписей в этом окне");
            var s = Rust.Seek(near, spots.Select(x => x.Text).ToList()); int at = Array.IndexOf(s, s.Max());
            if (s[at] < 0.62f) throw new InvalidOperationException($"Не вижу «{near}» в этом окне — посмотри заново");
            var twins = spots.Where((x, k) => s[k] >= s[at] - 0.01f && !x.Box.IntersectsWith(spots[at].Box)).ToList();
            if (twins.Count > 0) throw new InvalidOperationException($"«{near}» встречается несколько раз. Возьми id из списка");
            // страница целиком и вкладка с длинным заголовком тоже содержат эти слова — это не кнопки
            var list = v.Items.Where(i => i.Enabled && Called(i) != "" && i.Kind != "документ" && !(i.Box.Contains(spots[at].Box) && i.Box != spots[at].Box && i.Kind is not ("строка" or "ссылка")) && i.Name.Length < Math.Max(30, name.Length * 4)).ToList();
            var fit = Rust.Seek(name, list.Select(Called).ToList());
            var good = list.Where((_, k) => fit.Length > k && fit[k] >= 0.62f).OrderBy(i => Apart(i.Box, spots[at].Box)).ToList();
            if (good.Count == 0) throw new InvalidOperationException($"Не вижу «{name}» рядом с «{near}»");
            // карточка: та кнопка, над которой это название
            var inside = good.Where(i => Card(v, i) is { } c && c.Any(t => t == spots[at].Text)).ToList(); if (inside.Count == 1) return inside[0];
            // таблица: важна строка, а не расстояние. Кнопка соседней колонки бывает ближе своей
            var spot = spots[at].Box; var own = good.Where(i => Level(i.Box, spot)).ToList();
            if (own.Count == 1) return own[0];
            if (own.Count > 1)
            {
                // «изменить» словом точнее, чем похожий значок в той же строке
                float top = own.Max(i => fit[list.IndexOf(i)]); own = own.Where(i => fit[list.IndexOf(i)] >= top - 0.03f).ToList();
                if (own.Count == 1) return own[0];
                int side = Side(own.Select(i => i.Box).ToList(), Labels(v, spot).Select(x => x.Box).Append(spot).ToList());
                var pick = side > 0 ? own.Where(i => i.Box.X >= spot.X).MinBy(i => i.Box.X) : side < 0 ? own.Where(i => i.Box.X <= spot.X).MaxBy(i => i.Box.X) : null;
                return pick ?? throw new InvalidOperationException("В этой строке несколько таких кнопок, укажи id: " + string.Join("; ", own.Take(4).Select(i => i + " (" + Place(v, i) + ")")));
            }
            if (good.Count > 1 && Apart(good[1].Box, spots[at].Box) - Apart(good[0].Box, spots[at].Box) < 6) throw new InvalidOperationException("Подходит несколько мест, укажи id: " + good[0] + "; " + good[1]);
            return good[0];
        }

        /// <summary>По чему элемент можно назвать: подпись, а без неё — значок или служебное имя.</summary>
        internal static string Called(Item i) => i.Name != "" ? i.Name : Regex.Replace(i.Hint ?? "", "^(значок|служебное имя) |[«»]", "");

        /// <summary>Прочитанное с экрана могло уехать: перед нажатием сверяем, что на этом месте всё ещё то же самое.</summary>
        static void Still(Item it)
        {
            if (it.El != null || Last is not { Px: { } px } v) return;
            var r = Rectangle.Intersect(v.Box, System.Windows.Forms.SystemInformation.VirtualScreen); var b = Rectangle.Intersect(it.Box, r);
            if (b.Width < 4 || b.Height < 4 || px.Length != r.Width * r.Height * 4) return;
            var now = Grab(b, 0, 0); var was = new byte[now.Length];
            for (int y = 0; y < b.Height; y++) Buffer.BlockCopy(px, ((b.Y - r.Y + y) * r.Width + b.X - r.X) * 4, was, y * b.Width * 4, b.Width * 4);
            int off = 0; for (int i = 0; i < now.Length; i += 4) if (Math.Abs(now[i] - was[i]) + Math.Abs(now[i + 1] - was[i + 1]) + Math.Abs(now[i + 2] - was[i + 2]) > 90) off++;
            if (off > now.Length / 4 * 0.3) throw new InvalidOperationException("На этом месте уже другое: экран изменился. Посмотри заново (screen_look)");
        }

        /// <summary>Большая часть окна ничего о себе не рассказала — значит, стоит прочитать её глазами.</summary>
        static bool Quiet(View v)
        {
            long all = (long)v.Box.Width * v.Box.Height; int empty = 0;
            // адресная строка браузера — ещё не рассказ о странице: под ней может быть игра на холсте
            if (v.Items.Any(i => i.Kind is "документ" or "поле" && !string.IsNullOrEmpty(i.Value) && !i.Value.Contains("://") && (long)i.Box.Width * i.Box.Height > all / 6)) return false;
            var boxes = v.Items.Select(i => i.Box).Concat(v.Texts.Select(t => t.Box)).Where(b => (long)b.Width * b.Height < all * 3 / 10).ToList();
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                    if (!boxes.Any(b => b.IntersectsWith(new Rectangle(v.Box.X + v.Box.Width * x / 8, v.Box.Y + v.Box.Height * y / 8, v.Box.Width / 8, v.Box.Height / 8)))) empty++;
            return empty > 42;
        }
    }
}
