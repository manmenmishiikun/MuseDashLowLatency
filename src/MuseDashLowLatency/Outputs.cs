using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.Wave;

namespace MuseDashLowLatency
{
    /// <summary>音の出口 (ASIO または WASAPI 共有モード)。</summary>
    internal interface IOutput : IDisposable
    {
        Mixer Mixer { get; }
        /// <summary>ログ用の説明 (デバイス名・バッファなど)。</summary>
        string Description { get; }
        /// <summary>このmodの経路の推定出力遅延 (ms)。</summary>
        double LatencyMs { get; }
        /// <summary>Windows の共有ミキサーを通らないか (ASIO = true)。</summary>
        bool BypassesWindowsMixer { get; }
        /// <summary>出力が止まった (デバイスが外れた等)。</summary>
        bool Dead { get; }
    }

    // ===================================================================================
    //  ASIO
    // ===================================================================================
    internal sealed class AsioOutput : IOutput
    {
        public Mixer Mixer { get; private set; }
        public string Description { get; private set; }
        public double LatencyMs { get; private set; }
        public bool BypassesWindowsMixer => true;
        public bool Dead { get; private set; }

        private Thread _thread;
        private readonly ManualResetEventSlim _quit = new();

        public static string[] DriverNames()
        {
            try { return AsioOut.GetDriverNames(); } catch { return Array.Empty<string>(); }
        }

        public AsioOutput(string driver, int channelOffset)
        {
            Exception error = null;
            var ready = new ManualResetEventSlim();
            // ASIO ドライバは STA スレッドで作る必要がある
            _thread = new Thread(() =>
            {
                AsioOut asio = null;
                try
                {
                    asio = new AsioOut(driver) { ChannelOffset = channelOffset };
                    int rate = 48000;
                    foreach (int r in new[] { 48000, 44100, 96000, 88200, 192000 })
                        if (asio.IsSampleRateSupported(r)) { rate = r; break; }
                    Mixer = new Mixer(rate) { ApplyWindowsVolume = true };
                    asio.Init(Mixer);
                    asio.PlaybackStopped += (s, e) => Dead = true;
                    asio.Play();
                    LatencyMs = (asio.PlaybackLatency + asio.FramesPerBuffer) * 1000.0 / rate;
                    Description = $"ASIOモード: \"{driver}\" {rate}Hz バッファ {asio.FramesPerBuffer}f ({asio.FramesPerBuffer * 1000.0 / rate:F2}ms), " +
                                  $"ドライバ申告の出力遅延 {asio.PlaybackLatency}f ({asio.PlaybackLatency * 1000.0 / rate:F2}ms)";
                }
                catch (Exception e)
                {
                    error = e;
                    try { asio?.Dispose(); } catch { }
                    asio = null;
                }
                ready.Set();
                if (asio == null) return;
                _quit.Wait();
                try { asio.Stop(); asio.Dispose(); } catch { }
            }) { IsBackground = true, Name = "MuseDashLowLatency.ASIO" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!ready.Wait(8000)) throw new Exception("ASIO ドライバの起動が 8 秒以内に終わりませんでした");
            if (error != null) throw error;
        }

        public void Dispose()
        {
            _quit.Set();
            _thread?.Join(2000);
        }
    }

    // ===================================================================================
    //  WASAPI 共有モード (osu!lazer の「実験的 WASAPI」と同じ方式)
    //  既定の再生デバイスに、Windows が許す最小の周期 (IAudioClient3) で書き込む。
    //  共有モードなので、ゲーム本体の音 (ボイス等) や他のアプリの音と普通に共存する。
    // ===================================================================================
    internal sealed unsafe class WasapiOutput : IOutput
    {
        public Mixer Mixer { get; private set; }
        public string Description { get; private set; }
        public double LatencyMs { get; private set; }
        public bool BypassesWindowsMixer => false;
        public bool Dead { get; private set; }

        private int _channels;
        private bool _isFloat;
        private uint _bufferFrames;
        private IAudioClient3 _client;
        private IAudioRenderClient _render;
        private IntPtr _event;
        private Thread _thread;
        private volatile bool _running = true;

        public WasapiOutput()
        {
            Exception error = null;
            var ready = new ManualResetEventSlim();
            // COM オブジェクトは描画スレッド自身で作る (別スレッドの COM を使い回さない)
            _thread = new Thread(() =>
            {
                try { Init(); }
                catch (Exception e) { error = e; }
                ready.Set();
                if (error == null) RenderLoop();
                else Cleanup();
            }) { IsBackground = true, Name = "MuseDashLowLatency.WASAPI", Priority = ThreadPriority.Highest };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
            if (!ready.Wait(8000)) throw new Exception("WASAPI の初期化が 8 秒以内に終わりませんでした");
            if (error != null) throw error;
        }

        private void Init()
        {
            // NAudio と同じ COM クラスを別の型で定義すると衝突するので、CLSID から直接作る
            IMMDeviceEnumerator enumerator;
            lock (WindowsVolume.ComLock)   // NAudio 側と同時に作ると COM の型の取り違えが起きるので直列化
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            Check(enumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var device), "既定の再生デバイスの取得");
            var iid = typeof(IAudioClient3).GUID;
            // IAudioClient3 は Windows 10 以降なら必ずある (MelonLoader 自体が Windows 10 以降が前提)
            Check(device.Activate(ref iid, 0x17 /*CLSCTX_ALL*/, IntPtr.Zero, out var obj), "IAudioClient3 の取得");
            const bool hasClient3 = true;
            _client = (IAudioClient3)obj;

            Check(_client.GetMixFormat(out var fmtPtr), "GetMixFormat");
            try
            {
                var fmt = Marshal.PtrToStructure<WaveFormatEx>(fmtPtr);
                int rate = (int)fmt.nSamplesPerSec;
                _channels = fmt.nChannels;
                _isFloat = fmt.wFormatTag == 3 ||
                           (fmt.wFormatTag == 0xFFFE && fmt.cbSize >= 22 &&
                            Marshal.PtrToStructure<Guid>(fmtPtr + 24) == new Guid("00000003-0000-0010-8000-00aa00389b71"));
                if (fmt.wBitsPerSample != 32 && !(fmt.wBitsPerSample == 16 && !_isFloat))
                    throw new Exception($"未対応のミックス形式 ({fmt.wBitsPerSample}bit)");
                if (!_isFloat && fmt.wBitsPerSample != 16)
                    throw new Exception("未対応のミックス形式 (32bit 整数)");
                _bits = fmt.wBitsPerSample;
                if (_channels < 1) throw new Exception("チャンネル数が 0");

                const uint EVENTCALLBACK = 0x00040000;
                bool lowLatency = false;
                uint period = 0;
                if (hasClient3 && _client.GetSharedModeEnginePeriod(fmtPtr, out uint defP, out _, out uint minP, out _) == 0 && minP > 0 && minP < defP)
                {
                    if (_client.InitializeSharedAudioStream(EVENTCALLBACK, minP, fmtPtr, IntPtr.Zero) == 0)
                    { lowLatency = true; period = minP; }
                }
                if (!lowLatency)
                {
                    // 通常の共有モード (このデバイスは 10ms 周期が最小)
                    Check(_client.Initialize(0 /*SHARED*/, EVENTCALLBACK, 0, 0, fmtPtr, IntPtr.Zero), "Initialize");
                    _client.GetDevicePeriod(out long def, out _);
                    period = (uint)(def * rate / 10_000_000);
                }
                Check(_client.GetBufferSize(out _bufferFrames), "GetBufferSize");
                double streamLat = _client.GetStreamLatency(out long lat) == 0 ? lat / 10000.0 : 0;
                Mixer = new Mixer(rate) { ApplyWindowsVolume = false };   // Windows の音量は Windows 自身が掛ける
                LatencyMs = _bufferFrames * 1000.0 / rate + streamLat;
                Description = $"{(lowLatency ? "高速モード" : "通常モード")}: WASAPI 共有 {rate}Hz {_channels}ch {(_isFloat ? "float" : _bits + "bit")}, " +
                              $"周期 {period}f ({period * 1000.0 / rate:F2}ms{(lowLatency ? ", 低遅延周期" : ", このデバイスは低遅延周期に非対応のため通常モード")}), " +
                              $"バッファ {_bufferFrames}f ({_bufferFrames * 1000.0 / rate:F2}ms), ストリーム遅延 {streamLat:F2}ms";
            }
            finally { Marshal.FreeCoTaskMem(fmtPtr); }

            _event = CreateEventW(IntPtr.Zero, false, false, null);
            Check(_client.SetEventHandle(_event), "SetEventHandle");
            var riid = typeof(IAudioRenderClient).GUID;
            Check(_client.GetService(ref riid, out var rc), "GetService");
            _render = (IAudioRenderClient)rc;

            Check(_render.GetBuffer(_bufferFrames, out _), "GetBuffer");
            _render.ReleaseBuffer(_bufferFrames, 2 /*SILENT*/);
            _stereo = new float[_bufferFrames * 2];
            Check(_client.Start(), "Start");
        }

        private int _bits;
        private float[] _stereo;

        private void RenderLoop()
        {
            uint taskIndex = 0;
            IntPtr mmcss = IntPtr.Zero;
            try { mmcss = AvSetMmThreadCharacteristicsW("Pro Audio", ref taskIndex); } catch { }
            try
            {
                while (_running)
                {
                    WaitForSingleObject(_event, 200);
                    if (!_running) break;
                    int hr = _client.GetCurrentPadding(out uint padding);
                    if (hr != 0) { Mod.Log?.Warning($"[output] WASAPI の出力が止まりました (0x{hr:X8})。デバイスが外れた/変わった可能性があります"); break; }
                    uint frames = _bufferFrames - padding;
                    if (frames == 0) continue;
                    hr = _render.GetBuffer(frames, out IntPtr buf);
                    if (hr != 0) { Mod.Log?.Warning($"[output] WASAPI GetBuffer 失敗 (0x{hr:X8})"); break; }

                    fixed (float* st = _stereo) Mixer.Render(st, (int)frames);
                    int ch = _channels;
                    if (_isFloat)
                    {
                        float* o = (float*)buf;
                        if (ch == 2) { fixed (float* st = _stereo) Buffer.MemoryCopy(st, o, frames * 8, frames * 8); }
                        else
                            for (int f = 0; f < frames; f++)
                            {
                                float l = _stereo[f * 2], r = _stereo[f * 2 + 1];
                                if (ch == 1) { o[f] = 0.5f * (l + r); continue; }
                                o[f * ch] = l; o[f * ch + 1] = r;
                                for (int c = 2; c < ch; c++) o[f * ch + c] = 0f;
                            }
                    }
                    else // 16bit 整数
                    {
                        short* o = (short*)buf;
                        for (int f = 0; f < frames; f++)
                        {
                            float l = _stereo[f * 2], r = _stereo[f * 2 + 1];
                            if (ch == 1) { o[f] = (short)(0.5f * (l + r) * 32767); continue; }
                            o[f * ch] = (short)(l * 32767); o[f * ch + 1] = (short)(r * 32767);
                            for (int c = 2; c < ch; c++) o[f * ch + c] = 0;
                        }
                    }
                    _render.ReleaseBuffer(frames, 0);
                }
            }
            catch (Exception e) { Mod.Log?.Warning("[output] WASAPI 描画スレッドのエラー: " + e.Message); }
            finally
            {
                Dead = true;
                if (mmcss != IntPtr.Zero) AvRevertMmThreadCharacteristics(mmcss);
                Cleanup();
            }
        }

        private void Cleanup()
        {
            try { _client?.Stop(); } catch { }
            try { if (_render != null) Marshal.ReleaseComObject(_render); } catch { }
            try { if (_client != null) Marshal.ReleaseComObject(_client); } catch { }
            _render = null; _client = null;
        }

        public void Dispose()
        {
            _running = false;
            if (_event != IntPtr.Zero) SetEvent(_event);
            _thread?.Join(1000);
        }

        private static void Check(int hr, string what)
        {
            if (hr != 0) throw new Exception($"{what} に失敗 (0x{hr:X8})");
        }

        // ---------------- interop ----------------

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormatEx
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        // IAudioClient + IAudioClient2 + IAudioClient3 の vtable をまとめて宣言
        [ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient3
        {
            [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
            // IAudioClient2
            [PreserveSig] int IsOffloadCapable(int category, out int capable);
            [PreserveSig] int SetClientProperties(IntPtr props);
            [PreserveSig] int GetBufferSizeLimits(IntPtr format, int eventDriven, out long min, out long max);
            // IAudioClient3
            [PreserveSig] int GetSharedModeEnginePeriod(IntPtr format, out uint defaultPeriod, out uint fundamentalPeriod, out uint minPeriod, out uint maxPeriod);
            [PreserveSig] int GetCurrentSharedModeEnginePeriod(out IntPtr format, out uint currentPeriod);
            [PreserveSig] int InitializeSharedAudioStream(uint streamFlags, uint periodInFrames, IntPtr format, IntPtr sessionGuid);
        }

        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioRenderClient
        {
            [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
            [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEventW(IntPtr attrs, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll")] private static extern bool SetEvent(IntPtr h);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("avrt.dll", CharSet = CharSet.Unicode)] private static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);
        [DllImport("avrt.dll")] private static extern bool AvRevertMmThreadCharacteristics(IntPtr h);
    }
}
