# MindSea 创造台

用大白话说出想法，你自己的 Agent 把它写成兵器、功法、法术和符咒，检查、试打、改好，再放进 [游戏](https://github.com/FrankQDWang/mindsea-arena) 里，由你来操作。

Codex、Claude Code、Antigravity 都能用。不需要 API key，也不需要 Unity。

## 接入你的 Agent

把下面这段话发给你的 Agent：

> 从 https://github.com/FrankQDWang/mindsea-forge/releases/latest 下载适合我电脑的压缩包，解压到一个临时文件夹，在里面运行 forge install。然后读我的用户文件夹下 MindSea/AGENTS.md，告诉我能做什么。

以后用 Agent 打开 `MindSea` 文件夹，直接说想法就行，它会自己读到说明。更新也是同一段话，你自己的招式不会被覆盖。

在同一个文件夹里，也可以让它上场：说“上场跟我打一场”，再到游戏的备战界面把对手选成“你的 Agent”。

想自己动手的话，压缩包这样选，解压后在里面运行 `./forge install`（Windows 是 `.\forge.exe install`）：

| 电脑 | 文件 |
| --- | --- |
| 苹果芯片的 Mac | `mindsea-forge-mac-apple.zip` |
| Intel 的 Mac | `mindsea-forge-mac-intel.zip` |
| Windows | `mindsea-forge-windows.zip` |
| Linux | `mindsea-forge-linux.zip` |

Mac 上用浏览器下载时，系统会拦住没有经过苹果认证的程序。让 Agent 下载就不会遇到。

## 试过和没试过的

- Codex 和 Antigravity：先开 Agent、后开游戏，能上场打（2026-12-25，在 Mac 上）。只看说明从头创造，用 Codex 试过。
- Claude Code：能认出配置，创造和上场都还没有完整试过。
- Windows 和 Linux：检查、试打、放进游戏、安装都自动试运行过，没有连过游戏。

## 怎么说想法

> 我想要一把重剑，先悬到对手头顶，再砸下来。右键不等它升高，立刻砸。
>
> 做一道符，对手的剑快打到我时，把我的剑拉回来挡。
>
> 把“回马”改得更狠一点，慢一些没关系。
>
> 看看我刚才那场，为什么输了？帮我改一改。

做好以后，回到游戏的备战界面就能选到，每个键做什么会在战斗里用得上时提示。每套还附一张操作卡，说清看到什么时该做什么、错过会怎样，卡上的话都让程序核对过。不满意就接着说哪里不对，觉得旧的更好就说“退回上一版”，每一版都留着。

所有招式共用一组键：左键主招，右键变招，E 施法，1 和 2 选兵器，方向键走位。细节由招式自己完成。

## 已有的创造

| 名字 | 想法 | 右键 |
| --- | --- | --- |
| [回马](works/回马) | 飞剑绕到身后，再回头刺 | 不绕了，直接刺 |
| [坠岳](works/坠岳) | 重剑升到头顶，直砸下来 | 不等升高，提前砸 |
| [风轮](works/风轮) | 飞剑绕着对手转圈蓄势，再斜切进去 | 提前切入 |
| [双燕](works/双燕) | 两把轻剑从左右横穿 | 不等站稳，提前穿 |
| [借势](works/借势) | 平时护身，撞开来剑后反击 | 不等来剑，主动出击 |
| [续势](works/续势) | 从借势变来：点一下左键，先接来剑，松手也会追完 | 马上停追，收回身前 |
| [借壁](works/借壁) | 飞剑掠过对手，撞上他身后的墙，弹回来从背后刺 | 不撞墙，直接刺 |
| [藏锋](works/藏锋) | 剑藏在背后，对手靠近就窜出去刺。由 Codex 只看说明写成 | 收回背后，按住不出剑 |

## 文件夹

- `AGENTS.md`：写给 Agent 的说明，三家都会自动读。`CLAUDE.md` 只是指向它。
- `works/`：创造出来的配置。
- `sparring/`：陪练用的几套，取自游戏和规则引擎自带的配置。
- `strong/`：程序优化出来的强招，都是开局猛冲，只用来试招。
- `docs/手册.md`：写给 Agent 的创作手册。`docs/上场.md`：Agent 上场打时看的说明。
- `forge`：检查、试打、看轨迹、调数字、复盘、放进游戏的命令。

配置放在 `~/MindSea/Loadouts/`，游戏从那里读取。对战记录在 `~/MindSea/Battles/`，由游戏写入。

## 改源码

`git clone --recurse-submodules` 之后直接运行 `./forge`，它会先编译 `tool/` 和 [规则引擎](https://github.com/FrankQDWang/mindsea-core)。需要 Unity 6000.7 自带的 dotnet，或 .NET 10 SDK。推送 `v` 开头的标签会自动打包、试运行并发布。
