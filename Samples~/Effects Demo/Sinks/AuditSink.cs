using System.Collections;
using System.Text;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 诊断演示 Sink：覆盖 String / Float / Int / Boolean 四种属性类型、嵌套覆盖恢复、
    /// <c>scope</c> 隔离以及带参/无参单标记方法调用。
    /// </summary>
    [Markup("audit")]
    public sealed class AuditSink : ITextSinkCoroutine
    {
        private static int _nextInstanceId;

        private readonly int _instanceId = ++_nextInstanceId;
        private readonly StringBuilder _contentBuilder = new(64);
        private int _runCount;

        public AuditSink()
        {
            DemoTrace.Record($"audit #{_instanceId} created");
        }

        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "default";

        [MarkupProperty("strength", MarkupDataType.Float)]
        public float Strength { get; set; } = 0.5f;

        [MarkupProperty("count", MarkupDataType.Int)]
        public int Count { get; set; } = 1;

        [MarkupProperty("enabled", MarkupDataType.Boolean)]
        public bool Enabled { get; set; } = true;

        public ITextPipeline TextPipeline { get; set; }

        [MarkupMethod("mark")]
        public void Mark([MarkupParam("message", MarkupDataType.String)] string message = "default")
        {
            DemoTrace.Record($"audit #{_instanceId} mark: {message} (label={Label})");
        }

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            if (segments == null || segments.Length == 0) yield break;

            var run = ++_runCount;
            DemoTrace.Record($"audit #{_instanceId} run {run} begin");
            var completed = false;
            try
            {
                foreach (var segment in segments)
                    yield return segment.DoEffect(this, Pulse);
                completed = true;
            }
            finally
            {
                DemoTrace.Record($"audit #{_instanceId} run {run} {(completed ? "end" : "cancelled")}");
            }
        }

        private IEnumerator Pulse(TextInfoRange range)
        {
            _contentBuilder.Clear();
            for (var i = 0; i < range.CharacterCount; i++)
                _contentBuilder.Append(range.CharacterAt(i).character);

            DemoTrace.Record(
                $"audit #{_instanceId} {Label} begin strength={Strength:0.##} count={Count} enabled={Enabled}: {_contentBuilder}");

            if (!Enabled)
            {
                DemoTrace.Record($"audit #{_instanceId} {Label} skipped");
                yield break;
            }

            var cool = new Color(0.55f, 0.78f, 1f);
            var warm = new Color(1f, 0.65f, 0.2f);
            var cycles = Mathf.Max(1, Count);
            var duration = 0.55f * cycles;
            var elapsed = 0f;

            while (elapsed < duration)
            {
                var phase = elapsed / duration * cycles * Mathf.PI * 2f;
                var pulse = 0.2f + 0.8f * (0.5f - 0.5f * Mathf.Cos(phase));
                Paint(range, Color.Lerp(cool, warm, Mathf.Clamp01(Strength) * pulse));
                elapsed += Time.deltaTime;
                yield return null;
            }

            Paint(range, Color.Lerp(cool, warm, Mathf.Clamp01(Strength)));
            DemoTrace.Record($"audit #{_instanceId} {Label} end");
        }

        private void Paint(TextInfoRange range, Color tint)
        {
            var text = TextPipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) return;

            var color = (Color32)tint;
            var textInfo = text.textInfo;
            foreach (ref var character in range)
                MeshSnapshotHelper.SetCharacterColor(textInfo, character, color, preserveAlpha: true);

            text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
        }
    }
}
