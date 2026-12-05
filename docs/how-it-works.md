# How Rasher works

Blood and Bacon is a C# game built on Microsoft XNA 4.0. Rasher keeps the game's own compiled
code and replaces the Windows platform underneath it.

```
Steam ── launch options ──▶ rasher ── ignores Steam's Proton command
                              ├─ rasher-data/patched/BloodandBacon.exe  (the game's code, on .NET 10)
                              ├─ FNA (XNA 4.0) ─▶ FNA3D ─▶ SDL3 ─▶ Vulkan
                              │                └▶ FAudio ─▶ SDL3 ─▶ PipeWire / PulseAudio
                              ├─ Steamworks.NET (Linux build) ─▶ libsteam_api.so
                              └─ video player ─▶ librashervideo.so (minimal FFmpeg)
```

## Starting up

`rasher` is a single self-contained executable: the .NET 10 runtime and all of Rasher's managed
code are bundled inside it. Native libraries and license files are embedded too. On start it:

1. Unpacks the native libraries and licenses into `rasher-data/` if this build hasn't done so
   yet. A different build of `rasher` unpacks again.
2. Restarts itself once with `rasher-data/lib` on the library search path, so the bundled SDL3
   is used even if the system has its own.
3. When started by Steam (no terminal), writes all output to `rasher-data/launch.log`.
4. Sets up the environment: Blood and Bacon's Steam app ID (Steam sets it to 0 for non-Steam
   shortcuts), the Steam overlay's Vulkan layer when Steam injected the overlay, and the video
   driver. Rasher runs under X11 by default (XWayland on a Wayland desktop) because Steam only
   picks up the overlay's Shift+Tab hotkey through X11. `--wayland` keeps a native Wayland window
   instead, and without an X display Rasher leaves the choice to SDL.
5. Prepares the game (below), then starts it the way the game's own `Main` does.

Steam passes its Proton command after the launch options. Rasher ignores everything from the
first argument that isn't one of its own options, so Proton never runs the game. Steam still runs
the game's Windows install scripts through Proton before each launch; that's harmless.

## Preparing the game

Rasher writes a patched copy of `BloodandBacon.exe` and `SkinnedModel.dll` to
`rasher-data/patched/` with Mono.Cecil. The originals aren't touched. The patch:

- clears the "32-bit only" flag, so the code runs in a 64-bit process;
- sends the game's file access through a case-insensitive lookup, because it was written for
  Windows and its paths don't always match the files' capitalisation;
- points the game's `Video` and `VideoPlayer` at Rasher's own player.

The copy is rebuilt automatically when the game files or Rasher's patch logic change.
`rasher --verify-patch` resolves every type and member the patched game references without
running it, which shows straight away whether a game update needs something new.

## Components

| Component | Role |
|---|---|
| FNA | Unmodified upstream FNA, built with its optional case-insensitive content loading. Small forwarding assemblies map the game's `Microsoft.Xna.Framework.*` references to it, and FNA.NetStub covers leftover Xbox Live types. |
| FNA3D, FAudio, SDL3 | Graphics (Vulkan, or OpenGL with `FNA3D_FORCE_DRIVER=OpenGL`), audio, window and input. |
| Steamworks.NET 9.0.0 | The exact version the game uses, built for Linux (Valve's Linux data layout), with upstream's `libCSteamworks.so` and `libsteam_api.so`. |
| WinForms shim | The game reaches for its window through WinForms to toggle borders and catch window close; a small `System.Windows.Forms` assembly maps that onto FNA. |
| Video player | FNA only plays Ogg Theora. `librashervideo.so` wraps a minimal, statically linked FFmpeg (ASF demuxer, WMV/WMA decoders), and `Rasher.Media` mirrors XNA's `VideoPlayer` on top of it, so the game's original `.wmv` files play directly. |
| Icon and title | The window icon is read from your `BloodandBacon.exe`; the title gets the windowing system in use appended, e.g. "Blood and Bacon (X11)". |

## Differences from Windows

- **Co-op.** Each machine runs its own enemy AI from a shared seed; the network carries player
  state, hits and boss movement. Enemies therefore drift slightly between players already,
  because of network latency. Floating-point results can differ in the last bits between .NET 10
  and Windows' .NET Framework. Proton players have the same kind of difference, so this is
  expected to stay within what the game tolerates, but it hasn't been tested against Windows yet.
- **Fullscreen** is borderless desktop fullscreen rather than exclusive mode.
- **Mouse look** recentres the cursor every frame. On Wayland that goes through SDL3's pointer
  handling, so it may feel slightly different.
- **Videos** use FFmpeg's decoders instead of Windows Media; colour conversion and audio/video
  sync are Rasher's own.
