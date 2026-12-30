using TextPipeline.Postprocess;

namespace TextPipeline
{
    /// <summary>Optional defaults for effects that only handle text. Override method execution to defer markers.</summary>
    public abstract class TextSink : ITextSink
    {
        public virtual void Execute(TextSegment segment, ExecutionContext context) => context.TryComplete(segment);

        public virtual void Execute(MethodSegment segment, ExecutionContext context)
        {
            segment.TryInvoke();
            context.TryComplete(segment);
        }

        public virtual void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason) { }
        public virtual void Dispose() { }
    }
}
