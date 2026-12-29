using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("highlight")]
    public sealed class HighlightSink : TextSink
    {
        [MarkupProperty("color", MarkupDataType.String)]
        public string ColorName { get; set; } = "gold";
        [MarkupProperty("intensity", MarkupDataType.Float)]
        public float Intensity { get; set; } = .85f;

        [MarkupMethod("note")]
        public void Note([MarkupParam("text", MarkupDataType.String)] string text = "sync marker")
            => DemoTrace.Record($"highlight note: {text}");

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            string name = (string)segment.Config["color"];
            Color target = name.ToLowerInvariant() switch
            {
                "cyan" => Color.cyan,
                "coral" => new Color(1f, .5f, .31f),
                "lime" => new Color(.6f, 1f, .2f),
                "violet" => new Color(.75f, .5f, 1f),
                "white" => Color.white,
                _ => ColorUtility.TryParseHtmlString(name, out var parsed) ? parsed : new Color(1f, .84f, 0f)
            };
            DemoSegments.Tint(segment, target, (float)segment.Config["intensity"]);
            context.Freeze(segment, TextChannels.Colors32);
            context.TryComplete(segment);
        }
    }
}
