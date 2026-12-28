# 故障排查手册

按「症状 → 根因 → 排查与解决」快速定位 **Text Pipeline** 使用中的常见问题。

| 症状 | 常见根因 | 解决方法 |
| --- | --- | --- |
| 编译报错找不到 `Superpower` 命名空间或 DLL | 项目未安装隐式依赖 `com.dotline.superpower` | 在 `Packages/manifest.json` 配置 OpenUPM `scopedRegistries`（scope `com.dotline`）并添加 `"com.dotline.superpower": "1.0.1"`，见 [快速上手](quick-start.md#1-配置依赖并安装包)。 |
| 运行时抛出 `InvalidOperationException`：`解析到了未在 TextPipelineSettings 的 Sink Sequence 中配置的 Sink 类型` | 文本引用了已注册标签，但对应 Sink 类型未加入 **Sink Sequence** | 打开 **Edit > Project Settings > Text Pipeline**，把报错列出的全部类型加入 **Sink Sequence**，再重新运行。 |
| 运行时抛出 `KeyNotFoundException`（来自 `SortSources`） | 宿主对象或其子层级挂了 `ITextSource` 组件，但该类型未加入 **Source Sequence** | 打开 **Edit > Project Settings > Text Pipeline**，在 **Source Sequence** 添加缺失的 Source 类型。 |
| 标签原文显示 | 标签名未注册或无法识别 | 核对大小写和所属程序集。自定义程序集需调用 `MarkupRegistry.RegisterMarkups` 一次性注册全部 Sink 程序集。 |
| 标记消失但自身效果未执行 | 已注册标签的语法、属性或方法契约无效 | 用独立 TMP 组件对预处理后的原文排版，通过 `TextInfoMarkupParser.Analyse(source, label.textInfo).Model.Diagnostics` 检查首轮字符位置、类型和必填项。 |
| 抛出 Invalid TMP mapping | 标记内存在不连续或越界的原文映射 | 将 TMP 富文本移到标记外部或块正文内，如 `<wave><b>A</b></wave>`。 |
| 进入 Play 或构建时抛出 `BuildFailedException`：`存在多个同名 Resources 配置` | 工程内有 2 个及以上路径以 `/Resources/Text TextPipeline Settings.asset` 结尾的资产（常见于导入了带配置的示例包） | 在 Project 搜索 `t:TextPipelineSettings`，仅保留一份（若想沿用某份配置，先在它的 Inspector 点击 **将此配置导入 Project Settings**，再删掉多余副本）。 |
| 进入 Play 或构建时抛出 `BuildFailedException`：`烘焙路径已被其他资产占用` | `Assets/Resources/Text TextPipeline Settings.asset` 路径下存在非 `TextPipelineSettings` 类型的资产 | 移动或删除占用了该路径的其他资产后重新烘焙。 |
| 直接修改 `ProjectSettings/TextPipelineSettings.asset` 后改动丢失 | Unity 打开时 `TextPipelineProjectSettings.instance` 缓存在内存，下次烘焙会覆盖磁盘 | 始终通过 **Edit > Project Settings > Text Pipeline** 或 `TextPipelineProjectSettings` / `ImportFrom` API 修改。 |
| 预处理生成的 `[[wave]]` 简写没有被展开为动画 | 1. `Source Sequence` 顺序颠倒（`DemoMarkupSource` 排在 `DemoVariablesSource` 前面）<br/>2. `ITextSource` 是在管线首次扫描**之后**才动态添加的 | 1. 在 **Source Sequence** 中将展开变量/生成简写的 Source 排在前面。<br/>2. 确保所有 Source 在宿主 `Awake` / 首次 `SetOriginalText` 之前已挂载（即使处于未激活子对象上）。 |
| 给 `TextPipelineUGUI` 调用 `SetText(...)` 或 `SetCharArray(...)` 不触发效果 | 这两个 TMP 方法不经过重写的 `virtual string text` setter | 改用 `label.text = ...` 或 `SetOriginalText(...)`。 |
| 传了 `CoroutineType.Parallel` 但多段还是串行执行 | `TextSegment.DoEffect` 的 `coroutineType` 参数在 **1.1.1** 中未被实现读取 | 参考 `ParallelRevealSink` 或 [自定义扩展开发指南](custom-extensions.md#33-协程-sink-模式-b交错并行调度)，手动持有 `IEnumerator[]` 并每帧 `MoveNext()`。 |
| 字体、字号或文本框宽度变化后动画顶点偏移 / 飞出 | 持续动画仍沿用变更前采集的 `_original` 网格快照 | 在布局或字体变更后调用 `pipeline.Refresh()` 重新绑定字符范围并重启协程重建基准快照。 |
| 中文显示为方块，或 `&<` / `&>` / `&&` 屏幕仍显示了 `&` | 1. TMP 使用了不包含中文字形的默认英文字体<br/>2. **1.1.1** 解析器仅跳过转义诊断，未执行反转义 | 1. 更换含所需字形的 TMP SDF 字体资产。<br/>2. 如需显示字面 `<`/`>`/`&`，通过预处理 Source 或 TMP 富文本方案处理，详见 [词法与语法](language-design/Lexical%20Structure.md)。 |
| `TextPipelineUGUI` 在编辑态看不到动画 | 为防止编辑态误跑协程，`TextPipelineUGUI.StartSinkCoroutine` 在 `!Application.IsPlaying(this)` 时直接返回 | 属于预期设计：编辑态仅展示去标签后的静态预览，按 **Play** 查看协程动画。 |
| 升级包后示例行为与新文档不一致 | `Assets/Samples/Text Pipeline/<旧版本>/` 保存的是导入时的副本，不会随包升级自动覆盖 | 在 Package Manager 重新导入最新 **Effects Demo**，并确认未产生重复的 `Text TextPipeline Settings.asset`。 |
| `TextPipeline.OnOriginalTextChange` 收不到通知 | `TextPipeline` 当前仅在未调用的 `OriginalText` `private set` 中触发该委托 | 若需监听母本变更，优先使用 `TextPipelineUGUI`，或在业务层封装提交方法。 |
| 注册自定义 `.asmdef` 后原有 `Assembly-CSharp` 的 Sink 消失了 | `MarkupRegistry.RegisterMarkups` 会**先清空整张注册表**再按参数重建 | 调用时必须一次性传入包含**所有**业务 Sink 的程序集列表（含 `Assembly-CSharp`、`TextPipeline` 与自定义 `.asmdef`）。 |
| Console 警告 `无法解析类型: ...（可能已被删除或重命名）` | 配置资产中仍残留已改名或已删除的 Sink/Source 程序集限定名 | 打开 **Edit > Project Settings > Text Pipeline**，移除显示 `Missing:` 的条目并重新烘焙。 |
| 同一对象上多个持续动画互相覆盖 / 闪烁 | 多个 Sink 各自每帧用自己的快照覆写 `meshInfo.vertices` 或 `colors32` | 将独立持续效果拆分到不同 TMP 对象，或在业务 Sink 之间统一基础快照与帧末提交层。 |

未找到你的问题？请检查 [架构与运行时原理 — 当前边界与已知行为](architecture.md#8-当前边界与已知行为) 或对照 [testing.md](testing.md) 编写最小复现用例。
