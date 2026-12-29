# 自定义扩展开发指南

预处理使用 ITextSource。识别正式布局中的标记请实现 ITextSink，或从 TextSink 继承。两种宿主都支持同一套接口。先阅读[最小示例](quick-start.md)。

## 特性契约规则

### 2.1 `[Markup("name")]`

标注在实现了 `ITextSink` 的**非抽象、非泛型定义类**上：

- 支持 `AllowMultiple = true`：同一个 Sink 类可以绑定多个标签别名。
- 不同 Sink 类之间不允许重名；名称必须满足标识符规则（ASCII 小写字母开头，后续为小写字母、数字、`_` 或 `-`）。
实现类需要可实例化，具体类型参与实例键。
- 重名冲突会抛出 `InvalidOperationException` 并保留上一批声明。非法名称或签名会记录 `Debug.LogError` 并跳过对应项。

### 2.2 `[MarkupProperty("name", MarkupDataType.X, allowDefault: true)]`

标注在 Sink 的**实例属性**上（`public` 与非 `public` 均可被扫描）：

- 必须同时拥有 `getter` 与 `setter`（哪怕是非公开访问器）。
- 不允许索引器属性，同一类内属性标记名必须唯一且符合标识符规则。
- `MarkupDataType` 必须与 C# 属性类型**严格一致**：

| `MarkupDataType` | 对应 C# 类型 | `allowDefault = false` 时被拒绝的默认字面量 |
| --- | --- | --- |
| `MarkupDataType.String` | `string` | `""` |
| `MarkupDataType.Float` | `float` | `0`、`0.0`、`-0.0` 等数值为 `0f` 的字面量 |
| `MarkupDataType.Int` | `int` | `0`、`00`、`-0` 等数值为 `0` 的字面量（且拒绝 `1.5` 等小数） |
| `MarkupDataType.Boolean` | `bool` | `false` |

> **关键契约**：`allowDefault = false` 会在**解析阶段**强制要求当前标签显式写出非默认值，**外层继承或属性默认值均不能绕过该校验**。

### 2.3 `[MarkupMethod("name")]` 与 `[MarkupParam("name", MarkupDataType.X, allowDefault: true)]`

标注在 Sink 的**实例方法**上（`public` 与非 `public` 均可被扫描），用于响应 `<tag : method(...)>` 单标记指令：

- 标记方法必须返回 `void`。等待进度由方法段的 Execute 管理。
- 禁止泛型方法，禁止 `out` 或 `ref` 参数。
- `[MarkupParam]` 参数名在方法内唯一、符合标识符规则，且 `MarkupDataType` 与 C# 参数类型严格一致。
- **未标注 `[MarkupParam]` 的 C# 参数**：允许存在（会接收其 C# 默认参数值或 `default(T)`），但不可在标记文本中传参。
- **单值形式 `<tag : method(val)>`** 要求方法恰好有一个形参且标注了 `[MarkupParam]`，对应 `MarkupDeclaration.Method.SingleParameterName`。
- 具名调用未传入的标注参数取 C# 默认值（无默认值时取类型默认值）。

## 正文、方法与跨帧状态

每个正文段携带只读 Config，值来自本次绑定和实例默认值。效果遍历 `foreach (ref var glyph in segment)`，按字符对应的材质和顶点索引操作 `segment.TextInfo.meshInfo`。不要在 Sink 中调用 ForceMeshUpdate 或自行上传网格。

- 对一次性效果，显式调用 `context.Freeze(segment, TextChannels.Colors32)` 等保存选定通道，再调用 `context.TryComplete(segment)`。不固化的修改只保留到下一轮恢复。
- 对持续动画，每轮根据 `context.ElapsedTime` 计算当前帧。不要在每次进入同一实例时重复累加 DeltaTime。每段需要独立进度时可用 TextSegment 作字典键。
- 新文本计划首次渲染时，Persistence 和 Appearance 的 `DeltaTime` 都是 0。正常换文时，旧计划的 Disappearance 从下一帧开始执行，首轮和同帧的 Persistence 使用相同的帧增量。阶段的 `Iteration == 1` 不保证 `DeltaTime == 0`。
- 对串行效果，检查 `context.Segments` 中是否有同 Sink、SourceOrder 更小且 IsPending 的单元。并行效果可分别计时。执行器的 BFS 顺序不代表业务进度。
- 对方法标记，在进度到达时调用 `segment.TryInvoke()`。该调用至多生效一次。等待条件满足后再登记方法段完成。标记方法返回 void。

下面的例子使用共享时钟等待。正文和方法的先后约束可参考 [TyperSink](../Samples~/Effects%20Demo/Sinks/TyperSink.cs)。

```csharp
using TextPipeline;
using TextPipeline.Postprocess;

[Markup("timer")]
public sealed class TimerSink : TextSink
{
    private float duration;
    private float until;

    [MarkupMethod("wait")]
    public void Wait([MarkupParam("seconds", MarkupDataType.Float)] float seconds)
        => duration = seconds;

    public override void Execute(MethodSegment marker, ExecutionContext context)
    {
        foreach (var prior in context.Segments)
            if (prior.Sink == this && prior.SourceOrder < marker.SourceOrder && context.IsPending(prior))
                return;

        if (marker.TryInvoke()) until = context.ElapsedTime + duration;
        if (context.ElapsedTime >= until) context.TryComplete(marker);
    }
}
```

## 中断与释放

Interrupt 按未完成单元调用。Skip 可以写入终态并固化需要保留的通道。Replace、Disable、Destroy 应停止本轮业务。共用资源统一在 Dispose 释放。默认 scope 0 与非零 scope 都只在当前文本和阶段内复用，Refresh 后实例重建。

销毁处于启用状态的宿主时，Unity 会先调用 `OnDisable`，再调用 `OnDestroy`。两个宿主都会在禁用时中断旧计划并释放实例。已收到 `Disable` 的单元不会再收到 `Destroy`，因此不要把必要的清理逻辑只放在 `Destroy` 分支中。
