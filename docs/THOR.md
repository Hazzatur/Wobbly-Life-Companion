# AYN Thor with GameNative

The game runs on the top screen through GameNative; the companion page runs in a browser on the
bottom screen. Both are on the same device, so the page reaches the game at `127.0.0.1`.

## Setup

1. Install Wobbly Life from Steam in GameNative and run it once.
2. Unzip the release zip and copy everything in it into the game's install folder, next to
   `Wobbly Life.exe`: `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and the `BepInEx`
   folder. `.doorstop_version` is a hidden file; it is fine if your file manager leaves it behind.
3. In GameNative, open the game's config and go to the **Environment** tab. Press **+** at the
   bottom, add the variable `WINEDLLOVERRIDES` with the value `winhttp=n,b`, and save with the
   disk icon at the top right.

   ![GameNative's Environment tab with WINEDLLOVERRIDES set to winhttp=n,b](images/gamenative-environment.png)
4. Start the game, choose **Steam Workshop version**, and load your world.
5. On the bottom screen, open a browser at `http://127.0.0.1:47910/`.

## Install the page as an app

Installed, the companion gets its own icon, opens full screen without the browser's bars, and can
be started before the game: it waits and connects when the world loads.

Use **Google Chrome** for this. Chrome installs the page as a real Android app, which launchers
such as Cocoon can list. Other browsers (Vivaldi, Firefox) only add a home-screen shortcut: it
opens the companion, but launchers do not see it as an app.

1. With the game running, open `http://127.0.0.1:47910/` in Chrome on the bottom screen.
2. Open Chrome's menu and choose **Add to Home screen**, then **Install**.
3. After a moment **Wobbly Map** appears among your apps.

## Set it as the companion app in Cocoon

1. In Cocoon, open Wobbly Life's **Edit game** menu and choose **Companion app**.
2. Pick **Wobbly Map** from **All apps**.

   ![Cocoon's All apps list with Wobbly Map selected](images/cocoon-pick-app.jpg)
3. Confirm with the tick at the top right. Cocoon now opens the companion on the bottom screen
   whenever you start the game.

## If the page does not load

Look for `BepInEx/LogOutput.log` in the game folder.

- **No file:** BepInEx did not load. The override in step 3 did not take effect.
- **The file contains `WobblyBridge listening on 127.0.0.1:47910`:** the plugin is running and the
  problem is the connection between the game's container and Android. To check from another
  device, set `AllowLan = true` in `BepInEx/config/hazzatur.wobblybridge.cfg`, restart the game,
  and open `http://<thor-ip>:47910/` from a phone or PC on the same Wi-Fi.
- **The file contains `WobblyBridge core failed to load`:** please open an issue with that part of
  the log.

## If the page says "paused"

The game stops updating when it loses focus. `RunInBackground` (on by default) asks the game to
keep going; if the status still drops to "paused" when you touch the bottom screen, please report
it with your GameNative version.
