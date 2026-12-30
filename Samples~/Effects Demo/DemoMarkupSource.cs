using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>预处理第 2 步：将第 1 步产出的简写语法展开为标准 Text Pipeline 标签。</summary>
    public sealed class DemoMarkupSource : MonoBehaviour, ITextSource
    {
        private ITextPipeline _pipeline;

        public ITextPipeline TextPipeline { set => _pipeline = value; }

        public string PreProcess(string text)
        {
            text ??= string.Empty;
            var result = Expand(text);

            var hostName = _pipeline != null ? _pipeline.GetType().Name : "UnknownHost";
            DemoTrace.Record($"{hostName} SOURCE 2 (markup): {text} -> {result}", DemoTraceCategory.Source);
            return result;
        }

        public static string Expand(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text
                .Replace("[[wave]]", "<wave : amplitude = 6, frequency = 0.45, speed = 4>")
                .Replace("[[/wave]]", "</wave>")
                .Replace("[[shake]]", "<shake : intensity = 4>")
                .Replace("[[/shake]]", "</shake>")
                .Replace("[[hl]]", "<highlight : color = \"gold\", intensity = 0.9>")
                .Replace("[[/hl]]", "</highlight>")
                .Replace("[[fade]]", "<fade : duration = 0.5, rise = 10 | mode = disappearance>")
                .Replace("[[/fade]]", "</fade>");
        }
    }
}
