using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NIsland.Core
{
    /// <summary>
    /// Разбор того, что человек вписал в поле: понятное приводится к единому виду, непонятное возвращает причину.
    /// Без окон и настроек — всё проверяется самопроверкой «fields».
    /// </summary>
    public static class Fields
    {


        /// <summary>Цвет: «ff6b35», «#F63», «#80FF6B35» → «#FF6B35».</summary>
        public static (string Value, string Error) Hex(string s)
        {
            s = (s ?? "").Trim().TrimStart('#');
            if (!Regex.IsMatch(s, "^([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")) return (null, "Нужен цвет в формате #RRGGBB, например #FF6B35");
            if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
            return ("#" + s.ToUpperInvariant(), null);
        }

        /// <summary>Время: «7:30», «07.30», «7» → «07:30»; пусто — выключено.</summary>
        public static (string Value, string Error) Time(string s)
        {
            s = (s ?? "").Trim();
            if (s == "") return ("", null);
            var m = Regex.Match(s, @"^(\d{1,2})(?:\s*[:.\-]\s*(\d{2}))?$");
            if (!m.Success || int.Parse(m.Groups[1].Value) > 23 || m.Groups[2].Success && int.Parse(m.Groups[2].Value) > 59) return (null, "Нужно время, например 21:30");
            return ($"{int.Parse(m.Groups[1].Value):00}:{(m.Groups[2].Success ? m.Groups[2].Value : "00")}", null);
        }

        /// <summary>«7:30|Подъём; 13:00 обед» → «07:30|Подъём;13:00|обед».</summary>
        public static (string Value, string Error) Alarms(string s)
        {
            var list = new List<string>();
            foreach (var part in (s ?? "").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var m = Regex.Match(part, @"^(\d{1,2}[:.]\d{2})(?:\s*\|\s*|\s+|$)(.*)$");
                var time = m.Success ? Time(m.Groups[1].Value).Value : null;
                if (time == null) return (null, "Не понял будильник: " + part);
                var name = m.Groups[2].Value.Replace('|', '/').Trim();
                list.Add(time + "|" + (name == "" ? "Будильник" : name));
            }
            return (string.Join(";", list.Distinct()), null);
        }

        /// <summary>Имена процессов через запятую: «Chrome.exe; steam» → «Chrome, steam» — Windows отдаёт их без «.exe».</summary>
        public static (string Value, string Error) Processes(string s) =>
            (string.Join(", ", (s ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Bare).Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase)), null);

        static string Bare(string s)
        {
            s = s.Trim().Trim('"').Trim();
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4].Trim() : s;
        }

        /// <summary>«chrome.exe = 120, steam=60» → «chrome=120;steam=60».</summary>
        public static (string Value, string Error) Limits(string s)
        {
            var list = new List<string>();
            foreach (var part in (s ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = part.Split(new[] { '=', ':' }, 2);
                var name = Bare(kv[0]);
                if (kv.Length != 2 || name == "" || !int.TryParse(kv[1].Trim(), out var min) || min is < 1 or > 1440) return (null, "Не понял лимит: " + part);
                list.Add(name + "=" + min);
            }
            return (string.Join(";", list), null);
        }

        /// <summary>Номер порта; меньше 1024 Windows держит для себя.</summary>
        public static (string Value, string Error) Port(string s) =>
            int.TryParse((s ?? "").Trim(), out var n) && n is >= 1024 and <= 65535 ? (n.ToString(), null) : (null, "Порт — число от 1024 до 65535");

        public static (string Value, string Error) Country(string s)
        {
            s = (s ?? "").Trim().ToUpperInvariant();
            return s == "" || Regex.IsMatch(s, "^[A-Z]{2}$") ? (s, null) : (null, "Нужен код страны из двух букв: UA, PL, DE");
        }

        /// <summary>Адрес сайта или ленты: без «https://» — дописываем.</summary>
        public static (string Value, string Error) Url(string s)
        {
            s = (s ?? "").Trim();
            if (s == "") return ("", null);
            if (!s.Contains("://")) s = "https://" + s;
            return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Contains('.') ? (s, null) : (null, "Нужен адрес вида https://example.com/rss");
        }

        /// <summary>«Europe/Kyiv|Київ; Asia/Tokyo» — пояса, которые знает Windows.</summary>
        public static (string Value, string Error) Zones(string s)
        {
            var list = new List<string>();
            foreach (var part in (s ?? "").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = part.Split('|', 2, StringSplitOptions.TrimEntries);
                if (!TimeZoneInfo.TryFindSystemTimeZoneById(kv[0], out _)) return (null, "Нет такого часового пояса: " + kv[0]);
                list.Add(kv.Length > 1 && kv[1] != "" ? kv[0] + "|" + kv[1] : kv[0]);
            }
            return (string.Join(";", list), null);
        }

        public static (string Value, string Error) Folder(string s)
        {
            s = Environment.ExpandEnvironmentVariables((s ?? "").Trim().Trim('"').Trim());
            return s == "" || Directory.Exists(s) ? (s, null) : (null, "Такой папки нет: " + s);
        }

        // расширения файлов, которые выглядят как адрес сайта: «node.js», «отчёт.docx»
        static readonly HashSet<string> NotSites = new(StringComparer.OrdinalIgnoreCase)
        { "exe", "js", "ts", "cs", "py", "cpp", "txt", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "pdf", "jpg", "jpeg", "png", "gif", "mp3", "mp4", "mkv", "rar", "7z", "json", "xml", "html", "css", "dll", "bat", "ini", "log", "msi", "iso", "torrent" };

        /// <summary>Адрес, если вписан адрес: «ya.ru», «localhost:3000», «192.168.0.1», «https://…». Иначе null — это поисковый запрос.</summary>
        public static string Web(string s)
        {
            s = (s ?? "").Trim();
            if (s == "" || s.Any(char.IsWhiteSpace)) return null;
            var full = Regex.Match(s, @"^https?://(.+)$", RegexOptions.IgnoreCase);
            if (full.Success) return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Host != "" ? s : null;
            var m = Regex.Match(s, @"^((?:[\p{L}\d](?:[\p{L}\d\-_]*[\p{L}\d])?\.)+(\p{L}[\p{L}\d\-]*\p{L}|xn--[a-z\d\-]+)|localhost|\d{1,3}(?:\.\d{1,3}){3})(:\d{1,5})?([/?#]\S*)?$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var host = m.Groups[1].Value;
            if (char.IsDigit(host[^1]) && !host.StartsWith("xn--")) return System.Net.IPAddress.TryParse(host, out _) ? "http://" + s : null;
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return "http://" + s;
            if (NotSites.Contains(m.Groups[2].Value) && !m.Groups[3].Success && !m.Groups[4].Success) return null;
            return "https://" + s;
        }
    }
}
