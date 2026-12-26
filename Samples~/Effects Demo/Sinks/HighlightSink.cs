using System.Collections.Generic;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 同步 <see cref="ITextSink"/> 示例：无需协程即可在单次排版中完成顶点着色与即时标记回调。
    /// 支持命名颜色（gold/cyan/coral/lime/violet/white）或十六进制色值（#RRGGBB）。
    /// 通过订阅 <see cref="TMP_Text.OnPreRenderText"/> 确保后续 Layout/Canvas Rebuild 后依然保持着色，且不重复触发单标记。
    /// </summary>
    [Markup("highlight")]
    public sealed class HighlightSink : ITextSink
    {
        private struct ColorOverride
        {
            public int MaterialIndex;
            public int VertexIndex;
            public Color Target;
            public float Weight;
        }

        private readonly List<ColorOverride> _overrides = new();
        private TMP_Text _boundText;

        [MarkupProperty("color", MarkupDataType.String)]
        public string ColorName { get; set; } = "gold";

        [MarkupProperty("intensity", MarkupDataType.Float)]
        public float Intensity { get; set; } = 0.85f;

        public ITextPipeline TextPipeline { get; set; }

        [MarkupMethod("note")]
        public void Note([MarkupParam("text", MarkupDataType.String)] string text = "sync marker")
        {
            DemoTrace.Record($"highlight note: {text} (color={ColorName}, intensity={Intensity:0.##})");
        }

        public void PostProcess(TextSegment[] segments)
        {
            Detach();
            _overrides.Clear();

            if (segments == null || segments.Length == 0) return;

            var text = TextPipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) return;

            var textInfo = text.textInfo;
            foreach (var segment in segments)
            {
                segment.DoEffect(this, range =>
                {
                    var target = ResolveColor(ColorName);
                    var weight = Mathf.Clamp01(Intensity);
                    foreach (ref var character in range)
                    {
                        if (!character.isVisible) continue;
                        var matIndex = character.materialReferenceIndex;
                        var vertexIndex = character.vertexIndex;
                        if ((uint)matIndex >= (uint)textInfo.meshInfo.Length) continue;

                        var colors = textInfo.meshInfo[matIndex].colors32;
                        if (colors == null || vertexIndex + 3 >= colors.Length) continue;

                        _overrides.Add(new ColorOverride
                        {
                            MaterialIndex = matIndex,
                            VertexIndex = vertexIndex,
                            Target = target,
                            Weight = weight
                        });
                    }
                });
            }

            if (_overrides.Count == 0) return;

            _boundText = text;
            _boundText.OnPreRenderText += ApplyOverrides;
            ApplyOverrides(textInfo);
            text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
        }

        private void Detach()
        {
            if (_boundText == null) return;
            _boundText.OnPreRenderText -= ApplyOverrides;
            _boundText = null;
        }

        private void ApplyOverrides(TMP_TextInfo textInfo)
        {
            if (textInfo == null || textInfo.meshInfo == null) return;

            for (var i = 0; i < _overrides.Count; i++)
            {
                var item = _overrides[i];
                if ((uint)item.MaterialIndex >= (uint)textInfo.meshInfo.Length) continue;
                var colors = textInfo.meshInfo[item.MaterialIndex].colors32;
                if (colors == null || item.VertexIndex + 3 >= colors.Length) continue;

                for (var corner = 0; corner < 4; corner++)
                {
                    var idx = item.VertexIndex + corner;
                    var original = (Color)colors[idx];
                    var blended = Color.Lerp(original, item.Target, item.Weight);
                    blended.a = original.a;
                    colors[idx] = blended;
                }
            }
        }

        private static Color ResolveColor(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new Color(1f, 0.82f, 0.25f, 1f);

            switch (value.Trim().ToLowerInvariant())
            {
                case "gold": return new Color(1f, 0.82f, 0.25f, 1f);
                case "cyan": return new Color(0.28f, 0.85f, 0.98f, 1f);
                case "coral": return new Color(1f, 0.48f, 0.42f, 1f);
                case "lime": return new Color(0.55f, 0.95f, 0.42f, 1f);
                case "violet": return new Color(0.75f, 0.56f, 1f, 1f);
                case "white": return Color.white;
            }

            return ColorUtility.TryParseHtmlString(value.Trim(), out var parsed)
                ? parsed
                : new Color(1f, 0.82f, 0.25f, 1f);
        }
    }
}
