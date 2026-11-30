# Rhino Line CS

独立的离线 Rhino 原生视口游戏子项目。首版按 GoldSrc CS 1.6 的经典 fy_iceworld 与 de_dust2 两张经过指纹核对的地图组织。先交付 Iceworld 的 1 名玩家与 9 个 Bot，再交付 Dust2 高程通行及 A/B 游戏目标。合成场景使用独立名称。

## 运行与复测

当前候选与剩余验收门见 [STATUS.md](STATUS.md)。先按[本机构建与游玩说明](docs/build-and-play.md)取得固定地图与 Mac 预览包。在 Rhino 模型视口输入 `LineCsIceworld` 或 `LineCsDust2` 后选择匹配的 BSP。`LineCsPlay` 可直接打开随包的 Grid Yard。实际测试身份由 `LineCsHostProbe` 打印。

- [地图的版本选择与布局核验](docs/maps.md)
- [已落盘并逐 tick 校验的实图回放](evidence/map-replays.json)
- [Dust2 角色走过的高差与 A/B 通路](evidence/maps-dust2-geometry.json)
- [Dust2 普通对局和两爆点边界测试](evidence/dust2-scenarios-headless.json)
- [真实 Rhino 验证与复现方式](docs/host-runner.md)
- [远程委托用量、失败与各次耗时](evidence/remote-delegation.json)

## 首版合同与任务

| 包 | 依赖 | 写入负责人及范围 | 验收门 |
|---|---|---|---|
| P01 | 环境清点 | 集成人，Contracts、合同、证据总账 | 一套编译可用的接口，构建、宿主与玩家结果分别记录 |
| P02 | P01 | 宿主负责人，RhinoHost、runner | 可重复构建；专用测试文档内回读已载入 DLL 的构建 ID、指纹与挑战值 |
| P03 | P01 | 核心负责人，GameCore | 固定 tick、不可变快照、按输入回放可复核 |
| P04 | P02、P03 | 显示负责人，RhinoRenderer | 指定视口遮挡、批量线稿、HUD、深度状态恢复，宿主录证 |
| P05 | P02、P03 | 输入负责人，RhinoHost | 同时按键、连续转向、失焦暂停与清键、相机/鼠标/文档恢复 |
| P06 | P01 | 运动负责人，Movement | 体积扫掠、贴地、台阶、坡度、贴墙、站蹲净空和重叠楼层夹具 |
| P07 | P01 | 地图负责人，MapCompiler | BSP v30 的 15 个 lump、来源指纹、结构线/遮挡/碰撞/导航；trigger 单列 |
| P08 | P03、P06、P07 | 游戏负责人，GameCore | 同一张 Iceworld 实图内拾取、交战、团队结算、重开 |
| P09 | P03、P06、P07 | AI 负责人，Navigation、GameCore | 路径、视线、攻击与脱困，实际控制器走过导航边 |
| P10 | P04–P09 | 唯一桌面 runner | 实际 Rhino 内完整 Iceworld 对局与重开，留存加载身份和地图 SHA |
| P11 | P03、P06、P07；实图集成在 P10 后 | 规则负责人，Objective；地图与宿主各自负责人 | Dust2 高低通路、A/B 携带/掉落/拾取/读条/结算/同 tick/重置 |
| P12 | P10、P11 | 集成人与独立 reviewer | 本地安装包，换图、30 分钟、20 次进出、失焦/菜单/关文档/异常、正常建模及复现 |

接口唯一所有者为集成人。每一包在单独本地 worktree 开发，分支按 codex/rhcs-pNN 命名；一台桌面同时只有一个 Rhino runner。模拟以固定 60 Hz 读取持有按键与累计的角度增量（弧度），局部玩家 ID 由快照指定。宿主 UI 线程消费最新不可变快照、提交有限次重绘并恢复所持资源。地图原点与轴向原样保留，展示比例为每个 BSP 单位对应 1 个 Rhino 模型坐标单位，游戏速度和体积始终在原单位中计算。

角色以中心为原点，站立半尺寸 (16,16,36)，蹲伏 (16,16,18)，步高 18。编译后使用预扩张 hull 1/3 的中心点追踪；合成原始盒体后端仅扩张一次。世界点射线用于视线和虚拟游戏命中。导航边验证需要实际角色从起点踏到终点。地图清单绑定来源、版本说明、字节数和 SHA-256。同名变体单独登记。游戏规则 profile 与几何分开。

真实宿主验收须绑定提交、完整构建身份、运行环境、地图指纹、场景、输入步骤与日志。60 fps 主目标和 120 fps 提升目标需用实际显示帧间隔、长帧、模拟、CPU 提交与可获得的 GPU 数据判断。费用、GPU、模型 token 等缺数据写 unknown。项目资料不包含商业地图包体。

格式与 API 依据见 [Valve 的 BSP 定义](https://github.com/ValveSoftware/halflife/blob/master/utils/common/bspfile.h)、[McNeel 的 DisplayConduit 指南](https://developer.rhino3d.com/en/guides/rhinocommon/display-conduits/) 和 [DisplayPipeline API](https://developer.rhino3d.com/api/rhinocommon/type/rhino.display.displaypipeline/)。[ReGameDLL_CS](https://github.com/rehlds/ReGameDLL_CS) 用作社区行为参考，游戏代码独立实现。
