using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;
using AttacksController = Il2Cpp.AttacksController;
using GameAudioManager = Il2CppAssets.Scripts.PeroTools.Managers.AudioManager;
using DataHelper = Il2CppAssets.Scripts.Database.DataHelper;
using StageBattleComponent = Il2CppFormulaBase.StageBattleComponent;

[assembly: MelonInfo(typeof(MuseDashLowLatency.Mod), "MuseDashLowLatency", "1.0.0", "Shiikun")]
[assembly: MelonGame("PeroPeroGames", "MuseDash")]
[assembly: HarmonyDontPatchAll]   // パッチは自前で 1 つずつ当てる (失敗したら安全に無効化するため)

namespace MuseDashLowLatency
{
    /// <summary>
    /// 曲中の BGM とヒット音を、Unity (ゲームエンジン) の音声処理を通さず、自前の低遅延出力で直接鳴らす。
    /// osu! と同じ考え方: 「BGM とヒット音を同じ低遅延の経路で鳴らす」。
    ///
    /// - Unity 側の BGM はミュートしたまま再生を続けさせる (問題が起きたらミュートを外すだけでバニラに戻れる)
    /// - BGM の再生位置はゲームの判定時計 (StageBattleComponent.timeFromMusicStart) に合わせる
    /// - 音量はバニラと同じになるよう、ゲーム内部の倍率と Windows の音量を反映する
    /// </summary>
    public sealed class Mod : MelonMod
    {
        public const string Version = "1.0.0";
        internal static MelonLogger.Instance Log;
        internal static Mixer Mix => _out?.Mixer;

        // ---- 設定 (UserData/MelonPreferences.cfg の [MuseDashLowLatency]) ----
        private static MelonPreferences_Category _cat;
        private static MelonPreferences_Entry<bool> _enabled, _autoCalib;
        private static MelonPreferences_Entry<string> _mode, _asioDriver;
        private static MelonPreferences_Entry<int> _asioChannelOffset, _unityDsp;
        private static MelonPreferences_Entry<float> _bgmScale, _sfxScale;
        private static MelonPreferences_Entry<float> _calBgmGain, _calBgmSetting, _calSfxGain, _calSfxSetting;

        // ゲーム内部の音量倍率 (v1.0.0 時点で測定した値)。BGM は bgm.volume 以外に減衰なし、ヒット音は -3.2dB。
        private const double DefaultBgmChainGain = 1.0;
        private const double DefaultSfxChainGain = 0.69;

        // ---- 出力 ----
        private static IOutput _out;
        private static string _outDeviceId;     // WASAPI: 起動時の既定デバイス
        private static int _restarts;
        private static bool _disabled;          // 致命的な問題 → このセッション中は何もしない
        private static int _errors;

        // ---- 曲中の状態 ----
        private enum Phase { Loading, Idle, MeasureBgm, WaitResult, Takeover, Fallback, Failed }
        private static Phase _phase;
        private static bool _inGame;
        private static IntPtr _clipPtr;
        private static float[] _bgmPcm;
        private static int _clipFreq;
        private static double _leadEst;
        private static AudioSource _mutedSource;
        private static Task<float[]> _loadTask;
        private static bool _leadTracking;

        // ---- 音量 ----
        private static readonly Dictionary<int, double> BgmGainCache = new();
        private static readonly Dictionary<int, double> SfxGainCache = new();
        private static double _bgmChainGain = double.NaN;
        private static float _measureEnd, _nextGrab;
        private static readonly List<(float[] outp, long endFrame, float vol)> _bgmGrabs = new();
        private static Task<double> _bgmTask;
        private static readonly List<(float[] pcm, float vol, float t)> _sfxPending = new();
        private static readonly List<double> _sfxResults = new();
        private static int _sfxAttempts;
        private static Task<List<double>> _sfxTask;
        private static readonly List<(float[] outp, float[] pcm, float vol)> _sfxGrabs = new();
        private static Loopback _loop;
        private static bool _loopFailed;

        private static readonly Dictionary<IntPtr, float[]> SfxCache = new();
        [ThreadStatic] private static int _attackDepth;

        private static int Key(float v) => (int)Math.Round(v * 1000);

        // =====================================================================
        //  起動
        // =====================================================================

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;
            var cat = _cat = MelonPreferences.CreateCategory("MuseDashLowLatency");
            _enabled = cat.CreateEntry("Enabled", true,
                description: "true = 有効 / false = 無効 (バニラと同じ動作)");
            _mode = cat.CreateEntry("OutputMode", "WASAPI",
                description: "音の出し方。\"WASAPI\" = 通常モード / 高速モード (どの PC でも動く。機器が対応していれば自動で高速モード) / \"ASIO\" = ASIO ドライバのあるオーディオインターフェース向け (さらに低遅延)");
            _asioDriver = cat.CreateEntry("AsioDriver", "",
                description: "OutputMode = \"ASIO\" のときに使うドライバ名。空欄なら起動ログに候補一覧を表示します");
            _asioChannelOffset = cat.CreateEntry("AsioChannelOffset", 0,
                description: "ASIO の出力チャンネル (0 = 1-2ch, 2 = 3-4ch ...)");
            _unityDsp = cat.CreateEntry("UnityDspBufferSize", 0,
                description: "ゲーム本体 (ボイス・メニュー等) の音声バッファ。0 = ゲームの標準のまま (おすすめ) / -1 = 自動で小さく (ボイスが少し速くなるが、環境によって音が濁る) / それ以外 = その値");
            _bgmScale = cat.CreateEntry("BgmVolumeScale", 1.0f,
                description: "BGM 音量の微調整倍率 (1.0 = バニラと同じ)");
            _sfxScale = cat.CreateEntry("HitsoundVolumeScale", 1.0f,
                description: "ヒット音音量の微調整倍率 (1.0 = バニラと同じ)");
            _autoCalib = cat.CreateEntry("AutoVolumeCalibration", false,
                description: "true = 最初の曲でゲームの実際の音量を録音して測る (通常は不要。音量バランスがおかしいときだけ)");
            _calBgmGain = cat.CreateEntry("CalibBgmGain", -1f, description: "自動測定の結果 (触らなくて OK。-1 = 未測定)");
            _calBgmSetting = cat.CreateEntry("CalibBgmSetting", -1f, description: "自動測定の結果 (触らなくて OK)");
            _calSfxGain = cat.CreateEntry("CalibHitsoundGain", -1f, description: "自動測定の結果 (触らなくて OK。-1 = 未測定)");
            _calSfxSetting = cat.CreateEntry("CalibHitsoundSetting", -1f, description: "自動測定の結果 (触らなくて OK)");
            if (_calBgmGain.Value > 0) BgmGainCache[Key(_calBgmSetting.Value)] = _calBgmGain.Value;
            if (_calSfxGain.Value > 0) SfxGainCache[Key(_calSfxSetting.Value)] = _calSfxGain.Value;
            SavePrefs();   // 設定項目を cfg に書き出しておく (ユーザーが編集できるように)

            Log.Msg($"MuseDashLowLatency v{Version} / ゲーム {Application.version} / Unity {Application.unityVersion}");
            if (!_enabled.Value) { Log.Msg("無効になっています (Enabled = false)。ゲームは通常どおり動作します"); _disabled = true; return; }

            if (!ApplyPatches()) { _disabled = true; return; }
            WindowsVolume.Start();
            StartOutput();
        }

        private bool ApplyPatches()
        {
            // ヒット音と BGM は必ず同じ経路で鳴らす必要がある。ヒット音の横取りが出来ないなら何もしない。
            try
            {
                HarmonyInstance.CreateClassProcessor(typeof(Patch_Attacks)).Patch();
                HarmonyInstance.CreateClassProcessor(typeof(Patch_Hitsound)).Patch();
            }
            catch (Exception e)
            {
                Log.Error("ゲームの内部が想定と違うため (ゲームの更新?)、このmodは無効になります。ゲームは通常どおり動作します: " + e.Message);
                try { HarmonyInstance.UnpatchSelf(); } catch { }
                return false;
            }
            try { HarmonyInstance.CreateClassProcessor(typeof(Patch_AudioReset)).Patch(); }
            catch (Exception e) { Log.Warning("Unity の音声バッファ設定は変更できません (機能に影響は小さい): " + e.Message); }
            return true;
        }

        private static void StartOutput()
        {
            StopOutput();
            string mode = (_mode.Value ?? "").Trim().ToUpperInvariant();
            if (mode == "ASIO")
            {
                var names = AsioOutput.DriverNames();
                string list = names.Length == 0 ? "(なし)" : "\"" + string.Join("\", \"", names) + "\"";
                string want = (_asioDriver.Value ?? "").Trim();
                if (want.Length == 0)
                    Log.Warning($"[output] OutputMode = \"ASIO\" ですが AsioDriver が空です。見つかった ASIO ドライバ: {list}");
                else
                {
                    string match = Array.Find(names, n => string.Equals(n, want, StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                        Log.Warning($"[output] ASIO ドライバ \"{want}\" が見つかりません。見つかった ASIO ドライバ: {list}");
                    else
                    {
                        try { _out = new AsioOutput(match, _asioChannelOffset.Value); }
                        catch (Exception e) { Log.Warning($"[output] ASIO \"{match}\" を開けませんでした: {e.Message}"); }
                    }
                }
                if (_out == null) Log.Warning("[output] ASIO の代わりに WASAPI (通常モード / 高速モード) を使います");
            }
            else if (mode != "WASAPI")
                Log.Warning($"[output] OutputMode \"{_mode.Value}\" は不明です。WASAPI を使います");

            if (_out == null)
            {
                try { _out = new WasapiOutput(); }
                catch (Exception e)
                {
                    Log.Error("[output] 音声出力を開けませんでした。このセッションではmodは何もしません (ゲームは通常どおり): " + e.Message);
                    _out = null;
                    return;
                }
            }
            _outDeviceId = null;
            SfxCache.Clear();   // サンプルレートが変わり得るので作り直す
            Log.Msg("[output] " + _out.Description);
            LogLatencyEstimate();
        }

        private static void StopOutput()
        {
            var o = _out;
            _out = null;
            try { o?.Dispose(); } catch { }
        }

        private static void LogLatencyEstimate()
        {
            try
            {
                int ur = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
                double unityBuf = 384 * 4 * 1000.0 / ur;     // ゲームが設定する Unity の DSP バッファ (384 x 4)
                double mine = _out.LatencyMs;
                // バニラの経路 = Unity の内部バッファ + Windows の共有ミキサー (WASAPI)。
                // 共有ミキサー部分は、WASAPI モードなら自分の経路と同等以上、ASIO なら一般的な値 (約 20ms) とみなす。
                double windows = _out.BypassesWindowsMixer ? 20.0 : Math.Max(mine, 10.0);
                double vanilla = unityBuf + windows;
                Log.Msg($"[latency] 音が出るまでの遅延 (推定): バニラ 約 {vanilla:F0}ms → このmod 約 {mine:F0}ms " +
                        $"(約 {vanilla - mine:F0}ms 短縮。入力・画面の遅延は含まない)");
            }
            catch { }
        }

        public override void OnApplicationQuit()
        {
            RestoreUnityBgm();
            StopOutput();
        }

        /// <summary>致命的な問題: このセッション中はバニラに戻す。</summary>
        private static void Disable(string why)
        {
            if (_disabled) return;
            _disabled = true;
            Log.Error($"問題が起きたため、このセッション中はmodを停止してバニラの音に戻します: {why}");
            RestoreUnityBgm();
            try { Mix?.StopAll(); } catch { }
            _phase = Phase.Failed;
        }

        // =====================================================================
        //  シーン・曲
        // =====================================================================

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (_disabled) return;
            bool nowInGame = sceneName == "GameMain";
            if (_inGame && !nowInGame) EndSong("scene change");
            _inGame = nowInGame;
            if (nowInGame) EnsureOutputHealthy();
        }

        /// <summary>曲の合間に、出力が止まっていたり既定デバイスが変わっていたら作り直す。</summary>
        private static void EnsureOutputHealthy()
        {
            bool need = _out == null || _out.Dead || DeviceChanged();
            if (!need || _restarts >= 5) return;
            _restarts++;
            Log.Msg("[output] 出力を作り直します" + (DeviceChanged() ? " (既定の再生デバイスが変わったため)" : ""));
            StartOutput();
        }

        private static bool DeviceChanged()
        {
            if (_out == null || _out.BypassesWindowsMixer) return false;
            string cur = WindowsVolume.DefaultDeviceId;
            if (string.IsNullOrEmpty(cur)) return false;
            if (_outDeviceId == null) { _outDeviceId = cur; return false; }
            return cur != _outDeviceId;
        }

        private static bool Takeover => _inGame && _phase == Phase.Takeover && !_disabled && _out != null;

        private static void EndSong(string why)
        {
            if (Mix != null && _clipPtr != IntPtr.Zero)
                Log.Msg($"[song] 終了 ({why}): 位置合わせ直し {Mix.Snaps} 回, 最大描画時間 {Mix.MaxRenderMs:F3}ms");
            RestoreUnityBgm();
            try { Mix?.StopAll(); if (Mix != null) { Mix.Snaps = 0; Mix.MaxRenderMs = 0; } } catch { }
            _clipPtr = IntPtr.Zero; _bgmPcm = null; _loadTask = null; _leadTracking = false; _cValid = false;
            _phase = Phase.Idle;
            _bgmGrabs.Clear(); _bgmTask = null;
        }

        private static void RestoreUnityBgm()
        {
            try { if (_mutedSource != null) _mutedSource.mute = false; } catch { }
            _mutedSource = null;
        }

        /// <summary>曲の途中で出力が止まった: この曲の残りはバニラ (Unity) で鳴らす。</summary>
        private static void FallbackToUnity(string why)
        {
            if (_phase != Phase.Takeover) return;
            Log.Warning($"[output] {why}。この曲の残りはゲーム標準の音で鳴らします (次の曲で復帰を試みます)");
            RestoreUnityBgm();
            try { Mix?.StopAll(); } catch { }
            _phase = Phase.Fallback;
        }

        public override void OnUpdate()
        {
            if (!_inGame || _disabled || _out == null) return;
            try
            {
                if (_phase == Phase.Takeover)
                {
                    if (_out.Dead || _out.Mixer.SecondsSinceRender > 0.5) FallbackToUnity("音声出力が止まりました");
                    else if (DeviceChanged()) FallbackToUnity("既定の再生デバイスが変わりました");
                }
                TrackBgm();
                if (_autoCalib.Value) TrackSfxCalibration();
                _errors = 0;
            }
            catch (Exception e)
            {
                RestoreUnityBgm();
                if (++_errors >= 3) Disable(e.GetType().Name + ": " + e.Message);
                else Log.Warning("内部エラー (この曲はゲーム標準の音に戻します): " + e.Message);
                _phase = Phase.Fallback;
            }
        }

        // =====================================================================
        //  BGM
        // =====================================================================

        private static void TrackBgm()
        {
            var am = GameAudioManager.instance;
            var bgm = am != null ? am.bgm : null;
            if (bgm == null) return;
            var clip = bgm.clip;
            if (clip == null) return;

            if (clip.Pointer != _clipPtr)
            {
                if (_clipPtr != IntPtr.Zero) EndSong("clip change");
                _clipPtr = clip.Pointer;
                _clipFreq = clip.frequency;
                _bgmPcm = LoadBgm(clip);
                _phase = _bgmPcm != null ? Phase.Idle : (_loadTask != null ? Phase.Loading : Phase.Failed);
            }
            if (_phase == Phase.Loading)
            {
                if (_loadTask == null || !_loadTask.IsCompleted) return;
                var r = _loadTask.IsFaulted ? null : _loadTask.Result;
                if (_loadTask.IsFaulted) Log.Warning("[song] BGM の読み込みに失敗。この曲はゲーム標準の音で鳴らします: " + _loadTask.Exception?.InnerException?.Message);
                _loadTask = null;
                if (r == null) { _phase = Phase.Failed; return; }
                _bgmPcm = r;
                Mix.SetBgm(r);
                _phase = Phase.Idle;
            }
            if (_phase == Phase.Failed || _phase == Phase.Fallback) return;

            bool playing = bgm.isPlaying;
            float now = Time.realtimeSinceStartup;
            int volKey = Key(DataHelper.bgmVolume);

            if (playing) TrackLead(bgm); else _leadTracking = false;

            if (_phase == Phase.Idle && playing)
            {
                if (BgmGainCache.TryGetValue(volKey, out var g)) { _bgmChainGain = g; StartTakeover(); }
                else if (!_autoCalib.Value) { _bgmChainGain = DefaultBgmChainGain; StartTakeover(); }
                else
                {
                    _phase = Phase.MeasureBgm;
                    _measureEnd = now + 2.5f;
                    _nextGrab = now + 0.3f;
                    _bgmGrabs.Clear();
                    Log.Msg("[calib] BGM 音量を測定中 (曲の冒頭 2.5 秒はゲーム標準の音)");
                }
            }

            if (_phase == Phase.MeasureBgm)
            {
                if (playing && now >= _nextGrab && EnsureLoopback())
                {
                    _nextGrab = now + 0.25f;
                    long endFrame = (long)Math.Round((double)bgm.timeSamples * Mix.Rate / _clipFreq);
                    var outp = _loop.Last(Calibrator.N);
                    if (outp != null) _bgmGrabs.Add((outp, endFrame, bgm.volume * WindowsVolume.Gain));
                }
                if (now >= _measureEnd || _loopFailed)
                {
                    var grabs = _bgmGrabs.ToArray();
                    var pcm = _bgmPcm;
                    int rate = Mix.Rate;
                    _bgmTask = Task.Run(() => ComputeBgmGain(grabs, pcm, rate));
                    _phase = Phase.WaitResult;
                    StopLoopbackIfIdle();
                }
            }

            if (_phase == Phase.WaitResult && _bgmTask != null && _bgmTask.IsCompleted)
            {
                double g = _bgmTask.IsFaulted ? double.NaN : _bgmTask.Result;
                if (double.IsNaN(g))
                {
                    g = DefaultBgmChainGain;
                    Log.Warning($"[calib] BGM 音量を測定できませんでした。標準値 {g:F3} を使います");
                }
                else
                {
                    BgmGainCache[volKey] = g;
                    _calBgmGain.Value = (float)g; _calBgmSetting.Value = DataHelper.bgmVolume; SavePrefs();
                    Log.Msg($"[calib] BGM 内部倍率 = {g:F4} ({20 * Math.Log10(Math.Max(g, 1e-6)):F1}dB) 音楽音量設定 {DataHelper.bgmVolume:F3}");
                }
                _bgmChainGain = g;
                StartTakeover();
            }

            if (_phase != Phase.Takeover) return;

            if (playing)
            {
                if (!bgm.mute) bgm.mute = true;
                _mutedSource = bgm;
            }
            Mix.SetBgmState(playing, (float)(_bgmChainGain * bgm.volume * _bgmScale.Value));
        }

        // ---- 同期 ----
        // 曲の冒頭 2.5 秒は Unity の BGM 位置に追従 (ゲームが開始直後に位置を補正するため)。
        // 開始 1〜2.5 秒の区間で「ゲーム時計 - BGM 位置」= C を測り (正しい速さで進んでいることを確認)、以後は固定。
        // 固定後はゲーム時計 (判定の基準) だけに合わせるので、Unity 側の音声が詰まっても判定と BGM はずれない。
        private static double _syncC, _gameMinusSys, _lastDevLog, _acqStartSys;
        private static bool _cValid;
        private static readonly List<(double t, double gameT, double bgmPos)> _acq = new();

        private static void TrackLead(AudioSource bgm)
        {
            double sys = Mixer.Now;
            double bgmPos = (double)bgm.timeSamples / _clipFreq;
            double dt = Time.unscaledDeltaTime;
            var sbc = StageBattleComponent.instance;

            double inst0 = bgmPos - sys;
            bool fresh = !_leadTracking;
            if (fresh || Math.Abs(inst0 - _leadEst) > 0.05)
            {
                if (!fresh && !_cValid) Log.Msg($"[sync] BGM 位置のジャンプ ({(inst0 - _leadEst) * 1000:F0}ms) → 追従");
                _leadEst = inst0;
            }
            else _leadEst += (inst0 - _leadEst) * (1 - Math.Exp(-dt / 0.5));

            if (sbc == null) { _leadTracking = true; Mix.SetLead(_leadEst); return; }
            double gameT = sbc.timeFromMusicStart;

            double gms = gameT - sys;
            if (fresh || Math.Abs(gms - _gameMinusSys) > 0.05)
            {
                if (!fresh && _cValid) Log.Msg($"[sync] ゲーム時計のジャンプを検出 ({(gms - _gameMinusSys) * 1000:F0}ms) → 再同期");
                _gameMinusSys = gms;
            }
            else _gameMinusSys += (gms - _gameMinusSys) * (1 - Math.Exp(-dt / 0.3));
            _leadTracking = true;

            if (!_cValid)
            {
                if (fresh) { _acq.Clear(); _acqStartSys = sys; }
                double el = sys - _acqStartSys;
                if (el >= 1.0) _acq.Add((el, gameT, bgmPos));
                if (el >= 2.5 && _acq.Count >= 20)
                {
                    var a = _acq[0]; var b = _acq[_acq.Count - 1];
                    double slope = (b.bgmPos - a.bgmPos) / Math.Max(1e-6, b.gameT - a.gameT);
                    var cs = new List<double>();
                    foreach (var x in _acq) cs.Add(x.gameT - x.bgmPos);
                    double c = Calibrator.Median(cs);
                    if (Math.Abs(slope - 1) < 0.02 || el > 6.0)
                    {
                        _syncC = c; _cValid = true;
                        double diff = ((_gameMinusSys - _syncC) - _leadEst) * 1000;
                        Log.Msg($"[sync] ゲーム時計と BGM の関係を固定: {c * 1000:F1}ms (BGM 速度比 {slope:F4}, 追従値との差 {diff:F1}ms)" +
                                (Math.Abs(slope - 1) < 0.02 ? "" : " ※Unity 側の BGM の速さが異常"));
                    }
                    else { _acq.Clear(); _acqStartSys = sys - 1.0; }
                }
                Mix.SetLead(_leadEst);
                return;
            }

            double dev = (gameT - bgmPos) - _syncC;
            if (Math.Abs(dev) > 0.015 && sys - _lastDevLog > 5.0)
            {
                _lastDevLog = sys;
                Log.Msg($"[sync] Unity 側の BGM が {dev * 1000:F1}ms ずれています (このmodの BGM はゲーム時計に合わせたまま)");
            }
            Mix.SetLead(_gameMinusSys - _syncC);
        }

        private static void SavePrefs()
        {
            try { _cat.SaveToFile(false); } catch (Exception e) { Log.Warning("設定の保存に失敗: " + e.Message); }
        }

        private static void StartTakeover()
        {
            _phase = Phase.Takeover;
            Log.Msg($"[song] 低遅延再生に切り替え (BGM 倍率 {_bgmChainGain:F4})");
        }

        private static double ComputeBgmGain((float[] outp, long endFrame, float vol)[] grabs, float[] pcm, int rate)
        {
            var gains = new List<double>();
            foreach (var (outp, endFrame, vol) in grabs)
            {
                if (vol <= 0.001f) continue;
                long start = endFrame - Calibrator.N;
                var (g, c, lag) = Calibrator.Estimate(outp, pcm, start, -rate / 4, rate / 20);
                if (c > 0.7) gains.Add(g / vol);
                Log.Msg($"[calib]   BGM 相関 {c:F3} 倍率 {g / vol:F4} ずれ {lag * 1000.0 / rate:F1}ms");
            }
            double m = Calibrator.Median(gains);
            Log.Msg($"[calib] BGM 測定 {grabs.Length} 回中 有効 {gains.Count} 回");
            return gains.Count >= 3 ? m : double.NaN;
        }

        private static float[] LoadBgm(AudioClip clip)
        {
            var sw = Stopwatch.StartNew();
            var mix = Mix;
            float[] pcm = GetClipData(clip);
            if (pcm == null)
            {
                // 「圧縮したままメモリに置く」曲: ゲームのデータファイルから直接読んでデコード (別スレッド)
                string name = clip.name; long samples = clip.samples; int freq = clip.frequency, ch = clip.channels;
                Log.Msg($"[song] BGM {name} はデータファイルから直接読み込みます (loadType={clip.loadType})");
                _loadTask = Task.Run(() => DecodeFromBundle(mix, name, samples, freq, ch));
                return null;
            }
            var dev = mix.Convert(pcm, clip.channels, clip.frequency);
            mix.SetBgm(dev);
            Log.Msg($"[song] BGM {clip.name}: {clip.frequency}Hz {clip.channels}ch {clip.length:F1}s 変換 {sw.ElapsedMilliseconds}ms");
            return dev;
        }

        private static string _bundleDir;
        private static string[] _musicBundles;

        private static float[] DecodeFromBundle(Mixer mix, string clipName, long samples, int freq, int ch)
        {
            var sw = Stopwatch.StartNew();
            if (_musicBundles == null)
            {
                _bundleDir = System.IO.Path.Combine(Application.streamingAssetsPath, "aa", "StandaloneWindows64");
                _musicBundles = System.IO.Directory.GetFiles(_bundleDir, "*.bundle");
            }
            string key = clipName.EndsWith("_music") ? clipName.Substring(0, clipName.Length - 6) : clipName;
            var cands = new List<string>();
            string exact = System.IO.Path.Combine(_bundleDir, $"music_{key}_assets_all.bundle");
            if (System.IO.File.Exists(exact)) cands.Add(exact);
            foreach (var f in _musicBundles)
            {
                string fn = System.IO.Path.GetFileName(f);
                if (fn.Contains(key, StringComparison.OrdinalIgnoreCase) && !cands.Contains(f)) cands.Add(f);
            }
            // Unity が報告するサンプル数は FSB 内の値と僅かにずれることがあるので、最も近いものを選ぶ
            BundleAudio.FsbSample best = null; string bestPath = null; long bestDiff = long.MaxValue;
            void Scan(string path)
            {
                foreach (var node in BundleAudio.ReadResourceNodes(path))
                    foreach (var s in BundleAudio.FindFsbSamples(node))
                    {
                        if (s.Frequency != freq || s.Channels != ch) continue;
                        long diff = Math.Abs(s.Samples - samples);
                        if (diff < bestDiff) { bestDiff = diff; best = s; bestPath = path; }
                    }
            }
            foreach (var path in cands)
            {
                try { Scan(path); }
                catch (Exception e) { Log.Warning($"{System.IO.Path.GetFileName(path)}: {e.Message}"); }
            }
            long tol = Math.Max(4096, samples / 200);
            if (best == null || bestDiff > tol)
            {
                Log.Msg($"[song] {clipName}: 名前から見つからないため全曲を検索します");
                foreach (var path in _musicBundles)
                {
                    string fn = System.IO.Path.GetFileName(path);
                    if (!fn.StartsWith("music_", StringComparison.OrdinalIgnoreCase) || cands.Contains(path)) continue;
                    try { Scan(path); } catch { }
                }
            }
            if (best != null && bestDiff <= tol)
            {
                var pcm = BundleAudio.Decode(best);
                var dev = mix.Convert(pcm, ch, freq);
                Log.Msg($"[song] BGM {clipName}: {System.IO.Path.GetFileName(bestPath)} からデコード {sw.ElapsedMilliseconds}ms ({freq}Hz {ch}ch, サンプル数差 {bestDiff})");
                return dev;
            }
            Log.Warning($"[song] BGM {clipName} に一致する音声が見つかりません (候補 {cands.Count} 件)。この曲はゲーム標準の音で鳴らします");
            return null;
        }

        // =====================================================================
        //  ヒット音
        // =====================================================================

        private static void TrackSfxCalibration()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = _sfxPending.Count - 1; i >= 0; i--)
            {
                var p = _sfxPending[i];
                if (now - p.t < 0.15f) continue;
                _sfxPending.RemoveAt(i);
                if (!EnsureLoopback()) continue;
                var outp = _loop.Last(Calibrator.N);
                if (outp != null) _sfxGrabs.Add((outp, p.pcm, p.vol * WindowsVolume.Gain));
            }
            if (_sfxTask == null && _sfxGrabs.Count >= 6)
            {
                var grabs = _sfxGrabs.ToArray();
                _sfxGrabs.Clear();
                _sfxAttempts++;
                _sfxTask = Task.Run(() =>
                {
                    var r = new List<double>();
                    foreach (var (outp, pcm, vol) in grabs)
                    {
                        var (g, c, lag) = Calibrator.Estimate(outp, pcm, 0, -Calibrator.N, 0);
                        if (c > 0.5 && vol > 0.0001f) r.Add(g / vol);
                        Log.Msg($"[calib]   ヒット音 相関 {c:F3} 倍率 {g / Math.Max(vol, 1e-6f):F4}");
                    }
                    return r;
                });
            }
            if (_sfxTask != null && _sfxTask.IsCompleted)
            {
                if (!_sfxTask.IsFaulted) _sfxResults.AddRange(_sfxTask.Result);
                _sfxTask = null;
                StopLoopbackIfIdle();
                if (_sfxResults.Count >= 3)
                {
                    double g = Calibrator.Median(_sfxResults);
                    SfxGainCache[Key(DataHelper.sfxVolume)] = g;
                    _calSfxGain.Value = (float)g; _calSfxSetting.Value = DataHelper.sfxVolume; SavePrefs();
                    Log.Msg($"[calib] ヒット音 内部倍率 = {g:F4} ({20 * Math.Log10(Math.Max(g, 1e-6)):F1}dB) 効果音音量設定 {DataHelper.sfxVolume:F3} (有効 {_sfxResults.Count})");
                    _sfxResults.Clear();
                }
                else if (_sfxAttempts >= 4)
                {
                    SfxGainCache[Key(DataHelper.sfxVolume)] = DefaultSfxChainGain;
                    Log.Warning($"[calib] ヒット音の音量を測定できませんでした。標準値 {DefaultSfxChainGain:F3} を使います");
                }
            }
        }

        /// <summary>ヒット音の内部倍率。自動測定が有効で未測定なら null (= 測定のため Unity で鳴らす)。</summary>
        private static double? SfxGain()
        {
            if (SfxGainCache.TryGetValue(Key(DataHelper.sfxVolume), out var g)) return g;
            if (!_autoCalib.Value || _loopFailed) return DefaultSfxChainGain;
            return null;
        }

        private static bool EnsureLoopback()
        {
            if (_loop != null) return true;
            if (_loopFailed) return false;
            try
            {
                _loop = new Loopback();
                if (_loop.SampleRate != Mix.Rate)
                    throw new Exception($"Windows 側 {_loop.SampleRate}Hz とこのmodの出力 {Mix.Rate}Hz が違うため測定できません");
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[calib] 音量の自動測定はできません。標準値を使います: " + e.Message);
                _loop?.Dispose(); _loop = null; _loopFailed = true;
                return false;
            }
        }

        private static void StopLoopbackIfIdle()
        {
            if (_phase == Phase.MeasureBgm || _sfxPending.Count > 0 || _sfxTask != null || SfxGain() == null) return;
            _loop?.Dispose(); _loop = null;
        }

        // =====================================================================
        //  共通
        // =====================================================================

        /// <summary>AudioClip の PCM を取得 (Il2Cpp 配列から直接コピー)。読めない形式なら null。</summary>
        private static unsafe float[] GetClipData(AudioClip clip)
        {
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            int frames = clip.samples, ch = clip.channels;
            if (frames <= 0 || ch <= 0) return null;
            int len = frames * ch;
            var arr = new Il2CppStructArray<float>(len);
            if (!clip.GetData(arr, 0)) return null;
            var result = new float[len];
            byte* basePtr = (byte*)arr.Pointer;
            long maxLen = *(long*)(basePtr + 3 * IntPtr.Size);
            if (maxLen != len) { for (int i = 0; i < len; i++) result[i] = arr[i]; return result; }
            fixed (float* dst = result)
                Buffer.MemoryCopy(basePtr + 4 * IntPtr.Size, dst, (long)len * 4, (long)len * 4);
            return result;
        }

        private static float[] GetSfx(AudioClip clip)
        {
            if (SfxCache.TryGetValue(clip.Pointer, out var c)) return c;
            float[] r = null;
            try
            {
                var pcm = GetClipData(clip);
                if (pcm != null) r = Mix.Convert(pcm, clip.channels, clip.frequency);
            }
            catch (Exception e) { Log.Warning($"効果音 {clip.name} の変換に失敗 (この音はゲーム標準で鳴らします): {e.Message}"); }
            SfxCache[clip.Pointer] = r;
            return r;
        }

        private static bool IsAttackSource(AudioSource src)
        {
            if (src == null) return false;
            var ac = AttacksController.instance;
            if (ac == null) return false;
            IntPtr p = src.Pointer;
            return (ac.curHitAs != null && ac.curHitAs.Pointer == p)
                || (ac.curTouchAs != null && ac.curTouchAs.Pointer == p)
                || (ac.curLAs != null && ac.curLAs.Pointer == p)
                || (ac.curBassAs != null && ac.curBassAs.Pointer == p);
        }

        // =====================================================================
        //  Harmony パッチ
        // =====================================================================

        [HarmonyPatch(typeof(AttacksController), nameof(AttacksController.PlayOneShot))]
        private static class Patch_Attacks
        {
            private static void Prefix() => _attackDepth++;
            private static void Finalizer() => _attackDepth = Math.Max(0, _attackDepth - 1);
        }

        [HarmonyPatch(typeof(GameAudioManager), nameof(GameAudioManager.PlayOneShot),
            new[] { typeof(AudioSource), typeof(string), typeof(float) })]
        private static class Patch_Hitsound
        {
            private static bool Prefix(GameAudioManager __instance, AudioSource audioSource, string name, float volume)
            {
                try
                {
                    // BGM をこのmodで鳴らしているときだけ、ヒット音もこちらへ (経路を揃えてずれを防ぐ)
                    if (!Takeover) return true;
                    if (_attackDepth == 0 && !IsAttackSource(audioSource)) return true;
                    var buf = __instance.m_SfxBuffer;
                    if (buf == null || name == null || !buf.ContainsKey(name)) return true;
                    var pcm = GetSfx(buf[name]);
                    if (pcm == null) return true;
                    float srcVol = audioSource != null ? audioSource.volume : 1f;
                    float vol = volume * srcVol;

                    var g = SfxGain();
                    if (g == null)
                    {
                        // 自動測定中: Unity に鳴らさせて出力を測る (最初の数回だけ)
                        if (_sfxPending.Count < 8 && _sfxTask == null)
                            _sfxPending.Add((pcm, vol, Time.realtimeSinceStartup));
                        return true;
                    }
                    Mix.PlaySfx(pcm, (float)(vol * g.Value * _sfxScale.Value));
                    return false;
                }
                catch (Exception e) { Log.Warning("ヒット音: " + e.Message); return true; }
            }
        }

        // ゲームは起動直後に Unity の音声バッファを 384 に設定し直す。既定 (0) では触らない。
        // -1 (opt-in) ならボイス等の遅延を少し減らすため小さくする (サンプルレートに応じて約 20ms 以上)。
        // ただし 256 でも環境の状態次第で Unity の処理が間に合わず音が濁る/遅くなる例があったため、既定にはしない。
        [HarmonyPatch(typeof(AudioSettings), nameof(AudioSettings.Reset))]
        private static class Patch_AudioReset
        {
            private static void Prefix(ref AudioConfiguration config)
            {
                try
                {
                    int req = config.dspBufferSize;
                    int want = _unityDsp.Value;
                    if (want < 0)
                    {
                        int rate = config.sampleRate > 0 ? config.sampleRate : AudioSettings.outputSampleRate;
                        want = rate <= 48000 ? 256 : rate <= 96000 ? 512 : 1024;
                        if (want >= req) return;      // ゲームの値の方が小さい/同じなら触らない
                    }
                    if (want <= 0 || want == req) return;
                    config.dspBufferSize = want;
                    Log.Msg($"[unity] 音声バッファ {req} → {want}");
                }
                catch { }
            }
        }
    }
}
