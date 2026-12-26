using System.Collections;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>正弦波浪顶点动画 Sink：按段恢复基准顶点，避免覆盖同一 TMP 上的其他非重叠顶点效果。</summary>
    [Markup("wave")]
    public sealed class WaveSink : ITextSinkCoroutine
    {
        [MarkupProperty("amplitude", MarkupDataType.Float)]
        public float Amplitude { get; set; } = 8f;

        [MarkupProperty("frequency", MarkupDataType.Float)]
        public float Frequency { get; set; } = 0.4f;

        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 4f;

        public ITextPipeline TextPipeline { get; set; }
        private TMP_MeshInfo[] _baseline;

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            if (segments == null || segments.Length == 0) yield break;

            var text = TextPipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) yield break;

            _baseline = text.textInfo.CopyMeshInfoVertexData();
            while (true)
            {
                foreach (var segment in segments)
                    segment.DoEffect(this, Apply);
                text.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
                yield return null;
            }
        }

        private void Apply(TextInfoRange range)
        {
            var textInfo = TextPipeline.textMesh.textInfo;
            MeshSnapshotHelper.RestoreSegmentVertices(textInfo, _baseline, range);

            var time = Time.time * Speed;
            var index = 0;
            foreach (ref var character in range)
            {
                if (character.isVisible)
                {
                    var offset = Vector3.up * (Mathf.Sin(time + index * Frequency) * Amplitude);
                    MeshSnapshotHelper.OffsetCharacterVertices(textInfo, character, offset);
                }
                index++;
            }
        }
    }
}
