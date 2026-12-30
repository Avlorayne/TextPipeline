# Text Pipeline 文档总索引

欢迎查阅 **Text Pipeline**（`com.dotline.textpipeline` **2.1.0**）技术文档。本文档体系按读者角色与工程任务组织，所有行为、签名与默认值均以当前 2.1.0 源码为准。

## 文档目录

| 文档 | 核心内容 | 主要读者 |
| --- | --- | --- |
| [quick-start.md](quick-start.md) | 依赖配置、安装包、导入 Effects Demo、接入 UI 与编写首个自定义 Sink | 所有新用户 |
| [authoring-guide.md](authoring-guide.md) | 母本概念、块标签与单标记语法、`scope` / `mode`、TMP 富文本混用、字体与常见错误 | 策划 / 叙事 / 文案 |
| [integration-guide.md](integration-guide.md) | 双宿主选型、生命周期与换文、预处理链、Project Settings 与烘焙、自定义 `.asmdef` 注册 | 业务客户端程序 |
| [custom-extensions.md](custom-extensions.md) | 特性契约、`ITextSink` / `TextSink`、基线固化、逐帧动画、方法等待、中断与释放 | 效果开发者 |
| [samples-effects-demo.md](samples-effects-demo.md) | `Effects Demo` 6 个分页、8 个示例 Sink（含完整参数表）、三阶段退场换文与 Playground | 新用户 / 排查参考 |
| [architecture.md](architecture.md) | 端到端流水线、双路径排版与正式绑定、混合解析、统一注册批次、执行与渲染状态及已知边界 | 架构师 / 包维护者 |
| [implementation-index.md](implementation-index.md) | 按功能查找实现入口与回归测试，包括 Inspector 动态缩放设置和逐字符位移换算 | 开发者 / AI 协作 |
| [api-reference.md](api-reference.md) | `TextPipeline`、`TextPipeline.Postprocess`、`TextPipeline.Editor` 公开 API 速查 | 客户端与扩展开发者 |
| [troubleshooting.md](troubleshooting.md) | 按「症状 → 根因 → 解决」检索编译、注册、解析、烘焙、生命周期与显示问题 | 所有使用者 |
| [testing.md](testing.md) | EditMode / PlayMode 测试程序集、全部测试文件覆盖矩阵与批处理运行方式 | 框架开发者 / QA |
| [benchmarks.md](benchmarks.md) | 注册表、解析层、语法探针、EditMode / PlayMode 完整更新及 Windows Player 基准与历史对照 | 性能优化 / 维护者 |
| [language-design/](language-design/Lexical%20Structure.md) | 正式标记语言规范：词法与语法、上下文约束、语义与错误处理 | 解析器维护者 / 高级用户 |

## 重构记录与历史方案

以下文档归档在 `refactor-plan/`，用于追踪 1.2 → 2.0 架构演进、设计取舍与评审记录（不作为日常接入入口）：

- [后处理重构计划](refactor-plan/postprocess-refactor-plan.md)：模块拆分、目标职责、行为约束与验收用例。
- [语法分析层重构方案](refactor-plan/syntax-refactor-plan.md)：只读语法树、标签归属、正式范围与轻量绑定校验规则。
- [注册与语义绑定优化方案](refactor-plan/registry-refactor-plan.md)：`MarkupDeclaration` 契约查找、方法参数预绑定、配置与运行状态隔离。
- [实例构建与执行优化方案](refactor-plan/build-execute-refactor-plan.md)：正文归属、扁平执行计划、实例回收、退场退出与有序渲染。
- [评审回复](refactor-plan/codex-review-response.md) · [历史测试报告](refactor-plan/antigravity-test-report.md)

## 推荐阅读路线

### 路线 A：策划与文案

1. [文本写作指南](authoring-guide.md) — 掌握母本、块标签、单标记、`scope` / `mode`、TMP 富文本混用与常见误区；复杂多行标签可使用 **Window > Text Pipeline > Markup Editor** 辅助编辑。
2. [Effects Demo 示例详解](samples-effects-demo.md) — 查看可直接复制的演示文本与 8 个示例标签参数。
3. 标签不生效或显示异常时，查阅 [故障排查手册](troubleshooting.md)。

### 路线 B：业务客户端接入

1. [快速上手](quick-start.md) — 配好依赖、装包并跑通首个自定义标签。
2. [项目集成与配置指南](integration-guide.md) — 选定宿主、配置 `Source Sequence`、完成自动烘焙与自定义 `.asmdef` 注册。
3. [公开 API 速查](api-reference.md) + [故障排查手册](troubleshooting.md) — 日常开发检索。

### 路线 C：自定义效果开发与框架维护

1. [自定义扩展开发指南](custom-extensions.md) — 掌握特性契约、逐帧合成、`Freeze` 与方法等待。
2. [架构与运行时原理](architecture.md) — 理解双路径排版绑定、委托编译、三阶段执行与渲染状态管理。
3. 语言规范四篇：[词法与语法](language-design/Lexical%20Structure.md) → [上下文约束](language-design/Contextual%20Constraints.md) → [语义](language-design/Semantics.md) → [错误处理](language-design/Error%20Handling.md)。
4. [测试指南](testing.md) → [性能与 GC 基准报告](benchmarks.md)。

## 核心术语表

| 术语 | 含义 |
| --- | --- |
| **母本（Original Text）** | 包含原始 Text Pipeline 标签与预处理占位符的源文本，由 `OriginalText` 保存。 |
| **预处理（Preprocess）** | 标记解析前由 `ITextSource` 链按 `Source Sequence` 执行的纯字符串变换（变量替换、本地化、简写展开等）。 |
| **作者文本（Authoring Text）** | 经 `ITextSource` 预处理后、送入 `TextInfoMarkupParser.Analyse` 之前的文本（仍含自定义标签与 TMP 富文本）。 |
| **正式文本（FormalisedText）** | 仅移除已注册名称对应的标记后、保留未注册标记与 TMP 原生富文本的最终显示文本。 |
| **Source（`ITextSource`）** | 预处理组件，挂载在管线宿主自身或子层级（含未激活物体），执行顺序由 `Source Sequence` 决定。 |
| **Sink（`ITextSink` / `TextSink`）** | 同步执行正文段与方法段的效果实例，每轮文本按 `(具体类型, scope, mode)` 唯一创建并持有自身业务状态。 |
| **Scope** | 默认 `0` 的非负整数，在单次文本内与具体 Sink 类型及 `mode` 共同标识实例。 |
| **Mode（`ExecutionMode`）** | 生命周期阶段，文本可显式填写全小写的 `persistence`、`appearance` 或 `disappearance`，省略时采用标签声明的默认阶段。每帧按 `Persistence` → `Appearance` → `Disappearance` 合成。 |
| **执行单元（`IExecutionUnit`）** | `TextSegment`（一段已归属正文，含只读 `Config`）或 `MethodSegment`（一个绑定好实参的一次性方法标记）。 |
| **基线（Baseline）与固化（Freeze）** | 首次 `Freeze` 前基线等于原始快照；`context.Freeze(...)` 将指定范围与通道写入基线，使其在后续帧恢复时得以保留。 |
| **烘焙（Bake）** | 将编辑态 `ProjectSettings/TextPipelineSettings.asset` 同步到运行时 `Resources/Text TextPipeline Settings.asset` 的过程。 |

返回 [包 README](../README.md)。
