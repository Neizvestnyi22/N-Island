using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NIsland.Core;

namespace NIsland.Services
{
    static partial class AiAgent
    {
        const string LinuxRules = "\n\nУ тебя есть свой отдельный компьютер с Linux (Alpine, Python 3, numpy, pillow, matplotlib): linux_run. Делай там расчёты, обработку данных, код, графики и картинки — это безопасно и не трогает компьютер человека. " +
            "Он один и тот же весь разговор: файлы и программы остаются. Он небыстрый — тяжёлое считай экономно. Нужной программы нет — apk add или pip install. Файл человека туда — linux_put, готовый файл человеку — linux_get, картинку показать — linux_show.";

        /// <summary>Сколько вывода отдать модели: начало важно для ошибок сборки, конец — для итога.</summary>
        static string Short(string s, int most) => s.Length <= most ? s : s[..(most / 3)] + $"\n… пропущено {s.Length - most} знаков …\n" + s[^(most * 2 / 3)..];

        static void InitLinux()
        {
            Add("linux", "linux_run", "Команда в Linux", "Выполняет сценарий оболочки в отдельном компьютере с Linux. Файлов человека там нет. Текущая папка сохраняется между вызовами.", 0,
                P(("script", "string", "команды sh; Python — через python3 - <<'E' … E", true), ("seconds", "integer", "сколько ждать, по умолчанию 120", false)),
                async a =>
                {
                    var live = Live.Value;
                    var (code, text) = await Linux.Run(Str(a, "script"), (int)Num(a, "seconds", 120), live, Asking.Token);
                    text = text.TrimEnd();
                    return Data + (text == "" ? code == 0 ? "Готово, вывода нет." : "" : Short(text, 12_000)) + (code == 0 ? "" : $"\n[код {code}]");
                });
            Add("linux", "linux_write", "Файл в Linux", "Создаёт или заменяет файл внутри компьютера с Linux.", 0, P(("path", "string", "путь внутри Linux", true), ("text", "string", "содержимое", true)),
                async a => { await Linux.Put(Str(a, "path"), new MemoryStream(Encoding.UTF8.GetBytes(Str(a, "text"))), Asking.Token); return "Записано: " + Linux.Full(Str(a, "path")); });
            Add("linux", "linux_read", "Чтение в Linux", "Читает текстовый файл внутри компьютера с Linux.", 0, P(("path", "string", "путь внутри Linux", true)),
                async a => { var m = new MemoryStream(); await Linux.Get(Str(a, "path"), m, 2 << 20, Asking.Token); return Data + Short(Encoding.UTF8.GetString(m.ToArray()), 20_000); });
            Add("linux", "linux_show", "Картинка из Linux", "Показывает человеку и тебе картинку (png, jpg) из компьютера с Linux.", 0, P(("path", "string", "путь внутри Linux", true)),
                async a =>
                {
                    var m = new MemoryStream();
                    await Linux.Get(Str(a, "path"), m, 8 << 20, Asking.Token);
                    var b = m.ToArray();
                    var mime = Picture(b) ?? throw new InvalidOperationException("Это не картинка png или jpg");
                    return new AiRich("Картинка показана человеку.", new AiPart("image", mime, b, null, Path.GetFileName(Str(a, "path"))));
                });
            Add("linux", "linux_put", "Файл человека — в Linux", "Копирует файл с компьютера человека внутрь Linux.", 1, P(("from", "string", "полный путь на компьютере человека", true), ("to", "string", "куда внутри Linux, по умолчанию текущая папка", false)),
                async a =>
                {
                    var from = Full(Str(a, "from"));
                    if (Secret(from)) throw new InvalidOperationException("Этот файл личный, копировать его нельзя");
                    var info = new FileInfo(from);
                    if (!info.Exists) throw new InvalidOperationException("Нет такого файла");
                    if (info.Length > 256 << 20) throw new InvalidOperationException("Файл больше 256 МБ");
                    var to = Str(a, "to") is { Length: > 0 } t ? t.EndsWith('/') ? t + info.Name : t : info.Name;
                    using var f = info.OpenRead();
                    await Linux.Put(to, f, Asking.Token);
                    return "Скопировано: " + Linux.Full(to);
                }, a => Private(Str(a, "from")) ? 2 : 1);
            Add("linux", "linux_get", "Файл из Linux — человеку", "Сохраняет файл из Linux в папку «Загрузки» человека. Программы и сценарии не передаёт.", 1, P(("path", "string", "путь внутри Linux", true)),
                async a => "Сохранено: " + await Keep(Str(a, "path"), Asking.Token));
        }

        /// <summary>То, что Windows запускает двойным щелчком: такое из Linux не выносим.</summary>
        static readonly Regex Runs = new(@"\.(exe|dll|com|scr|pif|bat|cmd|ps1|psm1|vbs|vbe|js|jse|wsf|wsh|hta|msi|msp|msix|appx|reg|lnk|url|jar|cpl|inf|sys|scf|chm|iso|img|vhdx?|application|gadget|settingcontent-ms|library-ms|search-ms|xll|xlam|docm|xlsm|pptm)$", RegexOptions.IgnoreCase);

        internal static async Task<string> Keep(string path, System.Threading.CancellationToken ct)
        {
            var name = Regex.Replace(path.TrimEnd('/').Split('/')[^1], "[<>:\"/\\\\|?*\\x00-\\x1F]", "_").Trim(' ', '.');
            if (name == "" || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) name = "file_" + name;
            if (Runs.IsMatch(name)) throw new InvalidOperationException("Программы и сценарии из Linux на компьютер не переношу — только документы, картинки, данные и архивы");
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(dir);
            var to = Path.Combine(dir, name);
            for (int i = 2; File.Exists(to); i++) to = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
            try
            {
                using (var f = new FileStream(to, FileMode.CreateNew)) await Linux.Get(path, f, 512L << 20, ct);
                // пометка «из интернета»: Windows отнесётся к файлу осторожно
                File.WriteAllText(to + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            }
            catch { File.Delete(to); throw; }
            return to;
        }

        internal static string Picture(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' ? "image/png" : b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 ? "image/jpeg" : null;
    }
}
