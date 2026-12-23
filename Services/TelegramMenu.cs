using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>«Сохранённое» в боте и короткое меню команд.</summary>
    public sealed partial class TelegramHub
    {
        /// <summary>
        /// Что видно по кнопке «/» в Telegram. Всех команд больше сотни — в таком списке ничего не найти,
        /// поэтому здесь основное, а остальные ищет «🔎 Найти» и показывает /help.
        /// </summary>
        static readonly string[] MenuCommands =
        {
            "menu", "music", "saved", "screenshot", "windows", "type", "browser", "files", "search", "sysinfo", "top", "lock", "power",
            "day", "weather", "todo", "note", "remind", "timer", "clip", "ai", "rules", "widgets", "find", "help",
        };

        Task<string> ToPeak() => Ui(() => Need("control") ?? (TrackBook.I.ToPeak() ? "🎯 " + T("К припеву") : T("Припев пока не найден — послушай песню минуту")));

        static string SavedLink(PlayedItem f) => f.Url is { Length: > 0 } u && u.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? u : "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString((f.Artist + " " + f.Title).Trim());

        /// <summary>saved[:страница[:Music|Clip|Video[:x]]] — x: режим удаления.</summary>
        (string, object) SavedMenu(string name)
        {
            const int size = 8;
            var p = name.Split(':');
            string kind = p.Length > 2 ? p[2] : "", mode = p.Length > 3 ? p[3] : "";
            var all = Store.Data.Favorites.ToList();
            static string K0(PlayedItem f) => string.IsNullOrEmpty(f.Kind) ? "Music" : f.Kind;
            var list = all.Where(f => kind == "" || K0(f) == kind).ToList();
            int pages = Math.Max(1, (list.Count + size - 1) / size), page = Math.Clamp(p.Length > 1 && int.TryParse(p[1], out var n) ? n : 0, 0, pages - 1);
            if (all.Count == 0)
                return ("💖 <b>" + T("Сохранённое") + "</b>\n" + T("Пусто. Нажми 🤍 у плеера — песня, клип или видео сохранится сюда вместе со ссылкой."), K(Back("music")));

            var sb = new StringBuilder($"💖 <b>{T("Сохранённое")}</b> · {list.Count}\n");
            var rows = new List<object[]>();
            foreach (var f in list.Skip(page * size).Take(size))
            {
                var icon = K0(f) switch { "Clip" => "🎬", "Video" => "📺", _ => "🎵" };
                var about = string.Join(" · ", new[] { f.Site ?? f.App, string.IsNullOrEmpty(f.From) ? null : T("из") + " «" + Cut(f.From, 40) + "»", f.Time.ToString("d MMM", Fmt.Ru) }.Where(x => !string.IsNullOrEmpty(x)));
                sb.Append($"\n• {icon} <a href=\"{WebUtility.HtmlEncode(SavedLink(f))}\">{H(Cut(f.Line, 70))}</a> <i>{H(about)}</i>");
                var id = Put(f.Title + "\n" + f.Artist);
                rows.Add(mode == "x" ? Row(B("🗑 " + Cut(f.Line, 40), $"n9:svx.{id}|{name}")) : Row(Url("▶ " + Cut(f.Title, 30), SavedLink(f)), B("💻 На ПК", "n9:svp." + id)));
            }
            string At(int pg, string k, string md = "") => $"nav:saved:{pg}:{k}" + (md == "" ? "" : ":" + md);
            if (all.Select(K0).Distinct().Count() > 1)
                rows.Add(new[] { ("", "Всё"), ("Music", "🎵"), ("Clip", "🎬"), ("Video", "📺") }.Where(k => k.Item1 == "" || all.Any(f => K0(f) == k.Item1)).Select(k => B((kind == k.Item1 ? "✅ " : "") + k.Item2, At(0, k.Item1))).ToArray());
            if (pages > 1) rows.Add(Row(page > 0 ? B("◀", At(page - 1, kind, mode)) : null, B($"{page + 1} / {pages}", "noop"), page < pages - 1 ? B("▶", At(page + 1, kind, mode)) : null));
            rows.Add(Row(B(mode == "x" ? "✅ Готово" : "✏️ Изменить", At(page, kind, mode == "x" ? "" : "x")), B("⬅️ Назад", "nav:music")));
            return (sb.ToString(), K(rows.ToArray()));
        }

        async Task<string> SavedTap(string rest)
        {
            if (Need("control") is { } no) return no;
            var parts = (Get(rest[4..]) ?? "").Split('\n');
            var it = parts.Length < 2 ? null : Store.Data.Favorites.ToList().FirstOrDefault(f => (f.Title ?? "") == parts[0] && (f.Artist ?? "") == parts[1]);
            if (it == null) return T("Уже убрано");
            if (rest.StartsWith("svx.", StringComparison.Ordinal)) { await Ui(() => { MediaService.Forget(it); return 0; }); return T("Убрано"); }
            SystemService.OpenWeb(SavedLink(it));
            return "💻 " + T("Открываю на ПК");
        }
    }
}
