# 固定 tick 与回放

GameSession 由一个模拟调用方独占。每次 Step 消费一份按键状态、以弧度表示的一次性视角增量，发布新的 RenderSnapshot。宿主在连续补步时只把尚未消费的鼠标增量交给第一步。角度零点为正 X，向正 Y 转动时 yaw 增大，pitch 增大时抬头。FixedTickClock 采用整数余量按 60 Hz 转步，默认每次最多执行 8 步，TickAdvance 报告执行与丢弃数量。宿主失焦应暂停并 Reset，恢复时重新设置墙钟基准。

ReplayTape.Record 从 tick 0 的 session 录制。调用 Save / Read 将录制持久化为 JSON，Verify 从新的 session 逐 tick 核对 SHA-256。文件包含格式版本、模拟版本、tick 率、seed、地图和规则摘要、逐 tick 输入/摘要及最终 tick/摘要。地图摘要包含版本、可用的源文件指纹、生成几何、导航、出生点及物品；合成碰撞实现与规则逻辑的改变需要递增地图、规则或模拟版本。不同平台浮点一致性仍需跨平台重放实测。实时显示只消费 Snapshot，录制和核对可由无界面 runner 独立执行。

在子项目根目录运行以下命令。

```sh
dotnet build tests/GameCore.Checks -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/GameCore.Checks/bin/Release/net8.0/GameCore.Checks.dll
```
