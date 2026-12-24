# mindsea-forge

MindSea 创造台：用大白话说出想法，Agent 把它写成兵器、功法、法术和符咒，检查、试打、改好，再放进 [游戏](https://github.com/FrankQDWang/mindsea-arena) 里用。

## 怎么用

用 Claude Code 打开这个文件夹，直接说想法，例如：

> 我想要一把重剑，先悬到对手头顶，再砸下来。
>
> 做一道符，对手的剑快打到我时，把我的剑拉回来挡。
>
> 把“回马”改得更狠一点，慢一些没关系。

做好以后，回到游戏的备战界面就能选到。不满意就接着说哪里不对。

不需要 API key。需要装有 Unity 6000.7（用它自带的编译器）和 Python 3。

## 已有的创造

| 名字 | 想法 |
| --- | --- |
| [回马](works/回马) | 飞剑绕到身后，再回头刺 |
| [坠岳](works/坠岳) | 重剑升到头顶，直砸下来 |
| [风轮](works/风轮) | 飞剑绕着对手转圈蓄势，再斜切进去 |
| [双燕](works/双燕) | 两把轻剑从左右横穿 |
| [借势](works/借势) | 平时护身，撞开来剑后反击 |

## 目录

- `works/`：创造出来的配置。
- `sparring/`：陪练用的几套，取自游戏自带的配置。
- `docs/手册.md`：写给 Agent 的创作手册。
- `forge`：检查、试打、看轨迹、调数字、放进游戏的命令，`./forge -h` 有说明。
- `core/`：[规则引擎](https://github.com/FrankQDWang/mindsea-core)，一切以它的裁定为准。首次克隆后运行 `git submodule update --init`。

配置放在 `~/MindSea/Loadouts/`，游戏从那里读取。
