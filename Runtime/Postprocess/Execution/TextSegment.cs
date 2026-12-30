using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TMPro;

namespace TextPipeline.Postprocess
{
    /// <summary>One routed content range. Its configuration stays fixed for this layout.</summary>
    public sealed class TextSegment : IExecutionUnit
    {
        private readonly TextInfoRange _range;

        public ITextSink Sink { get; }
        public int CharacterIndex => _range.StartIndex;
        public int CharacterCount => _range.CharacterCount;
        public int SourceOrder { get; }
        public TMP_TextInfo TextInfo => _range.TextInfo;
        public IReadOnlyDictionary<string, object> Config { get; }

        internal TextSegment(ITextSink sink, int sourceOrder, Dictionary<string, object> config,
            TextInfoRange range)
        {
            Sink = sink ?? throw new ArgumentNullException(nameof(sink));
            if (range.TextInfo == null) throw new ArgumentException("Unbound text range.", nameof(range));
            SourceOrder = sourceOrder;
            _range = range;
            Config = new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(config));
        }

        public TextInfoRange.Enumerator GetEnumerator() => _range.GetEnumerator();
        public void Execute(ExecutionContext context) => Sink.Execute(this, context);
        public void Interrupt(ExecutionContext context, InterruptReason reason) =>
            Sink.Interrupt(this, context, reason);
    }
}
