using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 阶段感知的淡入/淡出位移效果：
    /// 在 <c>disappearance</c> 阶段自动从不透明淡出到透明，在其余阶段淡入。
    /// </summary>
    [Markup("fade", defaultMode: ExecutionMode.Appearance)]
    public sealed class FadeSink : TextSink
    {
        [MarkupProperty("duration", MarkupDataType.Float)]
        public float Duration { get; set; } = 0.5f;

        [MarkupProperty("rise", MarkupDataType.Float)]
        public float Rise { get; set; } = 10f;

        private bool _loggedStart;

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            bool exiting = context.Mode == ExecutionMode.Disappearance;
            if (!_loggedStart)
            {
                _loggedStart = true;
                DemoTrace.Record(
                    $"fade {(exiting ? "out" : "in")} started ({context.Mode})",
                    DemoTraceCategory.Lifetime);
            }

            float duration = Mathf.Max(0.05f, (float)segment.Config["duration"]);
            float rise = (float)segment.Config["rise"];
            float t = Mathf.Clamp01(context.ElapsedTime / duration);
            float eased = 1f - (1f - t) * (1f - t);

            float alpha = exiting ? 1f - eased : eased;
            float offsetY = exiting ? eased * rise : (1f - eased) * -rise;

            DemoSegments.ScaleAlpha(segment, alpha);
            DemoSegments.ShiftY(segment, offsetY);

            if (t >= 1f)
            {
                if (exiting)
                {
                    DemoSegments.ScaleAlpha(segment, 0f);
                    DemoTrace.Record("fade out completed", DemoTraceCategory.Lifetime);
                }
                context.TryComplete(segment);
            }
        }

        public override void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
        {
            if (reason == InterruptReason.Skip && unit is TextSegment segment &&
                context.Mode == ExecutionMode.Disappearance)
            {
                DemoSegments.ScaleAlpha(segment, 0f);
            }
        }
    }
}
