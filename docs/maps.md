# GoldSrc 地图导入

从用户持有、可合法读取的本机 BSP 只读导入。把路径、发行来源和版本说明作为独立参数传入。首次输出文件名、字节数、SHA-256 和实体清单。核对来源、出生点、目标实体和布局后冻结 SHA-256，后续加载把该值作为第 4 个参数。同名文件若摘要不同，导入器会拒绝已冻结的变体；另一次选型应另存清单。地图文件和 WAD 不随源码分发。

以下命令在 `rhino-line-cs/` 中执行。路径、来源和版本说明请替换为实际值。

```sh
dotnet run -c Release --project src/MapCompiler -- "/path/to/de_dust2.bsp" "local CS 1.6 install" "installation/build description"
dotnet run -c Release --project src/MapCompiler -- "/path/to/de_dust2.bsp" "local CS 1.6 install" "installation/build description" "<recorded-sha256>"
dotnet run -c Release --project tests/MapCompilerChecks
```

供上层调用的入口是 `GoldSrcMap.Load(path, source, version, expectedSha256)`。构建器校验小端版本 30、15 个 lump 的区间以及所用记录的尺寸、索引和拓扑。文件长度至多 64 MiB。贴图、光照和可见集的内容不参与本版输出。来源和版本说明由提供者填写。首次未指定摘要时，生成的身份供选型审核。

- `Geometry.VisibleEdges` 从面边界创建，保留非共面折线、合并相同端点和共享共面接缝。遮挡网格来自凸面三角扇，三角扇内部对角线不进入线稿。
- `Geometry.Collision` 保留模型 BSP 树。射线走 hull 0 节点及 leaf contents，站姿与蹲姿走 hull 1/3 clipnodes。角色中心与模型平移使用原坐标。体积扫掠以 1/32 个地图单位保留碰撞皮肤间隙，射线输出几何交点。碰撞摘要绑定原文件 SHA-256 和后端版本，写入回放身份。世界和无旋转的静态 `func_wall` 计入实体墙。无旋转的 `func_illusionary` 提供线稿和深度遮挡，行走和射线穿过；其表面不产生落脚点。Dust2 中仅接受由 `func_bomb_target` 指向且仅触发破坏的箱体（`spawnflags & 1`），本版在本局结束前保持可见和实体碰撞，其他动态模型等待相应规则。梯子、购买区、爆点等 brush volume 存入 `TriggerVolumes`，通过 `InsideTrigger` 以模型真实平面查询。点型爆点等实体保留在 `Entities`。动态门、可破坏物等未接入规则的 brush 单列 `DeferredBrushModels`；审核真实通路前须处理阻路项。带旋转的触发器列入 deferred，待接入其坐标转换。
- `Geometry.Navigation` 在可行走面中心与较大面的 80 单位 XY 格点上取样。各层分别按实际表面高度和站/蹲 hull 支撑查询投影。按三维距离及方向/距离分区选出邻居，中心线查询预筛候选，逐边实走决定可用路线。坡道、台阶、蹲行、落差与跨空隙需要 P06/P09 控制器验证。候选边初始为 `TraversalVerified=false`。编译器不给真实地图预置 A/B 或出生点坐标。
- 地图单位、Z 轴及原点由读取到的 BSP 决定，显示映射比例为 1。每次宿主测试应携带加载版本、地图指纹，以及使用的规则 profile。

夹具在测试运行时构造，含两个重叠的可行走高度、带负 surfedge 的相邻四边形、角色 hull、可平移 brush 和 trigger。地图身份使用独立合成名称。本地选择的经典 Iceworld BSP 为 124792 字节，SHA-256 为 `d36fe2c8cb774a08c0ab25af403204162596d5729a74d22dd68946d382a69481`。两个下载来源中的 BSP 逐字一致，另一个同名 16+16 出生点版本仅实体 lump 有差异，已排除。原图 12+12 个出生点，有 24 处地面配给来源和 1 个购买区域。详见 [Iceworld 比对](../evidence/maps-iceworld.json) 与 [Dust2 编译验收](../evidence/maps-dust2-geometry.json)。

用 `dotnet run -c Release --project tests/MapCompilerFieldCheck -- <地图路径> <来源> <版本> <SHA-256>` 复现实际控制器落地、导航边和出生位之间双向可达性。路径验证不含 Rhino 的实机帧率或完整对局。

字段定义依据 [Valve BSP v30](https://github.com/ValveSoftware/halflife/blob/master/utils/common/bspfile.h)。角色 hull 尺寸和类型依据 [Valve 实体工具定义](https://github.com/ValveSoftware/halflife/blob/master/dlls/util.h)。
