# TextPipeline 实例构建、执行、渲染与双宿主重构独立审查与测试报告

## 1. 审查元信息与受审范围

- **工作区路径**：`F:\Project\Unity\TextPipeline`
- **实际 Git 仓库根目录**：`Packages\TextPipeline`
- **基线 HEAD**：`72a0c5b47ca320b766e82fd96eb39201ec53cf1f`（`优化 UGUI 首轮解析与正式排版绑定，补充回归测试、基准和重构方案`）
- **工作区变更规模（对比 HEAD，含 staged / unstaged / 新增文件）**：`101 files changed, 3088 insertions(+), 2280 deletions(-)`
- **参考契约文档**：
  - `Documentation~/refactor-plan/build-execute-refactor-plan.md`
  - `Documentation~/testing.md`
- **参与审查与测试的模型**：本次连续审查会话中依次由 Claude Opus 5.5（前期代码与契约读取分析）、Claude Sonnet 5.5（续审规划）与 Gemini（补充测试编写、实机回归执行与最终报告撰写）接力完成。全程未修改任何生产代码、项目设置或已有测试断言。
- **审查期间接口同步说明**：审查过程中原工作区将 Sink 公共接口从 `ISegmentSink` / `SegmentSink` 恢复命名为 `ITextSink`（`Runtime/Core/Contracts/ITextSink.cs`）与 `TextSink`（`Runtime/Core/Contracts/TextSink.cs`），补充测试已按最终实际 API 编译并验证。

### 受审核心模块

| 模块 | 审查文件 |
| --- | --- |
| 构建与容器 | `Runtime/Postprocess/Planning/ExecutionPlanBuilder.cs`、`ExecutionPlan.cs`、`SinkContainer.cs`、`TextSegment.cs`、`MethodSegment.cs` |
| 执行与阶段驱动 | `Runtime/Postprocess/Execution/Executor.cs`、`ExecutionStage.cs`、`ExecutionContext.cs`、`IExecutionUnit.cs` |
| 渲染与通道固化 | `Runtime/Postprocess/Execution/TextRenderState.cs` |
| 语法与语义绑定 | `Runtime/Postprocess/Parsing/MarkupGrammar.cs`、`SemanticAnalyzer.cs`、`SyntaxParser.cs`、`TextInfoMarkupParser.cs` |
| 双宿主与公共入口 | `Runtime/Core/Hosts/TextPipelinePostprocessor.cs`、`TextPipeline.cs`、`TextPipelineUGUI.cs`、`ITextSink.cs`、`TextSink.cs` |
| 已有基线测试 | `ExecutionPlanBuilderTests.cs`、`ExecutionStageTests.cs`、`ExecutorTests.cs`、`TextRenderStateTests.cs`、`SegmentHostTests.cs`、`TextUpdateBindingTests.cs`、`TextPipelineLifecycleTests.cs`、`EffectsDemoTests.cs` |

---

## 2. 新增补充测试文件与用例

所有补充测试均写入现有测试程序集目录并附带对应 Unity `.meta` 文件，未改动任何已有测试与生产代码。

### 2.1 EditMode 补充测试：`Tests/Editor/Execution/AuditBuildExecuteTests.cs`（13 个用例）

附带 `.meta`：`Tests/Editor/Execution/AuditBuildExecuteTests.cs.meta`（属于 `TextPipeline.Editor.Tests`）。

| 用例名 | 验证目标（对应契约与盲区） |
| --- | --- |
| `RequiredProperty_MustBeProvidedOnInnerTag_WhileOptionalInheritsFromSameKeyAncestor` | 必填属性（`allowDefault: false`）在内层同键标签省略时绑定失败并回退外层接收；提供必填属性后从最近同键祖先继承可选属性并在离开块时恢复、兄弟间不泄漏。 |
| `ThreeWayCrossModeNesting_IsolatesInstancesAndShadowingPerMode` | `Appearance` / `Persistence` / `Disappearance` 三阶段嵌套同名标签：实例按 `(Type, Scope, Mode)` 隔离、单阶段内层遮蔽不影响其他阶段、同阶段内保持外层优先的 BFS 顺序。 |
| `EndOfTextMethod_IsIncludedWhenUntruncated_AndSkippedAtExactCutoffWhenTruncated` | 未截断时允许文末方法并保留输入顺序；截断时精确位于 `retained` 边界及之后的方法被跳过、文本正确裁剪。 |
| `RapidSwitchesDuringExit_SupersedeIntermediatePendingWrites_AndApplyOnlyLatest` | 退场期间连续换文：中间挂起写入永不执行，旧退场被 `Replace` 中断且只释放一次，仅最新请求落地。 |
| `StopDuringActiveExit_CancelsPendingWrite_AndDisposesOldPlanOnce(Disable / Destroy)` | 退场期间触发 `Disable` 或 `Destroy`（2 组参数）：取消挂起写入、中断旧退场并单次 `Dispose`；`Destroy` 后再次 `RunAsync` 抛 `ObjectDisposedException`。 |
| `ReentrantDisableCannotBeDowngradedByNestedSkip_AndSuppressesStaleSubmit` | `Execute` 回调内重入 `Disable` 后再调用 `Skip` 不可将破坏性中断降级为 `Skip`；同帧 `Redraw()` 返回 `false`；抑制旧帧提交并截断同轮后续单元。 |
| `MultiSegmentSharedSink_DisposesExactlyOnceAcrossSkipAndReplace` | 同一 Sink 实例服务多个段时，`Skip` 通知各未完成段但不释放，随后 `Replace` 仅调用一次 `Dispose`。 |
| `Freeze_CapturesEarlierSameFrameWritesInTargetChannel_WhileRevertingUnfrozenChannels` | 同帧前序效果写入 `Colors32`（未固化）和 `Vertices`（未固化），后序效果叠加写入 `Colors32` 并固化 `Colors32`：下一帧恢复时保留同帧叠加后的颜色，未固化的顶点回退至 `Original`。 |
| `Freeze_DuringNonSkipInterrupt_ThrowsInvalidOperationException(Replace / Disable / Destroy)` | 3 组参数验证非 `Skip` 中断回调中调用 `context.Freeze` 抛出 `InvalidOperationException`（仅 `Execute` 与 `Skip` 允许固化）。 |
| `Freeze_EdgeCases_ZeroCountNoOp_ZeroChannelThrows_UsesOriginalGlyphMapping` | `channels == 0` 抛 `ArgumentOutOfRangeException`；`count == 0` 为安全空操作；即使 Sink 篡改了运行期 `characterInfo.isVisible` / `vertexIndex`，`Freeze` 仍基于 `Original` 映射安全固化且不污染其他通道（`Uv0`/`Uv2` 独立）。 |

### 2.2 PlayMode 补充测试：`Tests/Runtime/Hosts/AuditHostIntegrationTests.cs`（10 个用例）

附带 `.meta`：`Tests/Runtime/Hosts/AuditHostIntegrationTests.cs.meta`（属于 `TextPipeline.Runtime.Tests`）。

| 用例名 | 验证目标（对应契约与盲区） |
| --- | --- |
| `CrossHostIsolation_InterruptingOrDestroyingOneHostDoesNotAffectOther` | 挂载式 `TextPipeline` 与继承式 `TextPipelineUGUI` 使用相同标签与 `scope=1` 并行运行：实例隔离，销毁其中一个宿主后另一宿主不受中断或释放影响、持续正常推进。 |
| `AttachedHost_ReentrantSetter_RetiresOldFrameAndAppliesOnlyLatestInput` | 补齐已有 `SegmentHostTests` 仅测 UGUI 的盲区：验证挂载式 `TextPipeline` 在 `Execute` 回调内连续重入 `SetOriginalText` 时立即停止旧帧、释放旧实例且仅应用最新文本。 |
| `AttachedHost_DisableDuringPendingExit_CancelsDeferredWrite` / `InheritedHost_DisableDuringPendingExit_CancelsDeferredWrite` | 双宿主在 `Disappearance` 退场等待换文期间被 `enabled = false` 禁用：中断旧退场、单次释放且取消延迟写入（不创建新实例、不覆盖旧文本）。 |
| `AttachedHost_DestroyDuringPendingExit_CancelsDeferredWrite` / `InheritedHost_DestroyDuringPendingExit_CancelsDeferredWrite` | 双宿主在 `Disappearance` 退场等待换文期间被 `Object.Destroy` 销毁：中断旧退场、单次释放且取消延迟写入。 |
| `AttachedHost_ExternalLayoutRebuild_InvalidatesPlanAndRecoversOnRefresh` / `InheritedHost_ExternalLayoutRebuild_InvalidatesPlanAndRecoversOnRefresh` | 双宿主运行期间外部修改 `textMesh.fontSize` 并触发 `ForceMeshUpdate()`（`OnPreRenderText`）：`Redraw()` 返回 `false`，旧计划自动以 `Replace` 退出并释放；调用 `Refresh()` 后重新绑定并恢复运行。 |
| `AttachedHost_DefaultPersistenceAndExplicitModes_RunInExpectedLifecycle` / `InheritedHost_DefaultPersistenceAndExplicitModes_RunInExpectedLifecycle` | 双宿主实机验证：省略 `mode` 默认进入 `Persistence`；显式 `Appearance` 完成后停止推进而 `Persistence` 持续；正常换文在 `Persistence` 之上驱动 `Disappearance` 完成后落地新文本并单次释放全部旧实例。 |

---

## 3. 测试执行环境、真实命令与结果

### 3.1 执行环境

- **Unity 版本**：`2022.3.62f3c1`（运行中的用户 Editor 进程 `PID 51840`，打开场景 `EffectsDemo`，审查期间未关闭 Editor、未切换或保存用户场景）
- **测试入口**：通过项目已安装的 `com.besty.unity-skills` (`3.5.2`) 本地 REST 接口 `http://localhost:8090`（`?expectProject=TextPipeline`，顺序串行执行，避免与任何其他 Unity 测试进程并行）

### 3.2 真实执行命令与结果汇总

| 阶段 | 真实命令 / 接口调用 | Job ID | 耗时 | 总数 | 通过 | 失败 | 跳过 | 结果说明 |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 1. 资源刷新编译 | `POST /skill/asset?expectProject=TextPipeline` `{"action":"refresh"}` | `e0c70b6a` | ~6s | - | - | - | - | 零编译错误，Domain Reload 完成 |
| 2. PlayMode 初次回归（发现 Finding 1） | `TextPipeline.Runtime.Tests`（PlayMode） | `58b9f86c` | 121s | 57 | 54 | 3 | 0 | 3 项销毁用例断言 `Expected: Destroy, But was: Disable`，定位到 Unity `OnDisable` 先于 `OnDestroy` 触发导致活跃宿主无法向 Sink 投递 `InterruptReason.Destroy`（详见第 4 节 Finding 1）。 |
| 3. EditMode 补充测试 | `POST /skill/test?expectProject=TextPipeline` `{"action":"run_by_name","testName":"AuditBuildExecuteTests","testMode":"EditMode"}` | `ba18fae6` | 5s | 13 | 13 | 0 | 0 | **全部通过** |
| 4. EditMode 完整回归 | `POST /skill/test?expectProject=TextPipeline` `{"action":"run","testMode":"EditMode","assemblyNames":["TextPipeline.Editor.Tests"]}` | `b91b8e3e` | 70s | 187 | 187 | 0 | 0 | **全部通过**（含新增 13 例 + 原有 174 例） |
| 5. PlayMode 完整回归 | `POST /skill/test?expectProject=TextPipeline` `{"action":"run","testMode":"PlayMode","assemblyNames":["TextPipeline.Runtime.Tests"]}` | `1b5e11b0` | 175s | 57 | 57 | 0 | 0 | **全部通过**（含新增 10 例 + 原有 47 例） |

---

## 4. 独立审查发现（Findings）

本次代码审查与实测回归**未发现阻塞性（Blocker/Critical）或高危（High）功能缺陷**。核心重构目标——DFS 路由与 BFS 稳定执行序、`(Type, Scope, Mode)` 实例隔离与单次释放、配置继承/遮蔽、`Original/Baseline/Current` 与 `Freeze` 通道、重入中断保护、外部布局失效检测以及双宿主接入——均符合 `build-execute-refactor-plan.md` 契约并在 187 项 EditMode + 57 项 PlayMode 测试中通过验证。

以下记录 3 项**低严重度（Low）契约边界与设计观察**，供原开发者复核决策：

### Finding 1（Low）：活跃 Unity 宿主销毁时 `InterruptReason.Destroy` 实际上不可达

- **涉及文件与行号**：
  - `Runtime/Core/Hosts/TextPipeline.cs` L54-L64（`OnDisable` / `OnDestroy`）
  - `Runtime/Core/Hosts/TextPipelineUGUI.cs` L69-L79（`OnDisable` / `OnDestroy`）
  - `Runtime/Postprocess/Execution/Executor.cs` L173-L209（`Interrupt` / `DrainInterrupts`）
- **最小复现**：
  1. 在 PlayMode 创建活跃且启用的 `TextPipeline` 或 `TextPipelineUGUI`，运行任意 `ITextSink`（例如 `AuditHostIntegrationTests.CrossHostIsolation_InterruptingOrDestroyingOneHostDoesNotAffectOther`）。
  2. 调用 `UnityEngine.Object.Destroy(gameObject)` 并等待一帧。
- **期望与实际**：
  - **契约描述**（`build-execute-refactor-plan.md` §3.3）：`Disable` 表示清理运行状态，`Destroy` 表示释放运行资源。
  - **实际行为**：Unity 在销毁活跃且启用的 `MonoBehaviour` 时，总是先调用 `OnDisable()` 再调用 `OnDestroy()`。`OnDisable()` 立即调用 `_postprocessor.Interrupt(InterruptReason.Disable)`，将 `_plan` 置空并释放所有 Sink；紧接着 `OnDestroy()` 调用 `_postprocessor.Dispose()`（触发 `InterruptReason.Destroy`）时 `_plan` 已为 `null`。因此，实机活跃宿主上的 Sink 收到的中断原因恒为 `InterruptReason.Disable`（随后触发 `Dispose()`），无法收到 `InterruptReason.Destroy`。
- **风险评估**：资源释放本身无泄漏（`Dispose()` 仍严格调用一次，且销毁后 `_executor._disposed = true` 会阻止后续 `Executor.RunAsync`）；但如果业务 Sink 依赖 `reason == InterruptReason.Destroy` 区分“临时禁用”与“永久销毁”，该分支在活跃宿主上永远不会触发。
- **建议修复方向**：
  - 若业务不需要在 `Interrupt` 回调内区分 `Disable` 与 `Destroy`（释放逻辑统一放在 `Dispose()`），建议在契约与 XML 注释中明确说明：Unity 活跃组件销毁时将通过 `OnDisable` 投递 `Disable` 并释放实例，`Destroy` 仅在宿主已禁用且仍持有计划或直接释放 `Executor` 时到达 Sink。

### Finding 2（Low）：`Disappearance` 阶段首轮 `DeltaTime` 非 0，与 `Persistence`/`Appearance` 首轮约定存在细微差异

- **涉及文件与行号**：
  - `Runtime/Postprocess/Execution/Executor.cs` L114-L133（`Step` 与 `AdvanceExit`）
- **最小复现**：
  1. 运行包含 `Persistence` 与 `Disappearance` 的计划（`ExecutorTests.NormalSwitch_PresentsExitOverPersistenceBeforeReleasingAndWriting` 或任意实机退场）。
  2. 在 `Disappearance` 的 `Execute(unit, context)` 中检查 `context.Iteration == 1` 时的 `context.DeltaTime`。
- **期望与实际**：
  - **契约描述**（`build-execute-refactor-plan.md` §3.1）：“首轮时间增量为 0，之后读取 `Time.deltaTime`。”
  - **实际行为**：`Persistence` 与 `Appearance` 在 `Step()` 中通过 `Render(0f)` 启动，首轮 `DeltaTime == 0f`；而 `Disappearance` 在 `AdvanceExit()` 中先于下一帧通过 `Render(_deltaTime())` 与 `Persistence` 同帧推进，因此 `Disappearance` 首轮（`Iteration == 1`）收到的 `DeltaTime` 为 `_deltaTime()`（非 0），`ElapsedTime` 在首轮即等于 `DeltaTime`。
- **风险评估**：对于按帧计数或按 `ElapsedTime >= duration` 判断退场完成的 Sink 影响轻微，但若退场效果假设首帧 `ElapsedTime == 0`（用于显示退场初始态第 0 秒），则会跳过初始态直接前进一帧。
- **建议修复方向**：
  - 若当前设计是有意让退场阶段在切文后的下一帧即按真实 `Time.deltaTime` 推进，建议在契约文档 §3.1 中补充说明“首轮时间增量为 0 仅针对新文本首帧，退场首帧复用当前帧 `deltaTime`”；否则可在 `ExecutionStage` 中对 `Iteration == 0` 的首次 `Tick` 传入 `0f`。

### Finding 3（Low）：双宿主在组件禁用态与销毁态调用 `SetOriginalText` 的行为不对称

- **涉及文件与行号**：
  - `Runtime/Core/Hosts/TextPipeline.cs` L88-L107
  - `Runtime/Core/Hosts/TextPipelineUGUI.cs` L98-L121
  - `Runtime/Core/Hosts/TextPipelinePostprocessor.cs` L24-L28
- **最小复现**：
  1. **销毁态**：对已触发 `OnDestroy` 的 `TextPipeline` 调用 `SetOriginalText("x")`；对已触发 `OnDestroy` 的 `TextPipelineUGUI` 调用 `SetOriginalText("x")`。
  2. **禁用态**：在 PlayMode 将 `enabled = false` 后分别调用两者的 `SetOriginalText("<probe>x</probe>")`。
- **期望与实际**：
  - **销毁态**：`TextPipeline` 会进入 `_postprocessor.Process` -> `_executor.RunAsync`，抛出 `ObjectDisposedException`；而 `TextPipelineUGUI` 因 `CanProcessText` 为 `false` 走 `else` 分支，调用 `_postprocessor.Interrupt(Replace)`（已 `_disposed` 直接返回）并写入 `base.text = input`，不抛异常。
  - **禁用态**：`TextPipeline` 在 `TextPipelinePostprocessor.Process` 中因 `!owner.isActiveAndEnabled` 走 `singleFrame: true` 同步构建并执行一帧（且留下未释放的 `_plan` 直到下次操作或 `OnDestroy`）；而 `TextPipelineUGUI` 不会立即构建效果，而是保留 `_hasPendingText = true` 待重新启用后在 `OnEnable`/`LateUpdate` 处理。
- **建议修复方向**：
  - 如果双宿主被视为等价公共入口，建议在文档中明确两者在禁用/销毁态的预期差异，或在 `TextPipeline` 中补充销毁态守卫（或统一在契约中规定 `SetOriginalText` 仅在未销毁组件上受支持）。

---

## 5. 未核实风险与局限

1. **未在独立 Windows Player 构建中验证**：本次全部 244 项测试（187 EditMode + 57 PlayMode）均在 Unity 2022.3.62f3c1 Editor 下运行，未构建并运行独立 Player，未能核实 Player 端渲染视觉表现及 IL2CPP/裁剪行为。
2. **未覆盖 TMP 体积字形（8 顶点）**：`TextRenderState.cs` 中包含 `isVolumetricText` 8 顶点分支（L100-L101），但当前工程与测试套件未包含体积字形场景，仅验证了常规 4 顶点字符与 Sprite 双材质场景。
3. **未重跑独立性能基线对比**：`TextPipeline.Editor.Tests` 与 `TextPipeline.Runtime.Tests` 中的性能测试已全部通过功能与完整性断言，但本次审查未在无干扰的独立 Player 环境中采集并对比新的微秒级性能基线。
4. **Git 暂存区观察**：审查过程中未执行任何 `git add` / `git commit` / `git reset` 操作，但 `git status` 显示新建测试文件及 `.meta` 已被外部环境/编辑器纳入暂存区；交由原开发者复核后按需整理暂存状态。
