# 公开 API 速查

本文档列出 `com.dotline.textpipeline` **2.1.0** 的全部公开类型、成员与关键契约。行为细节见 [项目集成与配置指南](integration-guide.md)、[自定义扩展开发指南](custom-extensions.md) 与 [架构与运行时原理](architecture.md)。

---

## 命名空间：`TextPipeline`

### 宿主与扩展接口

#### `ITextPipeline`

由 `TextPipeline` 与 `TextPipelineUGUI` 共同实现的管线宿主接口：

| 成员 | 说明 |
| --- | --- |
| `TMP_Text textMesh { get; }` | 目标 TMP 组件（`TextPipelineUGUI` 返回 `this`） |
| `string OriginalText { get; }` | 保存的文本母本 |
| `string SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true)` | 提交新母本并按开关执行预处理/后处理；宿主已销毁时抛出 `ObjectDisposedException` 且母本不变 |
| `void SetOriginalTextSimply(string text)` | 等价于 `SetOriginalText(text)` |
| `void Refresh()` | 从当前 `OriginalText` 重新运行完整管线 |
| `float PlaybackSpeed { get; set; }` | 动画播放倍率，默认为 `1`。设为 `0` 时动画时间停止推进；负数、`NaN` 或无穷大抛出 `ArgumentOutOfRangeException` |
| `bool UseDynamicScaling { get; set; }` | 是否按每个字符的实际字号与参考字号的比例缩放效果位移（默认 `false`） |
| `float ReferenceFontSize { get; set; }` | 动态缩放参考字号（默认 `40`）；此字号下保持原始位移；非正数、`NaN` 或无穷大抛出 `ArgumentOutOfRangeException` |
| `void StopEffects()` | 中断当前计划（`InterruptReason.Replace`），保留当前显示并取消待写入换文 |
| `void SkipEffects()` | 通知当前入场或退场阶段的未完成单元呈现终态（`InterruptReason.Skip`）。`Persistence` 继续播放。 |
| `bool Redraw()` | 重新上传仍有效的当前网格；无有效计划、布局已失效或执行器忙碌时返回 `false`，不推进时钟或重放方法 |

#### `ITextSource`

```csharp
public interface ITextSource
{
    ITextPipeline TextPipeline { set; }
    string PreProcess(string text);
}
```

挂载在宿主自身或子对象上（含未激活物体），并加入 **Project Settings > Text Pipeline > Source Sequence**。

#### `ITextSink`

```csharp
public interface ITextSink : IDisposable
{
    void Execute(TextSegment segment, ExecutionContext context);
    void Execute(MethodSegment segment, ExecutionContext context);
    void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason);
}
```

每种 `(具体 Sink 类型, scope, mode)` 在单轮文本构建内唯一创建并复用一个实例；每帧先恢复基线，再按 `Persistence` → `Appearance` → `Disappearance` 依次驱动，最后统一提交网格。

#### `TextSink`（抽象基类）

实现 `ITextSink` 的可选便利基类：

- `Execute(TextSegment, ExecutionContext)`：默认立即调用 `context.TryComplete(segment)`。
- `Execute(MethodSegment, ExecutionContext)`：默认调用 `segment.TryInvoke()` 后立即调用 `context.TryComplete(segment)`。
- `Interrupt(...)` 与 `Dispose()`：默认空实现。

### 宿主组件

#### `TextPipeline : MonoBehaviour, ITextPipeline`

- 字段：
  - `public bool processTextOnEnable = true;`
  - `public TMP_Text textMesh;`
  - `public Action<string> OnOriginalTextChange;`（注意：当前 `SetOriginalText` / `Refresh` 不会触发此委托）
- 属性：`public string OriginalText { get; private set; }`、`public float PlaybackSpeed { get; set; }`、`public bool UseDynamicScaling { get; set; }`、`public float ReferenceFontSize { get; set; }`
- 方法：`SetOriginalTextSimply(string text)`、`SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true)`（返回预处理后的作者文本）、`Refresh()`、`StopEffects()`、`SkipEffects()`、`Redraw()`。

#### `TextPipelineUGUI : TextMeshProUGUI, ITextPipeline`

- 菜单特性：`[AddComponentMenu("UI/Text Pipeline (TMP)")]`
- 字段：
  - `public bool processTextOnEnable = true;`
  - `public Action<string> OnOriginalTextChange;`（母本发生实际变化时触发）
- 属性：
  - `public string OriginalText { get; }`
  - `public TMP_Text textMesh { get; }`
  - `public float PlaybackSpeed { get; set; }`
  - `public bool UseDynamicScaling { get; set; }`
  - `public float ReferenceFontSize { get; set; }`
  - `public override string text { get; set; }`（getter 返回显示文本，setter 转发至 `SetOriginalText(value)`）
- 方法：`SetOriginalTextSimply(string input)`、`SetOriginalText(string input, bool withPreProcessing = true, bool withPostProcessing = true)`（挂起返回归一化后的 `input`，否则返回 `_textCache`；`null` 归一化为 `string.Empty`）、`Refresh()`、`StopEffects()`、`SkipEffects()`、`Redraw()`。
- **旁路提示**：TMP 原生 `SetText(...)` / `SetCharArray(...)` 不经过 `text` setter，不会触发管线。

### 配置与反射辅助

#### `TextPipelineSettings : ScriptableObject`

- 常量：`public const string ResourceName = "Text TextPipeline Settings";`
- 属性：`public static TextPipelineSettings Instance { get; }`（从 `Resources.Load` 加载；缺失时临时创建内存实例；禁用 Domain Reload 时在 `SubsystemRegistration` 重置）
- 属性：`public Dictionary<Type, int> TextSources { get; }`（键为 Source 类型，值为执行顺序索引）

#### `TypeFinder`（静态类）

- `IReadOnlyList<Type> FindDerivedTypes<TBase>(string targetNamespace = null, bool includeSubNamespaces = false, params Assembly[] assemblies)`（注意：内部缓存键不包含 `assemblies` 参数）
- `void ClearCache()`

### 特性与枚举

| 类型 | 用途与构造函数 |
| --- | --- |
| `MarkupAttribute` | 类特性（`AllowMultiple = true, Inherited = false`）。`public ExecutionMode DefaultMode { get; }`；`new MarkupAttribute(string name)` 默认采用 `Persistence`，`new MarkupAttribute(string name, ExecutionMode defaultMode)` 可为该别名指定默认阶段。 |
| `MarkupPropertyAttribute` | 属性特性（`AllowMultiple = false, Inherited = false`）：`new MarkupPropertyAttribute(string name, MarkupDataType dataType, bool allowDefault = true)` |
| `MarkupMethodAttribute` | 方法特性（`AllowMultiple = false, Inherited = false`）：`new MarkupMethodAttribute(string name)` |
| `MarkupParamAttribute` | 参数特性（`AllowMultiple = false, Inherited = false`）：`new MarkupParamAttribute(string name, MarkupDataType type, bool allowDefault = true)` |
| `MarkupDataType` | 枚举：`String`、`Float`、`Int`、`Boolean` |
| `InspectorReadOnlyAttribute` | 字段特性（继承 `PropertyAttribute`），配合 `ReadOnlyDrawer` 在 Inspector 只读绘制 |

---

## 命名空间：`TextPipeline.Postprocess`

### 解析与绑定入口

> **2.0.0 变更**：旧版 `TextInfoMarkupParser.Parse(...)` 与 `Parser` 入口已移除。独立字符串分析可按如下方式调用：

```csharp
var tree = SyntaxParser.Parse(input);
var model = SemanticAnalyzer.Analyse(tree);
string retained = model.GetText();
var diagnostics = model.Diagnostics;
```

| 入口 | 返回与说明 |
| --- | --- |
| `SyntaxParser.Parse(string characterStream)` | 返回只读 `SyntaxTree`（含 `Input`、`Root`、`Nodes`、`Candidates`、`Diagnostics`），可通过 `tree.GetText(InputSpan)` 切片原文 |
| `SemanticAnalyzer.Analyse(SyntaxTree tree)` | 返回 `SemanticModel`（含 `Tree`、`RemovedSpans`、`Diagnostics`、`CharacterCount`）；通过 `GetSpan(node)` 获取 `FormalSpan`，`GetBinding(node)` 获取 `MarkupBinding`（未绑定返回 `null`） |
| `TextInfoMarkupParser.Analyse(string source, TMP_TextInfo authoringTextInfo)` | 从已有 TMP 排版结果生成 `MarkupParsePlan`（含 `Root`、`Model`、`FormalisedText`）；映射不连续或越界时抛出 `ArgumentException` |
| `MarkupParsePlan.Bind(TMP_TextInfo formalTextInfo)` | 严格校验正式字符数与五字段，返回 `BoundDocument`；不匹配抛出 `ArgumentException` |
| `BoundDocument.GetRange(Node node)` / `GetRange(int start, int end)` | 返回当前正式排版对应的 `TextInfoRange`（有效范围受截断及 TMP 当前排版生命周期限制） |

宿主不缓存最近一次分析结果。若需在工具或测试中查看诊断，可使用独立的 TMP 组件对预处理后的作者文本排版，再读取 `TextInfoMarkupParser.Analyse(source, label.textInfo).Model.Diagnostics`。

### 语法树、范围与诊断类型

| 类型 | 关键公开成员 |
| --- | --- |
| `InputSpan`（`readonly struct`） | `StartIndex`、`EndIndex`、`Length` |
| `FormalSpan`（`readonly struct`） | `StartIndex`、`EndIndex`、`CharacterCount` |
| `Node` | `NodeId`、`Parent`、`InputSpan` |
| `BlockNode : Node` | `Markup`、`ScopeText`、`ModeText`、`OpeningSpan`、`ClosingSpan`、`Properties`、`Children` |
| `RootNode : BlockNode` | 整篇输入根节点（`NodeId == 0`） |
| `SingleMarkerNode : Node` | `Markup`、`MethodName`、`ScopeText`、`ModeText`、`Parameters` |
| `ContentNode : Node` | 普通正文区间 |
| `ValueKind` / `ParsedValue` / `NamedValue` / `ParsedParameters` | `String` / `Number` / `Boolean`；`ParsedParameters` 提供 `None`、`IsSingleValue`、`SingleValue`、`NamedValues` |
| `CandidateKind` / `MarkupCandidate` | `Opening` / `Closing` / `Single` / `Invalid`；含 `InputSpan`、`Markup`、`Node`、`Diagnostic` |
| `MarkupParseErrorKind` | `Lexical`、`Syntax`、`Contextual`、`Contract` |
| `MarkupParseDiagnostic` | `Kind`、`StartIndex`、`EndIndex`、`Message`（坐标均指向剔除前输入字符流） |
| `MarkupBinding` | `Declaration`、`SinkType`、`Method`、`ScopeNum`、`Mode`、`Values`（`Values` 仅含显式覆盖的块属性；方法实参在内部预绑定） |
| `TextInfoRange`（`readonly struct`） | `CharacterCount`、`ref TMP_CharacterInfo CharacterAt(int localIndex)`、零分配 `Enumerator GetEnumerator()`（支持 `foreach (ref var ch in range)`） |

### 注册表与契约声明

> **2.0.0 变更**：旧版分散查询方法与 `MarkupRegistry.Get` / `Set` / `Invoke` 已移除，统一收口到 `MarkupDeclaration`。

#### `MarkupRegistry`（静态类）

| 方法 | 说明 |
| --- | --- |
| `void RegisterMarkups(IEnumerable<Assembly> assemblies)` | 全量重建注册批次并原子替换索引；重名抛出 `InvalidOperationException` 并保留原批次 |
| `MarkupDeclaration Find(string name)` | 按标签名查询当前批次声明，不存在返回 `null` |
| `MarkupDeclaration Find(Type type)` | 按 Sink 具体类型查询当前批次声明，不存在返回 `null`；同一类型的别名共享同一份声明 |

#### `MarkupDeclaration`

| 类型 / 成员 | 说明 |
| --- | --- |
| `SinkType`、`Names`、`Properties`、`Methods` | 只读声明信息 |
| `ExecutionMode GetDefaultMode(string name)` | 读取 `Names` 中指定标签的默认阶段，名称未知时抛出 `KeyNotFoundException` |
| `Property? FindProperty(string name)` | 按属性标记名查询，不存在返回 `null` |
| `Method? FindMethod(string name)` | 按方法标记名查询，不存在返回 `null` |
| `Property`（`readonly struct`） | `Name`、`DataType`、`AllowDefault`、`Func<object, object> Getter`、`Action<object, object> Setter`（写入需传入匹配 CLR 类型） |
| `Method`（`readonly struct`） | `Name`、`Parameters`、`SingleParameterName`（总参数数为 `1` 时返回 `Parameters[0].Name`，否则 `null`）、`FindParameter(string name)`、`Invoke(object sink, object[] arguments)`（需传入含未标注形参的完整 CLR 位置数组） |
| `Parameter`（`readonly struct`） | `Position`、`ParameterType`、`Name`（未标注时为 `null`）、`DataType`（未标注时为 `null`）、`AllowDefault`、`DefaultValue` |

### 执行与渲染类型

| 类型 | 公开成员与契约 |
| --- | --- |
| `ExecutionMode` | 枚举成员为 `Appearance`、`Persistence` 和 `Disappearance`。文本 `\| mode = ...` 使用全小写字面量，省略时采用标签声明的默认阶段。运行期按 `Persistence` → `Appearance` → `Disappearance` 合成。 |
| `InterruptReason` | 枚举：`Skip`、`Replace`、`Disable`、`Destroy` |
| `TextChannels`（`[Flags]`） | `Characters`、`Vertices`、`Colors32`、`Uv0`、`Uv2` |
| `IExecutionUnit` | `Sink`、`CharacterIndex`、`SourceOrder`、`Execute(ExecutionContext)`、`Interrupt(ExecutionContext, InterruptReason)` |
| `TextSegment : IExecutionUnit` | `Sink`、`CharacterIndex`、`CharacterCount`、`SourceOrder`、`TextInfo`、`Config`（只读快照）、`GetEnumerator()`（零分配 `ref` 枚举） |
| `MethodSegment : IExecutionUnit` | `Sink`、`CharacterIndex`、`SourceOrder`、`HasInvoked`、`TryInvoke()`（至多执行一次） |
| `ExecutionContext` | `Mode`、`Segments`、`CompletedSegments`、`ElapsedTime`、`DeltaTime`（已乘以宿主 `PlaybackSpeed`）、`Iteration`、`IsCompleted`、`IsPending(IExecutionUnit)`、`TryComplete(IExecutionUnit)`（幂等）、`Freeze(TextSegment segment, TextChannels channels, int offset = 0, int? count = null)`（仅限当前活跃 `TextSegment` 或 `Skip` 回调内调用） |

---

## 命名空间：`TextPipeline.Editor`（仅 Editor）

| 类型 / 菜单入口 | 说明 |
| --- | --- |
| `TextPipelineProjectSettings` | `ScriptableSingleton`；`SettingsPath = "ProjectSettings/TextPipelineSettings.asset"`；提供 `SaveSettings()`、`ImportFrom(TextPipelineSettings)` |
| `TextPipelineSettingsBaker` | `DefaultAssetPath = "Assets/Resources/Text TextPipeline Settings.asset"`；提供 `Bake()`、`BakeFromMenu()`；实现 `IPreprocessBuildWithReport`（`callbackOrder = int.MinValue`） |
| **Edit > Project Settings > Text Pipeline** | `TextPipelineSettingsProvider`（`Project/Text Pipeline`） |
| **Tools > Text Pipeline > Bake Runtime Settings** | 手动执行烘焙 |
| **Tools > Text Pipeline > Configure Effects Demo** | 示例包 `EffectsDemoSettingsSetup` 提供，补齐演示所需的 2 个 Source 并烘焙 |
| **Window > Text Pipeline > Markup Editor** | 打开独立的 `TextPipelineMarkupEditorWindow` 标记编辑器工作台（支持 Pretty-Print 编辑、语法与诊断高亮、补全、预览分析与写回目标宿主） |
| `TextPipelineRuntimeSettingsEditor` | 运行时 SO Inspector 按钮：**打开 Project Settings**、**将此配置导入 Project Settings** |
| `TextPipelineEditor` | 挂载式 `TextPipeline` Inspector，编辑母本、`processTextOnEnable`、动态缩放与 `textMesh`，提供只读预览、**Markup Editor** 快捷入口与 **Refresh** 按钮 |
| `TextPipelineUGUIEditor` | 将 TMP 输入框绑定到 `originalText`，绘制动态缩放、只读 **显示文本预览** 与 `temporaryTexts`，提供 **Markup Editor** 与 **Refresh** 按钮，编辑态调用 `MarkupEditorRegistryHelper.EnsureInitialized()` 自动发现用户程序集 |
| `MarkupEditorRegistryHelper` | 编辑态发现与刷新 `MarkupDeclaration`：`EnsureInitialized()`、`GetRegisteredDeclarations()`、`RefreshDefaultAssemblies()`、`RefreshAllUserAssemblies()`（扫描引用了 `TextPipeline` 运行时程序集的用户程序集，遇重名冲突逐个回退跳过） |
| `MarkupPrettyFormatter` / `MarkupPrettyCompiler` / `PrettyRawSourceMap` | Pretty-Print 无转义排版格式化、编译回 Raw 文本及双向位置映射（含诊断对象 `PrettyFormatDiagnostic`、`PrettyCompileResult`、`PrettyDiagnosticSeverity`） |
| `MarkupEditorIntelliSense` / `MarkupPreviewAnalyzer` / `MarkupSyntaxHighlighter` / `MarkupTagClassifier` | 编辑器上下文补全、实时预览与预处理分析、富文本语法/诊断高亮及结构化标签分类 |
| `ReadOnlyDrawer` | `InspectorReadOnlyAttribute` 对应的只读绘制器 |
