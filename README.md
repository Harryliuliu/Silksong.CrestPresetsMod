# Silksong.CrestPresets（纹章配装预设）

Hollow Knight: Silksong 的 BepInEx mod：给每个纹章保存多套工具配装预设（最多 10 套），并在原版的换纹章界面里直接切换。界面、音效和动画都复用游戏原有的素材。

A BepInEx mod for Hollow Knight: Silksong: up to 10 tool-loadout presets per crest, browsed and equipped from the game's own crest screen.

## 用法 / Usage
在物品栏的工具页进入换纹章界面，停在某个纹章上，按**预设键**进入这个纹章的预设：
- 预设键默认是游戏的「额外」键：键盘上就是冲刺键，手柄上是左侧面键（Xbox X / PS □）。可在设置里改成「更换纹章」键（手柄上方面键）。
- 左右：切换预设一、二、三……，两侧显示相邻预设的缩略剪影，槽位和共享槽直接预览这套配装
- 按住预设键约 1 秒：把这个纹章当前的配装存进选中的预设
- 增加预设：最右边总有一个空的预设，存进去就多一套（最少显示 3 格，最多 10 套）
- 删除预设：按住另一个键约 1 秒（默认是「更换纹章」键 / 手柄上方面键），后面的预设会往前补位；提前松开就不会删
- 调换位置：按**上**拿起这套预设，左右移动，**确认**（或再按一次上 / 下）放下，**返回**则放回原处
- 确认：装备预设（与换纹章规则相同，需在长椅上）
- 返回：回到换纹章界面

预设按存档位保存（Silksong.DataManager），不修改游戏存档本身。

On the crest screen, rest on a crest and press the preset button (default: the game's Extra button, i.e. the dash key on keyboard / left face button on a controller). Left/right browses presets, hold the button to save the current loadout, confirm equips (at a bench), cancel goes back. There is always an empty preset at the end: save into it to add one (up to 10). Hold the other button (default: change-crest key / top face button) to delete a preset; later ones move up. Press up to pick a preset up, left/right to move it, confirm to put it down or cancel to put it back.

## 设置 / Settings
`BepInEx/config/io.github.harryliuliu.crestpresets.cfg`；装了 [ModMenu](https://thunderstore.io/c/hollow-knight-silksong/p/silksong_modding/ModMenu/) 的话，也可以在游戏的「选项 → Mod 选项」里改。
- Controls / Preset button：Extra（默认）或 Super；没选的那个用来删除预设
- Rules / Presets include shared slots：预设是否包含两个共享槽（默认开）
- Optional hotkeys：可选的不开菜单读取 / 保存热键，默认不绑

## 依赖 / Dependencies
- BepInEx-BepInExPack_Silksong
- silksong_modding-DataManager（及其依赖 silksong_modding-I18N）

## 构建 / Build
1. 把游戏的 `Data/Managed` 复制到 `游戏引用/Managed/`，把 `BepInEx/core` 复制到 `游戏引用/BepInEx-core/`（该文件夹已被 git 忽略，不会提交）。
2. `./tools/fetch-deps.sh`
3. `dotnet build -c Release` → `bin/Release/netstandard2.1/CrestPresets.dll`

打包给 mod 管理器（Thunderstore 格式）：`./tools/package.sh` → `分享测试包/Harryliuliu-CrestPresets-<版本>.zip`

## 目录 / Layout
- `src/`：源码
- `v0.x测试版/`：每个测试版本编译好的 dll、安装脚本和测试说明
