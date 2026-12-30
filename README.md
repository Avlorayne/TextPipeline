# Text Pipeline

**Text Pipeline**（`com.dotline.textpipeline` **2.1.0**）是面向 **Unity 2022.3+** 与 **TextMeshPro 3.0.7+** 的标记语言文本后处理包。它保留 TMP 原生富文本与预处理链，通过类 HTML 标记驱动同步 [ITextSink](Documentation~/custom-extensions.md) 处理绑定后的正文段与方法段，并由宿主按帧统一恢复基线、分阶段叠加效果与提交网格。

> **2.1.0 更新要点**
>
> - **标记编辑器工作台**：新增 **Window > Text Pipeline > Markup Editor**，支持 Pretty-Print 无转义排版、Raw/Pretty 双向映射、语法与四类诊断高亮、上下文补全及实时静态预览；两种宿主 Inspector 均提供快捷打开按钮。
> - **播放倍速与动态字号缩放**：`ITextPipeline` 新增 `PlaybackSpeed`（默认 `1`，`0` 暂停动画时钟）、`UseDynamicScaling`（默认 `false`）与 `ReferenceFontSize`（默认 `40`），按字符实际字号缩放位移且无需 Sink 自行换算。
> - **按标签声明默认阶段**：新增 `[Markup(name, defaultMode)]` 与 `MarkupDeclaration.GetDefaultMode(name)`，未显式书写 `mode` 时采用标签默认阶段。
> - **编辑态自动注册与目录整理**：编辑态由 `MarkupEditorRegistryHelper.EnsureInitialized()` 自动发现引用了 `TextPipeline` 运行时程序集的用户程序集；源码与测试目录按职责拆分为 `Core/{Contracts,Hosts,Settings}`、`Postprocess/{Parsing,Planning,Execution}` 与 `Editor/{Inspectors,MarkupEditor,Settings}`。
> - **文档与示例**：新增 [工程实现索引](Documentation~/implementation-index.md)；`Effects Demo` 补充动态缩放、倍速控制与模块化页面/Sink 结构。
>
> **从 1.x 升级到 2.x**
>
> - 标记语法保持兼容；新增可选阶段选项 `| mode = appearance | persistence | disappearance`（省略时采用标签声明的默认阶段）。
> - 运行时契约改为统一只读的 `MarkupDeclaration`：直接使用注册表查询的代码需改用 `MarkupRegistry.Find(name)` 或 `MarkupRegistry.Find(type)` 获取声明，再通过声明访问属性与方法委托；旧版分散查询与 `Get` / `Set` / `Invoke` 已移除。
> - 注册重名（标记、属性、方法或参数）会抛出 `InvalidOperationException`，且失败时保留上一批已发布索引。
> - 方法参数在语义分析阶段完成绑定与缺省值填充，`MarkupBinding.Values` 仅包含块标签显式覆盖的属性。
> - 完整接口变化见 [公开 API 速查](Documentation~/api-reference.md)。

## 核心特性

- **双宿主共享核心**：挂载式 `TextPipeline` 与继承式 `TextPipelineUGUI` 共用 `TextPipelinePostprocessor`、解析绑定、执行计划与渲染状态管理；`TextPipelineUGUI` 默认走轻量输入解析，省去首轮完整网格生成。
- **实例与配置隔离**：在同一文本内按 `(具体 Sink 类型, scope, mode)` 复用实例；换文、禁用或销毁自动中断并释放旧实例；每个正文段持有只读配置快照。
- **三阶段有序合成**：每帧先从基线恢复，再按 `Persistence` → `Appearance` → `Disappearance` 依次执行，同阶段内按外层到内层稳定推进，最后统一上传网格。
- **零侵入方法锚点**：单标记在原文中占零长位置，由 Sink 自行决定何时调用 `TryInvoke()`（至多触发一次）以及何时登记完成。
- **自动发现与容错**：只需在 Project Settings 配置 `ITextSource` 预处理顺序；标记通过特性自动注册，未识别标签原样保留，契约错误仅跳过当前标记而不阻断整段文本。

## 环境要求与前置依赖

| 依赖 | 版本 / 来源 | 声明状态 |
| --- | --- | --- |
| Unity Editor | `2022.3+` | 已在 `package.json` 声明 |
| `com.unity.textmeshpro` | `3.0.7+`（示例工程使用 `3.0.9`） | 已在 `package.json` 声明 |
| `com.cysharp.unitask` | `2.5.11`（示例工程通过 Git 引用） | 已在 `package.json` 声明 |
| `com.dotline.superpower` | `1.0.1`（OpenUPM scope：`com.dotline`） | **隐式必需依赖**（`package.json` 尚未声明） |

> **重要**：语法组合子 `MarkupGrammar` 直接引用 `Superpower.dll`。在新项目安装本包前，必须先在 `Packages/manifest.json` 添加 OpenUPM `scopedRegistries` 并显式依赖 `com.dotline.superpower`，否则会编译失败。完整配置见 [快速上手](Documentation~/quick-start.md#1-配置依赖并安装包)。

## 安装

打开 **Window > Package Manager**，点击 **+ > Add package from git URL...**，输入：

```text
https://github.com/Avlorayne/TextPipeline.git?path=/Packages/TextPipeline
```

也可选择 **Add package from disk...** 并指向 `Packages/TextPipeline/package.json` 作为本地包引入。安装后，可在 Package Manager 的 **Text Pipeline** 页面展开 **Samples** 导入 **Effects Demo**（`Samples~/Effects Demo`），打开 `EffectsDemo.unity` 按 Play 体验全部功能。

## 最小接入示例

### 方式一：新 UI 使用 `TextPipelineUGUI`（推荐）

在 Canvas 下新建物体，通过 **Add Component > UI > Text Pipeline (TMP)** 添加组件（**不要**在同一物体上再挂 `TextPipeline`），即可直接通过 `TMP_Text` 引用写入母本：

```csharp
TMPro.TMP_Text label = GetComponent<TextPipeline.TextPipelineUGUI>();
label.text = "<wave : amplitude = 6>你好，世界</wave>";
```

### 方式二：既有 TMP 对象挂载 `TextPipeline`

在 `TMP_Text` 所在对象或其父对象上挂载 `TextPipeline`，绑定 `textMesh` 后调用：

```csharp
using PipelineComponent = TextPipeline.TextPipeline;

public sealed class DialoguePresenter : UnityEngine.MonoBehaviour
{
    [UnityEngine.SerializeField] private PipelineComponent pipeline;

    public void Show(string authoredText)
    {
        pipeline.SetOriginalTextSimply(authoredText);
    }
}
```

> 示例标签 `<wave>` 由 **Effects Demo** 提供，包本体不内置任何默认效果标签。自定义 `ITextSource` 的执行顺序在 **Edit > Project Settings > Text Pipeline** 中配置。

## 文档导航

完整目录、阅读路线与术语表见 [Documentation~/index.md](Documentation~/index.md)。

| 角色 / 目标 | 推荐文档 |
| --- | --- |
| 第一次使用、5 分钟跑通完整流程 | [快速上手](Documentation~/quick-start.md) |
| 策划 / 文案：编写带标签的文本母本 | [文本写作指南](Documentation~/authoring-guide.md) |
| 客户端程序：接入 UI、预处理、配置烘焙与 `.asmdef` | [项目集成与配置指南](Documentation~/integration-guide.md) |
| 效果开发：编写自定义 `ITextSource` / `ITextSink` / 跨帧动画与方法等待 | [自定义扩展开发指南](Documentation~/custom-extensions.md) |
| 运行与理解示例工程（6 个分页、8 个 Sink、三阶段退场换文与 Playground） | [Effects Demo 示例详解](Documentation~/samples-effects-demo.md) |
| 查阅全部公开类型、成员、特性与契约 | [公开 API 速查](Documentation~/api-reference.md) |
| 排查编译、注册、解析、烘焙或显示问题 | [故障排查手册](Documentation~/troubleshooting.md) |
| 深入理解双路径排版、语法/语义层、委托注册、三阶段执行与渲染状态 | [架构与运行时原理](Documentation~/architecture.md) |
| 查阅正式标记语言规范与容错恢复规则 | [词法与语法](Documentation~/language-design/Lexical%20Structure.md) · [上下文约束](Documentation~/language-design/Contextual%20Constraints.md) · [语义](Documentation~/language-design/Semantics.md) · [错误处理](Documentation~/language-design/Error%20Handling.md) |
| 运行自动化测试与评估性能 / GC | [测试指南](Documentation~/testing.md) · [性能与 GC 基准报告](Documentation~/benchmarks.md) |

## 使用边界

- Sink 直接操作 `TMP_TextInfo` 底层数组时必须遵守字符对应的材质槽与顶点索引范围（不要在 Sink 内调用 `ForceMeshUpdate()` 或自行上传网格）。
- 每帧从基线恢复后再执行活跃单元：仅通过 `context.Freeze(...)` 显式固化的通道与范围会在后续帧保留，其余修改只持续到下一帧恢复前。
- 若外部逻辑触发了 TMP 重新排版，旧快照与执行计划会自动失效；请调用 `Refresh()` 重新绑定。详见 [架构与运行时原理](Documentation~/architecture.md)。

## 许可

基于 [MIT License](LICENSE) 发布。Copyright (c) 2026 苍天在上晚自习。
