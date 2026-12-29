namespace TextPipeline.Postprocess
{
    public enum ExecutionMode
    {
        Appearance,
        Persistence,
        Disappearance
    }

    public enum InterruptReason
    {
        Skip,
        Replace,
        Disable,
        Destroy
    }

    /// <summary>One source occurrence. SourceOrder is independent of the frame's traversal order.</summary>
    public interface IExecutionUnit
    {
        ITextSink Sink { get; }
        int CharacterIndex { get; }
        int SourceOrder { get; }
        void Execute(ExecutionContext context);
        void Interrupt(ExecutionContext context, InterruptReason reason);
    }
}
