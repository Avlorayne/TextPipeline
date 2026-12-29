# 公开 API 速查

本文档列出 `com.dotline.textpipeline` **1.2.0** 的全部公开类型与核心成员。行为细节见 [集成指南](integration-guide.md)、[扩展开发指南](custom-extensions.md) 与 [架构与运行时原理](architecture.md)。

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
| `void StopEffects()` | 中断当前计划，保留当前显示，取消待写入的换文 |
| `void SkipEffects()` | 通知当前阶段的未完成单元呈现终态。 |
| `bool Redraw()` | 重新提交仍有效的当前网格。无有效计划或执行器忙时返回 false，不推进时钟或重放方法 |

### 分段执行接口

两种宿主均支持 `TextPipeline.ITextSink`。注册入口沿用 `MarkupRegistry.RegisterMarkups`。新 Sink 实现同步的 `Execute(TextSegment, ExecutionContext)`、`Execute(MethodSegment, ExecutionContext)`、`Interrupt(IExecutionUnit, ExecutionContext, InterruptReason)` 和 `Dispose()`，无需宿主引用或设置优先级。可以继承 TextSink 复用默认实现。

```text
<wave | scope=1 | mode=Appearance>A<wave:mark | mode=Appearance | scope=1></wave>
```

假设 wave 声明了无参 mark 方法，这两个单元会共享同一实例。每个标签独立指定阶段，缺省为 `Persistence`。可选 `Appearance` 和 `Disappearance`。同一阶段按外层到内层执行，原文推进可用 `SourceOrder` 判断。每个方法段由 Sink 在业务进度到达时调用 `TryInvoke()`。用 `context.TryComplete(segment)` 登记单元完成。

每帧从基线恢复后依次推进 Persistence、Appearance、Disappearance，最后统一提交。通过 `segment.TextInfo` 访问共享字符与网格数组，按字符的材质和顶点索引修改对应范围。持久修改用 `context.Freeze(segment, TextChannels.Colors32)` 等显式固化。TMP 重新排版后旧快照失效，可调用 `Refresh()` 重新处理母本。

换文时母本先更新。有退场效果时，旧文本继续显示到退场完成，新请求可打断退场并替换待写入的内容。编辑态只预览首帧。详见[执行约定](refactor-plan/build-execute-refactor-plan.md)。

#### `ITextSource`
```csharp
public interface ITextSource
{
    ITextPipeline TextPipeline { set; }
    string PreProcess(string text);
}
```
实现者应挂载在管线宿主自身或子对象上，并加入 **Source Sequence**。

#### `TextSink`

可选的同步基类。默认正文实现登记完成，默认方法实现调用一次后登记完成，中断与释放为空实现。持续动画请覆盖正文方法，待效果真正结束再登记完成。自定义等待需覆盖方法段入口。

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
  - `public override string text { get; set; }`（getter 返回显示文本，setter 经 `SetOriginalText(value)` 提交换文请求）
- 方法：
  - `SetOriginalTextSimply(string input)`
  - `SetOriginalText(string input, bool withPreProcessing = true, bool withPostProcessing = true)`（挂起返回 `input`，否则返回 `_textCache`；`null` 归一化为 `""`）
  - `Refresh()`
  - `StopEffects()`、`SkipEffects()`、`Redraw()`（见宿主接口）
- **注意**：TMP 的 `SetText(...)` / `SetCharArray(...)` 不经过 `text` setter，不会触发管线。

### 配置与反射辅助

#### `TextPipelineSettings : ScriptableObject`
- 常量：`public const string ResourceName = "Text TextPipeline Settings";`
- 单例：`public static TextPipelineSettings Instance { get; }`（从 `Resources.Load` 加载；缺失时临时 `CreateInstance`；禁用 Domain Reload 时在 `SubsystemRegistration` 重置）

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
| `BlockNode` | Markup、ScopeText、ModeText、OpeningSpan、ClosingSpan、Properties、Children |
| `RootNode : BlockNode` | 整个输入的根节点 |
| `SingleMarkerNode` | Markup、ScopeText、ModeText、MethodName、Parameters |
| `ContentNode` | 使用继承的 InputSpan 定位正文 |
| `MarkupBinding` | SinkType、ScopeNum、Mode、Values（已转换的属性或参数） |
| `TextInfoRange`（`readonly struct`） | `CharacterCount`、`ref TMP_CharacterInfo CharacterAt(int localIndex)`、零分配 `Enumerator GetEnumerator()`（支持 `foreach (ref var c in range)`） |

### 注册与执行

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
- `Get(ITextSink, string)` 和 `Set(ITextSink, string, object)` 访问实例属性。构建器从实例读取默认值，实际执行时读取段的 Config。
- `Invoke` 接受位置参数或具名参数。管线内由构建器预绑定方法，执行时使用 `MethodSegment.TryInvoke()`。

#### 执行单元

| 类型 | 公开成员和职责 |
| --- | --- |
| `IExecutionUnit` | Sink、CharacterIndex、SourceOrder、Execute、Interrupt |
| `TextSegment` | 固定 Config、CharacterCount、共享 TextInfo 和 ref 枚举器 |
| `MethodSegment` | HasInvoked、TryInvoke。一次性调用由 Sink 决定时机 |
| `ExecutionContext` | Mode、Segments、CompletedSegments、ElapsedTime、DeltaTime、Iteration、IsCompleted。IsPending 检查当前阶段成员，TryComplete 幂等登记完成 |
| `Freeze(segment, channels, offset, count)` | 执行正文或 Skip 时固化当前段的指定局部范围，默认整段。可组合 Characters、Vertices、Colors32、Uv0、Uv2 |

## 命名空间：`TextPipeline.Editor`（仅 Editor）

| 类型 / 入口 | 说明 |
| --- | --- |
| `TextPipelineProjectSettings` | `ScriptableSingleton`；`SettingsPath = "ProjectSettings/TextPipelineSettings.asset"`；提供 `SaveSettings()`、`ImportFrom(TextPipelineSettings)` |
| `TextPipelineSettingsBaker` | `DefaultAssetPath = "Assets/Resources/Text TextPipeline Settings.asset"`；`Bake()`、`BakeFromMenu()`；实现 `IPreprocessBuildWithReport`（`callbackOrder = int.MinValue`） |
| **Edit > Project Settings > Text Pipeline** | `TextPipelineSettingsProvider`（`Project/Text Pipeline`） |
| **Tools > Text Pipeline > Bake Runtime Settings** | 手动触发烘焙 |
| **Tools > Text Pipeline > Configure Effects Demo** | 由示例包 `EffectsDemoSettingsSetup` 提供，补齐演示所需的两个 Source 并烘焙 |
| 运行时 SO Inspector 按钮 | **打开 Project Settings**、**将此配置导入 Project Settings** |
| `TextPipelineUGUIEditor` | 绑定 `originalText`、显示只读预览与 `temporaryTexts`、提供 **Refresh** 按钮、编辑态自动注册默认程序集 |
| `ReadOnlyDrawer` | `InspectorReadOnlyAttribute` 的 PropertyDrawer |
