# 勇者小队全灭了。Mod

面向 Windows Steam 版《勇者小队全灭了。》（Annihilated），当前对应游戏构建 `26845264`。管理器使用 BepInEx 6 的 Unity IL2CPP 加载器。

| 目录 | 模块 |
| --- | --- |
| [mod_001_mod_manager](mod_001_mod_manager/) | Mod 管理器与一键安装器 |
| [mod_002_save_anywhere](mod_002_save_anywhere/) | 随时存档 |
| [mod_003_treasure_all](mod_003_treasure_all/) | 宝箱全拿 |
| [mod_004_new_game_plus](mod_004_new_game_plus/) | 多周目 |
| [mod_005_unity_exit_fix](mod_005_unity_exit_fix/) | Unity 退出修复 |
| [mod_006_skip_card_qte](mod_006_skip_card_qte/) | 跳过出牌 QTE，原作者为脆皮水母 |
| [mod_007_damage_9999](mod_007_damage_9999/) | 一刀 9999 |

精简版安装器提供 Mod 管理器和随时存档。覆盖安装时会读取当前随时存档状态并保留其他已安装模块。安装后可在游戏的「设置 → Mod 管理器」中查看可用模块。

- [下载安装器 v1.3.1](https://github.com/wegenerx/annihilated-mods/releases/tag/v1.3.1)
- [构建与部署](mod_001_mod_manager/README.md)
- [一键安装说明](一键安装/使用说明.txt)

构建原生模块时需要本机对应 Steam 构建的原版文件。加载器从 [BepInEx 官方构建页](https://builds.bepinex.dev/projects/bepinex_be) 获取。
