#!/bin/bash
# Builds a Thunderstore-format zip (works with r2modman / Thunderstore Mod Manager "Import local mod";
# the "author" field is r2modman's recommended way to import early builds).
# Usage: ./tools/package.sh   (run `dotnet build -c Release` first)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=$(sed -n 's/.*public const string Version = "\(.*\)";.*/\1/p' src/CrestPresetsPlugin.cs)
DLL=bin/Release/netstandard2.1/CrestPresets.dll
[ -f "$DLL" ] || { echo "Build first: dotnet build -c Release"; exit 1; }
STAGE=$(mktemp -d)
cp "$DLL" "$STAGE/"
cp thunderstore/icon.png "$STAGE/icon.png"
cp README.md CHANGELOG.md "$STAGE/"
cat > "$STAGE/manifest.json" <<JSON
{
  "name": "CrestPresets",
  "author": "Harryliuliu",
  "version_number": "$VERSION",
  "website_url": "https://github.com/Harryliuliu/Silksong.CrestPresetsMod",
  "description": "Up to 10 tool-loadout presets per crest, browsed and equipped from the game's own crest screen.",
  "dependencies": [
    "BepInEx-BepInExPack_Silksong-5.4.2304",
    "silksong_modding-DataManager-1.2.2",
    "silksong_modding-I18N-1.1.1"
  ]
}
JSON
mkdir -p 分享测试包
OUT="分享测试包/Harryliuliu-CrestPresets-$VERSION.zip"
rm -f "$OUT"
(cd "$STAGE" && zip -q -X -r - .) > "$OUT"
rm -rf "$STAGE"
echo "$OUT"
