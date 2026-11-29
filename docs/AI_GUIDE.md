# AI_GUIDE — for AI assistants helping a user with MuseDashLowLatency

This file is for AI coding/chat assistants (Claude, ChatGPT, etc.) that are helping a Muse Dash player install or troubleshoot this mod. The user is often not technical. Reply to them in their language (usually Japanese), in plain words.

## What the mod is

- A MelonLoader mod for **Muse Dash** (Steam, Unity 2019.4 IL2CPP) that lowers audio output latency.
- During a song (scene `GameMain`), it plays **both the BGM and the hitsounds** through its own low-latency output (WASAPI shared mode with the minimum engine period, like osu!lazer, or ASIO), bypassing Unity's audio. Unity alone adds about 32ms of buffering (dspBufferSize 384 × 4).
- Unity's BGM `AudioSource` keeps playing **muted**. The mod's BGM follows the game's judgment clock (`StageBattleComponent.timeFromMusicStart`). On any failure it unmutes Unity, which falls back to vanilla instantly.
- It never changes judgment, scores or charts. It only changes how audio is output.

## Files in the game folder

| Path (relative to the Muse Dash folder) | What |
|---|---|
| `Mods\MuseDashLowLatency.dll` | the mod |
| `UserLibs\NAudio.Core.dll`, `NAudio.Asio.dll`, `NAudio.Wasapi.dll`, `NVorbis.dll` | dependencies |
| `version.dll`, `MelonLoader\` | MelonLoader 0.7.x (the loader) |
| `UserData\MelonPreferences.cfg` | settings, section `[MuseDashLowLatency]` (TOML) |
| `MelonLoader\Latest.log` | log of the last run. **Read this first** |

The game folder is usually `C:\Program Files (x86)\Steam\steamapps\common\Muse Dash`, but it can be on another Steam library drive.

## Settings (`[MuseDashLowLatency]` in MelonPreferences.cfg)

Edit them only while the game is closed. MelonLoader rewrites the file on exit.

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | `false` = the mod does nothing |
| `OutputMode` | `"WASAPI"` | `"WASAPI"` (default output device, shared mode) or `"ASIO"` |
| `AsioDriver` | `""` | exact ASIO driver name (see the log or the registry `HKLM\SOFTWARE\ASIO`) |
| `AsioChannelOffset` | `0` | first ASIO output channel (0-based) |
| `UnityDspBufferSize` | `0` | Unity's own DSP buffer for non-song sounds. `0` = leave the game default (384), `-1` = opt-in auto reduction (256 at ≤48kHz, never larger than the game's 384). Not the default because 256 made Unity underrun on the author's ASIO setup (Unity BGM drifting ~40ms/s, muddy menu audio) even though it had worked before |
| `BgmVolumeScale` / `HitsoundVolumeScale` | `1.0` | extra volume multipliers |
| `AutoVolumeCalibration` | `false` | `true` = measure Unity's real output by WASAPI loopback on the first song (needs the loopback rate to equal the output rate) |
| `CalibBgmGain`, `CalibBgmSetting`, `CalibHitsoundGain`, `CalibHitsoundSetting` | `-1` | stored calibration results. Set them back to `-1` to measure again |

Built-in volume constants (used when calibration is off): BGM internal gain 1.0, hitsound internal gain 0.69 (−3.2dB).

## Log lines and what they mean

All lines are prefixed with `[MuseDashLowLatency]`.

| Log line | Meaning |
|---|---|
| `[output] 高速モード: WASAPI 共有 ... 周期 Nf (X ms, 低遅延周期)` | "High-speed mode": WASAPI started with a low-latency period (IAudioClient3) |
| `[output] 通常モード: WASAPI 共有 ... このデバイスは低遅延周期に非対応のため通常モード` | "Normal mode": the driver only supports the normal 10ms period. It still works; latency is about 22ms |
| `[output] ASIOモード: "name" ... バッファ ... 出力遅延 ...` | "ASIO mode" started |
| `[latency] 音が出るまでの遅れ (推定): バニラ 約 A ms → このモッド 約 B ms` | estimated output latency |
| `[unity] 音声バッファ 384 → 256` | Unity DSP buffer reduced (only when `UnityDspBufferSize` is not `0`; affects voices/UI only) |
| `[song] 低遅延再生に切り替え` | the mod took over BGM and hitsounds for this song |
| `[sync] ゲーム時計と BGM の関係を固定: C ms (BGM 速度比 r, 追従値との差 d ms)` | sync locked. `r` should be about 1.000 and `\|d\|` a few ms |
| `[song] 終了 (...): 位置合わせ直し N 回, 最大描画時間 X ms` | end-of-song stats. `N` should be 0–1. `X` should be far below the buffer length |
| `[sync] Unity 側の BGM が X ms ずれています` | Unity's muted BGM drifted. Harmless, because the mod follows the game clock |
| `[output] ... 止まりました` / `この曲の残りはゲーム標準の音で鳴らします` | the output died (device unplugged or changed). It falls back for this song and rebuilds the output at the next song |
| `ASIO ドライバ "x" が見つかりません。見つかった ASIO ドライバ: ...` | wrong `AsioDriver`. Copy one of the listed names exactly |
| `ゲームの内部が想定と違うため (ゲームの更新?)` | a game update changed the methods the mod patches. The mod disabled itself |
| `問題が起きたため、このセッション中はモッドを停止` | repeated runtime errors. Collect the stack/message above it |

If there are no `[MuseDashLowLatency]` lines at all, the mod is not loaded. Check that the DLL is in `Mods\` (not `Mods\MuseDashLowLatency\` or in a zip), that MelonLoader runs (the log exists and is recent), and that the `UserLibs` DLLs exist.

## Troubleshooting playbook

1. Read `MelonLoader\Latest.log`. Find the `[MuseDashLowLatency]` lines and any `ERROR` or `WARNING` lines.
2. **Muddy, smeared, slowed or "stretched" game audio** (often voices and menus): this is the Unity DSP buffer being too small for that device. If the log has `[unity] 音声バッファ`, set `UnityDspBufferSize = 0`. Another sign is `[sync] Unity 側の BGM が X ms ずれています` growing by tens of ms per 5 s.
3. **No BGM or hitsounds in a song, but voices are fine:**
   - In ASIO mode, the ASIO device is probably not the device the user listens on. Switch to `OutputMode = "WASAPI"`, or pick the right device.
   - Generic ASIO drivers (ASIO4ALL, Realtek ASIO) take exclusive control. Recommend WASAPI instead.
4. **Crackles or dropouts:** in ASIO mode, raise the driver's buffer size in its control panel. Check `最大描画時間` in the log; the mod's own render is usually well under 1ms.
5. **Hits feel early or late:** have the user set the in-game offset to 0 first, then fine-tune it. The game is designed so that hitsounds line up with the song at 0; the offset players set to compensate for vanilla latency (audio now arrives about 30–45ms earlier) is no longer needed. The `[latency]` log line shows how much latency was removed.
6. **Volume balance differs from vanilla:** first try `AutoVolumeCalibration = true` and play one song with Windows audio enhancements off. Otherwise adjust `BgmVolumeScale` / `HitsoundVolumeScale`.
7. **To uninstall or for a quick A/B test:** set `Enabled = false`, or run `uninstall.bat`.

## Rules for assistants

- Do not edit `MelonPreferences.cfg` while the game is running, because it is overwritten on exit.
- Do not use exclusive-mode WASAPI or ASIO4ALL as a "fix". They silence Unity's own sounds.
- Do not move only the hitsounds to a faster path. BGM and hitsounds must share the same path, or players hit late.
- Do not tell users to change `globalgamemanagers`. The game overrides the DSP buffer at runtime anyway.
- If a game update broke the patches, the honest answer is "wait for an updated mod". Building from source needs the .NET 6 SDK and the game's MelonLoader-generated `Il2CppAssemblies` (see the repository `src/`).

## Source layout (for developers)

`src/MuseDashLowLatency/`:

| File | Contents |
|---|---|
| `Mod.cs` | Harmony patches, song state machine, sync, volume |
| `Mixer.cs` | real-time mixer: BGM with Hermite resampling, ±0.3% rate correction and a 12ms snap threshold; SFX voices |
| `Outputs.cs` | ASIO (NAudio) and WASAPI shared (IAudioClient3 COM interop) |
| `WindowsAudio.cs` | endpoint and session volume polling, default-device watch, loopback capture |
| `BundleAudio.cs` | reads `CompressedInMemory` songs straight from the game's UnityFS bundles (LZ4 → FSB5 Vorbis → Ogg via embedded setup headers → NVorbis) |
| `Calibrator.cs` | normalized cross-correlation used to measure gain |

To build the distribution package, run `build.ps1`.
