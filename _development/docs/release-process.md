# C# 便携版发布流程

适用于 `migration/csharp-wpf` 分支的 Windows x64 本体。命令从该分支的仓库根目录执行。[发布工具](../tools/release.py)负责本地构建、签名和验签。推送分支、创建标签和发布 GitHub Release 分别执行。官网上传器独立交付。

## 1. 确定版本和发布范围

| 项目 | 正式版 | 预发布版 |
| --- | --- | --- |
| 项目版本与 Git 标签 | `X.Y.Z`、`vX.Y.Z` | `X.Y.Z-alpha`、`vX.Y.Z-alpha` |
| 发布说明比较起点 | 上一正式版，涵盖期间预发布的用户可见变化 | 上一公开测试版，首次预发布与上一正式版比较 |
| 默认产物 | 完整包，有合格基准时另生成差量包 | 完整包 |
| GitHub 状态 | 设为 Latest | 勾选 Pre-release，保留上一正式版为 Latest |

- [ ] 核对远端已有标签和发行版，确认目标版本。修改 [Directory.Build.props](../../_internal/dotnet/Directory.Build.props) 中的 `Version`，同步[根目录 README](../../README.md) 和[包内说明](../portable/README.csharp.zh-CN.md)。预发布时区分源码版本与正式版下载入口。
- [ ] 按功能变化更新开发文档、使用说明和必要的第三方声明。历史版本、兼容性界限和固定测试基准保留原值。
- [ ] 按下方[发布说明规范](#release-notes)整理用户可见变化。核对上一正式版的原始 ZIP 和配套签名元数据，供文件对比和差量构建使用。

## 2. 检查、提交和推送

- [ ] 用 `git status --short`、`git diff` 和 `git diff --check` 核查改动。检查忽略规则、新文件及实际暂存内容，执行 `git diff --cached --check`。排除私钥、运行密钥、个人配置、真实日志、缓存、原始上游数据和验证产物。
- [ ] 按[测试说明](../tests/README.md)选择回归。文档改动检查引用和包内内容。解析、服务或界面改动运行对应测试。公共协议、计算核心或跨模块改动扩大到完整回归。
- [ ] 如需在提交前预检，使用 `package --unsigned --output <新目录>`，避免占用正式包输出路径。预检产物不得发布。
- [ ] 通过后提交并推送分支，记录 `git rev-parse HEAD`。确认远端 CI 通过且运行对应这次提交。发布前建议手动运行 [full_upgrade](../tests/README.md#一键更新的两层-ci)，尤其是更新器、签名或运行库发生变化时。

## 3. 签名打包与验收

确认工作区干净，按顺序执行以下命令。任一步失败先修复，再继续。密钥初始化、备份和轮换见[密钥管理](portable-packaging.md#密钥管理)。

```powershell
[xml]$props = Get-Content -Raw _internal/dotnet/Directory.Build.props
$version = $props.Project.PropertyGroup.Version
$tag = "v$version"
$target = "_releases/Endfield-Logs-Enhanced-$version-csharp-windows-x64"
$fullZip = "$target.zip"
python -B _development/tools/release.py status
python -B _development/tools/release.py package
python -B _development/tools/release.py verify $fullZip
```

- [ ] 核对签名公钥指纹和构建版本。正式版自动从本地 `_releases/` 选择低于目标版本的最新已签名正式完整包。若与上一正式版不符，先核对基准。指定基准或只发完整包见[签名与差量](portable-packaging.md#签名预发布正式包与差量)。
- [ ] 核对 `BUILD-MANIFEST.json` 的 `source_commit` 与待发布提交一致、`source_dirty` 为 `false`。检查 ZIP 完整性、文件清单、许可和包内 README。运行资源仅包含获准随包提供的内容。
- [ ] 按[便携打包说明](portable-packaging.md)执行新目录解压、移动后启动及随包源码重建检查。用 `compare_packages` 按相对路径、大小和 SHA-256 对比上一包，分别记录 ZIP 和解压体积，核查意外新增、删除及依赖变化。
- [ ] 有差量时确认打包器已将差量应用到指定基准并逐文件对照完整包。同一源码已有通过的回归可复用，每份新包仍须验包。修复涉及源码时重新提交、核对 CI 并基于新提交签名。

## 4. 发布到 GitHub

- [ ] 在已验收的提交上创建并推送 `$tag`，确认远端标签解析到清单中的提交。已有同名标签或发行版时先核对用途，避免覆盖已有版本。
- [ ] 用该标签创建 Release 草稿，填写[面向用户的更新摘要](#release-notes)，核对正式版或预发布版状态。
- [ ] 保持原文件名，上传完整 ZIP 和同名 `.zip.update.json`。有差量时另上传差量 ZIP 和对应的 `.zip.update.json`。共 2 或 4 个手动上传的附件。签名元数据供客户端验签，不能省略。
- [ ] 逐项核对附件名称、上传状态、字节数及 GitHub 返回的 `digest` 与本地 SHA-256。确认后发布。原始 ZIP、签名元数据、干净解压目录、`.zip.sha256` 和差异报告留在本地，校验文件与差异报告不上传。

## 5. 发布后验证

- [ ] 从公开发行页复核标签、版本、附件及下载链接。核对 `releases/latest` 返回的正式版，避免预发布进入正式更新通道。
- [ ] 正式版从支持一键更新的旧版隔离副本执行检查、下载、验签、安装和重启，确认版本已更新且用户配置与日志保留。有差量时验证匹配基准的差量路径，并用无匹配差量的受支持版本验证完整包路径。
- [ ] 预发布版通过公开附件下载完整包，验签并解压启动。正式更新通道应忽略该版本。同号正式版发布后，可用支持更新的预发布版验证升级。
- [ ] 发现异常时分别核对公开附件、签名元数据、标签和本地验收结果。附件错误时恢复已验收的配套文件并复验。已发布客户端需要修复时递增版本，确保已安装用户能够收到更新。

## Release Notes

面向用户，按功能合并更新点。优先说明新增能力、使用入口和影响结果的重要修复。常规优化合并为一句。只有升级方式、兼容性或操作发生变化时，才补充用户需要采取的步骤。

省略提交清单、内部模块名、算法推导、调试信息、测试边界和打包过程。详细用法链接该版本的 README。已有人工修订的说明仅按实际变化局部更新。

**写法示例**

> - 战斗日志支持导入和导出 Endaxis 工程，可在战斗时间轴查看模拟结果。
> - 新增实验性附着伤害贡献统计，可为不同伤害浮窗独立开启，对照两种分配结果。
> - 修复部分技能消耗附着后贡献归属不准确的问题，优化历史记录加载速度。
