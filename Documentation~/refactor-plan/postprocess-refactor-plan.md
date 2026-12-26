# TextPipeline 后处理重构：语法分析与实例构建

> 本文记录计划中的后处理重构。各节的「当前」对应重构前的基线。语法分析、语义判定和正式排版绑定已完成拆分，具体接口见 [API 参考](../api-reference.md)。实例池和任务调度仍属于后续计划。

后处理复用一棵只读语法树。语义绑定只转换一次属性，正式 TMP 字符通过校验后才参与实例构建。每个文本组件独立复用 Sink，全局按帧清理闲置实例。旧任务退出期间，新文本可直接开始执行。

## 架构总览

以下按 `Packages/TextPipeline/Runtime` 的现有目录展开。左列可直接对照源码，右列指向重构后的职责归属。保留单一运行时程序集 `TextPipeline.asmdef`。新目录名和类型名用于说明设计，具体命名可在实现时调整。

| 现有模块 | 当前职责 | 重构后 |
| --- | --- | --- |
| Core | 组件、管线接口、协程与后处理编排 | Core 保留组件入口，后处理接管任务与渲染 |
| Attributes | 声明标签、可写属性与方法参数 | Contracts 提供只读配置契约 |
| Postprocess / AnalyseTree | 建树、查注册表、绑定字符 | Syntax、Semantic、Binding 分别产出结果 |
| Postprocess / Registry | 注册、转换辅助、反复注入属性 | Semantic 解析契约，Execution 使用已绑定的调用信息 |
| Postprocess / Build&Execute | 分配、缓存、收集段、启动效果 | Construction 构建计划，Pooling 持有实例，Execution 执行 |
| 配置与示例 | 规定启动顺序，演示旧生命周期 | 每帧遵守优先级，示例与测试验证新契约 |

### 一次换文的数据流

**当前**　`TextPipelinePostprocessor.Process` 先后驱动两轮 TMP。`Analyse` 建树，`Bind` 修改正文节点，`Build` 再把实例写回树。之后先排序，再为每个 Sink 各遍历一次树并启动效果。

**架构约束**　保留两轮真实 TMP 排版与两条数据路径。首轮 TMP 解释自身富文本后，TextPipeline 只在首轮字符流上做一次文法解析。语义层确定实际剔除集合。字符流路径据此推算正式范围和预期字符序列，原文路径用同一集合反查、切片生成 `FormalisedText`，不再解析原文。第二轮 TMP 正式排版通过 `Bind` 校验后才能构建实例。

```mermaid
flowchart TD
  R[预处理后的原文] --> A[首轮 TMP 真实排版]
  A -->|字符流| S[Syntax · 只读 AST 与候选输入区间]
  S --> M[Semantic · 标签归属、契约与诊断]
  M --> D[实际剔除表]
  D --> H[推算正式范围与预期字符序列]
  A -->|首轮字符| H
  D --> X[反查原文区间并检查连续性]
  A -->|index 与 stringLength| X
  X -->|通过| F[按原文切片生成 FormalisedText]
  R --> F
  F --> T[第二轮 TMP 正式排版]
  T --> B[Bind · 校验字符数量与序列]
  H --> B
  M --> B
  B -->|通过| BD[BoundDocument]
  BD --> C[Construction · 路由与优先级]
  P[Pooling · 组件实例池] -->|租用| C
  C --> E[Execution · 当前执行计划]
  E --> L[UniTask 推进状态]
  L -->|当前状态| V[按序渲染与提交网格]
  E -->|退出并重置后归还| P
```

## 1　Core · 组件、预处理与管线入口

### 1.1　TextPipeline 与 TextPipelineUGUI

**当前**　两个组件接收文本，依次调用 `ITextSource.PreProcess`，再把结果交给 `TextPipelinePostprocessor`。两者各自还维护 Sink 协程列表、启动与取消逻辑。`ITextSource` 可以通过 `ITextPipeline` 请求管线操作。

**重构后**　保留字符串预处理和两个 Unity 组件入口。组件负责接收文本、驱动 TMP、传达禁用和销毁。保留 Source 所需的控制接口，移除 `StartSinkCoroutine` 和宿主的 Sink 协程列表。异步任务由后处理执行计划跟踪。

**`Refresh()` 的语义不在本次讨论范围内。** 用户计划后续删除这项设计。本次不为它新增运行状态重置、续播或计划比较规则，也不安排删除该 API。

### 1.2　TextPipelinePostprocessor 与设置

**当前**　`Process` 同时做两轮排版、绑定、实例分配、`SortSinks`、宿主注入、执行和一次网格上传。`TextPipelineSettings.TextSinks` 提供类型序号，未配置的类型会在实例创建后报错。

**重构后**　入口只协调各阶段并切换当前计划。`Construction` 在租用前检查 `Sink Sequence`，`Execution` 每帧按计划提交网格。建议沿用现有设置入口管理分代参数，具体阈值见第 5.2 节。

**验收**　两个组件对相同输入应得到相同的字符区间和效果顺序。跳过后处理时撤销旧效果，既不租用新实例，也不向历史 Sink 发送空段。

## 2　Attributes 与 Core/ITextSink · 效果契约

### 2.1　标签参数与运行状态 → Contracts

**当前**　`MarkupAttribute`、`MarkupPropertyAttribute`、`MarkupMethodAttribute` 和参数特性描述效果。注册属性挂在可写的 Sink 上，同时承担默认值、标签输入和运行期修改。普通字段则始终由该实例的各段共享。

**重构后**　`Postprocess/Contracts` 集中定义 Sink、段数据和生命周期契约。保留声明式标签与参数。建议将属性声明放到强类型配置上，执行时显式读取当前段配置。

| 计划中的数据 | 谁可以修改 | 有效期 |
| --- | --- | --- |
| Properties | 绑定与构建阶段确定，执行时只读 | 当前计划中的有效配置 |
| SegmentState | 当前段，可跨等待保存速度与进度 | 当前段的运行周期 |
| SinkState | 同一实例有意共享状态的各段 | 一次租用 |

静态段无需额外分配可变状态。跨文本可复用不含旧引用的缓冲区，段状态与共享状态都要重新初始化。

### 2.2　统一生命周期接口 → Contracts

**当前**　`ITextSinkBase` 只要求提供管线引用。`ITextSink` 与 `ITextSinkCoroutine` 分别接受 `TextSegment[]`，缺少统一的租用、复位和释放协议。

**重构后**　同步和异步 Sink 都必须实现统一生命周期。建议提供带默认实现的基类，以下回调名为提议。

- `OnRent` 在关联本次执行上下文后调用，初始化本次租用的共享状态。一次租用只调用一次，同一实例的嵌套标签和单标记共用本次租用。

- `OnReturn` 在旧执行完全退出后调用。重置私有状态并清除旧网格及上下文引用。若清理失败，禁止再次入池。

- `OnDispose` 在最终淘汰时调用一次，释放长期资源。已回池实例此时不依赖原宿主。

**验收**　一次租用只初始化一次。同键的多个段共用该实例。重置失败时禁止重新出租，禁用后紧接销毁也只能释放一次。

## 3　Postprocess/AnalyseTree · 语法、语义与字符绑定

### 3.1　AnalyseTreeNode 与解析器 → Syntax

**当前**　`AnalyseTreeNode.cs` 把语法字段、`PostProcessor`、`SignPost` 与 `ContentNode.Content` 放在同一棵可变树上。运行时 `Analyse` 调用 `ParseSource` 建树，期间查询静态注册表、记录剔除区间，并用 `CreateFormalTextInfo` 手工创建无网格的临时 `TMP_TextInfo` 供正文节点引用。

**重构后**　`SyntaxTree` 采用只读 Class 对象树。根、块、正文与单标记保留嵌套关系、原始参数、作用域写法与首轮 TMP 输入区间。语法层按输入顺序记录候选及结构诊断，不查询注册表。详见[语法分析层重构方案](syntax-refactor-plan.md)。

建议为每个节点分配树内唯一的 `NodeId`，用于查找语义数据。同一棵树的结构与输入区间保持不变。不同注册表可能产生不同的正式文本和字符范围，因此正式范围存放在本次分析结果中。

### 3.2　ParseSource 中的契约校验 → Semantic

**当前**　扫描标签时即检查注册、属性、类型和默认值。`ValueMatches` 等先试解析，节点仍保存字符串，`PostProcessorExecute` 再调用 `ToValue()`。语义错误可能使配对正确的结束标签收到额外诊断。

**重构后**　`SemanticModel` 引用原树，建议按 `NodeId` 保存解析出的 Sink 类型、强类型属性、方法参数、有效性和诊断。每个输入值只转换一次。`allowDefault = false` 仍要求当前标签明确提供非默认值，外层继承不能补足。

**先判断归属，再校验契约。** 未注册标签自身的起止标记或单标记原文放行，不报告未注册错误，内部标签继续解析。只注册 wave 时，`<unknown><wave>Hello</wave></unknown>` 的正式文本为 `<unknown>Hello</unknown>`，Wave 只作用于 Hello。

**保留完整的语法结构。** 已注册但契约无效的标签仍剔除标记、保留正文并报告诊断。跳过其自身效果，继续处理子节点，沿用有效祖先的作用域与属性。已注册类型的未知方法也按此规则处理。

**诊断变化。** `TextInfoMarkupParserTests.cs` 目前要求 `<required>bad</required>` 同时报缺失 `title` 和孤立结束标签。注册 required 后，新规则下只报缺少属性。建议仅对已注册标签的孤立结束标记报告诊断并剔除，其余原文放行。

例如 `<required : title = "ok">A<required>B</required>C</required>` 显示 `ABC`。外层覆盖 `[0, 3)`，无效内层占 `[1, 2)`，B 仍参与外层效果。

### 3.3　MarkupParsePlan.Bind 与 TextInfoRange → Binding

**当前**　`Analyse` 保存首轮保留字符的完整 `TMP_CharacterInfo[]`。`Bind` 校验正式数据后用 `BindContentRanges` 改写原树，把正文从临时容器切换至正式排版。

**重构后**　运行时只省去 `CreateFormalTextInfo` 创建的临时容器。保留首轮原文反查能力，按实际剔除表累计正式范围，以逐字符轻量指纹保存预期序列，减少完整 `TMP_CharacterInfo` 的重复复制。第二轮换文前完成首轮数据提取和原文切片。独立字符串解析按需提供正文视图。

**原文映射**　使用首轮 `index`、`stringLength` 反查每个待剔除标记，检查越界、重叠及标记内部的连续性。建议禁止单个自定义标记跨越 TMP 已消费的富文本区间，遇到间隙时报告位置并停止本次正式文本生成。块正文中的富文本仍可保留。若 `<wa<b>ve>A</b></wave>` 在首轮拼成 `<wave>A</wave>`，按首尾删除可能误删 `<b>`，字符校验未必能发现样式丢失。此例为源码推演，待实测，详见[语法分析层重构方案 §5](syntax-refactor-plan.md)。

**绑定与验收**　第二轮 TMP 排版后，`Bind` 先核对字符数量，再逐项核对 `character`、`elementType`、`stringLength`、`spriteAsset`、`spriteIndex`。原文 `index` 会随剔除变化，不跨轮比较。任一校验失败均禁止构建实例和租用 Sink。成功时返回独立的 `BoundDocument`，引用语义结果、正式范围及已校验的正式 `TMP_TextInfo`，按需提供 `TextInfoRange`，不回写 AST。

## 4　Postprocess/Registry · 注册与调用

### 4.1　MarkupRegistry → Semantic 与 Contracts

**当前**　`MarkupRegistry` 同时为语法扫描、属性读写和方法调用服务。`MarkupAttribute` 允许多个标签映射到一个类型。`MarkupDataType` 的转换逻辑还会在执行阶段使用。

**重构后**　语义层查询注册契约，提前绑定属性和方法参数，登记同步或 UniTask 方法。语法层只处理标签结构。保留原始标签名用于配对和诊断，实例匹配使用解析出的具体类型与 `scope`。建议把已验证的方法调用信息直接交给执行计划。

### 4.2　MarkupInject 与 TextSegment → Contracts 与 Execution

**旧设计的修改只在一次协程 `DoEffect` 调用内跨 `yield` 保留。** `PostProcessorExecute.cs` 第 13、38–44 行取得 Sink 的已注册属性基线，按嵌套覆盖。`TextSegment.cs` 第 14–25 行复制配置。`MarkupInject.GetSinkSnapshot` 只收集注册属性，普通字段始终由该实例共享。

**同步与协程路径的区别。** `TextSegment.cs` 第 54–80 行的同步回调返回时恢复原值。第 102–109、134–201 行的协程则在每次 `MoveNext` 结束时保存修改到该次调用的私有字典，再恢复共享 Sink。再调一次 `DoEffect` 会从原段配置重新开始。`WaveSink.cs` 第 32–37 行在协程内逐帧调用同步重载，`Apply` 修改的 `Speed` 无法保留到下一帧。

**重构后**　移除执行期间反复注入、保存和恢复属性的步骤。正文与单标记都读取各自的只读配置，动态变化写入本段状态。迁移 UniTask 后不再依赖 `ScopedSegmentEnumerator` 拦截 `MoveNext()`。

保留 `TextSegmentSchedulingTests` 的交错隔离断言。新增验证场景，段 A 从速度 2 加速到 3，跨 `await` 后当前速度仍为 3，标签配置仍为 2，段 B 仍为 5。新租用时段 A 重新从 2 开始。

## 5　Postprocess/Build&Execute · 实例构建、回收与执行

### 5.1　InstanceTreeBuilder 与 Visit → Construction

**当前**　`InstanceTreeBuilder.Build` 把实例和 `SignPost` 写回树。`PostProcessorExecute.Visit` 为每个 Sink 重新遍历，收集正文和单标记。跨作用域进入同类型内层时，外层 `isActive` 仍可能为真，导致同一正文被重复分发。

**重构后**　`Construction` 接收 `BoundDocument`。建议一次深度优先遍历收集路由需求，再按已配置的类型序号分组。每个键只登记一次，保留段与指令顺序。生成的 `ExecutionPlan` 仅持有本次需要的实例与有序执行项。

**正文归属按类型判断。** 同一类型只把正文交给最内层有效作用域，退出后恢复外层。无效块不改变路由。不同类型可以同时作用于同一字符。单标记只发给指定实例。

**属性继承按实例键判断。** 沿用 `Documentation~/language-design/Semantics.md` 的 S1、S4。同键嵌套继承外层可选属性，内层仅覆盖显式值。不同键各自取默认值，同级块互不泄漏。

**验收**　`<wave : speed = 2 | scope = 1>A<wave | scope = 2>B</wave>C</wave>` 的外层节点覆盖 `[0,3)`。实例 1 只处理 A、C，速度为 2。实例 2 独占 B，沿用 Wave 默认速度 4。若内层语义无效，实例 1 处理 ABC。

**建议在执行计划完整可用后统一启动。** 正式字符校验和全部类型的优先级检查先于租用。中途有实例初始化失败，撤销本轮已完成的租用，避免部分效果提前启动。

### 5.2　InstanceTreeBuilder 的缓存 → Pooling

**当前**　`_defaultInstance` 按标签名长期保存 `scope = 0` 的实例。非零作用域使用 `(markup, scope)`，每次 `Build` 清空 `_instanceCache`。构建结果包含全部历史默认实例，已消失的效果可能收到空调用。没有独立的闲置回收阶段。

**重构后**　每个文本组件独立持有实例池。组件 A 归还的实例只能由 A 复用。按 `(具体 Sink 类型, scope)` 精确租用，`scope = 0` 只作为省略作用域时的语法默认值。实例池保存可复用对象，执行计划只保存活跃对象。

例如上次归还了 `WaveSink(0)` 和 `WaveSink(1)`，下一次请求默认 Wave 和 `WaveSink(2)`。默认 Wave 可复用 0，2 只能使用同键闲置实例或新建，1 继续闲置，原计龄不变。

**同一键允许临时存在多个实例。** 旧实例仍在退出时，从本组件的池里租用另一个未过期的同键闲置实例，没有则新建。即使异步逻辑已结束，只要本次渲染仍在使用该实例，它就不能回池。

**归还与计龄**　退出计划且所有任务完成后重置并归还。每个实例独立计算 `当前帧号 − 归还帧号`。同帧多次换文不增加帧龄。租出即结束本次闲置，再次归还从零开始。活跃、等待和退出中的实例均不计龄。

**按闲置帧数分两代，逐代缩减保留数量。** 在每个组件池内，Gen 0 短期保留同一 `(Type, scope)` 的全部闲置实例。Gen 1 每键最多保留一个，到期后全部淘汰。两个阈值均从各实例成功归还的帧号计算。

**建议将两道阈值设为全局可调参数，初值为 30 和 300 帧。** 在已达到 Gen 1 帧龄的同键实例中，保留最近归还的一个。同帧归还时按归还顺序决定。仍在 Gen 0 的实例可与它并存。

例如同键的 A、B 分别在第 100、110 帧归还后一直闲置。第 130 帧 A 进入 Gen 1，B 仍在 Gen 0。第 140 帧 B 晋代并淘汰 A。第 410 帧 B 到期，不从晋代时重新计时。若 B 在第 139 帧被租走，A 则在第 400 帧到期。

**全局调度**　调度器统一安排过期检查，各组件池执行实际淘汰。建议仅登记有闲置实例的池及其下次检查帧，限制每帧释放量。即使清理延迟，租用时仍需按帧龄排除已淘汰实例。

建议沿用 `TextPipelineSettings.ResetInstance` 的 `SubsystemRegistration` 入口模式清理静态调度状态。编辑器预览与运行时的登记应隔离。

**禁用时清空实例池。** 立即停止渲染、解除事件订阅、注销全局调度并释放闲置实例。取消活跃任务，等相关任务全部退出后直接释放实例。重新启用时按需新建，旧任务即使此后才退出，也不得向新池归还实例或修改新文本。

**建议每次启用都使用独立的池对象，首次需要时再创建。** 旧任务只持有已关闭的旧池。禁用与销毁共用可重复调用的关闭逻辑，保证每个实例只释放一次。用 `DemoShellView.ReplayScopeRoutine` 的 1.2 秒禁用场景及同帧重新启用场景验证。

**验收**　`LifetimeSink` 从 A 换到 B 时允许保留实例编号，B 的 `run` 从 1 开始，`age` 从 0 开始，`_lastLabel` 不带入新文本。监测各代峰值、复用率、释放耗时、退出中实例数量与最长等待帧数。

### 5.3　PostProcessorExecute 与协程宿主 → Execution

**当前**　`PostProcessorExecute.Execute` 调用同步入口或回调 `ITextPipeline.StartSinkCoroutine`。`TextSegment.DoEffect` 同时处理正文和方法标记。协程结束、效果停止与解除 TMP 事件订阅缺少统一的生命周期约束。

**重构后**　Sink 异步入口、段效果、异步单标记及示例统一使用 UniTask。保留同步效果和普通字符迭代。管线启动任务后直接返回，Sink 内部仍可串行等待或并行推进。框架跟踪子任务、取消与异常。

**切换文本**　先使旧计划失效、撤销回调并恢复可见字符等目标状态，再切换 TMP 内容。新文本可立即执行。旧实例进入退出状态，所有相关任务及清理逻辑完成后才可重置复用。

**所有相关任务与清理逻辑退出后才允许复用。** 某个子任务异常时记录错误并取消其余任务，继续跟踪每个任务至退出。超时只能报警，禁止强制回池。若池已关闭或重置失败，最终释放该实例。测试应覆盖子任务先抛错、另一个任务延迟退出、新文本已启动的交错顺序。

**异步退出与渲染写入要分别约束。** 延迟归还保护实例，但无法阻止持有旧 TMP 引用的任务直接写入当前对象。建议每次执行拥有独立标识，框架提交时检查标识，换文前撤销旧事件订阅。若后续允许效果自行持有可写 TMP 引用，需明确框架能强制保证的范围。

**验收**　`HighlightSink` 当前在下一次 `PostProcess` 开头解除旧订阅。重构后，高亮 A 切换至纯文本 B 并强制重排，B 不受旧回调影响。再次启用高亮只注册一次。中断 `TyperSink` 也要恢复新文本可见性。

### 5.4　SortSinks 与各效果的网格写入 → 有序渲染

**当前**　`TextPipelinePostprocessor` 在分配后调用一次 `SortSinks`，控制启动次序。各个效果自行恢复和提交网格，异步恢复顺序可能改变后续帧的最终结果。

**重构后**　构建时按 `Sink Sequence` 生成活跃列表，序号小的先执行，同类型各作用域无须额外排序。每帧按表执行，后一个效果可覆盖前一个效果的结果。标签嵌套与任务恢复顺序不改变优先级。

**等待期间，活跃效果每帧继续按优先级渲染。** UniTask 暂停只影响逻辑推进。若闪烁排在彩虹之后，闪烁将文字变红并等待三帧，这三帧仍须在彩虹之后应用红色。闪烁结束后再显示彩虹。

**建议分开逻辑推进和渲染写入。** 逻辑负责推进打字进度、等待和触发标记。渲染阶段只读取当前状态，按计划在主线程依次调用同步的 `Apply` 并合并网格上传。重绘和重排不重复推进逻辑。

**正文与指令分开**　正文可以每帧绘制，方法标记只在逻辑推进到该位置时触发。`typer:pause` 在一次到达时等待一次，`highlight:note` 不随重绘重复触发。

**建议每个 TMP 目标维护一份独立的排版基准。** 本地 TMP 3.0.9 的 `TMP_TextInfo.CopyMeshInfoVertexData()` 复用内部数组。每次有序渲染前从基准恢复受影响的数据，重排后更新基准，避免偏移或颜色在帧间累积。

**重叠写入与范围检查**

- `Wave` 与 `Rainbow` 分别更新顶点位置和颜色，单看这两项写入可交换。

- `Wave` 和 `Shake` 都会恢复整段顶点再添加偏移。若均从同一基准独立计算并覆盖，按 Wave → Shake 执行时，最终看到 Shake 的偏移。

- `Rainbow` 写 RGB 前会恢复整个 `Color32`，可能覆盖 `Reveal` 刚写入的透明度。应避免恢复未负责的分量。

**渲染也要遵守正文归属。** `TyperSink.cs` 目前修改整个 TMP 的 `maxVisibleCharacters`，无法独立控制不连续的 A、C。建议按实例维护进度，仅在其分配到的范围内控制显示，参考 `RevealSinks.cs` 的逐字符透明度写入。验证内外层等待与结束时互不改变对方的可见性。

验证时固定输入和基准，改变标签嵌套及任务恢复顺序，检查第一帧和后续帧的顶点、颜色与透明度。交换配置次序后，验证覆盖结果相应变化。

## 6　包、示例与测试 · 迁移范围

**当前**　API、示例和测试直接引用可变节点、旧协程接口及默认实例常驻行为。`Packages/manifest.json` 已引入 UniTask，发布包依赖与程序集引用仍需同步。

**重构后**　允许破坏性修改。迁移解析、绑定、实例构建与 Sink 的调用方，移除对旧 `Parse` 重载、`Bind` 返回可变 `RootNode` 和节点渲染字段的依赖。保留一个运行时程序集，更新 `package.json`、UniTask 引用和注册时的方法返回类型检查。

迁移涉及包内 9 个示例 Sink、项目 `Assets/Samples` 下对应的 9 个副本以及 14 个测试实现。外部直接实现接口的使用方也需要迁移。

示例诊断面板仍应展示节点统计及语法和语义诊断。将依赖 `ContentNode.Content` 的测试迁移到正式绑定视图，验证修改仍会写入对应的 TMP 字符。

**文档与回归**　同步修改 `Semantics.md` 中的生命周期和语义错误规则，以及架构说明、效果编写指南和 API 参考。用 `TextInfoMarkupParserTests`、`TextPipelineUsageTests`、`TextSegmentSchedulingTests` 和两个组件的集成测试覆盖以上行为。单独记录解析、绑定与构建的耗时和托管分配，检查运行时手工创建的无网格临时容器、重复转换及逐实例遍历是否消除。

## 暂缓决定

**Sink 访问权限和宿主引用。** 用户希望稍后再决定。保留三种方案供重新讨论，包括严格区分逻辑与渲染上下文、共享一个上下文、保留完整宿主引用。逐帧优先级和等待期间持续渲染的要求对三种方案都适用。
