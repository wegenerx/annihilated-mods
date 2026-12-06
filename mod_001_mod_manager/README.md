# Annihilated Mod 管理器 1.3.1

适用 Steam 构建 26845264。打开「设置 → Mod 管理器」，或从标题的「Mod 管理器」直接进入同一页。用顶部「要调整的 Mod」下拉菜单选择模块。启用状态可跨模块暂存，点「应用并退出游戏」后重启生效。直接离开设置会放弃本次尚未应用的启用状态。原生 DLL 切换后，BepInEx 首次启动会重新生成互操作库，本机测试约需一分钟。

选择「多周目」可调整怪物与战斗收益、宝箱收益、事件经验。三项沿用原有配置文件并在选择时保存。标题「多周目」仍打开原有的继承选档界面。

| 开关 | 使用的功能 |
| --- | --- |
| 随时存档 | v3.4 的存读档、地图误触防护和选路恢复 |
| 宝箱全拿 | 原宝箱补丁，保留普通奖励和强化奖励处理 |
| 多周目 | v1.4 的继承、选档及难度设置 |
| Unity 退出修复 | 原两处判空修复 |
| 跳过出牌 QTE | Skip Card QTE v1.2 的 BepInEx 移植。为主角和伙伴自动判定，优先夺取，再比较命中区数量、预计直接伤害和距中央的距离。战斗中可按 F8 临时切换 |
| 一刀 9999 | 独立模块开关及「9999 无视护盾」战斗开关。后者默认关闭，开启后已命中的直接攻击会绕过格挡和屏障并造成 9999 伤害 |

跳过出牌 QTE 原作者为脆皮水母。管理器应用后在下次启动加载 QTE 插件。F8 的临时状态只持续到进程退出。此移植随现有 BepInEx 加载。

随时存档和宝箱全拿都开启时，使用与旧 v3.4 逐字节一致的 GameAssembly.dll。仅开启其中一个时，在 v3.4 上将另一个模块的入口还原为原版指令。两个都关闭时使用原版 DLL。Unity 退出修复切换原版和修补版 UnityPlayer.dll。多周目只增补了两个兼容指纹，配置和通关记录沿用原位置。

## 一键安装与升级

项目根目录的 [一键安装](../一键安装/) 提供安装器。全新目录会一并安装 BepInEx、管理器和勾选的随时存档。游戏内管理器按已有模块文件显示可用功能。安装器读取当前随时存档状态，覆盖升级时保留已装的其他模块及其配置。首次启动由 BepInEx 生成互操作程序集，可能联网下载 Unity 基础库。

打包时，将同批生成的模块与管理器产物、官方 BepInEx Win x64 IL2CPP ZIP 交给 `build_installer.py <构建目录> <BepInEx ZIP> <输出 EXE> --build-dir <临时目录> --steam-build 26845264 --loader-sha256 <ZIP SHA-256>`。精简安装包存放随时存档差分，从校验通过的原版重建对应变体。完整模块库仍可用现有构建流程生成。更新游戏构建时同步修订原版、各变体指纹及兼容表。升级管理器或模块时，在 `InstallerCompatibility.tsv` 保留旧版受管 DLL 指纹。同一游戏构建的历史原生补丁另记录对应启用位。遇到不同游戏构建或未知管理器与插件指纹，安装器会停止写入。

## 本机构建和部署

`build_modules.py` 从经校验的原版 GameAssembly.dll 以及原版和修复版 UnityPlayer.dll 生成原生模块。将输出放入构建目录的 `modules`。用 `Build-Managed.ps1` 指定游戏目录、Roslyn 的 csc.dll、.NET 6 引用程序集目录和同一个构建目录，生成管理器、托管插件和应用程序。各 Mod 源码位于项目根目录下独立的 `mod_001_*` 至 `mod_007_*` 文件夹。

游戏退出后，将 `modules`、`ApplyModules.exe` 放进游戏目录下的 `BepInEx/AnnihilatedModManager`，将管理器 DLL 放进 `BepInEx/plugins`。升级时如多周目已启用，使用同一构建的 `modules/Annihilated.NewGamePlus.dll` 更新现有插件。启动游戏后，在标题管理器选择要启用的模块，再点「应用并退出」。

## 回退到安装前

备份位于 [旧方案备份与校验清单](D:/Libraries/projects/python/codex_temp/20261206_annihilated_mod_manager/before/sha256.json)。退出游戏后移出 `BepInEx/plugins/Annihilated.ModManager.dll`，再从备份的 `game` 目录还原 `GameAssembly.dll`、`UnityPlayer.dll` 及 `BepInEx/plugins/Annihilated.NewGamePlus.dll`。如需恢复旧配置，另有独立的配置副本。存档备份在原游戏的 `Saves_backup` 下。
