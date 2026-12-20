#!/bin/bash
# 卸载"纹章预设"mod（只删除本 mod 的插件文件夹，不动存档和其他 mod）
GAME="$HOME/Library/Application Support/Steam/steamapps/common/Hollow Knight Silksong"
if [ -d "$GAME/BepInEx/plugins/CrestPresets" ]; then
  rm -rf "$GAME/BepInEx/plugins/CrestPresets"
  echo "已卸载 CrestPresets。预设数据留在存档旁的 Modded 文件夹里，不影响游戏。"
else
  echo "没有找到 CrestPresets，可能已经卸载了。"
fi
read -n 1 -s -r -p "按任意键关闭..."
