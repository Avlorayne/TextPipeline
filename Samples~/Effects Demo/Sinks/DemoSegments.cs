using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>示例 Sink 共用的渲染与串行调度辅助方法。</summary>
    internal static class DemoSegments
    {
        internal static bool IsReady(IExecutionUnit unit, ExecutionContext context)
        {
            foreach (var other in context.Segments)
                if (other.Sink == unit.Sink && other.SourceOrder < unit.SourceOrder && context.IsPending(other))
                    return false;
            return true;
        }

        internal static void HideAfter(TextSegment segment, int visibleCount)
        {
            int index = 0;
            foreach (ref var glyph in segment)
            {
                if (index++ < visibleCount || !glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; ++j)
                    colors[glyph.vertexIndex + j].a = 0;
            }
        }

        internal static void ScaleAlpha(TextSegment segment, float factor)
        {
            float clamped = Mathf.Clamp01(factor);
            foreach (ref var glyph in segment)
            {
                if (!glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; ++j)
                {
                    ref var color = ref colors[glyph.vertexIndex + j];
                    color.a = (byte)Mathf.RoundToInt(color.a * clamped);
                }
            }
        }

        internal static void ShiftY(TextSegment segment, float offsetY)
        {
            if (Mathf.Approximately(offsetY, 0f)) return;
            var delta = new Vector3(0f, offsetY, 0f);
            foreach (ref var glyph in segment)
            {
                if (!glyph.isVisible) continue;
                var vertices = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].vertices;
                for (int j = 0; j < 4; ++j)
                    vertices[glyph.vertexIndex + j] += delta;
            }
        }

        internal static void Tint(TextSegment segment, Color target, float strength)
        {
            float weight = Mathf.Clamp01(strength);
            foreach (ref var glyph in segment)
            {
                if (!glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; ++j)
                {
                    ref var current = ref colors[glyph.vertexIndex + j];
                    byte alpha = current.a;
                    current = Color.Lerp(current, target, weight);
                    current.a = alpha;
                }
            }
        }
    }
}
