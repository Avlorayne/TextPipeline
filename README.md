# Text Pipeline

**Text Pipeline**（`com.dotline.textpipeline` **2.0.0**）是面向 Unity **2022.3+** 与 **TextMeshPro 3.0.7+** 的标记语言文本后处理包。

> **从 1.x 升级**　原有标记语法保持不变。直接使用 Registry 的代码需改用 `MarkupRegistry.Find(name)` 或 `Find(type)` 获取只读声明，再通过声明访问属性和方法。注册重名会抛出异常，旧批次仍可用。方法参数在语义分析时完成绑定，`MarkupBinding.Values` 只包含显式属性。详见 [API 参考](Documentation~/api-reference.md)。

TextPipeline 保留 TMP 富文本和预处理链。用 [ITextSink](Documentation~/custom-extensions.md) 同步处理已绑定的正文与方法段，每个宿主独立推进动画、切换文本并统一提交网格。

## 核心特性

- 挂载式 TextPipeline 和继承式 TextPipelineUGUI 共用构建、执行和渲染流程。
- 同一文本按类型、scope 和 mode 复用实例。换文、禁用或销毁会释放旧实例。
- 三个生命周期按固定顺序合成，同阶段外层效果先执行。方法可按原文位置等待业务进度。
- 只需在 Project Settings 配置 Source 顺序。标记通过特性注册，未识别的标签保留原文。

## 环境要求与前置依赖

| 依赖 | 版本 / 来源 | 声明状态 |
| --- | --- | --- |
| Unity Editor | `2022.3+` | 已在 `package.json` 声明 |
| `com.unity.textmeshpro` | `3.0.7+`（示例工程使用 `3.0.9`） | 已在 `package.json` 声明 |
| `com.cysharp.unitask` | `2.5.11`（示例工程使用 Git） | 已声明，安装前请按快速上手配置来源 |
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

示例标签需要导入 Effects Demo。自定义 Source 的执行顺序在 **Edit > Project Settings > Text Pipeline** 中配置。

## 文档导航（按角色）

完整目录与阅读路线见 [Documentation~/index.md](Documentation~/index.md)。

| 你的角色 / 目标 | 推荐文档 |
| --- | --- |
| 第一次使用、想 5 分钟跑通流程 | [快速上手](Documentation~/quick-start.md) |
| 策划 / 文案：编写带标签的文本母本 | [文本写作指南](Documentation~/authoring-guide.md) |
| 客户端程序：接入 UI、配置烘焙与 `.asmdef` | [项目集成与配置指南](Documentation~/integration-guide.md) |
| 效果开发：编写自定义 `Source` / `Sink` / 跨帧动画 | [自定义扩展开发指南](Documentation~/custom-extensions.md) |
| 运行与理解示例工程（Showcase + Playground + 9 个示例 Sink） | [Effects Demo 示例详解](Documentation~/samples-effects-demo.md) |
| 查阅类、方法、特性与返回值契约 | [公开 API 速查](Documentation~/api-reference.md) |
| 排查编译、解析、烘焙或显示异常 | [故障排查手册](Documentation~/troubleshooting.md) |
| 深入理解双次排版、委托注册与作用域隔离 | [架构与运行时原理](Documentation~/architecture.md) |
| 查阅正式标记语言文法与容错规则 | [词法与语法](Documentation~/language-design/Lexical%20Structure.md) · [上下文约束](Documentation~/language-design/Contextual%20Constraints.md) · [语义](Documentation~/language-design/Semantics.md) · [错误处理](Documentation~/language-design/Error%20Handling.md) |
| 运行自动化测试或评估性能 / GC | [测试指南](Documentation~/testing.md) · [性能与 GC 基准报告](Documentation~/benchmarks.md) |

## 使用边界

直接写入 TMP 底层数组需要遵守材质和字形范围。每帧从基线恢复，持久修改要在执行期间显式固化。重排后用 Refresh 重新绑定。详见[运行约定](Documentation~/architecture.md)。

## 许可

基于 [MIT License](LICENSE) 发布。Copyright (c) 2026 苍天在上晚自习。
