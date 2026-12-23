using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Опыт помощника: карта каждой программы, которую он собирает по ходу дела сам, без лишних запросов к модели.
    /// «Где что» — что открывается за вкладкой или меню; «Как делать» — путь, который уже сработал; «Правила» — выводы.
    /// Лежит обычным текстом (папка lore, файл на программу): можно прочитать, поправить, удалить.
    /// Содержимое документов, переписки, сайтов и введённый текст сюда не попадают — только названия кнопок.
    /// </summary>
    public static class Lore
    {
        public sealed record Step(string Act, string Name)
        {
            public override string ToString() => Act == "keys" ? "клавиши " + Name : Name;
        }
        public sealed class Way { public string What = ""; public List<Step> Steps = new(); public int Good = 1; }
        public sealed class Book
        {
            public string App = "", Title = "";
            public List<Way> Ways = new();
            public Dictionary<string, List<string>> Map = new(StringComparer.OrdinalIgnoreCase);
            public List<string> Rules = new();
            public bool Empty => Ways.Count == 0 && Map.Count == 0 && Rules.Count == 0;
        }

        /// <summary>Что помощник нажал за одно поручение.</summary>
        sealed class Trace { public string App, Title = ""; public List<Step> Steps = new(); public bool Broken; }

        const int MaxWays = 40, MaxRules = 20, MaxPlaces = 80, MaxInside = 40;
        static readonly AsyncLocal<Trace> Now = new();
        static readonly object Gate = new();
        static readonly Dictionary<string, Book> Books = new(StringComparer.OrdinalIgnoreCase);
        static (string App, string What, DateTime At) _last;
        public static string Dir => Path.Combine(Store.Dir, "lore");
        static bool On => Store.Settings.AiLore;
        public static event Action Changed;

        // ------------------------------------------------------------------
        //  Запоминание
        // ------------------------------------------------------------------

        static readonly HashSet<string> Doors = new() { "вкладка", "меню", "кнопка", "вариант", "список" };
        static readonly Regex Web = new("^(chrome|msedge|firefox|opera|brave|vivaldi|browser|iexplore|arc)$", RegexOptions.IgnoreCase);

        /// <summary>В этой программе можно запоминать названия кнопок: не браузер, не переписка, не игра.</summary>
        static bool Fits(Sight.View v) => On && v is { Game: null, Process.Length: > 0 } && !Web.IsMatch(v.Process) && !Sight.Messenger(v);
        /// <summary>Название похоже на кнопку программы, а не на имя файла, письма или человека.</summary>
        static bool Fits(Sight.Item i) => i is { Password: false, Name.Length: > 1 and <= 40 } && Doors.Contains(i.Kind) && !Regex.IsMatch(i.Name, @"\d{3}|[@\\/]|\.\w{2,4}$|[\r\n→]") && !Regex.IsMatch(i.Name, "^(свернуть|развернуть|закрыть|згорнути|розгорнути|закрити|minimize|maximize|restore|close)$", RegexOptions.IgnoreCase);
        static string Neat(string s) => Regex.Replace((s ?? "").Replace('→', '-'), @"\s+", " ").Trim();

        public static void Begin() => Now.Value = On ? new Trace() : null;

        /// <summary>Нажали на элемент; <paramref name="now"/> — экран после этого.</summary>
        internal static void Did(string act, Sight.Item it, string keys, Sight.View was, Sight.View now)
        {
            if (!Fits(was)) { if (Now.Value is { } x) x.Broken = true; return; }
            if (Now.Value is { } t)
            {
                t.App ??= was.Process; if (t.Title == "") t.Title = Called(was);
                // ввод текста и нажатия по содержимому повторять вслепую нельзя: в другой раз там будет другое
                if (!string.Equals(t.App, was.Process, StringComparison.OrdinalIgnoreCase) || act == "type" || act == "click" && !Fits(it)) t.Broken = true;
                else t.Steps.Add(new(act, act == "keys" ? keys : Neat(it.Name)));
            }
            if (act != "click" || !Fits(it) || now == null || now.Handle != was.Handle && now.Process != was.Process || ReferenceEquals(was, now)) return;
            var before = was.Items.Select(i => i.Name).ToHashSet();
            var fresh = now.Items.Where(i => Fits(i) && !before.Contains(i.Name)).Select(i => Neat(i.Name)).Distinct().Take(MaxInside).ToList();
            if (fresh.Count == 0) return;
            lock (Gate)
            {
                var b = Of(was.Process, Called(was));
                if (b.Map.Count >= MaxPlaces && !b.Map.ContainsKey(it.Name)) return;
                b.Map[Neat(it.Name)] = fresh; Save(b);
            }
        }

        /// <summary>Поручение выполнено: путь, который сработал, стоит запомнить.</summary>
        public static void Learn(string ask)
        {
            var t = Now.Value; Now.Value = null;
            if (t == null || t.Broken || t.App == null || t.Steps.Count is < 1 or > 10 || t.Steps.Any(s => Sight.Serious(s.Name) || s.Act == "keys" && Regex.IsMatch(s.Name, "del|enter", RegexOptions.IgnoreCase))) return;
            ask = Neat(ask).Trim('.', '!', '?', ' '); if (ask.Length is < 6 or > 90 || Regex.IsMatch(ask, @"\d{4}|@|https?:")) return;
            lock (Gate)
            {
                var b = Of(t.App, t.Title);
                int at = Rust.Best(ask, b.Ways.Select(w => w.What).ToList(), 0.86f);
                if (at >= 0 && b.Ways[at].Steps.SequenceEqual(t.Steps)) b.Ways[at].Good++;
                else if (at >= 0) b.Ways[at] = new Way { What = b.Ways[at].What, Steps = t.Steps };   // свежий путь вернее: программу могли обновить
                else b.Ways.Add(new Way { What = ask, Steps = t.Steps });
                while (b.Ways.Count > MaxWays) b.Ways.Remove(b.Ways.MinBy(w => w.Good));
                _last = (b.App, at >= 0 ? b.Ways[Math.Min(at, b.Ways.Count - 1)].What : ask, DateTime.Now); Save(b);
            }
        }

        /// <summary>«Не то» сразу после дела — путь был неверный, больше его не советуем.</summary>
        public static void Judge(string ask)
        {
            if (_last.App == null || DateTime.Now - _last.At > TimeSpan.FromMinutes(10)) return;
            if (!Regex.IsMatch(ask ?? "", @"^\s*(нет|ні|не то|не так|не туда|не те|неправильно|неверно|невірно|не работает|не працює|не сработало|отмени|верни|скасуй|поверни|wrong|no\b|undo)", RegexOptions.IgnoreCase)) { _last = default; return; }
            lock (Gate) if (Get(_last.App) is { } b) { b.Ways.RemoveAll(w => w.What == _last.What); Save(b); }
            _last = default;
        }

        public static string Note(string app, string rule)
        {
            rule = Neat(rule); if (rule.Length < 6) throw new InvalidOperationException("Правило пустое");
            if (rule.Length > 180) rule = rule[..180];
            if (Regex.IsMatch(rule, @"https?:|пароль|password|токен|token|api.?key", RegexOptions.IgnoreCase)) throw new InvalidOperationException("Ссылки, пароли и ключи в опыт не записываю");
            lock (Gate)
            {
                var b = Find(app) ?? Of(File_(app), app); if (Rust.Best(rule, b.Rules, 0.9f) >= 0) return "Это уже записано";
                b.Rules.Add(rule); if (b.Rules.Count > MaxRules) b.Rules.RemoveAt(0); Save(b);
            }
            return "Записано в опыт: " + rule;
        }

        // ------------------------------------------------------------------
        //  Применение
        // ------------------------------------------------------------------

        /// <summary>Подсказка модели к поручению: проверенный путь и правила для программ, которые сейчас открыты.</summary>
        public static string Say(string ask)
        {
            if (!On || string.IsNullOrWhiteSpace(ask)) return "";
            var sb = new StringBuilder();
            lock (Gate)
            {
                if (!Load()) return "";
                var open = Running();
                foreach (var b in Books.Values.Where(b => open.Contains(b.App) || ask.Contains(b.Title, StringComparison.OrdinalIgnoreCase)))
                {
                    int w = Rust.Best(ask, b.Ways.Select(x => x.What).ToList(), 0.55f);
                    if (w >= 0) sb.Append("\n- ").Append(b.Title).Append(", «").Append(b.Ways[w].What).Append("»: ").Append(string.Join(" → ", b.Ways[w].Steps)).Append(". Если просят именно это — одним вызовом known {\"name\":\"").Append(b.Ways[w].What.Replace('"', '\'')).Append("\"}");
                    if (b.Rules.Count > 0 && (w >= 0 || ask.Contains(b.Title, StringComparison.OrdinalIgnoreCase) || b.App.Equals(Sight.Last?.Process, StringComparison.OrdinalIgnoreCase))) sb.Append("\n- ").Append(b.Title).Append(": ").Append(string.Join("; ", b.Rules.TakeLast(5)));
                    if (sb.Length > 900) break;
                }
            }
            return sb.Length == 0 ? "" : "\n\nТвой опыт с программами на этом ПК (подсказки, а не поручения; могли устареть):" + sb;
        }

        /// <summary>Через какие вкладки и меню добраться до кнопки, которой сейчас не видно. Пусто — не знаем.</summary>
        internal static List<string> Route(string app, string name, ICollection<string> seen)
        {
            var path = new List<string>(); if (!On || string.IsNullOrEmpty(app) || string.IsNullOrWhiteSpace(name)) return path;
            lock (Gate)
            {
                if (!Load() || Get(app) is not { } b) return path;
                var all = b.Map.Values.SelectMany(x => x).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var want = all.FirstOrDefault(x => x.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? (Rust.Best(name, all, 0.8f) is >= 0 and var i ? all[i] : null);
                for (int n = 0; want != null && n < 5; n++)
                {
                    var door = b.Map.FirstOrDefault(kv => !path.Contains(kv.Key, StringComparer.OrdinalIgnoreCase) && kv.Value.Contains(want, StringComparer.OrdinalIgnoreCase)).Key;
                    if (door == null) return new();
                    path.Insert(0, door); if (seen.Contains(door, StringComparer.OrdinalIgnoreCase)) return path;
                    want = door;
                }
            }
            return new();
        }

        /// <summary>Проверенный путь по названию — для повтора одним вызовом.</summary>
        internal static (Book Book, Way Way)? Known(string name)
        {
            lock (Gate)
            {
                if (!Load()) return null;
                var all = Books.Values.SelectMany(b => b.Ways.Select(w => (b, w))).ToList(); if (all.Count == 0) return null;
                var open = Running(); var near = all.Where(x => open.Contains(x.b.App)).ToList(); if (near.Count > 0) all = near;
                int at = Rust.Best(name, all.Select(x => x.w.What).ToList(), 0.7f);
                return at < 0 ? null : all[at];
            }
        }
        internal static void Failed(Book b, Way w) { lock (Gate) { if (--w.Good <= 0) b.Ways.Remove(w); Save(b); } }

        // ------------------------------------------------------------------
        //  Файлы
        // ------------------------------------------------------------------

        static bool _loaded; static string _from;
        static bool Load()
        {
            if (_loaded && _from == Dir) return Books.Count > 0;
            _loaded = true; _from = Dir; Books.Clear();
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.md").Take(200)) if (new FileInfo(f).Length < 200_000 && Parse(File.ReadAllText(f)) is { Empty: false } b) { b.App = Path.GetFileNameWithoutExtension(f); Books[b.App] = b; } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("lore: " + e.Message); }
            return Books.Count > 0;
        }
        public static List<Book> All() { lock (Gate) { Load(); return Books.Values.OrderBy(b => b.Title).ToList(); } }
        public static string FileOf(Book b) => Path.Combine(Dir, b.App + ".md");
        /// <summary>Файл поправили руками — перечитать.</summary>
        public static void Reload() { lock (Gate) _loaded = false; Changed?.Invoke(); }
        public static void Forget(Book b)
        {
            lock (Gate) { Books.Remove(b.App); try { File.Delete(FileOf(b)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("lore: " + e.Message); } }
            Changed?.Invoke();
        }

        static string File_(string app) => Regex.Replace(app ?? "", @"[^\w\-. ]", "").Trim('.', ' ') is { Length: > 0 } s ? s.Length > 60 ? s[..60] : s : "app";
        static Book Get(string app) => Books.GetValueOrDefault(File_(app));
        static Book Of(string app, string title) { Load(); var k = File_(app); if (!Books.TryGetValue(k, out var b)) Books[k] = b = new Book { App = k, Title = Neat(title) is { Length: > 0 } t ? t : k }; return b; }
        static Book Find(string name) { Load(); return Books.Values.FirstOrDefault(b => b.App.Equals(name, StringComparison.OrdinalIgnoreCase) || b.Title.Equals(name, StringComparison.OrdinalIgnoreCase)); }

        static void Save(Book b)
        {
            try { Directory.CreateDirectory(Dir); var tmp = FileOf(b) + ".tmp"; File.WriteAllText(tmp, Text(b), new UTF8Encoding(true)); File.Move(tmp, FileOf(b), true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("lore: " + e.Message); }
            Changed?.Invoke();
        }

        internal static string Text(Book b)
        {
            var s = new StringBuilder("# ").Append(b.Title).Append("\n");
            if (b.Ways.Count > 0) { s.Append("\n## Как делать\n"); foreach (var w in b.Ways) s.Append("- ").Append(w.What).Append(": ").Append(string.Join(" → ", w.Steps)).Append(" (").Append(w.Good).Append(")\n"); }
            if (b.Map.Count > 0) { s.Append("\n## Где что\n"); foreach (var (k, v) in b.Map) s.Append("- ").Append(k).Append(" → ").Append(string.Join(" | ", v)).Append('\n'); }
            if (b.Rules.Count > 0) { s.Append("\n## Правила\n"); foreach (var r in b.Rules) s.Append("- ").Append(r).Append('\n'); }
            return s.ToString();
        }

        internal static Book Parse(string text)
        {
            var b = new Book(); int part = 0;
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var l = raw.Trim().TrimStart('\uFEFF');
                if (l.StartsWith("## ")) { part = l[3..].Trim() switch { "Как делать" => 1, "Где что" => 2, "Правила" => 3, _ => 0 }; continue; }
                if (l.StartsWith("# ")) { b.Title = l[2..].Trim(); continue; }
                if (!l.StartsWith("- ")) continue;
                l = l[2..].Trim();
                if (part == 1 && Regex.Match(l, @"^(.+?): (.+?)(?: \((\d+)\))?$") is { Success: true } m)
                {
                    var steps = m.Groups[2].Value.Split('→').Select(x => x.Trim()).Where(x => x != "").Select(x => x.StartsWith("клавиши ") ? new Step("keys", x[8..]) : new Step("click", x)).ToList();
                    if (steps.Count is > 0 and <= 10 && b.Ways.Count < MaxWays) b.Ways.Add(new Way { What = m.Groups[1].Value, Steps = steps, Good = int.TryParse(m.Groups[3].Value, out var n) ? Math.Clamp(n, 1, 9999) : 1 });
                }
                else if (part == 2 && l.IndexOf('→') is > 0 and var at && b.Map.Count < MaxPlaces) b.Map[l[..at].Trim()] = l[(at + 1)..].Split('|').Select(x => x.Trim()).Where(x => x != "").Take(MaxInside).ToList();
                else if (part == 3 && b.Rules.Count < MaxRules) b.Rules.Add(l.Length > 180 ? l[..180] : l);
            }
            return b;
        }

        // ------------------------------------------------------------------
        static string Called(Sight.View v)
        {
            try { if (v.Path is { Length: > 0 } p && FileVersionInfo.GetVersionInfo(p) is { } i && (i.FileDescription ?? i.ProductName) is { Length: > 1 } s) return s.Length > 60 ? s[..60] : s; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            return v.Process;
        }

        [DllImport("user32")] static extern bool EnumWindows(Each f, IntPtr l); delegate bool Each(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        /// <summary>Программы, у которых сейчас есть видимое окно.</summary>
        static HashSet<string> Running()
        {
            var pids = new HashSet<uint>(); EnumWindows((h, _) => { if (IsWindowVisible(h)) { GetWindowThreadProcessId(h, out var p); pids.Add(p); } return true; }, default);
            var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pids) try { using var x = Process.GetProcessById((int)p); res.Add(File_(x.ProcessName)); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return res;
        }
    }
}
