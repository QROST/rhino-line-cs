# macOS Rhino runner

在子项目根目录运行 `python3 scripts/host_build.py`，项目使用 .NET 8 SDK 及官方 RhinoCommon NuGet SDK 8.32.26160.13001。仓库使用离线源配置，本机已缓存该包。新机器可先用 `dotnet restore src/RhinoHost/RhinoHost.csproj --source https://api.nuget.org/v3/index.json`。Rhino 加载自身 RhinoCommon，产物目录不携带 RhinoCommon。

`python3 scripts/host_probe.py` 在空闲的 Mac 桌面启动一个专用 Rhino 进程，给它一份全新的出厂空白模板副本，退出后删除临时文档。并发 runner 使用系统进程锁。Rhino 已运行时，本入口交还桌面。GUI 需要本地权限及已激活的 Rhino。可用 `RHINO_APP` 选择实际安装包。Rhino 的 LoadPlugIn API 会记住本地插件路径。

成功或失败收据默认在 `.local/host/probe.json`，可用 `--output <path>` 指定。插件从当前内存程序集读取 build ID 和 MVID，并读取其 Location 的文件哈希；runner 在独立的 PE 读取器中读取基准 MVID。两侧必须匹配，同时检查每次启动的新 nonce、专用进程 PID、真实视口、UI 线程、空文档对象数量和文件指纹。构建目录名包含 Git 提交和源树摘要。收到此收据表示已执行加载探针；玩法、输入及性能各有独立验收门。

手动验证时，加载构建目录下的 `LineCs.RhinoHost.rhp`，运行 `LineCsHostProbe` 可在 Rhino 命令历史中读取 build ID 与 MVID。命令行入口见 [McNeel Mac 启动参数](https://docs.mcneel.com/rhino/8mac/help/en-us/information/startingrhino.htm) 和 [McNeel RhinoCode CLI](https://developer.rhino3d.com/en/guides/scripting/advanced-cli/)。
