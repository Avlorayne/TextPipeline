# 自定义扩展开发指南

本指南说明如何编写高质量的 `ITextSource` 预处理器、同步 `ITextSink`、跨帧 `ITextSinkCoroutine`，以及如何正确使用特性契约、`TextSegment.DoEffect`、`TextInfoRange` 与 TMP 网格快照。

## 1. 选择扩展接口

| 接口 | 用途 | 生命周期 / 实例规则 |
| --- | --- | --- |
| `ITextSource` | 在解析前变换文本（变量替换、本地化、简写展开） | 通常为 `MonoBehaviour`，挂在管线宿主自身或子层级，首次扫描缓存 |
| `ITextSink` | 一次性同步后处理（静帧着色、缩放、事件触发、日志审计） | 普通 C# 类，**无参构造**；禁止依赖 GameObject 挂载 |
| `ITextSinkCoroutine` | 跨帧协程后处理（打字机、波浪、抖动、渐显动画） | 普通 C# 类，**无参构造**；由宿主启动协程并在重建/禁用时停止 |

> 所有 Source 与 Sink 的宿主属性类型统一为 `ITextPipeline`（而不是具体的 `TextPipeline` 类），以便同时兼容 `TextPipeline` 与 `TextPipelineUGUI` 两种入口。

## 2. 特性契约规则

### 2.1 `[Markup("name")]`

标注在实现了 `ITextSinkBase` 的**非抽象、非泛型定义类**上：

- 支持 `AllowMultiple = true`：同一个 Sink 类可以绑定多个标签别名。
- 不同 Sink 类之间不允许重名；名称必须满足标识符规则（ASCII 小写字母开头，后续为小写字母、数字、`_` 或 `-`）。
- 类必须具备无参构造函数（`InstanceTreeBuilder` 通过 `Activator.CreateInstance(type)` 实例化）。
- 违规时 `MarkupRegistry` 会记录 `Debug.LogError` 并忽略该注册项。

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

- 返回类型仅允许 `void` 或可赋值给 `IEnumerator` 的类型。
- 禁止泛型方法，禁止 `out` 或 `ref` 参数。
- `[MarkupParam]` 参数名在方法内唯一、符合标识符规则，且 `MarkupDataType` 与 C# 参数类型严格一致。
- **未标注 `[MarkupParam]` 的 C# 参数**：允许存在（会接收其 C# 默认参数值或 `default(T)`），但不可在标记文本中传参。
- **单值形式 `<tag : method(val)>` 生效条件**：方法总参数数**必须恰好为 1** 且该唯一参数标注了 `[MarkupParam]`（`MarkupRegistry.GetSingleParameterName` 规则）。
- 具名调用未传入的标注参数取 C# 默认值（无默认值时取类型默认值）。

## 3. 理解 `TextSegment.DoEffect` 与调度机制

在 `PostProcess(TextSegment[] segments)` 中，每个 `TextSegment` 保存了：

- `_properties`：该段所处的完整有效属性字典快照（已按外层继承与当前块覆盖计算完毕）。
- `_range`（正文段）**或** `_method` + `_arguments`（单标记段）。

> **重要警告**：`TextSegment.DoEffect` 协程重载上的 `CoroutineType coroutineType = CoroutineType.Serial` 参数在 **1.1.1 版本中未被实现读取**。传 `CoroutineType.Parallel` **不会**让多段并行执行！串行还是交错并行完全取决于你自己在 `PostProcess` 中如何驱动返回的 `IEnumerator`。

### 3.1 同步 Sink：`ITextSink`

同步调用会在 `try/finally` 内自动完成「保存当前属性 → 注入该段属性 → 执行正文或单标记 → 恢复原属性」：

```csharp
using TextPipeline;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

[Markup("tint")]
public sealed class TintSink : ITextSink
{
    [MarkupProperty("strength", MarkupDataType.Float)]
    public float Strength { get; set; } = 1f;

    public ITextPipeline TextPipeline { get; set; }

    [MarkupMethod("log")]
    public void Log([MarkupParam("msg", MarkupDataType.String)] string message = "ping")
    {
        Debug.Log($"[tint] {message} (strength={Strength})");
    }

    public void PostProcess(TextSegment[] segments)
    {
        var mesh = TextPipeline.textMesh;
        foreach (var segment in segments)
        {
            segment.DoEffect(this, range =>
            {
                var c = Color.Lerp(Color.white, new Color(1f, 0.8f, 0.2f), Mathf.Clamp01(Strength));
                var color32 = (Color32)c;
                foreach (ref var ch in range)
                {
                    if (!ch.isVisible) continue;
                    var colors = mesh.textInfo.meshInfo[ch.materialReferenceIndex].colors32;
                    for (var corner = 0; corner < 4; corner++)
                    {
                        color32.a = colors[ch.vertexIndex + corner].a;
                        colors[ch.vertexIndex + corner] = color32;
                    }
                }
            });
        }
        mesh.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
    }
}
```

### 3.2 协程 Sink 模式 A：串行调度

逐段 `yield return segment.DoEffect(...)`，前一段（或前一个协程单标记）完全结束才会进入下一段。适合打字机、顺序淡入等效果（示例参考 `TyperSink` 与 `SerialRevealSink`）：

```csharp
public IEnumerator PostProcess(TextSegment[] segments)
{
    foreach (var segment in segments)
        yield return segment.DoEffect(this, ProcessRange);
}
```

### 3.3 协程 Sink 模式 B：交错并行调度

手工持有每个段返回的 `IEnumerator`，每帧逐个调用 `MoveNext()` 并在 `finally` 中 `Dispose()`。由于 `ScopedSegmentEnumerator` 每次 `MoveNext()` 前注入该段快照、结束后保存段内改动并恢复宿主旧快照，各段之间**不会相互污染属性**（示例参考 `ParallelRevealSink`）：

```csharp
public IEnumerator PostProcess(TextSegment[] segments)
{
    var runs = new IEnumerator[segments.Length];
    for (var i = 0; i < segments.Length; i++)
        runs[i] = segments[i].DoEffect(this, ProcessRange);

    try
    {
        var active = runs.Length;
        while (active > 0)
        {
            for (var i = 0; i < runs.Length; i++)
            {
                if (runs[i] == null) continue;
                if (runs[i].MoveNext()) continue;
                (runs[i] as System.IDisposable)?.Dispose();
                runs[i] = null;
                active--;
            }

            TextPipeline.textMesh.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
            if (active > 0)
                yield return null;
        }
    }
    finally
    {
        foreach (var run in runs)
            (run as System.IDisposable)?.Dispose();
    }
}
```

> **嵌套迭代器注意**：在 `ProcessRange` 或协程 `[MarkupMethod]` 内 `yield return` 的子 `IEnumerator`（例如 `WaitForSeconds` 或辅助协程）会由 `ScopedSegmentEnumerator` 自动压栈推进，并同样处于该段的属性作用域中；如果在协程体中修改了标注属性，修改仅保留给**该 `TextSegment` 自己**，不会泄漏到兄弟段或宿主默认属性。

> **空 `segments` 防护**。有效空块仍可能生成空数组。持续循环协程可以在开头检查 `if (segments.Length == 0) yield break;`。本次文档未使用的默认实例只缓存，不执行。

## 4. `TextInfoRange` 高效安全遍历

`TextInfoRange` 是指向正式 `TMP_TextInfo.characterInfo[StartIndex..EndIndex)` 的零复制 `readonly struct` 视图。

- **无分配值遍历**：`foreach (var ch in range)` 直接使用结构体枚举器，不装箱、不分配数组（按值拷贝 `TMP_CharacterInfo`）。
- **无分配原地修改**：`foreach (ref var ch in range)` 直接返回引用，可修改 `characterInfo` 字段。
- **下标随机访问**：`range.CharacterAt(i)` 返回 `ref TMP_CharacterInfo`（带越界检查，`0 <= i < range.CharacterCount`）。

操作 TMP 网格时的必备防护：

1. 总是先检查 `if (!character.isVisible) continue;`（空格、换行、零宽字符的顶点索引无效或与其他字符重叠）。
2. 通过 `meshInfo[character.materialReferenceIndex]` 取 `vertices` 或 `colors32`，再偏移 `character.vertexIndex + corner`（`corner` 为 `0..3`），以正确支持多材质 / Fallback 字体 / Sprite。
3. 只上传实际改动的数据标志：`TMP_VertexDataUpdateFlags.Vertices`、`Colors32`，不要无差别每帧上传 `All`。
4. 修改顶点透明度时注意保留 RGB，修改着色时注意保留原有 Alpha（避免破坏 `typer`/`serial` 的显隐）。

## 5. 持续动画与网格快照模式

对于每帧叠加位移或色相的持续效果（如 `WaveSink`、`ShakeSink`、`RainbowSink`）：

- 在 `PostProcess` 开头调用 `text.textInfo.CopyMeshInfoVertexData()` 保存一次基准网格快照。
- 每帧先 `Array.Copy` 把基准数组拷贝回 `text.textInfo.meshInfo[m]`，再跑各段 `DoEffect` 累加偏移，最后一次性调用 `UpdateVertexData(...)`。
- 如果不还原基准而直接 `+= offset`，字符会在数帧内飞出屏幕。

```csharp
[Markup("wave-simple")]
public sealed class SimpleWaveSink : ITextSinkCoroutine
{
    [MarkupProperty("amplitude", MarkupDataType.Float)]
    public float Amplitude { get; set; } = 6f;

    [MarkupProperty("speed", MarkupDataType.Float)]
    public float Speed { get; set; } = 4f;

    public ITextPipeline TextPipeline { get; set; }
    private TMP_MeshInfo[] _baseline;

    public IEnumerator PostProcess(TextSegment[] segments)
    {
        if (segments.Length == 0) yield break;

        var text = TextPipeline.textMesh;
        _baseline = text.textInfo.CopyMeshInfoVertexData();
        while (true)
        {
            for (var m = 0; m < _baseline.Length; m++)
                Array.Copy(_baseline[m].vertices, text.textInfo.meshInfo[m].vertices, _baseline[m].vertices.Length);

            foreach (var segment in segments)
                segment.DoEffect(this, Apply);

            text.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
            yield return null;
        }
    }

    private void Apply(TextInfoRange range)
    {
        var time = Time.time * Speed;
        for (var i = 0; i < range.CharacterCount; i++)
        {
            var ch = range.CharacterAt(i);
            if (!ch.isVisible) continue;
            var offset = Vector3.up * (Mathf.Sin(time + i * 0.45f) * Amplitude);
            var verts = TextPipeline.textMesh.textInfo.meshInfo[ch.materialReferenceIndex].vertices;
            for (var corner = 0; corner < 4; corner++)
                verts[ch.vertexIndex + corner] += offset;
        }
    }
}
```

> **多效果叠加同一网格**：若同时存在 `wave` 与 `shake` 作用于同一个 TMP 对象，若两者各自在每帧用自己的 `_baseline` 覆写 `meshInfo.vertices`，后者会抹掉前者位移。需要叠加时，应由项目侧设计统一的网格缓存与提交层（例如先还原基准、多个效果只写入增量、帧末统一提交 `UpdateVertexData`）。

## 6. 协程单标记范例

下面展示如何在打字机等顺序流中支持等待指令：

```csharp
[MarkupMethod("pause")]
public IEnumerator Pause([MarkupParam("seconds", MarkupDataType.Float, allowDefault: false)] float seconds)
{
    yield return new WaitForSeconds(Mathf.Max(0f, seconds));
}
```

当文本中出现 `<typer : pause(0.4)>` 时，`PostProcessorExecute` 会将其编译成一个 `TextSegment`；在 `foreach (var seg in segments) yield return seg.DoEffect(...)` 中，`ExecuteCoroutineBody` 会调用该方法并将返回的 `IEnumerator` 交由 `ScopedSegmentEnumerator` 推进等待。

## 7. 有状态 Sink 的复用注意事项

- `scope = 0` 实例在同一宿主组件上会**跨文本复用**（如 `LifetimeSink` 的 `_age` 持续累计）；如果需要每次设置新文本时重置的局部变量，请在 `PostProcess` 开头重置它们。
- 避免将单次文本的临时 `TMP_MeshInfo[]` 快照与跨文本持久统计混为一谈；在 `PostProcess` 中重新采集 `_baseline`，防止旧文本长度的网格数组越界。
- 若协程持有外部订阅或状态标记，务必使用 `try { ... } finally { ... }` 清理，因为宿主在禁用或替换文本时会直接 `StopCoroutine` 终止迭代器。

## 8. 开发自检清单

- [ ] Sink 类为非抽象非泛型、实现 `ITextSink` 或 `ITextSinkCoroutine`，具备无参构造函数，宿主属性类型为 `ITextPipeline`。
- [ ] 所有 `[Markup]`、`[MarkupProperty]`、`[MarkupMethod]`、`[MarkupParam]` 名称均为小写字母开头的合法标识符。
- [ ] 属性可读可写、非索引，类型与 `MarkupDataType` 严格对应。
- [ ] 单值调用方法总参数数为 1 且已标注 `[MarkupParam]`；无 `out` / `ref` 或泛型参数。
- [ ] 若需要并行段调度，已手工驱动 `IEnumerator[]` 并确保 `Dispose()`，没有误依赖 `CoroutineType.Parallel`。
- [ ] 访问 TMP 顶点/颜色前已判断 `isVisible`，并使用 `materialReferenceIndex` + `vertexIndex`。
- [ ] 持续动画已处理 `segments.Length == 0`、基准还原及 `try/finally` 清理。
- [ ] 已在 **Edit > Project Settings > Text Pipeline** 添加顺序；若位于自定义 `.asmdef`，已注册对应程序集。
