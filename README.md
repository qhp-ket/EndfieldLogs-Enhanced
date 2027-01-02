# Endfield Logs - Enhanced

《明日方舟：终末地》的第三方战斗日志客户端，基于 ZMDLogs / Endfield Logs 源码开发。
可实时查看队伍伤害与干员贡献，也可在战斗时间轴上回看技能、增益和操作记录。

**[下载 Windows x64 便携版](https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/latest)** · 当前版本 **0.3.8** · 支持 Windows 10 2004 及以上版本，自带 .NET 运行时。

**实时抓包需要安装 [Npcap](https://npcap.com/#download)**，安装时勾选 **Install Npcap in WinPcap API-compatible Mode**。只查看已有战斗日志可跳过这一步。

![战斗浮窗实机演示，左上为普通伤害统计，右上为实验性附着贡献统计](./_development/docs/images/combat-overlays.jpg)

## 伤害浮窗读数

浮窗顶部依次为全队总伤害、DPS 和战斗时长。干员名下的 CRIT 为本场暴击率。右侧两组数据分别为实际伤害（DMG）与分配后的伤害贡献（rDMG），各自的 rate 表示占全队总伤害的比例。

图中两扇浮窗对应同一场战斗。陈千语实际造成 **812,799** 点伤害，占全队的 **20.7%**。计入附着贡献后，她的 rDMG 从左侧的 **413,356（10.5%）** 增至右侧的 **649,614（16.6%）**，全队总伤害保持不变。

背景条的长度以当前排名第一的干员为基准。rDMG 条分为自身伤害（淡红）、增益贡献（淡橙）和提供附着等资源（淡绿）三部分。资源贡献仅在开启「附着资源贡献」时显示。悬停在干员名上，可查看直伤与拐力中来自武器词条、装备词条和套装的贡献。

每行下方的两条细线分别表示技力消耗（上）和返还与恢复（下）。右下角列出净消耗和每格技力对应的伤害或贡献。浮窗底部标明记录状态和数据来源。

## 功能概览

| 功能 | 说明 |
| --- | --- |
| 伤害统计 | 实时查看各干员的伤害、贡献和技力收支，默认按 rDMG 排序 |
| 附着资源贡献（实验性） | 消耗附着时，将部分贡献分给施加附着的干员。可与普通统计同屏对照，不改变实际伤害 |
| 直伤归因贡献（实验性） | 伤害者和增益提供者共同促成伤害增益，伤害者保留部分增益贡献 |
| 自拐视为拐（实验性） | 将自身增益计入拐力区，与队友增益共同分配。若伤害者自拐较高，其总贡献可能显著提升 |
| 战斗时间轴 | 对照技能、伤害曲线、技力与失衡，逐击查看贡献分配。可按干员和敌方筛选 BUFF，追踪连击的叠加、消耗与增伤区间 |
| 战斗日志 | 导入和回看战斗记录，导出单场日志供 ZMDLogs 上传器使用 |
| 输入记录 | 对照操作与技能释放时间。仅记录游戏在前台时的键鼠和手柄输入，启用时需管理员授权 |
| 连携 CD | 查看连携技剩余冷却时间，冷却结束时提醒 |
| 终结技充能 | 查看各干员的充能进度和充能效率 |
| 特殊资源 | 跟踪熔火、猎矢、启示、青霆剑等干员专属资源 |
| BUFF 监控 | 置顶显示「狼之绯-狼血」的层数或满层剩余时间。我方与敌方效果可分别筛选，按剩余时间排序 |
| UID 遮挡 | 在直播或录屏时遮挡游戏 UID |
| [Endaxis 工程（实验性）](./_development/docs/endaxis.md) | 将单场战斗导出为工程，或导入工程在本地模拟战斗 |

客户端通过 Npcap 被动抓包，调用本机游戏的 `GameAssembly.dll` 解码。整个过程不向游戏进程注入代码或安装钩子，不读写游戏内存，也不修改游戏文件。

战斗时间轴的「技能伤害构成」按技能统计实际伤害。「技能贡献构成」按当前算法列出每名干员的直伤、拐力和资源贡献，可筛选分区或合并同一分类。表内占比以当前筛选结果为准，背景条以其中最高项为准。选择「资源贡献」还可查看消耗的资源权重。

在「武器装备贡献明细」中选择干员，可查看武器各词条、装备属性与套装效果的贡献。选中技能块后，进入「详情 → 逐击证据」，点击「分配明细」可查看单次伤害的分配。

## 使用便携包

从[发布页](https://github.com/qhp-ket/EndfieldLogs-Enhanced/releases/latest)下载完整包（文件名以 `-csharp-windows-x64.zip` 结尾），解压到新的可写目录，双击 `EndfieldLogs-Enhanced.exe`。

- **实时统计**　在「设置」中选择游戏目录下的 `Endfield.exe`，回到首页点击「启动抓包」，再启动游戏。
- **图像识别**　连携 CD、终结技充能和特殊资源可独立于抓包使用。在「悬浮窗 → 图像识别与队伍…」选择游戏窗口和干员，启用对应浮窗。
- **历史记录**　在「战斗日志」点击「导入 trace…」，双击记录打开战斗时间轴。连续加载多场战斗时，时间轴按点击顺序打开。旧版 `.jsonl` 和 `.log` 均可直接导入。
- **更新软件**　在「设置 → 关于与更新」检查并安装更新。检查和下载更新共用「下载源」，可选择 GitHub 官方、自动检测或指定镜像。

**启动抓包时自动开始记录。** 识别到战斗结束后，记录自动加入列表，实时伤害浮窗保留本场结果。按 `Ctrl+I` 可停止或恢复记录，实时统计不受影响。停止抓包后若需重新抓包，须重启游戏。

按 `Ctrl+O` 显示或隐藏浮窗，按 `Ctrl+Shift+O` 隐藏或恢复主窗口。更多操作见[便携版使用说明](_development/portable/README.csharp.zh-CN.md)。

## 从源码开发

本体使用 .NET SDK 10.0.403、C# 和 WPF，目标 Windows x64。准备 SDK 与运行资源后，直接双击仓库根目录 `Start-GUI.cmd`，会增量构建并打开当前源码版；不需要进入 `bin/`。也可手动执行：

```powershell
dotnet restore _internal/dotnet/EndfieldLogs.slnx --locked-mode
dotnet run --project _internal/dotnet/Desktop/EndfieldLogs.Desktop.csproj -c Release --no-restore
```

资源准备与本地验证工具使用 Python；本体运行仅使用包内 .NET／WPF 和批准的原生依赖。
工程职责、固定 Python 参考与工具链设置见 [迁移说明](_development/docs/csharp-migration.md)。

| 目录 | 内容 |
| --- | --- |
| `_internal/dotnet/` | C# 本体、WPF 界面、分类差分与契约验证 |
| `_internal/data/`、`jsondata/` | 精简运行数据、来源清单与规则，见 [数据维护](_internal/data/README.md) |
| `_development/` | 当前维护的测试、工具、中文文档，见 [开发导航](_development/README.md) |

Git 采用源码白名单，个人状态、真实日志、原始数据、安装环境及发行产物留在本地。
`.gitattributes` 指定源码 LF、Windows 启动脚本 CRLF，校验敏感资源保留原字节。

### 功能实现链路

以下代码路径相对 `_internal/dotnet/`：

| 功能 | 实现链路 | 代码入口 |
| --- | --- | --- |
| 采集与日志 | Npcap → TCP 重组 → 解密／分帧 → protobuf → 业务事件 → 按需写入 session 和 [trace JSONL v3](./_development/docs/trace-jsonl.md) | `Native/`、`Capture/`、`Protocol/`、`Runtime/Capture/`、`Runtime/Events/`、`Runtime/Tracing/`、`Core/Tracing/` |
| 实时伤害／贡献 | 战斗事件增量摄取 → 基线／效果／逐击归因 → 按订阅发布简报 | `Core/Ingestion/`、`Core/Reporting/`、`Core/Realtime/`、`Runtime/Realtime/` |
| 战斗日志与战斗时间轴 | 文件范围索引 → 选中后后台分析 → 原生时间轴及证据详情 | `Runtime/History/`、`Desktop/Presentation/` |
| 浮窗 | v2 JSON 皮肤 → 最小数据订阅 → Direct2D／DirectWrite 绘制 → 原生窗口 | `Runtime/Overlays/`、`Desktop/Overlays/`、`Native/Windows/` |
| 图像识别 | 游戏 HWND → 单路 WGC → 连携、终结技、专属资源 → 按需推送浮窗，详见[识别与计时](./_development/docs/vision-hud.md) | `Native/Windows/`、`Runtime/Vision/`、`Runtime/Services/` |
| 输入记录 | 独立提权进程 → Raw Input／兼容采集、SDL3 → JSONL → 每场绑定及操作解释 | `Native/Input/`、`Runtime/Input/`、`Desktop/Presentation/` |
| 官网上传 | 原始 trace／status 与兼容证明 → 独立官网 uploader | `Core/Integrity/`、`Runtime/Tracing/`、`Runtime/History/` |
| 数据与发行 | 资源清单校验 → 应用及私有 .NET／WPF → 源码／许可／逐文件 SHA-256 → ZIP | `Core/Catalog/`、`_development/tools/build_dotnet_portable.py`（仓库根目录） |

实时简报和历史完整报告分开生成，共用 Core 的效果与分配规则。固定 Python 计算参考用于差分，独立契约测试验证关键边界。Python／Qt 产品源码由 `main/python-qt` 分支维护，此目录不再保留副本；差分工具通过显式参考路径和哈希清单读取基准。

## 测试与打包

在 Windows 开发环境执行分类验证：

```powershell
& _internal/dotnet/Verify.ps1
& _internal/dotnet/Verify.ps1 -Suite history-index,live-engine -Group history-storage,history-analysis,live-engine
```

测试结果、性能方法与未验证项见 [迁移说明](_development/docs/csharp-migration.md)。本分支 CI 执行 C# 契约及固定差分、无窗口导航和打包工具测试；真实游戏、桌面交互和捕获仍由实机验收覆盖。
版本来源为 `_internal/dotnet/Directory.Build.props`。便携发布示例：

```powershell
dotnet publish _internal/dotnet/Desktop/EndfieldLogs.Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -p:PortableAppHost=true
```

使用 `_development/tools/build_dotnet_portable.py` 将发布目录、批准资源、应用本地 VC 运行库、源码和许可组装为目录式 ZIP，并验证逐文件清单。
包根目录只保留启动 EXE、使用说明、文件清单及 `_internal/`、`licenses/` 目录。`_internal/app/` 存放应用程序集；`_internal/dotnet/` 按标准 host／shared 框架与版本存放私有运行库，语言资源跟随所属框架；`_internal/native/` 按输入、图片解码区分。数据、图片、运行资源、对应源码和许可分别存放。完整移动整个目录即可，无需安装 .NET。
完整目录说明、构建与搬目录验证见 [打包说明](_development/docs/portable-packaging.md)。官网 uploader 保持独立打包。

## 参考项目

输入记录、连携 CD 识别和浮窗设计参考了 [EndfieldComboHUD](https://github.com/naokotg/EndfieldComboHUD)、[EndfieldHUD](https://github.com/YuumiSama/EndfieldHUD)、[Nedlitex/EndHud](https://github.com/Nedlitex/EndHud)、[Johan-exe/EndHud](https://github.com/Johan-exe/EndHud-Releases)、[EndfieldRotPilot](https://github.com/HermesStar37/EndfieldRotPilot) 和 [EndfieldCDHUD](https://www.bilibili.com/video/BV1bPgP6pEjw/)。

工程格式与战斗模拟规则参考了 [Endaxis](https://github.com/Lieyuan621/Endaxis)。

上述项目仅供参考。客户端未使用其代码、图片等资源，发行包也未再分发上述项目或其资源。

## 许可与来源

相关项目：[ZMDLogs 官网](https://zmdlogs.com/)、[AKEData 网站](https://www.akedata.wiki/)、[AKEData 仓库](https://github.com/NagiYume/AKEDatabase)。

本项目新增/修改代码及组合 GUI 程序采用 **GPL-3.0-only**，见 [LICENSE](LICENSE)；上游 MIT 版权和许可原文保留，各依赖按各自许可授权。
第三方数据、图片和名称的权利归各自权利人，来源及版本记录见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
分发时的源码和许可交付要求见 [许可说明](_development/docs/licensing.md)。
