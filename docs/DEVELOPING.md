# Developing

## Layout

| Path | What |
|---|---|
| `bridge/loader/` | The BepInEx plugin. Tiny; loads the core and reloads it when `core.bin` changes |
| `bridge/core/` | The bridge itself: HTTP server, game access, map and sprite export |
| `web/` | The companion page (one file, no build step), its app manifest, icons and offline worker |
| `tools/` | Build and packaging scripts |

## Working loop

`tools/build.sh install` builds both assemblies and copies them into the game. While the game is
running, the loader notices the new `core.bin` within a second and swaps it in, so core changes
need no restart. The loader itself only changes on a game restart. The install step links
`BepInEx/plugins/WobblyBridge-web` to `web/`, so page edits show on the next browser reload.

Set `DevTools = true` in `BepInEx/config/hazzatur.wobblybridge.cfg` for the inspection endpoints.

## Bridge endpoints

All answer on `http://127.0.0.1:47910`. `?p=<id>` selects a local (split-screen) player; without
it the first local player is used.

| Endpoint | Returns |
|---|---|
| `GET /` and other files | The page from `WobblyBridge-web` |
| `GET /state` | Scene, clock, the followed player (position, heading, money, waypoint, route, map areas, whether the game hides its map) and the other players. |
| `POST /hud?hide=1` | Hides the game's own minimap and clock for that player for the next 3 seconds; the page repeats it while it is on screen. `hide=0` shows them at once |
| `GET /map.png?w=&h=&zoom=` or `&x=&z=&size=` | The game's map rendered by a temporary copy of its map camera, without icons or route |
| `GET /map.json` | Centre, size and axes of the last map render |
| `GET /icons.json` | Every map icon: position, category, sprite, scale, visibility, title, description |
| `GET /missions.json` | Section names, active and completed missions with tasks and map position |
| `GET /uisprite.png?name=` | Any sprite the game currently has loaded, cropped from its atlas |
| `GET /font.ttf` | The game's interface font, located in `resources.assets` by its name table |
| `POST /waypoint?x=&z=` or `?clear=1` | Places or removes the player's waypoint |
| `POST /mission/todo?guid=&active=` | The To Do list's "Toggle Mission Active" |
| DevTools: `GET /screenshot.png`, `/sprites.json`, `/uitree?type=<game class>&up=&depth=` | A frame capture, the list of loaded sprites, and the layout of one of the game's UI pieces |
| DevTools: `POST /teleport?x=&y=&z=` | Moves the followed player, for reaching places while testing |

## How the game is read

Wobbly Life is a Unity Mono game and its assemblies are not obfuscated, so the core calls game
classes directly: `PlayerController`, `WobblyMap` and `MapCamera`, `MinimapIcon` and
`MinimapIconRenderer`, `WorldMissionManager`, `DayNightCycle`, `PlayerControllerWaypoint`. A few
private fields are read by reflection; each such place has a comment saying what it reads.

Unity calls only work on the game's main thread. Request threads queue a job and wait; `Update`
runs it.

## Releasing

1. Update `VERSION` and `CHANGELOG.md`.
2. `tools/package.sh` writes `dist/WobblyLifeCompanion-<version>.zip`. It is a complete
   install, laid out to unzip into the game folder: this project's files plus the official
   BepInEx 5.4.23.6 x64 zip (downloaded once into `out/cache` and checked against a pinned
   SHA-256) and `third_party/BepInEx-LICENSES.txt`.
3. Test that zip on a clean copy of the game.
4. Tag `v<version>` and attach the zip to a GitHub release, with the changelog section as notes:
   `gh release create v<version> dist/WobblyLifeCompanion-<version>.zip --notes-file <notes>`
