# macOS 真实呈现与 GPU 采样

专用 runner 在已解锁桌面加载同一构建、地图与测试文档。进入活动游戏视口，记录该进程 PID、加载的 build ID、地图 SHA-256、视口 UUID 和该视口占用的物理像素尺寸。把地图、相机和显示器刷新模式保持在取样条件内。每张地图分别取样，保留启动与稳定游戏两个区段。

在 runner 保持活动时执行下列命令。它使用本机 `metalperftrace listen --pid` 读取该 PID 的 Metal 图层，默认持续 20 秒。原始流与监听器诊断保存在被 Git 排除的 `.local/perf/`。宿主退出会提前结束采样。若专用进程没有发布图层数据，采集程序返回非零状态。SDK 提供的 `METAL_PERFORMANCE_PER_FRAME_SIGNPOSTS=1` 可加到专用进程启动环境。

```sh
python3 scripts/perf_capture.py --pid <runner-pid> --seconds 20 --map-sha256 <sha256> --build-id <loaded-id> --viewport <viewport-uuid>
```

在原始流中核对进程和图层、其像素尺寸及同一时段的游戏视口。软件可能用多个 Metal 图层绘制一个窗口；缺乏唯一对应关系时，游戏视口归属为 unknown。系统可能只输出周期性统计。逐帧的实际显示时间或显示间隔可用于计算 P50/P95/P99、最大帧间隔以及超过 16.67/33.33/50ms 的数量。周期统计本身保留其原始统计意义。GPU 开销按该图层每帧的 GPU 执行数据另列，并与宿主日志里的模拟和 CPU 显示提交时间对应。

本机 Xcode-beta 提供 `Game Performance Overview`、`Game Performance` 和 `Metal System Trace` 模板。专用 PID 的 Instruments 记录可以用 `xcrun xctrace export --input <trace> --toc` 检查表结构。导出识别完成的单个表时用 `--xpath` 选取 run 和 schema。`displayed-surfaces-interval` 涉及显示器表面归属，合成模式可能只看到窗口服务器表面。应用发出 present 请求、收到事件或 VSync 计数只用于关联。无法归属到该视口的数据在验收中记 unknown。

指标定义见 [Apple Metal 性能指标](https://developer.apple.com/documentation/xcode/understanding-metal-performance-hud-metrics) 与 [Apple Instruments 分析说明](https://developer.apple.com/documentation/xcode/analyzing-the-performance-of-your-metal-app/)。本机 SDK 的 `metalperftrace(1)` 和 `MetalPerformanceHUD(1)` 给出该版本的命令和输出边界。
