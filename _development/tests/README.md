# 测试与验证

本分支的产品测试位于 `_internal/dotnet/Specs/`；命令行差分入口位于 `Tools/`，桌面专项检查位于 `DesktopChecks/`。旧 Python／Qt 应用测试随其源码在 `main/python-qt` 分支维护。

```powershell
& _internal/dotnet/Verify.ps1
& _internal/dotnet/Verify.ps1 -Suite history-index,live-engine -Group history-storage,history-analysis,live-engine
python -B -m unittest discover -s _development/tests/resources -p "test_*.py"
```

`Verify.ps1` 按 NuGet 锁文件恢复，构建当前源码，并执行选中的契约组和固定差分。`-SkipBuild` 只接受当前源码与产物的有效构建回执；不要用旧回执跳过变化后的构建。`resources/` 是打包清单、资源缓存及基准身份工具的标准库单元测试，无需 PySide6 或 pytest。

无窗口导航检查可单独运行：

```powershell
dotnet _internal/dotnet/DesktopChecks/bin/Debug/net10.0-windows10.0.19041.0/EndfieldLogs.DesktopChecks.dll --check-navigation _development/verification/navigation.json
```

以下桌面检查和基准仅由独立的开发工具 `EndfieldLogs.DesktopChecks.exe` 提供。基准脚本的 `--desktop` 参数也指向此工具。验包时按[便携打包说明](../docs/portable-packaging.md)在临时副本中运行 `--check-portable-layout <输出.json>`，验证相对目录、自包含运行库和原生依赖加载；此入口不打开窗口、采集画面或注册输入钩子。

`--check-product-startup <输出.json>` 从同一个产品初始化入口创建真实主窗口和服务组合，使用隔离配置检查导航、收起侧栏、深浅色、放大字号、配置保存及退出清理。窗口不激活、不接收输入；诊断明确关闭抓包、录制、浮窗、更新请求和全局快捷键，20 秒内结束。验收脚本核对 CoreCLR、WPF 和 Desktop 均来自解压目录。它不代替真实游戏、物理输入或 OBS 验收。

`--check-hud-render <输出.json>` 使用合成快照离屏绘制，检查两种伤害窗的首击前名单、固定列宽、数值缩写、技力条和悬停信息，以及多种工作区尺寸下的默认排布。输出目录中包含各主题截图和 `*.default-layout.png` 布局预览。

`--check-overlay-lifetime <输出.json>` 短时创建桌面透明、不激活且穿透输入的原生浮窗，检查人数变化时保留位置和缩放、重置布局、全部停用时释放绘图工厂、重新启用时恢复快照，以及关闭后隐藏仍保留窗口。它不捕获画面、不注入输入，也不测量性能或内存达标情况。仅在允许启动窗口时运行。

`--probe-product`、`--probe-overlays` 及性能基准会创建实际窗口，部分还会捕获自有窗口；只在允许使用桌面时手动运行。它们不由普通 CI 执行。真实游戏、OBS、多屏 DPI、UAC、手柄和长期资源稳定性须另外验收，不能由无窗口测试替代。

`benchmark_dotnet_interface.py` 的配对页面窗口不激活、穿透输入并位于普通窗口底层，通过控件接口操作；不会测试真实键盘焦点。脚本在启动前拒绝没有输入保护的旧 Desktop 程序；集成主窗口及实时回放需使用各自的专用工具。历史列表按实际界面的最新记录在前排序，在计时后的独立检查中核对 20 个停靠点的 DPI、页面客户区、实际裁切视口、可见记录、行高、字体及双行文本；物理尺寸和字体只允许 1 像素舍入差异，不匹配时保留诊断并拒绝生成性能汇总。有界负载串行运行，避免与构建及其他测量并发；遮挡状态下的绘制结果不能直接作为可见更新性能结论。

配对输入可添加 `"history_display": {"viewport_dip": [720, 448], "row_min_height_dip": 64}`，在测试窗口中统一列表视口、最小行高及 1200×800 DIP 页面客户区；产品默认布局不变。自然行高超过所设下限时仍保留，并检查文字垂直裁切。布局设置在滚动计时之前完成，显示条件仍须通过上述实际检查；该模式的汇总不比较初次绑定耗时，原始绑定数据仅供诊断。

## 一键更新的两层 CI

推送到 `migration/csharp-wpf`、提交 PR 或手动运行 CI 都会执行常规测试，包括仓库审计、C# 契约与固定差分、无窗口页面、打包工具、Native AOT 编译和更新事务。CI 只使用临时密钥，不进行正式签名或发布。

- **常规测试**　[更新事务测试](updates/Program.cs) 使用进程内临时公钥，直接编译正式的下载、验签和文件事务源码。在小型合成安装目录验证完整包、单跳差量、用户文件重名、压缩包和暂存文件篡改、错误删除表、替换失败、未确认启动后的回滚和回滚中断恢复。分别检查文件清单、用户数据内容及临时文件清理。无需下载发行包。
- **发布前验收**　在 GitHub Actions 的 CI 页面选择 Run workflow，指定 C# 分支，勾选 `full_upgrade`。也可在仓库根目录运行 `gh workflow run ci.yml --ref migration/csharp-wpf -f full_upgrade=true`。附加任务在独立的 Windows 运行器中执行 [跨进程测试](../tools/test_portable_upgrade.py) 的全部场景。工作流先校验 GitHub 0.3.1 C# 完整包的 SHA-256，以其中的运行库和资源为模板，在当前源码隔离副本中构建两个临时签名版本。预发布源码验证从 alpha 升到同号正式版，正式版源码验证补丁版本递增。通过模拟 HTTP、真实 WPF 进程与 Native AOT 更新器验证进度、取消、回退、重启和故障恢复。测试产物仅上传 `test.json` 摘要。模板版本与哈希一起固定在 [ci.yml](../../.github/workflows/ci.yml)，升级打包布局、私有运行库或资源格式时需复核。

本地复现轻量测试时，在 `_internal/dotnet` 目录执行以下命令。

```powershell
dotnet run --project ../../_development/tests/updates -c Release
```

完整升级验收的本地命令见[打包文档](../docs/portable-packaging.md)。运行时请使用新的临时目录，保留足够空间容纳多个安装副本。官网实际上传不属于测试步骤。
