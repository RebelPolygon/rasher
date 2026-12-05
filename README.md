# Rasher

**Run Blood and Bacon natively on Linux, with no Proton or Wine.**

Rasher plays your own Steam copy of [Blood and Bacon](https://store.steampowered.com/app/434570/) using [FNA](https://fna-xna.github.io/) and Vulkan. It connects to Steam directly, so multiplayer with your friends works. Your game files are never modified.

## Installation

You need 64-bit Linux from 2020 or later, a graphics driver with Vulkan support, and Steam.

1. Install **Blood and Bacon** in Steam.
2. Right-click the game, then choose **Manage** → **Browse local files**.
3. Download the latest release and extract `rasher` into that folder.
4. Right-click the game, choose **Properties**, and set **Launch Options** to:

   ```
   ./rasher %command%
   ```

5. Click **Play**. The first launch takes a few extra seconds while Rasher sets itself up.

> [!TIP]
> Rasher runs under X11 by default so the Steam overlay (Shift+Tab) works. On a Wayland desktop, use `./rasher --wayland %command%` for a native Wayland window instead (the overlay won't open).

## Troubleshooting

- **The game doesn't start:** check `rasher-data/launch.log` in the game folder.
- **Problems after a game update:** run `./rasher --verify-patch` from the game folder.
- **Still stuck?** Open an issue and attach `rasher-data/launch.log`, plus `rasher-data/crash.txt` if there is one.

## Uninstalling

Clear the launch options, then delete `rasher` and `rasher-data` from the game folder.

## Documentation

- [How it works](docs/how-it-works.md)
- [Building from source](docs/building.md)
- [Third-party licenses](THIRD-PARTY.md)

## License

Rasher is released under the MIT license. It was developed with the help of Claude, an AI assistant by Anthropic.

Blood and Bacon is developed by Big Corporation. Rasher is an unofficial project and is not affiliated with Big Corporation or Valve.
