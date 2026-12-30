# TextPipeline 后处理重构：语法分析与实例构建

> 本文保留重构前的目录、问题和迁移依据。原计划中的实例树、SignPost、Sink 顺序表和协程宿主均已移除。当前接口见 [API 参考](../api-reference.md)，设计与验收见[实例构建与执行方案](build-execute-refactor-plan.md)。注册层的独立优化仍见[注册与语义绑定方案](registry-refactor-plan.md)。

两种宿主共用 TextPipelinePostprocessor。正式 TMP 字符通过校验后，ExecutionPlanBuilder 将绑定文档转换为扁平计划。每个 TMP 在本次文本内复用同键 Sink。Executor 通过 UniTask 驱动各生命周期，TextRenderState 负责基线恢复、局部固化和统一提交。

## 迁移前的架构与设计记录

以下按 `Packages/TextPipeline/Runtime` 的现有目录展开。左列可直接对照源码，右列指向重构后的职责归属。保留单一运行时程序集 `TextPipeline.asmdef`。新目录名和类型名用于说明设计，具体命名可在实现时调整。

| 现有模块 | 当前职责 | 重构后 |
| --- | --- | --- |
| Core | 组件、管线接口、协程与后处理编排 | Core 保留组件入口，后处理接管任务与渲染 |
| Attributes | 声明标签、可写属性与方法参数 | Contracts 提供只读配置契约 |
| Postprocess / AnalyseTree | 建树、查注册表、绑定字符 | Syntax、Semantic、Binding 分别产出结果 |
| Postprocess / Registry | 注册、转换辅助、反复注入属性 | Semantic 解析契约，Execution 使用已绑定的调用信息 |
| Postprocess / Planning、Execution | 分配、缓存、收集段、启动效果 | Planning 生成分阶段序列与实例容器，Execution 逐帧推进 |
| 配置与示例 | 规定启动顺序，演示旧生命周期 | 移除类型优先级，示例与测试验证阶段及嵌套顺序 |

### 一次换文的数据流

**当前**　`TextPipelinePostprocessor.Process` 先获取 TMP 输入字符，再由 `Analyse` 建树并生成正式文本。正式布局绑定到独立的 `BoundDocument`。`Build` 将实例与路由保存在 `InstanceTree` 中。排序后按 Sink 遍历并生成扁平执行片段。

**架构约束**　保留两条数据路径和正式排版。继承式 UGUI 默认直接读取 TMP 输入解析结果，外挂式、配置 TMP 预处理器及 Linked 模式沿用完整首轮。TextPipeline 只在 TMP 字符流上做一次文法解析。语义层确定实际剔除集合。字符流路径据此推算逻辑范围和预期字符序列，原文路径用同一集合反查、切片生成 `FormalisedText`。正式排版通过绑定校验后才能构建实例。

```mermaid
flowchart TD
  R[预处理后的原文] --> A[TMP 输入解析或完整首轮排版]
  A -->|字符流| S[Syntax · 只读 AST 与候选输入区间]
  S --> M[Semantic · 标签归属、契约与诊断]
  M --> D[实际剔除表]
  D --> H[推算正式范围与预期字符序列]
  A -->|首轮字符| H
  D --> X[反查原文区间并检查连续性]
  A -->|index 与 stringLength| X
  X -->|通过| F[按原文切片生成 FormalisedText]
  R --> F
  F --> T[TMP 正式排版]
  T --> B[Bind · 校验字符数量与序列]
  H --> B
  M --> B
  B -->|通过| BD[BoundDocument]
  BD --> C[Construction · 路由、配置与分层排序]
  C --> P[本次文本的实例容器]
  C --> E[Executor · 分阶段推进执行单元]
  P -->|提供实例| E
  E --> V[恢复基准、按序执行、统一提交网格]
  E -->|退场或中断完成| X[容器逐实例释放]
```

## 1　Core · 组件、预处理与管线入口

### 1.1　TextPipeline 与 TextPipelineUGUI

**当前**　两个组件接收文本，依次调用 `ITextSource.PreProcess`，再把结果交给 `TextPipelinePostprocessor`。两者各自还维护 Sink 协程列表、启动与取消逻辑。`ITextSource` 可以通过 `ITextPipeline` 请求管线操作。

**重构后**　保留字符串预处理和两个 Unity 组件入口。组件负责接收文本、驱动 TMP、传达禁用和销毁。保留 Source 所需的控制接口，移除 `StartSinkCoroutine` 和宿主的 Sink 协程列表。等待与迭代归 Executor，Sink 不再持有 `ITextPipeline`。

**`Refresh()` 的语义不在本次讨论范围内。** 用户计划后续删除这项设计。本次不为它新增运行状态重置、续播或计划比较规则，也不安排删除该 API。

### 1.2　TextPipelinePostprocessor 与设置

**当前**　`Process` 负责获取输入字符、正式排版、绑定、实例分配、`SortSinks`、宿主注入、执行和一次网格上传。`TextPipelineSettings.TextSinks` 提供类型序号，未配置的类型会在实例创建后报错。

**重构后**　入口协调阶段并切换当前文本。移除 `Sink Sequence` 及其校验。构建层按生命周期和嵌套深度组织执行单元，渲染层每帧统一提交。

**验收**　两个组件对相同输入应得到相同的字符区间和效果顺序。跳过后处理时撤销旧效果，不构建新实例，也不向历史 Sink 发送空段。

## 2　Attributes 与 Core/ITextSink · 效果契约

### 2.1　标签参数与运行状态 → Contracts

**当前**　`MarkupAttribute`、`MarkupPropertyAttribute`、`MarkupMethodAttribute` 和参数特性描述效果。注册属性挂在可写的 Sink 上，同时承担默认值、标签输入和运行期修改。普通字段则始终由该实例的各段共享。

**重构后**　`Postprocess/Contracts` 集中定义 Sink、段数据和生命周期契约。保留声明式标签与参数。建议将属性声明放到强类型配置上，执行时显式读取当前段配置。

| 计划中的数据 | 谁可以修改 | 有效期 |
| --- | --- | --- |
| Properties | 绑定与构建阶段确定，执行时只读 | 当前计划中的有效配置 |
| SegmentState | 当前段，可跨等待保存速度与进度 | 当前段的运行周期 |
| SinkState | 同一实例有意共享状态的各段 | 本次文本中的实例生命周期 |

静态段无需额外分配可变状态。跨文本可复用不含旧引用的缓冲区，段状态与共享状态都要重新初始化。

### 2.2　统一生命周期接口 → Contracts

**当前**　`ITextSinkBase` 只要求提供管线引用。`ITextSink` 与 `ITextSinkCoroutine` 分别接受 `TextSegment[]`，缺少统一的租用、复位和释放协议。

**重构后**　Sink 同步处理单次执行和中断，执行器负责所有异步等待。

- `Execute` 处理当前单元，读取阶段共享的时钟，并按业务进度登记该单元完成。
- `Interrupt` 处理 Skip、Replace、Disable、Destroy 的业务收尾。
- `Dispose` 由实例容器统一调用一次，释放实例资源。

**验收**　同键多个段共用一个实例，完成状态独立。跨刷新重新创建，禁用后紧接销毁也只能释放一次。

## 3　Postprocess/Parsing · 语法、语义与字符绑定

### 3.1　AnalyseTreeNode 与解析器 → Syntax

**重构前**　语法节点曾持有处理器、路由和临时正文引用。现有实现已移除这些依赖，正式正文由 `BoundDocument` 提供，实例和路由由 `InstanceTree` 保存。

**重构后**　`SyntaxTree` 采用只读 Class 对象树。根、块、正文与单标记保留嵌套关系、原始参数、作用域写法与首轮 TMP 输入区间。语法层按输入顺序记录候选及结构诊断，不查询注册表。详见[语法分析层重构方案](syntax-refactor-plan.md)。

每个节点都有树内唯一的 `NodeId`，用于查找语义数据。同一棵树的结构与输入区间保持不变。不同注册表可能产生不同的正式文本和字符范围，因此逻辑范围存放在本次语义结果中。

### 3.2　SemanticAnalyzer 与 SemanticModel

**重构前**　`SemanticAnalyzer` 在语法树建成后检查标签归属、属性、参数、作用域和默认值。已转换的输入保存在 `MarkupBinding.Values` 中。Build 仍要按名称整理方法参数。

**重构后**　`SemanticModel` 按节点保存本次分析使用的声明。方法绑定保存方法声明和按 CLR 形参顺序补齐默认值的 `object[]`。块绑定只保存显式属性覆盖项。每个输入值只转换一次。`allowDefault = false` 仍要求当前标签明确提供非默认值，外层继承不能补足。

**先判断归属，再校验契约。** 未注册标签自身的起止标记或单标记原文放行，不报告未注册错误，内部标签继续解析。只注册 wave 时，`<unknown><wave>Hello</wave></unknown>` 的正式文本为 `<unknown>Hello</unknown>`，Wave 只作用于 Hello。

**保留完整的语法结构。** 已注册但契约无效的标签仍剔除标记、保留正文并报告诊断。跳过其自身效果，继续处理子节点，沿用有效祖先的作用域与属性。已注册类型的未知方法也按此规则处理。

**诊断**　[SemanticAnalyzerTests](../../Tests/Editor/Parsing/SemanticAnalyzerTests.cs) 已覆盖 `<required>bad</required>`。注册 required 后只报缺失 title，配对正确的结束标记不会产生额外诊断。已注册标签的孤立结束标记报告诊断并剔除，其余原文放行。

例如 `<required : title = "ok">A<required>B</required>C</required>` 显示 `ABC`。外层覆盖 `[0, 3)`，无效内层占 `[1, 2)`，B 仍参与外层效果。

### 3.3　MarkupParsePlan.Bind 与 TextInfoRange → Binding

**已实现**　`Analyse` 在正式换文前按同一张剔除表完成原文切片和预期字符提取，保存轻量指纹及扣除已删 UTF-16 长度后的正式坐标。

**方案一**　UGUI 读取 `ParseInputText()` 后的字符数组与 `m_totalCharacterCount`，避免为原文生成网格。正式文本仍同步执行 `ForceMeshUpdate()`。独立字符串解析按需提供正文视图。

**原文映射**　使用首轮 `index`、`stringLength` 反查每个待剔除标记，检查越界、重叠及标记内部的连续性。单个标记跨越 TMP 已消费的富文本区间时，报告位置并停止生成正式文本。块正文中的富文本仍可保留。若 `<wa<b>ve>A</b></wave>` 在输入解析后拼成 `<wave>A</wave>`，连续性检查会阻止误删 `<b>`。详见[语法分析层重构方案 §5](syntax-refactor-plan.md)。

**绑定与验收**　完整首轮沿用公开的五字段严格校验。轻量路径增加正式原文坐标校验，仅 Sprite 校验资源与索引。换行、隐藏前缀和尾部截断按[语法分析层方案](syntax-refactor-plan.md)逐项验证。失败时禁止构建实例。成功时返回独立的 `BoundDocument`，按需提供正式 `TextInfoRange`，不回写 AST。截断点及其后的标记不创建实例，自动省略号和终止符不参与效果。

## 4　Postprocess/Registry · 注册与调用

### 4.1　MarkupRegistry → Semantic 与 Contracts

语法扫描独立于注册表。声明结构、方法参数和实例初值的处理详见[注册与语义绑定优化方案](registry-refactor-plan.md)。

**重构后**　Registry 仅提供按标签名或 Sink 类型查询 `MarkupDeclaration` 的入口。别名共享声明，成员在声明内部按数组查找，重名冲突直接报错。一次分析使用同一批只读声明，重新注册不影响已有绑定。语法层保留原始标签名用于配对和诊断，实例匹配使用 `(Type, Scope, Mode)`。

### 4.2　MarkupInject 与 TextSegment → Contracts 与 Execution

**旧设计的修改只在一次协程 `DoEffect` 调用内跨 `yield` 保留。** `PostProcessorExecute.cs` 第 13、38–44 行取得 Sink 的已注册属性基线，按嵌套覆盖。`TextSegment.cs` 第 14–25 行复制配置。`MarkupInject.GetSinkSnapshot` 只收集注册属性，普通字段始终由该实例共享。

**同步与协程路径的区别。** `TextSegment.cs` 第 54–80 行的同步回调返回时恢复原值。第 102–109、134–201 行的协程则在每次 `MoveNext` 结束时保存修改到该次调用的私有字典，再恢复共享 Sink。再调一次 `DoEffect` 会从原段配置重新开始。`WaveSink.cs` 第 32–37 行在协程内逐帧调用同步重载，`Apply` 修改的 `Speed` 无法保留到下一帧。

**重构后**　Build 创建 Sink 实例后，通过绑定声明中的 Getter 读取实例初值，再按相同实例键继承最近外层配置，最后应用当前块的显式覆盖。每个正文段读取固定 Config。方法段绑定实例并使用已排好序的参数。Build 和执行阶段都不再查询 Registry。Sink 自行维护业务状态，执行时无需反复注入和恢复属性。

保留 `TextSegmentSchedulingTests` 的交错隔离断言。段 A 从速度 2 加速到 3，跨帧后当前速度仍为 3，标签配置仍为 2，段 B 仍为 5。刷新文本后段 A 重新从 2 开始。

## 5　Postprocess/Planning 与 Postprocess/Execution · 实例构建、回收与执行

### 5.1　InstanceTreeBuilder 与 Visit → Construction

**当前**　`InstanceTreeBuilder.Build` 把处理器和路由放在独立的 `InstanceTree` 中。`PostProcessorExecute.Visit` 为每个 Sink 遍历并收集扁平序列。跨作用域进入同类型内层时，外层 `active` 仍可能为真，存在重复分发风险。验收样例见[实例构建与执行优化方案](build-execute-refactor-plan.md)。

**重构后**　`Construction` 接收 `BoundDocument`。遍历时剪枝、分发 Content、绑定配置与方法，按 Mode 交付扁平执行单元序列、本次实例容器和共享 TMP 数据。每份 Content 对每个接收者独立成段。保留方法锚点与原文顺序。

**正文归属**　同一 Mode 下同一类型只把正文交给最内层有效作用域，退出后恢复外层。无效块不改变路由。不同类型可以同时作用于同一字符。单标记只发给指定实例。

**属性继承**　按 `(Type, Scope, Mode)` 继承最近同键祖先的可选值，当前标签显式值优先。不同键各自取默认值，同级块互不泄漏。

**验收**　`<wave : speed = 2 | scope = 1>A<wave | scope = 2>B</wave>C</wave>` 的外层节点覆盖 `[0,3)`。实例 1 只处理 A、C，速度为 2。实例 2 独占 B，沿用 Wave 默认速度 4。若内层语义无效，实例 1 处理 ABC。

**启动边界**　正式字符校验通过后才构建。实例初始化失败时清理本轮已取得的资源，不启动部分效果。

### 5.2　InstanceTreeBuilder 的缓存 → 本次文本的实例容器

**当前**　`defaults` 按标签名长期保存 `scope = 0` 的实例。非零作用域使用本次 Build 的 `(markup, scope)` 字典。构建结果只收集本次活跃实例，历史默认缓存与活跃列表已分开。仍缺少统一的状态重置和闲置回收阶段。

**重构后**　每个 TMP 按本次文本和实例键管理 Sink。省略 Scope 等同于 0，不同 Mode 不共用实例。旧文本退场或中断结束后，刷新或销毁时由容器对每个旧实例调用一次 `Dispose`。不跨刷新复用，不做分代回收。

**验收**　`LifetimeSink` 从 A 换到 B 时创建新实例，B 的 `run` 从 1 开始，`age` 从 0 开始，`_lastLabel` 不带入新文本。覆盖 `DemoShellView.ReplayScopeRoutine` 的 1.2 秒禁用场景及同帧重新启用，检查订阅与释放次数。

### 5.3　PostProcessorExecute 与协程宿主 → Execution

**当前**　`PostProcessorExecute.Execute` 调用同步入口或回调 `ITextPipeline.StartSinkCoroutine`。`TextSegment.DoEffect` 同时处理正文和方法标记。协程结束、效果停止与解除 TMP 事件订阅缺少统一的生命周期约束。

**重构后**　Executor 逐轮驱动各阶段，同步调用正文与方法单元。每次阶段运行共享一份 `ExecutionContext`，每轮只更新一次时间与迭代次数。按单元登记完成，跨帧跳过已完成项。Sink 决定业务推进和等待条件。

**切换文本**　刷新启动 Appearance 和 Persistence，正常切换时旧文本启动 Disappearance。强制替换时先撤销旧轮次写入资格，完成中断收尾后允许新写入。旧回调不能影响新文本。

**验收**　`HighlightSink` 当前在下一次 `PostProcess` 开头解除旧订阅。重构后，高亮 A 切换至纯文本 B 并强制重排，B 不受旧回调影响。再次启用高亮只注册一次。中断 `TyperSink` 也要恢复新文本可见性。

### 5.4　SortSinks 与各效果的网格写入 → 有序渲染

**当前**　`TextPipelinePostprocessor` 在分配后调用一次 `SortSinks`，控制启动次序。各个效果自行恢复和提交网格，异步恢复顺序可能改变后续帧的最终结果。

**重构后**　每帧从 Baseline 恢复 Current，依次推进活跃的 Persistence → Appearance → Disappearance。阶段内按 BFS 外层先执行，建议同层保持输入顺序。段内按字符顺序遍历。最后由渲染层统一提交 TMP。

**固化**　Original 保存原始布局数据。只有 Sink 显式指定的持久修改进入 Baseline。完成单元退出，不再按原位置重放终态。后续活跃效果可覆盖同一属性。重绘和重排不重复推进逻辑。

**正文与指令分开**　正文可以每帧绘制，方法标记只在逻辑推进到该位置时触发。`typer:pause` 在一次到达时等待一次，`highlight:note` 不随重绘重复触发。

**建议每个 TMP 目标维护一份独立的排版基准。** 本地 TMP 3.0.9 的 `TMP_TextInfo.CopyMeshInfoVertexData()` 复用内部数组。每次有序渲染前从基准恢复受影响的数据，重排后更新基准，避免偏移或颜色在帧间累积。

**重叠写入与范围检查**

- `Wave` 与 `Rainbow` 分别更新顶点位置和颜色，单看这两项写入可交换。

- `Wave` 和 `Shake` 都会恢复整段顶点再添加偏移。若均从同一基准独立计算并覆盖，按 Wave → Shake 执行时，最终看到 Shake 的偏移。

- `Rainbow` 写 RGB 前会恢复整个 `Color32`，可能覆盖 `Reveal` 刚写入的透明度。应避免恢复未负责的分量。

**渲染也要遵守正文归属。** `TyperSink.cs` 目前修改整个 TMP 的 `maxVisibleCharacters`，无法独立控制不连续的 A、C。建议按实例维护进度，仅在其分配到的范围内控制显示，参考 `RevealSinks.cs` 的逐字符透明度写入。验证内外层等待与结束时互不改变对方的可见性。

固定输入字符和基准，交换外层与内层标签，检查首帧和后续帧的顶点、颜色与透明度。验证局部固化颜色不会把临时顶点偏移一并写回。

## 6　包、示例与测试 · 迁移范围

**当前**　语法、语义与正式绑定已使用独立结果，示例与测试仍使用协程入口及当前实例生命周期。`Packages/manifest.json` 已引入 UniTask，发布包依赖与程序集引用仍需同步。

**后续**　允许破坏性修改。迁移实例构建、调用契约与 Sink 的调用方。保留一个运行时程序集，按执行器实际依赖更新 `package.json` 和程序集引用，按同步执行协议调整注册时的方法签名检查。

迁移涉及包内 9 个示例 Sink、项目 `Assets/Samples` 下对应的 9 个副本以及 14 个测试实现。外部直接实现接口的使用方也需要迁移。

示例诊断面板仍应展示节点统计及语法和语义诊断。将依赖 `ContentNode.Content` 的测试迁移到正式绑定视图，验证修改仍会写入对应的 TMP 字符。

**文档与回归**　同步修改 `Semantics.md` 中的生命周期和语义错误规则，以及架构说明、效果编写指南和 API 参考。用 `TextInfoMarkupParserTests`、`TextPipelineUsageTests`、`TextSegmentSchedulingTests` 和两个组件的集成测试覆盖以上行为。单独记录解析、绑定与构建的耗时和托管分配，检查运行时手工创建的无网格临时容器、重复转换及逐实例遍历是否消除。

## 暂缓决定

退场期间 Persistence 是否继续、Mode 语法、跨阶段嵌套路由以及 TMP 重建后的恢复细节见[构建与执行方案第 7 节](build-execute-refactor-plan.md)。
