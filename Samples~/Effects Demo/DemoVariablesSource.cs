using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>预处理第 1 步：展开作者变量与效果简写。</summary>
    public sealed class DemoVariablesSource : MonoBehaviour, ITextSource
    {
        [Tooltip("替换 {{player}} 占位符的显示名称。")]
        public string playerName = "Ada";

        private ITextPipeline _pipeline;

        public ITextPipeline TextPipeline { set => _pipeline = value; }

        public string PreProcess(string text)
        {
            text ??= string.Empty;
            var result = Apply(text, playerName);

            var hostName = _pipeline != null ? _pipeline.GetType().Name : "UnknownHost";
            DemoTrace.Record($"{hostName} SOURCE 1 (variables): {text} -> {result}", DemoTraceCategory.Source);
            return result;
        }

        public static string Apply(string text, string playerName)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var safePlayer = string.IsNullOrEmpty(playerName) ? "Traveler" : playerName;
            return text
                .Replace("{{player}}", safePlayer)
                .Replace("{{effect}}", "[[wave]]Sources run before sinks.[[/wave]]")
                .Replace("{{highlight}}", "[[hl]]key insight[[/hl]]");
        }
    }
}
