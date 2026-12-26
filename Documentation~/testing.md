# 测试指南

本文档覆盖 `Packages/TextPipeline/Tests/` 下的EditMode 和 PlayMode 测试，说明测试夹具约定、覆盖矩阵及运行方式。

## 1. 测试程序集

| 程序集 | `.asmdef` 路径 | 编译条件 | 用途 |
| --- | --- | --- | --- |
| `TextPipeline.Editor.Tests` | `Tests/Editor/TextPipeline.Editor.Tests.asmdef` | 仅 Editor 且定义 `UNITY_INCLUDE_TESTS` | 解析、建树、注册、调度、设置烘焙、`TextPipelineUGUI`、消费方契约与性能基准 |
| `TextPipeline.Runtime.Tests` | `Tests/Runtime/TextPipeline.Runtime.Tests.asmdef` | 全平台（`TestAssemblies`）且定义 `UNITY_INCLUDE_TESTS` | 宿主协程生命周期、替换文本与禁用取消验证 |

## 2. 全量测试文件覆盖矩阵

### EditMode 测试（`Tests/Editor/`）

| 测试文件 | 覆盖范围与核心断言 |
| --- | --- |
| [SyntaxParserTests.cs](../Tests/Editor/SyntaxParserTests.cs) | 只读节点、原始字面量区间、文法与栈式恢复 |
| [SyntaxPerformanceTests.cs](../Tests/Editor/SyntaxPerformanceTests.cs) | 分阶段测量解析、语义、完整分析、绑定和实例构建，验证正式文本、诊断数与实例数。见[性能基准](benchmarks.md) |
| [SemanticAnalyzerTests.cs](../Tests/Editor/SemanticAnalyzerTests.cs) | 标签归属、类型转换、单值绑定、必填、同名嵌套、正式范围 |
| [TextInfoMarkupParserTests.cs](../Tests/Editor/TextInfoMarkupParserTests.cs) | TMP 原文映射、指纹、独立绑定和范围写回 |
| [MarkupRegistryTests.cs](../Tests/Editor/MarkupRegistryTests.cs) | 模板类元数据注册、`Get`/`Set`/`Invoke` 缓存委托、重复注册替换整表 |
| [MarkupRegistryPerformanceTests.cs](../Tests/Editor/MarkupRegistryPerformanceTests.cs) | `[Category("Performance")]`：装箱对比、属性 Get/Set、位置与命名 Invoke、注册表重建耗时与 `GC.Alloc`（详见 [benchmarks.md](benchmarks.md)） |
| [InstanceTreeBuilderTests.cs](../Tests/Editor/InstanceTreeBuilderTests.cs) | 同 `(markup, scope)` 复用、不同 `scope` 隔离、`InstanceTree.GetSignPost` 向上聚合 |
| [TextSegmentSchedulingTests.cs](../Tests/Editor/TextSegmentSchedulingTests.cs) | `DoEffect` 串行排空与手工 `MoveNext()` 交错并行推进、跨段属性无泄漏与完成后恢复 |
| [TextPipelineUsageTests.cs](../Tests/Editor/TextPipelineUsageTests.cs) | 作用域复用与嵌套恢复、公开入口 `SetOriginalText`、TMP 富文本保留、预处理顺序、`OnEnable`+`Start` 只处理一次、缺失 `Sink Sequence` 抛 `InvalidOperationException` |
| [TextPipelineConsumerContractTests.cs](../Tests/Editor/TextPipelineConsumerContractTests.cs) | 模拟包外业务消费方：转义字符串属性、默认方法参数、pre/post 开关、`Refresh` 重跑 Source 链、`OnEnable` 重建序列化母本 |
| [TextPipelineSettingsBakeTests.cs](../Tests/Editor/TextPipelineSettingsBakeTests.cs) | 烘焙顺序与 GUID 保留、缓存失效、`IPreprocessBuildWithReport`、唯一旧资产首次迁移、Undo/Redo 持久化、重复同名 Resources 阻断抛 `BuildFailedException` |
| [TextPipelineUGUITests.cs](../Tests/Editor/TextPipelineUGUITests.cs) | `TMP_Text` 引用赋值、`m_inputSource` 与 dirty 状态保留、未激活/禁用挂起与最新请求合并、重复赋值复用默认实例、重入延迟至 `LateUpdate`、`null` 清空与 `OnOriginalTextChange`、Inspector 绑定 `originalText` 与 Undo 预览恢复 |

### Runtime / PlayMode 测试（`Tests/Runtime/`）

`TextUpdatePerformanceTests` 使用真实 Canvas 和 TMP 组件，从 `SetOriginalText` 入口测量两种宿主的 5 类输入。请在 Unity Editor 的 PlayMode 中运行，使用启用 Profiler 的环境。每例在 Editor.log 输出一行 `[UpdatePerf]`，时间单位为 µs/次。测试检查排版回调、文本、效果执行和采样完整性，具体计时不设固定门槛。复测方法及阶段占比见 [性能基准第 10 节](benchmarks.md)。

| 测试文件 | 覆盖范围与核心断言 |
| --- | --- |
| [TextPipelineLifecycleTests.cs](../Tests/Runtime/TextPipelineLifecycleTests.cs) | 同时验证 `TextPipeline` 与 `TextPipelineUGUI`：替换文本取消旧协程、禁用或 `StopEffects()` 停止协程（`TextPipelineUGUI.StopEffects()` 保持文字可见）、`Refresh()` 重启新协程 |

## 3. 解析与绑定测试

- 纯语法测试直接调用 `SyntaxParser.Parse`，无需注册标签或构造 TMP 数据。断言输入区间、树内 ID、候选顺序及结构诊断。
- 语义测试注册带契约的 Sink，并检查 `SemanticModel.Diagnostics`、`GetBinding` 和 `GetSpan`。契约失败的节点仍保留。未注册标记的原始字符占正式位置。
- [MarkupTestLayout](../Tests/Editor/MarkupTestLayout.cs) 仅供测试构造简单的一对一字符映射。单独构造有间隙、重叠、非单位长度和 sprite 的映射，验证原文剔除与五字段校验。
- 两种真实宿主在 [TextPipelineUGUITests](../Tests/Editor/TextPipelineUGUITests.cs) 中验证富文本、未注册标签、标记内映射不连续及实际的效果范围。分配和执行测试检查相同位置的指令顺序、嵌套属性与放行正文只分发一次。

## 4. 运行测试

### 4.1 在 Unity Test Runner 中运行

1. 打开 **Window > General > Test Runner**。
2. 切换 **EditMode** 运行 `TextPipeline.Editor.Tests`，或切换 **PlayMode** 运行 `TextPipeline.Runtime.Tests`。
3. 可通过搜索框过滤单个测试类（如 `TextInfoMarkupParserTests`）并点击 **Run Selected**。

### 4.2 使用 PowerShell 批处理运行

先关闭正在占用该工程的 Unity Editor（或在项目副本上运行）以避免项目锁冲突：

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

将 `-testPlatform EditMode` 与 `-testFilter` 替换为 `PlayMode` 与 `TextPipeline.Runtime.Tests` 即可运行生命周期和完整文本更新性能测试。

> **重要**：**不要**在上述测试命令末尾添加 `-quit`。在 Unity 批处理测试中加 `-quit` 可能在完成资产导入后直接退出，不执行测试也不生成结果 XML。运行结束后检查结果 XML 中各 `<test-case>` 的结果与 `<output>`。
