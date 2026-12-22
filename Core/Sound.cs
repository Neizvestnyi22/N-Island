using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NIsland.Core
{
    /// <summary>Для какого события звук: у каждого свой выбор в настройках.</summary>
    public enum SoundEvent { Timer, Reminder, Notification, Alert, Done, Power, Device, Shot, Open, Pet }

    /// <summary>
    /// Звуки N-Island синтезируются прямо в памяти, без файлов: обертоны с разным затуханием, щипок струны, капля, шум,
    /// лёгкая стереопанорама и короткое эхо комнаты. Готовый WAV кэшируется. Вместо темы можно выбрать свой файл.
    /// </summary>
    public static class Sound
    {
        public static readonly (string Key, string Name)[] Themes =
        {
            ("glass", "Стекло"), ("chime", "Перезвон"), ("marimba", "Маримба"), ("soft", "Мягкий"), ("bell", "Колокол"),
            ("kalimba", "Калимба"), ("harp", "Арфа"), ("musicbox", "Шкатулка"), ("celesta", "Челеста"), ("piano", "Пианино"), ("guitar", "Гитара"),
            ("drop", "Капля"), ("bubbles", "Пузырьки"), ("bird", "Птичка"), ("breeze", "Ветерок"), ("wood", "Дерево"), ("bowl", "Чаша"),
            ("rise", "Вверх"), ("fall", "Вниз"), ("pulse", "Пульс"), ("sonar", "Сонар"), ("digital", "Цифровой"), ("arcade", "Аркада"),
            ("pop", "Хлопок"), ("tick", "Щелчок"), ("tap", "Касание"), ("shutter", "Затвор"), ("alarm", "Будильник"), ("sunrise", "Рассвет"),
            ("system", "Windows"), ("none", "Без звука"),
        };

        const int Rate = 44100;
        static readonly Dictionary<string, byte[]> Cache = new();
        static System.Media.SoundPlayer _player;   // держим ссылку, иначе звук может оборваться сборщиком мусора
        static System.Windows.Media.MediaPlayer _file;
        static long _last;

        static Settings S => Store.Settings;

        public static string ThemeFor(SoundEvent e) => e switch
        {
            SoundEvent.Timer => S.SoundTimer,
            SoundEvent.Reminder => S.SoundReminder,
            SoundEvent.Notification => S.SoundNotify,
            SoundEvent.Done => S.SoundDone,
            SoundEvent.Power => S.SoundPower,
            SoundEvent.Device => S.SoundDevice,
            SoundEvent.Shot => S.SoundShot,
            SoundEvent.Open => S.SoundOpen,
            SoundEvent.Pet => S.SoundPet,
            _ => S.SoundAlert,
        };

        /// <summary>Старый вызов — короткий сигнал напоминания.</summary>
        public static void Ding() => Play(SoundEvent.Reminder);

        /// <summary>Таймер и важные события звучат даже в «Не беспокоить» (если звуки вообще включены).</summary>
        public static void Play(SoundEvent e) => Play(e, null);

        /// <summary>theme — свой звук для этого случая (например, у приложения), null — выбранный для события.</summary>
        public static void Play(SoundEvent e, string theme)
        {
            if (!S.Sounds) return;
            bool important = e is SoundEvent.Timer or SoundEvent.Alert;
            if (!important && Modes.Silent) return;
            // мелкие звуки не перебивают то, что сейчас звучит, и не сыплются очередью
            long now = Environment.TickCount64;
            bool small = e is SoundEvent.Open or SoundEvent.Pet or SoundEvent.Device or SoundEvent.Shot;
            if (small && now - _last < 700) return;
            _last = now;
            Preview(theme ?? ThemeFor(e), e == SoundEvent.Timer, Quieter(DateTime.Now) * (small ? 0.6 : 1));
        }

        /// <summary>Ночью тише: с 22 до 7.</summary>
        static double Quieter(DateTime t) => S.SoundNight && (t.Hour >= 22 || t.Hour < 7) ? 0.45 : 1;

        /// <summary>Проиграть звук темы (кнопка «Прослушать» в настройках).</summary>
        public static void Preview(string theme, bool repeat = false, double part = 1)
        {
            try
            {
                if (theme is null or "" or "none") return;
                if (theme == "system") { System.Media.SystemSounds.Asterisk.Play(); return; }
                int vol = (int)Math.Round(Math.Clamp(S.SoundVolume, 0, 100) * Math.Sqrt(part));
                if (vol == 0) return;
                if (theme.StartsWith("file:", StringComparison.Ordinal)) { PlayFile(theme[5..], vol / 100.0); return; }
                var key = $"{theme}|{repeat}|{vol}";
                if (!Cache.TryGetValue(key, out var wav))
                {
                    if (Cache.Count > 10) Cache.Clear();   // секунда звука — около 170 КБ
                    wav = Cache[key] = Wav(Synth(theme, repeat), vol / 100.0);
                }
                _player?.Stop();
                _player = new System.Media.SoundPlayer(new MemoryStream(wav, false));
                _player.Play();
            }
            catch (Exception ex) { Log.Info("sound: " + ex.Message); }
        }

        static void PlayFile(string path, double vol)
        {
            if (!File.Exists(path)) { Preview("glass"); return; }
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                _file?.Close();
                _file = new System.Windows.Media.MediaPlayer { Volume = vol * vol };
                _file.MediaEnded += (_, _) => { _file?.Close(); _file = null; };
                _file.Open(new Uri(path));
                _file.Play();
            }));
        }

        /// <summary>Название для настроек: тема или имя своего файла.</summary>
        public static string NameOf(string theme) => theme?.StartsWith("file:", StringComparison.Ordinal) == true
            ? Path.GetFileNameWithoutExtension(theme[5..]) : I18n.T(Themes.FirstOrDefault(t => t.Key == theme).Name ?? "—");

        /// <summary>Звук приложения из строки «Telegram=drop;Discord=pop».</summary>
        public static string ForApp(string app)
        {
            if (string.IsNullOrEmpty(app)) return null;
            foreach (var p in (S.AppSounds ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                if (p.IndexOf('=') is > 0 and var i && string.Equals(p[..i], app, StringComparison.OrdinalIgnoreCase)) return p[(i + 1)..];
            return null;
        }

        public static void SetForApp(string app, string theme)
        {
            var rows = (S.AppSounds ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(app + "=", StringComparison.OrdinalIgnoreCase)).ToList();
            if (theme != null) rows.Add(app.Replace("=", " ").Replace("\n", " ") + "=" + theme);
            S.AppSounds = string.Join('\n', rows.TakeLast(60));
        }

        // ------------------------------------------------------------------
        //  Синтез
        // ------------------------------------------------------------------

        /// <summary>Нота: частота, начало и длина (с), громкость, тембр, место в стерео (−1…1), во сколько раз съезжает высота.</summary>
        record Note(double Freq, double Start, double Len, double Gain, string Timbre, double Pan = 0, double Glide = 1);

        static Note[] Notes(string theme) => theme switch
        {
            "glass" => new Note[] { new(1568, 0, 1.1, 0.8, "glass", -0.3), new(2093, 0.12, 1.3, 0.7, "glass", 0.3) },
            "chime" => new Note[] { new(1047, 0, 1.0, 0.7, "bell", -0.4), new(1319, 0.14, 1.0, 0.7, "bell"), new(1568, 0.28, 1.4, 0.8, "bell", 0.4) },
            "marimba" => new Note[] { new(880, 0, 0.5, 0.9, "marimba", -0.3), new(1109, 0.11, 0.5, 0.8, "marimba"), new(1319, 0.22, 0.7, 0.8, "marimba", 0.3) },
            "soft" => new Note[] { new(523, 0, 0.9, 0.8, "soft", -0.2), new(784, 0.16, 1.1, 0.6, "soft", 0.2) },
            "bell" => new Note[] { new(660, 0, 2.2, 1, "bell") },
            "kalimba" => new Note[] { new(587, 0, 0.9, 0.8, "kalimba", -0.4), new(880, 0.13, 0.9, 0.8, "kalimba", 0.1), new(1175, 0.26, 1.2, 0.9, "kalimba", 0.4) },
            "harp" => new Note[] { new(392, 0, 1.4, 0.7, "string", -0.5), new(494, 0.07, 1.4, 0.7, "string", -0.25), new(587, 0.14, 1.4, 0.7, "string"), new(784, 0.21, 1.4, 0.7, "string", 0.25), new(988, 0.28, 1.6, 0.8, "string", 0.5) },
            "musicbox" => new Note[] { new(1319, 0, 0.8, 0.8, "box", 0.3), new(1568, 0.15, 0.8, 0.7, "box", -0.3), new(2093, 0.3, 0.8, 0.8, "box", 0.1), new(1760, 0.45, 1.2, 0.7, "box", -0.1) },
            "celesta" => new Note[] { new(1047, 0, 1.2, 0.8, "celesta", -0.2), new(1319, 0, 1.2, 0.5, "celesta", 0.2), new(1976, 0.18, 1.4, 0.7, "celesta") },
            "piano" => new Note[] { new(523.3, 0, 1.4, 0.8, "piano", -0.25), new(659.3, 0.02, 1.4, 0.6, "piano"), new(784, 0.04, 1.6, 0.6, "piano", 0.25) },
            "guitar" => new Note[] { new(329.6, 0, 1.4, 0.9, "string", -0.2), new(493.9, 0.1, 1.6, 0.9, "string", 0.2) },
            "drop" => new Note[] { new(720, 0, 0.16, 0.9, "sine", 0, 1.9), new(1180, 0.13, 0.13, 0.45, "sine", 0.3, 1.7) },
            "bubbles" => new Note[] { new(420, 0, 0.09, 0.7, "sine", -0.4, 1.8), new(610, 0.09, 0.08, 0.8, "sine", 0.3, 1.8), new(520, 0.18, 0.08, 0.7, "sine", -0.1, 1.9), new(840, 0.26, 0.1, 0.9, "sine", 0.4, 1.8) },
            "bird" => new Note[] { new(3100, 0, 0.07, 0.5, "sine", 0.3, 1.35), new(3900, 0.09, 0.08, 0.55, "sine", 0.3, 0.78), new(3300, 0.24, 0.06, 0.5, "sine", 0.35, 1.3), new(4100, 0.32, 0.12, 0.5, "sine", 0.35, 0.72) },
            "breeze" => new Note[] { new(900, 0, 0.9, 0.9, "air", -0.3, 1.6), new(784, 0.2, 1.1, 0.35, "soft", 0.2) },
            "wood" => new Note[] { new(620, 0, 0.18, 1, "wood", -0.2), new(830, 0.13, 0.2, 0.9, "wood", 0.2) },
            "bowl" => new Note[] { new(294, 0, 3.2, 1, "bowl"), new(296.4, 0, 3.2, 0.6, "bowl", 0.4) },
            "rise" => new Note[] { new(523, 0, 0.16, 0.6, "soft2", -0.3), new(784, 0.09, 0.16, 0.7, "soft2"), new(1047, 0.18, 0.5, 0.8, "soft2", 0.3) },
            "fall" => new Note[] { new(1047, 0, 0.16, 0.6, "soft2", 0.3), new(784, 0.09, 0.16, 0.7, "soft2"), new(523, 0.18, 0.5, 0.8, "soft2", -0.3) },
            "pulse" => new Note[] { new(440, 0, 0.14, 0.8, "soft2"), new(440, 0.2, 0.3, 0.8, "soft2") },
            "sonar" => new Note[] { new(1244, 0, 1.6, 0.9, "sonar") },
            "digital" => new Note[] { new(988, 0, 0.09, 0.7, "digital"), new(1319, 0.11, 0.14, 0.7, "digital") },
            "arcade" => new Note[] { new(659, 0, 0.06, 0.6, "digital", -0.2), new(784, 0.065, 0.06, 0.6, "digital", 0.2), new(1319, 0.13, 0.2, 0.6, "digital") },
            "pop" => new Note[] { new(330, 0, 0.07, 1, "sine", 0, 2.4) },
            "tick" => new Note[] { new(2600, 0, 0.03, 0.9, "wood") },
            "tap" => new Note[] { new(420, 0, 0.06, 0.8, "wood"), new(1500, 0, 0.02, 0.25, "wood") },
            "shutter" => new Note[] { new(3200, 0, 0.05, 0.9, "air", -0.2), new(2200, 0.085, 0.07, 0.8, "air", 0.2) },
            "alarm" => new Note[] { new(880, 0, 0.12, 0.8, "digital"), new(880, 0.18, 0.12, 0.8, "digital"), new(880, 0.36, 0.12, 0.8, "digital"), new(1175, 0.54, 0.3, 0.9, "digital") },
            "sunrise" => new Note[] { new(262, 0, 2.4, 0.35, "soft", -0.4), new(392, 0.45, 2.2, 0.45, "soft", 0.4), new(523, 0.9, 2.0, 0.55, "celesta", -0.2), new(659, 1.35, 1.8, 0.65, "celesta", 0.2), new(1047, 1.8, 2.0, 0.8, "celesta") },
            _ => new Note[] { new(1568, 0, 1.1, 0.8, "glass") },
        };

        /// <summary>Эхо комнаты: короткие звуки — почти сухие, звонкие — с хвостом.</summary>
        static double Room(string theme) => theme switch { "tick" or "tap" or "pop" or "digital" or "arcade" or "alarm" or "shutter" => 0.03, "wood" or "pulse" or "marimba" or "drop" or "bubbles" => 0.12, "sonar" or "bowl" => 0.34, _ => 0.2 };

        static float[] Synth(string theme, bool repeat)
        {
            var notes = Notes(theme);
            if (repeat)
            {
                // таймер: мелодия звучит трижды, чтобы её точно услышали
                double span = notes.Max(n => n.Start) + 0.55;
                notes = Enumerable.Range(0, 3).SelectMany(i => notes.Select(n => n with { Start = n.Start + i * span })).ToArray();
            }
            double room = Room(theme);
            int len = (int)((notes.Max(n => n.Start + n.Len) + 0.05 + room * 1.6) * Rate);
            var l = new float[len]; var r = new float[len];
            foreach (var n in notes) Render(l, r, n);
            if (room > 0) { Echo(l, room, 0); Echo(r, room, 23); }
            // выравниваем темы на слух: по самому громкому отрезку в 50 мс, а не только по пику
            float peak = 0; double loud = 0, sum = 0; int win = Rate / 20;
            for (int i = 0; i < len; i++)
            {
                peak = Math.Max(peak, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
                sum += (l[i] * l[i] + r[i] * r[i]) / 2.0;
                if (i % win == win - 1) { loud = Math.Max(loud, Math.Sqrt(sum / win)); sum = 0; }
            }
            float level = (float)Math.Min(peak > 0 ? 1 / peak : 1, loud > 0 ? 0.42 / loud : 1);
            var res = new float[len * 2];
            int tail = Math.Min(len, Rate / 50);
            for (int i = 0; i < len; i++)
            {
                float k = level * Math.Min(1f, (len - i) / (float)tail);   // без щелчка в конце
                res[i * 2] = l[i] * k; res[i * 2 + 1] = r[i] * k;
            }
            return res;
        }

        // тембр = набор обертонов (множитель частоты, громкость, скорость затухания)
        static (double Mul, double Amp, double Decay)[] Partials(string timbre) => timbre switch
        {
            "glass" => new[] { (1.0, 1.0, 3.5), (2.0, 0.25, 6.0), (3.01, 0.08, 9.0) },
            "bell" => new[] { (1.0, 1.0, 2.2), (2.76, 0.35, 4.5), (5.40, 0.15, 7.0), (0.5, 0.2, 1.8) },
            "marimba" => new[] { (1.0, 1.0, 9.0), (3.93, 0.28, 22.0), (9.2, 0.05, 40.0) },
            "kalimba" => new[] { (1.0, 1.0, 5.0), (2.0, 0.12, 7.0), (6.27, 0.12, 24.0) },
            "box" => new[] { (1.0, 1.0, 4.2), (4.0, 0.22, 8.0), (7.1, 0.07, 14.0) },
            "celesta" => new[] { (1.0, 1.0, 3.2), (4.0, 0.18, 6.5), (1.003, 0.4, 3.2) },
            "piano" => new[] { (1.0, 1.0, 2.6), (2.001, 0.45, 3.6), (3.004, 0.22, 5.0), (4.01, 0.1, 7.0), (5.02, 0.05, 9.0) },
            "wood" => new[] { (1.0, 1.0, 34.0), (2.57, 0.45, 55.0), (4.9, 0.12, 80.0) },
            "bowl" => new[] { (1.0, 1.0, 1.1), (2.71, 0.5, 1.5), (5.2, 0.2, 2.4), (8.3, 0.06, 4.0) },
            "sonar" => new[] { (1.0, 1.0, 4.0), (2.0, 0.05, 6.0) },
            "soft" => new[] { (1.0, 1.0, 2.0), (2.0, 0.12, 3.5) },
            "soft2" => new[] { (1.0, 1.0, 5.0), (2.0, 0.2, 7.0), (3.0, 0.05, 10.0) },
            "digital" => new[] { (1.0, 1.0, 0.0), (3.0, 0.18, 0.0), (5.0, 0.06, 0.0) },   // почти прямоугольный, но без резкости
            _ => new[] { (1.0, 1.0, 6.0) },
        };

        static void Render(float[] left, float[] right, Note n)
        {
            int start = (int)(n.Start * Rate), len = Math.Min((int)(n.Len * Rate), left.Length - start);
            float gl = (float)(n.Gain * Math.Cos((n.Pan + 1) * Math.PI / 4)), gr = (float)(n.Gain * Math.Sin((n.Pan + 1) * Math.PI / 4));
            void Put(int i, double s) { left[start + i] += (float)s * gl; right[start + i] += (float)s * gr; }

            if (n.Timbre == "string")
            {
                // щипок струны: шум бежит по кольцу длиной в период и смягчается
                int size = Math.Max(2, (int)(Rate / n.Freq));
                var ring = new double[size];
                uint seed = (uint)(n.Freq * 97) | 1;
                double prev = 0;
                for (int i = 0; i < size; i++) { seed = seed * 1664525 + 1013904223; prev = prev * 0.45 + ((seed >> 16) / 32768.0 - 1) * 0.55; ring[i] = prev; }
                for (int i = 0, p = 0; i < len; i++)
                {
                    int q = p + 1 == size ? 0 : p + 1;
                    double s = ring[p];
                    ring[p] = (ring[p] + ring[q]) * 0.4985;
                    p = q;
                    Put(i, s * 1.6 * Math.Min(1, (len - i) / (0.05 * Rate)));
                }
                return;
            }
            if (n.Timbre == "air")
            {
                // шум через узкую полосу, которая плавно съезжает
                uint seed = 20011;
                double lo = 0, band = 0;
                for (int i = 0; i < len; i++)
                {
                    double x = i / (double)len;
                    seed = seed * 1664525 + 1013904223;
                    double f = 2 * Math.Sin(Math.PI * Math.Min(9000, n.Freq * Math.Pow(n.Glide, x)) / Rate);
                    lo += f * band;
                    double hi = (seed >> 16) / 32768.0 - 1 - lo - 0.55 * band;
                    band += f * hi;
                    Put(i, band * Math.Pow(Math.Sin(Math.PI * Math.Pow(x, 0.6)), 1.5) * 0.9);
                }
                return;
            }

            double attack = n.Timbre is "soft" ? 0.04 : n.Timbre is "soft2" ? 0.012 : n.Timbre is "bowl" ? 0.02 : 0.003, release = n.Timbre is "sine" ? 0.03 : 0.02;
            foreach (var (mul, amp, decay) in Partials(n.Timbre))
            {
                double phase = 0, step = 2 * Math.PI * n.Freq * mul / Rate;
                if (n.Freq * mul > Rate * 0.45) continue;
                double fade = Math.Exp(-decay / Rate), glide = Math.Pow(n.Glide, 1.0 / Math.Max(1, len)), level = amp;
                for (int i = 0; i < len; i++)
                {
                    double t = i / (double)Rate;
                    Put(i, Math.Sin(phase) * level * Math.Min(1, t / attack) * Math.Min(1, (n.Len - t) / release));
                    phase += step; step *= glide; level *= fade;
                }
            }
        }

        /// <summary>Четыре затухающих отражения с разной задержкой — небольшая комната.</summary>
        static void Echo(float[] b, double amount, int shift)
        {
            var wet = new float[b.Length];
            foreach (int ms in new[] { 1117, 1289, 1493, 1787 })
            {
                int d = ms + shift; float back = (float)(0.55 + amount * 0.7), soft = 0;
                var line = new float[d];
                for (int i = 0, p = 0; i < b.Length; i++)
                {
                    float y = line[p];
                    soft = y * 0.7f + soft * 0.3f;
                    line[p] = b[i] + soft * back;
                    wet[i] += y;
                    if (++p == d) p = 0;
                }
            }
            for (int i = 0; i < b.Length; i++) b[i] += wet[i] * (float)amount * 0.35f;
        }

        static byte[] Wav(float[] samples, double volume)
        {
            using var ms = new MemoryStream(44 + samples.Length * 2);
            using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(samples.Length * 2);
            double gain = 0.85 * volume * volume;   // громкость на слух — квадратичная шкала
            foreach (var s in samples) w.Write((short)Math.Clamp(s * gain * short.MaxValue, short.MinValue, short.MaxValue));
            return ms.ToArray();
        }

        /// <summary>Самопроверка: пик, средняя громкость, длина и последний отсчёт каждой темы.</summary>
        internal static IEnumerable<(string Key, double Peak, double Rms, double Seconds, double End, long Ms)> Measure()
        {
            foreach (var t in Themes.Where(t => t.Key is not ("system" or "none")))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var b = Synth(t.Key, false);
                yield return (t.Key, b.Max(Math.Abs), Math.Sqrt(b.Average(x => (double)x * x)), b.Length / 2.0 / Rate, Math.Abs(b[^1]), sw.ElapsedMilliseconds);
            }
        }
    }
}
