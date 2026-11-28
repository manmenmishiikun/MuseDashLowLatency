# Third-party notices

## Redistributed in this package

| Component | Version | License | Files |
|---|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) (c) Mark Heath & contributors | 2.2.1 | MIT | `UserLibs/NAudio.Core.dll`, `NAudio.Asio.dll`, `NAudio.Wasapi.dll` |
| [NVorbis](https://github.com/NVorbis/NVorbis) (c) Andrew Ward | 0.10.5 | MIT | `UserLibs/NVorbis.dll` |

## Embedded data

`MuseDashLowLatency.dll` embeds a table of Vorbis setup headers (`vorbis_setups.bin`). The mod needs these headers to decode songs that the game stores as FMOD FSB5 Vorbis.

- The headers were generated from the codebook data of [libvorbis](https://github.com/xiph/vorbis), Copyright (c) 2002-2020 Xiph.org Foundation. libvorbis is under the BSD 3-Clause license (text below).
- They were generated with [python-fsb5](https://github.com/HearthSim/python-fsb5) (MIT). The tool is not redistributed.

```
Copyright (c) 2002-2020 Xiph.org Foundation

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

- Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.

- Redistributions in binary form must reproduce the above copyright
notice, this list of conditions and the following disclaimer in the
documentation and/or other materials provided with the distribution.

- Neither the name of the Xiph.org Foundation nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL THE FOUNDATION
OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Not redistributed

- [MelonLoader](https://github.com/LavaGang/MelonLoader) (Apache License 2.0). `install.bat` downloads the official v0.7.3 release from GitHub only when it is missing.
- HarmonyX and Il2CppInterop are provided by MelonLoader.
- Muse Dash and all of its assets are (c) PeroPeroGames. No game data is included.
