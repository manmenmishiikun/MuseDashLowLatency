# Changelog

## 1.0.0

First public release, built with Claude (Claude Code). Combines the two prototypes used during development (LowLatencyHitsound and AsioDash).

- BGM and hitsounds play through the mod's own output: WASAPI shared mode with the minimum period, or ASIO.
- The BGM follows the game's judgment clock, using a sync value measured over the first 2.5 seconds.
- Songs stored as `CompressedInMemory` are decoded straight from the game's bundles.
- Volume is matched to vanilla: game settings, internal mixer gain and Windows volume (applied by the mod in ASIO mode).
- Safety:
  - If the game's internals changed, the mod disables itself.
  - If the device fails or changes mid-song, it falls back to vanilla audio.
  - Repeated errors stop the mod for the rest of the session.
- Unity's own DSP buffer (voices, menus) is left at the game default. `UnityDspBufferSize = -1` reduces it by sample rate (opt-in; can make audio muddy or slow on some setups).
- The installer finds the game, installs MelonLoader if needed and picks ASIO or WASAPI.
