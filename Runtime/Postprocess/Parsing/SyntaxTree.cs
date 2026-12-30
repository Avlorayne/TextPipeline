using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    public enum CandidateKind { Opening, Closing, Single, Invalid }

    public readonly struct MarkupCandidate
    {
        public CandidateKind Kind { get; }
        public InputSpan InputSpan { get; }
        public string Markup { get; }
        public Node Node { get; }
        public MarkupParseDiagnostic Diagnostic { get; }

        internal MarkupCandidate(CandidateKind kind, InputSpan span, string markup, Node node,
            MarkupParseDiagnostic diagnostic = null)
        {
            Kind = kind;
            InputSpan = span;
            Markup = markup;
            Node = node;
            Diagnostic = diagnostic;
        }
    }

    /// <summary>Independent of TMP and the active markup registry. Node IDs are local to this tree.</summary>
    public sealed class SyntaxTree
    {
        public string Input { get; }
        public RootNode Root => (RootNode)Nodes[0];
        public IReadOnlyList<Node> Nodes { get; }
        public IReadOnlyList<MarkupCandidate> Candidates { get; }
        public IReadOnlyList<MarkupParseDiagnostic> Diagnostics { get; }

        internal SyntaxTree(string input, List<Node> nodes, List<MarkupCandidate> candidates,
            List<MarkupParseDiagnostic> diagnostics)
        {
            Input = input;
            Nodes = nodes.AsReadOnly();
            Candidates = candidates.AsReadOnly();
            Diagnostics = diagnostics.AsReadOnly();
        }

        public string GetText(InputSpan span) => Input.Substring(span.StartIndex, span.Length);

        internal int IdOf(Node node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node.NodeId >= Nodes.Count || Nodes[node.NodeId] != node)
                throw new ArgumentException("Node belongs to another syntax tree.", nameof(node));
            return node.NodeId;
        }
    }

    /// <summary>Diagnostic emitted while a markup document is recovered instead of aborted.</summary>
    public sealed class MarkupParseDiagnostic
    {
        public MarkupParseErrorKind Kind { get; }
        public int StartIndex { get; }
        public int EndIndex { get; }
        public string Message { get; }

        internal MarkupParseDiagnostic(MarkupParseErrorKind kind, int startIndex, int endIndex, string message)
        {
            Kind = kind;
            StartIndex = startIndex;
            EndIndex = endIndex;
            Message = message;
        }
    }

    public enum MarkupParseErrorKind
    {
        Lexical,
        Syntax,
        Contextual,
        Contract
    }
}
