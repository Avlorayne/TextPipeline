using System.Collections.Generic;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    internal static class DemoSegments
    {
        internal static bool Ready(IExecutionUnit unit, ExecutionContext context)
        {
            foreach (var other in context.Segments)
                if (other.Sink == unit.Sink && other.SourceOrder < unit.SourceOrder && context.IsPending(other))
                    return false;
            return true;
        }

        internal static void HideAfter(TextSegment segment, int visible)
        {
            int i = 0;
            foreach (ref var glyph in segment)
            {
                if (i++ < visible || !glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; ++j) colors[glyph.vertexIndex + j].a = 0;
            }
        }

        internal static void Tint(TextSegment segment, Color target, float strength)
        {
            foreach (ref var glyph in segment)
            {
                if (!glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; ++j)
                {
                    ref var current = ref colors[glyph.vertexIndex + j];
                    byte alpha = current.a;
                    current = Color.Lerp(current, target, strength);
                    current.a = alpha;
                }
            }
        }
    }

    [Markup("serial")]
    public sealed class SerialRevealSink : RevealSink { }

    [Markup("parallel")]
    public sealed class ParallelRevealSink : RevealSink { }

    public abstract class RevealSink : TextSink
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "segment";
        [MarkupProperty("frames", MarkupDataType.Int)]
        public int Frames { get; set; } = 30;

        private readonly Dictionary<TextSegment, int> _ages = new();

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            bool serial = this is SerialRevealSink;
            if (serial && !DemoSegments.Ready(segment, context))
            {
                DemoSegments.HideAfter(segment, 0);
                return;
            }

            int frames = Mathf.Max(1, (int)segment.Config["frames"]);
            string label = (string)segment.Config["label"];
            string mode = serial ? "serial" : "parallel";
            if (!_ages.TryGetValue(segment, out int age))
                DemoTrace.Record($"{mode} {label} begin ({frames} frames/char)");
            int visible = age / frames;
            if (visible < segment.CharacterCount)
            {
                DemoSegments.HideAfter(segment, visible);
                _ages[segment] = age + 1;
                return;
            }

            _ages.Remove(segment);
            DemoTrace.Record($"{mode} {label} end");
            context.TryComplete(segment);
        }
    }
}
