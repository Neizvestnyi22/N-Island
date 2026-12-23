using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Модели без зрения. Видит ли модель картинки, решаем до запроса: многие серверы картинку молча выбрасывают, а модель потом
    /// придумывает, что на ней. Слепой вместо картинки даём текст с неё, а экран — списком кнопок с номерами, без координат.
    /// </summary>
    public static partial class Ai
    {
        /// <summary>Отвечает сейчас модель, которая видит снимки: от этого зависит, верить ли её координатам.</summary>
        internal static volatile bool Seeing = true;

        const string SeesName = @"(^|[-_./:])(vl|vision|omni|multimodal|mm)([-_./:0-9]|$)|vl-|-vl|pixtral|llava|moondream|bakllava|minicpm-v|internvl|qvq|janus|gemini|claude|gpt-4o|chatgpt|gpt-4\.1|gpt-4-turbo|gpt-[5-9]|(^|/)o[1345]($|-(?!mini))|o4-mini|gemma-?3n?(?![-:.]?(1b|270m))|gemma-?4|llama-?4|mistral-(small|medium|large)-?(3\.[1-9]|4|latest|2[5-9])|ministral-?3|glm-[45](\.\d)?v|kimi-(vl|k2\.[5-9])|qwen-?3\.[5-9]|phi-?[34](\.\d)?-(vision|multimodal)|grok-[4-9]|smolvlm|nova-(lite|pro|premier)|step-?3";
        const string BlindName = @"deepseek|gpt-oss|gpt-3\.5|o[13]-mini|codex-mini|llama-?[23]|codellama|mixtral|mistral-(7b|nemo|tiny)|codestral|devstral-?(small|medium)?-?(1|2|25)|magistral|qwen|qwq|glm-?[2-5]|kimi|moonshot|phi-?[1-4]|command|aya|granite|minimax|abab|hermes|gemma|smollm|tinyllama|starcoder|starling|solar|yi-|falcon|jamba|olmo|nemotron|sonar|zephyr|vicuna|wizard|dolphin|openchat|ernie|hunyuan|spark|lfm|longcat|ling-|ring-";

        static string EyesFile => Path.Combine(Store.Dir, "ai-eyes.txt");
        static Dictionary<string, bool> _eyes;
        static int _asked;

        /// <summary>Видит ли модель: слово пользователя и опыт → открытый каталог → имя. null — неизвестно, попробуем.</summary>
        internal static bool? Eyes(AiProvider p, string model)
        {
            var id = p.Key + "|" + model;
            foreach (var x in (S.AiSight ?? "").Split('\n')) if (x.Length > 1 && x.AsSpan(1).SequenceEqual(id)) return x[0] == '+';
            if (p.Kind == "agent" || p.Key == "own") return false;
            var name = Regex.Replace(model.ToLowerInvariant(), @"^.*/|:(free|latest|cloud|nitro)$", "");
            _eyes ??= ReadEyes();
            if (_eyes.TryGetValue(name, out var known)) return known;
            if (Regex.IsMatch(name, SeesName)) return true;
            if (Regex.IsMatch(name, BlindName)) return false;
            // каталог помогает с незнакомыми именами; скачивается один раз, без сведений о пользователе
            if (_eyes.Count == 0 && !Local(p) && Interlocked.Exchange(ref _asked, 1) == 0) _ = Task.Run(() => RefreshPrices(true));
            return null;
        }

        static Dictionary<string, bool> ReadEyes()
        {
            var res = new Dictionary<string, bool>();
            try { if (File.Exists(EyesFile)) foreach (var l in File.ReadLines(EyesFile)) if (l.Length > 1) res[l[1..]] = l[0] == '+'; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("ai eyes: " + e.Message); }
            return res;
        }

        /// <summary>Из каталога моделей: кто принимает картинки. У разных магазинов данные расходятся — верим большинству.</summary>
        static void SaveEyes(JsonElement root)
        {
            var votes = new Dictionary<string, int>();
            foreach (var shop in root.EnumerateObject())
                if (shop.Value.TryGetProperty("models", out var models))
                    foreach (var m in models.EnumerateObject())
                        if (m.Value.ValueKind == JsonValueKind.Object && m.Value.TryGetProperty("modalities", out var mo) && mo.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Array)
                        {
                            var name = Regex.Replace(m.Name.ToLowerInvariant(), @"^.*/|:(free|latest|cloud|nitro)$", "");
                            votes[name] = votes.GetValueOrDefault(name) + (input.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() is "image") ? 1 : -1);
                        }
            if (votes.Count < 20) return;
            File.WriteAllLines(EyesFile, votes.Where(v => v.Value != 0).Select(v => (v.Value > 0 ? "+" : "-") + v.Key));
            _eyes = null;
        }

        /// <summary>Запомнить, видит ли модель: проверили или сказал человек; null — забыть.</summary>
        internal static void Sight(AiProvider p, string model, bool? sees)
        {
            var id = p.Key + "|" + model;
            Ui(() => S.AiSight = string.Join("\n", (S.AiSight ?? "").Split('\n').Where(x => x.Length > 1 && x[1..] != id).TakeLast(60).Concat(sees is { } v ? new[] { (v ? "+" : "-") + id } : Array.Empty<string>())));
            if (sees != false) Cant.TryRemove(Feature(p, model, "image"), out _);
        }

        // ------------------------------------------------------------------
        //  Вместо картинки
        // ------------------------------------------------------------------

        /// <summary>То же для модели без зрения: картинки людей — словами, у инструментов экрана нет координат.</summary>
        static async Task<(IReadOnlyList<AiMsg>, IReadOnlyList<AiTool>)> Blind(IReadOnlyList<AiMsg> msgs, IReadOnlyList<AiTool> tools, CancellationToken ct) => (await Worded(msgs, ct), tools?.Select(NoPlaces).ToList());

        static AiTool NoPlaces(AiTool t)
        {
            if (t.Name is not ("screen_click" or "screen_draw" or "screen_look") || t.Schema?["properties"] is not JsonObject) return t;
            var s = (JsonObject)t.Schema.DeepClone();
            foreach (var k in new[] { "x", "y", "w", "h", "picture" }) ((JsonObject)s["properties"]).Remove(k);
            return t with { Schema = s };
        }

        static async Task<IReadOnlyList<AiMsg>> Worded(IReadOnlyList<AiMsg> msgs, CancellationToken ct)
        {
            bool Need(AiMsg m) => m.Role == "user" && m.Parts?.Any(x => x.Kind == "image" && x.Data != null) == true;
            if (!msgs.Any(Need)) return msgs;
            var res = new List<AiMsg>();
            foreach (var m in msgs)
            {
                if (!Need(m)) { res.Add(m); continue; }
                var parts = new List<AiPart>();
                foreach (var x in m.Parts) parts.Add(x.Kind == "image" && x.Data != null ? x with { Note = await InWords(x, ct) } : x);
                res.Add(new AiMsg(m.Role, m.Text) { Parts = parts, Service = m.Service, Failed = m.Failed, CallId = m.CallId, Tool = m.Tool });
            }
            return res;
        }

        /// <summary>Что человек или проверка сказали об этой модели; null — решаем сами.</summary>
        internal static bool? Told(AiProvider p) { var id = p.Key + "|" + Model(p); foreach (var x in (S.AiSight ?? "").Split('\n')) if (x.Length > 1 && x[1..] == id) return x[0] == '+'; return null; }

        static readonly ConcurrentDictionary<string, string> Spoken = new();
        static async Task<string> InWords(AiPart x, CancellationToken ct)
        {
            var eyes = S.AiEyes is { Length: > 0 } k && Find(k) is { } e && Ready(e, out _) && Eyes(e, Model(e)) != false ? e : null;
            var id = (eyes?.Key ?? "") + Convert.ToHexString(SHA256.HashData(x.Data)); if (Spoken.TryGetValue(id, out var was)) return was;
            string text = null;
            if (eyes != null)
                try
                {
                    var ans = await OpenEyes(eyes, x, ct);
                    if (!string.IsNullOrWhiteSpace(ans)) text = $"(Картинка{(x.Name == null ? "" : " «" + x.Name + "»")}. Ты её не видишь, её описала другая модель:\n{ans.Trim()}\n)";
                }
                catch (Exception err) when (!ct.IsCancellationRequested) { Log.Info("ai eyes: " + err.Message); }
            text ??= await Task.Run(() => ReadPicture(x), ct) is { } read && !read.EndsWith(Unread) ? read : string.IsNullOrEmpty(x.Note) ? "(картинка" + Unread : x.Note;
            if (Spoken.Count > 40) Spoken.Clear();
            return Spoken[id] = text;
        }

        static async Task<string> OpenEyes(AiProvider p, AiPart x, CancellationToken ct)
        {
            bool was = Seeing;
            try
            {
                return (await Turn(p, Model(p), new List<AiMsg> { new("user", "Опиши картинку для того, кто её не видит: что это, что где расположено, весь текст дословно, цифры, цвета, состояние. Только то, что видно, без догадок.") { Parts = new() { x } } }, "Ты описываешь картинки точно и кратко.", null, null, null, ct)).Text;
            }
            finally { Seeing = was; }
        }

        const string Unread = ": ты её не видишь, и прочитать её не вышло)";
        /// <summary>Картинка словами без интернета: размер, на что похожа, главные цвета и весь текст по местам.</summary>
        internal static string ReadPicture(AiPart x)
        {
            var sb = new StringBuilder("(Картинка").Append(x.Name == null ? "" : " «" + x.Name + "»");
            try
            {
                using var src = new Bitmap(new MemoryStream(x.Data));
                sb.Append($", {src.Width}×{src.Height}. Ты картинок не видишь; вот что удалось прочитать на ПК. Чего здесь нет — не придумывай, так и скажи.");
                sb.Append("\nЦвета: ").Append(Colors(src)).Append('.');
                var lines = Services.Sight.Read(src).OrderBy(l => l.Box.Y / Math.Max(12, src.Height / 60)).ThenBy(l => l.Box.X).ToList();
                if (lines.Count == 0) sb.Append("\nТекста на картинке нет.");
                else
                {
                    sb.Append("\nТекст:");
                    string at = null; int n = 0;
                    foreach (var (t, b) in lines)
                    {
                        double cx = (b.X + b.Width / 2.0) / src.Width, cy = (b.Y + b.Height / 2.0) / src.Height;
                        var here = (cy < 0.33 ? "вверху" : cy > 0.67 ? "внизу" : "посередине") + (cx < 0.33 ? " слева" : cx > 0.67 ? " справа" : "");
                        if (here != at) sb.Append("\n[").Append(at = here).Append("] "); else sb.Append(" | ");
                        sb.Append(t); if ((n += t.Length) > 6000) { sb.Append(" …"); break; }
                    }
                }
            }
            catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException or InvalidOperationException) { Log.Info("ai picture: " + e.Message); return "(картинка" + Unread; }
            return sb.Append(')').ToString();
        }

        static string Colors(Bitmap src)
        {
            using var tiny = new Bitmap(src, 24, 24); var count = new Dictionary<string, int>();
            for (int y = 0; y < 24; y++) for (int i = 0; i < 24; i++)
                {
                    var c = tiny.GetPixel(i, y); float h = c.GetHue(), v = Math.Max(c.R, Math.Max(c.G, c.B)) / 255f, s = v == 0 ? 0 : 1 - Math.Min(c.R, Math.Min(c.G, c.B)) / 255f / v;
                    var n = v < 0.18 ? "чёрный" : s < 0.14 ? v > 0.85 ? "белый" : v > 0.45 ? "серый" : "тёмно-серый" : h < 15 || h >= 345 ? "красный" : h < 42 ? v < 0.6 ? "коричневый" : "оранжевый" : h < 68 ? "жёлтый" : h < 165 ? "зелёный" : h < 200 ? "бирюзовый" : h < 255 ? "синий" : h < 290 ? "фиолетовый" : "розовый";
                    count[n] = count.GetValueOrDefault(n) + 1;
                }
            return string.Join(", ", count.OrderByDescending(c => c.Value).Take(4).Where(c => c.Value > 17).Select(c => $"{c.Key} {c.Value * 100 / 576}%"));
        }
    }
}
