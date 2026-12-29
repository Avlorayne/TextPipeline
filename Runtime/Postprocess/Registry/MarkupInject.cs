using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    internal static class MarkupInject
    {
        internal static Dictionary<string, object> Snapshot(ITextSink sink, MarkupDeclaration declaration)
        {
            var properties = declaration.Properties;
            var snapshot = new Dictionary<string, object>(properties.Count);
            for (int i = 0; i < properties.Count; i++)
            {
                var property = properties[i];
                snapshot.Add(property.Name, property.Getter(sink));
            }
            return snapshot;
        }
    }
}
