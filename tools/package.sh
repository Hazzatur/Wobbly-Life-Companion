#!/bin/bash
# Builds the release zip: only this project's files, laid out to unzip into the game folder.
# BepInEx itself is not included; see the README for installing it.
. "$(dirname "$0")/common.sh"
build_loader
build_core "WobblyBridgeCore"
stage="$out/package"
plugins="$stage/BepInEx/plugins"
rm -rf "$stage"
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
