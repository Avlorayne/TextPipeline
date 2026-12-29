# Text Pipeline 文档总索引

欢迎查阅 **Text Pipeline**（`com.dotline.textpipeline` **2.0.0**）技术文档。本文档体系按读者角色与工程任务划分，所有行为描述均以当前源码与测试为准。

## 全站文档目录

| 文档 | 核心内容 | 主要读者 |
| --- | --- | --- |
| [quick-start.md](quick-start.md) | 从依赖配置、安装包、运行示例到编写首个自定义标签的端到端教程 | 所有新用户 |
| [authoring-guide.md](authoring-guide.md) | 文本母本概念、标签语法速查、TMP 富文本混用、中文字体与常见错误 | 策划 / 叙事 / 文案 |
| [integration-guide.md](integration-guide.md) | `TextPipeline` 与 `TextPipelineUGUI` 选型、生命周期、预处理链、配置与自动烘焙、自定义 `.asmdef` 注册 | 业务客户端程序 |
| [扩展开发](custom-extensions.md) | 同步 Sink、固定配置、逐帧效果与方法等待 | 效果开发者 |
| [samples-effects-demo.md](samples-effects-demo.md) | `Effects Demo` 模块化 Showcase（7 个分页、9 个 Sink、Combo Dialogue 与交互式 Playground）详解 | 所有新用户 / 排查参考 |
| [architecture.md](architecture.md) | 端到端流水线、双路径解析与正式布局绑定、Superpower 混合解析、表达式树注册层、实例与属性隔离及已知边界 | 架构师 / 包维护者 |
| [api-reference.md](api-reference.md) | `TextPipeline`、`TextPipeline.Postprocess`、`TextPipeline.Editor` 公开 API 与行为要点速查 | 客户端与扩展开发者 |
| [常见问题](troubleshooting.md) | 注册、排版、效果和预处理排查 | 所有使用者 |
| [testing.md](testing.md) | 测试覆盖、夹具约定、Test Runner 与批处理执行方法 | 框架开发者 / QA |
| [benchmarks.md](benchmarks.md) | 轻量首轮与完整排版对照、完整更新耗时、语法与注册表基准、`GC.Alloc` 单位校验及历史数据 | 性能优化 / 维护者 |
| [language-design/](language-design/Lexical%20Structure.md) | 正式语言规范：词法语法、上下文约束、语义与容错错误处理 | 解析器维护者 / 高级用户 |

## 重构计划

- [后处理重构计划](refactor-plan/postprocess-refactor-plan.md)记录现有模块、目标职责、行为约束和验收用例。
- [语法分析层重构方案](refactor-plan/syntax-refactor-plan.md)说明只读树、标签归属、正式范围与排版校验。
- [注册与语义绑定优化方案](refactor-plan/registry-refactor-plan.md)说明契约查找、方法参数预绑定、配置与运行状态隔离。
- [实例构建与执行优化方案](refactor-plan/build-execute-refactor-plan.md)说明正文归属、扁平计划、实例回收、异步退出与有序渲染。

## 推荐阅读路线

### 路线 A：策划与文案

1. [文本写作指南](authoring-guide.md) — 掌握母本、块标签、单标记、TMP 富文本混用与常见误区。
2. [Effects Demo 示例详解](samples-effects-demo.md) — 查看可直接复制的演示文本与参数效果。
3. 如有标签不生效或文字显示异常，查[故障排查手册](troubleshooting.md)。

### 路线 B：业务客户端接入

1. [快速上手](quick-start.md) — 配好依赖、装包并跑通首个标签。
2. 配置 Source Sequence，确认效果所在程序集已注册。
3. [公开 API 速查](api-reference.md) + [故障排查手册](troubleshooting.md) — 日常开发检索。

### 路线 C：自定义效果开发与框架维护

1. 阅读[自定义效果](custom-extensions.md)，实现 ITextSink 或继承 TextSink。
2. [架构与运行时原理](architecture.md) — 理解 TMP 输入解析与正式排版、委托编译、`scope` 生命周期与设计权衡。
3. 语言规范四篇：[词法与语法](language-design/Lexical%20Structure.md) → [上下文约束](language-design/Contextual%20Constraints.md) → [语义](language-design/Semantics.md) → [错误处理](language-design/Error%20Handling.md)。
4. [测试指南](testing.md) → [性能与 GC 基准报告](benchmarks.md)。

## 核心术语表

| 术语 | 含义 |
| --- | --- |
| **母本（Original Text）** | 包含原始 TextPipeline 标签（以及可能存在的预处理占位符）的源文本，由 `OriginalText` 属性保存。 |
| **预处理（Preprocess）** | 解析前由 `ITextSource` 链执行的纯字符串变换，如变量替换、本地化、简写展开。 |
| **作者文本（Authoring Text）** | 经 `ITextSource` 预处理后、送入 `TextInfoMarkupParser.Analyse` 之前的文本（仍含自定义标签与 TMP 富文本）。 |
| **正式文本（FormalisedText）** | 仅移除已注册名称对应的标记后，保留未注册标记与 TMP 原生富文本的最终文本，交由 TMP 渲染显示。 |
| **Source（`ITextSource`）** | 负责预处理的组件或对象，挂载于管线自身或其子层级，执行顺序由 `Source Sequence` 决定。 |
| Sink | 同步执行正文与方法，业务状态由实例维护 |
| Scope | 默认 0，在单次文本中与具体类型和 Mode 共同标识实例 |
| 执行单元 | TextSegment 对应一段正文，MethodSegment 对应一个方法标记 |
| **烘焙（Bake）** | 将编辑态 `ProjectSettings/TextPipelineSettings.asset` 同步为运行时 `Resources/Text TextPipeline Settings.asset` 的过程。 |

返回 [包 README](../README.md)。
