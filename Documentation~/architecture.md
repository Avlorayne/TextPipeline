# 架构与运行时原理

本文面向希望深入理解 **Text Pipeline** 设计取舍、扩展核心或排查底层问题的开发者，说明其模块边界、正式布局绑定契约、解析器架构、委托注册表、实例隔离机制以及当前已知行为边界。

关于标记语言的正式语法与约束规则，请直接参阅 [language-design/](language-design/Lexical%20Structure.md)。

## 1. 设计动机

- **预处理 vs 后处理**：**预处理（Preprocess）** 发生在文本内容定稿之前，负责本地化、变量替换、简写展开等纯字符串操作；**后处理（Postprocess）** 发生在内容确定之后，操作 TextMeshPro 排版生成的字符与网格（位移、颜色、显隐、时序动画等）。
- **为什么使用类 HTML 标记语言**：让策划可以在同一段对白内精确指定局部范围、参数覆盖、嵌套与一次性指令（例如打字中途停顿），无需为每句话拆成多个 GameObject 或堆叠大量 MonoBehaviour。
- **为什么绑定 `TMP_TextInfo` 而非字符串索引**：TMP 富文本（`<b>`、`<color>`、`<sprite>`）、空白与换行会导致**原始字符串下标**与 **`characterInfo` 下标**不一致。所有效果范围必须建立在 TMP 真实排版输出的字符序列之上。

## 2. 程序集与分层结构

| 程序集（`.asmdef`） | 平台 | 职责与核心文件 |
| --- | --- | --- |
| `TextPipeline` | 全平台 | 宿主接口与双组件（`ITextPipeline`、`TextPipeline`、`TextPipelineUGUI`、`TextPipelinePostprocessor`）、配置（`TextPipelineSettings`）、特性契约（`Attributes/`）、解析树与正式布局绑定（`AnalyseTree/`）、注册与注入（`Registry/`）、实例化与调度（`Build&Execute/`） |
| `TextPipeline.Editor` | 仅 Editor | 编辑态工具：`TextPipelineProjectSettings`、`TextPipelineSettingsBaker`、`TextPipelineSettingsProvider`、`TextPipelineSettingsEditor`、`TextPipelineRuntimeSettingsEditor`、`TextPipelineUGUIEditor`、`ReadOnlyDrawer` |
| `TextPipeline.Editor.Tests` | 仅 Editor（`UNITY_INCLUDE_TESTS`） | 解析器、注册表、性能/GC、建树、调度、配置烘焙、UGUI 入口与消费方契约测试 |
| `TextPipeline.Runtime.Tests` | 全平台（`UNITY_INCLUDE_TESTS`） | 两种宿主组件的协程生命周期与取消验证 |

外部依赖关系：

```mermaid
flowchart LR
    TP["TextPipeline (Runtime)"] --> TMP["com.unity.textmeshpro"]
    TP --> SP["com.dotline.superpower (Superpower.dll)"]
    TPE["TextPipeline.Editor"] --> TP
    TPE --> TMP
    TPE --> TMPE["Unity.TextMeshPro.Editor"]
```

## 3. 端到端执行流水线

```mermaid
sequenceDiagram
    participant Caller as 调用方 / TMP.text
    participant Host as TextPipeline / TextPipelineUGUI
    participant Src as ITextSource[] (Source Sequence)
    participant TMP as TMP_Text
    participant Parser as TextInfoMarkupParser
    participant Builder as InstanceTreeBuilder
    participant Exec as PostProcessorExecute
    participant Sink as ITextSink / ITextSinkCoroutine

    Caller->>Host: SetOriginalText(input, pre, post)
    Host->>Host: 停止旧 Sink 协程
    opt withPreProcessing
        Host->>Src: 按 Source Sequence 顺序 PreProcess
        Src-->>Host: authoringText
    end
    opt withPostProcessing
        Host->>TMP: UGUI ParseInputText() 或兼容路径 ForceMeshUpdate()
        Host->>Parser: Analyse(authoringText, 输入字符数组及有效数量)
        Parser-->>Host: MarkupParsePlan (FormalisedText)
        Host->>TMP: text = FormalisedText & ForceMeshUpdate()
        Host->>Parser: BindGenerated(label) 或 Bind(textMesh.textInfo)
        Parser-->>Host: BoundDocument (按需提供 TextInfoRange)
        Host->>Builder: Build(document) → InstanceTree (本次实例和路由)
        Host->>Host: SortSinks() (按 Sink Sequence 校验并排序)
        Host->>Sink: 统一回填全部 sink.TextPipeline = host
        loop 按排序后顺序遍历每个 sink
            Host->>Exec: Execute(sink, tree)
            Exec->>Sink: 同步 PostProcess 或 StartSinkCoroutine
        end
        Host->>TMP: UpdateVertexData(All)
    end
```

关键源码位于 `TextPipelinePostprocessor.Process`：两种宿主组件共享完全一致的解析、实例化、排序与执行核心。

## 4. 双路径解析与正式布局绑定

原文 UTF-16 坐标用于切片，输入字符序号用于语法定位，剔除后的逻辑范围经绑定映射到正式字符序号。两条数据路径共享同一份剔除表。

1. `TextPipelineUGUI` 调用 TMP 的 `ParseInputText()` 解释自身富文本，以 `m_totalCharacterCount` 为准。外挂式宿主、TMP 自定义预处理器及 Linked 模式保留首轮 `ForceMeshUpdate()`。两种入口都只运行一次语法解析。
2. `SemanticAnalyzer` 按完整标签名确定归属。已注册标记均进入 `RemovedSpans`，只有通过契约校验的节点才有绑定。未注册标记保留，内部继续解析。
3. 字符流路径跳过实际剔除区间，推算正式范围和预期字符指纹。原文路径用同一组区间和首轮 `index`、`stringLength` 生成 `FormalisedText`。每个标记内部必须连续，标记之间允许 TMP 富文本。越界、重叠、逆序或跨越富文本间隙均抛出 `ArgumentException`。
4. 宿主用 `ForceMeshUpdate()` 生成正式布局。完整首轮路径按数量与五字段严格绑定。轻量路径校验正式文本、预期 UTF-16 坐标、元素类型、长度、字符和 Sprite 身份，只允许[已验证的布局变化](refactor-plan/syntax-refactor-plan.md)。失败时停止构建，成功时由 `BoundDocument` 返回正式范围。发生截断时仅执行已校验的正文前缀，自动省略号与终止符不参与效果。

例如仅注册 wave 时，`<b>A</b><wave>B</wave>` 生成 `<b>A</b>B`，正式字符为 AB，Wave 对应 `[1,2)`。换文前只保留计划所需的数据，无需手工构造临时 `TMP_TextInfo`。

## 5. 解析器与语法树结构

`MarkupGrammar` 使用 Superpower 组合子。每个候选只匹配一次标签名，失败恢复复用该结果。起始标签和单标记共享 `: name` 前缀，后续的 `=` 引入属性。`SyntaxParser` 负责扫描、引号感知恢复与同名栈式配对。每个文法成立的块都入栈。每棵树有独立的 `NodeId` 序列和只读父子关系。

| 节点 | 输入区间及数据 |
| --- | --- |
| `RootNode` | 完整输入、有序子节点 |
| `BlockNode` | 正文区间、起止标记区间、标签名、原始 scope 和有序属性 |
| `SingleMarkerNode` | 整个单标记、方法名、参数形式与字面量 |
| `ContentNode` | 普通正文区间 |

`SyntaxTree.Diagnostics` 提供原始诊断。`SemanticModel.Diagnostics` 按归属过滤并合并契约诊断。两者都使用输入坐标。分析结果由调用方按需使用。Editor 测试通过夹具创建独立 TMP 组件，首轮排版后将原文与 `textInfo` 交给 `TextInfoMarkupParser.Analyse`。使用独立字符串时，调用 `SyntaxParser.Parse`、`SemanticAnalyzer.Analyse` 和 `SemanticModel.GetText()` 即可查看保留字符。

`SemanticModel.GetSpan(node)` 提供正式范围。绑定与实例分配均不修改语法树。`BoundDocument.GetRange(node)` 的有效期受 TMP 当前排版限制。

## 6. 注册层：反射发现、表达式树编译、委托调用

`MarkupRegistry` 的真实性能模型是：**注册期一次性反射 + 表达式树编译，运行期字典查表 + 已编译委托调用**——不能将其表述为“全系统无反射”或“全路径零 GC”。

默认在以下时机自动扫描 `Assembly-CSharp` 与 `TextPipeline` 运行时程序集：
- 运行时：`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]`
- 编辑态：`TextPipelineUGUIEditor` 的 `[InitializeOnLoadMethod]`（仅当 `!Application.isPlaying`）

内部维护以下核心缓存表：

| 缓存内容 | 字典键 | 缓存类型 |
| --- | --- | --- |
| 标签映射 | `string`（标签名） | `Type`（Sink 类型） |
| 属性名列表 | `Type` | `string[]` |
| 属性契约 | `(Type, string)` | `MarkupPropertyAttribute` |
| 类型化属性读取 | `(Type, string)` | 4 张分表：`Func<ITextSinkBase, float/int/string/bool>` |
| 类型化属性写入 | `(Type, string)` | 4 张分表：`Action<ITextSinkBase, float/int/string/bool>` |
| 方法委托 | `(Type, string)` | `Func<ITextSinkBase, object[], object>`（`void` 统一返回 `null`） |
| 方法参数元数据 | `(Type, string)` | `RegisteredParameter[]`（含 `Name`、`Attribute`、`DefaultValue`） |

**内存与分配特点**（实测见 [benchmarks.md](benchmarks.md)）：
- 属性写入走类型化 `Action<ITextSinkBase, T>`。公开方法 `Set(instance, name, object)` 复用预装箱对象时未测得逐次分配，直接传入未装箱值类型会在调用侧装箱。
- 公开方法 `Get(instance, name)` 返回 `object`，读取值类型（`float`/`int`/`bool`）仍会装箱。
- 位置参数 `Invoke(instance, method, object[])` 复用参数数组时未测得逐次分配。`MarkupInject` 使用的具名参数重载 `Invoke(instance, method, KeyValuePair<string, object>[])` 每次会在内部 `.Select(...).ToArray()` 分配新数组。
- 注册表重建会在启动/注册阶段产生表达式树编译开销，应与热路径分开评估。

## 7. 实例生命周期、`SignPost` 与属性隔离

### 7.1 实例生命周期与本次执行集合

`InstanceTreeBuilder.Build(document)` 只处理有有效绑定的节点。默认作用域按标签名跨文本复用，非零作用域按标签名和 scope 在单次构建内共享。当前文档未用到的默认实例不参与排序与执行。宿主按 Sink Sequence 校验并排序，再为每个实例设置宿主引用。

### 7.2 `SignPost` 剪枝与步骤收集

构建器按节点顺序分配实例，逆序汇总每个块的路由，保持同级节点顺序。`InstanceTree.GetProcessor(node)` 查询自身实例，`GetSignPost(block)` 查询该块及后代涉及的实例。

`PostProcessorExecute.Execute` 按 Sink 读取属性快照并遍历树。进入本实例的块时复制字典，应用语义层已转换的属性。其余块在当前效果生效或子树涉及该实例时继续遍历。未注册或无效块不修改继承状态。普通正文、放行单标记和子区间之间保留的字符按顺序生成 `TextSegment`。有效单标记使用已绑定的强类型实参，即使位于块外也能执行。最终同步与协程 Sink 均接收扁平的 `TextSegment[]`。

### 7.3 `ScopedSegmentEnumerator` 隔离机制

`TextSegment` 的构造函数属于构建层产物封装，而 `DoEffect` 与嵌套的 `ScopedSegmentEnumerator` 承担运行时属性作用域隔离（注意 `CoroutineType` 参数当前未被读取，见第 8 节第 3 条）：

- **同步 `DoEffect`**：在 `try/finally` 内保存宿主当前快照 → 注入本段属性 → 若 `_range.CharacterCount != 0` 执行 `process(_range)`，否则若 `_method != null` 调用 `MethodInjectWithInvoke` → 恢复宿主快照。
- **协程 `DoEffect`**：返回一个实现了 `IEnumerator, IDisposable` 的 `ScopedSegmentEnumerator`：
  - 内部维护 `Stack<IEnumerator>`，手动压栈推进所有嵌套 `IEnumerator`，保证 `process(_range)` 与协程 `[MarkupMethod]` 的每一步都运行在同一属性作用域（`ExecuteCoroutineBody` 依次检查 `_range.CharacterCount != 0` 与 `_method != null`，因两种构造函数互斥，行为与同步版一致）。
  - 每次 `MoveNext()` 前保存外部快照并注入 `_segmentProperties`；在 `finally` 中先无条件调用 `MarkupInject.GetSinkSnapshot(_sink)` 回存 `_segmentProperties`（**回调内修改的属性归该段私有**，也会在每次 `MoveNext()` 产生一次字典与值类型装箱分配），再恢复外部快照。
  - 发生异常、自然结束或外部 `Dispose()` 时，按栈序清理全部 `IDisposable` 迭代器并聚合异常（`AggregateException`）。

## 8. 当前边界与已知行为

以下行为均经当前 **1.1.1** 源码核实，在规划业务方案或升级包时需特别留意：

1. **隐式包依赖**：`package.json` 尚未声明 `com.dotline.superpower`，需由宿主工程显式配置 OpenUPM 与依赖。
2. **转义未执行反转义**：`&<`、`&>`、`&&` 在 `SyntaxParser.ParseDocument` 中仅跳过诊断，未从 `FormalisedText` 中移除 `&`。
3. **`CoroutineType` 未使用**：`TextSegment.DoEffect` 的 `coroutineType` 参数当前无效果，并行调度需由 Sink 自行驱动 `IEnumerator[]`。
4. **`allowDefault = false` 严格禁止继承/默认值**：无论外层是否有非默认值，当前标签省略或显式写类型默认值均在解析期报错。
5. **`TextPipeline.SetOriginalText` 返回值与事件**：返回值是预处理后的作者文本（非最终显示文本）；`TextPipeline.OnOriginalTextChange` 在当前实现中仅被未调用的 `OriginalText` `private set` 引用，`SetOriginalText` / `Refresh` 并不会触发它（`TextPipelineUGUI` 正常触发）。
6. **`TextPipeline.StartSinkCoroutine` 缺少编辑态保护**：不同于 `TextPipelineUGUI`，独立 `TextPipeline` 未检查 `Application.IsPlaying(this)`。
7. **`TextPipeline` 的 `PreProcess` 未判空**：`Source.PreProcess` 返回 `null` 时 `TextPipeline` 不会转为空串（`TextPipelineUGUI` 会 `?? string.Empty`）。
8. **排版有效期**：同一组件再次排版可能复用字符数组，旧 `BoundDocument` 的范围不能跨刷新使用。
9. **`TypeFinder` 缓存键不含 `assemblies`**：直接调用 `TypeFinder.FindDerivedTypes` 时，若以相同 `TBase` + namespace 传入不同程序集数组，会命中同一缓存键。
10. **示例无多效果协同层**：持续效果各持一份网格快照，同一 TMP 上叠加多个顶点/颜色动画需业务侧自行协调。
