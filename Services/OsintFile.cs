using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Проверка файла изнутри: настоящий тип, макросы и подгружаемые шаблоны Office, скрипты и вложения PDF, куда ведёт ярлык, что лежит в архиве.</summary>
    public static partial class Osint
    {
        /// <summary>Формат по первым байтам. Ext — расширения, под которыми он бывает по-настоящему.</summary>
        record Format(string Hex, int At, string Type, string Ext);

        static readonly Format[] Formats =
        {
            new("4D5A", 0, "программа Windows (EXE/DLL)", "exe dll sys scr com cpl ocx efi pyd mui ax drv node tlb acm bpl xll winmd fon rll tsp msstyles vst3 vst aex ime mun olb flt asi 8bf lv2 tmp bin"),
            new("25504446", 0, "PDF-документ", "pdf ai"),
            new("504B0304", 0, "ZIP-архив", "zip docx docm dotx dotm xlsx xlsm xlsb xltx xltm xlam pptx pptm ppsx ppsm potx potm vsdx apk apks xapk aab aar jar war ear odt ods odp odg ott epub xpi vsix nupkg snupkg 3mf cbz whl ipa kmz msix appx msixbundle appxbundle sketch pages numbers key mcpack mcworld mcaddon mctemplate mrpack ora kra pbix usdz love pk3 vpk ggb sb3 xmind drawio pptxs wgt oxps xps"),
            new("52617221", 0, "RAR-архив", "rar cbr rev"),
            new("377ABCAF", 0, "7-Zip-архив", "7z cb7"),
            new("FFD8FF", 0, "картинка JPEG", "jpg jpeg jfif jpe thm mpo"),
            new("89504E47", 0, "картинка PNG", "png apng"),
            new("47494638", 0, "картинка GIF", "gif"),
            new("38425053", 0, "документ Photoshop", "psd psb"),
            new("49492A00", 0, "картинка TIFF или RAW", "tif tiff dng cr2 nef arw srw pef rw2 orf nrw"),
            new("4D4D002A", 0, "картинка TIFF или RAW", "tif tiff dng nef pef"),
            new("494433", 0, "аудио MP3", "mp3 aac flac tta"),
            new("664C6143", 0, "аудио FLAC", "flac"),
            new("4F676753", 0, "аудио/видео OGG", "ogg oga ogv opus spx ogx"),
            new("1A45DFA3", 0, "видео MKV/WebM", "mkv webm mka mks weba"),
            new("66747970", 4, "видео/аудио MP4", "mp4 m4a m4b m4r m4p m4v mov qt heic heif hif avif cr3 3gp 3g2 f4v f4a mp4v"),
            new("D0CF11E0", 0, "старый документ Office (DOC/XLS) или установщик MSI", "doc dot xls xlt xla ppt pps pot msi msp mst msg vsd vst pub db suo wps mpp oft adp max hwp"),
            new("7F454C46", 0, "программа Linux (ELF)", "so elf o ko appimage bin run axf"),
            new("4C00000001140200", 0, "ярлык Windows", "lnk"),
            new("1F8B", 0, "архив GZIP", "gz tgz svgz emz wmz gzip unitypackage als adg vgz cpgz apkg blend"),
            new("FD377A585A00", 0, "архив XZ", "xz txz"),
            new("4D534346", 0, "архив CAB", "cab msu snu"),
            new("52494646", 0, "звук, видео или картинка (RIFF)", "wav avi webp ani cdr wem rmi amv sf2"),
            new("7B5C727466", 0, "документ RTF", "rtf doc"),
            new("53514C69746520666F726D6174203300", 0, "база SQLite", "db sqlite sqlite3 db3 s3db sl3 gpkg mbtiles anki2"),
            new("49545346", 0, "справка Windows (CHM)", "chm chw"),
            new("00000100", 0, "значок ICO", "ico"),
        };

        // то, что Windows запускает двойным щелчком (или само тянет программу из интернета)
        static readonly HashSet<string> Dangerous = new(("exe scr com bat cmd pif vbs vbe js jse wsf wsh ps1 psm1 hta msi msp lnk cpl jar dll reg iso img vhd vhdx msc chm xll " +
                                                         "appinstaller msix appx msixbundle appxbundle scf url library-ms search-ms settingcontent-ms inf gadget application").Split(' '));

        static readonly HashSet<string> Harmless = new("pdf doc docx xls xlsx ppt pptx jpg jpeg png gif txt mp4 mp3 zip rar csv rtf html webp mov avi".Split(' '));

        static FileStream OpenShared(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        static Format Detect(byte[] head, int size) => Formats.FirstOrDefault(f =>
        {
            int n = f.Hex.Length / 2;
            if (size < f.At + n) return false;
            for (int i = 0; i < n; i++) if (head[f.At + i] != Convert.ToByte(f.Hex.Substring(i * 2, 2), 16)) return false;
            return true;
        });

        /// <summary>Настоящий тип против расширения. Возвращает формат, чтобы дальше заглянуть внутрь.</summary>
        static Format CheckType(string path, string ext, List<(string, string)> items, List<(bool, string)> sig)
        {
            var head = new byte[4096];
            int size;
            using (var fs = OpenShared(path)) size = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (size == 0) { items.Add(("Что внутри на самом деле", "ничего — файл пустой")); return null; }
            var real = Detect(head, size);
            var text = Encoding.Latin1.GetString(head, 0, size);
            // у PDF перед заголовком бывает мусор — стандарт разрешает до килобайта
            if (real == null && text.AsSpan(0, Math.Min(size, 1024)).Contains("%PDF-", StringComparison.Ordinal)) real = Formats.First(f => f.Type.StartsWith("PDF"));
            bool web = real == null && Regex.IsMatch(text, @"^[\s\xEF\xBB\xBF]*(<!doctype html|<html|<head|<script|<body)", RegexOptions.IgnoreCase);
            string type = real != null ? I18n.T(real.Type) : web ? I18n.T("веб-страница") : ext is "mp3" && head[0] == 0xFF && (head[1] & 0xE0) == 0xE0 ? I18n.T("аудио MP3") : I18n.T("текст или редкий формат");
            if (real?.Type == "ZIP-архив" && ZipKind(path) is { } kind) type = I18n.T(kind);
            items.Add(("Что внутри на самом деле", type));

            if (real != null)
            {
                if (real.Ext.Split(' ').Contains(ext) || ext == "" && !real.Type.StartsWith("программа Windows")) sig.Add((false, "Расширение совпадает с содержимым"));
                else if (real.Type.StartsWith("программа Windows")) sig.Add((true, $"Внутри — программа, а расширение «.{ext}». Так маскируют вирусы под документы и картинки. Не запускай!"));
                else if (real.Type == "ZIP-архив" && !Harmless.Contains(ext)) { }   // в ZIP упаковано множество редких форматов — это не обман
                else sig.Add((true, $"Расширение «.{ext}» не совпадает с содержимым ({type}) — файл переименован."));
            }
            else if (web && Harmless.Contains(ext) && ext != "html" && ext != "txt")
                sig.Add((true, $"Под видом «.{ext}» — веб-страница. Обычно это ошибка скачивания, но так прячут и поддельные страницы входа."));
            else if (ext is "pdf" or "jpg" or "jpeg" or "png" or "gif" or "docx" or "xlsx" or "pptx" or "zip" or "rar" or "7z" or "exe" or "msi")
                sig.Add((true, $"Содержимое не похоже на «.{ext}»: файл повреждён или это что-то другое."));
            return real;
        }

        static string ZipKind(string path)
        {
            try
            {
                using var fs = OpenShared(path);
                using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
                var names = zip.Entries.Take(5000).Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                bool Has(string start) => names.Any(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase));
                return names.Contains("[Content_Types].xml") ? Has("word/") ? "документ Word" : Has("xl/") ? "таблица Excel" : Has("ppt/") ? "презентация PowerPoint" : Has("visio/") ? "схема Visio" : names.Contains("AppxManifest.xml") ? "приложение Windows (MSIX)" : null
                    : names.Contains("AndroidManifest.xml") ? "приложение Android (APK)"
                    : names.Contains("META-INF/container.xml") ? "книга EPUB"
                    : names.Contains("mimetype") && names.Contains("content.xml") ? "документ LibreOffice"
                    : names.Contains("META-INF/MANIFEST.MF") && names.Any(n => n.EndsWith(".class")) ? "программа Java (JAR)" : null;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or NotSupportedException) { return null; }
        }

        /// <summary>Заглянуть внутрь: чем файл опасен, даже если расширение честное.</summary>
        static void LookInside(string path, string ext, Format real, List<(string, string)> items, List<(bool, string)> sig)
        {
            try
            {
                if (real?.Type == "ZIP-архив") InsideZip(path, items, sig);
                else if (real?.Type.StartsWith("старый документ") == true) InsideOle(path, sig);
                else if (real?.Type.StartsWith("PDF") == true) InsidePdf(path, sig);
                else if (real?.Ext == "lnk") InsideLink(path, items, sig);
                else if (ext == "url") InsideUrl(path, items, sig);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
            {
                sig.Add((true, "Заглянуть внутрь не вышло: файл повреждён или устроен необычно."));
            }
        }

        static void InsideZip(string path, List<(string, string)> items, List<(bool, string)> sig)
        {
            using var fs = OpenShared(path);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var all = zip.Entries.Where(e => e.Name != "").ToList();
            bool office = all.Any(e => e.FullName == "[Content_Types].xml"), java = all.Any(e => e.FullName == "META-INF/MANIFEST.MF"), app = all.Any(e => e.FullName is "AndroidManifest.xml" or "AppxManifest.xml");
            if (office && !app)
            {
                if (all.Any(e => e.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase)))
                    sig.Add((true, "В документе есть макросы — маленькие программы. Не нажимай «Включить содержимое», если не ждал такого файла: так чаще всего заражают через почту."));
                // шаблон, который Word скачает сам при открытии, — макрос приедет уже оттуда
                foreach (var rel in all.Where(e => e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && e.Length < 1_000_000).Take(200))
                {
                    using var r = new StreamReader(rel.Open());
                    var m = Regex.Match(r.ReadToEnd(), @"<Relationship\b(?=[^>]*(?:attachedTemplate|oleObject|/frame))(?=[^>]*TargetMode=""External"")[^>]*Target=""([^""]+)""");
                    if (m.Success && !m.Groups[1].Value.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) { sig.Add((true, "При открытии документ сам подгружает файл из интернета: " + Short(m.Groups[1].Value))); break; }
                }
                if (all.Any(e => e.FullName.Contains("/embeddings/", StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)))
                    sig.Add((false, "Внутрь документа вложен другой объект (файл или таблица) — двойной щелчок по нему откроет его."));
                return;
            }
            if (java || app) return;
            items.Add(("В архиве", $"{all.Count} · " + Maint.Size(all.Sum(e => e.Length))));
            // биты «зашифровано» ZipArchive не показывает — читаем их из локального заголовка первого файла
            fs.Position = 6;
            if ((fs.ReadByte() & 1) != 0) sig.Add((true, "Архив с паролем: антивирус не видит, что внутри. Если пароль пришёл в том же письме — это частый приём мошенников."));
            var risky = all.Where(e => Dangerous.Contains(Path.GetExtension(e.Name).TrimStart('.').ToLowerInvariant())).ToList();
            if (risky.Count > 0) items.Add(("Запускаемые файлы внутри", string.Join("\n", risky.Take(8).Select(e => e.FullName)) + (risky.Count > 8 ? $"\n… +{risky.Count - 8}" : "")));
            if (risky.FirstOrDefault(e => DoubleExt(e.Name) != null) is { } two) sig.Add((true, $"В архиве файл с двойным расширением: «{two.Name}» — программа, которая притворяется документом."));
            else if (risky.Count > 0 && risky.Count == all.Count && all.Count <= 3) sig.Add((true, "В архиве только запускаемые файлы. Документы и фото так не присылают."));
            if (all.Any(e => e.FullName.Contains("../") || e.FullName.Contains("..\\"))) sig.Add((true, "В архиве есть пути с «..» — при распаковке файлы могут попасть мимо выбранной папки."));
            if (all.Sum(e => e.Length) is var full && full > 1L << 30 && full > fs.Length * 200) sig.Add((true, $"Архив распакуется в {Maint.Size(full)} — в сотни раз больше своего размера. Похоже на «архивную бомбу»."));
        }

        static string DoubleExt(string name)
        {
            var p = name.Split('.');
            return p.Length >= 3 && Dangerous.Contains(p[^1].Trim().ToLowerInvariant()) && Harmless.Contains(p[^2].Trim().ToLowerInvariant()) ? $".{p[^2].Trim()}.{p[^1].Trim()}" : null;
        }

        static byte[] ReadSome(string path, int max)
        {
            using var fs = OpenShared(path);
            var buf = new byte[(int)Math.Min(fs.Length, max)];
            fs.ReadExactly(buf);
            return buf;
        }

        static void InsideOle(string path, List<(bool, string)> sig)
        {
            var data = ReadSome(path, 32 * 1024 * 1024);
            bool Has(string s) => data.AsSpan().IndexOf(Encoding.Unicode.GetBytes(s)) >= 0;   // имена частей внутри файла — в UTF-16
            if (Has("_VBA_PROJECT")) sig.Add((true, "В документе есть макросы — маленькие программы. Не нажимай «Включить содержимое», если не ждал такого файла: так чаще всего заражают через почту."));
            if (Has("EncryptedPackage")) sig.Add((true, "Документ закрыт паролем: антивирус не видит, что внутри. Если пароль пришёл в том же письме — это частый приём мошенников."));
        }

        static void InsidePdf(string path, List<(bool, string)> sig)
        {
            var text = Encoding.Latin1.GetString(ReadSome(path, 32 * 1024 * 1024));
            bool Has(string rx) => Regex.IsMatch(text, rx + @"(?![A-Za-z])");
            if (Has("/JavaScript") || Has(@"/JS\s*[\(<]")) sig.Add((true, "В PDF есть скрипт. Обычным документам он не нужен — открывай в браузере, а не в старой программе для чтения."));
            if (Has("/Launch")) sig.Add((true, "PDF пытается запустить программу или другой файл."));
            if (Has("/EmbeddedFile")) sig.Add((false, "В PDF вложен другой файл — не открывай вложение, если не ждал его."));
        }

        static void InsideLink(string path, List<(string, string)> items, List<(bool, string)> sig)
        {
            var (target, args) = Link(ReadSome(path, 1024 * 1024));
            items.Add(("Ярлык открывает", target != "" ? target : "—"));
            if (args != "") items.Add(("С параметрами", Short(args, 600)));
            var name = Path.GetFileNameWithoutExtension(target).ToLowerInvariant();
            if (name is "cmd" or "powershell" or "pwsh" or "conhost" || args.Contains("://"))
                sig.Add((true, "Ярлык не открывает файл, а выполняет команды. Ярлыки из писем и архивов с такими командами — почти всегда вирус."));
            else if (args.Length > 260) sig.Add((true, "У ярлыка очень длинные параметры — в окне свойств Windows видно только их начало."));
            if (args.Contains(new string(' ', 40))) sig.Add((true, "Команда ярлыка спрятана за длинным рядом пробелов."));
        }

        /// <summary>Файл .lnk (MS-SHLLINK): куда ведёт и с какими параметрами запускается.</summary>
        internal static (string Target, string Args) Link(byte[] b)
        {
            int U16(int i) => i + 2 <= b.Length ? BitConverter.ToUInt16(b, i) : throw new InvalidDataException();
            int I32(int i) => i + 4 <= b.Length ? BitConverter.ToInt32(b, i) : throw new InvalidDataException();
            int flags = I32(20), p = 76;
            if ((flags & 1) != 0) p += 2 + U16(p);
            string target = "";
            if ((flags & 2) != 0)
            {
                int size = I32(p), header = I32(p + 4), kind = I32(p + 8);
                if ((kind & 1) != 0)
                {
                    // путь в Юникоде — если есть, иначе в кодировке Windows
                    if (header >= 0x24 && I32(p + 28) is > 0 and var wide) { int s = p + wide, e = s; while (U16(e) != 0) e += 2; target = Encoding.Unicode.GetString(b, s, e - s); }
                    else { int s = p + I32(p + 16), e = s; while (e < b.Length && b[e] != 0) e++; if (s < 0 || s > b.Length) throw new InvalidDataException(); target = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage).GetString(b, s, e - s); }
                }
                p += size;
            }
            bool unicode = (flags & 0x80) != 0;
            string Next(int bit)
            {
                if ((flags & bit) == 0) return "";
                int n = U16(p), len = unicode ? n * 2 : n;
                if (p + 2 + len > b.Length) throw new InvalidDataException();
                var s = (unicode ? Encoding.Unicode : Encoding.Latin1).GetString(b, p + 2, len);
                p += 2 + len;
                return s;
            }
            Next(4);
            var relative = Next(8);
            Next(16);
            var args = Next(32);
            if (target == "") target = relative;
            // путь через переменные среды (%windir%\…) лежит в отдельном блоке в конце — у таких ярлыков он главный
            if (target == "")
            {
                Next(64);
                while (p + 8 <= b.Length && I32(p) is >= 8 and var len) { if (I32(p + 4) == unchecked((int)0xA0000001) && len >= 788) { target = Encoding.Unicode.GetString(b, p + 268, 520).Split('\0')[0]; break; } p += len; }
            }
            return (target, args);
        }

        static void InsideUrl(string path, List<(string, string)> items, List<(bool, string)> sig)
        {
            var url = Encoding.UTF8.GetString(ReadSome(path, 65536)).Split('\n').FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..].Trim() ?? "";
            items.Add(("Ярлык открывает", url != "" ? Short(url, 400) : "—"));
            if (url != "" && !Regex.IsMatch(url, @"^(https?|steam|com\.epicgames\.launcher|mailto)://?", RegexOptions.IgnoreCase))
                sig.Add((true, "Ссылка ведёт не на сайт, а на файл или программу — обычный ярлык сайта так не делает."));
        }

        static string Short(string s, int max = 200) => s.Length > max ? s[..max] + "…" : s;
    }
}
