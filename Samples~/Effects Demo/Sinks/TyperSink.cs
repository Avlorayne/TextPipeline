using System.Collections;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>打字机效果 Sink：通过 <c>maxVisibleCharacters</c> 逐字显现，并支持 <c>pause</c> 协程单标记。</summary>
    [Markup("typer")]
    public sealed class TyperSink : ITextSinkCoroutine
    {
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 18f;

        public ITextPipeline TextPipeline { get; set; }

        [MarkupMethod("pause")]
        public IEnumerator Pause([MarkupParam("seconds", MarkupDataType.Float)] float seconds)
        {
            var duration = Mathf.Max(0f, seconds);
            DemoTrace.Record($"typer pause {duration:0.##}s");
            if (duration > 0f)
                yield return new WaitForSeconds(duration);
        }

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            var text = TextPipeline?.textMesh;
            if (text == null) yield break;

            // 空段守卫：scope=0 历史实例在新文本不含 typer 时仍会被调度，避免重置 maxVisibleCharacters。
            if (segments == null || segments.Length == 0)
            {
                text.maxVisibleCharacters = int.MaxValue;
                yield break;
            }

            text.maxVisibleCharacters = 0;
            try
            {
                foreach (var segment in segments)
                    yield return segment.DoEffect(this, Reveal);
                text.maxVisibleCharacters = int.MaxValue;
            }
            finally
            {
                if (TextPipeline?.textMesh != null)
                    TextPipeline.textMesh.maxVisibleCharacters = int.MaxValue;
            }
        }

        private IEnumerator Reveal(TextInfoRange range)
        {
            for (var i = 0; i < range.CharacterCount; i++)
            {
                TextPipeline.textMesh.maxVisibleCharacters++;
                yield return new WaitForSeconds(1f / Mathf.Max(1f, Speed));
            }
        }
    }
}
