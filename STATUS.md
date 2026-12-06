# Rhino Line CS · 2026-12-05

## 2026-12-05 独立仓库

子树从原开发仓拆成独立仓库，123 个历史提交原样保留。为公开发布只做整理，不改变构建、规则或任何测量值：

- 收据中的本机绝对路径改写为 `$HOME` 与 `$CHECKOUT` 占位符，共 12 个文件、142 处，其余字节不变，JSON 仍可解析。
- 删除只属于原开发仓的两份测试日志，以及两个收据里各一段同类摘要。它们不是本项目证据，也不属于任何验收门。
- 新增 `LICENSE`、`NOTICE`、英文 `README.md`、`CONTRIBUTING.md`、`SECURITY.md`、CI 与发布前检查 `scripts/release_check.py`。

拆分后的源码在全新目录运行 `python3 scripts/check.py`：12 个检查项目中 11 个通过，`MapPlay.IceworldChecks` 因未传入固定地图而按设计跳过；runner 单元测试 13 项通过。空的 NuGet 包目录下结果相同；随后从 nuget.org 还原 RhinoCommon 并编译插件成功，0 个警告，新构建的插件与 dylib 中没有本机路径。`python3 scripts/release_check.py` 通过。真实 Rhino 宿主门没有因这次整理重跑，CI 工作流还没有在 GitHub 上运行过，下面的实机结果属于源码 `7865886` 的安装包。

## 已安装的 0.2.0 战斗反馈预览

在 Mac 的模型视口输入 `LineCsIceworld`，选择经典 fy_iceworld.bsp 即可开始。插件自动切换到 Wireframe，使用黑底白墙、绿色队友和红色敌人。源码为 `7865886`，独立工作区重建得到逐字节相同的 172,343 字节安装包。实机进程通过 Rhino 自带的命令发现加载了已安装副本。[安装包](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak) · [构建及逐文件指纹](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak.json) · [独立复核](evidence/combat-0.2.0/independent-build.json)

| 本轮任务 | 验收结果 |
|---|---|
| 安全开局与拾枪 | Iceworld 每方五个原图后排出生位，各自面向本侧装备。50 对有向敌我组合的 2,700 条身体采样射线全部被地图挡住。游戏指令中保持初始朝向按 W 可拾到枪。[出生点和朝向](evidence/iceworld-opening-headless.json) · [已安装包实机回合](evidence/combat-0.2.0/combat-installed-ice-repeat.json) |
| 画面、命中与血条 | 已安装包在 Rhino 8.37 的可控场景中通过敌我颜色、黑底、半血显示、命中反馈和深度遮挡检查。挡板后的枪线像素为 0。实图开局两张图分别有 7,386 和 7,489 个白色结构像素，均可见队友，均未露出敌人。首发留下 978 个枪线像素。[合成场景](evidence/combat-0.2.0/combat-installed-render.json) · [真实地图截图](evidence/combat-0.2.0/combat-installed-ice-repeat-fy_iceworld-shot.png) |
| 命中规则 | 玩家与 Bot 共用站蹲、转身后的线框人物命中形状。头部一击淘汰，队友挡枪，身体按规则扣血。包内程序集在 Rhino 自带的 .NET 10.0.8 通过全部命中、受阻和回放测试。[结果](evidence/combat-0.2.0/independent-build.json) |
| 音效与回合 | 实机 Iceworld 这局共有 10 次拾取、26 次开火、7 次淘汰，T 方胜并进入第 2 局，退出时相机和文档恢复。原生输出混音器接纳了 26 声枪响、22 声脚步。离线测得两种声音在各自半径中点的振幅约为近处的四分之一。扬声器听感尚待人工确认。[实机回执](evidence/combat-0.2.0/combat-installed-ice-repeat.json) · [音量测量](evidence/audio-offline.json) |

首轮 Iceworld 实测的第一个开局样本没有白色墙线，画面指向近处的地面武器。开枪后的相机带有本次脚本未注入的俯角。该次拾枪、开火、回合及恢复检查通过，像素门失败；相同安装包重新启动后的两张开局截图都通过。[首次收据](evidence/combat-0.2.0/combat-installed-ice.json) · [复测收据](evidence/combat-0.2.0/combat-installed-ice-repeat.json)

独立复核编译全部 26 个子项目，12 个无界面检查项目与 6 个验收器用例通过。两图按相同输入逐 tick 回放，Dust2 的 13 项爆破用例全部通过。[独立复核](evidence/combat-0.2.0/independent-build.json)

当前安装包也在同一 Rhino 文档中从 Iceworld 切到了 Dust2。Dust2 两帧结构线和 13 项爆破场景通过，随后实际游戏会话在回合结算前暂停或关闭，探针没有留下具体触发原因。测试文档恢复，专用 Rhino 正常退出。第一次换图测试传入了错误的 Dust2 路径，两次结果均保留。[首次路径错误](evidence/combat-0.2.0/combat-installed-maps.json) · [换图及中断](evidence/combat-0.2.0/combat-installed-maps-fixed-path.json)

随后用同一错误路径复测新版 runner，预检指出 Dust2 文件缺失，Rhino 桌面占用为零。下次整局复测的收据可记录游戏发出的暂停原因或会话异常停止标志。这项诊断已做无界面验证，在 Rhino 内的记录情况待下次短测核对。[预检回执](evidence/combat-0.2.0/dust2-invalid-path-preflight.json)

本轮 6 个专用 Rhino 进程合计占用 239.492 秒，另有一次锁屏预检。可用性目录中的 9 条原远程委托渠道均已停用，本轮新增远程请求为 0；主模型和原生 agent 的 token 与增量费用未知。[用量、重试与逐次宿主耗时](evidence/combat-0.2.0/run-summary.json)

本轮桌面用于短测。剩余整体验收包括当前包的 20 次进退和建模恢复、30 分钟连续运行、实际显示帧间隔及 GPU 耗时。模拟步数与绘制回调均单独记录，60/120 fps 仍待实测。

## 0.1.1 视口修复记录

当时安装的 [0.1.1 Mac 预览包](releases/line-cs-0.1.1-preview.gd6e5c046ab6d-rh8_32-mac.yak) 对应源码 `d6e5c04`。Rhino 8.37 通过命令名自行找到安装目录中的插件，进程内 MVID 和各程序集指纹与安装包一致。独立工作区重建的整个包逐字节一致。[构建比对](evidence/viewport-0.1.1/byte-comparison.json)

| 验收 | 2026-12-01 结果 |
|---|---|
| 玩家报告的停顿 | 默认练习局不操作时，第 2.08 秒淘汰，第 9.42 秒复活。旧镜头固定 7.33 秒。新版自动跟随存活角色并显示重开倒计时。四种输入共完成 400 个无界面回合。[复现](evidence/grid-yard-continuity.json) |
| 正常命令 | Shaded 视口输入 `LineCsPlay`，切到内置 Wireframe。命令返回后的自然消息循环中 W 按下、松开、观战、复活均通过，第 2 局执行 `LineCsStop` 后原模式、相机、文档均恢复。14/14 项通过。[实机收据](evidence/viewport-0.1.1/installed-command.json) · [视口截图](evidence/viewport-0.1.1/installed-command.png) |
| 生命周期 | 20 次进入退出、失焦清键、菜单暂停、浮窗被动移动继续游戏、浮窗点击或拖动暂停、异常释放全部通过。第二个测试文档的退出后建模和关文档两项未通过。[实机收据](evidence/viewport-0.1.1/installed-lifecycle.json) |
| 双图 | 先行构建 `5f0b4d5` 在实际 Rhino 内完成 Iceworld、Dust2 两局并各自进入第 2 局，两图各两帧的结构线和 HUD 通过。Dust2 的特殊 B 点掉包回收用例在 Rhino 的 .NET 10 上失败，其余 12 项通过。包内无界面的 .NET 8 测试单独记录。[实机双图](evidence/viewport-0.1.1/wireframe-maps.json) · [包内对局](evidence/viewport-0.1.1/viewport-gameplay.json) |

随包源码在独立工作区通过 10 个 C# 测试项目和 4 个 Python 证据测试。使用临时旧版的 Rhino 已由用户保存退出。修复轮前五次真实宿主测试占用共 240.648 秒，包括一次启动退出和一次截图读取异常。上轮使用的远程模型渠道本轮在目录中显示禁用，新增远程推理请求为 0，主模型及本地 agent 计费用量未知。[无界面检查](evidence/viewport-0.1.1/headless.json)

### Dust2 掉包修正候选 0.1.2

在上述双图实测中，B 点的物体用射线落地后，.NET 10 得到的角色中心高度比地面边界低了约 0.000004 个地图单位，Bot 的站立碰撞体随即判为嵌入地板。源码 `6dd0b83` 改用角色移动所用的站立 hull 寻找支撑面。同一地图、初始状态和时限下，两个运行时现在都在第 30 tick 完成掉包回收。[旧版 .NET 10 复现](evidence/dust2-drop-0.1.2/before10.json) · [修正后 .NET 10](evidence/dust2-drop-0.1.2/fixed10.json) · [修正后 .NET 8](evidence/dust2-drop-0.1.2/fixed8.json)

[0.1.2 Mac 候选包](releases/line-cs-0.1.2-preview.g6dd0b8341338-rh8_32-mac.yak) 已独立重建。用 Rhino 随附的 .NET 10.0.8 加载候选包内八个游戏程序集，13 项 Dust2 场景全部通过。此处为无界面测试。已验证正常 Rhino 命令发现、实机视口与键鼠的是上面的已安装版本 0.1.1。[包指纹](evidence/dust2-drop-0.1.2/byte-comparison.json) · [运行时与场景收据](evidence/dust2-drop-0.1.2/packaged-rhino-dotnet10-scenarios.json)

专用测试进程中有三次在失败收据之后产生了 macOS 退出崩溃报告。旧 runner 的失败清理可能在 Rhino 正常退出期间发送终止信号，因此这些报告无法判定为游戏运行中崩溃。正常安装的 14 项命令验收与这些测试使用不同的进程。

## 2026-11-30 首个双图预览

[macOS arm64 安装包](releases/line-cs-0.1.0-preview.g730aaf13ff78-rh8_32-mac.yak) · [包及逐文件指纹](releases/line-cs-0.1.0-preview.g730aaf13ff78-rh8_32-mac.yak.json) · [安装、地图与操作](docs/build-and-play.md)

候选源码提交 `730aaf13ff7861929e0359829f00775a5394d914`。Mac 使用 macOS 27.3、Rhino 8.37.26307.15002、Rhino 内 .NET 10.0.8、.NET SDK 8.0.129。首批同时保留了真实地图、无界面对局、已执行的真实 Rhino 探针和待执行的宿主门。

| 任务 | 已取得的证据 | 剩余验收 |
|---|---|---|
| P01 合同 | 目录、统一形状、坐标、tick、地图/渲染/碰撞身份及 P01–P12 依赖已冻结 | 后续规则版本随回放一起升级 |
| P02 构建与 runner | 专用空白文档的真实 Rhino 回读 PID、随机挑战、加载 MVID 和 RHP SHA。最终 Yak 经干净 checkout 独立重建，20/20 成员和整包逐字一致 | 最终包的新宿主回执 |
| P03 模拟与回放 | 两图完整输入已保存，独立进程校验 Iceworld 952 tick、Dust2 3,986 tick；错误回放 SHA 被拒绝 | 人类玩家操作样本 |
| P04 线稿 | 原生遮挡测试的暴露线与遮挡前线各 22 个像素，挡板后为 0 | 旧游戏相机截图中结构线像素为 0；已改共面线深度偏移、裁切和 HUD。候选须在两张真图玩家视角各取两帧重验 |
| P05 输入恢复 | 已运行同进程 Cocoa 键鼠事件、菜单/焦点通知、20 次进入退出及相机恢复 | 物理键鼠、最终构建的第二文档关闭、异常后建模与恢复 |
| P06 运动 / P07 导入 | 两张固定 SHA 的 v30 BSP 均生成四种表示。真实 Dust2 同 XY 两层相隔 224 单位，实际控制器上下往返各走 22 段，垂直射线命中楼板 | 在实际 Rhino 中复核玩家高差通行 |
| P08 Iceworld / P09 Bot | 实图 24 个装备位、5 对 5；包内 DLL 跑出 9 次拾取、27 次射击、8 人淘汰，CT 胜后进入第 2 局。两队出生组合 144/144 双向可达 | 该 profile 将装备位统一为一种虚拟步枪；实机交互与可读性待验 |
| P10 Rhino 完整 Iceworld 局 | runner 已接指定地图、事件与重开检查 | 桌面锁定，真实地图未取得成功宿主回执 |
| P11 Dust2 | 两种真实爆点的 13 个边界场景通过。普通 seed 1 在 B 安放并引爆，2 和 22 在 A 安放后 CT 拆除。400/400 组出生组合双向连通，代表性 T/CT 出生点连续走到两爆点 | 实际 Rhino 操作、完整局和换图 |
| P12 包与稳定性 | 最终包 146,322 字节，独立重建用时 8.068 秒。包内实际 DLL 已完成双图无界面重开。已发现并修复旧候选的 SourceLink 构建路径差异 | 最终版 30 分钟连续宿主、实显帧间隔、长帧和 GPU 开销；60/120 fps 未验收 |

Iceworld 与 Dust2 的两份公共来源各自逐字匹配。Iceworld 的 16+16 同名变体已排除；选用版本为 12+12 中每队取五个出生点。Dust2 采用社区分发的 CS 1.6 字节，未与 Valve depot 做逐字比对。地图包体留在本地缓存，Yak 含源码构建的插件及其依赖。[Iceworld 来源](evidence/maps-iceworld.json) · [Dust2 来源](evidence/maps-dust2-source.json)

## 复核与消耗

- 八个 C# 无界面测试项目共 89 项检查通过，另有两个 Python 宿主收据反例通过。最终包的正常对局、13 项实图边界和各次耗时均在回执中。[无界面测试](evidence/release-headless.json) · [包内 DLL 对局](evidence/release-gameplay.json) · [独立打包](evidence/release-reproduction.json)
- LocalLLM remote delegate 共 4 批、10 项任务、16 次上游尝试，其中 6 次为网关 fallback；完整返回 0 项。有回报的输入 10,246 token、输出 23,300 token，其余 6 次用量未知。增量费用、主模型与本地 agent 的计费 token 均未知。[逐次计量](evidence/remote-delegation.json)
- 9 次真实 Rhino runner 测试合计占用 628.316 秒，包括 3 次成功探针与 6 次失败诊断。实显采样数为 0。用户量表、主动复玩与付费行为尚无数据。[加载](evidence/host-probe.json) · [遮挡](evidence/host-render.json) · [输入与进出](evidence/host-play.json) · [实显采样](evidence/presented-frames.json)

下一次可用的已解锁桌面先用最终 Yak 的解包目录复核实际加载字节，执行双图视角与 20 次恢复门，再在同一构建做整局、换图和 30 分钟长测。首个像素或生命周期失败会留下原始收据，供修正后重新验收。[复测步骤](docs/host-runner.md)
