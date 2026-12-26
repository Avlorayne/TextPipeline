# Text Pipeline

**Text Pipeline**（`com.dotline.textpipeline` **1.1.1**）是面向 Unity **2022.3+** 与 **TextMeshPro 3.0.7+** 的标记语言文本后处理包。

作者在文本中通过类 HTML 标签声明效果与即时指令，程序通过实现了 `ITextSink` / `ITextSinkCoroutine` 的普通 C# 类定义标签行为。管线会自动保留 TMP 原生富文本、移除自定义标记，并把精确绑定后的 `TextInfoRange` 与隔离的属性状态交给对应效果执行。

## 核心特性

- **双宿主入口**：支持独立挂载组件 `TextPipeline : MonoBehaviour`（适配既有场景），也支持继承组件 `TextPipelineUGUI : TextMeshProUGUI`（可直接通过 `TMP_Text.text` 赋值驱动）。
- **无损兼容 TMP 富文本**：采用「双次排版 + 逐字符校验」机制，`<b>`、`<color>`、`<sprite>` 等 TMP 原生标签原样保留，自定义标签不会污染最终显示文本。
- **可选预处理链**：支持通过 `ITextSource` 在解析前完成本地化、变量替换、简写展开等文本变换，并可在 `Project Settings` 中编排顺序。
- **实例级 `scope` 与属性作用域隔离**：同标签可嵌套覆盖并自动恢复；`scope = 0`（默认）按宿主组件复用实例，非零 `scope` 按单次解析重建。
- **编译委托执行**：`MarkupRegistry` 在注册期一次性通过反射发现成员并编译表达式树委托，运行期按缓存委托读写属性与调用方法。
- **Project Settings 与自动烘焙**：通过 **Edit > Project Settings > Text Pipeline** 可视化排序与 Undo/Redo，进入 Play 或构建 Player 前自动烘焙到 `Resources`。
- **HTML 风格局部容错**：单个错误标签不会中止整段文本渲染，解析诊断保留原始输入坐标。

## 环境要求与前置依赖

| 依赖 | 版本 / 来源 | 声明状态 |
| --- | --- | --- |
| Unity Editor | `2022.3+` | 已在 `package.json` 声明 |
| `com.unity.textmeshpro` | `3.0.7+`（示例工程使用 `3.0.9`） | 已在 `package.json` 声明 |
| `com.dotline.superpower` | `1.0.1`（OpenUPM scope：`com.dotline`） | **隐式必需依赖**（当前 `package.json` 尚未声明） |

> **重要**：语法组合子 `MarkupGrammar` 直接引用了 `Superpower.dll`。在新项目安装本包前，请先在 `Packages/manifest.json` 添加 OpenUPM `scopedRegistries` 并显式依赖 `com.dotline.superpower`，否则会编译失败。配置示例见 [快速上手](Documentation~/quick-start.md#1-配置依赖并安装包)。

## 安装

在 Unity **Window > Package Manager** 中点击 **+ > Add package from git URL...**，输入：

```text
https://github.com/Avlorayne/TextPipeline.git?path=/Packages/TextPipeline
```

也可直接将 `Packages/TextPipeline` 作为本地包加入项目。安装包后，可在 Package Manager 的 **Text Pipeline** 页面导入 **Effects Demo** 示例（`Samples~/Effects Demo`），打开 `EffectsDemo.unity` 按 Play 体验全部功能。

## 最小接入示例

### 方式一：新 UI 使用 `TextPipelineUGUI`（推荐）

在目标 GameObject 通过 **Add Component > UI > Text Pipeline (TMP)** 添加组件（无需再挂 `TextPipeline`），可直接经 `TMP_Text` 引用赋值：

```csharp
TMPro.TMP_Text label = GetComponent<TextPipeline.TextPipelineUGUI>();
label.text = "<wave : amplitude = 6>你好，世界</wave>";
```

### 方式二：已有 TMP 对象挂载 `TextPipeline`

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

> 使用前必须在 **Edit > Project Settings > Text Pipeline** 将所有会用到的 Sink（及 Source）加入顺序列表；解析出未配置的 Sink 会直接抛出 `InvalidOperationException`。

## 文档导航（按角色）

完整目录与阅读路线见 [Documentation~/index.md](Documentation~/index.md)。

| 你的角色 / 目标 | 推荐文档 |
| --- | --- |
| 第一次使用、想 5 分钟跑通流程 | [快速上手](Documentation~/quick-start.md) |
| 策划 / 文案：编写带标签的文本母本 | [文本写作指南](Documentation~/authoring-guide.md) |
| 客户端程序：接入 UI、配置烘焙与 `.asmdef` | [项目集成与配置指南](Documentation~/integration-guide.md) |
| 效果开发：编写自定义 `Source` / `Sink` / 协程动画 | [自定义扩展开发指南](Documentation~/custom-extensions.md) |
| 运行与理解示例工程（Showcase + Playground + 9 个示例 Sink） | [Effects Demo 示例详解](Documentation~/samples-effects-demo.md) |
| 查阅类、方法、特性与返回值契约 | [公开 API 速查](Documentation~/api-reference.md) |
| 排查编译、解析、烘焙或显示异常 | [故障排查手册](Documentation~/troubleshooting.md) |
| 深入理解双次排版、委托注册与作用域隔离 | [架构与运行时原理](Documentation~/architecture.md) |
| 查阅正式标记语言文法与容错规则 | [词法与语法](Documentation~/language-design/Lexical%20Structure.md) · [上下文约束](Documentation~/language-design/Contextual%20Constraints.md) · [语义](Documentation~/language-design/Semantics.md) · [错误处理](Documentation~/language-design/Error%20Handling.md) |
| 运行自动化测试或评估性能 / GC | [测试指南](Documentation~/testing.md) · [性能与 GC 基准报告](Documentation~/benchmarks.md) |

## 当前边界提示

- 包本体**不自带任何内置视觉标签**；`highlight`、`typer`、`wave`、`shake`、`rainbow` 等 9 个标签均位于可导入的 `Samples~/Effects Demo` 中。
- 多个持续动画若同时修改同一 TMP 网格，需在业务 Sink 中自行协调顶点基准与执行顺序。
- 字体、字号或排版尺寸变化后，需调用 `Refresh()` 或重新提交母本，以重建字符范围与动画网格基准。
- 正文转义序列 `&<`、`&>`、`&&` 在当前版本仅抑制词法诊断，尚未执行反转义替换（详见[词法与语法](Documentation~/language-design/Lexical%20Structure.md)与[架构与运行时原理](Documentation~/architecture.md#8-当前边界与已知行为)）。

## 许可

基于 [MIT License](LICENSE) 发布。Copyright (c) 2026 苍天在上晚自习。
