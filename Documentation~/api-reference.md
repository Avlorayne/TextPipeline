# 公开 API 速查

本文档列出 `com.dotline.textpipeline` **1.1.1** 的全部公开类型与核心成员。行为细节见 [集成指南](integration-guide.md)、[扩展开发指南](custom-extensions.md) 与 [架构与运行时原理](architecture.md)。

---

## 命名空间：`TextPipeline`

### 宿主与扩展接口

#### `ITextPipeline`
由 `TextPipeline` 与 `TextPipelineUGUI` 共同实现的管线宿主接口：

| 成员 | 说明 |
| --- | --- |
| `TMP_Text textMesh { get; }` | 目标 TMP 文本组件（`TextPipelineUGUI` 返回 `this`） |
| `string OriginalText { get; }` | 保存的文本母本 |
| `string SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true)` | 提交新母本并按开关执行预处理/后处理 |
| `void SetOriginalTextSimply(string text)` | 等价于 `SetOriginalText(text)` |
| `void Refresh()` | 使用当前 `OriginalText` 重新运行管线 |
| `void StartSinkCoroutine(Func<TextSegment[], IEnumerator> postProcess, TextSegment[] steps)` | 启动并托管 Sink 协程（内部通常由 `PostProcessorExecute` 调用） |

#### `ITextSource`
```csharp
public interface ITextSource
{
    ITextPipeline TextPipeline { set; }
    string PreProcess(string text);
}
```
实现者应挂载在管线宿主自身或子对象上，并加入 **Source Sequence**。

#### `ITextSinkBase` / `ITextSink` / `ITextSinkCoroutine`
```csharp
public interface ITextSinkBase
{
    ITextPipeline TextPipeline { get; set; }
}

public interface ITextSink : ITextSinkBase
{
    void PostProcess(TextSegment[] segments);
}

public interface ITextSinkCoroutine : ITextSinkBase
{
    IEnumerator PostProcess(TextSegment[] segments);
}
```

### 宿主组件

#### `TextPipeline : MonoBehaviour, ITextPipeline`
- 字段：`public bool processTextOnEnable = true;`、`public TMP_Text textMesh;`、`public Action<string> OnOriginalTextChange;`（注意：当前 `SetOriginalText`/`Refresh` 不触发该回调）
- 属性：`public string OriginalText { get; private set; }`
- 方法：`SetOriginalTextSimply(string text)`、`SetOriginalText(string text, bool withPreProcessing = true, bool withPostProcessing = true)`（返回预处理后的作者文本）、`Refresh()`（复用 `originalText` 重跑）。

#### `TextPipelineUGUI : TextMeshProUGUI, ITextPipeline`
- 菜单：`[AddComponentMenu("UI/Text Pipeline (TMP)")]`
- 字段：`public bool processTextOnEnable = true;`、`public Action<string> OnOriginalTextChange;`（母本变化时触发）
- 属性：
  - `public string OriginalText { get; }`
  - `public TMP_Text textMesh { get; }`
  - `public override string text { get; set; }`（getter 返回显示文本；setter 先调 `base.text = value` 再调 `SetOriginalText(value)`）
- 方法：
  - `SetOriginalTextSimply(string input)`
  - `SetOriginalText(string input, bool withPreProcessing = true, bool withPostProcessing = true)`（挂起返回 `input`，否则返回 `_textCache`；`null` 归一化为 `""`）
  - `Refresh()`
  - `StopEffects()`（停止全部效果协程，保持文字可见）
- **注意**：TMP 的 `SetText(...)` / `SetCharArray(...)` 不经过 `text` setter，不会触发管线。

### 配置与反射辅助

#### `TextPipelineSettings : ScriptableObject`
- 常量：`public const string ResourceName = "Text TextPipeline Settings";`
- 单例：`public static TextPipelineSettings Instance { get; }`（从 `Resources.Load` 加载；缺失时临时 `CreateInstance`；禁用 Domain Reload 时在 `SubsystemRegistration` 重置）
- 属性：`public Dictionary<Type, int> TextSources { get; }`、`public Dictionary<Type, int> TextSinks { get; }`（值越小越先执行）

#### `TypeFinder`（静态类）
- `IReadOnlyList<Type> FindDerivedTypes<TBase>(string targetNamespace = null, bool includeSubNamespaces = false, params Assembly[] assemblies)`（注意：内部缓存键不包含 `assemblies` 参数）
- `void ClearCache()`

### 特性与数据类型

| 类型 | 用途与关键签名 |
| --- | --- |
| `MarkupAttribute` | 类特性（`AllowMultiple = true, Inherited = false`）：`new MarkupAttribute(string name)` |
| `MarkupPropertyAttribute` | 属性特性（`AllowMultiple = false, Inherited = false`）：`new MarkupPropertyAttribute(string name, MarkupDataType dataType, bool allowDefault = true)` |
| `MarkupMethodAttribute` | 方法特性（`AllowMultiple = false, Inherited = false`）：`new MarkupMethodAttribute(string name)` |
| `MarkupParamAttribute` | 参数特性（`AllowMultiple = false, Inherited = false`）：`new MarkupParamAttribute(string name, MarkupDataType type, bool allowDefault = true)` |
| `MarkupDataType` | 枚举：`String`、`Float`、`Int`、`Boolean` |
| `InspectorReadOnlyAttribute` | 字段特性（继承 `PropertyAttribute`），配合 `ReadOnlyDrawer` 在 Inspector 只读绘制 |

---

## 命名空间：`TextPipeline.Postprocess`

### 解析器与计划

旧版 `TextInfoMarkupParser.Parse(...)` 和 `Parser` 入口已移除。独立字符串工具按下例迁移。

```csharp
var tree = SyntaxParser.Parse(input);
var model = SemanticAnalyzer.Analyse(tree);
var retained = model.GetText();
var diagnostics = model.Diagnostics;
```

| 入口 | 结果 |
| --- | --- |
| `SyntaxParser.Parse(string characterStream)` | `SyntaxTree`，含 Input、Root、Nodes、Candidates、Diagnostics。用 `GetText(InputSpan)` 取原文 |
| `SemanticAnalyzer.Analyse(SyntaxTree tree)` | `SemanticModel`，含 Tree、RemovedSpans、Diagnostics、CharacterCount。用 `GetSpan(node)` 查正式范围，`GetBinding(node)` 查有效绑定，无绑定时为 null |
| `TextInfoMarkupParser.Analyse(string source, TMP_TextInfo authoringTextInfo)` | 从已有 TMP 排版生成 `MarkupParsePlan`，含 Root、Model、FormalisedText。UGUI 内部也可直接读取 TMP 解析后的数组及有效字符数 |
| `plan.Bind(TMP_TextInfo formalTextInfo)` | 严格校验正式字符数量和五字段，一致时返回 `BoundDocument`，否则抛出 `ArgumentException`。UGUI 轻量路径另由宿主按[正式布局规则](refactor-plan/syntax-refactor-plan.md)验证截断、换行与坐标 |
| `document.GetRange(node)`、`document.GetRange(start, end)` | 当前正式排版的 `TextInfoRange`，不回写节点 |

宿主不保存最近一次分析结果。工具和测试可在独立的 TMP 组件上排版原文，再读取 `TextInfoMarkupParser.Analyse(source, label.textInfo).Model.Diagnostics`。诊断包含 `Kind`、`StartIndex`、`EndIndex`、`Message`，位置使用首轮字符流坐标。错误类型为 Lexical、Syntax、Contextual、Contract。

### 语法树节点与字符视图

| 类型 | 关键公开成员 |
| --- | --- |
| `Node` | NodeId、Parent、InputSpan |
| `BlockNode` | Markup、ScopeText、OpeningSpan、ClosingSpan、Properties、Children |
| `RootNode : BlockNode` | 整个输入的根节点 |
| `SingleMarkerNode` | Markup、ScopeText、MethodName、Parameters |
| `ContentNode` | 使用继承的 InputSpan 定位正文 |
| `MarkupBinding` | SinkType、ScopeNum、Values（已转换的属性或参数） |
| `TextInfoRange`（`readonly struct`） | `CharacterCount`、`ref TMP_CharacterInfo CharacterAt(int localIndex)`、零分配 `Enumerator GetEnumerator()`（支持 `foreach (ref var c in range)`） |

### 注册、注入、建树与执行

#### `MarkupRegistry`（静态类）
- 注册：`void RegisterMarkups(IEnumerable<Assembly> assemblies)`（**会先清空所有表再重建**）
- 元数据查询：
  - `Type LookupForType(string typeName)`
  - `bool HasMethod(string markup, string method)`
  - `bool TryGetProperty(string markup, string property, out MarkupDataType dataType)`
  - `bool TryGetParameter(string markup, string method, string name, out MarkupDataType dataType)`
  - `string GetSingleParameterName(string markup, string method)`
  - `(string name, bool allowDefault)[] LookupForDeclaredProperties(string markup)`
  - `(string name, bool allowDefault)[] LookupForDeclaredParams(string markup, string method)`
  - `string[] LookupForProperties(Type type)`
- 委托读写与调用：
  - `object Get(ITextSinkBase instance, string property)`（值类型返回时装箱）
  - `void Set(ITextSinkBase instance, string property, object value)`（类型不匹配时记录 `Debug.LogError`）
  - `object Invoke(ITextSinkBase instance, string method, object[] arguments)`（位置参数，复用数组可零分配）
  - `object Invoke(ITextSinkBase instance, string method, KeyValuePair<string, object>[] args)`（具名参数，内部新建数组）

#### `MarkupInject`（静态类）
- `Dictionary<string, object> GetSinkSnapshot(ITextSinkBase sink)`
- `void InjectBySnapShot(ITextSinkBase sink, IReadOnlyDictionary<string, object> snapshot)`
- `object MethodInjectWithInvoke(ITextSinkBase sink, string method, KeyValuePair<string, object>[] arguments)`

#### `InstanceTreeBuilder`
- `InstanceTree Build(BoundDocument document)` 返回当前 `Sinks`、`Document` 以及 `GetProcessor(node)` 与 `GetSignPost(block)` 查询接口。

#### `PostProcessorExecute`（静态类）
- `void Execute(ITextSinkBase sink, InstanceTree instances)`

#### `TextSegment`（`sealed class`）
- 构造：`TextSegment(Dictionary<string, object> properties, TextInfoRange range)`、`TextSegment(Dictionary<string, object> properties, string method, KeyValuePair<string, object>[] arguments)`
- 方法：
  - `void DoEffect(ITextSinkBase sink, Action<TextInfoRange> process)`
  - `IEnumerator DoEffect(ITextSinkCoroutine sink, Func<TextInfoRange, IEnumerator> process, CoroutineType coroutineType = CoroutineType.Serial)`（注：`coroutineType` 当前未使用）
- 嵌套枚举：`CoroutineType { Serial, Parallel }`

---

## 命名空间：`TextPipeline.Editor`（仅 Editor）

| 类型 / 入口 | 说明 |
| --- | --- |
| `TextPipelineProjectSettings` | `ScriptableSingleton`；`SettingsPath = "ProjectSettings/TextPipelineSettings.asset"`；提供 `SaveSettings()`、`ImportFrom(TextPipelineSettings)` |
| `TextPipelineSettingsBaker` | `DefaultAssetPath = "Assets/Resources/Text TextPipeline Settings.asset"`；`Bake()`、`BakeFromMenu()`；实现 `IPreprocessBuildWithReport`（`callbackOrder = int.MinValue`） |
| **Edit > Project Settings > Text Pipeline** | `TextPipelineSettingsProvider`（`Project/Text Pipeline`） |
| **Tools > Text Pipeline > Bake Runtime Settings** | 手动触发烘焙 |
| **Tools > Text Pipeline > Configure Effects Demo** | 由示例包 `EffectsDemoSettingsSetup` 提供，补齐演示 9 个 Sink 与 2 个 Source 并烘焙 |
| 运行时 SO Inspector 按钮 | **打开 Project Settings**、**将此配置导入 Project Settings** |
| `TextPipelineUGUIEditor` | 绑定 `originalText`、显示只读预览与 `temporaryTexts`、提供 **Refresh** 按钮、编辑态自动注册默认程序集 |
| `ReadOnlyDrawer` | `InspectorReadOnlyAttribute` 的 PropertyDrawer |
