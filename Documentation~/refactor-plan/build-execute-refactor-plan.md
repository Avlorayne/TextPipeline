# 实例构建与执行重构方案

本文定义目标行为和验收条件，当前包的行为见[接口参考](../api-reference.md)。[语法与绑定](syntax-refactor-plan.md)交付成功绑定的 `BoundDocument`，[注册与注入](registry-refactor-plan.md)提供已解析的契约。构建层处理本次文本，执行层只消费扁平的执行单元。

## 1. 一次换文交付什么

| 对象 | 粒度 | 职责 |
|---|---|---|
| 实例容器 | 每个 TMP 的本次文本一份 | 按 `(具体 Type, Scope, Mode)` 唯一持有 Sink，负责最终释放 |
| Sink | 每个实例键一个 | 同步执行效果、维护业务进度、判断完成、响应中断 |
| TextSegment | 一份 Content 分发给一个目标 Sink 后形成一个段 | 固定 Config、Sink 引用、共享 `TMP_TextInfo` 中的字符范围 |
| MethodSegment | 每个有效方法标记一个 | 目标 Sink、已绑定方法和参数、正文位置及输入顺序 |
| 执行序列 | 每个 Mode 一份 | 按构建层给出的顺序排列正文段和方法段 |
| ExecutionContext | 每次阶段运行一份 | 跨帧共享时钟、迭代次数、执行单元及完成集合 |
| Executor | 当前 TMP 的执行过程 | 统一等待、逐帧推进、切换阶段、中断与协调渲染提交 |

一个 Sink 可以服务多个段。Scope 省略时为 0，同一具体类型的合法别名共享相同的键。Mode 取 `Appearance`、`Persistence`、`Disappearance`，不同 Mode 的实例及配置相互独立。不同 TMP、不同次文本刷新均不共享实例。

正文段与方法段是平级的执行单元，可通过 `IExecutionUnit.Execute(context)` 和 `Interrupt(...)` 统一入口。构建结果包括分阶段的单元序列、实例容器和共享 TMP 数据。是否使用 `ExecutionPlan` 包装类留到实现时确定。语法树、实例树和 `SignPost` 均不进入执行器。

## 2. 从绑定结果到执行序列

### 2.1 构建规则

1. 只接受通过[正式排版与绑定校验](syntax-refactor-plan.md)的范围。沿用绑定后的字符边界和方法锚点，构建时不重新解析标签。绑定失败时不构建、不启动。
2. 遍历只读语法树，剪去不可能产生单元的部分。可用单次 DFS 维护接收者、配置、深度和输入序号，按层收集输出。每层用游标处理子节点间隙和尾部，未知标签的原文标记只分发一次。无效块不改变接收者和配置，仍访问有效后代。
3. 同一 Mode 内，按具体类型选择最内层有效接收者。不同类型可以同时接收同一份正文。同一实例键只从最近的同键祖先继承可选配置，再覆盖显式值。必填参数由当前标签提供。离开块时恢复外层配置，兄弟之间不泄漏。跨 Mode 嵌套的正文归属见第 7 节。
4. 每份投影非空的 Content 为每个接收者产生一个独立正文段，保留原始段界。标签切开的 A 和 C 即使指向同一实例、配置相同，也分别建立段。段内不再维护 Behaviour 列表或 `CurrentConfig` 游标。方法只交给指定目标，允许仅有方法的实例。
5. 截断点及之后的指令跳过，未截断时允许文末指令。同一锚点保留输入次序。合成的省略号和终止符不分发。完全处于截断范围外的标签不创建实例。
6. 汇总需求后按键创建实例，补齐依赖实例初值的配置，绑定各段。删除按标签拼写缓存和 `Sink Sequence` 优先级校验。整批就绪后再启动，初始化失败时清理本轮已取得的资源，不发布部分结果。

### 2.2 同时保留两种顺序

**每帧效果顺序**先看生命周期，再看阶段内 BFS 深度，最后按段内字符顺序。深度取接收该段的效果所在层级，外层先执行，内层可以叠加或覆盖已有结果。建议同层按原文稳定排列。构建可以使用 DFS，交付时按层展开。不能为了复用实例，把其所有段提前或挪到一起。

**业务推进顺序**按所属 Sink 的原文位置和输入序号判断。BFS 决定这一轮先访问谁，无法说明打字机是否已推进到某个方法锚点。构建结果必须保留足够的位置关系，以便 Sink 判断当前单元能否推进。

例如同一 Mode 下的两段文本：

```text
<wave><shake>A</shake></wave><shake><wave>B</wave></shake>
```

| 深度 | 按原文稳定排列的单元 |
|---|---|
| 外层 | Wave(A)、Shake(B) |
| 内层 | Shake(A)、Wave(B) |

只有两个 Sink 实例，却有四个正文段。A 先 Wave 后 Shake，B 先 Shake 后 Wave。按 Sink 类型排序无法同时满足这两个顺序。

### 2.3 Scope 与配置验收

```text
<wave : speed = 2 | scope = 1>A<wave | scope = 2>B</wave>C</wave>
```

假设同一 Mode，Wave 初始速度为 4，正式字符为 ABC。

| Content | 实例 Scope | 范围 | 固定 speed |
|---|---:|---|---:|
| A | 1 | [0, 1) | 2 |
| B | 2 | [1, 2) | 4 |
| C | 1 | [2, 3) | 2 |

内层改为 Scope 1 时，三个段复用同一实例，B 继承 2。内层显式指定 5 时，仅 B 使用 5。内层改为另一类型时，Wave 也接收 B。再测别名、无效内层、未知外层、仅方法、截断后仅剩 A，以及 Scope 相同而 Mode 不同的实例隔离。

## 3. 驱动、完成和中断

### 3.1 阶段和帧

| 时机 | 执行器行为 |
|---|---|
| 新文本布局及构建就绪 | 同时启动 Appearance 和 Persistence，各有独立的 Context |
| 正常切换文本 | 为旧文本启动 Disappearance，保留其仍需访问的数据直至退出 |
| 每帧 | 恢复 Current，依次推进活跃的 Persistence → Appearance → Disappearance，最后统一提交 |
| 阶段完成 | 停止推进该阶段，已完成单元不再重新占用原来的 BFS 位置 |

等待和迭代由 Executor 驱动。Sink 不启动协程，不持有 `ITextPipeline`，也不自行调度异步任务。同步调用路径为 `Executor → TextSegment.Execute(context) → Sink.Execute(segment, context)`。方法段通过对应的同步入口推进。UniTask 若用于帧等待，依赖留在执行器一侧。

### 3.2 共享时钟与完成登记

`ExecutionContext` 保存 `Mode`、`Segments`、`CompletedSegments`、`ElapsedTime`、`DeltaTime`、`Iteration`、`IsCompleted`。两个集合均以执行单元为粒度，包含正文和方法。每个阶段每轮只更新时间和计数一次，所有单元看到一致的值。

```text
每个活跃阶段每轮：
    推进该阶段共享时钟和 Iteration 一次
    依序访问该阶段的执行单元
        已完成 → 跳过
        未完成 → 同步 Execute(context)，由 Sink 判断业务进度并登记完成
    全部单元完成 → 结束该阶段
```

按本阶段内的单元身份去重，完成集合跨帧保留。完成一个段不影响同一 Sink 的其他段。实例级计时优先读取共享时钟，自行累加时按迭代去重。例如 Wave(A) 和 Wave(B) 同轮都执行，波形相位只推进一次。确需独立的进度由 Sink 按单元保存。

方法到达锚点后才能触发。需要等待时，由 Sink 保存剩余等待、是否已触发等状态，并控制后续正文是否可推进。Executor 在后续轮次继续调用，完成后登记该方法段。一次性副作用只在首次触发时发生。重绘不得推进时钟、重复方法或解除等待。

### 3.3 中断与释放

| 原因 | 同步 Interrupt 的业务语义 |
|---|---|
| Skip | 跳过过程，呈现终态 |
| Replace | 停止旧效果，阻止旧执行继续写入 |
| Disable | 清理运行状态 |
| Destroy | 释放运行资源 |

正常退场与强制中断分开处理。旧文本退场完成或中断结束后，刷新或宿主销毁时由容器对每个旧实例调用一次 `Dispose`。多个段指向同一实例时仍只释放一次。中断收尾与最终释放不得重复释放同一资源。不分代、不建跨刷新实例池。

每个 TMP 独立保护写入。新请求需要打断当前计算时，先撤销旧轮次写入资格并完成中断，再解除保护并允许新写入。旧回调不得提交网格或解除新轮次的保护。纯文本、空文本、跳过后处理、新绑定失败也要结束旧轮次。具体退场期间的请求处理见第 7 节。

## 4. 字符访问与渲染

每个 TextSegment 的 Config 固定。保留现有 `TextSegment → TextInfoRange → TMP_TextInfo` 的范围映射，转发引用枚举，无需另造字符缓冲抽象。下面仅示意访问方式。

```csharp
foreach (ref var character in segment)
{
    if (!character.isVisible) continue;
    ref var mesh = ref segment.TextInfo.meshInfo[character.materialReferenceIndex];
    int firstVertex = character.vertexIndex;
    // 在当前材质对应的网格中处理该字符的顶点或颜色。
}
```

Sink 可访问和修改其作用范围对应的 `TMP_CharacterInfo[]`、`TMP_MeshInfo[]` 和所需排版数据。修改字符字段与修改实际网格通道的关系需要在 TMP 中验证。提交由渲染层集中处理，单个 Sink 不自行上传网格。

| 数据 | 用途 |
|---|---|
| Original | 当前正式布局的原始数据，保留未施加效果的基准 |
| Baseline | 从 Original 初始化，只接收 Sink 显式固化的持久修改 |
| Current | 每帧从 Baseline 恢复，再按执行顺序叠加本帧活跃效果 |

渲染层为涉及的可变网格数据保留独立快照，避免浅拷贝共享数组。固化必须限定目标范围和通道，不能将整个 Current 自动回写。完成单元退出后不重放终态，后续活跃单元可以覆盖已固化的同一属性。

例如同帧 Wave 修改顶点、Highlight 固化颜色。下一帧从 Baseline 恢复时应保留颜色，不能带入上一帧的 Wave 偏移。若另一个活跃效果随后写入相同颜色通道，本帧以它的结果为准。重排后要重新核验字符及网格映射，旧布局的范围不能直接复用。

## 5. 当前实现与迁移风险

- [当前入口](../../Runtime/Core/TextPipelinePostprocessor.cs)先 Build 再 SortSinks。[构建器](../../Runtime/Postprocess/Build&Execute/InstanceTreeBuilder.cs)缓存默认实例并汇总 SignPost，[执行代码](../../Runtime/Postprocess/Build&Execute/PostProcessorExecute.cs)按实例分别遍历。同类型不同 Scope 的内层正文可能被外层重复接收，先用第 2 节用例锁定差异。
- [现有 TextSegment](../../Runtime/Postprocess/Build&Execute/TextSegment.cs)用快照和迭代器包装隔离属性。改为固定配置后，验证同一实例多段之间的配置隔离和方法参数位置。[TextPipeline](../../Runtime/Core/TextPipeline.cs) 与 [TextPipelineUGUI](../../Runtime/Core/TextPipelineUGUI.cs) 的协程入口随执行器迁移一并移除。
- 未截断的有效空块目前可能触发空数组回调。Typer 的可见性恢复和 Highlight 的解绑清理可观察，迁移时单独验证。不要依靠重调历史实例来清理旧效果。

## 6. 交付与验收

1. **构建**。先验证第 2 节路由、配置、BFS、锚点和分阶段分组，再替换 [InstanceTreeBuilderTests](../../Tests/Editor/InstanceTreeBuilderTests.cs) 中依赖树形结构的断言。沿用 [TextUpdateBindingTests](../../Tests/Runtime/TextUpdateBindingTests.cs) 的布局、截断、空输入及重入用例。
2. **执行**。用共享实例多段、仅方法及空阶段验证时钟、阶段顺序和幂等完成。将 [TextSegmentSchedulingTests](../../Tests/Editor/TextSegmentSchedulingTests.cs) 中的隔离要求迁移到新入口，覆盖方法等待、一次性副作用和重绘。
3. **中断与资源**。两种宿主都跑 [TextPipelineLifecycleTests](../../Tests/Runtime/TextPipelineLifecycleTests.cs)。覆盖正常退场、四类中断、构建失败、连续换文和重复释放，验证旧轮次无法写入新文本。
4. **渲染**。Wave/Shake 验证局部叠加顺序，Rainbow/Reveal 验证颜色通道，Highlight 验证局部固化，Typer 验证方法和可见性。补充多材质、不可见字符、重排与重绘。
5. **性能**。沿用[基准方法](../benchmarks.md)，分别记录同步换文、稳定帧、退场、中断与分配。对照相同样本，避免将阶段间的耗时转移当作收益。

[Windows Player 第 2 轮](../experiments/player/player2-perf.txt)旧实现基线，单位为 µs/次。

| UGUI 样本 | 总计 | Build | PrepareSinks | Execute | UpdateVertexData |
|---|---:|---:|---:|---:|---:|
| 稀疏标签 | 1537.7 | 16.0 | 12.7 | 11.9 | 43.2 |
| 密集标签 | 1213.4 | 42.8 | 13.3 | 229.9 | 67.0 |
| 混合富文本 | 1146.3 | 22.8 | 10.0 | 23.2 | 24.8 |

密集样本的 Build 与 PrepareSinks 合计约 4.6%，Execute 约 19%。旧 Execute 含逐 Sink 遍历、复制属性、构造段和实际效果。该样本重复同一 lift 标签 64 次，不能代表 64 个实例，且不覆盖后续帧。

## 7. 尚未定案与实现验证

| 项目 | 需要判定的边界 |
|---|---|
| 生命周期 | Disappearance 期间 Persistence 是否继续推进，正常退场与新请求强制 Replace 如何衔接 |
| 标签与路由 | Mode 的标签写法、缺省值和继承规则。同类型跨 Mode 嵌套时，外层是否仍接收内层正文 |
| 空块与中断 | 显式空块是否产生执行单元。同一实例多段时中断通知的粒度与幂等清理 |
| 接口 | 方法等待与串行推进的具体协议、完成登记名称、构建结果类型、固化接口 |
| TMP 验证 | 字符与网格的实际写入路径、快照范围和成本、重建后固化数据如何恢复、提交通道以及重绘时如何重现活跃效果 |
