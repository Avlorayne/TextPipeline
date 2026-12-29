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
- 宿主生命周期、布局绑定、跨帧驱动及渲染回归由 EditMode 和 PlayMode 测试覆盖。

外部依赖关系：

```mermaid
flowchart LR
    TP["TextPipeline (Runtime)"] --> TMP["com.unity.textmeshpro"]
    TP --> SP["com.dotline.superpower (Superpower.dll)"]
    TPE["TextPipeline.Editor"] --> TP
    TPE --> TMP
    TPE --> TMPE["Unity.TextMeshPro.Editor"]
```

## 3. 从写入到提交

1. 两个宿主保存母本并按设置运行 Source。每次调用提交一个写入请求。只有持有写入权的回调能变更 TMP 和绑定布局。
2. 解析器和语义分析器确定有效标签、配置值、方法参数、scope 与 mode。正式排版完成后核验字符范围，绑定失败终止本轮。
3. ExecutionPlanBuilder 用 DFS 分发有效的正文与方法，按深度稳定收集。以具体类型、scope 和 mode 为键创建本轮实例，配置从同键祖先继承。执行器只持有扁平单元序列、实例容器和布局数据。
4. 每次阶段运行有独立的 ExecutionContext。执行器每轮统一更新时间和计数，再依次处理 Persistence、Appearance、Disappearance。同一阶段外层先执行，同层按原文排列。完成登记按单元去重。
5. 旧文本的退场结束后，新文本才写入。退场期间再次换文会终止旧轮并只保留最新请求。Skip 通知未完成单元呈现终态，StopEffects 解除当前计划。释放容器时每个实例只 Dispose 一次。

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
| `BlockNode` | 正文区间、起止标记区间、标签名、原始 scope 和 mode、有序属性 |
| `SingleMarkerNode` | 整个单标记、方法名、原始 scope 和 mode、参数形式与字面量 |
| `ContentNode` | 普通正文区间 |

`SyntaxTree.Diagnostics` 提供原始诊断。`SemanticModel.Diagnostics` 按归属过滤并合并契约诊断。两者都使用输入坐标。分析结果由调用方按需使用。Editor 测试通过夹具创建独立 TMP 组件，首轮排版后将原文与 `textInfo` 交给 `TextInfoMarkupParser.Analyse`。使用独立字符串时，调用 `SyntaxParser.Parse`、`SemanticAnalyzer.Analyse` 和 `SemanticModel.GetText()` 即可查看保留字符。

`SemanticModel.GetSpan(node)` 提供正式范围。绑定与实例分配均不修改语法树。`BoundDocument.GetRange(node)` 的有效期受 TMP 当前排版限制。

## 6. 注册层：反射发现、表达式树编译、委托调用

`MarkupRegistry` 在注册时反射扫描并编译委托。语义分析按标签名查找声明，再线性查找成员。Build 和执行阶段使用绑定持有的声明，无需查询当前注册表。属性读写和方法参数仍可能涉及装箱。

默认在以下时机自动扫描 `Assembly-CSharp` 与 `TextPipeline` 运行时程序集：
- 运行时：`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]`
- 编辑态：`TextPipelineUGUIEditor` 的 `[InitializeOnLoadMethod]`（仅当 `!Application.isPlaying`）

内部维护以下核心缓存表：

| 缓存内容 | 字典键 | 缓存类型 |
| --- | --- | --- |
| 标签映射 | `string`（标签名） | `Type`（Sink 类型） |
| 属性名列表 | `Type` | `string[]` |
| 属性契约 | `(Type, string)` | `MarkupPropertyAttribute` |
语义分析按 CLR 形参位置排列实参，补齐缺省值。构建时从实例读取属性初值，合并继承配置与显式覆盖。方法段将已绑定的调用关联到实例，`MethodSegment` 保证每条指令最多触发一次。


## 7. 执行与渲染

每个 TextSegment 只包含分发给该实例的一段正文。引用枚举转发到当前 TMP_TextInfo 的字符数组。修改字符记录和网格是独立操作，实际可见效果通常还需按 materialReferenceIndex 和 vertexIndex 写入网格。不可见字符可能与下一个字符共享顶点位置。

Original 保留原始快照，Baseline 只接收显式 Freeze 的范围和通道。每帧先恢复，再叠加未完成效果，最后提交。已完成单元退出调度，后续效果可以覆盖同一属性。Redraw 不执行方法或推进时钟。重建布局使旧快照失效，调用 Refresh 会重新绑定，也会创建新一轮实例。

构建和中断细节见[实例构建与执行方案](refactor-plan/build-execute-refactor-plan.md)。
