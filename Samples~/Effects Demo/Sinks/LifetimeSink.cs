using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("lifetime")]
    public sealed class LifetimeSink : TextSink
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "scope 0";
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = .6f;

        private static int _nextId;
        private readonly int _id = ++_nextId;
        private string _label;
        private float _age;

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            string label = (string)segment.Config["label"];
            if (_label == null)
                DemoTrace.Record($"lifetime #{_id} bound to {label}", DemoTraceCategory.Lifetime);
            _label = label;
            _age = context.ElapsedTime;
            DemoLifetimeTracker.Report(label, _id, 1, _age, true);
            float phase = _age * (float)segment.Config["speed"] * Mathf.PI * 2f;
            var tint = label == "scope 0" ? Color.cyan : new Color(1f, .65f, .2f);
            DemoSegments.Tint(segment, tint, .6f + .4f * Mathf.Sin(phase));
        }

        private void Stop()
        {
            if (_label == null) return;
            DemoLifetimeTracker.Report(_label, _id, 1, _age, false);
            DemoTrace.Record($"lifetime #{_id} stopped (age {_age:0.0}s)", DemoTraceCategory.Lifetime);
            _label = null;
        }

        public override void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason) => Stop();
        public override void Dispose() => Stop();
    }
}
