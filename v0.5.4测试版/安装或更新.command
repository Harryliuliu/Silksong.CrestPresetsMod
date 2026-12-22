#!/bin/bash
# 把同一文件夹里的 CrestPresets.dll 装进（或覆盖到）游戏的 BepInEx/plugins/CrestPresets/
DIR="$(cd "$(dirname "$0")" && pwd)"
GAME="$HOME/Library/Application Support/Steam/steamapps/common/Hollow Knight Silksong"
if [ ! -d "$GAME/BepInEx/plugins" ]; then
  echo "没找到 BepInEx/plugins，请先安装 BepInEx。"
else
  mkdir -p "$GAME/BepInEx/plugins/CrestPresets"
  cp "$DIR/CrestPresets.dll" "$GAME/BepInEx/plugins/CrestPresets/CrestPresets.dll"
  echo "已安装：$(basename "$DIR") 的 CrestPresets.dll"
fi
read -n 1 -s -r -p "按任意键关闭..."
