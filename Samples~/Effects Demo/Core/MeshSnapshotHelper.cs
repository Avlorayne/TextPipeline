using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 顶点与颜色基准快照辅助工具。
    /// 只恢复目标 <see cref="TextSegment"/> 覆盖字符对应的 4 个顶点/颜色，
    /// 使作用在互不重叠字符区间上的多个效果 Sink 能够共存在同一个 TMP 对象上而不互相覆盖。
    /// </summary>
    internal static class MeshSnapshotHelper
    {
        public static void RestoreSegmentVertices(TMP_TextInfo textInfo, TMP_MeshInfo[] baseline, TextInfoRange range)
        {
            foreach (ref var character in range)
            {
                if (!character.isVisible) continue;
                var matIndex = character.materialReferenceIndex;
                var vertexIndex = character.vertexIndex;
                if ((uint)matIndex >= (uint)baseline.Length || (uint)matIndex >= (uint)textInfo.meshInfo.Length)
                    continue;

                var src = baseline[matIndex].vertices;
                var dst = textInfo.meshInfo[matIndex].vertices;
                if (src == null || dst == null || vertexIndex + 3 >= src.Length || vertexIndex + 3 >= dst.Length)
                    continue;

                dst[vertexIndex] = src[vertexIndex];
                dst[vertexIndex + 1] = src[vertexIndex + 1];
                dst[vertexIndex + 2] = src[vertexIndex + 2];
                dst[vertexIndex + 3] = src[vertexIndex + 3];
            }
        }

        public static void RestoreSegmentColors(TMP_TextInfo textInfo, TMP_MeshInfo[] baseline, TextInfoRange range)
        {
            foreach (ref var character in range)
            {
                if (!character.isVisible) continue;
                var matIndex = character.materialReferenceIndex;
                var vertexIndex = character.vertexIndex;
                if ((uint)matIndex >= (uint)baseline.Length || (uint)matIndex >= (uint)textInfo.meshInfo.Length)
                    continue;

                var src = baseline[matIndex].colors32;
                var dst = textInfo.meshInfo[matIndex].colors32;
                if (src == null || dst == null || vertexIndex + 3 >= src.Length || vertexIndex + 3 >= dst.Length)
                    continue;

                dst[vertexIndex] = src[vertexIndex];
                dst[vertexIndex + 1] = src[vertexIndex + 1];
                dst[vertexIndex + 2] = src[vertexIndex + 2];
                dst[vertexIndex + 3] = src[vertexIndex + 3];
            }
        }

        public static void OffsetCharacterVertices(TMP_TextInfo textInfo, in TMP_CharacterInfo character, Vector3 offset)
        {
            if (!character.isVisible) return;
            var matIndex = character.materialReferenceIndex;
            var vertexIndex = character.vertexIndex;
            if ((uint)matIndex >= (uint)textInfo.meshInfo.Length) return;

            var vertices = textInfo.meshInfo[matIndex].vertices;
            if (vertices == null || vertexIndex + 3 >= vertices.Length) return;

            vertices[vertexIndex] += offset;
            vertices[vertexIndex + 1] += offset;
            vertices[vertexIndex + 2] += offset;
            vertices[vertexIndex + 3] += offset;
        }

        public static void SetCharacterColor(TMP_TextInfo textInfo, in TMP_CharacterInfo character, Color32 color, bool preserveAlpha = true)
        {
            if (!character.isVisible) return;
            var matIndex = character.materialReferenceIndex;
            var vertexIndex = character.vertexIndex;
            if ((uint)matIndex >= (uint)textInfo.meshInfo.Length) return;

            var colors = textInfo.meshInfo[matIndex].colors32;
            if (colors == null || vertexIndex + 3 >= colors.Length) return;

            for (var corner = 0; corner < 4; corner++)
            {
                var idx = vertexIndex + corner;
                if (preserveAlpha)
                    color.a = colors[idx].a;
                colors[idx] = color;
            }
        }

        public static void SetCharacterAlpha(TMP_TextInfo textInfo, in TMP_CharacterInfo character, byte alpha)
        {
            if (!character.isVisible) return;
            var matIndex = character.materialReferenceIndex;
            var vertexIndex = character.vertexIndex;
            if ((uint)matIndex >= (uint)textInfo.meshInfo.Length) return;

            var colors = textInfo.meshInfo[matIndex].colors32;
            if (colors == null || vertexIndex + 3 >= colors.Length) return;

            colors[vertexIndex].a = alpha;
            colors[vertexIndex + 1].a = alpha;
            colors[vertexIndex + 2].a = alpha;
            colors[vertexIndex + 3].a = alpha;
        }

        public static bool HasValidCharacters(TMP_Text text)
        {
            return text != null && text.textInfo != null && text.textInfo.meshInfo != null;
        }
    }
}
