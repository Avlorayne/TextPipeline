using System;
using TextPipeline.Postprocess;

namespace TextPipeline
{
    /// <summary>One synchronous effect instance per concrete type, scope and mode.</summary>
    public interface ITextSink : IDisposable
    {
        void Execute(TextSegment segment, ExecutionContext context);
        void Execute(MethodSegment segment, ExecutionContext context);
        void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason);
    }
}
