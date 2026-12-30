using System.Collections.Generic;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>统一演示串行与并行段调度（通过 <c>serial</c> 布尔属性切换）。</summary>
    [Markup("reveal", defaultMode: ExecutionMode.Appearance)]
    public sealed class RevealSink : TextSink
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "part";

        [MarkupProperty("frames", MarkupDataType.Int)]
        public int Frames { get; set; } = 6;

        [MarkupProperty("serial", MarkupDataType.Boolean)]
        public bool Serial { get; set; } = true;

        private readonly Dictionary<TextSegment, int> _ages = new();

        [MarkupMethod("mark")]
        public void Mark([MarkupParam("message", MarkupDataType.String)] string message = "reveal marker")
            => DemoTrace.Record($"reveal mark: {message}");

        public override void Execute(MethodSegment segment, ExecutionContext context)
        {
            if (DemoSegments.IsReady(segment, context))
                base.Execute(segment, context);
        }

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            bool serial = (bool)segment.Config["serial"];
            if (serial && !DemoSegments.IsReady(segment, context))
            {
                DemoSegments.HideAfter(segment, 0);
                return;
            }

            int frames = Mathf.Max(1, (int)segment.Config["frames"]);
            string label = (string)segment.Config["label"];
            if (!_ages.TryGetValue(segment, out int age))
                DemoTrace.Record($"{(serial ? "serial" : "parallel")} {label} begin ({frames}f/char)");

            int visible = age / frames;
            if (visible < segment.CharacterCount)
            {
                DemoSegments.HideAfter(segment, visible);
                _ages[segment] = age + 1;
                return;
            }

            _ages.Remove(segment);
            DemoTrace.Record($"{(serial ? "serial" : "parallel")} {label} end");
            context.TryComplete(segment);
        }
    }
}
