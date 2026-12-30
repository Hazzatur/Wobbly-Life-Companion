#!/bin/bash
# Builds the release zip: one download that unzips into the game folder and is a complete install.
# It holds this project's files plus an unmodified BepInEx 5 (fetched here, checked by hash) and
# the licences of BepInEx's parts.
. "$(dirname "$0")/common.sh"
bepinex_version="5.4.23.6"
bepinex_zip="BepInEx_win_x64_$bepinex_version.zip"
bepinex_sha256="6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755"
cache="$out/cache"
mkdir -p "$cache"
if [ ! -f "$cache/$bepinex_zip" ]; then
  curl -fsSL -o "$cache/$bepinex_zip" "https://github.com/BepInEx/BepInEx/releases/download/v$bepinex_version/$bepinex_zip"
fi
echo "$bepinex_sha256  $cache/$bepinex_zip" | sha256sum -c --quiet

build_loader
build_core "WobblyBridgeCore"
stage="$out/package"
plugins="$stage/BepInEx/plugins"
rm -rf "$stage"
mkdir -p "$stage"
python3 -I -c 'import zipfile,sys; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])' "$cache/$bepinex_zip" "$stage"
rm -f "$stage/changelog.txt"                      # BepInEx's own changelog; not needed in the game folder
cp "$repo/third_party/BepInEx-LICENSES.txt" "$stage/BepInEx/BepInEx-LICENSES.txt"
mkdir -p "$plugins/WobblyBridge-core" "$plugins/WobblyBridge-web"
cp "$out/loader/WobblyBridge.dll" "$plugins/"
cp "$out/core.bin" "$plugins/WobblyBridge-core/core.bin"
cp -r "$repo/web/." "$plugins/WobblyBridge-web/"
cp "$repo/LICENSE" "$plugins/WobblyBridge-web/LICENSE.txt"
mkdir -p "$repo/dist"
zip="$repo/dist/WobblyLifeCompanion-$version.zip"
rm -f "$zip"
python3 -I -c 'import shutil,sys; shutil.make_archive(sys.argv[1][:-4], "zip", sys.argv[2])' "$zip" "$stage"
echo "$zip"
