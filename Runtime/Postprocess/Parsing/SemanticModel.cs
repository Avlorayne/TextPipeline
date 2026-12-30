using System;
using System.Collections.Generic;
using System.Text;

namespace TextPipeline.Postprocess
{
    /// <summary>Half-open character offsets after removing the markers owned by this analysis.</summary>
    public readonly struct FormalSpan
    {
        public int StartIndex { get; }
        public int EndIndex { get; }
        public int CharacterCount => EndIndex - StartIndex;

        internal FormalSpan(int start, int end)
        {
            StartIndex = start;
            EndIndex = end;
        }

        public override string ToString() => $"[{StartIndex},{EndIndex})";
    }

    /// <summary>Only valid registered operations have a binding. Values are already converted.</summary>
    public sealed class MarkupBinding
    {
        public MarkupDeclaration Declaration { get; }
        public Type SinkType => Declaration.SinkType;
        public MarkupDeclaration.Method? Method { get; }
        internal object[] Arguments { get; }
        public int ScopeNum { get; }
        public ExecutionMode Mode { get; }
        public IReadOnlyList<KeyValuePair<string, object>> Values { get; }

        internal MarkupBinding(MarkupDeclaration declaration, int scope, ExecutionMode mode,
            KeyValuePair<string, object>[] values, MarkupDeclaration.Method? method, object[] arguments)
        {
            Declaration = declaration;
            Method = method;
            Arguments = arguments;
            ScopeNum = scope;
            Mode = mode;
            Values = values == null ? Array.Empty<KeyValuePair<string, object>>() : Array.AsReadOnly(values);
        }
    }

    public sealed class SemanticModel
    {
        private readonly MarkupBinding[] bindings;
        private readonly FormalSpan[] spans;
        public SyntaxTree Tree { get; }
        public IReadOnlyList<InputSpan> RemovedSpans { get; }
        public IReadOnlyList<MarkupParseDiagnostic> Diagnostics { get; }
        public int CharacterCount => spans[0].CharacterCount;
        internal bool HasBindings { get; }

        internal SemanticModel(SyntaxTree tree, MarkupBinding[] bindings, List<InputSpan> removed,
            List<MarkupParseDiagnostic> diagnostics)
        {
            Tree = tree;
            this.bindings = bindings;
            RemovedSpans = removed.AsReadOnly();
            Diagnostics = diagnostics.AsReadOnly();

            // Node endpoints never fall inside a candidate. Count complete removals before each
            // endpoint without allocating an offset table for every character of long plain text.
            var prefix = new int[removed.Count + 1];
            for (int i = 0; i < removed.Count; i++) prefix[i + 1] = prefix[i] + removed[i].Length;

            int Project(int index)
            {
                int lo = 0, hi = removed.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (removed[mid].EndIndex <= index) lo = mid + 1;
                    else hi = mid;
                }
                return index - prefix[lo];
            }

            spans = new FormalSpan[tree.Nodes.Count];
            foreach (var node in tree.Nodes)
            {
                spans[node.NodeId] = new FormalSpan(Project(node.InputSpan.StartIndex), Project(node.InputSpan.EndIndex));
                if (bindings[node.NodeId] != null) HasBindings = true;
            }
        }

        public MarkupBinding GetBinding(Node node) => bindings[Tree.IdOf(node)];
        public FormalSpan GetSpan(Node node) => spans[Tree.IdOf(node)];

        /// <summary>Materialise the retained parser characters on demand, without TMP layout.</summary>
        public string GetText()
        {
            if (RemovedSpans.Count == 0) return Tree.Input;
            var result = new StringBuilder(CharacterCount);
            int start = 0;
            foreach (var span in RemovedSpans)
            {
                result.Append(Tree.Input, start, span.StartIndex - start);
                start = span.EndIndex;
            }
            return result.Append(Tree.Input, start, Tree.Input.Length - start).ToString();
        }
    }
}
