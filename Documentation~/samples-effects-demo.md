# Effects Demo 示例详解

重写后的 `Samples~/Effects Demo` 是一个单场景、模块化、自适应布局的 **Showcase + 交互式 Playground**。它保留了原有 8 个标签契约（`typer`、`wave`、`shake`、`rainbow`、`lifetime`、`audit`、`serial`、`parallel`），新增了同步 `ITextSink` 示例（`highlight` + `note()`）、5 效果单对象叠加对话（**Combo Dialogue**）以及可实时编辑与查看解析诊断的 **Playground** 分页。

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
| `Core/MeshSnapshotHelper.cs` | 按 `TextSegment` 区间局部恢复顶点/颜色快照，使作用在互不重叠字符区间上的多个效果可共存于同一 TMP 对象 |
| `Sinks/HighlightSink.cs` | **新增**同步 `ITextSink` 示例（命名色/十六进制色混合 + `note()` 同步单标记） |
| `Sinks/TyperSink.cs` | 逐字显现与 `pause(seconds)` 协程单标记（含空段守卫） |
| `Sinks/WaveSink.cs` | 正弦顶点动画（按段恢复基准，直接传入 `Action<TextInfoRange>`） |
| `Sinks/ShakeSink.cs` | 随机抖动与同标签嵌套覆盖恢复 |
| `Sinks/RainbowSink.cs` | HSV 色相循环（保留 Alpha 与其他段着色） |
| `Sinks/LifetimeSink.cs` | `scope = 0` / `scope = 1` 生命周期对比 |
| `Sinks/AuditSink.cs` | 4 种属性类型、嵌套、`scope = 1`、`enabled = false` 与 `mark()` 诊断记录 |
| `Sinks/RevealSinks.cs` | `SerialRevealSink`、`ParallelRevealSink`（手动 `MoveNext()` 交错推进）与 `RevealAnimation` |
| `UI/DemoTheme.cs` | 统一配色与布局尺寸常量（适配 `1280×720` 参考分辨率） |
| `UI/DemoUiFactory.cs` | 基于 `LayoutGroup` / `ContentSizeFitter` / `Scrollbar` 的 UI 与双宿主卡片工厂 |
| `UI/DemoDiagnosticsPanel.cs` | 用独立 TMP 组件分析预处理预览文本，展示 AST 节点计数和诊断。正式文本直接读取当前宿主的 `textMesh.text`。预览关闭换行和截断，可能与实际布局有差异。 |
| `UI/DemoShellView.cs` | 顶部操作栏、左侧分页导航、中间 Showcase/Playground 视图与右侧 **Execution Trace** 抽屉 |
| `Editor/EffectsDemoSettingsSetup.cs` | 导入后与进入 Play 前自动补齐 9 个 Sink（`HighlightSink` 排在首位）与 2 个 Source（不覆盖用户已有顺序）；手动菜单：**Tools > Text Pipeline > Configure Effects Demo** |
| `Resources/Text TextPipeline Settings.asset` | 示例附带的 `Resources` 运行时配置（含 9 个 Sink 与 2 个 Source） |

> **升级与多配置提示**：
> - 本仓库的 `Assets/Samples/Text Pipeline/1.1.0/Effects Demo/` 已同步更新为最新示例内容（保留 `1.1.0` 目录路径以避免产生重复的 `Text TextPipeline Settings.asset`）。从 `1.1.1` 包重新导入到新工程时，目录会位于 `Assets/Samples/Text Pipeline/1.1.1/Effects Demo/`。
> - 全项目请始终只保留**一份** `*/Resources/Text TextPipeline Settings.asset`。

## 2. 界面操作与顶部按钮

打开 `EffectsDemo.unity` 按 **Play** 即可进入界面。切换到某个分页时，其余分页的 GameObject 会自动禁用以停止后台协程动画，从而让右侧 **EXECUTION TRACE** 只聚焦当前查看的示例。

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
| **Scope & Lifetime** | **LIFETIME** 卡片内置 **Replay Scope (1.2s)** 按钮：禁用组件 1.2s 后重启并重建，`scope 0` 保留 `#` 编号、`run` +1、`age` 继续累计，`scope 1` 重建实例且 `age` 归零。下方 **AUDIT** 卡片覆盖全部 4 种属性类型、嵌套、`scope = 1`、`enabled = false` 与 `mark()`。 |
| **Scheduling** | **SERIAL**（`A` 完全结束后 `B` 才开始）与 **PARALLEL**（手动驱动 `MoveNext()` 交错推进）同屏对比，支持 **Replay Both**。 |
| **Preprocessing** | 顶部可实时编辑 `playerName`；两张卡片分别基于 `TextPipeline` 与 `TextPipelineUGUI`，均刻意**先挂 `DemoMarkupSource` 再挂 `DemoVariablesSource`**，验证实际执行顺序仍严格遵循 `Source Sequence`（Variables → Markup → Sinks），并同步显示 Step 1 / Step 2 中间文本。 |
| **Combo Dialogue** | 在**单个** `TextPipelineUGUI` 对象上同时叠加 5 个 Sink：`highlight`（同步底色）+ `typer`（逐字与停顿）+ `wave`（顶点）+ `shake`（顶点）+ `rainbow`（HSV 颜色）及 TMP `<b>` 标签，展示按段恢复快照与执行顺序配合的实战写法。 |
| **Playground** | 内置 6 个一键预设（含 **Recovery Diagnostics** 故意错误示例）、宿主切换（**UGUI Host** / **TextPipeline**）、**Preprocess: OFF/ON** 开关、`playerName` 与多行母本输入框；下方诊断面板实时输出 `MarkupParseDiagnostic`（`Kind`、`StartIndex..EndIndex`、`Message`）、AST 节点计数（`B`/`M`/`C`）、预处理后文本、运行时异常与 `FormalisedText`。 |

> **关于单网格叠加**：`HighlightSink` 排在 `Sink Sequence` 首位，因此 `RainbowSink` 会快照到已着色的基准颜色；`WaveSink` 与 `ShakeSink` 通过 `MeshSnapshotHelper` 只恢复各自 `TextSegment` 的顶点，在**互不重叠**的词段上可共存于同一 TMP 对象。若两个顶点 Sink 作用于同一批字符，仍需在业务 Sink 内显式合成。

## 4. 示例标签速查表

> 以下 9 个标签均位于 `Samples~/Effects Demo/Sinks/`，**仅在导入示例后可用**，包本体不内置。

| 标签 / 指令 | Sink 类 | 类型 | 用途 | 参数（及 C# 默认值） |
| --- | --- | --- | --- | --- |
| `highlight` | `HighlightSink` | 同步 `ITextSink` | 命名色或十六进制色混合着色 | `color: string = "gold"`（支持 `gold`/`cyan`/`coral`/`lime`/`violet`/`white` 或 `#RRGGBB`）、`intensity: float = 0.85` |
| `highlight : note` | `HighlightSink.Note` | 同步单标记 | 向 Trace 写入即时标记 | `text: string = "sync marker"` |
| `typer` | `TyperSink` | 协程 `ITextSinkCoroutine` | 按字数渐显（结束后放开 `maxVisibleCharacters`） | `speed: float = 18`（每秒字符数，最小按 1） |
| `typer : pause` | `TyperSink.Pause` | 协程单标记 | 停顿指定秒数 | `seconds: float`（负数按 0） |
| `wave` | `WaveSink` | 协程 `ITextSinkCoroutine` | 按段上下正弦摆动 | `amplitude: float = 8`、`frequency: float = 0.4`、`speed: float = 4` |
| `shake` | `ShakeSink` | 协程 `ITextSinkCoroutine` | 按段随机抖动 | `intensity: float = 2`（最大像素位移） |
| `rainbow` | `RainbowSink` | 协程 `ITextSinkCoroutine` | 按段 HSV 色相循环 | `speed: float = 0.2`、`spread: float = 0.08` |
| `lifetime` | `LifetimeSink` | 协程 `ITextSinkCoroutine` | 明暗脉冲并向 `DemoLifetimeTracker` 登记状态 | `label: string = "scope 0"`、`speed: float = 0.6` |
| `audit` | `AuditSink` | 协程 `ITextSinkCoroutine` | 脉冲着色并记录属性轨迹 | `label: string = "default"`、`strength: float = 0.5`、`count: int = 1`、`enabled: bool = true` |
| `audit : mark` | `AuditSink.Mark` | 同步单标记 | 向 Trace 写入标记事件 | `message: string = "default"` |
| `serial` | `SerialRevealSink` | 协程 `ITextSinkCoroutine` | 逐段串行按帧显现 | `label: string = "segment"`、`frames: int = 30`（示例场景预设 `18`） |
| `parallel` | `ParallelRevealSink` | 协程 `ITextSinkCoroutine` | 多段手动 `MoveNext()` 交错按帧显现 | `label: string = "segment"`、`frames: int = 30`（示例场景预设 `18`） |
