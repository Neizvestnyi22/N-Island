using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>Правила для музыки: пауза при блокировке ПК, отключении наушников и звонке, пропуск треков по словам, плавный «сон».</summary>
    public static class MediaRules
    {
        static Settings S => Store.Settings;
        static string _pausedBy;         // кто поставил на паузу — только он и продолжит
        static string _out;
        static bool _started;

        static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

        public static void Start()
        {
            if (_started) return;
            _started = true;
            _out = AudioService.I.OutputName;
            SystemEvents.SessionSwitch += (_, e) => Ui(() =>
            {
                if (e.Reason == SessionSwitchReason.SessionLock && S.PauseOnLock) Hold("lock");
                else if (e.Reason == SessionSwitchReason.SessionUnlock) Release("lock");
            });
            AudioService.I.OutputChanged += name => Ui(() =>
            {
                var was = _out; _out = name;
                if (S.PauseOnUnplug && Portable(was) && !Portable(name)) { _pausedBy = null; MediaService.I.Pause(); }   // музыка не заиграет из колонок на весь офис
            });
            bool call = false;
            CallService.I.CallChanged += () => Ui(() =>
            {
                bool now = CallService.I.InCall;
                if (now == call) return;
                call = now;
                if (now && S.PauseOnCall) Hold("call"); else if (!now) Release("call");
            });
            MediaService.I.TrackChanged += () => Ui(SkipIfUnwanted);
        }

        static void Hold(string why) { if (!MediaService.I.IsPlaying) return; _pausedBy = why; MediaService.I.Pause(); }
        static void Release(string why) { if (_pausedBy != why) return; _pausedBy = null; MediaService.I.Play(); }

        /// <summary>Наушники или колонка по Bluetooth, а не динамики ноутбука.</summary>
        internal static bool Portable(string name) =>
            Regex.IsMatch(name ?? "", @"науш|навуш|head(phone|set)|earbud|buds|airpods|bluetooth|гарнит|hands-?free|WH-|WF-|JBL|QCY|Redmi|FreeBuds", RegexOptions.IgnoreCase);

        /// <summary>Подходит ли трек под список слов «не играть».</summary>
        internal static bool Unwanted(string title, string artist, string words) =>
            (words ?? "").Split(new[] { ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Any(w => w.Length > 1 && ((title ?? "") + " " + (artist ?? "")).Contains(w, StringComparison.OrdinalIgnoreCase));

        static int _skips; static DateTime _skipFrom;

        static void SkipIfUnwanted()
        {
            var m = MediaService.I;
            if (string.IsNullOrWhiteSpace(S.SkipWords) || !m.IsPlaying || !Unwanted(m.Title, m.Artist, S.SkipWords)) return;
            if ((DateTime.Now - _skipFrom).TotalMinutes > 1) { _skipFrom = DateTime.Now; _skips = 0; }
            if (++_skips > 8) return;   // плейлист целиком из таких песен — не листаем бесконечно
            m.Next();
            App.Island?.Toast("", "Трек пропущен", m.Title);
        }

        /// <summary>«Сон»: громкость плавно уходит в ноль, музыка встаёт на паузу, громкость возвращается на место.</summary>
        public static async Task FadeAndPause()
        {
            var m = MediaService.I; var a = AudioService.I;
            if (!m.IsPlaying) return;
            if (!S.SleepFade) { m.Pause(); return; }
            double from = a.Volume, last = from;
            for (int i = 1; i <= 40 && m.IsPlaying; i++)
            {
                await Task.Delay(500);
                if (Math.Abs(a.Volume - last) > 0.03) { m.Pause(); return; }   // громкость крутит человек — не спорим
                a.SetVolume((float)(last = from * Math.Pow(1 - i / 40.0, 1.6)));
            }
            m.Pause();
            await Task.Delay(700);
            a.SetVolume((float)from);
        }
    }
}
