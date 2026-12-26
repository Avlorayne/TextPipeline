# 快速上手

本指南带你从零完成：配置前置依赖 → 安装包 → 跑通 Effects Demo → 接入自己的 UI → 编写并运行第一个自定义标签。预计耗时约 5 分钟。

## 1. 配置依赖并安装包

### 1.1 配置 OpenUPM 与 `com.dotline.superpower`

当前版本的 `TextPipeline` 运行时直接引用 `Superpower.dll`，但 `package.json` 尚未声明 `com.dotline.superpower`。在目标项目的 `Packages/manifest.json` 中合并以下内容：

```json
{
  "dependencies": {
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

   编辑态下下方 **显示文本预览** 会显示去标签后的 `Hello, Text Pipeline!`，但**不会启动动画协程**（避免编辑态误跑运行时状态）。
5. 按 **Play**，即可看到波浪动画。运行时也可以直接通过 `TMP_Text` 引用改写：

   ```csharp
   TMPro.TMP_Text label = GetComponent<TextPipeline.TextPipelineUGUI>();
   label.text = "<wave : amplitude = 10>Updated by code!</wave>";
   ```

> 如需接入既有 `TextMeshProUGUI` / `TextMeshPro` 对象而不更换组件类型，请参阅 [项目集成与配置指南](integration-guide.md) 中的 `TextPipeline` 挂载方式。

## 4. 编写第一个自定义标签

下面创建一个无协程的同步标签 `<tint : intensity = 0.8>...</tint>`，将范围内可见字符混合为金色：

1. 在 `Assembly-CSharp`（例如 `Assets/Scripts/TintSink.cs`）新建脚本：

   ```csharp
   using TextPipeline;
   using TextPipeline.Postprocess;
   using TMPro;
   using UnityEngine;

   [Markup("tint")]
   public sealed class TintSink : ITextSink
   {
       [MarkupProperty("intensity", MarkupDataType.Float)]
       public float Intensity { get; set; } = 1f;

       public ITextPipeline TextPipeline { get; set; }

       public void PostProcess(TextSegment[] segments)
       {
           var mesh = TextPipeline.textMesh;
           var target = new Color(1f, 0.82f, 0.2f, 1f);

           foreach (var segment in segments)
           {
               segment.DoEffect(this, range =>
               {
                   var t = Mathf.Clamp01(Intensity);
                   foreach (ref var character in range)
                   {
                       if (!character.isVisible) continue;
                       var colors = mesh.textInfo.meshInfo[character.materialReferenceIndex].colors32;
                       for (var corner = 0; corner < 4; corner++)
                       {
                           var vertexIndex = character.vertexIndex + corner;
                           var original = (Color)colors[vertexIndex];
                           var blended = Color.Lerp(original, target, t);
                           blended.a = original.a;
                           colors[vertexIndex] = blended;
                       }
                   }
               });
           }

           mesh.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
       }
   }
   ```

2. 打开 **Edit > Project Settings > Text Pipeline**。
3. 在 **Sink Sequence** 点击 **+**，选择 **Tint Sink**。
   - 若点击 **烘焙运行时配置** 可立即生成 `Assets/Resources/Text TextPipeline Settings.asset`；不点也会在进入 Play 或构建 Player 时自动烘焙。
4. 在 `TextPipelineUGUI` 或 `TextPipeline` 的母本中写入：

   ```xml
   普通文字 <tint : intensity = 0.9>高亮金色</tint> 和 <tint : intensity = 0.35>浅金</tint>
   ```

5. 按 **Play** 即可看到效果。

> 如果 `TintSink` 位于自定义 `.asmdef` 程序集而不是 `Assembly-CSharp`，必须先调用 `MarkupRegistry.RegisterMarkups` 注册包含所有 Sink 的程序集，详见 [自定义 `.asmdef` 注册](integration-guide.md#5-自定义-asmdef-程序集注册)。

## 下一步

- 策划 / 文案：阅读 [文本写作指南](authoring-guide.md)。
- 业务接入：阅读 [项目集成与配置指南](integration-guide.md)。
- 协程动画、单标记与高级调度：阅读 [自定义扩展开发指南](custom-extensions.md)。
- 遇到报错：直接查 [故障排查手册](troubleshooting.md)。
