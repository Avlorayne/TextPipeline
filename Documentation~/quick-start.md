# 快速上手

本指南带你从零完成：配置前置依赖 → 安装包 → 跑通 Effects Demo → 接入自己的 UI → 编写并运行第一个自定义标签。预计耗时约 5 分钟。

## 1. 配置依赖并安装包

### 1.1 配置 OpenUPM、Superpower 和 UniTask

当前版本的 `TextPipeline` 运行时直接引用 `Superpower.dll`，但 `package.json` 尚未声明 `com.dotline.superpower`。在目标项目的 `Packages/manifest.json` 中合并以下内容：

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

> 若项目已在 Unity 中打开，保存 `manifest.json` 后切回 Unity 等待包解析完成。已有 `com.unity.textmeshpro` 更高版本（如 `3.0.9`）时保留现有版本即可。

### 1.2 安装 Text Pipeline

打开 **Window > Package Manager**，点击左上角 **+** → **Add package from git URL...**，输入：

```text
https://github.com/Avlorayne/TextPipeline.git?path=/Packages/TextPipeline
```

若使用本地包，选择 **Add package from disk...** 并选中 `Packages/TextPipeline/package.json`。

## 2. 导入并运行 Effects Demo

包本体不包含任何预设效果标签。要立即看到运行效果：

1. 在 Package Manager 选中 **Text Pipeline**，展开 **Samples**，点击 **Effects Demo** 右侧的 **Import**。
2. 打开导入后的 `Assets/Samples/Text Pipeline/<version>/Effects Demo/EffectsDemo.unity`。
3. 首次使用时，示例编辑器脚本 `EffectsDemoSettingsSetup` 会在导入后及进入 Play 前自动补齐 9 个演示 Sink 与 2 个预处理 Source 并触发烘焙。如果此前项目已有旧的 `Resources/Text TextPipeline Settings.asset` 导致冲突提示，请确保全项目只保留**一份**同名资产（可在其 Inspector 点击 **将此配置导入 Project Settings**）。
4. 按 **Play**，即可通过左侧 7 个分页浏览全部效果、**Combo Dialogue** 与实时 **Playground** 诊断沙盒，并在右侧查看 **Execution Trace**。

详细说明见 [Effects Demo 示例详解](samples-effects-demo.md)。

## 3. 在自己的场景显示第一段效果文本

下面以 **新 UI（推荐）** 为例，使用已导入示例中的 `wave` 标签（若未导入示例，请先跳到第 4 步创建自己的标签）：

1. 在 Canvas 下创建一个空 UI GameObject。
2. 在 Inspector 点击 **Add Component**，搜索并添加 **UI > Text Pipeline (TMP)**（即 `TextPipelineUGUI`）。
   - 该组件继承自 `TextMeshProUGUI`，**不要**在同一物体上再挂载 `TextPipeline` 或其他 `TMP_Text`。
3. 配置支持对应字形的 TMP 字体资产（写中文需使用包含中文字形的 SDF 字体）。
4. 在 Inspector 的 **Text Input** 中填入：

   ```xml
   <wave : amplitude = 8, frequency = 0.45, speed = 4>Hello, Text Pipeline!</wave>
   ```

   编辑态下下方 **显示文本预览** 会显示去标签后的 `Hello, Text Pipeline!`，但**仅显示首帧**（避免编辑态误跑运行时状态）。
5. 按 **Play**，即可看到波浪动画。运行时也可以直接通过 `TMP_Text` 引用改写：

   ```csharp
   TMPro.TMP_Text label = GetComponent<TextPipeline.TextPipelineUGUI>();
   label.text = "<wave : amplitude = 10>Updated by code!</wave>";
   ```

> 如需接入既有 `TextMeshProUGUI` / `TextMeshPro` 对象而不更换组件类型，请参阅 [项目集成与配置指南](integration-guide.md) 中的 `TextPipeline` 挂载方式。

## 4. 编写第一个自定义标签

将下列脚本放到默认的 Assembly-CSharp 程序集。它只固化当前段的颜色，保留原有透明度。

```csharp
using TextPipeline;
using TextPipeline.Postprocess;

[Markup("tint")]
public sealed class TintSink : TextSink
{
    [MarkupProperty("red", MarkupDataType.Int)]
    public int Red { get; set; } = 255;

    public override void Execute(TextSegment segment, ExecutionContext context)
    {
        byte red = (byte)UnityEngine.Mathf.Clamp((int)segment.Config["red"], 0, 255);
        foreach (ref var ch in segment)
        {
            if (!ch.isVisible) continue;
            var colors = segment.TextInfo.meshInfo[ch.materialReferenceIndex].colors32;
            for (int j = 0; j < 4; ++j) colors[ch.vertexIndex + j].r = red;
        }

        context.Freeze(segment, TextChannels.Colors32);
        context.TryComplete(segment);
    }
}
```

输入 `<tint : red=0>Hello</tint>`，白色文字的红色通道将变为 0。标签的配置从 `segment.Config` 读取。每个标签都可附加 `| scope=1` 和 `| mode=Appearance`，例如 `<tint : red=0 | scope=1 | mode=Appearance>Hello</tint>`。

使用独立程序集时请按[接入说明](integration-guide.md)注册。跨帧动画和方法等待见[自定义效果](custom-extensions.md)。
