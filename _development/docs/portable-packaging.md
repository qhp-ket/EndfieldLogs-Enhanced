# C# 便携打包

正式版和预发布版按[发布流程](release-process.md)执行。日常签名打包使用[发布工具](#一键更新与发布签名)，下列分步命令用于单独构建和排查问题。

版本来源为 `_internal/dotnet/Directory.Build.props`。本体为 Windows x64 应用，随包提供私有 .NET／WPF 运行库，不依赖目标电脑安装 .NET、Python、Qt 或浏览器运行环境。

在仓库根目录执行（发布输出和候选目录均使用新目录）：

```powershell
Push-Location _internal/dotnet
dotnet restore EndfieldLogs.slnx --locked-mode
dotnet build Desktop/EndfieldLogs.Desktop.csproj -t:Rebuild -c Release -r win-x64 -p:DebugType=None -p:DebugSymbols=false -p:PortableAppHost=true
dotnet publish Desktop/EndfieldLogs.Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -p:PortableAppHost=true -o ../../_development/verification/dotnet/candidate-publish
dotnet publish Updater -r win-x64 -c Release --no-restore -o ../../_development/verification/dotnet/updater
dotnet build UpdateSigner -c Release --no-restore
Pop-Location
[xml]$props = Get-Content -Raw _internal/dotnet/Directory.Build.props
$version = $props.Project.PropertyGroup.Version
$target = "_releases/Endfield-Logs-Enhanced-$version-csharp-windows-x64"
$helper = "_development/verification/dotnet/updater/EndfieldLogs.Updater.exe"
python -B _development/tools/build_dotnet_portable.py --publish-directory _development/verification/dotnet/candidate-publish --updater $helper --target $target
```

`PortableAppHost=true` 调用 SDK 的 `CreateAppHost` 任务，把入口程序集设为 `_internal/app/EndfieldLogs-Enhanced.dll`，框架搜索限制为相对应用目录的 `../dotnet`。SDK 固定具体框架补丁版本，禁止版本滚动。打包器从同版本 NuGet runtime pack 收集私有运行库，依据 SDK `RuntimeList.xml` 仅选择桌面框架的 WPF profile，并同步投影其 deps 资产索引，不附带 WinForms 专用组件。包内完整提供本体所需运行库；普通开发构建仍使用原有布局，没有额外常驻启动进程。

签名打包生成 `Endfield-Logs-Enhanced-<版本>-csharp-windows-x64.zip`、同名 `.zip.sha256` 和 `.zip.update.json`。存在合格的已签名正式版基准时，正式版一并生成差量包。0.3.1 及更早版本需手动解压完整包，已支持一键更新的预发布版可安装正式版完整包。

已有开发构建输出时也执行上述 `Rebuild`，避免依赖项目沿用不同调试符号参数的增量产物。源码归档须包含 XAML 样式等编译资源；无 Git 的包内源码独立重建必须与最终发布文件逐字节比较，仅比较源码哈希不足以证明发布程序集使用了相同构建参数。

包根目录保留 EXE、`README.zh-CN.md`、`BUILD-MANIFEST.json`；其余文件分类存放：

| 目录 | 内容 |
| --- | --- |
| `_internal/updater/` | 独立 Native AOT 更新器，不依赖便携运行库 |
| `_internal/app/` | 本体及第三方托管程序集、应用 deps／runtimeconfig |
| `_internal/dotnet/host/fxr/<版本>/` | .NET 启动组件 hostfxr |
| `_internal/dotnet/shared/Microsoft.NETCore.App/<版本>/` | .NET 基础框架、原生运行库及诊断辅助程序 |
| `_internal/dotnet/shared/Microsoft.WindowsDesktop.App/<版本>/` | WPF／桌面框架；语言资源位于各自的文化子目录 |
| `_internal/native/webp/` | WebP 解码组件及其 VC 运行库 |
| `_internal/native/input/` | SDL3 输入组件和来源清单 |
| `_internal/data/`、`_internal/jsondata/` | 已校验解析数据和 UI 资源 |
| `_internal/secrets/` | 批准的统一 RSA 运行资源 |
| `_internal/source/SOURCE.zip` | 对应 C# 源码和独立重建说明 |
| `licenses/` | 主程序、NuGet、运行时及原生依赖许可 |

`vcruntime140.dll` 跟随 WebP 放在 `_internal/native/webp/`，仅接受 `dotnet-native.json` 审核的大小和哈希；`--vc-runtime PATH` 可显式指定微软分发文件。解码器按完整路径加载，并从同目录解析其原生依赖。构建及运行资源来源见 [迁移说明](csharp-migration.md) 与 [第三方声明](../../THIRD_PARTY_NOTICES.md)。

打包器校验精确框架配置、当前版本、架构、入口、文件分类、资源哈希和许可；拒绝将框架文件混入应用目录。ZIP 使用 CRC、规范路径、大小和 SHA-256 再校验，拒绝覆盖已有候选。清单如实标记 `source_dirty`，带未提交修改的候选不视为正式发布物。

重打包须用 `compare_packages(previous, candidate)` 按相对路径、大小和 SHA-256 比较上一包。主程序及随包源码不包含桌面检查工具。单独生成检查程序，使用本地构建的候选 ZIP 验收。

```powershell
Push-Location _internal/dotnet
dotnet publish DesktopChecks -c Release -r win-x64 --self-contained false -p:PortableAppHost=true -o ../../_development/verification/dotnet/checks
Pop-Location
python -B _development/tools/check_dotnet_portable.py "$target.zip" _development/verification/dotnet/checks _development/verification/dotnet/package-check
```

脚本在全新中文／空格路径和移动后分别检查包根 EXE 的参数处理，再临时添加独立检查程序的四个文件，执行 `--check-portable-layout` 和 `--check-product-startup`。检查程序直接加载包内的应用、CoreCLR 和 WPF，验证主窗口初始化、隔离配置保存及服务退出。移除检查文件后再次校验清单，原 ZIP 保持不变。

临时移走私有运行库时，即使全局 .NET 可用也必须拒绝启动。实际游戏、物理输入、OBS 和跨屏交互另行验收。源码未变且回归已通过时复用既有回归，不重复全套测试。

提交前审查 diff、忽略规则和实际暂存内容，排除密钥、真实日志、个人配置、缓存、原始上游数据与测试产物。本体保留已批准的统一 RSA 运行资源，但该资源不入 Git。

官网 uploader 单独交付，从校验过的官方 ZIP 原样提取，不由本体构建或修改。

## 一键更新与发布签名

### 常用命令

从 C# 仓库根目录运行 `python -B _development/tools/release.py`。以下命令只操作本机，不上传、不修改版本号或 Git 标签。构建机需要 .NET 10 SDK、Windows 桌面运行时、Visual Studio C++ 桌面开发工具及 Windows SDK。

| 子命令 | 操作 |
|---|---|
| `init` | 首次配置。若已有默认密钥则读取公钥，不覆盖私钥。已有公钥但本机无密钥时应先恢复 |
| `status` | 检查本机当前密钥与源码信任列表，打印公钥 SHA-256 指纹 |
| `backup E:\Offline\release.p8` | 在交互式窗口输入两次备份密码，生成加密备份。路径为示例 |
| `restore E:\Offline\release.p8` | 重新输入密码，验证公钥已受信任，再以当前 Windows 账号保护并保存。不会覆盖旧文件 |
| `rotate next-key` | 生成另一个名称的密钥并追加新公钥，保留旧密钥和当前选择 |
| `activate next-key` | 确认新密钥受信任并切换本机签名密钥。应在过渡版发布后执行 |
| `package` | 为已提交的版本构建主程序与更新器，生成并签名发行包，校验结果 |
| `package --unsigned --output D:\Temp\candidate` | 不使用发布密钥，允许本地有未提交修改。仅作开发验证 |
| `verify 完整包路径` | 检查完整 ZIP、清单、同目录的 .zip.update.json 和两处签名，无需私钥 |

### 密钥管理

1. 只在发布机器初始化一次。签名工具使用 ECDSA P-256 + SHA-256，生成时在工具进程内用 Windows DPAPI 的 CurrentUser 保护私钥。默认文件在 `%LOCALAPPDATA%\EndfieldLogs-Enhanced\Signing\release-key.dpapi`。本地 active.txt 只记录选用的密钥名称。不配置密码环境变量，不使用抓包密钥。
2. 初始化只向 `Runtime/Updates/Shared/Verification/PublisherKeys.cs` 写入公开的 SPKI 公钥。核对指纹，提交公钥后用干净源码构建。普通构建、CI 与未签名验包无需正式私钥。签名时工具在内存中解密，导入后清空私钥字节。DPAPI 无法阻止同一 Windows 身份下的其他程序解密或发起签名，须保护好发布账号和构建环境。
3. 请本人在交互式 PowerShell 运行 backup，输入独立的强密码，至少 12 个字符。密码不回显，不走命令行、环境变量或管道。备份为加密 PKCS#8，存放在离线介质并分开保管密码。复制 .dpapi 文件不能保证换机后可用。在重装系统或迁移前备份，换机后从包含原公钥的源码执行 restore 和 status。备份和恢复可用 `--name next-key` 指定密钥。密钥重名时拒绝覆盖。
4. 正常换钥先 rotate，备份新密钥。用旧密钥签发同时信任新旧公钥的过渡版。预留用户升级时间再 activate，确认后续版本可用后再考虑移除旧公钥。客户端只检查最新正式版，跳过过渡版的用户可能需手动安装。如旧密钥已泄露，应停止使用，通过独立可信渠道重新分发。密钥丢失且无备份时也需手动建立新信任。

「关于与更新」的下载源同时用于版本检测、签名文件和安装包下载。默认使用 GitHub 官方源。指定镜像时仅转发本仓库的最新正式版接口和发布附件，镜像请求失败、版本信息无效或下载摘要不符时回退至 GitHub。自动检测优先向 GitHub 查询版本，失败时依次尝试镜像。下载时并发读取每个来源的前 128 KiB，小文件直接校验摘要。首个通过初步检查的连接继续传输，取消其余请求。若传输失败或摘要不符，清空部分文件并在剩余来源中重试。镜像提供的摘要仅用于传输校验，安装仍须验证内置公钥对应的签名、版本和文件内容。镜像无需单独上传，变更候选地址时应禁用系统代理，实测版本接口、签名文件和完整差量包并比对摘要。

### 签名预发布、正式包与差量

签名版本接受三段数字及可选的 `-alpha` 后缀。同号的 alpha 排在正式版之前。预发布默认只生成完整包，正式版自动选择差量基准时跳过预发布。GitHub 预发布须勾选 Pre-release，并保留上一正式版为 Latest。应用只查询最新正式版，预发布用户可升级到同号正式版。

发布前建议在 C# 分支手动运行带 `full_upgrade` 的 CI，检查独立的 Windows 升级与恢复任务。操作方法见[测试说明](../tests/README.md)。该任务使用临时密钥和模拟版本，正式候选包仍须执行前述清单与启动验证。

```powershell
python -B _development/tools/release.py status
python -B _development/tools/release.py package
python -B _development/tools/release.py verify $fullZip
```

- `package` 从项目读取版本，拒绝未提交改动或覆盖同名产物。构建正式版时，在本地 `_releases/` 顶层按版本号选择低于目标版本、具有签名元数据的最新完整包，验证签名与 ZIP 后生成单跳差量。无可用前版时仅生成完整包。不会自动访问 GitHub 查找旧包，历史原包和对应签名元数据需要保留。指定 `--previous 路径` 可明确选择前版，`--full-only` 可仅生成完整包。首个签名版需要旧用户手动安装一次。
- 低层接口 `build_dotnet_portable.py --signing-key 密钥文件路径` 接收受保护的 .dpapi 文件路径。内部通过 `UpdateSigner sign manifest|package <json> <key.dpapi>` 完成签名并验签。工具只提供公钥输出和加密备份。已签名完整包可以用 `portable_update.py` 单独生成差量，正式差量需要同时提供 `--previous` 和 `--signing-key`。
- 客户端与 Python 工具共用 `Runtime/Updates/Shared/Contracts/ReleaseFormat.json`。该文件编入应用、更新器和签名器，签名器只编入格式与验签公共代码。仅发布工具编译签名生成与 DPAPI 代码。界面只负责显示与接收操作，UpdateCoordinator 协调下载、取消、等待空闲和重试。
- GitHub Release（标签 `v<版本>`）只上传完整 ZIP 和同名的 `.zip.update.json`，共 2 个附件。有差量包时，再上传差量 ZIP 和对应的 `.zip.update.json`，共 4 个附件。保留打包器生成的原始文件名。
- `.zip.sha256` 校验文件和记录文件级差异的 `.report.json` 仅在本地保留，不上传。发布前用已固定的公钥验签，上传后逐一核对附件名称、大小及 GitHub 返回的 `digest`，确保与本地文件的 SHA-256 一致。
- 完整包清单保留原有结构，增加首字段 `release_signature`。签名覆盖加上产品、格式和用途前缀的原 JSON 字节，不能改换行或重新格式化。包外元数据另签，绑定平台、布局、版本、起始版本、ZIP 名称、大小、哈希和清单摘要。完整包的 `from` 与 `base_manifest` 均为空。签名放在 ZIP 外避免循环哈希。
- 差量 ZIP 文件名包含 `<旧版>-to-<新版>`，以 `-csharp-windows-x64-update.zip` 结尾。只含 `UPDATE.json`、完整目标清单和新增或变化的文件。删除表须与新旧签名清单的集合差相等。用 `python -B _development/tools/portable_update.py $newOfficialZip --previous $previousOfficialZip` 可单独对比，并在临时目录应用、校验差量。未签名差量仅供验证。
- 客户端仅选从当前版本直达目标版本、比完整包小超过 10% 的差量。更新从实际 EXE 定位，不接受配置目录作为替换目标。下载、签名验证、解压和交接在后台执行。没有可信签名时保留浏览器入口。已修改的发行文件和新增重名文件阻止覆盖。
- 选择「下次启动时安装」会在 `.endfield-update/pending` 原子写入已准备好的事务编号。退出时回收未预约的下载和暂存文件。下次正常启动先处理未完成的 `active`，再检查待安装事务、已安装版本与签名，独立更新器校验文件后交接。放弃更新会撤销预约并清理暂存。损坏的暂存内容不会覆盖原安装。
- 事务目录 `.endfield-update/<编号>` 内有更新器副本、新旧签名清单、包元数据、暂存文件和备份。替换前先落盘 `active`，以同卷移动记录进度。新版初始化握手成功后移除标记提交。中断恢复根据签名清单与备份逐项撤销，可重复执行。用户手动升级时的完整包迁移步骤见[更新与迁移](../portable/README.csharp.zh-CN.md#更新与迁移)。
- 在 Windows 用 `python -B _development/tools/test_portable_upgrade.py $freshTestDirectory --template $previousOfficialZip` 进行离线端到端测试。使用同一运行库版本的 C# 便携包作为模板。测试只在新目录的源码副本中配置临时公钥、提高测试版本、注入中断和禁用交互。生成物不可发布。结果记录在 `test.json`，用时含测试启动及关闭等待，磁盘数据为事务目录文件大小采样。
