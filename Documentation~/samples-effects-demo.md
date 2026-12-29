# Effects Demo 示例详解

Effects Demo 展示同一套同步 Sink 如何在两种宿主中逐帧运行。

> 场景内 TMP 文案使用英文（项目默认仅内置 `LiberationSans SDF` 字体资产，不含 CJK 字形）；代码注释、Inspector Tooltip 与本文档使用简体中文。

## 1. 导入与目录结构

在 **Window > Package Manager** 选中 **Text Pipeline**，展开 **Samples** 导入 **Effects Demo**。示例脚本刻意不附带 `.asmdef`，编译进入 `Assembly-CSharp`，以便 `MarkupRegistry` 自动发现全部 9 个 `[Markup]` Sink。

| 路径（包内 `Samples~/Effects Demo/`） | 作用 |
| --- | --- |
| `EffectsDemo.unity` | 主场景入口（内置 `#0B1120` 纯色正交 `Main Camera`、`EventSystem` 与 `Text Pipeline Effects Demo` 对象） |
| `EffectsDemoBootstrap.cs` | 场景入口脚本，保存默认分页、`logTraceToConsole` 与全部 12 个可在 Inspector 调整的母本预设 |
| `DemoVariablesSource.cs` | 预处理第 1 步：替换 `{{player}}`、`{{effect}}`、`{{highlight}}`（并提供静态 `Apply` 供预览复用） |
| `DemoMarkupSource.cs` | 预处理第 2 步：展开 `[[wave]]`、`[[shake]]`、`[[hl]]` 简写（并提供静态 `Expand` 供预览复用） |
| `Core/DemoContext.cs` | `DemoTrace`（有界 120 行日志队列、分类标签、可选 Console 同步输出）与 `DemoLifetimeTracker`（动态登记任意标签实例状态） |
| `Core/DemoCatalog.cs` | 7 个导航分页定义与 6 个 Playground 预设 |
- `Sinks/RevealSinks.cs` 提供串行与并行揭示及共享的字符着色操作。
- Highlight 固化颜色，Rainbow 逐帧着色。
- Wave 和 Shake 按当前帧叠加偏移。Typer 按方法位置处理暂停。
- Lifetime 展示不同 Scope 的独立状态。Audit 演示配置和方法。
- SerialReveal 与 ParallelReveal 分别展示顺序推进和独立推进。
| `UI/DemoTheme.cs` | 统一配色与布局尺寸常量（适配 `1280×720` 参考分辨率） |
| `UI/DemoUiFactory.cs` | 基于 `LayoutGroup` / `ContentSizeFitter` / `Scrollbar` 的 UI 与双宿主卡片工厂 |
| `UI/DemoDiagnosticsPanel.cs` | 用独立 TMP 组件分析预处理预览文本，展示 AST 节点计数和诊断。正式文本直接读取当前宿主的 `textMesh.text`。预览关闭换行和截断，可能与实际布局有差异。 |
| `UI/DemoShellView.cs` | 顶部操作栏、左侧分页导航、中间 Showcase/Playground 视图与右侧 **Execution Trace** 抽屉 |
导入时设置脚本只补齐两个 Source。Sink 通过标记自动注册。

> **升级与多配置提示**：
> - 本仓库的 `Assets/Samples/Text Pipeline/1.1.0/Effects Demo/` 已同步更新为最新示例内容（保留 `1.1.0` 目录路径以避免产生重复的 `Text TextPipeline Settings.asset`）。从 `2.0.0` 包重新导入到新工程时，目录会位于 `Assets/Samples/Text Pipeline/2.0.0/Effects Demo/`。
> - 全项目请始终只保留**一份** `*/Resources/Text TextPipeline Settings.asset`。

## 2. 界面操作与顶部按钮

切换面板时暂停旧面板的效果。

| 控件 | 行为说明 |
| --- | --- |
| **Replay Tab** | 清空当前 Trace（在 **Scope & Lifetime** 分页同时清空实例表），用 `EffectsDemoBootstrap` Inspector 中的**当前字段值**重新提交当前分页的全部卡片；在 **Playground** 分页等同于 **Apply**。 |
| **Refresh** | 清空 Trace 并对当前分页的所有管线调用 `Refresh()`（沿用各管线已保存的母本重跑）。 |
| **Console: OFF / ON** | 切换是否将 `DemoTrace` 事件同步输出到 Unity Console（默认关闭以保持控制台整洁）。 |
| **Clear Trace** | 立即清空右侧 **EXECUTION TRACE** 缓冲（最多保留最近 120 行）。 |
| 卡片内 **Replay / Try** | 单张卡片重播，或将该卡片的母本、宿主类型与预处理开关一键载入 **Playground**。 |

## 3. 7 个导航分页导览

| 分页 | 核心内容与观察点 |
| --- | --- |
| **Overview** | 项目简介、快捷跳转按钮，以及 `highlight`（同步）、`wave`（`TextPipelineUGUI`）、嵌套 `shake`（`TextPipeline`）三个速览卡片。 |
| **Visual Effects** | 集中展示 **TYPER**、**WAVE**、**SHAKE**（外层 `0.5`、内层橙色加粗 `14`、退出恢复 `0.5`）、**RAINBOW** 与 **HIGHLIGHT**（同步着色 + `note()` 标记）。 |
| Scope & Lifetime | 比较实例编号，重播时两个 scope 都会重建 |
| Scheduling | 串行按 SourceOrder 推进，并行逐段独立计数 |
| **Preprocessing** | 顶部可实时编辑 `playerName`；两张卡片分别基于 `TextPipeline` 与 `TextPipelineUGUI`，均刻意**先挂 `DemoMarkupSource` 再挂 `DemoVariablesSource`**，验证实际执行顺序仍严格遵循 `Source Sequence`（Variables → Markup → Sinks），并同步显示 Step 1 / Step 2 中间文本。 |
| Combo Dialogue | 统一恢复基线，先执行 Persistence（固化与常驻动画），再叠加 Appearance（打字机揭示） |
| **Playground** | 内置 6 个一键预设（含 **Recovery Diagnostics** 故意错误示例）、宿主切换（**UGUI Host** / **TextPipeline**）、**Preprocess: OFF/ON** 开关、`playerName` 与多行母本输入框；下方诊断面板实时输出 `MarkupParseDiagnostic`（`Kind`、`StartIndex..EndIndex`、`Message`）、AST 节点计数（`B`/`M`/`C`）、预处理后文本、运行时异常与 `FormalisedText`。 |

同一阶段内，外层先执行。已经固化的颜色仍可被活跃效果覆盖。

## 4. 示例标签速查表

> 以下 9 个标签均位于 `Samples~/Effects Demo/Sinks/`，**仅在导入示例后可用**，包本体不内置。

| 标签 / 指令 | Sink 类 | 类型 | 用途 | 参数（及 C# 默认值） |
| --- | --- | --- | --- | --- |
| `highlight` | `HighlightSink` | 同步 `TextSink` | 命名色或十六进制色混合着色 | `color: string = "gold"`（支持 `gold`/`cyan`/`coral`/`lime`/`violet`/`white` 或 `#RRGGBB`）、`intensity: float = 0.85` |
| `highlight : note` | `HighlightSink.Note` | 同步单标记 | 向 Trace 写入即时标记 | `text: string = "sync marker"` |
| `typer` | `TyperSink` | 同步迭代 `TextSink` | 按字数渐显（逐字隐藏未揭示字符的顶点 Alpha） | `speed: float = 18`（每秒字符数，最小按 1） |
| `typer : pause` | `TyperSink.Pause` | 同步迭代单标记 | 停顿指定秒数 | `seconds: float`（负数按 0） |
| `wave` | `WaveSink` | 同步迭代 `TextSink` | 按段上下正弦摆动 | `amplitude: float = 8`、`frequency: float = 0.4`、`speed: float = 4` |
| `shake` | `ShakeSink` | 同步迭代 `TextSink` | 按段随机抖动 | `intensity: float = 2`（最大像素位移） |
| `rainbow` | `RainbowSink` | 同步迭代 `TextSink` | 按段 HSV 色相循环 | `speed: float = 0.2`、`spread: float = 0.08` |
| `lifetime` | `LifetimeSink` | 同步迭代 `TextSink` | 明暗脉冲并向 `DemoLifetimeTracker` 登记状态 | `label: string = "scope 0"`、`speed: float = 0.6` |
| `audit` | `AuditSink` | 同步迭代 `TextSink` | 脉冲着色并记录属性轨迹 | `label: string = "default"`、`strength: float = 0.5`、`count: int = 1`、`enabled: bool = true` |
| `audit : mark` | `AuditSink.Mark` | 同步单标记 | 向 Trace 写入标记事件 | `message: string = "default"` |
| `serial` | `SerialRevealSink` | 同步迭代 `TextSink` | 逐段串行按帧显现 | `label: string = "segment"`、`frames: int = 30`（示例场景预设 `18`） |
| `parallel` | `ParallelRevealSink` | 同步迭代 `TextSink` | 各段独立计数并逐帧显现 | `label: string = "segment"`、`frames: int = 30`（示例场景预设 `18`） |
