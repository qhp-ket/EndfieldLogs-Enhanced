# 原生浮窗皮肤

在「悬浮窗」页点击「导入自定义皮肤…」读取本地 JSON 原生皮肤，使用 `schema_version: 2`。不支持 HTML、URL、JS、执行表达式或浏览器后端。内置声明见 `_internal/dotnet/Runtime/Overlays/Skins/`，解析和校验由 `NativeSkin.cs` 负责。

皮肤声明名称、窗口尺寸、设置、模块、布局和主题。主题支持字体、配色、背景、边框、圆角、间距及本地图片。具体取值范围和绑定方式以对应内置 JSON 为准。

| 模块 | 主要设置 | 数据 |
| --- | --- | --- |
| `damage` | 列、排序、伤害条、头像 | 伤害简报 |
| `combo_skill` | `display_style` 选择头像圆环（`circles`）或连续横条（`bars`） | 四槽连携 |
| `uid_mask` | 不透明黑色矩形，尺寸由窗口缩放控制 | 无订阅 |
| `ultimate` | `bar_height`、`bar_width`、`slot_gap`、`portrait_size`、`number_size` | 终结技充能和头像下的充能效率 |
| `special_resource` | `segment_width` | 干员资源及特殊持续状态 |
| `buff_duration` | 「狼之绯-狼血」由 `wolf_blood` 控制，默认 `on`。`scope` 选择 `team`、`active`（默认）、`slot`、`all`、`none`，`slots` 多选字符串 `"1"` 至 `"4"` | `max_rows` 限制倒计时为 1–12 项，不含置顶的「狼之绯-狼血」 |

敌方倒计时由以下多选设置控制。关闭分组保留子项，`enemy_groups` 为空数组时不显示敌方效果。旧皮肤仍可用 `show_enemies`。已有内置窗口若曾关闭敌方显示，升级后保持全关。

| 设置 | 可选值 | 默认勾选 |
| --- | --- | --- |
| `enemy_groups` | `attachments` 附着、`abnormalities` 异常、`modifiers` 增减益 | 异常、增减益 |
| `enemy_attachments` | `fire` 灼热、`cryst` 寒冷、`pulse` 电磁、`natural` 自然、`physical` 破防 | 全部 |
| `enemy_abnormalities` | `fracture` 碎甲、`conduct` 导电、`corrosion` 腐蚀、`burning` 燃烧、`frozen` 冻结 | 碎甲、导电、腐蚀 |
| `enemy_modifiers` | `party` 来自我方、`other` 其他来源（含来源不明） | 来自我方 |

伤害、连携和遮挡支持单模块、横排和竖排布局。充能、特殊资源和 BUFF 监控分别使用独立的单模块窗口。连携统一使用切角卡片，读取旧皮肤时忽略 `art_style` 及其专用绑定，保留布局、背景和头像设置。

默认六种内置功能共七个实例。「伤害统计」和「伤害统计-实验性算法」分别使用普通和附着贡献结果。保存后用 `overlay_defaults_version: 3` 标记。升级旧版时保留已有实例、旧开关选择和已删除的伤害窗状态。新版删除后不再自动补入。两扇伤害窗默认采用「终末地」，四扇监控窗默认透明。可调不透明度的窗口默认为 80%。重置列表会重新生成默认实例并清空 `overlay_restore_ids`，不改全局开关、其他页面设置和外部文件。

含 `damage` 模块的实例使用 `resource_attribution` 选择结果。多个窗口共用 `analysis_summary`，只有需要实验版时才追加 `resource_participants`。独立浮窗通过 `analysis=summary&resource_attribution=1` 声明需求。桌面隐藏的已启用实例仍可供 OBS 捕获，停用才撤销订阅。

每个实例独立保存顺序、位置、尺寸、字号、透明度、锁定、穿透、隐藏标题栏及桌面显隐。含 `damage` 的皮肤默认显示标题栏，其余皮肤默认收起。导入皮肤、新建实例和读取未指定标题栏的旧配置均沿用此规则，显式设置优先。`hide_title_bar` 收起顶部区域和关闭按钮，不保留关闭热区。`hide_all_overlay_titles` 统一覆盖各窗设置。锁定保留悬停提示，禁用拖动、缩放和点击关闭。穿透时不接收鼠标事件。全局开关临时覆盖各窗设置，解除后恢复原值。关闭只隐藏桌面显示，「重置布局」仅恢复当前窗口的位置、缩放和字号。

`uid_mask` 固定绘制纯黑矩形。独立遮挡窗直接填满物理像素表面，没有标题栏、关闭按钮或关闭热区。旧版 `shape` 设置、模块常量和绑定不再生效。含遮挡的组合皮肤只对其余内容应用不透明度，遮挡按物理像素向外取整，关闭按钮与遮挡重叠时不显示。

内置浮窗首次启用和「重置布局」时，由 `Desktop/Overlays/OverlayPlacement.cs` 将[演示图](images/combat-overlays.jpg)的 1920 × 1052 布局按工作区等比换算。普通统计、连携 CD、BUFF 监控靠左，实验性统计、终结技充能、特殊资源靠右。UID 遮挡仍在左下。已有坐标优先。自动适配只改变当前尺寸，保留左上角和用户选择的缩放比例。

`DamageOverlay.Sizing.cs` 按配置、字号和绘制字体预留标题、干员名、显示列和技力条空间。伤害数据只影响行数和显示内容，单个长名称可在悬停时读全。`DamageNumbers.cs` 按 `9,999,999` 和 `100.0%` 的宽度格式化数值。超长数值使用 K、M、B，缩写不参与排序、贡献分配或悬停原值计算。首击前，两种统计共用已识别队伍的零值行。出现伤害后，实验窗等待 `resource_participants`，避免误显示普通分配结果。

带 `damage` 模块的浮窗在状态行显示实时、历史或 Endaxis 模拟来源。非实时模式的「返回实时」和配置页的同名按钮共用主窗口切换逻辑。锁定位置仍能点击，鼠标穿透时仅可从主程序切换。

仅由 `combo_skill`、`ultimate`、`special_resource`、`buff_duration` 中一个或多个模块组成的浮窗支持「无边框」。实例字段 `borderless` 默认开启，旧配置未指定时也采用此默认值。开启后跳过主题外框和终末地风格的额外描边，保留背景、卡片和状态标记，不改变标题栏、拖动或边缘缩放。含伤害统计或 UID 遮挡的皮肤不提供此选项。

数据订阅由模块注册表汇总。绘制模块不执行解析、识别或 rDPS 计算。独立浮窗使用本机 WebSocket，主界面内走快照队列。详见[图像识别与计时](vision-hud.md)。

背景图片保持静态绘制，WebP 动画只取首帧。导入后保存本地 JSON 路径，重启时重新读取声明和图片。移动皮肤文件后需要从新路径重新导入。
