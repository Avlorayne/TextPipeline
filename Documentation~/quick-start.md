# 快速上手

本指南带你从零完成：配置前置依赖 → 安装包 → 运行 **Effects Demo** → 接入自己的 UI → 编写并运行第一个自定义标签。预计耗时约 5 分钟。

## 1. 配置依赖并安装包

### 1.1 在 `Packages/manifest.json` 配置依赖

当前版本的 `TextPipeline` 运行时直接引用 `Superpower.dll`，但 `package.json` 尚未声明 `com.dotline.superpower`；同时 `package.json` 依赖 `com.cysharp.unitask` `2.5.11` 与 `com.unity.textmeshpro` `3.0.7`。在目标项目的 `Packages/manifest.json` 中合并以下内容：

```json
{
  "dependencies": {
    "com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11",
    "com.dotline.superpower": "1.0.1",
    "com.unity.textmeshpro": "3.0.7"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.dotline"
      ]
    }
  ]
}
```

> 保存 `manifest.json` 后切回 Unity 等待包解析完成。若项目已有更高版本的 `com.unity.textmeshpro`（如本示例工程使用的 `3.0.9`），保留现有版本即可。

### 1.2 安装 Text Pipeline

打开 **Window > Package Manager**，点击左上角 **+** → **Add package from git URL...**，输入：

```text
https://github.com/Avlorayne/TextPipeline.git?path=/Packages/TextPipeline
```

使用本地包时，选择 **Add package from disk...** 并选中 `Packages/TextPipeline/package.json`。

## 2. 导入并运行 Effects Demo

包本体**不内置任何预设效果标签**。要立即查看运行效果：

1. 在 Package Manager 选中 **Text Pipeline**，展开 **Samples**，点击 **Effects Demo** 右侧的 **Import**。
2. 打开导入后的 `Assets/Samples/Text Pipeline/<version>/Effects Demo/EffectsDemo.unity`。
3. 首次导入后以及每次进入 Play 前，示例脚本 `EffectsDemoSettingsSetup` 会自动向 Project Settings 补齐演示所需的两个预处理 Source（`DemoVariablesSource` → `DemoMarkupSource`）并触发烘焙。
   - 若工程中已存在旧的 `Resources/Text TextPipeline Settings.asset` 导致重复配置报错，请确保全项目只保留**一份**同名资产（可在它的 Inspector 点击 **将此配置导入 Project Settings** 后删除多余副本）。
4. 按 **Play**，即可通过左侧 6 个分页体验视觉效果、三阶段模式与退场换文、实例作用域探针、串行/并行调度、预处理链、**Combo 3-Phase** 与实时 **Playground** 诊断沙盒，并在右侧查看 **EXECUTION TRACE**。

完整导览与 8 个示例标签参数见 [Effects Demo 示例详解](samples-effects-demo.md)。

## 3. 在自己的场景显示第一段效果文本

下面以推荐的新 UI 接入方式 `TextPipelineUGUI` 为例，使用示例中的 `wave` 标签（未导入示例时可先跳到第 4 节创建自定义标签）：

1. 在 Canvas 下创建一个空的 UI GameObject。
2. 点击 **Add Component**，选择 **UI > Text Pipeline (TMP)**（即 `TextPipelineUGUI`）。
   - 该组件继承自 `TextMeshProUGUI`，**不要**在同一物体上再挂载 `TextPipeline` 或其他 `TMP_Text`。
3. 指定支持对应字形的 TMP 字体资产（中文文案需使用包含中文字形的 SDF 字体）。
4. 在 Inspector 的文本输入框（编辑母本 `originalText`）填入：

   ```xml
   <wave : amplitude = 8, frequency = 0.45, speed = 4>Hello, Text Pipeline!</wave>
   ```

   编辑态下方的 **显示文本预览** 会展示去除已注册标记后的 `Hello, Text Pipeline!`，编辑态**仅显示首帧**预览。编辑多行或嵌套标签时，可点击 Inspector 中的 **Markup Editor** 按钮或打开 **Window > Text Pipeline > Markup Editor** 使用语法高亮、自动补全与实时诊断工作台。
5. 按 **Play**，即可看到波浪动画。运行时也可以直接通过 `TMP_Text` 引用写入新母本：

   ```csharp
   TMPro.TMP_Text label = GetComponent<TextPipeline.TextPipelineUGUI>();
   label.text = "<wave : amplitude = 10>Updated by code!</wave>";
   ```

> 既有场景不方便替换 `TextMeshProUGUI` / `TextMeshPro` 时，请使用独立挂载的 `TextPipeline` 组件，详见 [项目集成与配置指南](integration-guide.md#1-宿主组件选型textpipeline-vs-textpipelineugui)。

## 4. 编写第一个自定义标签

将以下脚本放在默认的 `Assembly-CSharp` 程序集（无需任何 Project Settings 配置即可自动注册）。它为目标文本段修改红色通道，并通过 `Freeze` 固化结果：

```csharp
using TextPipeline;
using TextPipeline.Postprocess;
using UnityEngine;

[Markup("tint")]
public sealed class TintSink : TextSink
{
    [MarkupProperty("red", MarkupDataType.Int)]
    public int Red { get; set; } = 255;

    public override void Execute(TextSegment segment, ExecutionContext context)
    {
        byte red = (byte)Mathf.Clamp((int)segment.Config["red"], 0, 255);
        foreach (ref var glyph in segment)
        {
            if (!glyph.isVisible) continue;
            var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
            for (int j = 0; j < 4; ++j)
                colors[glyph.vertexIndex + j].r = red;
        }

        context.Freeze(segment, TextChannels.Colors32);
        context.TryComplete(segment);
    }
}
```

把文本设为 `<tint : red = 0>Hello</tint>` 后，白色文字的红色通道会变为 `0` 并保持到本轮文本结束。

- 属性配置统一从只读的 `segment.Config` 读取（不要在 `Execute` 中读取实例属性本身，因为同一实例可能同时持有多个具有不同配置的正文段）。
- 任意标签都可以附加 `| scope = <非负整数>` 与 `| mode = appearance | persistence | disappearance`（顺序任意，每项最多一次），例如：

  ```xml
  <tint : red = 0 | scope = 1 | mode = appearance>Hello</tint>
  ```

- 若 Sink 放在自定义 `.asmdef` 程序集中，请参考 [项目集成与配置指南 — 自定义 `.asmdef` 程序集注册](integration-guide.md#5-自定义-asmdef-程序集注册)。
- 逐帧动画、串行/并行进度与方法等待写法见 [自定义扩展开发指南](custom-extensions.md)。
