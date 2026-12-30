<div align="center">

<img src="web/icon-512.png" width="112" alt="Wobbly Life Companion icon">

# Wobbly Life Companion

**A bottom-screen companion for Wobbly Life on the AYN Thor.**<br>
The game plays on the top screen; its map is live and touchable on the bottom one.

[![Licence: MIT](https://img.shields.io/badge/licence-MIT-f2a11c)](LICENSE)
![Made for the AYN Thor](https://img.shields.io/badge/made%20for-AYN%20Thor-2a86d1)
![Wobbly Life on Steam](https://img.shields.io/badge/Wobbly%20Life-Steam%20version-5b3411)
![BepInEx 5](https://img.shields.io/badge/BepInEx-5-2a86d1)

[What it does](#what-it-does) · [Install](#install) · [Thor setup](docs/THOR.md) · [Using it](#using-it) · [Settings](#settings) · [Building](#building)

</div>

![On Wobbly Island: the game on the Thor's top screen with its own minimap hidden, and the companion on the bottom screen with a place selected and a route](docs/images/thor-both-screens.jpg)

![In Space: the companion shows the Space Port's map](docs/images/thor-space.jpg)

<p align="center"><sub>Top screen: the game, with its own minimap hidden by the companion. Bottom screen: the companion, on Wobbly Island and in Space.</sub></p>

Made for the Thor running the Steam version under GameNative. It also works anywhere else the
Steam version runs, with the companion in a browser window or on a second monitor.

> [!NOTE]
> Unofficial fan project. Not affiliated with or endorsed by RubberBandGames or Curve Games.
> No game assets are in this repository or in the release.

## What it does

- **Live map** of wherever you are (Wobbly Island, Space, and areas with their own map), with your
  wobbly, other players, and every icon the in-game map shows.
- **Tap an icon** for its name, description and distance, and set a **waypoint** on it.
  Press and hold anywhere on the map to drop a free waypoint. The game's route is drawn live.
- **To Do List** with the game's missions and tasks, the tracking star, and **View on map**.
- **Money and clock**, a **player list**, and filters for jobs, shops and missions.
- **Split screen:** follows player 1 and can switch to another local player.

## How it works

Two parts, both inside the game folder:

1. **WobblyBridge**, a [BepInEx 5](https://github.com/BepInEx/BepInEx) plugin. It runs inside the
   game and answers on `http://127.0.0.1:47910/`.
2. **The companion page**, a single web page the plugin serves. Open that address in any browser
   on the same device.

**No game assets are in this repository or in the release.** The map picture, icons, paper
textures, texts and font are produced by your own running copy of the game when the page asks for
them. The page adds only layout and a few CSS shapes.

## Requirements

- Wobbly Life on **Steam** (the PC build). The plugin is built against game version 1.2.0.0.
  The Game Pass build and the native Android and console versions are not supported.
- A browser on the same device as the game.

## Install

1. Download the latest `WobblyLifeCompanion-x.y.z.zip` from
   [Releases](https://github.com/Hazzatur/Wobbly-Life-Companion/releases) and unzip it into the
   game folder, next to `Wobbly Life.exe`. The zip is a complete install: it holds the plugin, the
   page and BepInEx 5.4.23.6, the mod loader they run on (`winhttp.dll`, `doorstop_config.ini`
   and the `BepInEx` folder).
2. Under Wine, Proton or GameNative, the loader needs one setting:
   `WINEDLLOVERRIDES=winhttp=n,b`
   - **Steam on Linux:** launch options `WINEDLLOVERRIDES="winhttp=n,b" %command%`
   - **GameNative:** see [docs/THOR.md](docs/THOR.md)
3. Start the game, choose **Steam Workshop version**, load your world, and open
   `http://127.0.0.1:47910/` in a browser.
4. Optional: install the page as an app with Chrome's **Add to Home screen**, then set it as the
   game's companion app in the Cocoon launcher. See
   [docs/THOR.md](docs/THOR.md#install-the-page-as-an-app).

## Using it

| Action | How |
|---|---|
| Move and zoom the map | Drag; pinch or scroll |
| Centre on your wobbly | Crosshair button, under the zoom buttons |
| Info on a place | Tap its icon |
| Waypoint | **Waypoint** on the info card, or press and hold on the map |
| Clear the waypoint | Red arrow button, under the crosshair |
| Missions | Note button at the top centre; tap a mission to open it |
| Track or untrack a mission | Tap its star (same as "Toggle Mission Active" in the game) |
| Show or hide jobs, shops, missions | Round buttons, bottom left |
| Players | Pill at the bottom right |
| Zoom with one thumb | **+** and **−** buttons, middle right |
| Larger text | Gear button at the bottom right, then **A+** |
| Hide the game's own minimap and clock | Gear button, then **Hide the game's minimap** |

## Settings

After the first run, `BepInEx/config/hazzatur.wobblybridge.cfg` holds:

| Setting | Default | Meaning |
|---|---|---|
| `Port` | `47910` | Port the bridge listens on |
| `AllowLan` | `false` | `true` lets other devices on your network open the page at `http://<device-ip>:47910/` |
| `RunInBackground` | `true` | Keeps the game updating when its window loses focus, so the companion stays live while you touch the other screen |
| `DevTools` | `false` | Extra endpoints for people working on the companion |

## Good to know

- **Online play.** The bridge only reads what your own game already knows and uses the same
  waypoint and mission-tracking actions as the in-game map. It gives no advantage beyond that
  map. Mods are still at your own risk in online sessions.
- **Local only.** With the default settings the bridge answers only on `127.0.0.1`.
- **Game updates** can break the plugin until it is rebuilt against the new version.

## Building

You need the .NET SDK, the game, and BepInEx 5 installed in the game folder (the build references
the game's own assemblies, which is why there is no CI build).

```bash
echo 'WOBBLY_GAME="/path/to/steamapps/common/Wobbly Life"' > local.env
tools/build.sh install   # build and copy into the game; a running game reloads the core
tools/package.sh         # build the release zip into dist/
```

More in [docs/DEVELOPING.md](docs/DEVELOPING.md).

## Licence and credits

- This project's code is under the [MIT licence](LICENSE).
- Wobbly Life and all of its art, text and audio belong to RubberBandGames. None of it is
  distributed here.
- The game's interface font, Lavi by Ruben Holthuijsen, is read from your copy of the game at run
  time and is not distributed here.
- The release zip includes an unmodified copy of [BepInEx](https://github.com/BepInEx/BepInEx)
  5.4.23.6 (LGPL-2.1) and the libraries it ships with. Their licences and source links are in
  [third_party/BepInEx-LICENSES.txt](third_party/BepInEx-LICENSES.txt), also placed in the zip.
- Thanks to the Thor companion projects that showed this approach works under GameNative:
  [FNVDS](https://github.com/EdJones01/FNVDS),
  [GrandTheftCompanion](https://github.com/BrianJr03/GrandTheftCompanion),
  [ffxii-thor-companion](https://github.com/Cybranfox/ffxii-thor-companion) and
  [underworld-companion](https://github.com/gbppimentel-dev/underworld-companion).
