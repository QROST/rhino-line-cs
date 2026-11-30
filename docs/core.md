# 固定 tick 与回放

GameSession 由一个模拟调用方独占。每次 Step 消费一份按键状态、以弧度表示的一次性视角增量，发布新的 RenderSnapshot。宿主在连续补步时只把尚未消费的鼠标增量交给第一步。角度零点为正 X，向正 Y 转动时 yaw 增大，pitch 增大时抬头。FixedTickClock 采用整数余量按 60 Hz 转步，默认每次最多执行 8 步，TickAdvance 报告执行与丢弃数量。宿主失焦应暂停并 Reset，恢复时重新设置墙钟基准。

ReplayTape.Record 从 tick 0 的 session 录制。调用 Save / Read 将录制持久化为 JSON，Verify 从新的 session 逐 tick 核对 SHA-256。文件包含格式版本、模拟版本、tick 率、seed、地图和规则摘要、逐 tick 输入/摘要及最终 tick/摘要。地图摘要包含版本、可用的源文件指纹、生成几何、导航、出生点及物品；合成碰撞实现与规则逻辑的改变需要递增地图、规则或模拟版本。不同平台浮点一致性仍需跨平台重放实测。实时显示只消费 Snapshot，录制和核对可由无界面 runner 独立执行。

在子项目根目录运行以下命令。

```sh
dotnet build tests/GameCore.Checks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.Checks/bin/Release/net8.0/GameCore.Checks.dll
```

## 合成团队对局

TrainingArena.Create(seed) 生成独立的 Grid Yard 测试场。十个出生位分成两队，玩家 ID 默认为 0。初始地面配给由规则和出生配置提供，人物走近且中间无遮挡时拾取。移动调用同一个 P06 控制器。站蹲体积、场景遮挡和队友遮挡都会影响游戏命中。每 tick 先移动与拾取，再按稳定 actor ID 计算射击，随后同时提交伤害，最后结算。双方都失去最后成员时判平，普通回合超时且双方存活也判平。回合间暂停后重置位置、生命、弹药、物品、冷却和按键。规则数据见 ArenaRules，合成场的配给不代表实际 Iceworld 变体。

```sh
dotnet build tests/GameCore.ArenaChecks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.ArenaChecks/bin/Release/net8.0/GameCore.ArenaChecks.dll
```

## 九个 Bot

Grid Yard 自动使用九个 Bot。它们从地面取得游戏装备，在能看见对手且队友未挡住时转向，等待明确的首次反应时间后开火。失去视线时先调查最后一次看见的位置，随后轮巡对方出生区域。直达和首尾连接都通过角色控制器验证；有障碍时走已验证的有向 A* 边，并读取站蹲条件。移动停滞触发短暂后退、侧移与重新寻路。节奏参数位于 ArenaRules。规则、物理后端 SHA-256、Seed、Bot 路线、决策计时和物品状态均参与回放核对。

```sh
dotnet build tests/GameCore.BotChecks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.BotChecks/bin/Release/net8.0/GameCore.BotChecks.dll
```

BotChecks 的 seed 22 脚本让玩家向前拾取后持续射击，覆盖胜负、回合重置和完整输入回放，另用墙体绕行和临时关门测试验证寻路与脱困。其结果属于合成场无界面验收。真实 Iceworld / Dust2 的路线覆盖、玩家操作、难度体验和帧率仍需单独实测。
