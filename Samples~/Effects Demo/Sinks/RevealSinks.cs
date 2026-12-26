using System;
using System.Collections;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>串行段调度示例：段 A 完整结束后才开始推进段 B。</summary>
    [Markup("serial")]
    public sealed class SerialRevealSink : ITextSinkCoroutine
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "segment";

        [MarkupProperty("frames", MarkupDataType.Int)]
        public int Frames { get; set; } = 30;

        public ITextPipeline TextPipeline { get; set; }

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            if (segments == null || segments.Length == 0) yield break;

            foreach (var segment in segments)
                yield return segment.DoEffect(this,
                    range => RevealAnimation.Run(TextPipeline, range, "serial", Label, Frames));
        }
    }

    /// <summary>并行段调度示例：手动驱动各段 <see cref="IEnumerator.MoveNext"/> 交错推进。</summary>
    [Markup("parallel")]
    public sealed class ParallelRevealSink : ITextSinkCoroutine
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "segment";

        [MarkupProperty("frames", MarkupDataType.Int)]
        public int Frames { get; set; } = 30;

        public ITextPipeline TextPipeline { get; set; }

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            if (segments == null || segments.Length == 0) yield break;

            var text = TextPipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) yield break;

            var runs = new IEnumerator[segments.Length];
            for (var i = 0; i < segments.Length; i++)
                runs[i] = segments[i].DoEffect(this, Reveal);

            try
            {
                var active = runs.Length;
                while (active > 0)
                {
                    for (var i = 0; i < runs.Length; i++)
                    {
                        if (runs[i] == null) continue;
                        if (runs[i].MoveNext()) continue;
                        (runs[i] as IDisposable)?.Dispose();
                        runs[i] = null;
                        active--;
                    }

                    text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
                    if (active > 0)
                        yield return null;
                }
            }
            finally
            {
                for (var i = 0; i < runs.Length; i++)
                {
                    (runs[i] as IDisposable)?.Dispose();
                    runs[i] = null;
                }
            }
        }

        private IEnumerator Reveal(TextInfoRange range)
        {
            return RevealAnimation.Run(TextPipeline, range, "parallel", Label, Frames);
        }
    }

    internal static class RevealAnimation
    {
        public static IEnumerator Run(ITextPipeline pipeline, TextInfoRange range,
            string mode, string label, int frames)
        {
            var text = pipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) yield break;

            var waitFrames = Mathf.Max(1, frames);
            var textInfo = text.textInfo;
            DemoTrace.Record($"{mode} {label} begin ({waitFrames} frames/char)");

            for (var i = 0; i < range.CharacterCount; i++)
                MeshSnapshotHelper.SetCharacterAlpha(textInfo, range.CharacterAt(i), 0);
            text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
            yield return null;

            for (var i = 0; i < range.CharacterCount; i++)
            {
                for (var frame = 0; frame < waitFrames; frame++)
                    yield return null;
                MeshSnapshotHelper.SetCharacterAlpha(textInfo, range.CharacterAt(i), 255);
                text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
            }

            DemoTrace.Record($"{mode} {label} end");
        }
    }
}
