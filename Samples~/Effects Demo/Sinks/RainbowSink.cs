using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("rainbow")]
    public sealed class RainbowSink : TextSink
    {
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = .2f;
        [MarkupProperty("spread", MarkupDataType.Float)]
        public float Spread { get; set; } = .08f;

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            float phase = context.ElapsedTime * (float)segment.Config["speed"];
            float spread = (float)segment.Config["spread"];
            int index = segment.CharacterIndex;
            foreach (ref var glyph in segment)
            {
                float hue = Mathf.Repeat(phase + index++ * spread, 1f);
                if (!glyph.isVisible) continue;
                var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                Color32 tint = Color.HSVToRGB(hue, .85f, 1f);
                for (int j = 0; j < 4; ++j)
                {
                    int vertex = glyph.vertexIndex + j;
                    tint.a = colors[vertex].a;
                    colors[vertex] = tint;
                }
            }
        }
    }
}
