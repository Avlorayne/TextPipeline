using System.Collections;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// Effects Demo 2.0 场景入口：保存可在 Inspector 直接调整的母本预设并启动精简 UI 外壳。
    /// </summary>
    public sealed class EffectsDemoBootstrap : MonoBehaviour
    {
        [Header("Startup")]
        [Tooltip("进入 Play 模式时默认打开的分类分页。")]
        public DemoTab initialTab = DemoTab.Overview;

        [Tooltip("是否将 Execution Trace 同步输出到 Unity Console。")]
        public bool logTraceToConsole;

        [Min(0f), Tooltip("全局示例播放倍率（ITextPipeline.PlaybackSpeed）。设为 0 时动画时间停止推进。")]
        public float playbackSpeed = 1f;

        [Tooltip("是否启用按字符实际字号动态缩放效果位移（ITextPipeline.UseDynamicScaling）。")]
        public bool useDynamicScaling;

        [Min(0.01f), Tooltip("动态缩放参考字号（ITextPipeline.ReferenceFontSize）。此字号下保持原始位移。")]
        public float referenceFontSize = 40f;

        [Header("Preprocessing")]
        [Tooltip("预处理示例中 {{player}} 占位符的替换值。")]
        public string playerName = "Ada";

        [TextArea(2, 4), Tooltip("先由 DemoVariablesSource 替换变量，再由 DemoMarkupSource 展开简写标签。")]
        public string preprocessing = "Hello, {{player}}! {{effect}} Plus a {{highlight}}.";

        [Header("Lifecycle & Three-Phase Presets")]
        [TextArea(2, 4), Tooltip("退场演示文本 A：切换文本时会先执行 mode = disappearance 的 fade 退场。")]
        public string exitMessageA =
            "<fade : duration = 0.55, rise = 10 | mode = disappearance>" +
            "<typer : speed = 24>" +
            "<highlight : color = \"cyan\", intensity = 0.9><b>Phase A:</b></highlight> " +
            "Press <wave : amplitude = 4, frequency = 0.5, speed = 4>Switch Text</wave> to play exit fade." +
            "</typer></fade>";

        [TextArea(2, 4), Tooltip("退场演示文本 B：用于与文本 A 交替切换。")]
        public string exitMessageB =
            "<fade : duration = 0.55, rise = -10 | mode = disappearance>" +
            "<fade : duration = 0.45, rise = 12>" +
            "<highlight : color = \"gold\", intensity = 0.9><b>Phase B:</b></highlight> " +
            "Old plan exited cleanly before <rainbow : speed = 0.25, spread = 0.08>new text landed</rainbow>." +
            "</fade></fade>";

        [Header("Visual Effect Presets")]
        [TextArea(2, 4), Tooltip("逐字显现并在中间通过必填参数 pause(0.4) 停顿。")]
        public string typer =
            "<typer : speed = 16>Hello, <typer : pause(0.4)>welcome to Text Pipeline 2.0.</typer>";

        [TextArea(2, 4), Tooltip("按正弦曲线持续上下摆动顶点。")]
        public string wave =
            "<wave : amplitude = 9, frequency = 0.45, speed = 4>Every letter rides a wave.</wave>";

        [TextArea(2, 4), Tooltip("混合字号动态缩放示例：对比 <size=16>、基础字号与 <size=44> 在 wave、shake 与 fade 下的位移比例。")]
        public string dynamicScaling =
            "<fade : duration = 0.6, rise = 10>" +
            "<wave : amplitude = 8, frequency = 0.45, speed = 4>" +
            "<size=16>16</size> base <size=44>44</size>" +
            "</wave>   " +
            "<shake : intensity = 4><size=16>lo</size> mid <size=40>HI</size></shake>" +
            "</fade>";

        [TextArea(2, 4), Tooltip("外层 intensity=0.5；内层 HARD SHAKE 覆盖为 14；退出内层后右侧恢复 0.5。")]
        public string shake =
            "<shake : intensity = 0.5>soft " +
            "<shake : intensity = 14><color=#FF9F43><b>HARD SHAKE</b></color></shake>" +
            " soft</shake>";

        [TextArea(2, 4), Tooltip("HSV 色相持续循环移动，保留原有 Alpha。")]
        public string rainbow =
            "<rainbow : speed = 0.18, spread = 0.08>Color travels through the text.</rainbow>";

        [TextArea(2, 4), Tooltip("同步固化着色示例：Freeze(Colors32) 并触发 note() 单标记。")]
        public string highlight =
            "Instant <highlight : color = \"gold\", intensity = 0.92>gold tint</highlight>, " +
            "<highlight : color = \"cyan\", intensity = 0.85>cyan tint</highlight>, and " +
            "<highlight : color = \"#FF6B6B\", intensity = 0.9>hex coral</highlight>." +
            "<highlight : note(\"sync pass finished\")>";

        [Header("Scope, Probe & Scheduling")]
        [TextArea(2, 4), Tooltip("count=0 表示持续呼吸脉冲；Disable 1.0s 后两组 scope 实例都会重建且计时归零。")]
        public string lifetime =
            "<probe : label = \"scope 0\", strength = 0.65, count = 0 | scope = 0>SCOPE ZERO</probe>   " +
            "<probe : label = \"scope 1\", strength = 0.65, count = 0 | scope = 1>SCOPE ONE</probe>";

        [TextArea(3, 6), Tooltip("覆盖全部 4 种数据类型、同标签嵌套继承、scope=1、active=false 及单标记。")]
        public string probe =
            "<probe : label = \"outer\", strength = 0.35, count = 2 | mode = appearance>outer " +
            "<probe : label = \"inner\", strength = 1 | mode = appearance><b>inner</b></probe> outer" +
            "<probe : mark(\"checkpoint\") | mode = appearance></probe>  " +
            "<probe : label = \"scope one\", count = 2 | scope = 1 | mode = appearance>scope 1</probe>  " +
            "<probe : label = \"disabled\", active = false | scope = 0 | mode = appearance>skipped</probe>" +
            "<probe : mark | mode = appearance>";

        [TextArea(2, 4), Tooltip("串行段调度（serial = true）：A 结束后 B 才开始显现。")]
        public string serial =
            "<reveal : label = \"A\", frames = 6, serial = true>ALPHA</reveal>   " +
            "<reveal : label = \"B\", frames = 6, serial = true>BETA</reveal>" +
            "<reveal : mark(\"serial done\")>";

        [TextArea(2, 4), Tooltip("并行段调度（serial = false）：各段独立计数并同时显现。")]
        public string parallel =
            "<reveal : label = \"A\", frames = 6, serial = false>ALPHA</reveal>   " +
            "<reveal : label = \"B\", frames = 6, serial = false>BETA</reveal>";

        [TextArea(3, 5), Tooltip("在同一个 TMP 对象上完整叠加 appearance、persistence 与 disappearance 三个阶段。")]
        public string combo =
            "<fade : duration = 0.5, rise = 10 | mode = disappearance>" +
            "<typer : speed = 26>" +
            "<highlight : color = \"gold\", intensity = 0.9><b>Quest Ready:</b></highlight> " +
            "<typer : pause(0.3)>cross the " +
            "<wave : amplitude = 5, frequency = 0.5, speed = 4>singing tide</wave>, " +
            "dodge the <shake : intensity = 4>tremor</shake>, and claim the " +
            "<rainbow : speed = 0.22, spread = 0.09>prism</rainbow>!</typer></fade>" +
            "<highlight : note(\"combo initialized\")>";

        private DemoShellView _shell;

        private IEnumerator Start()
        {
            _shell = new DemoShellView(this);
            yield return _shell.BuildAsync(initialTab);
        }

        private void Update() => _shell?.Tick();

        private void OnDestroy()
        {
            _shell?.Dispose();
            _shell = null;
        }
    }
}
