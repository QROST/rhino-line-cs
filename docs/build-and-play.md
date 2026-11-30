# 本地构建与复测

在 Apple Silicon Mac 上使用 Rhino 8、.NET 8 SDK、Python 3 和带 macOS SDK 的 clang。从 rhino-line-cs 目录运行。仓库内 NuGet.Config 默认离线，RhinoCommon 8.32.26160.13001 及传递依赖需已缓存。空缓存的新机器可先显式运行一次 dotnet restore src/RhinoHost --source https://api.nuget.org/v3/index.json。游戏运行全部在本机。

```sh
python3 scripts/check.py
python3 scripts/host_build.py
python3 scripts/package.py
```

第一条会执行每个无界面测试项目，输出包含耗时、构建/运行退出码、测试程序集摘要和控制台记录的 .local/headless.json。第二条将 .rhp、依赖库和构建清单写到 .local/host/<buildID>/。第三条在 .local/packages/ 生成可安装的 Mac Yak 预览包和逐文件摘要。校验包的 SHA-256 后可将 .yak 拖入 Rhino，或解压到同一文件夹，在 PlugInManager 中选择该文件夹内的 LineCs.RhinoHost.rhp。所有伴随的 DLL 与 dylib 应保持在同一目录。启动前可用 LineCsHostProbe 查看加载身份。宿主复核步骤见 host-runner.md。

原型默认练习场为 Grid Yard。地图只读导入流程见 maps.md；独立规则、固定步长与回放见 core.md 和 objective.md。
