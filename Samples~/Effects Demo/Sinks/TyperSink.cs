using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Samples
{
    [Markup("typer")]
    public sealed class TyperSink : TextSink
    {
        [MarkupProperty("speed", MarkupDataType.Float)]
        public float Speed { get; set; } = 18f;

        private float _continueAt;
        private float _pause;
        private int _visible;

        [MarkupMethod("pause")]
        public void Pause([MarkupParam("seconds", MarkupDataType.Float)] float seconds)
        {
            _pause = Mathf.Max(0f, seconds);
            DemoTrace.Record($"typer pause {_pause:0.##}s");
        }

        public override void Execute(MethodSegment segment, ExecutionContext context)
        {
            if (!DemoSegments.Ready(segment, context)) return;
            if (segment.TryInvoke()) _continueAt = context.ElapsedTime + _pause;
            if (context.ElapsedTime >= _continueAt) context.TryComplete(segment);
        }

        public override void Execute(TextSegment segment, ExecutionContext context)
        {
            if (!DemoSegments.Ready(segment, context))
            {
                DemoSegments.HideAfter(segment, 0);
                return;
            }

            float interval = 1f / Mathf.Max(1f, (float)segment.Config["speed"]);
            while (_visible < segment.CharacterCount && context.ElapsedTime >= _continueAt)
            {
                ++_visible;
                _continueAt += interval;
            }
            if (_visible < segment.CharacterCount)
                DemoSegments.HideAfter(segment, _visible);
            else
            {
                _visible = 0;
                context.TryComplete(segment);
            }
        }
    }
}
