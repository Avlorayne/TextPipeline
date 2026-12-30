# 语义（Semantics）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

本文定义通过文法与契约校验的标记文本如何形成有效配置、处理实例、正式文本以及执行顺序。

## 术语

- **处理实例（Sink 实例）**：负责某一 `(SinkType, scope, mode)` 组合效果与生命周期的 `ITextSink` 对象。
- **有效属性值**：某段正文实际写入只读 `TextSegment.Config` 的键值。
- **正式文本（FormalisedText）**：仅剔除归属已注册名称的标记后，交由 TMP 最终渲染的文本。

## 语义规则

### S1. 属性值形成

对于 `allowDefault = true` 的属性，其有效值按以下优先级形成：

1. **当前标签显式填写的值**；
2. **最近同键祖先（相同 `(SinkType, scope, mode)`）的有效值**（继承）；
3. **本轮构建时从对应 Sink 实例读取的初始属性值**。

> 标注 `allowDefault = false` 的属性或参数在 [上下文约束 C3/C4](Contextual%20Constraints.md) 中已强制要求当前标签显式提供非默认值，**不能**依赖外层继承或默认值满足。

单标记方法在语义分析阶段直接绑定完整 CLR 位置参数数组（未传入的标注参数与未标注参数填入其 C# 默认值或 `default(T)`）；单值形式绑定唯一参数后的语义与具名形式完全等价。

```xml
<shake : intensity = 0.5>
    <shake : intensity = 14>...</shake>
</shake>
```

### S2. `scope` 与 `mode` 归一化

省略 `scope` 等价于 `scope = 0`。语法树保留原始选项文本，省略时为 `null`。语义层优先使用显式 `mode`，否则读取当前标签名称在 `[Markup]` 中声明的默认阶段。每个块标签与方法单标记分别解析自己的阶段。以默认阶段为 `Persistence` 的 `shake` 为例：

```xml
<shake : intensity = 0.5>...</shake>
<!-- 等价于 -->
<shake : intensity = 0.5 | scope = 0 | mode = persistence>...</shake>
```

### S3. 处理实例、遮蔽与配置继承

每轮文本构建按 **`(具体 Sink 类型, scope, mode)`** 唯一创建并复用实例（同一具体类型的不同 `[Markup]` 别名共享同一类型键）。跨 `Refresh()` 或换文不复用实例。

- **活跃遮蔽键 `(SinkType, mode)`**：在同一个生命周期阶段内嵌套同具体类型时，内层正文只路由给**最内层**块；不同 `mode` 或不同 `SinkType` 互相独立接收正文。
- **配置继承键 `(SinkType, scope, mode)`**：只有与祖先完全同键时才继承可选属性；不同 `scope` 之间不会继承配置。

示例：

```xml
<wave | scope = 1 | mode = appearance>A<wave | scope = 2>B</wave>C</wave>
```

外层处于 `Appearance`，内层处于默认 `Persistence`。两者分属不同阶段、独立分发：外层接收 `A`、`B`、`C`，内层接收 `B`。若将内层改为 `<wave | scope = 2 | mode = appearance>`，则同处 `Appearance` 阶段，外层只接收 `A`、`C`，内层接收 `B`（且不继承外层配置）。

### S4. 文本范围与标记剔除

- 块标签的效果仅覆盖其内部正文，不含起止标签自身字符。
- 已注册标签的起止标记与单标记均从输出中剔除；契约无效时仍剔除标记，只跳过自身效果。
- 未注册标签保留原始拼写；有效外层会覆盖其中的放行字符。例如仅注册 `wave` 时，`<wave>A<x>B</x>C</wave>` 的正式文本为 `A<x>B</x>C`，`wave` 的正式范围为 `[0, 10)`。
- 单标记剔除后占零长锚点，同位置指令保持输入先后顺序。
- 剔除后的逻辑范围由 `SemanticModel.GetSpan(node)` 返回。

### S5. 方法标记

单标记使用自身的 `scope` 与 `mode` 选择实例，在原文流中拥有单调递增的 `SourceOrder`。Sink 在业务进度到达时自行调用 `MethodSegment.TryInvoke()`。每个方法段最多实际触发一次，`Redraw()` 不会重放。若文本发生截断且锚点位于截断点或之后，该方法段会被裁剪，不创建也不触发。

### S6. 执行顺序

- 跨阶段：每帧固定按 **`Persistence` → `Appearance` → `Disappearance`** 依次推进。
- 阶段内：按接收者嵌套深度分层（**外层先于内层**），同一深度内按原文出现顺序排列。
- 业务串行顺序独立于执行遍历顺序：Sink 可通过 `IExecutionUnit.SourceOrder` 与 `ExecutionContext.IsPending` 自行协调先后进度。

### S7. 解析失败与局部放行

文法失败按 [E4](Error%20Handling.md#e4-标签级恢复边界) 恢复，结束标签按 [E5](Error%20Handling.md#e5-块不匹配与缺失结束标签栈式恢复) 配对。仅归属明确且已注册的标记进入剔除表。文法成立但契约无效的块仍参与栈式配对，但其属性、`scope` 与 `mode` 不参与继承或路由，内部有效子节点继续生效。
