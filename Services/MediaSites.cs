using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NIsland.Services
{
    /// <summary>
    /// Какой сайт играет в браузере. Windows сообщает только «Chrome», поэтому сайт узнаём по заголовку окна:
    /// в нём есть название трека и имя сайта. Содержимое страниц не читается, никуда ничего не уходит.
    /// </summary>
    public static class MediaSites
    {
        static readonly (string Name, Regex Mark)[] Known =
        {
            ("YouTube Music", Rx(@"youtube music")),
            ("YouTube", Rx(@"youtube")),
            ("SoundCloud", Rx(@"soundcloud")),
            ("Spotify", Rx(@"spotify")),
            ("Яндекс Музыка", Rx(@"яндекс[\s.]музык|yandex music")),
            ("VK", Rx(@"\bvk\b|вконтакте|vk (музыка|видео)")),
            ("Apple Music", Rx(@"apple music")),
            ("Deezer", Rx(@"deezer")),
            ("TIDAL", Rx(@"\btidal\b")),
            ("Bandcamp", Rx(@"bandcamp")),
            ("Twitch", Rx(@"twitch")),
            ("RUTUBE", Rx(@"rutube")),
            ("Одноклассники", Rx(@"одноклассники|\bok\.ru\b")),
            ("MEGOGO", Rx(@"megogo")),
            ("Netflix", Rx(@"netflix")),
            ("Vimeo", Rx(@"vimeo")),
            ("TikTok", Rx(@"tiktok")),
            ("Telegram", Rx(@"telegram")),
        };

        static Regex Rx(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Сайт по названию и исполнителю трека; null — не узнали (вкладка не на виду).</summary>
        public static string Find(string title, string artist)
        {
            string best = null;
            string key = (title ?? "").Trim();
            if (key.Length > 24) key = key[..24];
            if (key.Length >= 3)
                EnumWindows((h, _) =>
                {
                    if (!IsWindowVisible(h)) return true;
                    var cls = Name(h, cls: true);
                    if (cls != "Chrome_WidgetWin_1" && cls != "MozillaWindowClass") return true;
                    var name = Name(h, cls: false);
                    if (name.IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0) return true;
                    best = FromWindow(name, title);
                    return best == null;
                }, IntPtr.Zero);
            return best ?? FromArtist(artist);
        }

        /// <summary>Имя сайта ищем в остатке заголовка: в самом названии ролика слово «YouTube» ничего не значит.</summary>
        internal static string FromWindow(string window, string title)
        {
            int at = string.IsNullOrEmpty(title) ? -1 : window.IndexOf(title, StringComparison.OrdinalIgnoreCase);
            var rest = at >= 0 ? window.Remove(at, title.Length) : window;
            foreach (var (name, mark) in Known) if (mark.IsMatch(rest)) return name;
            return null;
        }

        static string FromArtist(string artist) =>
            artist != null && (artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase) || artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase)) ? "YouTube" : null;

        static string Name(IntPtr h, bool cls)
        {
            var sb = new StringBuilder(512);
            int n = cls ? GetClassName(h, sb, sb.Capacity) : GetWindowText(h, sb, sb.Capacity);
            return n > 0 ? sb.ToString() : "";
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    }
}
