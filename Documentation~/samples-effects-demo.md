# Effects Demo 示例详解

**Effects Demo** 展示了同一套同步 `ITextSink` 如何在 `TextPipeline` 与 `TextPipelineUGUI` 两种宿主上按三阶段（`persistence` / `appearance` / `disappearance`）逐帧运行、组合、退场换文与诊断。

> 场景内 TMP 文案使用英文（工程默认仅内置 `LiberationSans SDF`，不包含 CJK 字形）；代码注释、Inspector Tooltip 与本文档使用简体中文。

## 1. 导入与目录结构

在 **Window > Package Manager** 选中 **Text Pipeline**，展开 **Samples** 导入 **Effects Demo**。示例脚本不附带 `.asmdef`，编译进入 `Assembly-CSharp`，以便 `MarkupRegistry` 自动发现全部 8 个 `[Markup]` Sink。

| 路径（包内 `Samples~/Effects Demo/`） | 作用 |
| --- | --- |
| `EffectsDemo.unity` | 主场景（内置 `#0B1120` 正交 `Main Camera`、`EventSystem` 与 `Text Pipeline Effects Demo`） |
| `EffectsDemoBootstrap.cs` | 场景入口，保存默认分页、`logTraceToConsole`、`playbackSpeed`、`useDynamicScaling`、`referenceFontSize` 与全部母本预设（含退场演示文本 A/B 与混合字号 `dynamicScaling`） |
| `DemoVariablesSource.cs` | 预处理第 1 步：替换 `{{player}}`、`{{effect}}`、`{{highlight}}`（静态 `Apply` 供预览复用） |
| `DemoMarkupSource.cs` | 预处理第 2 步：展开 `[[wave]]`、`[[shake]]`、`[[hl]]`、`[[fade]]` 简写（静态 `Expand` 供预览复用） |
| `Core/DemoContext.cs` | `DemoTrace`（120 行有界队列、分类标签、可选 Console 镜像）与 `DemoLifetimeTracker`（记录实例编号、阶段与存活时长） |
| `Core/DemoCatalog.cs` | 6 个导航分页定义与 8 个 Playground 预设 |
| `Sinks/DemoSegments.cs` | 示例 Sink 共用的串行等待与网格辅助（`IsReady`、`HideAfter`、`ScaleAlpha`、`ShiftY`、`Tint`） |
| `Sinks/HighlightSink.cs` | 同步着色并 `Freeze(Colors32)`，附带 `note()` 单标记 |
| `Sinks/TyperSink.cs` | 独立段进度逐字显现，配合必填参数 `pause(seconds)` 单标记暂停 |
| `Sinks/FadeSink.cs` | 阶段感知淡入/淡出位移（在 `disappearance` 阶段自动淡出，其余阶段淡入） |
| `Sinks/WaveSink.cs` | 基于 `context.ElapsedTime` 的正弦垂直波浪偏移 |
| `Sinks/ShakeSink.cs` | 每帧随机像素抖动（演示同标签嵌套覆盖与恢复） |
| `Sinks/RainbowSink.cs` | 基于 HSV 的逐字色相循环，保留原 Alpha |
| `Sinks/RevealSink.cs` | 统一串行/并行按帧显现（`serial: bool`），附带 `mark()` 单标记 |
| `Sinks/ProbeSink.cs` | 实例生命周期与契约探针：覆盖全部 4 种数据类型、`scope`/`mode` 隔离、嵌套继承、`Skip` 固化与 `mark()` |
| `Editor/EffectsDemoSettingsSetup.cs` | 导入后与进入 Play 前自动补齐 2 个预处理 Source 并烘焙（菜单 **Tools > Text Pipeline > Configure Effects Demo**） |
| `UI/DemoTheme.cs` | 统一配色与阶段徽章色彩常量（`1280×720` 参考分辨率） |
| `UI/DemoUiFactory.cs` | `DemoCardHandle`（含 `Replay`/`Skip`/`Stop`/`Refresh`/`Redraw`）与自适应 UI 工厂 |
| `UI/DemoPages.cs` | 5 个展示页签的模块化构建器（与 `DemoShellView` 解耦） |
| `UI/DemoDiagnosticsPanel.cs` | 独立隐藏 TMP 预览分析与 AST 计数面板（支持 `Dispose` 释放预览对象） |
| `UI/DemoShellView.cs` | 精简 UI 外壳：顶部操作栏、左侧导航、Playground 交互与右侧 **EXECUTION TRACE** 抽屉 |

> **目录版本与配置提示**：
> - 本工程当前保留的示例副本位于 `Assets/Samples/Text Pipeline/2.0.0/Effects Demo/`；升级至 **2.1.0** 后可在 Package Manager 重新导入以获得最新副本。
> - 全项目请始终只保留**一份** `*/Resources/Text TextPipeline Settings.asset`。
> - `EffectsDemoSettingsSetup` 只补齐 `DemoVariablesSource` 与 `DemoMarkupSource`；8 个 Sink 通过 `[Markup]` 自动注册。

## 2. 顶部操作栏与卡片按钮

| 控件 | 行为说明 |
| --- | --- |
| **Replay Tab** | 清空当前 Trace（在 **Scope & Probe** 分页同步清空实例表），以 `EffectsDemoBootstrap` 当前字段值重新提交本页全部卡片；在 **Playground** 分页等同于 **Apply** |
| **Speed (`0x / 0.5x / 1x / 2x / 4x`)** | 实时设置全局 `ITextPipeline.PlaybackSpeed`（同步作用于全部页签卡片、Playground 双宿主与 `EffectsDemoBootstrap.playbackSpeed`）；设为 `0x` 时暂停动画时钟推进（`reveal` 按帧计、`shake` 逐帧随机抖动不受时钟倍速影响） |
| **Refresh** | 清空 Trace 并对本页全部管线调用 `Refresh()` |
| **Console: OFF / ON** | 切换是否将 `DemoTrace` 同步输出到 Unity Console（默认关闭） |
| **Clear Trace** | 清空右侧 **EXECUTION TRACE** 缓冲（最多保留最近 120 行） |
| 卡片 **Replay / Skip / Stop / Redraw / Try** | 分别触发重播、`SkipEffects()`、`StopEffects()`、`Redraw()`（记录返回值）以及载入 **Playground** |

## 3. 6 个导航分页导览

| 分页 | 核心内容与观察点 |
| --- | --- |
| **Overview** | 2.1.0 三阶段简介、快捷跳转，以及 `highlight`（同步）、`wave`（`TextPipelineUGUI`）、嵌套 `shake`（`TextPipeline`）三张速览卡片 |
| **Modes & Exit** | 阶段图例（强调小写语法与 C# `ExecutionMode` 枚举区分）；**Exit Transition** 卡片点击 **Switch Text** 在文本 A/B 间切换，真实演示 `mode = disappearance` 退场淡出后再落新文本；下方展示完整三阶段 **Combo 3-Phase Composition** |
| **Visual Effects** | 顶部提供 **Dynamic Scaling** 控制栏（`Scaling: OFF / ON` 开关、`Ref: 20 / 40 / 60` 参考字号预设），以及 **Dynamic Scaling (Mixed Size)** 卡片（可切换 `Base Size: 16 / 24 / 40` 并自动 `Refresh`）；其下集中展示 `typer`（含必填 `pause(0.4)`）、`fade`（`appearance`）、`wave`、嵌套 `shake`、`rainbow` 与 `highlight`（含 `note()`） |
| **Scope & Probe** | **Scope Isolation** 对比 `scope = 0` 与 `scope = 1`（`count = 0` 持续脉冲），点击 **Disable 1.0s** 会禁用宿主 1 秒再重建实例；下方 **Probe Contract** 覆盖 4 种属性类型、嵌套继承、`active = false` 与 `mark()` |
| **Flow & Sources** | 上半部对比 `reveal : serial = true`（串行 + `mark()`）与 `reveal : serial = false`（并行）；下半部可编辑 `playerName`，两张卡片均刻意逆序挂载 Source 验证 `Source Sequence` 生效 |
| **Playground** | 8 个一键预设（含 **Dynamic Scaling**、**Exit Transition** 与同时触发 `Lexical`/`Syntax`/`Contextual`/`Contract` 的 **Diagnostics Lab**）、宿主切换、预处理开关、自定义 `Speed` 倍速输入（支持测试负数/`NaN`/`Infinity` 异常校验）、**Scaling** 开关 + 自定义 `Ref` 输入（支持测试 `0`/负数/`NaN`/`Infinity` 校验）+ `Size: 16 / 22 / 40` 宿主字号切换、`Apply` / `Switch Exit` / `Skip` / `Stop` / `Refresh` / `Redraw` 与下方实时诊断面板 |

> **叠加说明**：已通过 `Freeze` 固化的颜色（如 `highlight`）只是写入基线，仍可被同帧后续执行的活跃效果（如 `appearance` 阶段的 `typer` 或 `disappearance` 阶段的 `fade`）临时修改透明度或位移。

## 4. 示例标签速查表

> 以下 8 个标签均位于 `Samples~/Effects Demo/Sinks/`，**仅在导入示例后可用**，包本体不内置。

`typer`、`reveal` 和 `fade` 的默认阶段为 `Appearance`，其余标签默认为 `Persistence`。退场淡出使用显式 `mode = disappearance`。

| 标签 / 指令 | Sink 类 | 用途与实现特点 | 参数（及 C# 默认值） |
| --- | --- | --- | --- |
| `highlight` | `HighlightSink` | 混合着色并 `Freeze(Colors32)` 后立即完成 | `color: string = "gold"`（内置 `cyan` / `coral` / `lime` / `violet` / `white` 及 HTML 色值；其余回退金色）、`intensity: float = 0.85` |
| `highlight : note` | `HighlightSink.Note` | 向 `DemoTrace` 写入一条即时标记 | `text: string = "sync marker"` |
| `typer` | `TyperSink` | 按独立段进度逐字显现，全部显现后完成 | `speed: float = 18`（每秒字符数，最小钳制为 `1`） |
| `typer : pause` | `TyperSink.Pause` | 等待指定秒数（按 `SourceOrder` 串联） | `seconds: float`（`allowDefault = false` 必填，负数按 `0` 钳制） |
| `fade` | `FadeSink` | `disappearance` 自动淡出，其余阶段淡入并伴随垂直位移 | `duration: float = 0.5`（最小 `0.05`）、`rise: float = 10` |
| `wave` | `WaveSink` | 按 `ElapsedTime` 计算正弦垂直偏移（持续运行） | `amplitude: float = 8`、`frequency: float = 0.4`、`speed: float = 4` |
| `shake` | `ShakeSink` | 每帧随机像素位移（持续运行） | `intensity: float = 2`（最大偏移像素，负数按 `0`） |
| `rainbow` | `RainbowSink` | 按 `ElapsedTime` 循环 HSV 色相，保留原 Alpha | `speed: float = 0.2`、`spread: float = 0.08` |
| `reveal` | `RevealSink` | 按帧显现（`serial = true` 串行，`false` 并行） | `label: string = "part"`、`frames: int = 6`、`serial: bool = true` |
| `reveal : mark` | `RevealSink.Mark` | 按 `SourceOrder` 等待后向 `DemoTrace` 写入标记 | `message: string = "reveal marker"` |
| `probe` | `ProbeSink` | 脉冲着色（`count = 0` 持续呼吸），完成时固化颜色并上报实例状态。Probe Contract 卡片将 `probe` 放在 `Appearance` 阶段，也可用 `Skip` 固化。 | `label: string = "default"`、`strength: float = 0.65`、`count: int = 1`、`active: bool = true` |
| `probe : mark` | `ProbeSink.Mark` | 按 `SourceOrder` 等待后向 `DemoTrace` 写入标记 | `message: string = "default"` |
