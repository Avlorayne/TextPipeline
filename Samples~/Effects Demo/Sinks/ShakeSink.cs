using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("shake")]
    public sealed class ShakeSink : TextSink
    {
        [MarkupProperty("intensity", MarkupDataType.Float)]
        public float Intensity { get; set; } = 2f;

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            float limit = Mathf.Max(0f, (float)segment.Config["intensity"]);
            foreach (ref var glyph in segment)
            {
                if (!glyph.isVisible) continue;
                var vertices = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].vertices;
                var offset = new Vector3(Random.Range(-limit, limit), Random.Range(-limit, limit), 0);
                for (int j = 0; j < 4; ++j) vertices[glyph.vertexIndex + j] += offset;
            }
        }
    }
}
