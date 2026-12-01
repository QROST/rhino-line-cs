# 固定 tick 与回放

GameSession 由一个模拟调用方独占。每次 Step 消费一份按键状态、以弧度表示的一次性视角增量，发布新的 RenderSnapshot。宿主在连续补步时只把尚未消费的鼠标增量交给第一步。角度零点为正 X，向正 Y 转动时 yaw 增大，pitch 增大时抬头。FixedTickClock 采用整数余量按 60 Hz 转步，默认每次最多执行 8 步，TickAdvance 报告执行与丢弃数量。宿主失焦应暂停并 Reset，恢复时重新设置墙钟基准。

ReplayTape.Record 从 tick 0 的 session 录制。调用 Save / Read 将录制持久化为 JSON，Verify 从新的 session 逐 tick 核对 SHA-256。文件包含格式版本、模拟版本、tick 率、seed、地图和规则摘要、逐 tick 输入/摘要及最终 tick/摘要。地图摘要包含版本、可用的源文件指纹、生成几何、导航、出生点及物品；合成碰撞实现与规则逻辑的改变需要递增地图、规则或模拟版本。不同平台浮点一致性仍需跨平台重放实测。实时显示只消费 Snapshot，录制和核对可由无界面 runner 独立执行。

在子项目根目录运行以下命令。

```sh
dotnet build tests/GameCore.Checks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.Checks/bin/Release/net8.0/GameCore.Checks.dll
```

## 合成团队对局

当前模拟版本为 7。玩家与 Bot 的游戏射线和线框人物共用随朝向、站蹲变化的头部与身体几何。头部命中直接淘汰，队友和墙面会截断射线。快照保留最近 6 tick 的枪线，脚步和开枪音效只在各自发生的 tick 发布。版本 6 的回放可在旧构建重播，新构建的回放需要重新录制。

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

## Dust2 目标接口

在 MatchDefinition 指定 DemolitionSetup 会启用爆破结算。装配器传入 A/B 的可达站立中心、实际触发体查询、稳定的区域 SHA-256、ObjectiveProfile 和初始持有者。首局由 CarrierId 指定，后续回合按稳定的 T 阵营编号轮换携带者。装备由 ArenaRules.SpawnAmmo 和可选的 CT 工具包名单确定。负数物品 ID 用于两处地面标记与 C4。快照的 ObjectiveHud 显示持有者、操作进度、爆点和倒数，ObjectiveState 提供结构化规则状态。玩家在区域内持续按 Use 安放，在已安放目标附近持续按 Use 拆除。释放、失去资格或中途死亡会中断。角色与物体之间的地图遮挡参与拾取和拆除判断。

每个模拟 tick 先更新角色和伤害，再将本 tick 所有玩家的实际状态交给 DemolitionRound。回合只按目标结果结算。已安放时继续处理拆除或引爆；下一局重新创建 C4、装备和计时状态。Bot 携带者用导航抵达明确的 A/B 目标并持续操作，掉落后 T 追取，安放后 CT 前往装置并持续拆除。对局回放绑定触发体 SHA-256、站点、规则、工具包分配和全部目标计时状态。

```sh
dotnet build tests/GameCore.DemolitionChecks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.DemolitionChecks/bin/Release/net8.0/GameCore.DemolitionChecks.dll
```
