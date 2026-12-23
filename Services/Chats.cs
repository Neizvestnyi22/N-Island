using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Разговор с помощником. «main» — тот, что виден в островке и Telegram.</summary>
    public sealed class ChatDoc
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
        public string Title { get; set; } = "";
        public DateTime Created { get; set; } = DateTime.Now;
        public DateTime Updated { get; set; } = DateTime.Now;
        public bool Pinned { get; set; }
        /// <summary>Свои для разговора; пусто — как в настройках.</summary>
        public string Provider { get; set; } = "";
        public string Model { get; set; } = "";
        public string Persona { get; set; } = "";
        public string Mode { get; set; } = "";
        /// <summary>Указания помощнику только для этого разговора.</summary>
        public string Rules { get; set; } = "";
        public string Folder { get; set; } = "";
        /// <summary>Не сохраняется на диск.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool Temporary;
        public List<AiMessage> Messages { get; set; } = new();
        [System.Text.Json.Serialization.JsonIgnore] public string Draft = "";
    }

    /// <summary>Папка разговоров со своими указаниями.</summary>
    public sealed class ChatFolder { public string Name { get; set; } = ""; public string Rules { get; set; } = ""; }

    /// <summary>Все разговоры: по файлу на каждый в папке chats.</summary>
    public static partial class Chats
    {
        static readonly object Gate = new();
        static List<ChatDoc> _all;
        static string Dir => Path.Combine(Store.Dir, "chats");
        static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };
        public static event Action Changed;

        public static List<ChatDoc> All
        {
            get
            {
                lock (Gate)
                {
                    if (_all == null)
                    {
                        _all = new();
                        if (Directory.Exists(Dir))
                            foreach (var f in Directory.EnumerateFiles(Dir, "*.json"))
                                try { if (JsonSerializer.Deserialize<ChatDoc>(File.ReadAllText(f), Json) is { Messages.Count: > 0 } d) _all.Add(d); }
                                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Info("chat " + Path.GetFileName(f) + ": " + e.Message); }
                        _all.Insert(0, new ChatDoc { Id = "main", Title = I18n.T("Островок"), Messages = Ai.Chat, Updated = Ai.Chat.LastOrDefault()?.At is { Year: > 2000 } t ? t : DateTime.Now.AddDays(-1) });
                    }
                    var main = _all.First(c => c.Id == "main");
                    main.Messages = Ai.Chat;   // островок мог очистить свой разговор
                    return _all.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated).ToList();
                }
            }
        }

        public static List<ChatFolder> Folders => Store.Data.ChatFolders;
        public static ChatFolder FolderOf(ChatDoc d) => d.Folder == "" ? null : Folders.FirstOrDefault(f => f.Name == d.Folder);
        public static void AddFolder(string name) { if (Folders.All(f => f.Name != name)) { Folders.Add(new ChatFolder { Name = name }); Folders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); Store.SaveData(); } }
        /// <summary>null — убрать папку, разговоры остаются.</summary>
        public static void RenameFolder(ChatFolder f, string name)
        {
            foreach (var d in All.Where(d => d.Folder == f.Name)) { d.Folder = name ?? ""; if (d.Messages.Count > 0) Save(d, touch: false); }
            if (name == null) Folders.Remove(f); else f.Name = name;
            Store.SaveData();
        }
        /// <summary>Что помощнику сказано про этот разговор и его папку.</summary>
        public static string Told(ChatDoc d) => string.Concat(new[] { FolderOf(d)?.Rules, d.Rules }.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => "\n\nУказания человека для этого разговора: " + r.Trim()));

        public static ChatDoc New(bool temporary = false)
        {
            var d = new ChatDoc { Temporary = temporary };
            lock (Gate)
            {
                // пустой разговор уже есть — второй такой же не нужен
                if (!temporary && All.FirstOrDefault(x => x.Id != "main" && !x.Temporary && x.Messages.Count == 0) is { } blank) return blank;
                _all.RemoveAll(x => x.Temporary && x.Messages.Count == 0);
                _all.Add(d);
            }
            return d;
        }

        public static void Save(ChatDoc d, bool touch = true)
        {
            if (touch) d.Updated = DateTime.Now;
            if (d.Title == "" && d.Messages.FirstOrDefault(m => m.Role == "user") is { } first) d.Title = Name(first.Text);
            if (d.Id == "main") { if (Store.Settings.AiKeepChat) Store.SaveData(); }
            else if (!d.Temporary && Store.Settings.AiKeepChat && d.Messages.Count > 0)
            {
                Directory.CreateDirectory(Dir);
                var path = Path.Combine(Dir, d.Id + ".json");
                string json;
                lock (d.Messages) json = JsonSerializer.Serialize(d, Json);
                lock (Gate) { File.WriteAllText(path + ".tmp", json); File.Move(path + ".tmp", path, true); }
            }
            Changed?.Invoke();
        }

        /// <summary>Первые слова вопроса — название разговора.</summary>
        internal static string Name(string text)
        {
            text = Regex.Replace(Regex.Replace(text ?? "", @"```.*?```", " ", RegexOptions.Singleline), @"\s+", " ").Trim(' ', '#', '*', '>', '-');
            if (text.Length <= 42) return text == "" ? I18n.T("Разговор") : text;
            int cut = text.LastIndexOf(' ', 42);
            return text[..(cut > 20 ? cut : 42)] + "…";
        }

        /// <summary>В корзину Windows: случайно удалённый разговор можно вернуть.</summary>
        public static void Delete(ChatDoc d)
        {
            if (d.Id == "main") { Ai.ClearChat(); return; }
            lock (Gate) _all.Remove(d);
            var path = Path.Combine(Dir, d.Id + ".json");
            if (File.Exists(path) && Trash.Send(path) is { } why) Log.Info("chat delete: " + why);
            Gallery.Drop(d);
            Changed?.Invoke();
        }

        /// <summary>Новый разговор с тем же началом — чтобы попробовать другой путь.</summary>
        public static ChatDoc Branch(ChatDoc d, int upTo)
        {
            var b = New(d.Temporary);
            b.Title = Name(d.Title) + " · " + I18n.T("ветка");
            (b.Provider, b.Model, b.Persona, b.Mode, b.Rules, b.Folder) = (d.Provider, d.Model, d.Persona, d.Mode, d.Rules, d.Folder);
            lock (d.Messages) b.Messages.AddRange(d.Messages.Take(upTo));
            Save(b);
            return b;
        }

        public sealed record Hit(ChatDoc Chat, int Index, string Text, float Score);

        public static List<Hit> Search(string query)
        {
            var rows = new List<(ChatDoc D, int I, string T)>();
            foreach (var d in All) lock (d.Messages) for (int i = 0; i < d.Messages.Count; i++) rows.Add((d, i, d.Messages[i].Text ?? ""));
            var score = Rust.Seek(query, rows.Select(r => r.T.Length > 4000 ? r.T[..4000] : r.T).ToList());
            var words = Regex.Matches(query, @"\w{3,}").Select(m => m.Value[..Math.Min(5, m.Length)]).ToList();
            return rows.Select((r, i) => new Hit(r.D, r.I, Piece(r.T, words), score[i])).Where(h => h.Score > 0.55f).OrderByDescending(h => h.Score).ThenByDescending(h => h.Chat.Updated).Take(60).ToList();
        }
        static string Piece(string t, List<string> words)
        {
            int at = words.Select(w => t.IndexOf(w, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
            int from = Math.Max(0, at - 50);
            return (from > 0 ? "…" : "") + Regex.Replace(t.Substring(from, Math.Min(180, t.Length - from)), @"\s+", " ").Trim() + (from + 180 < t.Length ? "…" : "");
        }

        /// <summary>Разговор одним файлом: Markdown или веб-страница.</summary>
        public static string Export(ChatDoc d, bool html)
        {
            var sb = new StringBuilder();
            if (!html)
            {
                sb.Append("# ").Append(d.Title).Append("\n\n");
                foreach (var m in d.Messages) sb.Append("## ").Append(I18n.T(m.Role == "user" ? "Вы" : "Помощник")).Append(m.At.Year > 2000 ? m.At.ToString("  ·  dd.MM.yyyy HH:mm") : "").Append("\n\n").Append(m.Text).Append("\n\n");
                return sb.ToString();
            }
            sb.Append("<!doctype html><html><head><meta charset=utf-8><meta name=viewport content=\"width=device-width\"><title>").Append(E(Name(d.Title))).Append("</title><style>")
              .Append(":root{color-scheme:light dark}body{font:16px/1.6 system-ui,sans-serif;max-width:760px;margin:40px auto;padding:0 20px}h1{font-size:26px}h2{font-size:21px}h3{font-size:18px}.u{margin:32px 0 12px auto;width:fit-content;max-width:85%;padding:10px 16px;border-radius:18px;background:light-dark(#eee,#2b2b2e)}.u p{margin:0}")
              .Append("pre{padding:14px 16px;border-radius:12px;overflow:auto;background:light-dark(#f4f4f5,#1d1d20)}code{font:14px/1.5 ui-monospace,Consolas,monospace}table{border-collapse:collapse;display:block;overflow:auto}td,th{padding:7px 12px;border:1px solid light-dark(#ddd,#3a3a3e)}blockquote{margin:12px 0;padding:0 16px;border-left:3px solid light-dark(#ccc,#55555a)}hr{border:0;border-top:1px solid light-dark(#ddd,#3a3a3e)}.m{font-size:12px;opacity:.6}</style></head><body><h1>")
              .Append(E(Name(d.Title))).Append("</h1>");
            foreach (var m in d.Messages)
                sb.Append(m.Role == "user" ? "<div class=u>" : "<div>").Append(m.Role == "user" ? "<p>" + E(m.Text ?? "").Replace("\n", "<br>") + "</p>" : Html(m.Text)).Append(m.Role != "user" && !string.IsNullOrEmpty(m.Model) ? "<p class=m>" + E(m.Model) + "</p>" : "").Append("</div>");
            sb.Append("</body></html>");
            return sb.ToString();
        }
    }
}
