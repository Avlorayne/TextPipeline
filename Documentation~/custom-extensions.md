# 自定义扩展开发指南

Text Pipeline 提供两类扩展点：负责解析前字符串变换的 `ITextSource`，以及负责正式布局效果与方法响应的 `ITextSink`（推荐继承可选基类 `TextSink`）。两类扩展均同时适用于 `TextPipeline` 和 `TextPipelineUGUI`。

入门最小示例见 [快速上手](quick-start.md#4-编写第一个自定义标签)。

## 1. 预处理扩展：`ITextSource`

实现 `ITextSource` 并挂载在宿主自身或其子对象上（包括未激活物体），然后在 **Edit > Project Settings > Text Pipeline** 的 **Source Sequence** 中注册执行顺序：

```csharp
using TextPipeline;
using UnityEngine;

public sealed class PlayerNameSource : MonoBehaviour, ITextSource
{
    public string playerName = "Ada";
    public ITextPipeline TextPipeline { set { } }

    public string PreProcess(string text)
    {
        return string.IsNullOrEmpty(text)
            ? string.Empty
            : text.Replace("{{player}}", playerName);
    }
}
```

## 2. 标记与契约特性

### 2.1 `[Markup("name", defaultMode: ExecutionMode.Appearance)]`

标注在实现 `ITextSink` 的**非抽象、非泛型定义类**上：

- 支持 `AllowMultiple = true`，同一 Sink 类可绑定多个标签别名。别名共享同一份 `MarkupDeclaration`，可以分别设置自己的 `defaultMode`。
- `[Markup("name")]` 的默认阶段是 `ExecutionMode.Persistence`。块标签和方法单标记都采用其名称对应的默认阶段，文本中的显式 `mode` 优先。
- 名称必须满足标识符规则（ASCII 小写字母开头，后续为小写字母、数字、`_` 或 `-`）。
- 非法名称或默认阶段会记录 `Debug.LogError` 并跳过该特性。若不同类或同一类上出现重名标记，注册会抛出 `InvalidOperationException` 并保留上一批注册索引。
- 具体实现类需要有无参构造函数（由 `Activator.CreateInstance` 实例化），且具体类型本身参与实例键 `(SinkType, Scope, Mode)`。

### 2.2 `[MarkupProperty("name", MarkupDataType.X, allowDefault: true)]`

标注在 Sink 的**实例属性**上（`public` 与非 `public` 均可被扫描）：

- 必须同时拥有 `getter` 与 `setter`（哪怕是非公开访问器）。
- 禁止索引器属性；同一类内属性标记名必须唯一（重名抛 `InvalidOperationException`）且符合标识符规则。
- 非法签名会记录 `Debug.LogError` 并跳过该属性。
- `MarkupDataType` 必须与 C# 属性类型**严格一致**：

| `MarkupDataType` | C# 类型 | `allowDefault = false` 时拒绝的默认字面量 |
| --- | --- | --- |
| `MarkupDataType.String` | `string` | `""` |
| `MarkupDataType.Float` | `float` | 解析为 `0f` 的数值（如 `0`、`0.0`、`-0.0`） |
| `MarkupDataType.Int` | `int` | 解析为 `0` 的整数（如 `0`、`00`、`-0`；小数也会因类型不匹配被拒绝） |
| `MarkupDataType.Boolean` | `bool` | `false` |

> **关键规则**：`allowDefault = false` 在语义分析阶段强制要求**当前标签**显式提供非默认值，不能依靠外层继承或属性初值满足。

### 2.3 `[MarkupMethod("name")]` 与 `[MarkupParam("name", MarkupDataType.X, allowDefault: true)]`

标注在 Sink 的**实例方法**上（`public` 与非 `public` 均可被扫描），用于响应 `<tag : method(...)>` 单标记：

- 标记方法必须返回 `void`，禁止泛型方法，禁止 `out` / `ref` 参数。
- 同一类内方法标记名必须唯一，同一方法内 `[MarkupParam]` 参数名必须唯一（重名均抛 `InvalidOperationException`）。
- `[MarkupParam]` 名称须符合标识符规则，且 `MarkupDataType` 与 C# 参数类型严格一致。
- **未标注 `[MarkupParam]` 的 C# 参数**：允许存在，在参数数组中占用位置并接收其 C# 默认值（无默认值时取类型默认值），但无法在文本中传参。
- **单值形式 `<tag : method(value)>`**：仅当方法**总形参个数为 `1` 且该唯一形参标注了 `[MarkupParam]`** 时合法（对应 `MarkupDeclaration.Method.SingleParameterName != null`）。
- 具名调用未传入的标注参数使用 C# 默认值或类型默认值。

## 3. 正文段、基线固化与逐帧动画

### 3.1 读取配置与操作网格

- 每个 `TextSegment` 持有只读快照 `segment.Config`（由构建期实例属性初值、同键祖先继承值与当前标签显式覆盖值合并而成）。**请从 `segment.Config` 读取配置**，不要直接读取 Sink 实例属性。
- 遍历正文字符请使用零分配的 `foreach (ref var glyph in segment)`，检查 `glyph.isVisible` 后通过 `glyph.materialReferenceIndex` 与 `glyph.vertexIndex` 访问 `segment.TextInfo.meshInfo`。
- **禁止**在 Sink 中调用 `ForceMeshUpdate()` 或自行调用 `UpdateVertexData(...)` 上传网格——执行器会在全部阶段结束后统一提交。
- 常规字形每个字符占 `4` 个顶点；立体文本（`isVolumetricText` 且 `elementType == Character`）占 `8` 个顶点。

### 3.2 一次性固化 vs 逐帧计算

- **一次性效果**（如静态染色）：修改目标通道后显式调用 `context.Freeze(segment, TextChannels.Colors32)`（可选 `offset`、`count` 局部范围；通道枚举支持按位组合 `Characters`、`Vertices`、`Colors32`、`Uv0`、`Uv2`），再调用 `context.TryComplete(segment)`。未固化的修改只保留到下一帧恢复前。
- **持续动画**（如波浪、抖动、彩虹）：执行器每帧先恢复基线，再依次运行 `Persistence` → `Appearance` → `Disappearance`。请直接根据 `context.ElapsedTime` 计算当前帧结果，**不要**在每次 `Execute` 被调用时重复累加 `context.DeltaTime`（同一实例可能在一个 Tick 内收到多个正文段）。若每段需要独立进度，请使用 `Dictionary<TextSegment, ...>` 记录每段状态。
- **时钟语义**：新文本计划首次渲染时，`Persistence` 和 `Appearance` 的 `DeltaTime` 均为 `0`；正常换文进入退场时，`Disappearance` 从下一帧开始推进，该帧与同帧 `Persistence` 共享同一个 `DeltaTime`。因此不要假设某阶段 `Iteration == 1` 时 `DeltaTime` 必然为 `0`。

## 4. 串行/并行调度与方法标记等待

执行器在每个阶段内按**深度优先层级（外层先于内层）**稳定遍历。同层按原文先后排列，但嵌套结构下的遍历顺序**不等于**业务顺序。

- **串行推进**：检查 `context.Segments` 中是否存在 `other.Sink == this && other.SourceOrder < unit.SourceOrder && context.IsPending(other)`；若存在，当前单元暂缓推进（例如隐藏未到来的字符）。
- **并行推进**：各段独立依据自身状态或 `context.ElapsedTime` 计算进度。
- **方法标记等待**：在业务进度到达时调用 `segment.TryInvoke()`。该方法至多执行一次（调用前已清空委托，重入安全）。等待条件满足后再调用 `context.TryComplete(segment)`。

以下示例演示了按 `SourceOrder` 串行等待并利用共享时钟停顿的方法段（更多实战写法见 [TyperSink](../Samples~/Effects%20Demo/Sinks/TyperSink.cs) 与 [RevealSink](../Samples~/Effects%20Demo/Sinks/RevealSink.cs)）：

```csharp
using TextPipeline;
using TextPipeline.Postprocess;

[Markup("timer")]
public sealed class TimerSink : TextSink
{
    private float _duration;
    private float _until;

    [MarkupMethod("wait")]
    public void Wait([MarkupParam("seconds", MarkupDataType.Float)] float seconds)
        => _duration = seconds;

    public override void Execute(MethodSegment marker, ExecutionContext context)
    {
        foreach (var prior in context.Segments)
            if (prior.Sink == this && prior.SourceOrder < marker.SourceOrder && context.IsPending(prior))
                return;

        if (marker.TryInvoke())
            _until = context.ElapsedTime + _duration;

        if (context.ElapsedTime >= _until)
            context.TryComplete(marker);
    }
}
```

## 5. 中断与释放契约

- `Interrupt(unit, context, reason)` 仅对**仍处于 Pending 状态**的单元调用；`reason` 分为：
  - `InterruptReason.Skip`：跳过动画。此时 `context.ActiveUnit` 指向当前单元，允许写入终态并调用 `context.Freeze(...)`（如 `ProbeSink` 在 Skip 时固化最终颜色）。
  - `InterruptReason.Replace` / `Disable` / `Destroy`：终止本轮业务。此时调用 `context.Freeze(...)` 会抛出 `InvalidOperationException`。
- `Dispose()` 在释放执行计划时对每个实例**恰好调用一次**，适合集中清理外部订阅或原生资源。
- 销毁处于启用状态的宿主时，Unity 会先触发 `OnDisable` 再触发 `OnDestroy`；宿主已在 `OnDisable` 中释放执行计划，因此已收到 `Disable` 的单元不会再收到 `Destroy`。**不要**把必需的清理逻辑只写在 `InterruptReason.Destroy` 分支中。
- 实例键为 `(SinkType, scope, mode)`，无论是默认 `scope = 0` 还是非零 `scope`，都仅在当前这一次文本构建内复用；调用 `Refresh()` 或换文后都会重建实例。
