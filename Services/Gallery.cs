using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Картинки, которые сделал помощник: лежат рядом с переписками и переживают перезапуск.
    /// Новые рисует бесплатная служба Pollinations: ей уходит только описание картинки.
    /// </summary>
    public static class Gallery
    {
        static string Dir => Path.Combine(Store.Dir, "pictures");
        /// <summary>Больше этого папка не растёт: самые старые картинки уходят.</summary>
        const long Most = 200L << 20;

        public static string Keep(byte[] data)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var name = Guid.NewGuid().ToString("N") + (data.Length > 1 && data[0] == 0x89 ? ".png" : ".jpg"); File.WriteAllBytes(Path.Combine(Dir, name), data);
                long sum = 0; foreach (var f in new DirectoryInfo(Dir).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc)) if ((sum += f.Length) > Most && f.Name != name) f.Delete();
                return name;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("picture keep: " + e.Message); return null; }
        }

        /// <summary>Имя приходит из файла переписки, поэтому путь из него не собираем вслепую.</summary>
        public static byte[] Load(string name)
        {
            if (name == null || !Regex.IsMatch(name, @"^[0-9a-f]{32}\.(png|jpg)$")) return null;
            try { var p = Path.Combine(Dir, name); return File.Exists(p) ? File.ReadAllBytes(p) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>Переписку удалили — её картинки тоже в Корзину.</summary>
        internal static void Drop(ChatDoc d)
        {
            foreach (var n in d.Messages.Where(m => m.Steps != null).SelectMany(m => m.Steps).Select(s => s.Shown).Where(n => Load(n) != null).Distinct().ToList()) if (Trash.Send(Path.Combine(Dir, n)) is { } why) Log.Info("picture delete: " + why);
        }

        // ------------------------------------------------------------------
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 12 << 20 };
        internal static string Server = "https://image.pollinations.ai/prompt/";

        internal static string Address(string what, string shape, int seed)
        {
            what = Regex.Replace(what.Trim(), @"\s+", " "); if (what.Length > 900) what = what[..900];
            var (w, h) = shape switch { "wide" => (1280, 720), "tall" => (720, 1280), _ => (1024, 1024) };
            return Server + Uri.EscapeDataString(what) + $"?width={w}&height={h}&seed={seed}&safe=true&nologo=true&private=true";
        }

        public static async Task<byte[]> Paint(string what, string shape, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(what)) throw new InvalidOperationException("Нет описания картинки");
            for (int go = 0; ; go++)
            {
                using var r = await Http.GetAsync(Address(what, shape, Random.Shared.Next(1, 1_000_000)), ct);
                if (r.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable && go < 2) { await Task.Delay(TimeSpan.FromSeconds(6 + go * 9), ct); continue; }
                if (!r.IsSuccessStatusCode) throw new InvalidOperationException(r.StatusCode == HttpStatusCode.TooManyRequests ? "Бесплатная служба картинок занята, попробуй через минуту" : $"Служба картинок не смогла нарисовать ({(int)r.StatusCode})");
                var b = await r.Content.ReadAsByteArrayAsync(ct);
                return AiAgent.Picture(b) != null ? b : throw new InvalidOperationException("Служба картинок ответила не картинкой");
            }
        }
    }
}
