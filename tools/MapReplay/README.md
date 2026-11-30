# 两张地图的输入回放

在 rhino-line-cs 目录下构建。record 使用选定地图的正常十人阵容和默认规则，记录到第一局结算并自动重开。脚本玩家前 40 tick 前进并开火，之后按住开火。其余九名角色使用 GameSession 内的 Bot 输入。每个 tick 的命令和完整模拟状态摘要写入一个 JSON 文件，默认保存到 .local/replays。终端回执包含文件名、地图/碰撞/程序/回放文件 SHA-256、逐 tick 核对数、结算与最终状态摘要。

```sh
dotnet build tools/MapReplay -c Release --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tools/MapReplay/bin/Release/net8.0/MapReplay.dll record fy_iceworld /path/to/fy_iceworld.bsp 22
dotnet tools/MapReplay/bin/Release/net8.0/MapReplay.dll record de_dust2 /path/to/de_dust2.bsp 1
dotnet tools/MapReplay/bin/Release/net8.0/MapReplay.dll verify de_dust2 /path/to/de_dust2.bsp /path/to/tape.json "$RECORDED_SHA256"
```

verify 重新打开文件、导入指纹锁定的 BSP、重建规则，并对每步状态及终局作比较。record 写盘后也会重新打开文件和地图完成核对。传入已记录的文件 SHA 可同时核对逐字节身份。在新的独立进程运行 verify 可以复验。两张地图分别使用各自的输入档；地图文件见 docs/maps.md，验收回执见 evidence/map-replays.json。
