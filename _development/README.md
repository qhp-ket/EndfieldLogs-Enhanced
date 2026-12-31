# C# 开发指南

本目录维护 C#／WPF 客户端的构建、资源与验证工具。Python／Qt 产品源码在 `main/python-qt` 分支维护，不在本分支保留副本。

- [开发环境](docs/development-environment.md)：SDK、资源及启动命令。
- [架构与验证范围](docs/csharp-migration.md)：各模块职责、差分基准及尚未完成的实机验收。
- [干员机制核查表](docs/operator-mechanics.md)按干员索引资源流转、技力和终结技能量，列出核查版本与更新方法。
- [干员能力值核查表](docs/operator-abilities.md)列出主副能力、天赋与潜能加点、技能额外换算及上限。
- [实验性资源贡献归因](docs/resource-attribution.md)说明反事实基准、来源继承、白名单、结算算例与逐击验证。
- [Endaxis 工程与本地模拟](docs/endaxis.md)涵盖工程映射、规则来源和模拟范围。
- [运行资源](docs/runtime-resources.md)、[原生皮肤](docs/overlay-templates.md)、[图像识别与计时](docs/vision-hud.md)。
- [JSONL 协议](docs/trace-jsonl.md)、[简报质量契约](docs/snapshot-quality-contract.md)。
- [发布流程](docs/release-process.md)涵盖版本准备、签名验包、GitHub 发布、更新验证和 Release Notes 写法。
- [打包](docs/portable-packaging.md)、[许可](docs/licensing.md)、[测试](tests/README.md)。

`_internal/dotnet/Specs/` 保存 C# 契约测试和固定差分夹具；`tools/dotnet_reference/` 用于从显式指定、哈希校验的 Python 参考生成差分输入。它们是开发工具，不随本体运行，也不要求在本分支安装 Qt。

验证结果、性能记录、临时程序、缓存和候选包不入库。不要用旧测量结果代表已经变化的源码。

本地签名、换钥和打包的统一入口是 `python -B _development/tools/release.py --help`。普通测试只使用临时密钥。

历史选择和兼容导出的上下文、跨午夜日期与默认命名约定见 [JSONL 协议](docs/trace-jsonl.md)。相关回归使用 `trace-event-history`、`history-analysis`、`trace-export` 组，桌面默认入口另做构建检查。
