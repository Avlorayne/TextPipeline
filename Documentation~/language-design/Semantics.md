# 语义（Semantics）

> 规范导航：[词法与语法](Lexical%20Structure.md) · [上下文约束](Contextual%20Constraints.md) · [语义](Semantics.md) · [错误处理](Error%20Handling.md) · [返回总索引](../index.md)

本文定义语法合法的标记文本在解析成功后如何形成属性值、处理实例、正式文本以及执行顺序。

## 术语

- **处理实例（Sink 实例）**：负责某一标签类型效果与生命周期的 `ITextSinkBase` 运行时对象。
- **有效属性值**：某段正文或单标记位置实际注入使用的属性值。
- **实例键**：标识处理实例的二元组 `(type, scope)`。
- **正式文本（FormalisedText）**：仅剔除归属已注册名称的标记后，交给 TMP 最终渲染的文本。

## 语义规则

### S1. 属性值形成

对于 `allowDefault = true` 的属性或参数，其有效值按以下优先级形成：

1. **当前标签显式填写的值**；
2. **同一处理实例的外层块有效值**（继承）；
3. **契约/实例的初始属性值或方法参数默认值**。

> **与 `allowDefault = false` 的关系**：标注 `allowDefault = false` 的属性或参数在 [上下文约束](Contextual%20Constraints.md) 的 C3/C4 校验阶段即强制要求当前标签显式提供非默认值，**不可**依赖外层继承或默认值满足。

单标记采用单值形式绑定唯一参数后，其有效值、注入与隔离语义与写出参数名的具名形式完全等价。

```xml
<shake : intensity = 0.5>
    <shake : intensity = 14>...</shake>
</shake>
```

### S2. Scope 归一化

省略 `scope` 是 `scope = 0` 的语法糖。语法树保留原始数字串或缺省值，语义层将省略形式归一化为整数 `0`，不会创建匿名实例：

```xml
<shake : intensity = 0.5>...</shake>
<!-- 等价于 -->
<shake : intensity = 0.5 | scope = 0>...</shake>
```

### S3. 处理实例与生命周期

处理实例由 `(type, scope)` 唯一确定：

- 同一 `type` 且 `scope` 相同的节点在单次解析内共享同一个实例。
- 不同 `type` 即使 `scope` 相同，也使用彼此独立的实例。

**当前实现生命周期（`InstanceTreeBuilder`）**：

- **默认作用域（`scope = 0`）**：缓存于宿主组件持有的 `defaults` 字典（键为 `type`）。在宿主组件存活期间跨 `SetOriginalText` / `Refresh` 及禁用/重启用持续复用，直到组件销毁。
- **非零作用域（`scope != 0`）**：缓存于本次构建的 `scoped` 字典（键为 `(type, scope)`）。在每次 `Build(document)` 时重建，因此每次替换文本或刷新都会获得全新实例（见 Effects Demo 的 `LIFETIME` 行）。

只有本次文档中至少有一个有效绑定的实例参与排序和执行。

### S4. 同实例嵌套与属性隔离

- **同实例嵌套**：内层标签继承外层有效值，仅覆盖其显式填写的属性；退出内层后恢复为外层有效值。
- **非嵌套同级块**：即使共享同一处理实例，前一块的显式属性也**不会**带入后一块；后一块重新从基准快照、外层值（若有）或自身显式属性计算。
- **异实例嵌套**：无论 `type` 不同还是 `scope` 不同，内外层属性状态互不继承、互不覆盖。
- **执行期隔离**：同步 `TextSegment.DoEffect` 在 `try/finally` 内保存并恢复 Sink 属性；协程 `DoEffect`（`ScopedSegmentEnumerator`）在每次 `MoveNext()` 前后隔离属性状态，且回调函数内对标注属性的修改仅归该 `TextSegment` 私有。

### S5. 文本范围与标签收束

- 块标签的效果仅覆盖其内部正文，不含开始/结束标签字符。
- 已注册标签的起止标记与单标记均剔除。契约无效时仍剔除标记，只跳过自身的效果。
- 未注册标签保留原始拼写。有效外层覆盖其中的放行字符，内层仅覆盖自身正文。仅注册 wave 时，`<wave>A<x>B</x>C</wave>` 的正式范围为 `[0,10)`。
- 单标记被剔除后占零长位置。同位置指令保留输入顺序。正式范围由 `SemanticModel.GetSpan(node)` 提供。

### S6. 执行顺序

- 不同处理实例之间的执行顺序由 **Edit > Project Settings > Text Pipeline** 中的 **Sink Sequence** 决定；语言本身不定义全局默认顺序、嵌套优先级或 `priority` 属性。
- 解析出未在 **Sink Sequence** 配置的 Sink 类型时，宿主会抛出 `InvalidOperationException`。
- 同一处理实例内部多个 `TextSegment` 的串行或交错推进由该 Sink 的 `PostProcess` 实现决定。

### S7. 解析失败与局部放行

文法失败按 E4 恢复，结束标签按 E5 配对。仅能确定归属的已注册标记进入剔除表。文法成立但契约无效的块仍参与配对，其属性与 scope 不参与继承或路由，内部有效节点继续生效。
