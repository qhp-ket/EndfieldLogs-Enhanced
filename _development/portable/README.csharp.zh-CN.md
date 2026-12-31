# Endfield Logs - Enhanced 0.3.6 · C#／WPF

支持 Windows 10 2004 及以上版本的 x64 系统。将完整包解压到可写目录，运行 `EndfieldLogs-Enhanced.exe`。程序自带 .NET 运行时。

## 记录战斗

实时统计需要安装 [Npcap](https://npcap.com/#download)，安装时勾选 **Install Npcap in WinPcap API-compatible Mode**。在「设置」中选择游戏目录下的 `Endfield.exe`。**先启动抓包，再启动游戏。** 停止抓包后如需重新抓包，须重启游戏。

启动抓包时自动记录战斗，默认保存至 `.dev-gui/logs/battles/`。按 `Ctrl+I` 停止或重新开始记录，实时统计继续运行。输入记录需要管理员权限，仅在游戏位于前台时采集。

仅回看日志或使用连携 CD、终结技充能和特殊资源的图像识别，无需安装 Npcap。按 `Ctrl+O` 显示或隐藏浮窗，按 `Ctrl+Shift+O` 隐藏或恢复主窗口。

## 伤害浮窗

- **顶部**显示全队伤害、DPS 和战斗时长。隐藏标题栏后可悬停列名查看。
- **干员行**中，CRIT 为暴击率，DMG 为实际伤害，rDMG 为分配后的贡献。两列 rate 分别表示两者占全队伤害的比例。rDMG 条的淡红、淡橙、淡绿依次表示直伤、增益和资源贡献。
- **行下方**的黄条表示技力消耗，黄绿色和绿色分别表示返还与恢复。右下角显示净消耗及每格净消耗对应的伤害或贡献。重击、处决的回能单独统计。
- **底部**标明记录状态及当前显示的是实时数据还是历史战斗。

各伤害浮窗和战斗时间轴可分别选择实验性算法。算法只改变贡献分配，不改变实际伤害和导出的日志。说明与参数见「设置 → 实验性选项」。

## 回看与导出

双击战斗记录打开独立的时间轴，可同时对照多场战斗。「武器装备贡献」按干员列出词条和套装收益。双击技能块后，可在「逐击证据 → 分配明细」查看单次伤害的分配。

上传至 [ZMDLogs](https://zmdlogs.com/) 前，请将选中的单场战斗导出为 `.log`，再使用独立上传器。原始 `.jsonl` 和 Endaxis 模拟结果不能直接上传。

## 更新与迁移

可在「设置 → 关于与更新」获取正式版。手动升级时，退出客户端，将[新版完整包](https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/latest)解压到新目录，再复制旧版的 `.dev-gui` 文件夹至新版程序旁。另存的日志需保留原文件。Python／Qt 版的旧日志可通过「导入 trace…」载入。

[项目仓库](https://github.com/qhp-ket/EndfieldLogs-Enhanced) · 随包源码见 `_internal/source/SOURCE.zip`，许可与第三方声明见 `licenses/`。
