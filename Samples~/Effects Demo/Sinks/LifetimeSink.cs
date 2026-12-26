using System.Collections;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 演示 <c>scope = 0</c>（按宿主复用实例）与非零 <c>scope</c>（每次解析重建实例）生命周期差异的 Sink。
    /// </summary>
    [Markup("lifetime")]
    public sealed class LifetimeSink : ITextSinkCoroutine
    {
        private static int _nextInstanceId;

        private readonly int _instanceId = ++_nextInstanceId;
        private int _runCount;
        private float _age;
        private string _lastLabel;

        public LifetimeSink()
        {
            DemoTrace.Record($"lifetime #{_instanceId} created", DemoTraceCategory.Lifetime);
        }

        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "scope 0";

        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 0.6f;

        public ITextPipeline TextPipeline { get; set; }

        public IEnumerator PostProcess(TextSegment[] segments)
        {
            if (segments == null || segments.Length == 0) yield break;

            var text = TextPipeline?.textMesh;
            if (!MeshSnapshotHelper.HasValidCharacters(text)) yield break;

            var run = ++_runCount;
            DemoTrace.Record($"lifetime #{_instanceId} run {run} begin (age {_age:0.0}s)", DemoTraceCategory.Lifetime);
            try
            {
                while (true)
                {
                    _age += Time.deltaTime;
                    foreach (var segment in segments)
                        segment.DoEffect(this, Paint);
                    text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
                    yield return null;
                }
            }
            finally
            {
                if (_lastLabel != null)
                    DemoLifetimeTracker.Report(_lastLabel, _instanceId, run, _age, false);
                DemoTrace.Record($"lifetime #{_instanceId} run {run} stopped (age {_age:0.0}s)", DemoTraceCategory.Lifetime);
            }
        }

        private void Paint(TextInfoRange range)
        {
            if (_lastLabel != Label)
            {
                _lastLabel = Label;
                DemoTrace.Record($"lifetime #{_instanceId} bound to {Label}", DemoTraceCategory.Lifetime);
            }

            DemoLifetimeTracker.Report(Label, _instanceId, _runCount, _age, true);

            var bright = 0.3f + 0.7f * (0.5f + 0.5f * Mathf.Sin(_age * Mathf.Max(0.01f, Speed) * Mathf.PI * 2f));
            var accent = Label == "scope 0"
                ? new Color(0.18f, 0.83f, 0.98f)
                : new Color(1f, 0.56f, 0.22f);
            var tint = (Color32)Color.Lerp(new Color(0.14f, 0.19f, 0.28f), accent, bright);

            var textInfo = TextPipeline.textMesh.textInfo;
            foreach (ref var character in range)
                MeshSnapshotHelper.SetCharacterColor(textInfo, character, tint, preserveAlpha: true);
        }
    }
}
