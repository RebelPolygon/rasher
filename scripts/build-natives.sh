#!/usr/bin/env bash
# Builds SDL3, FNA3D, FAudio and Theorafile into $1 with RPATH=$ORIGIN, so the
# libraries find each other next to the launcher. Meant to run inside the Steam Runtime
# "sniper" SDK container (scripts/build.sh --release) so the results load on older distros.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$(mkdir -p "$1" && cd "$1" && pwd)"
DEPS="$ROOT/deps"
WORK="${NATIVE_WORK:-$ROOT/out/native-build}"
JOBS="$(nproc)"
RPATH=(-DCMAKE_BUILD_RPATH='$ORIGIN' -DCMAKE_INSTALL_RPATH='$ORIGIN' -DCMAKE_BUILD_WITH_INSTALL_RPATH=ON)
mkdir -p "$WORK"

echo "== SDL3"
cmake -S "$DEPS/SDL3" -B "$WORK/SDL3" -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF \
	-DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_INSTALL=ON -DCMAKE_INSTALL_PREFIX="$WORK/sdl3-prefix" \
	"${RPATH[@]}" >/dev/null
cmake --build "$WORK/SDL3" -j"$JOBS" >/dev/null
cmake --install "$WORK/SDL3" >/dev/null
SDL3_DIR="$(dirname "$(find "$WORK/sdl3-prefix" -name SDL3Config.cmake | head -1)")"

for p in FNA3D FAudio; do
	echo "== $p"
	cmake -S "$DEPS/FNA/lib/$p" -B "$WORK/$p" -DCMAKE_BUILD_TYPE=Release -DBUILD_SDL3=ON \
		-DSDL3_DIR="$SDL3_DIR" "${RPATH[@]}" >/dev/null
	cmake --build "$WORK/$p" -j"$JOBS" >/dev/null
done

echo "== Theorafile"
make -C "$DEPS/FNA/lib/Theorafile" clean >/dev/null
make -C "$DEPS/FNA/lib/Theorafile" -j"$JOBS" >/dev/null

# The C libraries link against SDL's soname (libSDL3.so.0); Rasher's resolver finds it too.
cp -L "$WORK/sdl3-prefix/lib/libSDL3.so.0" "$OUT/libSDL3.so.0"
cp -L "$WORK/FNA3D/libFNA3D.so.0" "$OUT/libFNA3D.so"
cp -L "$WORK/FAudio/libFAudio.so.0" "$OUT/libFAudio.so"
cp "$DEPS/FNA/lib/Theorafile/libtheorafile.so" "$OUT/libtheorafile.so"
"$ROOT/scripts/build-video.sh" "$OUT" "$WORK/video"
strip --strip-unneeded "$OUT"/*.so* 2>/dev/null || true
echo "== natives in $OUT"
