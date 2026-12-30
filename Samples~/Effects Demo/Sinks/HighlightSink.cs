using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>同步固化着色效果（演示 Freeze 与无参数默认单标记）。</summary>
    [Markup("highlight", defaultMode: ExecutionMode.Persistence)]
    public sealed class HighlightSink : TextSink
    {
        [MarkupProperty("color", MarkupDataType.String)]
        public string ColorName { get; set; } = "gold";

        [MarkupProperty("intensity", MarkupDataType.Float)]
        public float Intensity { get; set; } = 0.85f;

        [MarkupMethod("note")]
        public void Note([MarkupParam("text", MarkupDataType.String)] string text = "sync marker")
            => DemoTrace.Record($"highlight note: {text}");

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            string name = (string)segment.Config["color"];
            Color target = ResolveColor(name);
            DemoSegments.Tint(segment, target, (float)segment.Config["intensity"]);
            context.Freeze(segment, TextChannels.Colors32);
            context.TryComplete(segment);
        }

        private static Color ResolveColor(string name)
        {
            if (string.IsNullOrEmpty(name)) return new Color(1f, 0.84f, 0f);
            return name.ToLowerInvariant() switch
            {
                "cyan" => new Color(0.22f, 0.89f, 0.96f),
                "coral" => new Color(1f, 0.45f, 0.36f),
                "lime" => new Color(0.58f, 0.95f, 0.32f),
                "violet" => new Color(0.75f, 0.55f, 1f),
                "white" => Color.white,
                _ => ColorUtility.TryParseHtmlString(name, out var parsed)
                    ? parsed
                    : new Color(1f, 0.84f, 0f)
            };
        }
    }
}
