using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("audit")]
    public sealed class AuditSink : TextSink
    {
        [MarkupProperty("label", MarkupDataType.String)]
        public string Label { get; set; } = "default";
        [MarkupProperty("strength", MarkupDataType.Float)]
        public float Strength { get; set; } = .5f;
        [MarkupProperty("count", MarkupDataType.Int)]
        public int Count { get; set; } = 1;
        [MarkupProperty("enabled", MarkupDataType.Boolean)]
        public bool Enabled { get; set; } = true;

        private static int _nextId;
        private readonly int _id = ++_nextId;
        private TextSegment _active;
        private float _start;

        [MarkupMethod("mark")]
        public void Mark([MarkupParam("message", MarkupDataType.String)] string message = "default")
            => DemoTrace.Record($"audit #{_id} mark: {message}");

        public override void Execute(MethodSegment segment, ExecutionContext context)
        {
            if (DemoSegments.Ready(segment, context)) base.Execute(segment, context);
        }

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            if (!DemoSegments.Ready(segment, context)) return;
            var config = segment.Config;
            string label = (string)config["label"];
            if (!(bool)config["enabled"])
            {
                DemoTrace.Record($"audit #{_id} {label} skipped");
                context.TryComplete(segment);
                return;
            }
            int cycles = Mathf.Max(1, (int)config["count"]);
            float strength = (float)config["strength"];
            if (_active != segment)
            {
                _active = segment;
                _start = context.ElapsedTime;
                var content = new System.Text.StringBuilder();
                foreach (ref var glyph in segment) content.Append(glyph.character);
                DemoTrace.Record($"audit #{_id} {label} begin strength={strength:0.##} count={cycles}: {content}");
            }

            float elapsed = context.ElapsedTime - _start;
            bool done = elapsed >= .55f * cycles;
            float pulse = done ? 1f : .6f - .4f * Mathf.Cos(2f * Mathf.PI * elapsed / .55f);
            Paint(segment, pulse * strength);
            if (!done) return;
            context.Freeze(segment, TextChannels.Colors32);
            context.TryComplete(segment);
            DemoTrace.Record($"audit #{_id} {label} end");
            _active = null;
        }

        private static void Paint(TextSegment segment, float strength) =>
            DemoSegments.Tint(segment, Color.Lerp(new Color(.55f, .78f, 1f),
                new Color(1f, .65f, .2f), strength), strength);

        public override void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
        {
            if (reason == InterruptReason.Skip && unit is TextSegment text && (bool)text.Config["enabled"])
            {
                Paint(text, (float)text.Config["strength"]);
                context.Freeze(text, TextChannels.Colors32);
            }
            if (unit == _active && reason != InterruptReason.Skip)
                DemoTrace.Record($"audit #{_id} cancelled");
        }
    }
}
