using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using NAudio.Wave;

namespace MuseDashLowLatency
{
    /// <summary>
    /// 出力スレッド (ASIO / WASAPI) から呼ばれるミキサー。BGM (時刻同期付き) + 効果音ボイス。
    /// 形式: 出力デバイスのサンプルレート / 2ch / float。
    /// メモリ確保を一切しない (音切れの原因になるため)。
    /// </summary>
    internal sealed class Mixer : IWaveProvider
    {
        public readonly int Rate;
        public WaveFormat WaveFormat { get; }

        public Mixer(int rate)
        {
            Rate = rate;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        }

        /// <summary>出力側で Windows の音量を掛けるか (ASIO は Windows の音量を通らないので true)。</summary>
        public volatile bool ApplyWindowsVolume;

        // ---- BGM (メインスレッドが書き込み、出力スレッドが読む) ----
        private volatile float[] _bgm;          // Rate / ステレオ インターリーブ
        private volatile bool _bgmPlaying;
        private volatile float _bgmVolume;
        // 目標再生位置(秒) = システム時刻(秒) + _lead  (メインスレッドが推定して更新)
        private double _lead = double.NaN;
        private double _pos = double.NaN;       // 現在位置 (フレーム, 小数)
        private double _errFilt;

        // 統計・死活監視
        public int Snaps;
        public double MaxRenderMs;
        private long _lastRenderTicks;
        /// <summary>最後に出力スレッドが音を要求してからの秒数。</summary>
        public double SecondsSinceRender =>
            _lastRenderTicks == 0 ? double.PositiveInfinity
                : (Stopwatch.GetTimestamp() - Interlocked.Read(ref _lastRenderTicks)) / (double)Stopwatch.Frequency;

        private sealed class Voice { public float[] Data; public int Pos; public float Vol; }
        private readonly Voice[] _voices = new Voice[64];
        private readonly ConcurrentQueue<Voice> _pending = new();

        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        public void SetBgm(float[] data) { _bgm = data; _pos = double.NaN; }
        public void SetBgmState(bool playing, float volume) { _bgmPlaying = playing; _bgmVolume = volume; }
        public void SetLead(double lead) => Interlocked.Exchange(ref _lead, lead);
        public void PlaySfx(float[] data, float vol)
        {
            if (data != null && data.Length > 0) _pending.Enqueue(new Voice { Data = data, Vol = vol });
        }
        public void StopAll()
        {
            SetBgmState(false, 0); SetBgm(null);
            while (_pending.TryDequeue(out _)) { }
            for (int i = 0; i < _voices.Length; i++) _voices[i] = null;
        }

        // ASIO (NAudio) 用
        public unsafe int Read(byte[] buffer, int offset, int count)
        {
            fixed (byte* bp = &buffer[offset]) Render((float*)bp, count / 8);
            return count;
        }

        /// <summary>frames フレーム分のステレオ float を o に書く。</summary>
        public unsafe void Render(float* o, int frames)
        {
            long t0 = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _lastRenderTicks, t0);
            int n = frames * 2;
            new Span<float>(o, n).Clear();

            RenderBgm(o, frames);

            while (_pending.TryDequeue(out var nv))
                for (int i = 0; i < _voices.Length; i++)
                    if (_voices[i] == null) { _voices[i] = nv; break; }

            for (int vi = 0; vi < _voices.Length; vi++)
            {
                var v = _voices[vi];
                if (v == null) continue;
                int cnt = Math.Min(n, v.Data.Length - v.Pos);
                fixed (float* s = &v.Data[v.Pos])
                    for (int i = 0; i < cnt; i++) o[i] += s[i] * v.Vol;
                v.Pos += cnt;
                if (v.Pos >= v.Data.Length) _voices[vi] = null;
            }

            float mg = ApplyWindowsVolume ? WindowsVolume.Gain : 1f;
            for (int i = 0; i < n; i++)
            {
                float s = o[i] * mg;
                o[i] = s > 1f ? 1f : (s < -1f ? -1f : s);
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            if (ms > MaxRenderMs) MaxRenderMs = ms;
        }

        private unsafe void RenderBgm(float* o, int frames)
        {
            var data = _bgm;
            if (data == null || !_bgmPlaying) { _errFilt = 0; return; }
            int total = data.Length / 2;

            double lead = Interlocked.CompareExchange(ref _lead, 0, 0);
            if (double.IsNaN(lead)) { _pos = double.NaN; return; }
            double target = (Now + lead) * Rate;
            if (double.IsNaN(_pos)) { _pos = target; _errFilt = 0; }
            double err = target - _pos;
            if (Math.Abs(err) > 0.012 * Rate)           // 12ms 以上ずれたら位置を合わせ直す
            {
                _pos = target; _errFilt = 0; err = 0; Snaps++;
            }
            _errFilt += (err - _errFilt) * 0.05;
            // ±0.3% 以内の速度補正で滑らかに追従 (0.5 秒で誤差を解消する目安)
            double rate = 1.0 + Math.Clamp(_errFilt / (0.5 * Rate), -0.003, 0.003);

            float vol = _bgmVolume;
            double p = _pos;
            fixed (float* d = data)
            {
                for (int f = 0; f < frames; f++, p += rate)
                {
                    int i = (int)Math.Floor(p);
                    if (i < 1 || i + 2 >= total) continue;     // 範囲外は無音 (曲の前後)
                    float t = (float)(p - i);
                    for (int c = 0; c < 2; c++)
                    {
                        float y0 = d[(i - 1) * 2 + c], y1 = d[i * 2 + c], y2 = d[(i + 1) * 2 + c], y3 = d[(i + 2) * 2 + c];
                        o[f * 2 + c] += Hermite(y0, y1, y2, y3, t) * vol;
                    }
                }
            }
            _pos = p;
        }

        internal static float Hermite(float y0, float y1, float y2, float y3, float t)
        {
            float c1 = 0.5f * (y2 - y0);
            float c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3;
            float c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
            return ((c3 * t + c2) * t + c1) * t + y1;
        }

        /// <summary>任意レート/チャンネルの PCM を (このミキサーのレート, ステレオ) へ変換 (Hermite 補間)。</summary>
        public float[] Convert(float[] src, int ch, int rate)
        {
            int frames = src.Length / ch;
            if (rate == Rate && ch == 2) return src;
            long outFrames = (long)frames * Rate / rate;
            var dst = new float[outFrames * 2];
            double step = (double)rate / Rate;
            for (long f = 0; f < outFrames; f++)
            {
                double pos = f * step;
                int i = (int)pos;
                float t = (float)(pos - i);
                for (int c = 0; c < 2; c++)
                {
                    int sc = ch == 1 ? 0 : c;
                    float S(int k) => src[Math.Clamp(k, 0, frames - 1) * ch + sc];
                    dst[f * 2 + c] = rate == Rate ? S(i) : Hermite(S(i - 1), S(i), S(i + 1), S(i + 2), t);
                }
            }
            return dst;
        }
    }
}
