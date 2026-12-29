using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    internal static class MarkupInject
    {
        internal static Dictionary<string, object> Snapshot(ITextSink sink)
        {
            var snapshot = new Dictionary<string, object>();
            foreach (var name in MarkupRegistry.LookupForProperties(sink.GetType()))
                snapshot.Add(name, MarkupRegistry.Get(sink, name));
            return snapshot;
        }
    }
}
