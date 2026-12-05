#!/usr/bin/env bash
# Builds a minimal static FFmpeg (ASF demuxer + WMV/WMA decoders only, LGPL, no asm)
# and links it into librashervideo.so (src/native/rashervideo.c) in $1.
# Usage: build-video.sh <out dir> [work dir]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$(mkdir -p "$1" && cd "$1" && pwd)"
WORK="${2:-$ROOT/out/video-build}"
SRC="$ROOT/deps/FFmpeg"
PREFIX="$WORK/ffmpeg-prefix"
JOBS="$(nproc)"
mkdir -p "$WORK/ffmpeg"

if [ ! -f "$PREFIX/lib/libavcodec.a" ]; then
	echo "== FFmpeg (minimal, static)"
	( cd "$WORK/ffmpeg" && "$SRC/configure" --prefix="$PREFIX" \
		--enable-static --disable-shared --enable-pic --disable-debug \
		--disable-programs --disable-doc --disable-autodetect --disable-network \
		--disable-everything --disable-x86asm \
		--disable-avdevice --disable-avfilter --disable-swscale --disable-swresample \
		--enable-avformat --enable-avcodec \
		--enable-protocol=file --enable-demuxer=asf \
		--enable-decoder=wmv1,wmv2,wmv3,vc1,wmav1,wmav2 --enable-parser=vc1 >/dev/null )
	make -C "$WORK/ffmpeg" -j"$JOBS" >/dev/null
	make -C "$WORK/ffmpeg" install >/dev/null
fi

echo "== librashervideo"
cc -O2 -shared -fPIC -fvisibility=hidden -I"$PREFIX/include" \
	"$ROOT/src/native/rashervideo.c" -o "$OUT/librashervideo.so" \
	"$PREFIX/lib/libavformat.a" "$PREFIX/lib/libavcodec.a" "$PREFIX/lib/libavutil.a" \
	-Wl,--exclude-libs,ALL -Wl,-z,noexecstack -Wl,--as-needed -lm -lpthread
strip --strip-unneeded "$OUT/librashervideo.so"
