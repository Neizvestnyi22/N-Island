using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NIsland.Core;
using NIsland.Pages;
using NIsland.Services;

namespace NIsland
{
    // Раздел «Телефон»: связь с N-Island Launcher на Android (Services/PhoneSync.cs)
    public partial class SettingsWindow
    {
        UIElement PhoneSec()
        {
            var live = new StackPanel();
            void Fill()
            {
                live.Children.Clear();
                if (!PhoneSync.Running) return;
                var on = PhoneSync.Phones;
                if (on.Length == 0)
                    live.Children.Add(Group(I18n.T("Телефоны"), Row(I18n.T("Ждём телефон"),
                        I18n.T("На телефоне: Настройки лаунчера → Компьютер → «Найти в сети». Телефон и компьютер должны быть в одной сети."), null)));
                else
                    live.Children.Add(Group(I18n.T("Подключены"), on.Select(p => Row(p.Name, Status(p), UI.Row(
                        UI.Pill(I18n.T("Найти"), () => PhoneSync.Find(p), tip: I18n.T("Телефон зазвонит, даже если звук выключен")).M(0, 0, 6, 0),
                        UI.Pill(I18n.T("Файл…"), () => PhoneSync.SendFile(p)).M(0, 0, 6, 0),
                        UI.Pill(I18n.T("Буфер"), () => PhoneSync.SendClipboard(p), tip: I18n.T("Отправить текст из буфера обмена на телефон"))))).ToArray()));
                var known = PhoneSync.Known;
                if (known.Length > 0)
                    live.Children.Add(Group(I18n.T("Знакомые телефоны"), known.Select(k => Row(k.Name, I18n.T("Подключается без кода"),
                        UI.Pill(I18n.T("Забыть"), () => PhoneSync.Forget(k.Id), tip: I18n.T("В следующий раз понадобится код")))).ToArray()));
                live.Children.Add(Note(I18n.T("Файлы с телефона кладутся в ") + PhoneSync.Inbox));
            }
            string Status(NIsland.Link.Phone p)
            {
                var parts = new System.Collections.Generic.List<string>();
                if (p.Battery >= 0) parts.Add(I18n.T("заряд ") + p.Battery + " %" + (p.Charging ? " · " + I18n.T("заряжается") : ""));
                if (p.Title.Length > 0) parts.Add((p.Playing ? "▶ " : "") + p.Title + (p.Artist.Length > 0 ? " — " + p.Artist : ""));
                return parts.Count > 0 ? string.Join(" · ", parts) : null;
            }
            Action changed = () => Dispatcher.BeginInvoke(new Action(Fill));
            live.Loaded += (_, __) => { PhoneSync.Changed -= changed; PhoneSync.Changed += changed; Fill(); };
            live.Unloaded += (_, __) => PhoneSync.Changed -= changed;
            Fill();

            return Panel(
                Group(null,
                    Row(I18n.T("Связь с телефоном"), I18n.T("N-Island Launcher на Android. Только внутри своей сети, всё шифруется"), Toggle(nameof(Settings.PhoneOn)))),
                live,
                Group(I18n.T("На островке"),
                    Row(I18n.T("Уведомления телефона"), I18n.T("Коды подтверждения приходят, только если это включено на телефоне"), Toggle(nameof(Settings.PhoneNotif))),
                    Row(I18n.T("Звонки на телефон"), null, Toggle(nameof(Settings.PhoneCalls)))),
                Group(I18n.T("Что телефону можно на этом компьютере"),
                    Row(I18n.T("Музыка"), I18n.T("Пауза, следующий и предыдущий трек"), Toggle(nameof(Settings.PhoneMedia))),
                    Row(I18n.T("Громкость"), null, Toggle(nameof(Settings.PhoneVolume))),
                    Row(I18n.T("Мышь и клавиатура"), I18n.T("Тачпад, клавиши, набор текста"), Toggle(nameof(Settings.PhoneInput))),
                    Row(I18n.T("Экран компьютера на телефоне"), I18n.T("С управлением касаниями. Показ экрана телефона здесь работает всегда"), Toggle(nameof(Settings.PhoneScreen))),
                    Row(I18n.T("Буфер обмена"), null, Toggle(nameof(Settings.PhoneClip))),
                    Row(I18n.T("Файлы"), null, Toggle(nameof(Settings.PhoneFiles))),
                    Row(I18n.T("Открывать ссылки"), I18n.T("Только http и https, в браузере по умолчанию"), Toggle(nameof(Settings.PhoneOpen))),
                    Row(I18n.T("Звать компьютер"), I18n.T("Компьютер издаст звук, чтобы его найти"), Toggle(nameof(Settings.PhoneFind))),
                    Row(I18n.T("Блокировка и выключение экрана"), null, Toggle(nameof(Settings.PhoneLock))),
                    Row(I18n.T("Сон, выключение и перезагрузка"), I18n.T("Выключение и перезагрузка — через 30 секунд, их можно отменить"), Toggle(nameof(Settings.PhonePower)))),
                Note(I18n.T("При первой встрече компьютер и телефон показывают один и тот же код из шести цифр: подключение будет, только если вы подтвердите его здесь. Чужие адреса за пределами своей сети не принимаются.")));
        }
    }
}
