using System.Collections;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>随机抖动顶点动画 Sink：支持同标签嵌套覆盖 <c>intensity</c>，且仅恢复本段覆盖的基准顶点。</summary>
    [Markup("shake")]
    public sealed class ShakeSink : ITextSinkCoroutine
    {
        [MarkupProperty("intensity", MarkupDataType.Float)]
        public float Intensity { get; set; } = 2f;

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

            var power = Mathf.Max(0f, Intensity);
            foreach (ref var character in range)
            {
                if (!character.isVisible) continue;
                var offset = new Vector3(
                    Random.Range(-power, power),
                    Random.Range(-power, power),
                    0f);
                MeshSnapshotHelper.OffsetCharacterVertices(textInfo, character, offset);
            }
        }
    }
}
