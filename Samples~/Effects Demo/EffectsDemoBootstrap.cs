using System.Collections;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// Effects Demo 场景入口：保存可在 Inspector 直接调整的母本预设，并在运行时启动模块化 UI 外壳。
    /// </summary>
    public sealed class EffectsDemoBootstrap : MonoBehaviour
    {
        [Header("启动选项")]
        [Tooltip("进入 Play 模式时默认打开的分类分页。")]
        public DemoTab initialTab = DemoTab.Overview;

        [Tooltip("是否将 Execution Trace 事件同步输出到 Unity Console。")]
        public bool logTraceToConsole;

        [Header("预处理示例")]
        [Tooltip("预处理示例中 {{player}} 占位符的替换值。")]
        public string playerName = "Ada";

        [TextArea(2, 4), Tooltip("先由 DemoVariablesSource 替换变量，再由 DemoMarkupSource 展开简写标签。")]
        public string preprocessing = "Hello, {{player}}! {{effect}} Plus a {{highlight}}.";

        [Header("效果示例母本")]
        [TextArea(2, 4), Tooltip("逐字渐显并在中间通过单标记暂停 0.4 秒。")]
        public string typer =
            "<typer : speed = 16>Hello, <typer : pause(0.4)>welcome to Text Pipeline.</typer>";

        [TextArea(2, 4), Tooltip("按正弦曲线持续上下摆动顶点。")]
        public string wave =
            "<wave : amplitude = 9, frequency = 0.45, speed = 4>Every letter rides a wave.</wave>";

        [TextArea(2, 4), Tooltip("外层 intensity=0.5；内层 HARD SHAKE 覆盖为 14；退出内层后右侧恢复 0.5。")]
        public string shake =
            "<shake : intensity = 0.5>soft " +
            "<shake : intensity = 14><color=#FF9F43><b>HARD SHAKE</b></color></shake>" +
            " soft</shake>";

        [TextArea(2, 4), Tooltip("HSV 色相持续循环移动，保留原有 Alpha 与非本段着色。")]
        public string rainbow =
            "<rainbow : speed = 0.18, spread = 0.08>Color travels through the text.</rainbow>";

        [TextArea(2, 4), Tooltip("同步 ITextSink 示例：即时顶点着色并触发同步 note() 单标记。")]
        public string highlight =
            "Instant <highlight : color = \"gold\", intensity = 0.92>gold tint</highlight>, " +
            "<highlight : color = \"cyan\", intensity = 0.85>cyan tint</highlight>, and " +
            "<highlight : color = \"#FF6B6B\", intensity = 0.9>hex coral</highlight>." +
            "<highlight : note(\"sync pass finished\")>";

        [TextArea(2, 4), Tooltip("在 Scope & Lifetime 分页点击 Replay Scope（冻结 1.2s）：两组实例都重建，计时归零。")]
        public string lifetime =
            "<lifetime : label = \"scope 0\", speed = 0.6 | scope = 0>SCOPE ZERO</lifetime>  " +
            "<lifetime : label = \"scope 1\", speed = 0.6 | scope = 1>SCOPE ONE</lifetime>";

        [TextArea(3, 6), Tooltip("覆盖全部 4 种属性类型、同标签嵌套恢复、scope=1、enabled=false 以及带参/无参单标记。")]
        public string audit =
            "<audit : label = \"outer\", strength = 0.25, count = 2>outer " +
            "<audit : label = \"inner\", strength = 1><b>inner</b></audit> outer" +
            "<audit : mark(\"checkpoint\")></audit>  " +
            "<audit : label = \"scope one\" | scope = 1>scope 1</audit>  " +
            "<audit : label = \"sibling\", enabled = false | scope = 0>sibling</audit>" +
            "<audit : mark>";

        [TextArea(2, 4), Tooltip("串行段调度：A 完全结束后 B 才开始显现。")]
        public string serial =
            "<audit : label = \"serial wrapper\", strength = 0.4>" +
            "<serial : label = \"A\", frames = 18>ALPHA</serial>   " +
            "<serial : label = \"B\", frames = 18>BETA</serial></audit>";

        [TextArea(2, 4), Tooltip("并行段调度：每轮按段独立累计进度。")]
        public string parallel =
            "<audit : label = \"parallel wrapper\", strength = 0.4>" +
            "<parallel : label = \"A\", frames = 18>ALPHA</parallel>   " +
            "<parallel : label = \"B\", frames = 18>BETA</parallel></audit>";

        [TextArea(3, 5), Tooltip("在同一个 TMP 对象上叠加 highlight + typer（Appearance 阶段）+ wave + shake + rainbow 五种 Sink。")]
        public string combo =
            "<typer : speed = 26 | mode = Appearance><highlight : color = \"gold\", intensity = 0.9><b>Quest Ready:</b></highlight> " +
            "<typer : pause(0.3) | mode = Appearance>cross the <wave : amplitude = 5, frequency = 0.5, speed = 4>singing tide</wave>, " +
            "dodge the <shake : intensity = 4>tremor</shake>, and claim the " +
            "<rainbow : speed = 0.22, spread = 0.09>prism</rainbow>!</typer>" +
            "<highlight : note(\"combo initialized\")>";

        private DemoShellView _shell;

        private IEnumerator Start()
        {
            _shell = new DemoShellView(this);
            yield return _shell.BuildAsync(initialTab);
        }

        private void Update()
        {
            _shell?.Tick();
        }

        private void OnDestroy()
        {
            _shell?.Dispose();
            _shell = null;
        }
    }
}
