# 项目集成与配置指南

本指南面向将 **Text Pipeline**（`2.1.0`）接入 Unity 项目的客户端程序，涵盖宿主组件选型、生命周期与换文控制、预处理链、项目配置与自动烘焙、自定义 `.asmdef` 注册以及性能建议。

## 1. 宿主组件选型：`TextPipeline` vs `TextPipelineUGUI`

两种宿主均实现 `ITextPipeline`，并共用 `TextPipelinePostprocessor`、配置系统、`ITextSource` 与 `ITextSink`：

| 对比维度 | `TextPipeline`（独立挂载组件） | `TextPipelineUGUI`（TMP 派生组件） |
| --- | --- | --- |
| 基类与添加方式 | `MonoBehaviour`，挂载在 `TMP_Text` 所在对象或其父对象上，绑定 `textMesh` | `TextMeshProUGUI`，通过 **Add Component > UI > Text Pipeline (TMP)** 添加 |
| 适用场景 | 既有场景 / Prefab 不便替换组件，或需要绑定 3D `TextMeshPro` | **新 UI 首选**；直接通过 `TMP_Text.text` 无侵入驱动管线 |
| 调用入口 | `SetOriginalTextSimply(text)` / `SetOriginalText(...)` | 同左，并额外支持 `tmpText.text = text` |
| `OriginalText` 与 `text` | `OriginalText` 为母本；`textMesh.text` 为显示文本 | `OriginalText` 为母本；`text` getter 返回显示文本，setter 转发至 `SetOriginalText(value)` |
| 同一对象混用 | — | **禁止**在同一物体上再挂 `TextPipeline` |
| `SetOriginalText` 返回值 | 返回 `_textCache`（预处理后、去标签前的作者文本） | 若请求被挂起则返回归一化后的 `input`，立即执行则返回 `_textCache`（同样含自定义标签） |
| `OnOriginalTextChange` | 字段已声明，但当前 `SetOriginalText` / `Refresh` **不会触发**它（仅在未调用的 `OriginalText` `private set` 内调用） | 母本发生实际变化时自动触发（`Refresh` 且母本未变时不触发） |
| 未激活 / 未就绪 / 重入 | 禁用后调用仍执行单帧预览，计划保留至被替换、停止或销毁 | 未就绪（未 `Awake` / 未激活 / `font == null` / `canvas == null`）或处于重入时保留最新请求，待 `OnEnable` 或 `LateUpdate` 执行 |
| 首轮 TMP 排版 | 完整 `ForceMeshUpdate()`（两次完整排版） | 默认轻量 `ParseInputText()`（一次完整排版）；设了 `textPreprocessor` 或 `Linked` 溢出模式时回退至完整首轮排版 |
| `Source.PreProcess` 返回 `null` | 自动 `?? string.Empty` | 自动 `?? string.Empty` |
| 播放控制 | `StopEffects()` / `SkipEffects()` / `Redraw()` | 同左 |
| 禁用与销毁 | 禁用时中断旧计划并释放实例；销毁时释放剩余资源 | 同左 |
| 销毁后写入 | 通过保留引用调用 `SetOriginalText` 抛出 `ObjectDisposedException`，母本不变 | 同左 |
| 编辑态预览 | 仅执行单帧预览 | 同左 |

### 1.1 `TextPipelineUGUI` 旁路与空值规则

- `text` setter 调用 `SetOriginalText(value)`；管线内部写入作者文本与正式显示文本时直接操作 `base.text`，保留 TMP 内部输入状态与 dirty 标记且避免递归。
- **旁路方法**：TMP 的 `SetText(...)` 与 `SetCharArray(...)` **不会经过**重写的 `virtual string text` setter，因此不会触发管线。需要走管线时请使用 `.text = ...` 或 `SetOriginalText(...)`。
- 传入 `null` 会被归一化为 `string.Empty`。

### 1.2 接入代码示例

```csharp
using TMPro;
using UnityEngine;
using PipelineComponent = TextPipeline.TextPipeline;

public sealed class DialogueView : MonoBehaviour
{
    [SerializeField] private PipelineComponent legacyPipeline;
    [SerializeField] private TMP_Text uguiPipelineText; // 实际挂载 TextPipelineUGUI

    public void Show(string authoredText)
    {
        if (legacyPipeline != null)
            legacyPipeline.SetOriginalTextSimply(authoredText);

        if (uguiPipelineText != null)
            uguiPipelineText.text = authoredText;
    }

    public void ReplayCurrent()
    {
        legacyPipeline?.Refresh();
        if (uguiPipelineText is TextPipeline.TextPipelineUGUI ugui)
            ugui.Refresh();
    }

    public void SkipOrStop(bool skipToEnd)
    {
        if (legacyPipeline != null)
        {
            if (skipToEnd) legacyPipeline.SkipEffects();
            else legacyPipeline.StopEffects();
        }
    }
}
```

> 两者均可调用 `SetOriginalText(text, withPreProcessing, withPostProcessing)` 独立开关预处理或后处理；关闭后处理时，预处理后的文本直接写入 TMP 显示。

## 2. 生命周期、换文与播放控制

1. **启用自动处理**：两者默认 `processTextOnEnable = true`，启用时会以当前 `originalText` 重新执行管线。若由对象池或业务初始化逻辑在启用后立刻写入新文本，建议将 `processTextOnEnable` 设为 `false`，避免多余地处理一次空文本或旧文本。
2. **退场与换文排队**：正常换文时，旧文本的 `Appearance` 阶段被中断，若存在 `Disappearance` 阶段则先播放退场，待退场完成后再写入新文本。退场期间再次写入会取消中间请求，只保留最新写入。`StopEffects()` 会终止退场、取消待写入文本并保留当前画面。`SkipEffects()` 同步呈现当前入场或退场的终态，`Persistence` 继续播放。跳过退场后，待写入文本在下一帧接管。
3. **重入保护**：在 `Source.PreProcess` 或 Sink 回调中再次调用 `SetOriginalText` 时，宿主不会在当前回调栈内销毁仍在运行的 Sink 或覆写 TMP 网格。旧请求会被标记淘汰，新请求在安全边界（`TextPipelineUGUI` 为当前处理结束或下一帧）执行。
4. **禁用与销毁**：禁用（`OnDisable`）会中断并释放当前执行计划，重新启用时按 `processTextOnEnable` 决定是否重跑母本（`TextPipelineUGUI` 若有挂起的待处理请求会优先执行）。由于 Unity 销毁启用对象时先调 `OnDisable` 再调 `OnDestroy`，已收到 `Disable` 的单元不会再收到 `Destroy`。
5. **`Refresh()` 与 `Redraw()`**：
   - `Refresh()` 始终从保存的 `originalText` 重跑预处理、解析与构建（不会反读 `textMesh.text`），适合外部变量变更或 TMP 布局重建后重新绑定。
   - `Redraw()` 仅在当前执行计划和 `TMP_TextInfo` 仍有效且执行器空闲时重新上传网格，不推进时钟也不重放方法标记；失效或忙碌时返回 `false`。

## 3. 接入预处理链（`ITextSource`）

预处理用于在标记解析前执行纯字符串变换（变量替换、本地化查表、简写展开为标准标签等）：

1. 实现 `ITextSource`（通常为 `MonoBehaviour`），挂载在宿主对象**自身或其子对象**上（扫描时 `includeInactive = true`）。
2. **确保所有 Source 在首次扫描前已挂载**：两个宿主都会缓存首次收集的 `_textSources` 数组，运行期动态 `AddComponent` 的 Source 不会被重新发现。
3. 打开 **Edit > Project Settings > Text Pipeline**，将所有用到的 Source 类型加入 **Source Sequence** 并按执行顺序从上到下排列。
   - **重要**：若物体层级挂了未出现在 **Source Sequence** 中的 `ITextSource` 组件，排序时 `Settings.TextSources[type]` 会抛出 `KeyNotFoundException`。
4. 在 `PreProcess(string text)` 中返回处理后的字符串（返回 `null` 会被宿主归一化为 `string.Empty`）。

## 4. 项目配置与运行时自动烘焙

### 4.1 两份配置资产的分工

| 资产路径 | 角色 | 编辑方式 |
| --- | --- | --- |
| `ProjectSettings/TextPipelineSettings.asset` | 编辑态主配置（`TextPipelineProjectSettings` 单例） | 通过 **Edit > Project Settings > Text Pipeline** 编辑，支持拖拽排序与 Undo/Redo |
| `Assets/Resources/Text TextPipeline Settings.asset` | 运行时烘焙产物（`TextPipelineSettings` SO） | **只读**，由烘焙器自动写入；运行期经 `TextPipelineSettings.Instance` 加载 |

> 资源文件名精确为 `"Text TextPipeline Settings"`（包含两个 `Text`），请勿手动重命名。

### 4.2 烘焙时机

`TextPipelineSettingsBaker` 在以下时机自动或手动同步两份配置：

- **进入 Play Mode 前**（`PlayModeStateChange.ExitingEditMode`）：失败时会取消进入 Play 并打印异常。
- **构建 Player 前**（实现 `IPreprocessBuildWithReport`，`callbackOrder = int.MinValue`，覆盖脚本调用的 `BuildPipeline.BuildPlayer`）。
- **手动触发**：Project Settings 页面底部的 **烘焙运行时配置** 按钮，或菜单 **Tools > Text Pipeline > Bake Runtime Settings**。

### 4.3 迁移、冲突与 Domain Reload

- **旧资产原地迁移**：项目首次打开设置或首次烘焙时，若工程中存在**唯一**一个以 `/Resources/Text TextPipeline Settings.asset` 结尾的旧配置，会自动导入其顺序到 Project Settings，并在后续烘焙时原地更新该文件（保留 GUID）。
- **多份同名资产阻断**：若存在 **2 个及以上** 匹配的 `/Resources/Text TextPipeline Settings.asset`，烘焙会抛出 `BuildFailedException` 阻断 Play 和构建。请在 Project 搜索 `t:TextPipelineSettings`，只保留一份（可在需要保留顺序的那份 Inspector 点击 **将此配置导入 Project Settings** 后再删除多余副本）。
- **路径占用**：若 `Assets/Resources/Text TextPipeline Settings.asset` 路径下存在非 `TextPipelineSettings` 类型资产，同样会抛出 `BuildFailedException`。
- **禁用 Domain Reload**：`TextPipelineSettings` 在 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` 重置 `_instance` 并清理字典缓存。
- **不要直接手改磁盘文件**：Unity 运行期间 `TextPipelineProjectSettings.instance` 缓存在内存中，直接编辑磁盘文件可能在下一次烘焙时被内存单例覆盖。
- **配置范围**：Project Settings 仅配置 `ITextSource` 执行顺序；`ITextSink` 通过 `[Markup]` 自动注册，无需在此列举。残留已删除/重命名的类型全名时，`TextPipelineSettings` 会打印警告并跳过该条目。

## 5. 自定义 `.asmdef` 程序集注册

运行时（`BeforeSceneLoad`）默认**只自动扫描两个程序集**：

1. `Assembly-CSharp`
2. `TextPipeline` 运行时程序集（`typeof(global::TextPipeline.ITextSink).Assembly`）

> 编辑态的 `MarkupEditorRegistryHelper.EnsureInitialized()` 会额外扫描所有引用了 `TextPipeline` 运行时程序集的用户程序集（跳过 `System`、`Unity*` 与测试程序集；若存在重名冲突则逐个回退跳过）。但**运行时不会执行该扫描**，因此自定义 `.asmdef` 仍必须在启动阶段显式注册：

```csharp
using System;
using System.Linq;
using TextPipeline.Postprocess;
using UnityEngine;

public static class GameTextMarkupBootstrap
{
    private static readonly string[] TargetAssemblies =
    {
        "Assembly-CSharp",
        typeof(global::TextPipeline.ITextSink).Assembly.GetName().Name,
        "Game.UI.TextEffects" // 替换为你的自定义程序集名
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterAllMarkups()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && TargetAssemblies.Contains(a.GetName().Name));
        MarkupRegistry.RegisterMarkups(assemblies);
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    private static void RegisterAllMarkupsInEditor()
    {
        if (!Application.isPlaying)
            RegisterAllMarkups();
    }
#endif
}
```

> **每次注册必须传入完整程序集集合**。`MarkupRegistry.RegisterMarkups` 在新批次构建成功后原子替换两个索引，只传新增程序集会令其他模块中的 Sink 在后续分析中丢失。若出现重名冲突，调用抛出 `InvalidOperationException` 并保留原批次；已绑定的文档继续引用构建时的原声明。禁用 Domain Reload 时请确保每次进入 Play 都执行注册。

## 6. 性能与多效果协同建议

- **避免高频重复提交**：开启后处理时，常规 `TextPipelineUGUI` 执行一次轻量 `ParseInputText()` 和一次正式 `ForceMeshUpdate()`；外挂式 `TextPipeline`、配置了 `textPreprocessor` 或 `Linked` 溢出的 UGUI 仍执行两次完整排版。两种路径都会重新解析建树并重建所有 Sink 实例，不要每帧重复赋值相同的 HUD 文本。
- **注意渲染回调差异**：轻量路径不为含自定义标记的作者文本生成网格，`OnPreRenderText` 只会收到正式排版。若外部系统依赖首轮回调，请使用外挂式 `TextPipeline` 或启用兼容性路径。
- **截断边界**：在 `Truncate` / `Ellipsis` 模式下，被截掉的内容、自动省略号与终止符均不参与效果，位于截断点及之后的方法标记不会触发。
- **布局变更后重建**：TMP 外部重新排版会使旧快照自动失效（停止后续帧更新），请在布局稳定后调用 `Refresh()` 重新绑定；仅需重传有效帧时可调用 `Redraw()`。
- **值类型装箱**：属性 Getter 返回 `object`，值类型读取与方法参数传递仍可能发生装箱；语义分析阶段已将方法实参预绑定为位置数组，Build 与执行期直接复用。

## 7. 上线前检查清单

- [ ] `Packages/manifest.json` 已配置 OpenUPM scope `com.dotline` 与 `com.dotline.superpower: 1.0.1`。
- [ ] 全项目仅保留一份 `*/Resources/Text TextPipeline Settings.asset`。
- [ ] 宿主及其子层级挂载的全部 `ITextSource` 均已加入 **Source Sequence** 且顺序正确。
- [ ] 若 Sink 写在自定义 `.asmdef` 中，启动引导已一次性传入**所有**包含 Sink 的程序集调用 `MarkupRegistry.RegisterMarkups`。
- [ ] 使用 `TextPipelineUGUI` 的业务代码均通过 `.text = ...` 或 `SetOriginalText(...)` 更新文本，未误用 `SetText` / `SetCharArray`。
- [ ] 若关闭了 `processTextOnEnable`，业务代码在正确时机显式提交了初始文本。
