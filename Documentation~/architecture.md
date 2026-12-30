# 架构与运行时原理

本文说明 **Text Pipeline**（`2.1.0`）的设计取舍、程序集结构、端到端流水线、双路径排版与正式布局绑定、混合解析、统一注册批次、执行与渲染状态管理，以及已知边界。正式文法与容错规则请参阅 [language-design/](language-design/Lexical%20Structure.md)。

## 1. 设计动机

- **预处理与后处理分离**：**预处理（Preprocess）**发生在文本定稿之前，负责变量替换、本地化、简写展开等纯字符串操作；**后处理（Postprocess）**发生在内容确定之后，操作 TextMeshPro 排版生成的字符与网格（位移、颜色、显隐、时序动画等）。
- **类 HTML 标记语言**：让策划可以在同一段文本内声明局部范围、嵌套覆盖、作用域与一次性指令，无需拆分成多个 GameObject 或堆叠组件。
- **基于 `TMP_TextInfo` 而非原始字符串下标**：TMP 富文本（`<b>`、`<color>`、`<sprite>`）、空白与换行会使原文下标与 `characterInfo` 下标不再一致，所有效果范围必须绑定到 TMP 真实排版输出的字符序列上。

## 2. 程序集与分层结构

| 程序集（`.asmdef`） | 平台 | 职责与核心文件 |
| --- | --- | --- |
| `TextPipeline` | 全平台 | 宿主组件（`Core/Hosts/`）、公共接口和 Sink 基类（`Core/Contracts/`）、配置（`Core/Settings/`）、标记特性（`Attributes/`）、解析与绑定（`Postprocess/Parsing/`）、注册（`Postprocess/Registry/`）、计划构建（`Postprocess/Planning/`）、执行与渲染（`Postprocess/Execution/`） |
| `TextPipeline.Editor` | 仅 Editor | 组件检查器（`Editor/Inspectors/`）、编辑态配置和烘焙（`Editor/Settings/`）、标记编辑器（`Editor/MarkupEditor/`） |
| `TextPipeline.Editor.Tests` | 仅 Editor（`UNITY_INCLUDE_TESTS`） | 语法、语义、注册表、构建与执行、渲染状态、配置烘焙、UGUI 入口、消费方契约与性能基准 |
| `TextPipeline.Runtime.Tests` | 全平台（`UNITY_INCLUDE_TESTS`） | 双宿主生命周期、正式绑定、跨帧效果、Effects Demo 集成与完整更新性能测试 |

```mermaid
flowchart LR
    TP["TextPipeline (Runtime)"] --> TMP["com.unity.textmeshpro"]
    TP --> SP["com.dotline.superpower (Superpower.dll)"]
    TP --> UT["com.cysharp.unitask"]
    TPE["TextPipeline.Editor"] --> TP
    TPE --> TMP
    TPE --> TMPE["Unity.TextMeshPro.Editor"]
```

## 3. 端到端流水线

```mermaid
flowchart TD
    A["母本写入 (OriginalText)"] --> B["ITextSource 按 Source Sequence 预处理"]
    B --> C["Executor.RunAsync 取得写入权"]
    C --> D{"TextPipelineUGUI 且无 textPreprocessor / 非 Linked?"}
    D -- 是 --> E["轻量 ParseInputText() 获取作者字符流"]
    D -- 否 --> F["完整 ForceMeshUpdate() 获取作者 TMP_TextInfo"]
    E --> G["SyntaxParser.Parse 构建只读语法树"]
    F --> G
    G --> H["SemanticAnalyzer.Analyse 绑定声明与计算正式范围"]
    H --> I["Project 剔除已注册标记生成 FormalisedText 与字符指纹"]
    I --> J["正式 ForceMeshUpdate()"]
    J --> K{"绑定路径"}
    K -- 轻量 --> L["plan.BindGenerated(label)"]
    K -- 完整 --> M["plan.Bind(textInfo)"]
    L --> N["ExecutionPlanBuilder.Build 生成扁平计划与 Sink 实例"]
    M --> N
    N --> O["TextRenderState 快照 + Executor 按帧推进"]
    O --> P["Restore -> Persistence -> Appearance -> Disappearance -> Upload"]
```

1. **宿主与写入权**：`TextPipeline` 与 `TextPipelineUGUI` 各自持有 `TextPipelinePostprocessor` 与 `Executor`。每次提交文本都会递增请求号，只有仍持有写入权的回调才会修改 TMP 与绑定布局。
2. **解析与绑定**：语法层与语义层确定有效标记、配置覆盖、预绑定的方法参数、`scope` 与 `mode`。正式排版完成后核验字符范围，绑定失败会终止本次构建。
3. **计划构建**：`ExecutionPlanBuilder` 用 DFS 遍历已绑定文档，先按归属路由并收集到按深度分层的列表中，再仅为存活单元按 `(SinkType, Scope, Mode)` 创建实例。
4. **分阶段执行**：每轮渲染先将基线恢复到 live `TMP_TextInfo`，再依次驱动 `Persistence` → `Appearance` → `Disappearance`，同阶段按深度从外到内、同深度按原文顺序推进，最后统一调用 `UpdateVertexData`。
5. **换文与回收**：正常换文会中断旧计划的 `Appearance` 并进入 `Disappearance`；退场完成后再写入新文本。退场期间再次换文会取代旧的待写入请求。释放 `ExecutionPlan` 时，`SinkContainer` 保证每个实例只调用一次 `Dispose()`。

## 4. 双路径排版与正式布局绑定

原文 UTF-16 坐标用于切片生成 `FormalisedText`，首轮输入字符序号用于语法定位，剔除后的逻辑范围经绑定映射到正式 `characterInfo` 序号。

### 4.1 轻量路径 vs 完整路径

- **轻量路径**（默认用于 `TextPipelineUGUI`）：当 `textPreprocessor == null` 且 `overflowMode != TextOverflowModes.Linked` 时，宿主直接调用受保护的 `ParseInputText()` 并读取 `m_totalCharacterCount`（避免误用上一次网格遗留的 `textInfo.characterCount`），随后仅对 `FormalisedText` 执行一次 `ForceMeshUpdate()`。
- **完整路径**（用于 `TextPipeline`、配置了 `textPreprocessor` 或处于 `Linked` 模式的 `TextPipelineUGUI`）：先对作者文本执行完整 `ForceMeshUpdate()`，再对 `FormalisedText` 执行第二次 `ForceMeshUpdate()`。

两条路径都只运行一次语法解析与语义分析。

### 4.2 剔除投影与指纹校验

`TextInfoMarkupParser.Project` 使用同一份 `RemovedSpans` 生成 `FormalisedText` 与预期字符指纹 `CharacterFingerprint[]`：

- 已注册标签（无论契约是否有效）的起止标记与单标记均进入 `RemovedSpans`；未注册标记原样保留，其内部仍继续解析。
- 标记之间允许 TMP 富文本间隙（如 `<b>A</b><wave>B</wave>`）；**单个标记内部**的字符必须连续映射原文，越界、重叠、逆序或跨间隙会抛出 `ArgumentException`。
- **完整绑定**（`plan.Bind`）：严格核对正式字符数量以及每个字符的 `character`、`elementType`、`stringLength`、`spriteAsset`、`spriteIndex` 五个字段，不匹配抛出 `ArgumentException`。
- **轻量绑定**（`plan.BindGenerated`）：额外检查 `label.text == FormalisedText`、预期正式 UTF-16 `index`、`stringLength`、`elementType`、字符与 Sprite 身份（非 Sprite 槽位不比较残留 `spriteAsset`/`spriteIndex`），仅允许以下已验证变化：
  - `firstVisibleCharacter` 之前被 TMP 替换为零宽空格 `\u200B` 的字符；
  - 实际触发断行时（下一字符 `lineNumber` 更大）软连字符 `\u00AD` 变为 `'-'`；
  - `Truncate`（末尾 `\u0003`）与 `Ellipsis`（末尾 `\u2026\u0003`）截断后缀；发生截断时仅执行已保留前缀，截断点及之后的方法标记会被裁剪。
  - 若作者输入含 `\u0003`、出现非预期 `overflowMode` 或不可识别的字符变化，抛出 `InvalidOperationException` 并中止构建。

## 5. 语法树与混合解析

`MarkupGrammar` 基于 Superpower 组合子，采用共享前缀策略：

- 扫描器消费 `<` 或 `</` 后只调用一次 `MarkupGrammar.Name`。失败恢复复用该结果，并检查名称后是否紧跟空白、`:`、`|`、`>` 或输入末尾，防止将 `<wave.foo>` 误归属给 `wave`。
- `MarkupGrammar.TagTail` 只读取一次冒号后的成员名：若其后紧跟 `=` 则解析属性列表，否则解析方法名与可选参数；属性缺值或后缀无效时直接进入错误恢复，不回溯重试。
- `ModeToken` 允许首字母大写或小写，以便将 `Appearance` 等大小写不匹配的写法交给语义层按精确字符序校验并报告 `Contract` 诊断（合法值为 `appearance` / `persistence` / `disappearance`）。
- `SyntaxParser` 维护未闭合块栈进行 HTML 风格同名栈式配对；所有文法成立的块一律入栈，与注册表、属性或 `scope` 无关。

每棵 `SyntaxTree` 持有独立的 `NodeId` 序列与只读父子关系：

| 节点 | 核心内容 |
| --- | --- |
| `RootNode` | 根节点，跨度覆盖整个输入，持有有序 `Children` |
| `BlockNode` | `Markup`、`ScopeText`、`ModeText`、`OpeningSpan`、`ClosingSpan`、有序 `Properties`、正文 `InputSpan`、`Children` |
| `SingleMarkerNode` | `Markup`、`MethodName`、`ScopeText`、`ModeText`、`Parameters`（无/单值/具名） |
| `ContentNode` | 普通正文 `InputSpan` |

`SyntaxTree.Diagnostics` 包含全部结构与词法诊断；`SemanticModel.Diagnostics` 过滤未归属候选的诊断，保留正文诊断并按输入顺序合并契约错误。`SemanticModel.GetSpan(node)` 返回剔除后的 `FormalSpan`；`BoundDocument.GetRange(node)` 返回绑定到当前 `TMP_TextInfo` 的 `TextInfoRange`。

## 6. 统一注册批次与契约编译

`MarkupRegistry` 在注册时完成反射扫描与表达式树编译，并发布不可变的 `Batch` 快照（同时持有按标签名与按 `Type` 索引的字典，通过 `volatile` 字段原子替换）：

- **自动注册时机**：
  - 运行时：`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]`，默认只扫描 `Assembly-CSharp` 与 `TextPipeline` 运行时程序集。
  - 编辑态：`MarkupEditorRegistryHelper` 与 `TextPipelineUGUIEditor` 的 `[InitializeOnLoadMethod]`（仅 `!Application.isPlaying`）调用 `MarkupEditorRegistryHelper.EnsureInitialized()`，会扫描所有引用了 `TextPipeline` 运行时程序集的用户程序集（跳过 `System`、`Unity*` 与测试程序集；若存在重名冲突则逐个回退跳过）。
- **`MarkupDeclaration`**：同一 Sink 类型的所有 `[Markup]` 别名共享同一份只读声明，封装 `SinkType`、`Names`、`Properties`（编译后的 `Func<object, object>` / `Action<object, object>`）与 `Methods`（编译后的 `Action<object, object[]>`）。
- **重名保护**：标记、属性、方法或参数重名会抛出 `InvalidOperationException`，当前已发布批次不受影响。
- **分析期绑定与隔离**：`SemanticAnalyzer` 在分析时查找 `MarkupDeclaration`，将方法参数按 CLR 形参位置排布并填充缺省值存入 `MarkupBinding`；Build 与执行期直接引用绑定持有的声明，不再回查 `MarkupRegistry.Current`。即使之后重注册清空了注册表，旧文档仍可继续完成构建与执行。

## 7. 执行计划、生命周期与渲染状态

### 7.1 路由、阴影与配置继承

`ExecutionPlanBuilder` 维护两张栈状态表：

- `_active` 键为 **`(SinkType, ExecutionMode)`**：同阶段内嵌同类型 Sink 时，正文仅路由给**最内层**接收者；不同阶段或不同具体类型各自独立接收正文。
- `_configs` 键为 **`(SinkType, ScopeNum, ExecutionMode)`**：同键祖先的可选属性向下继承，显式属性覆盖继承值，闭合后自动恢复；未绑定（契约失败）或未注册的块不参与路由与继承。
- **执行顺序**：路由按 `depth - 1` 存入分层列表 `_levels`（外层先于内层，同层按 DFS 原文先后），保证重叠效果的叠加顺序稳定，不按实例重新分组；每条路由仍保留单调递增的 `SourceOrder` 供 Sink 自行实现串行逻辑。
- **惰性创建**：若一个块没有投影到任何可见/存活字符（如空块或被完全截断），不会创建对应 Sink 实例。
- **配置快照**：每个 `TextSegment.Config` 均为独立的 `ReadOnlyDictionary<string, object>`，避免运行时跨段污染。

### 7.2 阶段驱动与中断状态机

`Executor` 以单宿主单写入者模型管理 `UniTask` 帧循环：

- 每次 `Render` 先恢复基线，再依次推进 `Persistence`、`Appearance`、`Disappearance`（三个阶段共用同帧的 `deltaTime`，每个阶段各自拥有独立的 `ExecutionContext` 与完成集合 `_pending`）。
- 首次渲染新计划时，`Persistence` 与 `Appearance` 以 `deltaTime = 0f` 渲染首帧。
- 正常换文时先中断 `Appearance`，若存在 `Disappearance` 阶段则从下一帧开始驱动退场，直至退场完成后呈现末帧并切换到新计划。
- `Interrupt(reason)` 支持优先级保护：嵌套 `Skip` 不会降级正在处理的 `Replace` / `Disable` / `Destroy`；在回调重入期间不直接销毁当前计划，而是记录 `_stop` 并在 `DrainInterrupts()` 安全排空。

### 7.3 基线快照与失效检测

`TextRenderState` 维护两份快照与 live 绑定信息：

- `_original` 保存刚生成正式布局时的字符数组与各材质槽的 `vertices`、`colors32`、`uvs0`、`uvs2` 副本。
- `_baseline` **延迟分配**：在第一次调用 `context.Freeze(...)` 之前直接指向 `_original`；首次 `Freeze` 时再复制一份独立基线，之后只把指定通道与局部范围拷贝入 `_baseline`。
- `Freeze` 使用 `_original.Characters[i]` 的原始可见字形映射（避免空格等不可见字符复用下一字符的顶点索引），支持普通字形（4 顶点）与立体字形（8 顶点）。
- `IsCurrent` 通过订阅 `TMP_Text.OnPreRenderText` 以及校验 `characterInfo`、`meshInfo`、`characterCount`、`materialCount`、`vertexCount` 与各通道数组引用来判断快照是否有效。一旦失效，后续 `Restore` / `Freeze` / `Redraw` 会停止提交或返回 `false`，需要调用 `Refresh()` 重新绑定。

## 8. 当前边界与已知行为

- **转义未还原**：`2.1.0` 解析器识别正文中的 `&<`、`&>`、`&&` 时仅跳过词法诊断，保留双字符原样。
- **分类启发式**：文法失败时 `GuessCandidateErrorKind` 仅检查 `<`（或 `</`）后首字符是否为大写 `A-Z` 来区分 `Lexical` 与 `Syntax`。
- **`TextPipeline.OnOriginalTextChange` 未触发**：`TextPipeline.SetOriginalText` 直接写入私有字段 `originalText`，不会触发 `OnOriginalTextChange`；如需监听母本变化请使用 `TextPipelineUGUI` 或在业务层封装。
- **`TypeFinder` 缓存键**：`TypeFinder.FindDerivedTypes` 的缓存键不含 `assemblies` 参数；同一类型/命名空间多次以不同程序集参数调用时会命中首次缓存。
- **值类型装箱**：属性读写委托与方法参数数组通过 `object` 传递，值类型仍可能存在装箱；方法实参数组在语义分析期预分配并在 Build/执行期复用。
- **默认注册范围**：运行时 `BeforeSceneLoad` 默认只扫描 `Assembly-CSharp` 与 `TextPipeline` 运行时程序集；自定义 `.asmdef` 需在运行时显式调用 `MarkupRegistry.RegisterMarkups` 并传入完整程序集列表（编辑态已由 `MarkupEditorRegistryHelper` 自动扫描引用了运行时程序集的用户程序集）。
- **无内置预设标签**：包本体不附带效果标签，示例标签仅在导入 **Effects Demo** 后可用。
