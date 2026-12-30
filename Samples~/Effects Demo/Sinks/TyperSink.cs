using System.Collections.Generic;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>按独立段进度逐字显现，并支持按 SourceOrder 串行等待必填参数 pause(seconds)。</summary>
    [Markup("typer", defaultMode: ExecutionMode.Appearance)]
    public sealed class TyperSink : TextSink
    {
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 18f;

        private readonly Dictionary<TextSegment, int> _visibleCounts = new();
        private float _continueAt;
        private float _pause;

        [MarkupMethod("pause")]
        public void Pause([MarkupParam("seconds", MarkupDataType.Float, allowDefault: false)] float seconds)
        {
            _pause = Mathf.Max(0f, seconds);
            DemoTrace.Record($"typer pause {_pause:0.##}s");
        }

        public override void Execute(MethodSegment segment, ExecutionContext context)
        {
            if (!DemoSegments.IsReady(segment, context)) return;
            if (segment.TryInvoke())
                _continueAt = context.ElapsedTime + _pause;
            if (context.ElapsedTime >= _continueAt)
                context.TryComplete(segment);
        }

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            if (!DemoSegments.IsReady(segment, context))
            {
                DemoSegments.HideAfter(segment, 0);
                return;
            }

            if (!_visibleCounts.TryGetValue(segment, out int visible))
                visible = 0;

            float interval = 1f / Mathf.Max(1f, (float)segment.Config["speed"]);
            while (visible < segment.CharacterCount && context.ElapsedTime >= _continueAt)
            {
                ++visible;
                _continueAt += interval;
            }

            if (visible < segment.CharacterCount)
            {
                _visibleCounts[segment] = visible;
                DemoSegments.HideAfter(segment, visible);
                return;
            }

            _visibleCounts.Remove(segment);
            context.TryComplete(segment);
        }
    }
}
