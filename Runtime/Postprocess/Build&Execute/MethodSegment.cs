using System;

namespace TextPipeline.Postprocess
{
    /// <summary>A method and its arguments bound at build time. The sink decides when to invoke it.</summary>
    public sealed class MethodSegment : IExecutionUnit
    {
        private Action _invoke;

        public ITextSink Sink { get; }
        public int CharacterIndex { get; }
        public int SourceOrder { get; }
        public bool HasInvoked => _invoke == null;

        internal MethodSegment(ITextSink sink, int characterIndex, int sourceOrder, Action invoke)
        {
            Sink = sink ?? throw new ArgumentNullException(nameof(sink));
            if (characterIndex < 0) throw new ArgumentOutOfRangeException(nameof(characterIndex));
            CharacterIndex = characterIndex;
            SourceOrder = sourceOrder;
            _invoke = invoke ?? throw new ArgumentNullException(nameof(invoke));
        }

        /// <summary>Starting a side effect and completing a wait are separate operations.</summary>
        public bool TryInvoke()
        {
            var invoke = _invoke;
            if (invoke == null) return false;

            // Consume before calling into user code, including reentrant callbacks.
            _invoke = null;
            invoke();
            return true;
        }

        public void Execute(ExecutionContext context) => Sink.Execute(this, context);

        public void Interrupt(ExecutionContext context, InterruptReason reason) =>
            Sink.Interrupt(this, context, reason);
    }
}
