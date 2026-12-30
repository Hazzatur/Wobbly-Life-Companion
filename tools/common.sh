# Shared by the scripts here. Finds the game and checks it has BepInEx.
# The game folder comes from $WOBBLY_GAME, or from a line  WOBBLY_GAME=...  in local.env at the
# repository root (that file is ignored by git).
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [ -z "${WOBBLY_GAME:-}" ] && [ -f "$repo/local.env" ]; then
  # shellcheck disable=SC1091
  . "$repo/local.env"
fi
if [ -z "${WOBBLY_GAME:-}" ] || [ ! -d "$WOBBLY_GAME/Wobbly Life_Data/Managed" ]; then
  echo "Set WOBBLY_GAME to the Wobbly Life install folder (the one holding 'Wobbly Life.exe')." >&2
  echo "Either export it or put  WOBBLY_GAME=\"/path/to/Wobbly Life\"  in $repo/local.env" >&2
  exit 1
fi
managed="$WOBBLY_GAME/Wobbly Life_Data/Managed"
bepinex="${BEPINEX_CORE:-$WOBBLY_GAME/BepInEx/core}"
if [ ! -f "$bepinex/BepInEx.dll" ]; then
  echo "BepInEx 5 is not installed in the game folder ($bepinex/BepInEx.dll is missing)." >&2
  exit 1
fi
version="$(tr -d '[:space:]' < "$repo/VERSION")"
out="$repo/out"
export DOTNET_CLI_TELEMETRY_OPTOUT=1

build_loader() {
  dotnet build "$repo/bridge/loader/WobblyBridge.csproj" -c Release -o "$out/loader" \
    -p:GameManaged="$managed" -p:BepInExCore="$bepinex" -p:Version="$version" -v q --nologo
}

# $1: assembly name for the core. Mono keeps the first assembly it saw under a given name, so a
# core that is going to be hot-reloaded needs a new name on every build.
build_core() {
  rm -rf "$out/core"
  dotnet build "$repo/bridge/core/WobblyBridgeCore.csproj" -c Release -o "$out/core" \
    -p:GameManaged="$managed" -p:BepInExCore="$bepinex" -p:AssemblyName="$1" -p:Version="$version" -v q --nologo
  cp "$out/core/$1.dll" "$out/core.bin"
}
