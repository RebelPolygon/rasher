# Third-party components

Rasher's own code is MIT licensed (see `LICENSE`). It does not vendor third-party
sources; `scripts/fetch-deps.sh` downloads them at pinned versions. The `rasher` executable
carries every component's license and unpacks them into `rasher-data/licenses/` on first run.

| Component | License | Source |
|---|---|---|
| FNA | Ms-PL (LzxDecoder: Ms-PL/LGPL; Mono.Xna parts: MIT) | https://github.com/FNA-XNA/FNA |
| FNA.NetStub | Ms-PL | https://github.com/FNA-XNA/FNA.NetStub |
| FNA3D | zlib | https://github.com/FNA-XNA/FNA3D |
| FAudio | zlib | https://github.com/FNA-XNA/FAudio |
| Theorafile (libogg, libvorbis, libtheora) | zlib / BSD-3-Clause | https://github.com/FNA-XNA/Theorafile |
| FFmpeg n8.1.4 (libavformat, libavcodec, libavutil) | LGPL-2.1-or-later | https://github.com/FFmpeg/FFmpeg |
| SDL3 (release builds) | zlib | https://github.com/libsdl-org/SDL |
| .NET runtime (release builds) | MIT, plus its third-party notices | https://github.com/dotnet/runtime |
| Steamworks.NET 9.0.0 | MIT | https://github.com/rlabrecque/Steamworks.NET |
| Steamworks API (`libsteam_api.so`) | Valve Steamworks SDK terms | https://partner.steamgames.com/ |
| Mono.Cecil | MIT | https://github.com/jbevain/cecil |

**FFmpeg and the LGPL.** `librashervideo.so` (unpacked into `rasher-data/lib/`) statically links a decode-only FFmpeg
(configured with `--disable-everything` plus the ASF demuxer and WMV/WMA decoders; no GPL or
nonfree parts). The exact source tag is pinned in `scripts/fetch-deps.sh`, and
`scripts/build-video.sh` with `src/native/rashervideo.c` rebuilds the library. You can relink it
against a modified FFmpeg by changing the FFmpeg source and running that script.

Blood and Bacon is developed by Big Corporation. No part of the game is included in this
repository or in Rasher's build output.
