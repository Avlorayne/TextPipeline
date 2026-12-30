# 测试指南

本文档覆盖 `Packages/TextPipeline/Tests/` 下的 EditMode（22 个测试文件 + 2 个辅助工具）与 PlayMode（7 个测试文件）测试集，说明夹具约定、覆盖矩阵与运行方式。

## 1. 测试程序集

| 程序集 | `.asmdef` 路径 | 编译条件 | 用途 |
| --- | --- | --- | --- |
| `TextPipeline.Editor.Tests` | `Tests/Editor/TextPipeline.Editor.Tests.asmdef` | 仅 Editor 且定义 `UNITY_INCLUDE_TESTS` | 语法、语义、注册表、计划构建、执行器、渲染状态、烘焙、UGUI、消费方契约与性能基准 |
| `TextPipeline.Runtime.Tests` | `Tests/Runtime/TextPipeline.Runtime.Tests.asmdef` | 定义 `UNITY_INCLUDE_TESTS` | 双宿主生命周期、正式绑定、跨帧效果、Effects Demo 集成与完整更新性能测试 |

## 2. 测试文件覆盖矩阵

### 2.1 EditMode 测试（`Tests/Editor/`）

| 文件 | 覆盖范围与核心断言 |
| --- | --- |
| [SyntaxParserTests.cs](../Tests/Editor/Parsing/SyntaxParserTests.cs) | 只读节点、原始字面量区间、文法匹配与栈式恢复 |
| [MarkupGrammarAndDiagnosticBoundaryTests.cs](../Tests/Editor/Parsing/MarkupGrammarAndDiagnosticBoundaryTests.cs) | 共享前缀、前缀边界（如 `<wave.foo>`）、诊断归属过滤与引号内 `>` 恢复 |
| [SemanticAnalyzerTests.cs](../Tests/Editor/Parsing/SemanticAnalyzerTests.cs) | 标签归属、类型转换、单值绑定、必填项、同名嵌套与正式范围 |
| [TextInfoMarkupParserTests.cs](../Tests/Editor/Parsing/TextInfoMarkupParserTests.cs) | TMP 原文映射、指纹校验、独立绑定与范围映射 |
| [MarkupRegistryTests.cs](../Tests/Editor/Registry/MarkupRegistryTests.cs) | `MarkupDeclaration` 查询、属性/方法委托与重复注册替换批次 |
| [MarkupRegistryAndCoreMetadataTests.cs](../Tests/Editor/Registry/MarkupRegistryAndCoreMetadataTests.cs) | 别名共享声明、重名冲突保留旧批次、未标注形参占位、清空注册表后旧文档继续构建执行 |
| [ExecutionPlanBuilderTests.cs](../Tests/Editor/Execution/ExecutionPlanBuilderTests.cs) | DFS 路由、按深度稳定排序、`SourceOrder`、跨模式隔离、截断裁剪、空内容不建实例与失败回滚释放 |
| [AuditBuildExecuteTests.cs](../Tests/Editor/Execution/AuditBuildExecuteTests.cs) | 跨模式三路嵌套、必填与同键继承、末尾方法截断、退场期间快速换文与 `Stop`/`Skip`、`Freeze` 边界 |
| [ExecutionStageTests.cs](../Tests/Editor/Execution/ExecutionStageTests.cs) | 同 Tick 共享时钟、单元独立完成、方法等待与防重放、重入中断、`SinkContainer` 隔离 |
| [ExecutorTests.cs](../Tests/Editor/Execution/ExecutorTests.cs) | 首帧启动、退场换文、重入延迟、`Skip`/`Stop`、失败清理与多宿主隔离 |
| [ExecutionDefensiveAndEditorProviderTests.cs](../Tests/Editor/Execution/ExecutionDefensiveAndEditorProviderTests.cs) | 构造函数守卫、`SinkContainer` 异常校验、布局失效升级 `Skip`、`TextPipelineSettings` 重置与 Provider 生命周期 |
| [TextSegmentSchedulingTests.cs](../Tests/Editor/Execution/TextSegmentSchedulingTests.cs) | Sink 控制进度、嵌套方法按 `SourceOrder` 等待前序正文 |
| [TextRenderStateTests.cs](../Tests/Editor/Execution/TextRenderStateTests.cs) | 原位恢复、局部 `Freeze`（跳过空格与其他材质）、Sprite 固化、外部重建数组与 `Skip` 先恢复后固化 |
| [TextPipelineUsageTests.cs](../Tests/Editor/Integration/TextPipelineUsageTests.cs) | 公共入口端到端调用、作用域复用、未知标签放行、TMP 富文本保留与 `OnEnable` 去重 |
| [TextPipelineConsumerContractTests.cs](../Tests/Editor/Integration/TextPipelineConsumerContractTests.cs) | 模拟包外消费方：转义字符串属性、默认方法参数、pre/post 开关、`Refresh` 重跑 Source 链、`OnEnable` 序列化母本 |
| [TextPipelineSettingsBakeTests.cs](../Tests/Editor/Settings/TextPipelineSettingsBakeTests.cs) | 烘焙顺序与 GUID 保留、缓存失效、`IPreprocessBuildWithReport`、唯一旧资产迁移、Undo/Redo 与多份同名阻断 |
| [HostAndSettingsEdgeCaseTests.cs](../Tests/Editor/Integration/HostAndSettingsEdgeCaseTests.cs) | 未激活子对象 Source 发现与 `null` 归一化、未注册 Source 抛 `KeyNotFoundException`、预处理重入、3D TMP 与 `Linked` 回退 |
| [TextPipelineUGUITests.cs](../Tests/Editor/Integration/TextPipelineUGUITests.cs) | `TMP_Text` 赋值、输入状态保留、未激活合并请求、重入延迟至 `LateUpdate`、空输入、通知、Inspector Undo 与富文本绑定 |
| [MarkupPrettyConverterTests.cs](../Tests/Editor/MarkupEditor/MarkupPrettyConverterTests.cs) | Pretty-Print 格式化/编译往返、位置映射、上下文补全、预览分析与语法/诊断高亮 |
| [MarkupRegistryPerformanceTests.cs](../Tests/Editor/Performance/MarkupRegistryPerformanceTests.cs) | `[Category("Performance")]` 测量装箱、属性委托、参数数组复用与注册表重建耗时与分配 |
| [SyntaxPerformanceTests.cs](../Tests/Editor/Performance/SyntaxPerformanceTests.cs) | 分阶段测量 `Parse`、`Semantic`、`Analyse`、`Bind` 与 `Build`（结果见 [benchmarks.md](benchmarks.md)） |
| [ExecutorPerformanceTests.cs](../Tests/Editor/Performance/ExecutorPerformanceTests.cs) | 64 段合成布局下的计划装配、稳定帧、退场与中断耗时及 `GC.Alloc` 事件数 |

辅助工具：`MarkupTestLayout.cs`（构造简单一对一 `TMP_TextInfo` 夹具）、`PerformanceSampler.cs`（分离计时与 `GC.Alloc` 采样的通用工具）。

### 2.2 PlayMode / Runtime 测试（`Tests/Runtime/`）

| 文件 | 覆盖范围与核心断言 |
| --- | --- |
| [AuditHostIntegrationTests.cs](../Tests/Runtime/Hosts/AuditHostIntegrationTests.cs) | 双宿主隔离、重入退避、退场期间禁用/销毁、销毁后写入抛 `ObjectDisposedException`、外部布局重建失效与 `Refresh` 恢复、默认与显式 `mode` |
| [RuntimeAdvancedLifecycleAndEffectsTests.cs](../Tests/Runtime/Hosts/RuntimeAdvancedLifecycleAndEffectsTests.cs) | 退场期间 `StopEffects` / `SkipEffects`、重新激活遵循 `processTextOnEnable`、跨阶段 `Freeze` 叠加与 Effects Demo Source 链集成 |
| [SegmentHostTests.cs](../Tests/Runtime/Hosts/SegmentHostTests.cs) | 双宿主分段驱动、退场延期换文、重入淘汰旧帧与无优先级多 Sink 共享布局 |
| [TextPipelineLifecycleTests.cs](../Tests/Runtime/Hosts/TextPipelineLifecycleTests.cs) | 换文与禁用取消旧效果、停止不隐藏文本 |
| [EffectsDemoTests.cs](../Tests/Runtime/Samples/EffectsDemoTests.cs) | `highlight` / `wave` / `shake` / `typer` / `reveal`（串行/并行）/ `fade`（退场换文）/ **Combo 3-Phase** 集成验证（需导入 **Effects Demo**） |
| [TextUpdateBindingTests.cs](../Tests/Runtime/Hosts/TextUpdateBindingTests.cs) | 真实 Canvas 与 TMP 下的轻量绑定、截断裁剪、方法边界、重入与空文本复用防泄漏 |
| [TextUpdatePerformanceTests.cs](../Tests/Runtime/Performance/TextUpdatePerformanceTests.cs) | 真实 Canvas 下测量双宿主完整 `SetOriginalText` 耗时（`[UpdatePerf]`）及 UGUI 同组件交替对照（`[UpdatePair]`），详见 [benchmarks.md](benchmarks.md#10-完整文本更新成本改造前双排版基线) |

## 3. 编写测试时的夹具约定

- **纯语法测试**：直接调用 `SyntaxParser.Parse`，无需注册标签或构造 TMP 数据；断言 `InputSpan`、`NodeId`、候选顺序与诊断。
- **语义测试**：注册带契约的测试 Sink 后检查 `SemanticModel.Diagnostics`、`GetBinding` 与 `GetSpan`；契约失败的块仍保留节点，未注册标记保留原字符并占正式位置。
- **映射测试**：`MarkupTestLayout` 仅用于构造简单一对一映射；测试富文本间隙、重叠、非单位长度或 Sprite 时须单独构造对应 `TMP_CharacterInfo`。
- **宿主与性能测试**：`TextUpdatePerformanceTests` 需在启用 Profiler 的 Unity Editor PlayMode 下运行；测试不设跨机器绝对时间门槛，仅断言回调数、正式文本、效果执行与采样完整性。

## 4. 运行测试

### 4.1 在 Unity Test Runner 中运行

1. 打开 **Window > General > Test Runner**。
2. 在 **EditMode** 运行 `TextPipeline.Editor.Tests`，或在 **PlayMode** 运行 `TextPipeline.Runtime.Tests`。
3. 可按类名过滤（如 `TextInfoMarkupParserTests`）后点击 **Run Selected**。

### 4.2 使用 PowerShell 批处理运行

先关闭占用工程的 Unity Editor（或在项目副本中运行）以避免锁冲突：

```powershell
$unityExe = '<Path-To-Unity-2022.3>\Editor\Unity.exe'
$project = '<Path-To-TextPipeline-Project>'
$result = Join-Path $project 'EditModeResults.xml'
$log = Join-Path $project 'EditModeTests.log'

& $unityExe -batchmode -nographics -projectPath $project `
    -runTests -testPlatform EditMode `
    -testFilter 'TextPipeline.Editor.Tests' `
    -testResults $result -logFile $log
```

将 `-testPlatform EditMode` 与 `-testFilter` 替换为 `PlayMode` 与 `TextPipeline.Runtime.Tests` 即可运行 PlayMode 测试。

> **重要**：**不要**在上述命令末尾添加 `-quit`。在 Unity 批处理测试中附加 `-quit` 可能在资产导入完成后直接退出而不执行测试、不生成 XML 结果。完成后检查 XML 中各 `<test-case>` 的结果与 `<output>`。
