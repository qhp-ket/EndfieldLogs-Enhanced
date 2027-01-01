# Endaxis 工程与本地模拟

战斗日志页通过「导入/导出Endaxis工程...」打开独立窗口。导出跟随最后选中的战斗，切换记录不替换已打开的工程。单场导出仅有一个方案，直接计算。多个方案时才显示选择器，首次打开使用工程的 `activeScenarioId`，重新读取优先保留之前选中的方案 ID。计算在后台运行，可取消。关闭工程窗口会清除本窗口发送的模拟浮窗，已切换到其他记录的浮窗不受影响。

## 实现边界

- 支持 EndaxisProject schema 4、30 FPS、四个可空槽位、多个方案和单敌人场景。文件上限 16 MiB，每个方案最多 5,000 个动作，战斗和准备时间分别不超过 600 秒。
- 导出从选定场次的分析结果读取队伍、可识别的构筑、释放和主控观测。按相对时间换算到工程帧，保留准备阶段和连续技能段。未映射的释放会列出技能模板和帧号。命中不会反推为额外释放。敌人、天赋、技能等级、精锻及初始资源等缺失信息采用默认值。工程不包含原始日志、文件路径和玩家标识。
- `AxisWriter` 导出时与实战时间轴共用 `EnergyObservations.StageRules` 查表。上限、初值、自然恢复速度分别回退到 300、200、8 点/秒。应龙和山犼的恢复倍率分别按 50% 和 70% 换算，沛然轰鸣·苦难另外将敌人的处决回能设为零。工程只保存静态参数，护盾期间暂停恢复和重击回能限制未映射。读取已有工程时不再套用关卡规则。
- 本地模拟使用内置模板和静态游戏数据。工程中的自定义定义、脚本和外部资源不会执行或加载。召唤、复杂的条件分支、部分天赋和武器套装、连携可用性、冷却、终结技能量、敌人机制、命中停顿和时间膨胀曲线尚未完整覆盖。射弹飞行时间与部分持续时间为近似值。实际结算请查看「映射与模拟诊断」和逐击详情。
- 未完整展开的动作在生成器里按技能模板单独列出。BASE_BRANCH 选择没有额外条件的基础分支，INDIRECT 用独立单目标对照的相对时序和 AKEData 等级倍率估算命中。未能确定倍率的技能保留动作并提示缺失。模板 camille_normal_skill_2 和 jsspsi_normal_skill_2的部分替换战技仍有未结算的段。
- 使用普通对数贡献分配器，忽略实验性资源分配开关。只分配模拟中已经识别的增益，未建模的来源不能根据实战日志补齐。总伤害接近也不能说明逐击、个人 rDMG 或 rDPS 一致。
- 从准备阶段连续模拟，统计区间起点继承此前的技力和失衡，区间前的收支不计入干员总计。重击和处决的回能单独统计，不计入干员恢复或返还。时间轴显示至区间终点，DPS 计时至最后一次伤害。技力和失衡均为模拟值。理论数据只用于本地查看，不参与捕获、录制、历史索引和官网兼容导出。

## 代码结构

- `Runtime/Endaxis/EndaxisClient.cs` 提供本地文件、后台任务与取消入口。`AxisProject.cs` 校验工程，`EndaxisExport.cs` 和 `AxisWriter.cs` 负责白名单投影和 schema 4 序列化。
- `AxisRules.cs` 载入干员和技能数值。`AxisPanel.cs` 用现有 ResourceFiles 读取武器和装备。规则仅在使用此功能时加载。
- `AxisSimulation.cs` 调度输入、技力与主控，`AxisClock.cs` 处理动作帧和演出减速。`AxisCombat.cs` 结算命中、暴击和失衡，`AxisEffects.cs` 维护附着、异常和增益区间，`AxisAllocation.cs` 将有效增量交给 Core 的 LogMarginalAllocation。
- `AxisSnapshot.cs` 生成通用分析快照并校验命中和贡献守恒。TimelineSkills 优先按释放实例归组延迟命中。技能名称、角色分轨、曲线、证据详情、敌方页面、伤害浮窗共用实战模块。工程没有输入日志，隐藏输入绑定和实战缺帧回退。主控标记和自动切人仅更新模拟器内部状态，不生成 `atb_events`。读取旧模拟快照时也跳过主控观测行。
- `Desktop/Presentation/EndaxisWindow.cs` 管理工程、任务、结果和浮窗预览，`EndaxisWindow.Layout.cs` 布局并切换统计、事件、计算说明和导出说明。计算或切换方案会结束当前预览，保留本次导出的说明。模拟报告与实战共用战斗时间轴页面。技能贡献构成采用模拟器的普通分配结果，只展示可识别的模拟来源。

## 数据与验证

运行和正常构建无需 Endaxis 源码、Node.js、Rust 或 WASM。开发参考目录在工作区根目录的 `references/`，与分支工作树平级。对照版本为 [Endaxis 1a7eabe](https://github.com/Lieyuan621/Endaxis/tree/1a7eabec47c926dcbc81cb3614998d06d1ef200d)。

目前的动作数值来自 AKEData 1.7.2@12641590-7 的 CharacterTable、SkillPatchTable 与 SkillData。更新时先在参考目录准备同一版本的数据和动作引用的弹道、范围子技能，再从 C# 工作树根目录执行以下命令。

```powershell
python -B _development/tools/build_axis_rules.py ../references/akedata-axis
Push-Location _internal/dotnet
dotnet run --project Specs -c Release -- --groups history-analysis,damage-ledger
Pop-Location
```

审查 `Runtime/Resources/axis_rules.json` 数值变化。新增映射须同时检查导出文件能被上游解析、技能分组和槽位正确。使用相同敌人、技能等级、装备、随机种子、模拟区间在独立参考工程运行，逐击比较帧、伤害和分配，分别核对团队总量和各角色份额。Specs 内置双人基准，覆盖弹道、导电、击飞和交叠终结技。复杂队伍仍需独立差分。原始数据、个人工程、参考仓库和验证结果不入库。
