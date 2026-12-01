# 本地构建与复测

在 Apple Silicon Mac 上使用 Rhino 8、.NET 8 SDK、Python 3 和带 macOS SDK 的 clang。从 rhino-line-cs 目录运行。仓库内 NuGet.Config 默认离线，RhinoCommon 8.32.26160.13001 及传递依赖需已缓存。空缓存的新机器可先显式运行一次 dotnet restore src/RhinoHost --source https://api.nuget.org/v3/index.json。游戏运行全部在本机。

```sh
python3 scripts/check.py
python3 scripts/host_build.py
python3 scripts/package.py
```

第一条会执行每个无界面测试项目，输出包含耗时、构建/运行退出码、测试程序集摘要和控制台记录的 .local/headless.json。第二条将 .rhp、依赖库和构建清单写到 .local/host/<buildID>/。第三条在 .local/packages/ 生成可安装的 Mac Yak 预览包和逐文件摘要。校验包的 SHA-256 后可用 Rhino 自带的 Yak 安装本地文件，重启 Rhino 后执行命令。也可解压到同一文件夹，在 PlugInManager 中选择该文件夹内的 LineCs.RhinoHost.rhp。所有伴随的 DLL 与 dylib 应保持在同一目录。启动前可用 LineCsHostProbe 查看加载身份。宿主复核步骤见 host-runner.md。

原型默认练习场为 Grid Yard。地图只读导入流程见 maps.md；独立规则、固定步长与回放见 core.md 和 objective.md。

## 游玩

运行 `python3 scripts/fetch_maps.py` 可将固定版本下载到 `.local/maps/`，已有文件会先核对字节数与 SHA-256。也可以选择自己已有、摘要相同的 BSP。

在普通模型视口输入以下 Rhino 命令。命令接受本地文件选择，并在进入前比对固定 SHA-256。

| 命令 | 结果 |
|---|---|
| LineCsPlay | 立即开始 Grid Yard 合成练习局 |
| LineCsIceworld | 选择 fy_iceworld.bsp，开始 5 对 5 地面拾取回合 |
| LineCsDust2 | 选择 de_dust2.bsp，开始 5 对 5 爆破回合 |
| LineCsResume | 失焦或菜单暂停后，在原文档与视口重新捕获输入 |
| LineCsStop 或 Esc | 停止游戏并恢复视口与指针 |

开局时插件将当前模型视口切到 Rhino 内置 Wireframe（线框），自动绘制黑底、白色墙线。绿色是队友，红色是敌人。人物上方的短条显示剩余生命，墙体会挡住人物和血条。自己的生命值和血条在左下角。按 Esc 或执行 `LineCsStop` 会恢复原有显示模式、背景和相机。

玩家被淘汰后，画面上的 `Watching` 表示正在观战存活角色，优先选择队友。回合结算时，`Next round in …` 显示距重开的秒数，下一局自动恢复第一人称控制。如果看到 `Paused`，回到游戏原来的视口并输入 `LineCsResume`。

WASD 移动，移动鼠标连续转向，左键开火，空格跳跃，C 蹲伏。E 持续互动，松开会中断安放或拆除。失焦或菜单会释放鼠标并清除按键。Iceworld 的当前 profile 将地图原有 24 个装备位映射为同一种虚拟步枪。Dust2 发放初始弹药并让双方使用独立回合目标。结束后会自动重开。

Iceworld 双方从掩体后的原图出生位开始。开局保持初始朝向按住 W，走近地面的金色装备即可拾枪。开火会短暂显示一条金色枪线。命中身体时准星旁显示 `HIT`，击中头部显示 `HEADSHOT` 并立即淘汰对手。受到伤害时自己的血条短暂变红。

脚步声按角色实际走过的地面距离触发，开枪时播放独立的短音效。声音随与当前视角的距离衰减，到 500 个地图单位时脚步静音，到 1,800 个单位时枪声静音。两种声音都由插件本地合成。

无界面核心测试不需要 BSP。实图检查需要本机地图。用以下命令以真实地图路径复测完整对局、导航或 Rhino 切换。field check 的后三个参数是来源说明、版本和固定 SHA-256，实际值见 evidence/maps-iceworld.json 与 docs/maps.md。

```sh
dotnet run -c Release --project tools/MapRun -- fy_iceworld "/path/to/fy_iceworld.bsp"
dotnet run -c Release --project tools/MapRun -- de_dust2 "/path/to/de_dust2.bsp"
dotnet run -c Release --project tests/MapCompilerFieldCheck -- "/path/to/de_dust2.bsp" "local copy" "CS 1.6" 15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286
LINECS_ICEWORLD_BSP="/path/to/fy_iceworld.bsp" LINECS_DUST2_BSP="/path/to/de_dust2.bsp" python3 scripts/host_probe.py --scene maps --timeout 300
```

## 复验交付包

预览包随附同名 .yak.json，记录完整包和 19 个运行文件的摘要。Mac 的本地安装命令示例为 `"/Applications/Rhino 8.app/Contents/Resources/bin/yak" install "/path/to/line-cs.yak"`。[McNeel Yak CLI 参考](https://developer.rhino3d.com/en/guides/yak/yak-cli-reference/)

`python3 scripts/verify_release.py "/path/to/line-cs.yak" "/path/to/fy_iceworld.bsp" "/path/to/de_dust2.bsp"` 会在新的临时目录解包，只复制两个控制台入口，然后用包中的实际托管 DLL 验证双地图玩法。发布候选的实机门记录在 [STATUS.md](../STATUS.md)。
