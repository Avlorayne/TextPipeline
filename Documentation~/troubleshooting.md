# 故障排查手册

按「症状 → 常见根因 → 解决方法」快速定位 **Text Pipeline**（`2.1.0`）的常见问题。

| 症状 | 常见根因 | 解决方法 |
| --- | --- | --- |
| 编译报错找不到 `Superpower` 命名空间或 DLL | 项目未安装隐式依赖 `com.dotline.superpower` | 在 `Packages/manifest.json` 配置 OpenUPM `scopedRegistries`（scope `com.dotline`）并添加 `"com.dotline.superpower": "1.0.1"`，见 [快速上手](quick-start.md#1-配置依赖并安装包)。 |
| 标签原样显示在屏幕上 | 标签未注册、大小写不匹配或所属类型未实现 `ITextSink` | 核对标签名是否符合小写标识符规则；确认 Sink 类非抽象、非泛型定义且实现了 `ITextSink`；若位于自定义 `.asmdef`，请检查是否已调用 `MarkupRegistry.RegisterMarkups`。 |
| 注册自定义 `.asmdef` 后原有 `Assembly-CSharp` 的 Sink 消失 | `MarkupRegistry.RegisterMarkups` 成功后会整体替换注册表 | 每次调用必须一次性传入包含**所有**业务 Sink 的程序集列表（含 `Assembly-CSharp`、`TextPipeline` 与自定义 `.asmdef`）。 |
| 注册时抛出 `InvalidOperationException: Duplicate ...` | 存在重名的 `[Markup]`、`[MarkupProperty]`、`[MarkupMethod]` 或 `[MarkupParam]` | 修复重复名称后重新编译；冲突批次不会覆盖先前已发布的有效索引。 |
| 标记被剔除了，但效果没有执行 | 已注册标签的语法、属性/参数类型或 `allowDefault = false` 契约校验失败 | 用独立 TMP 组件对预处理后的作者文本排版，检查 `TextInfoMarkupParser.Analyse(source, label.textInfo).Model.Diagnostics` 输出的位置、类别与消息。 |
| 抛出 `ArgumentException: Invalid TMP mapping` | 单个自定义标记字符范围内部被 TMP 富文本打断或越界 | 将 `<b>`、`<color>` 等 TMP 富文本移到自定义标记外部或块正文内部，例如 `<wave><b>A</b></wave>`。 |
| 抛出 `KeyNotFoundException`（来自 `SortSources`） | 宿主或其子层级挂了 `ITextSource`，但未加入 **Source Sequence** | 打开 **Edit > Project Settings > Text Pipeline**，将缺失的 Source 类型加入 **Source Sequence**。 |
| 预处理简写（如 `[[wave]]`）未被展开 | 1. `Source Sequence` 顺序颠倒（`DemoMarkupSource` 排在 `DemoVariablesSource` 之前）<br/>2. `ITextSource` 在宿主首次扫描之后才动态 `AddComponent` | 1. 将变量替换/生成简写的 Source 排在前面。<br/>2. 确保所有 Source 在宿主 `Awake` / 首次 `SetOriginalText` 之前已挂载（可处于未激活子对象上）。 |
| 进入 Play 或构建时抛出 `BuildFailedException`：存在多个同名 Resources 配置 | 工程内有 2 个及以上路径以 `/Resources/Text TextPipeline Settings.asset` 结尾的资产 | 在 Project 搜索 `t:TextPipelineSettings` 并仅保留一份；如需保留某份顺序，先在其 Inspector 点击 **将此配置导入 Project Settings**，再删除多余副本。 |
| 进入 Play 或构建时抛出 `BuildFailedException`：烘焙路径已被其他资产占用 | `Assets/Resources/Text TextPipeline Settings.asset` 路径下存在非 `TextPipelineSettings` 类型资产 | 移动或删除占用了该路径的其他资产后重新烘焙。 |
| 直接修改 `ProjectSettings/TextPipelineSettings.asset` 后改动丢失 | Unity 运行期间 `TextPipelineProjectSettings.instance` 缓存在内存，下次烘焙会覆盖磁盘 | 始终通过 **Edit > Project Settings > Text Pipeline** 或 `TextPipelineProjectSettings` / `ImportFrom` API 修改。 |
| 调用 `TextPipelineUGUI.SetText(...)` 或 `SetCharArray(...)` 不触发效果 | 这两个 TMP 方法不经过重写的 `virtual string text` setter | 改用 `label.text = ...` 或 `SetOriginalText(...)`。 |
| 销毁对象后通过缓存引用写入报错 `ObjectDisposedException` | 2.0.0 起对已销毁宿主调用 `SetOriginalText` 会显式抛异常并保持母本不变 | 写入前检查宿主 `!= null`，或在对象禁用/销毁时解除外部持有。 |
| `mode` 选项不生效 | 值大小写错误、拼写错误或同一标签内重复书写 | 使用全小写且区分大小写的 `appearance`、`persistence` 或 `disappearance`，每个标签最多写一次。 |
| 逐段动画同时启动，没有按顺序等待 | 执行器会同步调用同一阶段所有未完成单元，不自动串联 | 在 Sink 中通过 `context.Segments` 检查 `other.Sink == this && other.SourceOrder < unit.SourceOrder && context.IsPending(other)`。 |
| 效果只在首帧出现，或下一帧被清空 | 未调用 `context.Freeze(...)` 固化修改，每帧都会从基线恢复 | 一次性效果需显式调用 `context.Freeze(segment, TextChannels.Colors32)` 等固化目标通道；持续动画每帧按 `context.ElapsedTime` 计算。 |
| 多个效果互相覆盖 | 同一阶段或跨阶段同时修改了同一通道 | 检查 `mode` 阶段顺序（`Persistence` → `Appearance` → `Disappearance`）、同阶段外内嵌套顺序，以及位移/着色是否采用了叠加写法。 |
| 外部修改字体/字号/框宽后效果停止 | `TextRenderState` 检测到 `OnPreRenderText` 或底层数组变动，已使旧快照失效 | 布局稳定后调用 `Refresh()` 重新绑定。 |
| 编辑态没有跨帧动画 | 编辑态（以及禁用的 `TextPipeline`）仅执行单帧预览 | 在 Play 模式下验证跨帧动画。 |
| 中文显示为方块，或 `&<` / `&>` / `&&` 屏幕仍显示 `&` | 1. TMP 使用了不含中文字形的默认英文字体<br/>2. **2.1.0** 解析器仅跳过转义诊断，未执行反转义替换 | 1. 更换含所需字形的 TMP SDF 字体资产。<br/>2. 如需显示字面 `<`、`>`、`&`，通过预处理 Source 或 TMP 富文本方案处理。 |
| 升级包后示例行为与新文档不一致 | `Assets/Samples/Text Pipeline/<旧版本>/` 保存的是导入时的副本，不会随包升级自动更新 | 在 Package Manager 重新导入最新 **Effects Demo**，并确认未产生重复的 `Text TextPipeline Settings.asset`。 |
| `TextPipeline.OnOriginalTextChange` 收不到回调 | `TextPipeline.SetOriginalText` 直接写入私有字段，未触发该委托 | 需要监听母本变更时优先使用 `TextPipelineUGUI`，或在业务层封装提交入口。 |

未找到你的问题？请参阅 [架构与运行时原理 — 当前边界与已知行为](architecture.md#8-当前边界与已知行为) 或参照 [测试指南](testing.md) 编写最小复现用例。
