using System;
using System.Collections.Generic;
using System.Linq;

namespace TextPipeline.Postprocess
{
    public static class PostProcessorExecute
    {
        public static void Execute(ITextSinkBase sink, InstanceTree instances)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            if (instances == null) throw new ArgumentNullException(nameof(instances));

            var document = instances.Document;
            var model = document.Model;
            var steps = new List<TextSegment>();
            Visit(document.Root, MarkupInject.GetSinkSnapshot(sink), false);
            if (steps.Count == 0 && document.IsTruncated) return;

            if (sink is ITextSink normalSink)
                normalSink.PostProcess(steps.ToArray());
            else if (sink is ITextSinkCoroutine coroutineSink)
                sink.TextPipeline.StartSinkCoroutine(coroutineSink.PostProcess, steps.ToArray());

            void Visit(BlockNode parent, Dictionary<string, object> properties, bool active)
            {
                var body = model.GetSpan(parent);
                int cursor = body.StartIndex;
                foreach (var child in parent.Children)
                {
                    var span = model.GetSpan(child);
                    // A block covers its body. Retained opening/closing tags and recovered
                    // candidates without a node occupy the gaps between child ranges.
                    if (active && cursor < span.StartIndex && document.ContainsAnchor(cursor))
                        steps.Add(new TextSegment(properties, document.GetRange(cursor, span.StartIndex)));
                    if (!document.ContainsAnchor(span.StartIndex)) return;
                    cursor = span.EndIndex;

                    if (child is BlockNode block)
                    {
                        if (instances.GetProcessor(block) == sink)
                        {
                            var inherited = new Dictionary<string, object>(properties);
                            foreach (var pair in model.GetBinding(block).Values)
                                inherited[pair.Key] = pair.Value;
                            Visit(block, inherited, true);
                        }
                        else if (active || instances.GetSignPost(block).Contains(sink))
                            Visit(block, properties, active);
                    }
                    else if (child is SingleMarkerNode marker && instances.GetProcessor(marker) == sink)
                        steps.Add(new TextSegment(properties, marker.MethodName, model.GetBinding(marker).Values.ToArray()));
                    else if (active && span.CharacterCount != 0)
                        steps.Add(new TextSegment(properties, document.GetRange(child)));
                }

                if (active && cursor < body.EndIndex && document.ContainsAnchor(cursor))
                    steps.Add(new TextSegment(properties, document.GetRange(cursor, body.EndIndex)));
            }
        }
    }
}
