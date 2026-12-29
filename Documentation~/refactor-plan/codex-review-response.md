# Antigravity 测试报告复核

复核基线为包仓库 `a5990a9`（1.2.0）。原报告以 `72a0c5b` 为基线，记录了 EditMode 187/187、PlayMode 57/57。以下结论以当前源码、实际宿主入口和本次测试为准。

## 三项观察

### 1. 活跃宿主销毁时收到 Disable

**接受观察，保留运行行为。** 计划 §3.1、§3.3 要求清理计划、释放资源。现有 [扩展指南](../custom-extensions.md) 已说明活跃宿主的回调顺序。两个宿主在 `OnDisable` 中中断旧计划并释放实例，随后 `OnDestroy` 释放执行器。给同一单元再发一次 `Destroy` 会重复通知。

报告记录初跑有三处期望 `Destroy` 的失败。复核基线中对应断言接受两种原因，无法发现活跃宿主跳过禁用清理的回归。本次收紧双宿主隔离及退场中销毁用例，核对一次 `Disable`、一次释放，并保留另一宿主继续执行和挂起写入取消的检查。另测已禁用的外挂组件重新写入后销毁，仍持有的预览计划实际收到一次 `Destroy` 并释放一次。

### 2. Disappearance 首轮的 DeltaTime

**接受文档歧义，保留时钟行为。** 计划 §3.1 的零增量对应新文本计划首次渲染。正常换文时 `Executor.AdvanceExit` 先建立退场阶段并返回，避免同帧重复推进 Persistence。下一帧才首次执行 Disappearance，两个阶段共享本帧增量。若把每个阶段的第一轮都清零，退场会漏算一帧。

在 `ExecutorTests.NormalSwitch_PresentsExitOverPersistenceBeforeReleasingAndWriting` 中保留原有顺序、释放与写入断言，增加固定帧长下的时钟快照。Persistence 应依次得到 0、0.25、0.25 秒，Appearance 首轮为 0，Disappearance 两轮各为 0.25 秒。已在扩展指南说明。

### 3. 禁用及销毁后的 SetOriginalText

**禁用差异成立，保留两种宿主既有语义。** 用真实 Canvas、TMP 和 `ITextPipeline.SetOriginalText` 验证。禁用外挂组件后写入会同步预览一次，下一帧不推进。继承宿主禁用期间连续写两次，不创建效果实例，重新启用后只处理最新请求，即使 `processTextOnEnable` 关闭也如此。已补充 [集成指南](../integration-guide.md)。

**接受销毁后写入问题，修正报告的异常推断。** 保留接口引用，销毁活跃宿主所在 GameObject，等一帧并确认 Unity 对象已销毁，再调用 setter。修复前 Audit PlayMode 12/14 通过，两个新用例均捕获到 `MissingReferenceException`。外挂路径在 `Application.IsPlaying` 失败，继承路径在 `IsActive()` 失败。两个入口在访问这些 Unity API 前都已经给母本赋值。报告推测的外挂抛 `ObjectDisposedException`、继承继续写 `base.text` 未在本次 Editor 运行中复现。

按计划 §3.1 的销毁后拒绝写入约定，两个 setter 现在先检查 Unity 对象是否已销毁，再修改任何字段。销毁后统一抛出 `ObjectDisposedException`。测试同时检查原母本不变、没有新建 Sink。已更新接口注释和集成指南。

## Audit 覆盖与回归中发现的问题

原有 23 项 Audit 全部保留。EditMode 的 13 项检查配置继承与回退、跨阶段绑定、方法锚点与截断、换文及中断重入、共享实例释放、Freeze 与顶点恢复。其中方法用例的两个方法处于不同层级，同一字符位置按广度优先遍历，`SourceOrder` 因此逆序。该断言不能证明同层同位置的排序。PlayMode 的 10 项覆盖双宿主隔离、重入、退场中断、布局失效及三阶段执行，另增加上述 4 项入口用例。

首次完整 PlayMode 为 69/70。唯一失败来自 `EffectsDemoTests.ComboDialogueRevealsFullHighlightedPrefixWithoutZeroAlphaFreeze`。包内样例与项目实际导入的 `Assets/Samples/Text Pipeline/1.1.0/Effects Demo` 都在标题外保留 TMP 粗体标签。原断言却在 `tmp.text` 上匹配无标签前缀。改为同时检查源文本中的 `<b>Quest Ready:</b>` 和 `tmp.GetParsedText()` 中的原可读前缀，保留逐字显现、颜色、透明度及跳过效果的断言。未修改样例或渲染代码。

## 本次回归结果

使用项目指定的 Unity 2022.3.62f3c1，在没有打开此项目的编辑器实例时以 `-batchmode -nographics -runTests` 串行执行。表中路径相对 Unity 项目根目录，XML 为本机日志。两个程序集的用例数量已随版本变化，本次另加 4 项 PlayMode。

| 执行范围 | 通过 / 总数 | 结果文件 |
| --- | ---: | --- |
| 修改生产代码前，仅 AuditHostIntegrationTests | 12/14 | `Logs/CodexAuditBefore.xml` |
| TextPipeline.Editor.Tests，含 Audit 13/13 | 223/223 | `Logs/CodexReviewEditMode.xml` |
| TextPipeline.Runtime.Tests 首轮，含 Audit 14/14 | 69/70 | `Logs/CodexReviewPlayMode.xml` |
| 仅修正示例测试后重跑 TextPipeline.Runtime.Tests，含 Audit 14/14、EffectsDemo 4/4 | 70/70 | `Logs/CodexReviewPlayModeFinal.xml` |

两组最终结果均无失败、跳过或不确定项。现有程序集内的性能用例随套件运行，未单独做性能基准。未改 Registry、`ITextSink` / `TextSink` 命名或包版本。

## 待验证与限制

- **独立 Windows Player 未验证。** 本机有 Windows Mono 支持，未安装对应 IL2CPP 变体。当前 Unity Test Framework 的普通 Player 流程会自动启动构建产物，未确认能在不干扰用户桌面的情况下后台运行。本次未构建或启动独立 Player，未验证裁剪、IL2CPP 或独立窗口中的显示效果。
- **真实 8 顶点字形未验证。** `TextRenderState_VolumetricCharacterFreezesEightVertices_AndRejectsOutOfBoundsGlyphMapping` 已通过。该用例通过反射设置体积标志并构造 8 顶点缓冲，仅验证冻结和越界保护。当前 TMP 常规路径生成 4 顶点字形，未验证真实 8 顶点字形的生成和显示。
