#!/usr/bin/env bash
# Fetches pinned third-party sources into deps/. Bump the pins deliberately.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p deps && cd deps

FNA_TAG=26.12                                            # FNA + FNA3D/FAudio/Theorafile submodules
NETSTUB_REV=8ccb6c8f0fd34e4369e366d1153e5247f9e72fe7
STEAMWORKS_TAG=9.0.0                                     # exact version the game uses (SDK 1.39)
SDL3_TAG=release-3.4.22                                  # bundled in release builds
FFMPEG_TAG=n8.1.4                                        # minimal static decode-only build (WMV/WMA)

[ -d FNA ] || git clone --recursive --branch "$FNA_TAG" https://github.com/FNA-XNA/FNA.git
if [ ! -d FNA.NetStub ]; then
	git clone https://github.com/FNA-XNA/FNA.NetStub.git
	git -C FNA.NetStub checkout -q "$NETSTUB_REV"
fi
[ -d Steamworks.NET-$STEAMWORKS_TAG ] || git clone --depth 1 --branch "$STEAMWORKS_TAG" https://github.com/rlabrecque/Steamworks.NET.git Steamworks.NET-$STEAMWORKS_TAG
[ -d SDL3 ] || git clone --depth 1 --branch "$SDL3_TAG" https://github.com/libsdl-org/SDL.git SDL3
[ -d FFmpeg ] || git clone --depth 1 --branch "$FFMPEG_TAG" https://github.com/FFmpeg/FFmpeg.git FFmpeg
