# macOS Rhino runner

在子项目根目录运行 `python3 scripts/host_build.py`，项目使用 .NET 8 SDK 及官方 RhinoCommon NuGet SDK 8.32.26160.13001。仓库使用离线源配置，本机已缓存该包。新机器可先用 `dotnet restore src/RhinoHost/RhinoHost.csproj --source https://api.nuget.org/v3/index.json`。Rhino 加载自身 RhinoCommon，产物目录不携带 RhinoCommon。

`python3 scripts/host_probe.py` 在空闲的 Mac 桌面启动一个专用 Rhino 进程，给它一份全新的出厂空白模板副本，退出后删除临时文档。并发 runner 使用系统进程锁。Rhino 已运行时，本入口交还桌面。GUI 需要本地权限及已激活的 Rhino。可用 `RHINO_APP` 选择实际安装包。Rhino 的 LoadPlugIn API 会记住本地插件路径。

成功或失败收据默认在 `.local/host/probe.json`，可用 `--output <path>` 指定。插件从当前内存程序集读取 build ID 和 MVID，并读取其 Location 的文件哈希；runner 在独立的 PE 读取器中读取基准 MVID。两侧必须匹配，同时检查每次启动的新 nonce、专用进程 PID、真实视口、UI 线程、空文档对象数量和文件指纹。构建目录名包含 Git 提交和源树摘要。收到此收据表示已执行加载探针；玩法、输入及性能各有独立验收门。

手动验证时，加载构建目录下的 `LineCs.RhinoHost.rhp`，运行 `LineCsHostProbe` 可在 Rhino 命令历史中读取 build ID 与 MVID。命令行入口见 [McNeel Mac 启动参数](https://docs.mcneel.com/rhino/8mac/help/en-us/information/startingrhino.htm) 和 [McNeel RhinoCode CLI](https://developer.rhino3d.com/en/guides/scripting/advanced-cli/)。

## 真实宿主情景

复测战斗反馈时，`--scene render` 会在已知人物位置、血量和遮挡面上逐项检查颜色、枪线、命中和生命条。`--scene iceworld` 通过实际游戏命令和同进程 Cocoa 按键拾枪、开火，保存两个开局视角、开火截图与整局结果。测试期间物理鼠标也能转动相机。收据中的 `acceptedShotSounds` 与 `acceptedFootsteps` 记录原生输出混音器接纳的音效次数，扬声器的实际听感需要试听。

`python3 scripts/host_probe.py --scene render` 检查参考遮挡面。用 `--scene play` 检查普通 Cocoa 窗口事件、练习场玩家视口、菜单/焦点通知、20 次进退、错误后清理、关闭专用建模文档。输入事件和通知由同进程夹具投递，物理键鼠另验。每份证据收据描述实际执行的版本与门。

将 `LINECS_ICEWORLD_BSP`、`LINECS_DUST2_BSP` 设为所选本地 BSP 的绝对路径。`--scene maps --timeout 540` 检查两张地图的正常命令、实际画面、完整对局、重开和换图。`--scene soak` 连续执行 30 分钟 Iceworld。输入保持真实会话语义，Esc 可中断；暂时失焦会释放指针并使连续运行门失败。为长跑启用当前测试 PID 的显示与系统防空闲断言，进程退出即释放。锁屏时 runner 会报告桌面不可用。

`--artifact-dir <目录>` 可指定已从本地 Yak 解包的产物及相邻的 `manifest.json`。目前分开记录每次探针的宿主占用、固定模拟 tick、模拟耗时及 CPU 提交耗时。视口绘制回调计数不具备显示帧率的验收含义。待运行的门请以本次 JSON 结果为准。

用 `--scene command-return` 检查玩家平时使用的 `LineCsPlay`。它从 Shaded 开始，在命令返回后由正常 Rhino 事件循环观察键盘移动、游戏 tick、视口重绘、观战和复活，最后执行 `LineCsStop` 并比较相机和原显示模式。安装 Yak 后可同时设置 `LINE_CS_TEST_INSTALLED=1` 并传入其解包的 `--artifact-dir`，通过 Rhino 自行发现的命令启动，再将内存中程序集身份与包逐项核对。

`--scene document-lifecycle` 可直接复测安装包。探针等待 Rhino 返回空闲，在独占的建模副本执行两次 `LineCsPlay` 和一次 `LineCsStop`。退出游戏后，它创建、回读、删除一个点并比较活动对象数及相机，保存副本。在第二次游戏捕获输入期间，它调用该副本窗口的标准关闭按钮动作，核对 `CloseDocument` 序号、活动文档、游戏释放和输入状态。收据中的 `model.tableAfter` 单列 Rhino 对象表的总数。

`scenarioResult` 记录场景门，`applicationExitOutcome` 单独记录测试进程在普通 `_Exit` 请求后的退出结果。最终 `result` 同时要求场景通过、原始文件未变、宿主自行以 0 退出。`processExitBeforeCleanup` 和 `processExitCode` 是清理前后实测退出码，`runnerSentTerminate` 和 `runnerSentKill` 标识 runner 是否发送了信号。
