# 项目集成与配置指南

本指南面向将 **Text Pipeline** 接入 Unity 项目的客户端程序员，覆盖宿主组件选型、生命周期、预处理链、配置与自动烘焙、以及自定义 `.asmdef` 程序集注册。

## 1. 宿主组件选型：`TextPipeline` vs `TextPipelineUGUI`

包提供两种共享同一套后处理核心（`TextPipelinePostprocessor`）、配置、Source 与 Sink 的宿主入口，均实现 `ITextPipeline` 接口。

| 对比维度 | `TextPipeline`（独立挂载组件） | `TextPipelineUGUI`（TMP 派生组件） |
| --- | --- | --- |
| 基类与添加方式 | `MonoBehaviour`，挂在 `TMP_Text` 对象或其父对象上，设置 `textMesh` | `TextMeshProUGUI`，通过 **Add Component > UI > Text Pipeline (TMP)** 添加 |
| 适用场景 | 既有场景 / Prefab 不便替换 TMP 组件；或需要绑定非 UGUI 的 `TextMeshPro` | **新 UI 首选**；希望直接通过 `TMP_Text.text = ...` 无侵入驱动管线 |
| 外部调用方式 | `pipeline.SetOriginalTextSimply(text)` / `SetOriginalText(...)` | 同上，且额外支持 `tmpText.text = text` |
| `OriginalText` 与 `text` | `OriginalText` 为母本；`textMesh.text` 为显示文本 | `OriginalText` 为母本；`text` getter 返回显示文本，setter 先调 `base.text` 再提交母本 |
| **同一对象混用** | — | **禁止**再额外挂载 `TextPipeline` 组件 |
| `SetOriginalText` 返回值 | 返回 `_textCache`（**预处理后、去标签前**的作者文本） | 挂起未执行时返回 `input`，执行完成后返回 `_textCache`（同样**含自定义标签**） |
| `OnOriginalTextChange` 触发 | **仅定义在 `private set` 属性中，当前 `SetOriginalText` / `Refresh` 并不会触发** | 当母本内容发生变化时由 `SetOriginalText` 自动触发（`Refresh` 不变时不触发） |
| 未激活 / 重入处理 | 调用 `SetOriginalText` 会立即执行（未检查 `IsActive`） | 未就绪（未 Awake / 未激活 / `font == null` / `canvas == null`）或重入时保留最新请求，待 `OnEnable` 或 `LateUpdate` 执行 |
| `StopEffects()` / 禁用 | 禁用 `TextPipeline` 会停止 Sink 协程且不影响 `textMesh` 可见性 | `StopEffects()` 只停协程、文字保持可见；禁用组件会同时禁用 TMP 渲染 |
| Editor 预览 | 无自定义 Inspector，仅 `temporaryTexts` 只读展示 | `TextPipelineUGUIEditor` 将 **Text Input** 绑定至 `originalText`，提供只读显示预览、**Refresh** 按钮，且编辑态不启动协程 |
| `StartSinkCoroutine` 保护 | 未检查 `Application.IsPlaying(this)` | 检查 `!Application.IsPlaying(this) || !IsActive()`，避免编辑态启动协程 |
| `Source.PreProcess` 返回 `null` | **未判空**，会把 `_textCache` 设为 `null` | 自动 `?? string.Empty` |

### 1.1 `TextPipelineUGUI` 关键行为与旁路提醒

- `text` setter 先执行 `base.text = value`，完整保留 TMP 的输入源状态（如 `m_inputSource`）和布局/网格 dirty 标记，随后进入管线；管线内部写入最终显示文本时直接走 `base.text`，避免递归。
- **旁路方法**：TMP 的 `SetText(...)`、`SetCharArray(...)` 不会经过 `virtual string text` setter，因此**不会触发管线**。需要走管线时请使用 `.text = ...` 或 `SetOriginalText(...)`。
- 传入 `null` 给 `TextPipelineUGUI.text` 或 `SetOriginalText` 会被归一化为 `string.Empty` 并清空显示与字符数。

### 1.2 标准调用代码示例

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
        // 路径 A：独立挂载组件
        if (legacyPipeline != null)
            legacyPipeline.SetOriginalTextSimply(authoredText);

        // 路径 B：TMP 派生组件（直接通过 TMP_Text 引用赋值）
        if (uguiPipelineText != null)
            uguiPipelineText.text = authoredText;
    }

    public void ReplayCurrent()
    {
        legacyPipeline?.Refresh();
        if (uguiPipelineText is TextPipeline.TextPipelineUGUI ugui)
            ugui.Refresh();
    }
}
```

> 两者均可调用 `SetOriginalText(text, withPreProcessing, withPostProcessing)` 单独开关预处理或后处理阶段；关闭后处理时，预处理结果会直接写入 TMP 显示。

## 2. 生命周期与状态管理

1. **启用自动处理**：两者默认 `processTextOnEnable = true`，启用时会自动重跑已保存的 `originalText`。如果由外部脚本在启用后立刻提交动态文本（如对象池或 Bootstrap 初始化），建议将 `processTextOnEnable` 设为 `false`，避免无谓地先跑一遍空文本或旧文本。
2. **协程取消**：每次调用 `SetOriginalText` / `Refresh`、组件禁用（`OnDisable`）以及 `TextPipelineUGUI.OnDestroy` 时，宿主会停止它持有的全部 Sink 协程。
3. **`Refresh()` 语义**：`Refresh()` 始终从保存的 `originalText` 重跑（**不会**从 `textMesh.text` 反读显示文本），因此在预处理链中修改外部变量后调用 `Refresh()` 会以最新外部状态重新展开母本中的占位符。
4. **`TextPipeline` 编辑器自动同步**：`TextPipeline.OnValidate()` 仅在 `originalText` 为空时从 `textMesh.text` 初始化一次。

## 3. 接入预处理链（`ITextSource`）

预处理用于在标记解析前动态变换文本（例如变量替换、本地化查表、自定义简写展开为 `<wave>` 标签）：

1. 实现 `ITextSource`（通常是挂载在物体上的 `MonoBehaviour`），挂载在管线宿主对象**自身或其子对象**上（扫描时 `includeInactive = true`）。
2. **确保所有 Source 在管线首次扫描前已存在**：`TextPipeline` 与 `TextPipelineUGUI` 都会在首次收集后缓存 `_textSources` 数组，运行期动态 `AddComponent` 的 Source 不会被再次发现。
3. 打开 **Edit > Project Settings > Text Pipeline**，将所有用到的 Source 类型加入 **Source Sequence** 并拖动排序（上 → 下依次执行）。
   - **警告**：如果挂载了未出现在 **Source Sequence** 中的 `ITextSource` 组件，排序时 `Settings.TextSources[type]` 会抛出 `KeyNotFoundException`。
4. 在 `Source.PreProcess(string text)` 中返回处理后的非空字符串（尤其配合 `TextPipeline` 宿主时请勿返回 `null`）。

## 4. 项目配置与运行时自动烘焙

### 4.1 两份配置资产的分工

| 资产路径 | 角色 | 可否直接编辑 |
| --- | --- | --- |
| `ProjectSettings/TextPipelineSettings.asset` | **编辑态主配置**（`TextPipelineProjectSettings` 单例） | 通过 **Edit > Project Settings > Text Pipeline** 编辑，支持拖拽排序与 Undo/Redo |
| `Assets/Resources/Text TextPipeline Settings.asset` | **运行时烘焙产物**（`TextPipelineSettings` SO） | **只读**，由烘焙器自动写入；运行期经 `TextPipelineSettings.Instance` 加载 |

> **注意资源名**：`TextPipelineSettings.ResourceName` 精确值为 `"Text TextPipeline Settings"`（包含两个 `Text`）。不要手动重命名该资产。

### 4.2 自动与手动烘焙时机

`TextPipelineSettingsBaker` 通过以下入口执行烘焙：

- **进入 Play Mode 前**（`PlayModeStateChange.ExitingEditMode`）。如烘焙失败，会自动取消进入 Play 并打印异常。
- **构建 Player 前**（实现 `IPreprocessBuildWithReport`，`callbackOrder = int.MinValue`，包含脚本触发的 `BuildPipeline.BuildPlayer`）。
- **手动触发**：点击 Project Settings 页面底部的 **烘焙运行时配置** 按钮，或菜单 **Tools > Text Pipeline > Bake Runtime Settings**。

### 4.3 迁移、冲突与 Domain Reload

- **旧资产原地迁移**：工程首次打开项目设置或首次烘焙时，若存在**唯一**一个路径以 `/Resources/Text TextPipeline Settings.asset` 结尾的旧配置资产，会自动将其顺序迁移到 Project Settings，并在后续烘焙时原地更新该资产（**保留 GUID**）。
- **多份同名资产阻断**：若全工程存在 **2 个及以上** 匹配的 `/Resources/Text TextPipeline Settings.asset`（常见于同时导入了带配置的示例包），烘焙会抛出 `BuildFailedException` 阻止 Play 和构建。请检查并只保留一份；如需使用某个旧资产的顺序，可在其 Inspector 点击 **将此配置导入 Project Settings**。
- **关闭 Domain Reload 兼容**：`TextPipelineSettings` 在 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` 重置 `_instance` 并清理字典缓存。
- **不要直接手改磁盘文件**：Unity 打开期间，`TextPipelineProjectSettings.instance` 缓存在内存中；仅用外部文本编辑器修改 `ProjectSettings/TextPipelineSettings.asset` 可能在下一次烘焙时被内存单例覆盖。
- **未配置 Sink / 删除旧类型**：
  - 文本中解析出未在 **Sink Sequence** 中配置的 Sink 时，管线抛出 `InvalidOperationException`，列出全部缺失类型名。
  - 配置中残留已删除/重命名的类型全名时，`TextPipelineSettings.ParseTypes` 会输出警告并跳过该条目。

## 5. 自定义 `.asmdef` 程序集注册

运行时（`BeforeSceneLoad`）与编辑态预览（`TextPipelineUGUIEditor`）默认**只自动扫描两个程序集**：

1. `Assembly-CSharp`
2. `TextPipeline` 运行时程序集（`typeof(ITextSinkBase).Assembly`）

如果你的 Sink 写在独立 `.asmdef`（如 `Game.UI.TextEffects`）中，需要自行在启动阶段调用 `MarkupRegistry.RegisterMarkups`：

```csharp
using System.Linq;
using System.Reflection;
using TextPipeline;
using TextPipeline.Postprocess;
using UnityEngine;

public static class GameTextMarkupBootstrap
{
    private static readonly string[] TargetAssemblies =
    {
        "Assembly-CSharp",
        typeof(ITextSinkBase).Assembly.GetName().Name,
        "Game.UI.TextEffects" // 替换为你的自定义 asmdef 名称
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterAllMarkups()
    {
        var assemblies = System.AppDomain.CurrentDomain.GetAssemblies()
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

> **极其重要**：`MarkupRegistry.RegisterMarkups` **第一件事就是清空所有 13 张注册表**，然后仅按传入的程序集集合重建。**切勿只传入单个新增程序集**，否则会抹掉 `Assembly-CSharp` 或其他模块中已有的 Sink（例如已导入的示例 Sink）。此外，若开启了禁用 Domain Reload，请确保注册逻辑在每次进入 Play 时仍能按预期执行。

> **关于 `TypeFinder`**：`Project Settings > Text Pipeline` 下拉菜单通过 `TypeFinder.FindDerivedTypes<T>()` 扫描所有已加载程序集，因此在自定义 `.asmdef` 里的 Sink/Source 会直接出现在下拉菜单中；**但运行期解析仍然依赖 `MarkupRegistry.RegisterMarkups`**。

## 6. 性能与多效果协同建议

- **独立网格优先**：多个持续修改顶点或颜色的动画 Sink 若作用于同一 TMP 对象，容易相互覆盖。除非业务层明确约定共同的顶点基准与 `Sink Sequence` 顺序，建议按独立表现拆分成不同的 TMP 对象。
- **减少高频全量重建**。开启后处理时，`TextPipelineUGUI` 默认先解析 TMP 输入，再对正式文本执行一次 `ForceMeshUpdate()`。外挂式 `TextPipeline`、使用 TMP `textPreprocessor` 或 Linked 模式的 UGUI 仍执行两次。两条路径都会解析建树并重启效果，避免每帧重新提交相同的 HUD 文本。
- **检查渲染回调**。轻量路径不为带自定义标记的原文生成网格，`OnPreRenderText` 只收到正式布局。需要首轮回调的集成可使用外挂式宿主。截断时自动省略号不参与效果，位于截断点或更晚的单标记不会触发。
- **布局变化后刷新**：字号、字体、RectTransform 宽度变化后，TMP 网格会重新排版，使用顶点快照的动画 Sink 需要宿主调用 `Refresh()` 重新采集基准。
- **关注隐性分配**：`MarkupRegistry` 虽然使用编译委托，但 `Get` 返回 `object` 会装箱值类型，命名参数版 `Invoke` 每次会分配参数数组。详见 [性能与 GC 基准报告](benchmarks.md)。

## 7. 集成上线检查清单

- [ ] `Packages/manifest.json` 已显式包含 OpenUPM `com.dotline` 与 `com.dotline.superpower: 1.0.1`。
- [ ] 全项目仅有一份 `Resources/Text TextPipeline Settings.asset`。
- [ ] 所有用到的 Sink 与 Source 均已加入 **Edit > Project Settings > Text Pipeline** 并确认顺序正确。
- [ ] 若 Sink 位于自定义 `.asmdef`，已完整传入所有包含 Sink 的程序集调用 `MarkupRegistry.RegisterMarkups`。
- [ ] 使用 `TextPipelineUGUI` 的调用方已统一走 `.text = ...` 或 `SetOriginalText(...)`，未误用 `SetText` / `SetCharArray`。
- [ ] 若关闭了 `processTextOnEnable`，确认业务代码在正确时机显式提交了初始文本。
