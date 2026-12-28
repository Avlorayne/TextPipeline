using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Per-build routing. No live sink or signpost is stored in the syntax tree.</summary>
    public sealed class InstanceTree
    {
        private readonly ITextSinkBase[] processors;
        private readonly IReadOnlyList<ITextSinkBase>[] routes;
        public BoundDocument Document { get; }
        public IReadOnlyList<ITextSinkBase> Sinks { get; }

        internal InstanceTree(BoundDocument document, ITextSinkBase[] processors,
            IReadOnlyList<ITextSinkBase>[] routes, List<ITextSinkBase> sinks)
        {
            Document = document;
            this.processors = processors;
            this.routes = routes;
            Sinks = sinks.AsReadOnly();
        }

        public ITextSinkBase GetProcessor(Node node) => processors[Document.Model.Tree.IdOf(node)];
        public IReadOnlyList<ITextSinkBase> GetSignPost(BlockNode block) => routes[Document.Model.Tree.IdOf(block)];
    }

    public sealed class InstanceTreeBuilder
    {
        private readonly Dictionary<string, ITextSinkBase> defaults = new();

        public InstanceTree Build(BoundDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var nodes = document.Model.Tree.Nodes;
            var processors = new ITextSinkBase[nodes.Count];
            var routes = new IReadOnlyList<ITextSinkBase>[nodes.Count];
            var scoped = new Dictionary<(string, int), ITextSinkBase>();
            var active = new List<ITextSinkBase>();

            foreach (var node in nodes)
            {
                var binding = document.Model.GetBinding(node);
                if (binding == null) continue;
                if (document.IsTruncated && !document.ContainsAnchor(document.Model.GetSpan(node).StartIndex))
                    continue;
                string name = node is BlockNode block ? block.Markup : ((SingleMarkerNode)node).Markup;
                int scope = binding.ScopeNum;
                ITextSinkBase sink;
                if (scope == 0)
                {
                    if (!defaults.TryGetValue(name, out sink) || sink.GetType() != binding.SinkType)
                        defaults[name] = sink = (ITextSinkBase)Activator.CreateInstance(binding.SinkType);
                    if (!active.Contains(sink)) active.Add(sink);
                }
                else if (!scoped.TryGetValue((name, scope), out sink))
                    scoped.Add((name, scope), sink = (ITextSinkBase)Activator.CreateInstance(binding.SinkType));
                processors[node.NodeId] = sink;
            }

            // IDs follow preorder. In reverse order every child's routes are ready before its parent.
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                if (nodes[i] is not BlockNode block) continue;
                var related = new List<ITextSinkBase>();
                foreach (var child in block.Children)
                {
                    if (child is BlockNode)
                    {
                        foreach (var sink in routes[child.NodeId])
                            if (!related.Contains(sink)) related.Add(sink);
                    }
                    else if (processors[child.NodeId] is { } marker && !related.Contains(marker))
                        related.Add(marker);
                }
                if (processors[i] is { } own && !related.Contains(own)) related.Add(own);
                routes[i] = related.AsReadOnly();
            }

            active.AddRange(scoped.Values);
            return new InstanceTree(document, processors, routes, active);
        }
    }
}
