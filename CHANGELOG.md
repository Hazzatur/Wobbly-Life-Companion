# Changelog

The release zips of 0.1.0 and 0.2.0 were replaced on 2026-12-30 with complete installs that
include BepInEx 5.4.23.6. The first zips held only the plugin and the page, and did nothing on a
game folder without BepInEx. The plugin and page files in them did not change.

## 0.2.0 (2026-12-30)

- **Options** behind a gear button (bottom right), remembered on the device:
  - **Text size**, 100% to 180%: everything around the map grows together.
  - **Hide the game's minimap**: hides the minimap and clock on the game screen while the
    companion is open, and brings them back a few seconds after it closes.
- **Zoom buttons** (+ and −) at the middle right, within reach of the right thumb.
- New layout: clock, To Do button and money along the top; zoom, recentre and clear-waypoint in a
  column at the middle right; status, players and options along the bottom right; filters stacked
  at the bottom left. All buttons share one size.
- An open companion loads the new page by itself after an update, and after being opened before
  the game.
- Where the game hides its map (Dreamland), the companion now hides it too and shows the game's
  own "?" picture.

## Planned

- Fix the map flickering when zoomed all the way out.

## 0.1.0 (2026-12-29)

First version.

- Live map from the game's own map render, sharpened on demand when zoomed in; reloads when the
  scene or map area changes.
- Map icons with the game's sprites, titles and descriptions; mission areas at their real size;
  filters for jobs, shops and missions.
- Waypoints: on an icon, or anywhere by press and hold; clear button; the game's route drawn live.
- To Do List with the game's sections, tasks, tracking star and View on map.
- Money, clock with weather icon, player list, other players on the map.
- Split screen: follows player 1; can switch to another local player.
- The game's font, read from the game's data at run time.
- Installable as an app from the browser; the installed app can be opened before the game.
- Bridge answers only on 127.0.0.1 unless `AllowLan` is set.
