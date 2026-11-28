using System;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MuseDashLowLatency
{
    /// <summary>
    /// Windows 側の音量 (既定デバイスの音量スライダー・ミュート・音量ミキサーの Muse Dash 音量) と
    /// 既定の再生デバイスの変更を監視する。
    /// ASIO は Windows の音量を通らないので、ASIO のときはこの倍率を自前で掛ける。
    /// 音量の自動測定 (ループバック録音) は Windows の音量を掛けた後の音なので、その分を割り戻すのにも使う。
    /// </summary>
    internal static class WindowsVolume
    {
        public static volatile float Gain = 1f;
        /// <summary>MMDeviceEnumerator の生成を直列化するロック (自前の COM 定義と NAudio が同時に作ると衝突する)。</summary>
        public static readonly object ComLock = new();
        public static volatile string DefaultDeviceId = "";
        public static volatile string DefaultDeviceName = "";
        private static Thread _thread;

        public static void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop) { IsBackground = true, Name = "MuseDashLowLatency.Volume" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        private static void Loop()
        {
            int pid = Process.GetCurrentProcess().Id;
            MMDeviceEnumerator en = null;
            string last = null;
            int fails = 0;
            while (true)
            {
                try
                {
                    if (en == null) lock (ComLock) en = new MMDeviceEnumerator();
                    using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    var ev = dev.AudioEndpointVolume;
                    float endpoint = ev.Mute ? 0f : (float)Math.Pow(10, ev.MasterVolumeLevel / 20.0);
                    float session = 1f;
                    var sessions = dev.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var s = sessions[i];
                        if (s.GetProcessID != pid) continue;
                        var sv = s.SimpleAudioVolume;
                        session = sv.Mute ? 0f : sv.Volume;
                        break;
                    }
                    Gain = endpoint * session;
                    DefaultDeviceId = dev.ID;
                    DefaultDeviceName = dev.FriendlyName;
                    string info = $"{dev.FriendlyName} {ev.MasterVolumeLevel:F1}dB{(ev.Mute ? " ミュート" : "")} アプリ音量 {session:F2}";
                    if (info != last) { Mod.Log.Msg($"[windows] 既定の再生デバイス: {info} (倍率 {Gain:F4})"); last = info; }
                    fails = 0;
                }
                catch (Exception e)
                {
                    // 一時的な失敗 (デバイス切り替え中など) は黙ってやり直す。続く場合だけ警告
                    if (++fails == 5) { Mod.Log.Warning("[windows] 音量の取得に失敗し続けています: " + e.Message); last = "err"; }
                    try { en?.Dispose(); } catch { }
                    en = null;
                }
                Thread.Sleep(300);
            }
        }
    }

    /// <summary>既定デバイスのループバック録音 (Windows が実際に出している音、左チャンネル)。</summary>
    internal sealed class Loopback : IDisposable
    {
        private readonly WasapiLoopbackCapture _cap;
        private readonly float[] _ring = new float[192000 * 4];
        private long _total;
        private readonly object _lock = new();
        public int SampleRate { get; }

        public Loopback()
        {
            MMDeviceEnumerator en;
            lock (WindowsVolume.ComLock) en = new MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _cap = new WasapiLoopbackCapture(dev);
            var fmt = _cap.WaveFormat;
            SampleRate = fmt.SampleRate;
            int ch = fmt.Channels;
            bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt is WaveFormatExtensible && fmt.BitsPerSample == 32);
            if (!isFloat || fmt.BitsPerSample != 32) throw new Exception($"未対応のループバック形式 {fmt}");
            _cap.DataAvailable += (s, a) =>
            {
                lock (_lock)
                {
                    for (int i = 0; i + 4 <= a.BytesRecorded; i += 4 * ch)
                    {
                        _ring[_total % _ring.Length] = BitConverter.ToSingle(a.Buffer, i);
                        _total++;
                    }
                }
            };
            _cap.StartRecording();
        }

        /// <summary>直近 n サンプルを返す。まだ足りなければ null。</summary>
        public float[] Last(int n)
        {
            lock (_lock)
            {
                if (_total < n) return null;
                var r = new float[n];
                long st = _total - n;
                for (int i = 0; i < n; i++) r[i] = _ring[(st + i) % _ring.Length];
                return r;
            }
        }

        public void Dispose()
        {
            try { _cap.StopRecording(); _cap.Dispose(); } catch { }
        }
    }
}
