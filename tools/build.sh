#!/bin/bash
# Development build. With "install", copies the result into the game folder; a running game picks
# up the new core within a second (the loader itself only changes on a game restart).
. "$(dirname "$0")/common.sh"
build_loader
build_core "WobblyBridgeCore_$(date +%Y%m%d%H%M%S)"
if [ "${1:-}" = "install" ]; then
  plugins="$WOBBLY_GAME/BepInEx/plugins"
  mkdir -p "$plugins/WobblyBridge-core"
  cp "$out/loader/WobblyBridge.dll" "$plugins/WobblyBridge.dll" 2>/dev/null || echo "loader not replaced (is the game running?)"
  cp "$out/core.bin" "$plugins/WobblyBridge-core/core.bin.tmp"
  mv "$plugins/WobblyBridge-core/core.bin.tmp" "$plugins/WobblyBridge-core/core.bin"
  # the page is served from here; a link keeps edits live while developing
  [ -e "$plugins/WobblyBridge-web" ] || ln -s "$repo/web" "$plugins/WobblyBridge-web"
  echo "installed into $plugins"
fi
