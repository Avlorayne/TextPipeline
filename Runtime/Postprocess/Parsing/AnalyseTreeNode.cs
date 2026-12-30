using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Half-open offsets in the parser input, before any markup removal.</summary>
    public readonly struct InputSpan
    {
        public int StartIndex { get; }
        public int EndIndex { get; }
        public int Length => EndIndex - StartIndex;

        internal InputSpan(int start, int end)
        {
            StartIndex = start;
            EndIndex = end;
        }

        public override string ToString() => $"[{StartIndex},{EndIndex})";
    }

    public abstract class Node
    {
        public int NodeId { get; }
        public BlockNode Parent { get; }
        public InputSpan InputSpan { get; private protected set; }

        internal Node(int id, BlockNode parent, InputSpan span)
        {
            NodeId = id;
            Parent = parent;
            InputSpan = span;
        }
    }

    public class BlockNode : Node
    {
        public string Markup { get; }
        public string ScopeText { get; }
        public string ModeText { get; }
        public IReadOnlyList<NamedValue> Properties { get; }
        public IReadOnlyList<Node> Children { get; private set; }
        public InputSpan OpeningSpan { get; }
        public InputSpan? ClosingSpan { get; private set; }

        internal BlockNode(int id, BlockNode parent, InputSpan opening, string markup, string scope,
            NamedValue[] properties, string mode = null) : base(id, parent, default)
        {
            Markup = markup;
            ScopeText = scope;
            ModeText = mode;
            OpeningSpan = opening;
            Properties = Array.AsReadOnly(properties);
        }

        // The parser gives up its frame when publishing the children. Blocks close exactly once.
        internal void Close(List<Node> children, int bodyEnd, InputSpan? closing)
        {
            if (Children != null) throw new InvalidOperationException("Block already closed.");
            Children = children.AsReadOnly();
            InputSpan = new InputSpan(OpeningSpan.EndIndex, bodyEnd);
            ClosingSpan = closing;
        }
    }

    public sealed class RootNode : BlockNode
    {
        internal RootNode() : base(0, null, default, null, null, Array.Empty<NamedValue>()) { }
    }

    public sealed class SingleMarkerNode : Node
    {
        public string Markup { get; }
        public string MethodName { get; }
        public string ScopeText { get; }
        public string ModeText { get; }
        public ParsedParameters Parameters { get; }

        internal SingleMarkerNode(int id, BlockNode parent, InputSpan span, string markup, string method,
            string scope, ParsedParameters parameters, string mode = null) : base(id, parent, span)
        {
            Markup = markup;
            MethodName = method;
            ScopeText = scope;
            ModeText = mode;
            Parameters = parameters;
        }
    }

    public sealed class ContentNode : Node
    {
        internal ContentNode(int id, BlockNode parent, InputSpan span) : base(id, parent, span) { }
    }

    public enum ValueKind { String, Number, Boolean }

    public readonly struct ParsedValue
    {
        public ValueKind Kind { get; }
        public string Text { get; }
        public InputSpan InputSpan { get; }

        internal ParsedValue(ValueKind kind, string text, InputSpan span = default)
        {
            Kind = kind;
            Text = text;
            InputSpan = span;
        }
    }

    public readonly struct NamedValue
    {
        public string Name { get; }
        public ParsedValue Value { get; }

        internal NamedValue(string name, ParsedValue value)
        {
            Name = name;
            Value = value;
        }
    }

    public readonly struct ParsedParameters
    {
        public static readonly ParsedParameters None = new(false, default, Array.Empty<NamedValue>());
        public bool IsSingleValue { get; }
        public ParsedValue SingleValue { get; }
        public IReadOnlyList<NamedValue> NamedValues { get; }

        private ParsedParameters(bool single, ParsedValue value, NamedValue[] named)
        {
            IsSingleValue = single;
            SingleValue = value;
            NamedValues = Array.AsReadOnly(named);
        }

        internal static ParsedParameters Single(ParsedValue value) => new(true, value, Array.Empty<NamedValue>());
        internal static ParsedParameters Named(NamedValue[] values) => new(false, default, values);
    }
}
