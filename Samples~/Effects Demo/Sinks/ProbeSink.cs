using System.Text;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 实例生命周期与契约探针：
    /// 覆盖全部 4 种数据类型（String / Float / Int / Boolean）、scope/mode 隔离、
    /// 嵌套属性继承、Skip 固化以及单标记 mark(message)。
    /// </summary>
    [Markup("probe", defaultMode: ExecutionMode.Persistence)]
    public sealed class ProbeSink : TextSink
    {
        private static readonly Color[] ScopePalette =
        {
            new(0.22f, 0.74f, 0.97f),
            new(1f, 0.62f, 0.26f),
            new(0.37f, 0.92f, 0.83f),
            new(0.75f, 0.55f, 1f)
        };

        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "default";

        [MarkupProperty("strength", MarkupDataType.Float)]
        public float Strength { get; set; } = 0.65f;

        [MarkupProperty("count", MarkupDataType.Int)]
        public int Count { get; set; } = 1;

        [MarkupProperty("active", MarkupDataType.Boolean)]
        public bool Active { get; set; } = true;

        private static int _nextId;
        private readonly int _id = ++_nextId;
        private TextSegment _active;
        private string _trackedLabel;
        private ExecutionMode _mode;
        private float _age;
        private float _segmentStart;
        private bool _stopped;

        [MarkupMethod("mark")]
        public void Mark([MarkupParam("message", MarkupDataType.String)] string message = "default")
            => DemoTrace.Record($"probe #{_id} mark: {message}");

        public override void Execute(MethodSegment segment, ExecutionContext context)
        {
            if (DemoSegments.IsReady(segment, context))
                base.Execute(segment, context);
        }

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            var config = segment.Config;
            string label = (string)config["label"];
            _mode = context.Mode;
            _age = context.ElapsedTime;

            if (_trackedLabel == null)
            {
                _trackedLabel = label;
                DemoTrace.Record($"probe #{_id} bound [{_mode}] {label}", DemoTraceCategory.Lifetime);
            }

            DemoLifetimeTracker.Report(label, _id, _mode, _age, true);

            if (!DemoSegments.IsReady(segment, context))
                return;

            if (!(bool)config["active"])
            {
                DemoTrace.Record($"probe #{_id} {label} skipped (active=false)");
                context.TryComplete(segment);
                return;
            }

            int cycles = Mathf.Max(0, (int)config["count"]);
            float strength = (float)config["strength"];

            if (_active != segment)
            {
                _active = segment;
                _segmentStart = context.ElapsedTime;
                var text = new StringBuilder(segment.CharacterCount);
                foreach (ref var glyph in segment) text.Append(glyph.character);
                DemoTrace.Record($"probe #{_id} {label} begin strength={strength:0.##} count={cycles}: {text}");
            }

            // count == 0 表示持续呼吸脉冲，适合直观观察 scope 实例存活时长。
            if (cycles == 0)
            {
                float wave = 0.55f + 0.45f * Mathf.Sin(_age * strength * Mathf.PI * 2f);
                Paint(segment, wave);
                return;
            }

            float elapsed = context.ElapsedTime - _segmentStart;
            float duration = 0.5f * cycles;
            bool done = elapsed >= duration;
            float pulse = done ? 1f : 0.6f - 0.4f * Mathf.Cos(2f * Mathf.PI * elapsed / 0.5f);
            Paint(segment, pulse * strength);

            if (!done) return;
            context.Freeze(segment, TextChannels.Colors32);
            context.TryComplete(segment);
            DemoTrace.Record($"probe #{_id} {label} end");
            _active = null;
        }

        public override void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
        {
            if (reason == InterruptReason.Skip && unit is TextSegment text && (bool)text.Config["active"])
            {
                Paint(text, (float)text.Config["strength"]);
                context.Freeze(text, TextChannels.Colors32);
                DemoTrace.Record($"probe #{_id} skipped to final state");
                return;
            }

            if (reason != InterruptReason.Skip)
            {
                if (_active == unit)
                    DemoTrace.Record($"probe #{_id} interrupted ({reason})", DemoTraceCategory.Lifetime);
                MarkStopped();
            }
        }

        public override void Dispose() => MarkStopped();

        private void Paint(TextSegment segment, float strength)
        {
            var tint = ScopePalette[Mathf.Abs(_id) % ScopePalette.Length];
            DemoSegments.Tint(segment, tint, strength);
        }

        private void MarkStopped()
        {
            if (_stopped || _trackedLabel == null) return;
            _stopped = true;
            DemoLifetimeTracker.Report(_trackedLabel, _id, _mode, _age, false);
            DemoTrace.Record($"probe #{_id} stopped (age {_age:0.0}s)", DemoTraceCategory.Lifetime);
        }
    }
}
