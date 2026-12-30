using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>基于 ElapsedTime 的正弦垂直波浪位移（持续效果）。</summary>
    [Markup("wave", defaultMode: ExecutionMode.Persistence)]
    public sealed class WaveSink : TextSink
    {
        [MarkupProperty("amplitude", MarkupDataType.Float)]
        public float Amplitude { get; set; } = 8f;

        [MarkupProperty("frequency", MarkupDataType.Float)]
        public float Frequency { get; set; } = 0.4f;

        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 4f;

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            var config = segment.Config;
            float amplitude = (float)config["amplitude"];
            float frequency = (float)config["frequency"];
            float phase = context.ElapsedTime * (float)config["speed"];
            int index = segment.CharacterIndex;

            foreach (ref var glyph in segment)
            {
                int i = index++;
                if (!glyph.isVisible) continue;
                var vertices = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].vertices;
                var offset = Vector3.up * (Mathf.Sin(phase + i * frequency) * amplitude);
                for (int j = 0; j < 4; ++j)
                    vertices[glyph.vertexIndex + j] += offset;
            }
        }
    }
}
