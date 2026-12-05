#!/usr/bin/env bash
# Copies Rasher's and every bundled component's license into $1.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DEPS="$ROOT/deps"
L="$1"
mkdir -p "$L"
cp "$ROOT/LICENSE" "$L/Rasher.LICENSE"
cp "$ROOT/THIRD-PARTY.md" "$L/"
for f in "$DEPS/FNA/licenses/"*; do cp "$f" "$L/FNA.$(basename "$f")"; done
cp "$DEPS/FNA.NetStub/LICENSE" "$L/FNA.NetStub.LICENSE"
cp "$DEPS/FNA/lib/FNA3D/LICENSE" "$L/FNA3D.LICENSE"
cp "$DEPS/FNA/lib/FAudio/LICENSE" "$L/FAudio.LICENSE"
for f in "$DEPS/FNA/lib/Theorafile/licenses/"*; do cp "$f" "$L/Theorafile.$(basename "$f")"; done
cp "$DEPS/Steamworks.NET-9.0.0/LICENSE.txt" "$L/Steamworks.NET.LICENSE"
if [ -f "$DEPS/FFmpeg/COPYING.LGPLv2.1" ]; then cp "$DEPS/FFmpeg/COPYING.LGPLv2.1" "$L/FFmpeg.LICENSE"; fi
if [ -f "$DEPS/SDL3/LICENSE.txt" ]; then cp "$DEPS/SDL3/LICENSE.txt" "$L/SDL3.LICENSE"; fi
# The .NET runtime is bundled in release builds: take its notices from the runtime pack.
RT_VER="$(dotnet --list-runtimes | awk '$1=="Microsoft.NETCore.App" && $2 ~ /^10\./ {v=$2} END{print v}')"
PACK="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.linux-x64/$RT_VER"
for f in LICENSE.TXT THIRD-PARTY-NOTICES.TXT; do
	if [ -f "$PACK/$f" ]; then cp "$PACK/$f" "$L/dotnet.$f"; fi
done
