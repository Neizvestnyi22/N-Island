using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using NIsland.Core;

namespace NIsland.Services
{
    /// <summary>
    /// Звук моно 16 кГц: с микрофона или то, что играет на ПК. Частоту и каналы переводит сама Windows (AUTOCONVERTPCM).
    /// Микрофон открываем как «связь»: Windows убирает эхо колонок и приглушает музыку, а когда закрываем — всё возвращает сама.
    /// </summary>
    public sealed class Mic : IDisposable
    {
        public const int Rate = 16000;
        readonly bool _pc;
        readonly Action<short[], int> _got;
        readonly Thread _thread;
        volatile bool _stop;
        readonly ManualResetEventSlim _ready = new();
        /// <summary>Почему не слышно; null — всё хорошо.</summary>
        public string Error { get; private set; }

        /// <param name="got">Вызывается в потоке записи; массив переиспользуется.</param>
        public Mic(bool pc, Action<short[], int> got)
        {
            _pc = pc; _got = got;
            _thread = new Thread(Run) { IsBackground = true, Name = pc ? "pc sound" : "mic", Priority = ThreadPriority.AboveNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        /// <summary>Ждёт, пока устройство откроется (или не откроется — тогда Error).</summary>
        public bool Opened(int ms = 3000) => _ready.Wait(ms) && Error == null;

        public void Dispose() { _stop = true; if (Thread.CurrentThread != _thread) _thread.Join(800); }

        [StructLayout(LayoutKind.Sequential)] struct Props { public uint Size; public int Offload, Category, Options; }

        [ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient2
        {
            [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long def, out long min);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
            [PreserveSig] int IsOffloadCapable(int category, out int capable);
            [PreserveSig] int SetClientProperties(ref Props props);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICapture
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }

        void Run()
        {
            object en = null, dev = null, client = null, cap = null;
            IntPtr fmt = IntPtr.Zero;
            try
            {
                en = AudioService.NewEnumerator();
                if (((AudioCapture.IMMDeviceEnumerator)en).GetDefaultAudioEndpoint(_pc ? 0 : 1, _pc ? 1 : 2, out var d) != 0 || d == null) { Error = _pc ? "Нет устройства вывода звука" : "Микрофон не подключён"; return; }
                dev = d;
                var iid = typeof(IAudioClient2).GUID;
                Check(d.Activate(ref iid, 23, IntPtr.Zero, out client));
                var ac = (IAudioClient2)client;
                if (!_pc && Store.Settings.SttDuck) { var p = new Props { Size = 16, Category = 3 /*communications*/ }; ac.SetClientProperties(ref p); }
                fmt = Marshal.AllocCoTaskMem(18);
                Marshal.WriteInt16(fmt, 0, 1); Marshal.WriteInt16(fmt, 2, 1); Marshal.WriteInt32(fmt, 4, Rate); Marshal.WriteInt32(fmt, 8, Rate * 2);
                Marshal.WriteInt16(fmt, 12, 2); Marshal.WriteInt16(fmt, 14, 16); Marshal.WriteInt16(fmt, 16, 0);
                Check(ac.Initialize(0, unchecked((int)0x88000000) | (_pc ? 0x00020000 : 0), 2_000_000, 0, fmt, IntPtr.Zero));
                var cid = typeof(ICapture).GUID;
                Check(ac.GetService(ref cid, out cap));
                var cc = (ICapture)cap;
                Check(ac.Start());
                _ready.Set();
                var buf = new short[Rate];
                var clock = System.Diagnostics.Stopwatch.StartNew();
                long sent = 0;
                while (!_stop)
                {
                    Thread.Sleep(15);
                    int n = 0;
                    while (cc.GetNextPacketSize(out uint packet) is var hr && packet > 0)
                    {
                        Check(hr);
                        Check(cc.GetBuffer(out var data, out uint frames, out uint flags, out _, out _));
                        int take = Math.Min((int)frames, buf.Length - n);
                        if ((flags & 2) != 0) Array.Clear(buf, n, take); else Marshal.Copy(data, buf, n, take);
                        Check(cc.ReleaseBuffer(frames));
                        n += take;
                        if (n == buf.Length) break;
                    }
                    // когда на ПК тихо, Windows не присылает ничего — дополняем тишиной, чтобы время записи совпадало с настоящим
                    long due = clock.ElapsedMilliseconds * Rate / 1000 - Rate / 5;
                    if (_pc && n == 0 && sent < due) { n = (int)Math.Min(due - sent, buf.Length); Array.Clear(buf, 0, n); }
                    if (n == 0) continue;
                    sent += n;
                    _got(buf, n);
                }
                ac.Stop();
            }
            catch (Exception e)
            {
                Log.Info((_pc ? "pc sound: " : "mic: ") + e.Message);
                Error = e is COMException { HResult: unchecked((int)0x80070005) } ? "Windows не даёт доступ к микрофону: Параметры → Конфиденциальность → Микрофон → «Классические приложения»" : "Звук недоступен: " + e.Message;
            }
            finally
            {
                _ready.Set();
                if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
                foreach (var o in new[] { cap, client, dev, en }) if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
            }
        }

        static void Check(int hr) { if (hr < 0) throw new COMException("wasapi 0x" + hr.ToString("X8"), hr); }

        /// <summary>16 бит моно → WAV.</summary>
        public static byte[] Wav(short[] x)
        {
            var o = new byte[44 + x.Length * 2];
            void Tag(int at, string s) { for (int i = 0; i < 4; i++) o[at + i] = (byte)s[i]; }
            void I32(int at, int v) => BitConverter.TryWriteBytes(o.AsSpan(at), v);
            void I16(int at, short v) => BitConverter.TryWriteBytes(o.AsSpan(at), v);
            Tag(0, "RIFF"); I32(4, 36 + x.Length * 2); Tag(8, "WAVE"); Tag(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, 1); I32(24, Rate); I32(28, Rate * 2); I16(32, 2); I16(34, 16); Tag(36, "data"); I32(40, x.Length * 2);
            Buffer.BlockCopy(x, 0, o, 44, x.Length * 2);
            return o;
        }
    }
}
