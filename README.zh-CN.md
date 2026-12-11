# Rhino Line CS

[English](README.md) | 简体中文

**0.2.0 预览 · macOS Apple Silicon · CuriousArc / qrost。**

Rhino Line CS 是一个在 Rhino 8 模型视口里运行的离线线框竞技场游戏。它还原 GoldSrc CS 1.6 的经典回合——地面拾取武器、九个 Bot、安放与拆除目标——并把它们画成白色墙线、绿色队友和红色敌人。游戏全程只在本机运行，不发起任何网络请求；插件把当前视口切到 Rhino 内置的 Wireframe 显示模式，结束后恢复原状。

这是独立项目，不是 McNeel 或 Valve 的官方产品。

![Rhino 8 的 Perspective 视口中暂停的 Rhino Line CS：黑底白色墙线，一名带血条的红色敌人](assets/rhino-line-cs-viewport.png)

## 游玩

### 环境要求

- Apple Silicon 的 Mac。预览包只为 macOS arm64 构建和测试。
- 已激活的 Rhino 8。记录在案的宿主为 macOS 27.3 上的 Rhino 8.37.26307.15002。
- 仅从源码构建时需要：.NET 8 SDK、Python 3 和带 macOS SDK 的 Xcode 命令行工具（`xcrun clang`）。

### 安装预览包

1. 取得 [`releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak`](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak)。[同名收据](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak.json)记录整个包及包内每个文件的 SHA-256。
2. 用 Rhino 自带的 Yak CLI 安装，然后重启 Rhino：

   ```sh
   "/Applications/Rhino 8.app/Contents/Resources/bin/yak" install "/path/to/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak"
   ```

不安装也可以：把包解压到同一个文件夹，在 PlugInManager 中选择其中的 `LineCs.RhinoHost.rhp`，并让各 DLL 与 dylib 保持在同一目录。两种方式下都可用 `LineCsHostProbe` 读取实际加载的构建身份。

### 指令与操作

| Rhino 指令 | 结果 |
|---|---|
| `LineCsPlay` | 立即开始 Grid Yard 合成练习局 |
| `LineCsIceworld` | 选择 `fy_iceworld.bsp`，开始 5 对 5 地面拾取回合 |
| `LineCsDust2` | 选择 `de_dust2.bsp`，开始 5 对 5 爆破回合 |
| `LineCsResume` | 失焦或菜单暂停后，在原文档与视口重新捕获输入 |
| `LineCsStop` 或 `Esc` | 停止游戏并恢复视口与指针 |

WASD 移动，移动鼠标连续转向，左键开火，空格跳跃，C 蹲伏，持续按住 E 安放或拆除，松开即中断。失焦或打开菜单会释放鼠标并清除按住的键。

开局时插件把当前模型视口切到 Wireframe：黑底、白色墙线、绿色队友、红色敌人，人物上方有一条短血条。墙体挡住人物和血条。`Esc` 或 `LineCsStop` 恢复原有显示模式、背景和相机。被淘汰后画面跟随一名存活角色，优先队友，`Next round in …` 显示距重开的秒数。如果看到 `Paused`，回到游戏原来的视口并输入 `LineCsResume`。

脚步声按角色实际走过的地面距离触发，每次开枪播放一段独立的短音效。两种声音都随距离衰减：脚步到 500 个地图单位静音，枪声到 1,800 个单位静音。两种声音都由插件本地合成。

## 地图不随仓库分发

本仓库和任何安装包都不包含地图文件。导入器只读地打开你已有的 BSP，SHA-256 与记录的指纹不符时拒绝加载。

- `LineCsPlay` 不需要地图。Grid Yard 是一个合成练习场。
- 两张经典地图可用 `python3 scripts/fetch_maps.py` 下载。脚本先核对字节数与 SHA-256，再把两个固定版本的公共文件存入被 Git 忽略的 `.local/maps/`。这些镜像站与本项目无关；能否下载或使用某张地图，取决于你与该地图权利人之间。你也可以使用自己持有、指纹相同的副本。

| 地图 | 用于 | 字节数 | SHA-256 |
|---|---|---|---|
| `fy_iceworld.bsp` | `LineCsIceworld` | 124,792 | `d36fe2c8cb774a08c0ab25af403204162596d5729a74d22dd68946d382a69481` |
| `de_dust2.bsp` | `LineCsDust2` | 2,057,288 | `15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286` |

无界面检查同样不需要地图，只有 `MapPlay.IceworldChecks` 例外。

## 哪些已验证，哪些没有

自动检查、真实 Rhino 宿主结果和玩家证据在这里分开记录，互不冒充。完整收据见 [STATUS.md](STATUS.md) 与 [`evidence/`](evidence/)。以下是源码 `7865886` 对应的 0.2.0 预览：

**已通过**

- 无界面、无需 Rhino：12 个检查项目，其中 11 个不需要地图；另有 13 项 runner 单元测试。
- 已安装包在真实 Rhino 8.37 中完成一局 Iceworld：10 次拾取、26 次开火、7 次淘汰，T 方获胜；进入第 2 局，退出时相机和文档恢复。
- 真实 Rhino 中的合成场景：敌我颜色、黑底、半血显示、命中反馈和深度遮挡，挡板后的枪线像素为 0。
- 包内程序集在 Rhino 自带的 .NET 10 上通过命中、受阻和回放检查；同样的规则在 .NET 8 上通过无界面检查。

**尚未验证**

- 当前包的 20 次进退与建模恢复、30 分钟连续运行、实际显示帧间隔、GPU 耗时，以及 60 / 120 fps 目标。
- 合成的枪声与脚步在扬声器中的听感。目前只测了离线振幅。
- 换图测试中的 Dust2 会话在回合结算前暂停或关闭，探针没有记录具体原因。
- 任何真人游玩。目前没有玩家数据。

## 构建与检查

```sh
# 仅在 NuGet 缓存里还没有固定版本 RhinoCommon SDK 的机器上执行一次。
# NuGet.Config 有意不列任何包源。
dotnet restore src/RhinoHost/RhinoHost.csproj --source https://api.nuget.org/v3/index.json

python3 scripts/check.py          # 构建并运行无界面检查
python3 scripts/host_build.py     # 构建插件并记录构建身份；需要已安装 Rhino 8
python3 scripts/package.py        # 在 .local/packages/ 生成 Mac Yak 包
python3 scripts/release_check.py  # 本仓库的发布前检查
```

`host_build.py` 从 `Rhino 8.app` 读取 `RhinoCommon.dll` 以计算指纹；Rhino 装在别处时用 `RHINO_APP` 指定。`host_probe.py` 启动专用 Rhino 进程执行实机门，步骤见 [docs/host-runner.md](docs/host-runner.md)。GitHub Actions 工作流 [`.github/workflows/ci.yml`](.github/workflows/ci.yml) 运行其中既不需要 Rhino 也不需要地图的步骤。

## 目录结构

| 路径 | 内容 |
|---|---|
| `src/Contracts` | 共享记录类型：tick、形状、碰撞与场景几何 |
| `src/Movement` | 角色控制器与合成碰撞世界 |
| `src/MapCompiler` | 只读的 GoldSrc BSP v30 导入器：几何、碰撞、导航与触发体 |
| `src/Navigation` | 在编译后的导航图上核验路线 |
| `src/GameCore` | 固定步长模拟、队伍、Bot、回放、练习场与对局规则 |
| `src/Objective` | 爆破规则：安放、拆除、引信与回合结果 |
| `src/MapPlay` | 两张选定地图的 profile 及其固定指纹 |
| `src/MapScenarios` | Dust2 边界场景 |
| `src/RhinoRenderer` | 显示管道、HUD、深度处理与视口像素读取 |
| `src/RhinoHost` | Rhino 插件：指令、对局会话、Mac 输入与音频原生代码、探针 |
| `tests/` | 无界面检查项目与 runner 单元测试 |
| `tools/` | 回放与场景命令行工具 |
| `scripts/` | 构建、打包、核验、宿主 runner 与地图下载脚本 |
| `docs/` | 构建游玩、固定步长核心、地图、爆破规则与宿主 runner 说明 |
| `evidence/` | 收据与截图 |
| `releases/` | Yak 预览包，每个包旁边是它的收据 |

更多说明：

- [本地构建与游玩](docs/build-and-play.md)
- [地图的版本选择与布局核验](docs/maps.md)
- [固定 tick 与回放](docs/core.md) · [离线爆破规则](docs/objective.md)
- [真实 Rhino 验证与复现方式](docs/host-runner.md) · [macOS 真实呈现与 GPU 采样](docs/presented-frames.md)
- [已落盘并逐 tick 校验的实图回放](evidence/map-replays.json)
- [Dust2 角色走过的高差与 A/B 通路](evidence/maps-dust2-geometry.json)
- [Dust2 普通对局和两爆点边界测试](evidence/dust2-scenarios-headless.json)

## 首版合同与任务

模拟以固定 60 Hz 读取持有按键与累计的角度增量（弧度），局部玩家 ID 由快照指定。宿主 UI 线程消费最新不可变快照、提交有限次重绘并恢复所持资源。地图原点与轴向原样保留，展示比例为每个 BSP 单位对应 1 个 Rhino 模型坐标单位，游戏速度和体积始终在原单位中计算。

角色以中心为原点，站立半尺寸 (16,16,36)，蹲伏 (16,16,18)，步高 18。编译后使用预扩张 hull 1/3 的中心点追踪；合成原始盒体后端仅扩张一次。世界点射线用于视线和虚拟游戏命中。导航边验证需要实际角色从起点踏到终点。地图清单绑定来源、版本说明、字节数和 SHA-256。同名变体单独登记。游戏规则 profile 与几何分开。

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

接口唯一所有者为集成人。每一包在单独本地 worktree 开发，分支按 codex/rhcs-pNN 命名；一台桌面同时只有一个 Rhino runner。

格式与 API 依据见 [Valve 的 BSP 定义](https://github.com/ValveSoftware/halflife/blob/master/utils/common/bspfile.h)、[McNeel 的 DisplayConduit 指南](https://developer.rhino3d.com/en/guides/rhinocommon/display-conduits/) 和 [DisplayPipeline API](https://developer.rhino3d.com/api/rhinocommon/type/rhino.display.displaypipeline/)。[ReGameDLL_CS](https://github.com/rehlds/ReGameDLL_CS) 用作社区行为参考，游戏代码独立实现。

## 证据

`evidence/` 下的每份收据都记录实际执行的内容：构建身份、地图指纹、场景、输入、退出码与耗时。本仓库公开前写下的收据中，本机绝对路径已改写为 `$HOME` 与 `$CHECKOUT`，其余内容不变。`releases/` 中的每个包都与收据放在一起，便于复现核验：

```sh
python3 scripts/verify_release.py "/path/to/line-cs.yak" "/path/to/fy_iceworld.bsp" "/path/to/de_dust2.bsp"
```

它会把包解压到临时目录，用包内的实际托管 DLL 跑通两张地图。

## 许可与声明

源码以 Apache License 2.0 授权，见 [LICENSE](LICENSE)。[NOTICE](NOTICE) 列出本项目依赖或参考的第三方材料及其权利人。

项目名中的 "Rhino" 只说明插件运行在哪里。Rhino® 与 Rhinoceros® 是 Robert McNeel & Associates 的注册商标。Counter-Strike 是 Valve Corporation 的商标。

## 贡献与反馈

见 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [SECURITY.md](SECURITY.md)。
