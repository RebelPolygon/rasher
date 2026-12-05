# Building Rasher

You need the .NET 10 SDK, CMake, a C compiler, make and git. The third-party sources (FNA,
FNA.NetStub, Steamworks.NET, SDL3, FFmpeg) are downloaded at pinned versions by
`scripts/fetch-deps.sh`, which the build runs automatically the first time.

## Development build

```bash
scripts/build.sh
```

Builds the native libraries on your machine and produces `out/rasher`, a single executable.
Copy it into the Blood and Bacon game folder and run it.

## Release build

```bash
scripts/build.sh --release
```

Builds the native libraries inside Valve's Steam Runtime "sniper" SDK container, so they run on
older distributions (glibc 2.30 and later), and packages the result as
`out/release/rasher-<version>-linux-x86_64.tar.gz` with a SHA-256 checksum. Needs podman or
docker; the container image is about 4 GB. The tarball contains only the `rasher` executable,
already marked executable.

The version number comes from the `VERSION` file.

Release builds pin their external inputs and check them: the Steam Runtime image by digest, and
Steamworks.NET's prebuilt `libsteam_api.so` and `libCSteamworks.so` by commit and SHA-256. The
build prints where they came from and stops if anything doesn't match.

## Releases on GitHub

`.github/workflows/release.yml` runs the release build on GitHub Actions. Start it by hand from
the Actions tab to get the tarball as a build artifact, or push a tag matching `VERSION` (for
example `v0.1.0`) to also publish it as a GitHub release.

## Debugging

| Option | Effect |
|---|---|
| `rasher --verify-patch` | Prepare the game, then resolve every type and member it references without running it. |
| `rasher --video-test FILE [SECONDS]` | Play a `.wmv` with Rasher's video player in a bare window. |
| `RASHER_VERBOSE=1` | Log case-corrected paths and unresolved assemblies. |
| `RASHER_SCREENSHOT=5,15` | Save the frame at those seconds, to `RASHER_SCREENSHOT_DIR`. |
| `RASHER_GAME_DIR=…` | Use a game folder other than the one `rasher` is in. |
| `FNA3D_FORCE_DRIVER=OpenGL` | Render with OpenGL instead of Vulkan. |

## Source layout

```
src/Rasher/                launcher: startup, unpacking, patcher, icon, debug tools
src/Rasher.Runtime/        case-insensitive file access, video player, shared hooks
src/System.Windows.Forms/  WinForms shim
src/Steamworks.NET/        Linux build of Steamworks.NET 9.0.0
src/FNA.NetStub/, src/Abi/ build files for FNA.NetStub and the XNA forwarding assemblies
src/native/                librashervideo (C, over FFmpeg)
scripts/                   fetch, build and packaging scripts
docs/                      documentation
```

## About FNA

FNA's maintainers don't accept AI-generated contributions, so Rasher keeps its changes in its
own code and uses FNA's sources unmodified. Please don't submit FNA patches derived from this
project.
