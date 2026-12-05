#!/usr/bin/env bash
# Builds Rasher as one executable, out/rasher, that you drop into the Blood and Bacon folder.
# The .NET runtime and all managed code are bundled; native libraries and licenses are
# embedded and unpacked into rasher-data/ on first run.
#
#   scripts/build.sh            native libraries built on this machine (quick, for development)
#   scripts/build.sh --release  native libraries built in Valve's Steam Runtime "sniper" SDK
#                               container (podman or docker) so they run on older distros,
#                               then packaged as out/release/rasher-<version>-linux-x86_64.tar.gz
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RELEASE=0
[ "${1:-}" = "--release" ] && RELEASE=1
VERSION="$(tr -d '[:space:]' < "$ROOT/VERSION")"
# Valve's Steam Runtime 3 "sniper" SDK, pinned by digest so release builds are reproducible.
IMAGE="registry.gitlab.steamos.cloud/steamrt/sniper/sdk@sha256:bb30053d3cd19d35c76ae69b2790dbaa1430448006f8240cb6d7e723f2d1940e"
# Prebuilt Steamworks libraries from Steamworks.NET's 9.0.0 release (the version the game uses).
STEAMWORKS_REPO="https://github.com/rlabrecque/Steamworks.NET"
STEAMWORKS_TAG="9.0.0"
STEAMWORKS_COMMIT="eee6e2c86805dcd0c854070f0de71c66125e91a6"
STEAM_API_SHA256="07b2b9fb8d6108001fcfd424c74146d6802344e6d02bbc128e76b0e4ac068e92"
CSTEAMWORKS_SHA256="b8ffe46a671c2262f43b9ee3d6671e6b34a4a220fd706884a7437df3c48612c0"
PAYLOAD="$ROOT/out/payload"
ABI="$ROOT/out/abi"
PUB="$ROOT/out/publish"
cd "$ROOT"

[ -d deps/FNA ] && [ -d deps/SDL3 ] && [ -d deps/FFmpeg ] || scripts/fetch-deps.sh
rm -rf "$PAYLOAD" "$PUB"
mkdir -p "$PAYLOAD/lib"

echo "== native libraries ($([ $RELEASE = 1 ] && echo 'Steam Runtime sniper container' || echo 'this machine'))"
if [ $RELEASE = 1 ]; then
	ENGINE="${RASHER_CONTAINER_ENGINE:-$(command -v podman || command -v docker || true)}"
	[ -n "$ENGINE" ] || { echo "podman or docker is required for --release"; exit 1; }
	# Run as the calling user so the build output isn't owned by root.
	case "$(basename "$ENGINE")" in
		podman) USER_ARGS=(--userns=keep-id) ;;
		*) USER_ARGS=(--user "$(id -u):$(id -g)") ;;
	esac
	"$ENGINE" run --rm "${USER_ARGS[@]}" -e HOME=/tmp -v "$ROOT:/src:z" -w /src \
		-e NATIVE_WORK=/src/out/native-build-sniper \
		"$IMAGE" scripts/build-natives.sh /src/out/payload/lib
else
	scripts/build-natives.sh "$PAYLOAD/lib"
fi
echo "== Steamworks libraries"
SW="deps/Steamworks.NET-$STEAMWORKS_TAG"
echo "   source: $STEAMWORKS_REPO, tag $STEAMWORKS_TAG"
echo "   commit: $(git -C "$SW" rev-parse HEAD) (expected $STEAMWORKS_COMMIT)"
[ "$(git -C "$SW" rev-parse HEAD)" = "$STEAMWORKS_COMMIT" ] || { echo "Steamworks.NET checkout isn't the pinned commit" >&2; exit 1; }
for f in libsteam_api.so:$STEAM_API_SHA256 libCSteamworks.so:$CSTEAMWORKS_SHA256; do
	name="${f%%:*}"; want="${f#*:}"
	got="$(sha256sum "$SW/Plugins/x86_64/$name" | cut -d' ' -f1)"
	echo "   $name sha256 $got"
	[ "$got" = "$want" ] || { echo "$name doesn't match the pinned checksum $want" >&2; exit 1; }
	cp "$SW/Plugins/x86_64/$name" "$PAYLOAD/lib/"
done

echo "== licenses"
# Restore first: the bundled .NET runtime's license files come from its runtime pack.
dotnet restore src/Rasher/Rasher.csproj -r linux-x64 --nologo -v q
scripts/copy-licenses.sh "$PAYLOAD/licenses"
for f in Rasher.LICENSE dotnet.LICENSE.TXT dotnet.THIRD-PARTY-NOTICES.TXT FFmpeg.LICENSE SDL3.LICENSE FNA.LICENSE Steamworks.NET.LICENSE; do
	[ -f "$PAYLOAD/licenses/$f" ] || { echo "missing license file: $f" >&2; exit 1; }
done
echo "   $(ls "$PAYLOAD/licenses" | wc -l) license files"

echo "== XNA forwarders"
for a in Microsoft.Xna.Framework Microsoft.Xna.Framework.Game Microsoft.Xna.Framework.Graphics \
         Microsoft.Xna.Framework.Storage Microsoft.Xna.Framework.Net Microsoft.Xna.Framework.GamerServices \
         Microsoft.Xna.Framework.Video Microsoft.Xna.Framework.Xact Microsoft.Xna.Framework.Avatar \
         Microsoft.Xna.Framework.Input.Touch; do
	dotnet build src/Abi/Abi.csproj -c Release -p:XnaAssembly=$a -p:DebugType=none -o "$ABI" --nologo -v q >/dev/null
done

echo "== rasher (single self-contained executable)"
dotnet publish src/Rasher/Rasher.csproj -c Release -r linux-x64 \
	-p:RasherAbiDir="$ABI" -p:RasherPayloadDir="$PAYLOAD" -o "$PUB" --nologo -v q
if find "$PUB" -maxdepth 1 -name '*.so' | grep -q .; then
	echo "unexpected native files next to the executable:" >&2
	ls "$PUB" >&2
	exit 1
fi
rm -rf "$ROOT/out/rasher"
install -m 755 "$PUB/Rasher" "$ROOT/out/rasher"
echo "   out/rasher ($(du -h out/rasher | cut -f1))"

if [ $RELEASE = 1 ]; then
	NAME="rasher-$VERSION-linux-x86_64"
	mkdir -p out/release
	tar -C out --owner=0 --group=0 --numeric-owner --mode='u=rwx,go=rx' \
		--mtime="@$(git log -1 --format=%ct 2>/dev/null || echo 0)" \
		-czf "out/release/$NAME.tar.gz" rasher
	( cd out/release && sha256sum "$NAME.tar.gz" > "$NAME.tar.gz.sha256" )
	echo "   out/release/$NAME.tar.gz ($(du -h "out/release/$NAME.tar.gz" | cut -f1))"
fi
