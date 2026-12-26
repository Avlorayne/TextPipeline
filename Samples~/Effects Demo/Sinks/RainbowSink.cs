using System.Collections;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>HSV 彩虹色相循环 Sink：仅写入本段覆盖字符的 RGB，保留原有 Alpha 及其他段着色。</summary>
    [Markup("rainbow")]
    public sealed class RainbowSink : ITextSinkCoroutine
    {
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 0.2f;

        [MarkupProperty("spread", MarkupDataType.Float)]
        public float Spread { get; set; } = 0.08f;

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
                text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
                yield return null;
            }
        }

        private void Apply(TextInfoRange range)
        {
            var textInfo = TextPipeline.textMesh.textInfo;
            MeshSnapshotHelper.RestoreSegmentColors(textInfo, _baseline, range);

            var index = 0;
            foreach (ref var character in range)
            {
                if (character.isVisible)
                {
                    var hue = Mathf.Repeat(Time.time * Speed + index * Spread, 1f);
                    var color = (Color32)Color.HSVToRGB(hue, 0.85f, 1f);
                    MeshSnapshotHelper.SetCharacterColor(textInfo, character, color, preserveAlpha: true);
                }
                index++;
            }
        }
    }
}
