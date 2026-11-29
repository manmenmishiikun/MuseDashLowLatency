# MuseDashLowLatency

An unofficial mod that **greatly reduces audio latency** in Muse Dash: the delay from pressing a key until you hear the hitsound, and the delay until you actually hear the music. Playing with hitsounds on feels much more natural.

During a song, the mod takes **only the BGM and the hitsounds** away from the game's usual audio engine (Unity) and plays them directly through a low-latency path. This is the same idea that the rhythm game osu! uses.
Judgment, scoring and charts are not touched at all. The only thing that changes is how quickly the sound reaches your ears.

> [!NOTE]
> This is an unofficial mod. **Use it at your own risk.** The author generally does not provide individual support.
> If you run into trouble, see [Troubleshooting](#troubleshooting) and [Ask an AI](#ask-an-ai) below.

**Contents**
[What this mod changes and what it doesn't](#what-this-mod-changes-and-what-it-doesnt) /
[How much faster?](#how-much-faster) /
[Install](#install) /
[Check that it works](#check-that-it-works) /
[ASIO mode](#asio-mode-for-people-with-an-audio-interface) /
[Settings that reduce latency further](#settings-that-reduce-latency-further) /
[Settings](#settings) /
[FAQ](#faq) /
[Troubleshooting](#troubleshooting) /
[Update and uninstall](#update-and-uninstall) /
[How it works](#how-it-works-in-short)

---

## What this mod changes and what it doesn't

**It changes:** how quickly the in-song BGM and hitsounds reach your ears (only the audio output).

**It does not change:**
- the judgment clock or timing windows
- note positions, speed or charts
- input handling
- score calculation or submission (the mod runs entirely on your PC and makes no network connections at all)
- song length or sound quality (it plays the game's own audio data as is)
- sounds other than the song (character voices, menu sounds and so on are still played by the game itself)

The effect is roughly the same as switching to lower-latency audio hardware.
The game is designed so that hitsounds line up with the song at an offset of 0.
With the latency gone, the offset you used to compensate for it is no longer needed, so **set the offset to 0 first**, then fine-tune it if something feels off.
(For reference, 0 felt just right on the author's setup in ASIO mode.)

Mods are not officially supported by the developers of Muse Dash. Use mods at your own risk.

---

## How much faster?

How much latency is removed depends on your PC and on the device you listen through.
The installer recommends the mode that suits your setup.

These are **estimated** output latencies at 48kHz. They do not include input or display latency.

| | Output latency | vs vanilla |
|---|---|---|
| Vanilla (no mod) | ~50ms | — |
| Mod, **Normal mode** | ~22ms | **~30ms faster** |
| Mod, **High-speed mode** * | ~5–10ms | ~40ms faster |
| Mod, **ASIO mode** ** | ~6ms | **~45ms faster** |

\* A calculated value. It has not yet been tested on a device that meets this condition.
\*\* Measured on the author's setup (ASIO buffer of 96 samples). ASIO speed depends on the driver's buffer setting (see [ASIO mode](#asio-mode-for-people-with-an-audio-interface)).

### The three modes

| Mode | When | How it is chosen |
|---|---|---|
| **Normal mode** | The basic mode. Works on any PC | Automatic |
| **High-speed mode** | Same mechanism as Normal mode, but if the driver of the device you listen through supports it, Windows' audio processing runs faster to cut latency further | Automatic (used whenever the device supports it) |
| **ASIO mode** | The fastest mode, for people who have an audio interface connected and listen through it | Chosen in the installer |

Whether you get Normal or High-speed mode depends on your device. You don't need to choose it yourself.

- You should clearly feel the difference. On the author's setup, the keypress sound and the hitsound became almost simultaneous.
- The difference between Normal mode and ASIO mode (about 15ms) was also clearly noticeable in play on the author's setup.
- The actual estimate for your PC is written to the log when the game starts (see [Check that it works](#check-that-it-works)).
- Whether you get High-speed mode depends on your PC and driver, and you can only tell from the log. Even Normal mode cuts about 30ms.

## Requirements

- Windows 10 / 11
- Muse Dash (Steam version)
- [MelonLoader](https://github.com/LavaGang/MelonLoader) 0.7.x: the standard tool for loading mods into Unity games, used by most Muse Dash mods (installed automatically)
- (First time only) an internet connection: used to download MelonLoader and for MelonLoader's first-run setup

No special hardware is needed. With an audio interface that has an ASIO driver, you can cut latency even further.

---

## Install

1. **Close the game.**
2. Extract the zip.
3. Double-click **`install.bat`** in the extracted folder.
   - If you see "Windows protected your PC", click "More info" → "Run anyway".
   - It finds Muse Dash automatically. If MelonLoader is missing, it installs it automatically.
   - On a PC with ASIO drivers, it asks whether to use ASIO. If it finds the driver for the device you are listening through, it marks it as "**recommended for your setup**", so **normally you can just press Enter**. (If nothing is recommended, Enter selects Normal / High-speed mode.)
4. **Launch Muse Dash from Steam as usual.**
   - If MelonLoader was just installed, **the first launch takes a few minutes** (wait while the screen stays black).
   - A black window (the MelonLoader console) opens together with the game. Closing it also closes the game, so leave it open.
5. **Set the in-game offset to 0 first.**
   - The game is designed so that hitsounds line up with the song at 0, so 0 is the starting point once the latency is gone.
   - If something feels off, fine-tune it from there.
   - For reference: on the author's setup (ASIO mode), 0 felt just right.

That's it. From now on, just launch the game normally and the mod is active.

### Installing manually

If you don't use `install.bat`, install MelonLoader 0.7.x first, then copy the files like this:

```
Mods\MuseDashLowLatency.dll   → <Muse Dash folder>\Mods\
UserLibs\*.dll (4 files)      → <Muse Dash folder>\UserLibs\
```

To open the Muse Dash folder, right-click the game in Steam → "Manage" → "Browse local files".

---

## Check that it works

If lines like these appear in the black window shown at startup (the MelonLoader console), or in
`<Muse Dash folder>\MelonLoader\Latest.log`, the mod is working. The log messages are in Japanese.

```
[MuseDashLowLatency] [output] 通常モード: WASAPI 共有 48000Hz 2ch float, 周期 480f (10.00ms ...)
[MuseDashLowLatency] [latency] 音が出るまでの遅延 (推定): バニラ 約 54ms → このmod 約 22ms (約 32ms 短縮 ...)
```

- After `[output]`, the first line shows the current mode: `通常モード` (Normal), `高速モード` (High-speed) or `ASIOモード` (ASIO).
- The second line is the estimated latency: vanilla → this mod (reduction).

When you start a song, these lines appear (switched to low-latency playback / game clock and BGM locked together):

```
[MuseDashLowLatency] [song] 低遅延再生に切り替え
[MuseDashLowLatency] [sync] ゲーム時計と BGM の関係を固定: ...
```

---

## ASIO mode (for people with an audio interface)

ASIO is available with audio interface drivers (Roland, Steinberg, Focusrite, MOTU, RME, YAMAHA and so on).
It is a path that also bypasses Windows' audio processing. When the conditions are right, it is about 15ms faster than Normal mode.

- Use it **only if you normally listen through that device**. ASIO audio comes out of that device regardless of Windows' default playback device.
- **Generic ASIO drivers** such as `ASIO4ALL` or `Realtek ASIO` are **not recommended**. They take exclusive control of the device, so the game's voices and sound from other software may stop playing.
- **ASIO speed depends on the driver's buffer setting.** We recommend setting it to **about 128–256 samples** in the driver's control panel. If the buffer stays large (512 or more), ASIO may be no faster than Normal mode, or even slower. If the sound crackles because the buffer is too small, raise it one step at a time.
- If you start the game with the audio interface unplugged, the mod automatically runs in Normal mode (or High-speed mode on supported devices). You don't need to change the settings back.
- If the sound comes out of unexpected outputs, change the output channel with the `AsioChannelOffset` setting.

The installer marks the ASIO driver whose name matches the device currently playing sound as "recommended for your setup".
On some models the names don't match and nothing is recommended. You can still choose a driver by typing its number.

To switch modes, run `install.bat` again or edit the settings file described below.
If ASIO can't be used for some reason, the mod automatically falls back to Normal / High-speed mode, and if that also fails, to the same audio output as vanilla.

## Settings that reduce latency further

This mod only reduces latency at the audio output. Reviewing your other settings improves the feel even more.
These are general recommendations. **They may not be optimal for every setup**, so if something feels off after a change, change it back.

**In-game settings**

| Setting | Recommended | Why |
|---|---|---|
| V-Sync | Off | With V-Sync on, the game waits for the screen refresh, which delays the hitsound after your input |
| Frame rate limit | Unlimited (or high) | Hitsounds are triggered once per frame, so a higher frame rate plays them sooner. If your PC gets hot or loud, use a value at or above your monitor's refresh rate |

**Windows sound settings** (Settings → System → Sound → the output device you use)

| Setting | Recommended | Why |
|---|---|---|
| Format (sample rate) | 48000 Hz | This is the value the mod was tested with. Very high values such as 192000 Hz only add processing load and don't reduce latency |
| Audio enhancements | Off | Extra sound processing can add latency |
| Spatial audio (Windows Sonic / Dolby Atmos, etc.) | Off | Same as above |

**Devices and connections**

- **Wired earphones or headphones** are recommended. Bluetooth devices have large latency of their own (often 100ms or more), which this mod can't reduce.
- A **keyboard polling rate** of 1000Hz or more is recommended. Typical gaming keyboards use 1000Hz, but cheap ones may use 125Hz (up to 8ms of delay).
- Connect your audio interface directly to a USB port on the PC, not through a USB hub.
- In ASIO mode, set the driver buffer to **about 128–256 samples** (see [ASIO mode](#asio-mode-for-people-with-an-audio-interface)).

**Other**

- Setting the Windows power plan to "High performance" (on a laptop, plug it in and use "Best performance") may reduce audio dropouts and stutter.
- If crackles or dropouts bother you, the free diagnostic tool "LatencyMon" can show which driver is causing them.

## Settings

You can change settings in the `[MuseDashLowLatency]` section of `<Muse Dash folder>\UserData\MelonPreferences.cfg`. **Always close the game before editing.** If you edit while the game is running, your changes are overwritten when the game exits.
**If you don't need to change anything, leave it as is.**

| Setting | Default | Description |
|---|---|---|
| `Enabled` | `true` | `false` makes the mod do nothing (same as vanilla) |
| `OutputMode` | `"WASAPI"` | `"WASAPI"` = Normal / High-speed mode (chosen automatically for your device) / `"ASIO"` = ASIO mode |
| `AsioDriver` | `""` | The ASIO driver to use in ASIO mode. If empty, the log lists the available drivers |
| `AsioChannelOffset` | `0` | ASIO output channel (0 = ch 1-2, 2 = ch 3-4 …) |
| `UnityDspBufferSize` | `0` | The game's own audio buffer (voices, menus, etc.). `0` = keep the game default (recommended), `-1` = reduce automatically (voices become slightly faster, but audio may sound muddy on some setups) |
| `BgmVolumeScale` | `1.0` | Fine-tunes the BGM volume |
| `HitsoundVolumeScale` | `1.0` | Fine-tunes the hitsound volume |
| `AutoVolumeCalibration` | `false` | Set to `true` only if the volume balance differs from vanilla (the mod measures the actual volume during the first song) |

Settings starting with `Calib` store automatic measurement results. You don't need to touch them.

---

## FAQ

**Q. Is the sound included in streams and recordings (OBS, etc.)?**
In Normal and High-speed mode, it is included as before.
In ASIO mode, the BGM and hitsounds don't pass through Windows, so they are **not** captured by OBS "Desktop Audio" or "Application Audio Capture" (only the game's own sounds, such as voices, are captured).
Capture them with your audio interface's loopback feature, or switch to Normal mode (`OutputMode = "WASAPI"`) when streaming or recording.

**Q. Does it help with Bluetooth earphones?**
Yes, it still cuts about 30ms. But the Bluetooth latency itself (often 100ms or more) remains, so it won't feel as good as wired.

**Q. Can I use it together with other mods?**
It should generally work with mods that don't deal with audio output (not every combination has been tested).
Songs from mods that add custom charts (such as CustomAlbums) have not been tested. If this mod can't load a song, that song alone automatically plays with the normal (vanilla) audio.

**Q. Does it slow down my PC?**
Generating the audio takes less than 1ms each time, so there is almost no effect on frame rate.
During a song, the song's audio (tens of MB) is kept in memory.

**Q. Do the in-game volume settings and Windows volume still work?**
Yes. The mod applies the in-game volume settings, the Windows volume slider and Muse Dash's volume in the Volume Mixer so that the result matches vanilla. The Windows volume slider works even in ASIO mode.

**Q. Do sounds other than the song (voices, menus) get faster?**
This mod directly plays only the in-song BGM and hitsounds. Voices and menu sounds are played by the game itself, so by default they are the same as vanilla (stability comes first). With `UnityDspBufferSize = -1`, the game's own audio buffer is reduced to make them slightly faster, but on some setups the audio may become muddy or slow.

**Q. Can I use it on Steam Deck / Mac / Linux?**
It has only been tested on Windows. Other platforms are not supported.

---

## Troubleshooting

First, try **restarting the game**. If that doesn't help, see the table below.

| Problem | Fix |
|---|---|
| You just want vanilla back | Run `uninstall.bat`, or set `Enabled = false` |
| Hits feel early or late | Set the in-game offset to 0 first, then fine-tune it |
| No BGM or hitsounds | If you just changed the playback device, leave the song once and it recovers. In ASIO mode, check that the ASIO device is the one you listen on |
| ASIO feels slower than Normal mode | Lower the buffer in the driver's control panel (about 128–256 samples) |
| Audio sounds muddy or "stretched" | Check that `UnityDspBufferSize = 0` (the default) |
| Crackles or dropouts | ASIO mode: raise the driver buffer one step / Normal or High-speed mode: try closing other audio software |
| BGM is missing from streams or recordings | This is how ASIO mode works (see [FAQ](#faq)) |
| Volume balance differs from vanilla | Set `AutoVolumeCalibration = true` and play one song, or adjust `BgmVolumeScale` / `HitsoundVolumeScale` |
| No `[MuseDashLowLatency]` lines at all in the log | The mod isn't loaded. Check that `MuseDashLowLatency.dll` is directly inside the `Mods` folder and that the 4 dlls are in `UserLibs` |
| The installer closes immediately or shows an error | Make sure you extracted the zip before running it. If it still fails, follow [Installing manually](#installing-manually) |
| The mod stopped working after a game update | If the log says the game's internals are not as expected (`ゲームの内部が想定と違う`), the mod has stopped itself automatically (the game still plays as vanilla). Wait for a new version |

When the mod detects a problem, it is designed to **automatically fall back to the game's normal audio** (the sound basically never stays silent).
If you unplug a device or switch the default playback device mid-song, the rest of that song plays with the game's normal audio, and the mod recovers automatically from the next song.

### Ask an AI

If you can use an AI assistant such as Claude or ChatGPT (especially one that can read files on your PC),
letting the AI help with installation or problems is the fastest way. You can use a message like this:

```
I'm using the unofficial Muse Dash mod "MuseDashLowLatency".
Please read README_EN.md and docs/AI_GUIDE.md in this folder, then check
<Muse Dash folder>\MelonLoader\Latest.log and help me solve
(describe your problem here).
```

`docs/AI_GUIDE.md` explains the mod's structure, settings and how to read the log, written for AI assistants.

---

## Update and uninstall

**Update:** extract the new version's zip and run `install.bat` (it overwrites the old files). Your settings are kept.

**Uninstall:** run `uninstall.bat`.
- MelonLoader itself stays installed (other mods may be using it).
- To remove everything including MelonLoader, close the game and delete `version.dll` and the `MelonLoader` folder from the game folder (you can also delete the `Mods`, `UserLibs` and `UserData` folders if you don't need them).

---

## How it works (in short)

- Vanilla Muse Dash plays sound through Unity's (the game engine's) audio processing and then Windows' audio processing. Unity holds about 32ms of audio in its buffers, which is most of the latency.
- During songs only, this mod plays **both the BGM and the hitsounds** through its own low-latency path (the same approach as osu!lazer).
- The key point is that the BGM and hitsounds always use **the same path**. If only one of them got faster, they would drift apart and throw off your timing.
- Unity's BGM keeps playing in the background **muted**. If something goes wrong, unmuting it instantly returns to vanilla.
- The BGM playback position is locked to the game's **judgment clock**.
- Volume reflects both the in-game volume settings and the Windows volume so that it matches vanilla.

For more detail, see [docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md) (Japanese) and [docs/AI_GUIDE.md](docs/AI_GUIDE.md) (English, technical).

## Tested on

- Windows 11 / Muse Dash 6.9.0 / MelonLoader 0.7.3
- Roland OCTA-CAPTURE (ASIO mode and Normal mode)

Other setups have not been tested. Please understand that testing has been limited.

## Author and credits

- Author: **Shiikun**
- This mod was built through AI-assisted coding with Anthropic's AI "Claude" (Claude Code). Claude did much of the design, research and implementation, and the author tested and tuned it in real play.

## License

- This mod: MIT License ([LICENSE](LICENSE))
- Libraries and other components used: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
- Muse Dash is a work of PeroPeroGames. This mod is not affiliated with them. No game data is included.
