# Silksong.CrestPresets（纹章配装预设）

Hollow Knight: Silksong 的 BepInEx mod：给每个纹章保存 3 套工具配装预设，并在原版的换纹章界面里直接切换。界面、音效和动画都复用游戏原有的素材。

A BepInEx mod for Hollow Knight: Silksong: three tool-loadout presets per crest, browsed and equipped from the game's own crest screen.

## 用法 / Usage
在换纹章界面停在某个纹章上，按**冲刺键**（手柄为"额外"键）进入预设：
- 左右：切换预设 Ⅰ Ⅱ Ⅲ（槽位直接预览这套配装）
- 按住冲刺键约 1 秒：把这个纹章当前的配装存进选中的预设
- 确认：装备预设（与换纹章规则相同，需在长椅上）
- 返回：回到换纹章界面

预设按存档位保存（Silksong.DataManager），不修改游戏存档。

## 依赖 / Dependencies
- BepInExPack_Silksong
- silksong_modding-DataManager（及其依赖 silksong_modding-I18N）

## 构建 / Build
1. 把游戏的 `Data/Managed` 复制到 `游戏引用/Managed/`，把 `BepInEx/core` 复制到 `游戏引用/BepInEx-core/`（该文件夹已被 git 忽略，不会提交）。
2. `./tools/fetch-deps.sh`
3. `dotnet build -c Release` → `bin/Release/netstandard2.1/CrestPresets.dll`

## 目录 / Layout
- `src/`：源码
- `v0.x测试版/`：每个测试版本编译好的 dll、安装脚本和测试说明
