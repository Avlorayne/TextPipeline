using System;
using System.Collections.Generic;
using Superpower.Model;

namespace TextPipeline.Postprocess
{
    /// <summary>Only grammar and structural recovery decide which nodes enter the stack.</summary>
    public sealed class SyntaxParser
    {
        private sealed class Frame
        {
            public readonly BlockNode Block;
            public readonly List<Node> Children = new();

            public Frame(BlockNode block) => Block = block;
        }

        private readonly string source;
        private readonly List<Frame> stack = new();
        private readonly List<Node> nodes = new();
        private readonly List<MarkupCandidate> candidates = new();
        private readonly List<MarkupParseDiagnostic> diagnostics = new();
        private Frame Current => stack[stack.Count - 1];

        private SyntaxParser(string source)
        {
            this.source = source;
            var root = new RootNode();
            nodes.Add(root);
            stack.Add(new Frame(root));
        }

        public static SyntaxTree Parse(string characterStream)
        {
            if (characterStream == null) throw new ArgumentNullException(nameof(characterStream));
            return new SyntaxParser(characterStream).ParseDocument();
        }

        private SyntaxTree ParseDocument()
        {
            var remaining = new TextSpan(source);
            int contentStart = 0;
            int index = 0;
            while (index < source.Length)
            {
                char character = source[index];
                if (character == '<' && LooksLikeTagCandidate(source, index))
                {
                    AddContent(contentStart, index);
                    remaining = ParseCandidate(remaining.Skip(index - contentStart));
                    index = contentStart = remaining.Position.Absolute;
                    continue;
                }

                if (character == '&')
                {
                    if (index + 1 < source.Length && source[index + 1] is '<' or '>' or '&')
                    {
                        index += 2;
                        continue;
                    }

                    diagnostics.Add(new MarkupParseDiagnostic(MarkupParseErrorKind.Lexical, index, index + 1,
                        "正文中的 & 必须使用 &&、&< 或 &> 转义。"));
                }
                else if (character == '>')
                {
                    diagnostics.Add(new MarkupParseDiagnostic(MarkupParseErrorKind.Lexical, index, index + 1,
                        "正文中的 > 必须使用 &> 转义。"));
                }
                index++;
            }

            AddContent(contentStart, source.Length);
            while (stack.Count > 0) Close(source.Length, null);
            return new SyntaxTree(source, nodes, candidates, diagnostics);
        }

        private void AddContent(int start, int end)
        {
            if (start < end) Add(new ContentNode(nodes.Count, Current.Block, new InputSpan(start, end)));
        }

        private void Add(Node node)
        {
            nodes.Add(node);
            Current.Children.Add(node);
        }

        private TextSpan ParseCandidate(TextSpan input)
        {
            int start = input.Position.Absolute;
            bool closing = source[start + 1] == '/';
            var name = MarkupGrammar.Name(input.Skip(closing ? 2 : 1));
            if (!name.HasValue) return Recover(input, closing, name);
            if (closing)
            {
                var end = MarkupGrammar.BlockEnd(name.Remainder);
                if (!end.HasValue) return Recover(input, true, name);
                var span = new InputSpan(start, end.Remainder.Position.Absolute);
                int match = stack.Count - 1;
                while (match > 0 && stack[match].Block.Markup != name.Value) match--;
                if (match == 0)
                {
                    var error = new MarkupParseDiagnostic(MarkupParseErrorKind.Contextual, start, span.EndIndex,
                        $"孤立的结束标签 </{name.Value}> 已忽略。");
                    diagnostics.Add(error);
                    candidates.Add(new MarkupCandidate(CandidateKind.Closing, span, name.Value, null, error));
                }
                else
                {
                    while (stack.Count - 1 > match) Close(start, null);
                    candidates.Add(new MarkupCandidate(CandidateKind.Closing, span, name.Value, Current.Block));
                    Close(start, span);
                }
                return end.Remainder;
            }

            var tail = MarkupGrammar.TagTail(name.Remainder);
            if (!tail.HasValue) return Recover(input, false, name);
            var tagSpan = new InputSpan(start, tail.Remainder.Position.Absolute);
            var value = tail.Value;
            if (value.Method != null)
            {
                var marker = new SingleMarkerNode(nodes.Count, Current.Block, tagSpan, name.Value,
                    value.Method, value.ScopeText, value.Parameters, value.ModeText);
                Add(marker);
                candidates.Add(new MarkupCandidate(CandidateKind.Single, tagSpan, name.Value, marker));
            }
            else
            {
                var block = new BlockNode(nodes.Count, Current.Block, tagSpan, name.Value,
                    value.ScopeText, value.Properties, value.ModeText);
                Add(block);
                candidates.Add(new MarkupCandidate(CandidateKind.Opening, tagSpan, name.Value, block));
                stack.Add(new Frame(block));
            }
            return tail.Remainder;
        }

        private void Close(int end, InputSpan? closing)
        {
            Current.Block.Close(Current.Children, end, closing);
            stack.RemoveAt(stack.Count - 1);
        }

        private TextSpan Recover(TextSpan input, bool closing, Result<string> name)
        {
            int start = input.Position.Absolute;
            int end = FindTagRecoveryBoundary(source, start);
            var error = new MarkupParseDiagnostic(GuessCandidateErrorKind(source, start), start, end,
                closing ? "结束标签不符合语法。" : "标签不符合语法。");
            diagnostics.Add(error);

            // A known prefix of a foreign name (e.g. <wave.foo>) cannot claim that tag.
            string markup = null;
            if (name.HasValue)
            {
                int next = name.Remainder.Position.Absolute;
                if (next == source.Length || char.IsWhiteSpace(source[next]) || source[next] is ':' or '|' or '>')
                    markup = name.Value;
            }

            candidates.Add(new MarkupCandidate(CandidateKind.Invalid, new InputSpan(start, end), markup, null, error));
            return input.Skip(end - start);
        }

        private static bool LooksLikeTagCandidate(string source, int index)
        {
            if (index + 1 >= source.Length) return false;

            char next = source[index + 1];
            return next == '/' || IsAsciiLetter(next);
        }

        private static bool IsAsciiLetter(char character)
        {
            return character >= 'A' && character <= 'Z' || character >= 'a' && character <= 'z';
        }

        private static MarkupParseErrorKind GuessCandidateErrorKind(string source, int startIndex)
        {
            int cursor = startIndex + 1;
            if (cursor < source.Length && source[cursor] == '/') cursor++;
            return cursor < source.Length && source[cursor] >= 'A' && source[cursor] <= 'Z'
                ? MarkupParseErrorKind.Lexical
                : MarkupParseErrorKind.Syntax;
        }

        private static int FindTagRecoveryBoundary(string source, int startIndex)
        {
            bool quoted = false;
            for (int index = startIndex + 1; index < source.Length; index++)
            {
                char character = source[index];
                if (quoted && character == '\\' && index + 1 < source.Length)
                {
                    index++;
                    continue;
                }

                if (character == '"')
                {
                    quoted = !quoted;
                    continue;
                }

                if (!quoted && character == '>') return index + 1;
            }

            return source.Length;
        }
    }
}
