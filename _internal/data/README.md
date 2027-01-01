# 运行数据维护

开发环境与便携版共用精简数据。基准为 ZMDLogs 3.0.18（2026-12-02），另含四份项目维护规则。
解析数据 2,905 个文件，约 17.9 MB。源码恢复包 `runtime-data.zip` 约 6.3 MB。体积使用十进制 MB。

## 来源与保留范围

| 内容 | 来源记录 |
| --- | --- |
| `runtime-data.zip` | 固定 ZMDLogs 发行包，地址与 SHA-256 见 `resource-manifest.json`；`akedata` 保留上游目录名 |
| 明河角色及技能补充 | AKEData `1.6.4@11529267-11` 提供角色、潜能、技能分组、技能/Buff 配置、技能帧与技力参考。伤害证据随运行数据基准更新，强化导电的物理／以太归因由本项目的条件解析支持 |
| 小刻角色及技能补充 | AKEData `1.7.2@12190603-5` 提供潜能、技能名及分组、技能/Buff 配置、技能帧与技力参考。数字 ID 经两边对照，伤害证据取自当前运行数据基准 |
| 米米诺角色及技能补充 | AKEData `1.7.2@12641590-7` 提供角色属性、潜能、技能分组、17 个 Buff、27 项技能、技能帧和技力参考。16 个造成 HP 伤害的动作逐个核对。守备区物理增幅沿用官网通用效果，终结技物理脆弱读取 AKEData 子 Buff 的属性定义 |
| 唤月外部攻击提升 | 本项目审核规则以 3.0.14 的技能文案和 Buff 证据为依据，见 `packet_semantics/rdps_semantics_registry.json` |
| 官网独立 uploader | 官网当前仍将上传器并入主程序。独立组件固定为已核验的 3.0.12 原版，来源及 SHA-256 见清单 `uploader_source` |
| `local_semantics/team_energy_rules.json` | [AKEDatabase](https://github.com/NagiYume/AKEDatabase) 技力机制与技能表，提交 `31b53147cd88fb6e9576b5c389967d21687c85cf` 及表哈希见 `source` |
| `local_semantics/skill_frame_rules.json` | AKEDatabase SkillData，资源时间、摘要和文件数见 `source` |
| `game_resource_snapshot.json`、`packet_semantics/rdps_semantics_registry.json` | 本项目维护的元数据及解析规则，含输入哈希和证据 |
| `ui/characters/` | [AKEData 数据站](https://data.akedata.wiki/) 37 个离线头像，约 1.2 MB。映射和校验见 [头像说明](ui/characters/README.md) |

来源和已有许可声明见根目录 `THIRD_PARTY_NOTICES.md`。
头像是独立展示资源，解析字段投影单独存入 `runtime-data.zip`。
原生时间轴的技能名称字典另记录 `_source.supplements`；镇影和替换战技奔霆分别展示，分类均为战技。
3.0.18 的便携装置炸弹改用通用倒计时 Buff，条件中增加 `from_device`。技能创建关系、Buff 定义和伤害动作证据按同一版本更新。历史分析使用当前运行数据，旧版日志中的通用炸弹动作编号可能对应不同伤害类型。

提取规则按目录和静态字段保留：

- 全部已收录 ID 的名称、技能分组、潜能、等级属性、武器和装备数值。
- 技能类别、动态黑板动作索引、Buff 时长及子 Buff 关系。
- 协议数字映射、语义关系、分类、乘区与 rDPS 批准规则。
- 技能帧、技力、关卡、敌人、词条及 GUI 辅助表。
- 完整 typed Buff roots、伤害 catalog 和原始证据哈希。

typed roots 保留结构、原始证据哈希和解码绑定，生成目录改为相对资源名。按字节校验的武器定义保留原字节。
技能 manifest 保留层数上限所需的 24 条记录。`sourceResourceCount`、`sourceManifestSha256` 记录原始 3,094 项清单。
C# 固定差分使用 `_internal/dotnet/Specs/Fixtures/` 中的夹具，例如[技能伤害](../dotnet/Specs/Fixtures/skill-damage.json)。

## 读取范围与体积

| 分组 | MB | 主要读取者 |
| --- | ---: | --- |
| `akedata` | 1.70 | 角色、敌人、关卡和 Buff 目录 |
| `local_static` | 7.71 | typed roots、伤害及公式证据 |
| `local_semantics` | 3.75 | Buff、技能帧和技力规则 |
| `local_tables` | 3.32 | 协议数字 ID、名称、角色属性和配装 |
| `packet_semantics` | 1.17 | 协议映射、Buff 语义和伤害贡献 |
| 消息 ID 表 | 0.18 | 协议消息识别 |
| `public` | 0.08 | 关卡词条名称、中文服务端文案 |
| `jsondata` | 0.007 | 名称、头像映射、关卡辅助表 |

等级属性表约 1.27 MB，技能 manifest 约 5 KB。
最大的 `typed_roots.json.gz` 和 `damage_element_catalog.json` 包含严格解析证据。

BUFF 定义按 ID 首次查询时解码。同一份 `ResourceFiles` 下的实时分析、历史报告和浮窗共用只读定义。首次使用目录时校验原始 gzip 和派生 `.egr` 的摘要，建立偏移索引，保留紧凑字节和共享的字段、字符串表。缺少有效派生文件时，从原始 gzip 建立独立压缩块索引。兼容读取器仍可处理不适合分块的旧数据。枚举全部定义会触发全量解码，补充个别定义时应单独查询。

删减字段时，核对 C# 资源读取路径和解析语义，并运行下文的资源契约和差分测试。

## 恢复与打包

```powershell
python -B _development/tools/prepare_resources.py --offline
python -B _development/tools/prepare_resources.py --check
```

schema 2 清单记录恢复包和各文件的大小及 SHA-256。开发规则从当前源码读取，已有文件不匹配时人工核对。
便携构建只复制清单输出文件，恢复 ZIP 留在源码环境。

在仓库根目录执行资源契约和固定差分测试：

```powershell
& _internal/dotnet/Verify.ps1 -Group resources,minghe-resources -Suite catalogs,skill-damage
```

## 重建与升级

完整输入位于本地 `_development/raw-resources/_internal/`，供提取工具使用。

```powershell
python -B _development/tools/prepare_resources.py --raw
# 也可加 --archive PATH --offline
python -B _development/tools/extract_runtime_data.py `
  --source _development/raw-resources/_internal `
  --output _development/verification/new-runtime
```

升级步骤：

1. 核对完整发行 ZIP、SHA-256、解码版本，更新 `SOURCE`、输入清单及 typed 证据绑定；保留基准目录用于比较。
2. 同步 manifest、数字映射、技能/Buff 条目和四份开发规则；新增 rDPS 效果单独审核批准。
   清单中的 AKEData 补充需一并保留或以已核验新版本替换，同时同步原生时间轴名称字典，避免重建旧基准时丢失新角色。
   同版本重建时，工具从已校验的当前运行数据 ZIP 读取 `supplement_projection_paths` 中的条目。更换基准时需重新审查补充内容与重叠条目。
3. 在新目录提取、对照，并运行 C# 资源／计算契约与固定差分；上传兼容只在本地验证。
4. 审核后调用 `activate(project_root, projection_root)`，或在新输出目录重提取并加 `--install`。
5. 生成恢复 ZIP 和清单，再构建便携包。安装前完整校验并归档基准输入，ZIP 使用固定时间戳。

等价检查覆盖解析目录、技能索引、Buff 派生规则、合成 trace 完整报告、浮窗、GUI 及 uploader payload。
新增字段同步修改 `project()` 与读取代码；新增目录同步修改 `ITEMS` / `FIXED`。

## 新角色与缺失资料

提取器按 `ITEMS` 目录、`FIXED` 共享表和 `project()` 字段收集来源清单内所有 ID；原件缺失时拒绝提取。

| 缺失情况 | 运行行为 |
| --- | --- |
| 名称 | 回退核心名称或原 ID |
| 头像 | 使用占位/空头像 |
| 技能帧配置 | 使用日志起止与命中证据 |
| 角色定义 | 保留有身份/目标证据的伤害、计时、汇总和本地分析 |
| 动作、属性或 Buff 语义 | 对应 rDPS 待确认，保留质量原因 |
| 关键数据包损坏 | 重新恢复并校验 |

相关测试：`_internal/dotnet/Specs/ResourceFactorySpecs.cs` 及固定资源目录差分夹具。
