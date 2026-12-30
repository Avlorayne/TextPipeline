using System;
using System.Collections.Generic;
using System.Text;

namespace TextPipeline.Editor
{
    public enum PrettyDiagnosticSeverity
    {
        Info,
        Warning,
        Error
    }

    public sealed class PrettyFormatDiagnostic
    {
        public PrettyDiagnosticSeverity Severity { get; }
        public int PrettyStartOffset { get; }
        public int PrettyEndOffset { get; }
        public string Message { get; }

        public PrettyFormatDiagnostic(PrettyDiagnosticSeverity severity, int prettyStartOffset, int prettyEndOffset, string message)
        {
            Severity = severity;
            PrettyStartOffset = prettyStartOffset;
            PrettyEndOffset = prettyEndOffset;
            Message = message;
        }
    }

    public readonly struct PrettyOffsetRange : IEquatable<PrettyOffsetRange>
    {
        public int StartOffset { get; }
        public int EndOffset { get; }
        public int Length => EndOffset - StartOffset;

        public PrettyOffsetRange(int startOffset, int endOffset)
        {
            StartOffset = startOffset;
            EndOffset = endOffset;
        }

        public bool Contains(int offset) => offset >= StartOffset && offset < EndOffset;
        public bool Equals(PrettyOffsetRange other) => StartOffset == other.StartOffset && EndOffset == other.EndOffset;
        public override bool Equals(object obj) => obj is PrettyOffsetRange other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(StartOffset, EndOffset);
    }

    public sealed class PrettyCompileResult
    {
        public string RawText { get; }
        public PrettyRawSourceMap SourceMap { get; }
        public IReadOnlyList<PrettyFormatDiagnostic> FormatDiagnostics { get; }

        /// <summary>
        /// Physical line ranges [StartOffset, EndOffset] in Pretty text that act as blank lines (-> real '\n').
        /// </summary>
        public IReadOnlyList<PrettyOffsetRange> BlankNewlineLines { get; }

        /// <summary>
        /// Character spans in Pretty text that are real boundary/standalone spaces (leading spaces after block indent,
        /// trailing spaces at end of content lines, or space-only lines).
        /// </summary>
        public IReadOnlyList<PrettyOffsetRange> RealBoundarySpaceSpans { get; }

        internal PrettyCompileResult(
            string rawText,
            PrettyRawSourceMap sourceMap,
            List<PrettyFormatDiagnostic> formatDiagnostics,
            List<PrettyOffsetRange> blankNewlineLines,
            List<PrettyOffsetRange> realBoundarySpaceSpans)
        {
            RawText = rawText;
            SourceMap = sourceMap;
            FormatDiagnostics = formatDiagnostics.AsReadOnly();
            BlankNewlineLines = blankNewlineLines.AsReadOnly();
            RealBoundarySpaceSpans = realBoundarySpaceSpans.AsReadOnly();
        }
    }

    /// <summary>
    /// Compiles escape-free Pretty-Printed authoring markup into Canonical Non-Pretty Raw language text:
    /// - Strips up to (nestingDepth * indentSize) formatting indent spaces from each standalone content line.
    /// - Preserves all remaining spaces (leading spaces beyond indent, internal spaces, and trailing spaces) directly as ' '.
    /// - Converts each blank line into a real '\n' character, while treating single line breaks as soft wraps.
    /// </summary>
    public static class MarkupPrettyCompiler
    {
        public const int DefaultIndentSize = 4;

        private sealed class BuilderState
        {
            public readonly StringBuilder Raw = new();
            public readonly List<PrettyRawSourceMap.Segment> Segments = new();
            public readonly List<PrettyFormatDiagnostic> Diagnostics = new();
            public readonly List<PrettyOffsetRange> BlankNewlineLines = new();
            public readonly List<PrettyOffsetRange> RealBoundarySpaceSpans = new();

            public void AppendOneToOne(string prettyText, int prettyStart, int length)
            {
                if (length <= 0) return;
                int rawStart = Raw.Length;
                Raw.Append(prettyText, prettyStart, length);

                if (Segments.Count > 0)
                {
                    var last = Segments[Segments.Count - 1];
                    if (last.IsOneToOne && last.RawEnd == rawStart && last.PrettyEnd == prettyStart)
                    {
                        Segments[Segments.Count - 1] = new PrettyRawSourceMap.Segment(
                            last.RawStart,
                            last.RawLength + length,
                            last.PrettyStart,
                            last.PrettyLength + length,
                            isOneToOne: true);
                        return;
                    }
                }

                Segments.Add(new PrettyRawSourceMap.Segment(rawStart, length, prettyStart, length, isOneToOne: true));
            }

            public void AppendMappedChar(char rawChar, int prettyStart, int prettyLength)
            {
                int rawStart = Raw.Length;
                Raw.Append(rawChar);
                bool oneToOne = prettyLength == 1;
                if (oneToOne && Segments.Count > 0)
                {
                    var last = Segments[Segments.Count - 1];
                    if (last.IsOneToOne && last.RawEnd == rawStart && last.PrettyEnd == prettyStart)
                    {
                        Segments[Segments.Count - 1] = new PrettyRawSourceMap.Segment(
                            last.RawStart,
                            last.RawLength + 1,
                            last.PrettyStart,
                            last.PrettyLength + 1,
                            isOneToOne: true);
                        return;
                    }
                }

                Segments.Add(new PrettyRawSourceMap.Segment(rawStart, 1, prettyStart, Math.Max(0, prettyLength), isOneToOne: oneToOne));
            }

            public void RecordBoundarySpaces(string prettyText, int contentStart, int contentEnd)
            {
                if (contentStart >= contentEnd) return;

                int leadEnd = contentStart;
                while (leadEnd < contentEnd && prettyText[leadEnd] == ' ')
                    leadEnd++;

                if (leadEnd == contentEnd)
                {
                    RealBoundarySpaceSpans.Add(new PrettyOffsetRange(contentStart, contentEnd));
                    return;
                }

                if (leadEnd > contentStart)
                    RealBoundarySpaceSpans.Add(new PrettyOffsetRange(contentStart, leadEnd));

                int trailStart = contentEnd;
                while (trailStart > leadEnd && prettyText[trailStart - 1] == ' ')
                    trailStart--;

                if (trailStart < contentEnd)
                    RealBoundarySpaceSpans.Add(new PrettyOffsetRange(trailStart, contentEnd));
            }
        }

        private readonly struct LineSlice
        {
            public readonly int Start;
            public readonly int End;
            public readonly int BreakEnd;

            public LineSlice(int start, int end, int breakEnd)
            {
                Start = start;
                End = end;
                BreakEnd = breakEnd;
            }
        }

        public static PrettyCompileResult Compile(string prettyText, bool expandTmpTags = false, int indentSize = DefaultIndentSize)
        {
            prettyText ??= string.Empty;
            if (indentSize <= 0) indentSize = DefaultIndentSize;

            var state = new BuilderState();

            // Pure line-breaks document (e.g. "\n", "\n\n" with no tags or other characters):
            // Each physical line break represents one '\n'.
            if (prettyText.Length > 0 && IsStrictlyLineBreaks(prettyText))
            {
                int k = 0;
                while (k < prettyText.Length)
                {
                    int brStart = k;
                    if (prettyText[k] == '\r' && k + 1 < prettyText.Length && prettyText[k + 1] == '\n')
                        k += 2;
                    else
                        k += 1;

                    state.BlankNewlineLines.Add(new PrettyOffsetRange(brStart, brStart));
                    state.AppendMappedChar('\n', brStart, k - brStart);
                }

                string pureRaw = state.Raw.ToString();
                return new PrettyCompileResult(
                    pureRaw,
                    new PrettyRawSourceMap(prettyText, pureRaw, state.Segments),
                    state.Diagnostics,
                    state.BlankNewlineLines,
                    state.RealBoundarySpaceSpans);
            }

            var openBlocks = new List<string>();
            int chunkStart = 0;
            int index = 0;
            bool afterStructuralTag = false;

            while (index < prettyText.Length)
            {
                if (prettyText[index] == '<' &&
                    MarkupTagClassifier.TryReadStructuralTag(prettyText, index, expandTmpTags, out var tag))
                {
                    CompileContentChunk(
                        prettyText,
                        chunkStart,
                        tag.StartIndex,
                        hasLeadingTag: afterStructuralTag,
                        hasTrailingTag: true,
                        expectedIndent: openBlocks.Count * indentSize,
                        state);

                    CompileStructuralTag(prettyText, tag.StartIndex, tag.EndIndex, state);
                    UpdateBlockStack(openBlocks, tag);

                    afterStructuralTag = true;
                    index = chunkStart = tag.EndIndex;
                    continue;
                }

                index++;
            }

            CompileContentChunk(
                prettyText,
                chunkStart,
                prettyText.Length,
                hasLeadingTag: afterStructuralTag,
                hasTrailingTag: false,
                expectedIndent: openBlocks.Count * indentSize,
                state);

            string rawText = state.Raw.ToString();
            var map = new PrettyRawSourceMap(prettyText, rawText, state.Segments);
            return new PrettyCompileResult(
                rawText,
                map,
                state.Diagnostics,
                state.BlankNewlineLines,
                state.RealBoundarySpaceSpans);
        }

        private static void UpdateBlockStack(List<string> openBlocks, StructuralTagToken tag)
        {
            switch (tag.Kind)
            {
                case StructuralTagKind.Opening:
                    openBlocks.Add(tag.Name);
                    break;
                case StructuralTagKind.Closing:
                {
                    int match = MarkupPrettyFormatter.FindMatchingOpenBlock(openBlocks, tag.Name);
                    if (match >= 0)
                        openBlocks.RemoveRange(match, openBlocks.Count - match);
                    break;
                }
            }
        }

        private static void CompileStructuralTag(string prettyText, int tagStart, int tagEnd, BuilderState state)
        {
            bool hasNewline = false;
            for (int k = tagStart; k < tagEnd; k++)
            {
                if (prettyText[k] == '\n' || prettyText[k] == '\r')
                {
                    hasNewline = true;
                    break;
                }
            }

            if (!hasNewline)
            {
                state.AppendOneToOne(prettyText, tagStart, tagEnd - tagStart);
                return;
            }

            // Multi-line structural tag: preserve quoted strings verbatim, collapse line breaks + indentation outside quotes.
            bool inQuotes = false;
            int i = tagStart;
            while (i < tagEnd)
            {
                char c = prettyText[i];
                if (inQuotes)
                {
                    state.AppendOneToOne(prettyText, i, 1);
                    if (c == '\\' && i + 1 < tagEnd)
                    {
                        i++;
                        state.AppendOneToOne(prettyText, i, 1);
                    }
                    else if (c == '"')
                    {
                        inQuotes = false;
                    }
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = true;
                    state.AppendOneToOne(prettyText, i, 1);
                    i++;
                    continue;
                }

                if (c == '\r' || c == '\n' || c == ' ' || c == '\t')
                {
                    int wsStart = i;
                    bool sawLineBreak = false;
                    while (i < tagEnd && (prettyText[i] == '\r' || prettyText[i] == '\n' || prettyText[i] == ' ' || prettyText[i] == '\t'))
                    {
                        if (prettyText[i] == '\r' || prettyText[i] == '\n')
                            sawLineBreak = true;
                        i++;
                    }

                    if (!sawLineBreak)
                    {
                        state.AppendOneToOne(prettyText, wsStart, i - wsStart);
                    }
                    else if (i < tagEnd && prettyText[i] != '>' && state.Raw.Length > 0)
                    {
                        char prev = state.Raw[state.Raw.Length - 1];
                        if (prev != '<' && prev != '/' && prev != '(' && prettyText[i] != ')' && prettyText[i] != ',')
                            state.AppendMappedChar(' ', wsStart, i - wsStart);
                    }
                    continue;
                }

                state.AppendOneToOne(prettyText, i, 1);
                i++;
            }
        }

        private static void CompileContentChunk(
            string prettyText,
            int start,
            int end,
            bool hasLeadingTag,
            bool hasTrailingTag,
            int expectedIndent,
            BuilderState state)
        {
            if (start >= end) return;

            var lines = SplitPhysicalLines(prettyText, start, end);
            int totalLines = lines.Count;

            // Single physical line directly between two structural tags on the SAME line
            // (e.g. <wave>Hello</wave>, <wave> Hello </wave>, </wave> <echo>):
            if (totalLines == 1 && hasLeadingTag && hasTrailingTag)
            {
                var single = lines[0];
                if (single.End > single.Start)
                {
                    state.RecordBoundarySpaces(prettyText, single.Start, single.End);
                    state.AppendOneToOne(prettyText, single.Start, single.End - single.Start);
                }
                return;
            }

            for (int lineIndex = 0; lineIndex < totalLines; lineIndex++)
            {
                var slice = lines[lineIndex];

                // 1. Remainder of the leading tag's physical line (after '>' before '\n'):
                if (lineIndex == 0 && hasLeadingTag && totalLines > 1)
                {
                    if (IsAllSpacesOrTabs(prettyText, slice.Start, slice.End))
                    {
                        if (slice.End > slice.Start)
                        {
                            state.Diagnostics.Add(new PrettyFormatDiagnostic(
                                PrettyDiagnosticSeverity.Info,
                                slice.Start,
                                slice.End,
                                "结构标签行尾的尾随空白已忽略；如需真实空格请写在正文行内。"));
                        }
                        continue;
                    }

                    state.RecordBoundarySpaces(prettyText, slice.Start, slice.End);
                    state.AppendOneToOne(prettyText, slice.Start, slice.End - slice.Start);
                    continue;
                }

                // 2. Prefix of the trailing tag's physical line (after '\n' before '<tag>'):
                if (lineIndex == totalLines - 1 && hasTrailingTag && totalLines > 1)
                {
                    if (IsAllSpacesOrTabs(prettyText, slice.Start, slice.End))
                    {
                        continue;
                    }

                    int contentStart = StripBlockIndent(prettyText, slice.Start, slice.End, expectedIndent);
                    state.RecordBoundarySpaces(prettyText, contentStart, slice.End);
                    state.AppendOneToOne(prettyText, contentStart, slice.End - contentStart);
                    continue;
                }

                // 3. Standalone content line (or blank line -> real '\n'):
                int strippedStart = StripBlockIndent(prettyText, slice.Start, slice.End, expectedIndent);
                if (strippedStart >= slice.End)
                {
                    state.BlankNewlineLines.Add(new PrettyOffsetRange(slice.Start, slice.End));
                    int mapLen = Math.Max(0, slice.BreakEnd - slice.Start);
                    state.AppendMappedChar('\n', slice.Start, mapLen);
                    continue;
                }

                state.RecordBoundarySpaces(prettyText, strippedStart, slice.End);
                state.AppendOneToOne(prettyText, strippedStart, slice.End - strippedStart);
            }
        }

        /// <summary>
        /// Strips up to <paramref name="expectedIndent"/> ASCII space characters (' ') from the start of a content line.
        /// Spaces beyond <paramref name="expectedIndent"/> and literal tabs ('\t') are preserved as real content characters.
        /// </summary>
        private static int StripBlockIndent(string prettyText, int lineStart, int lineEnd, int expectedIndent)
        {
            if (expectedIndent <= 0 || lineStart >= lineEnd)
                return lineStart;

            int cursor = lineStart;
            int consumed = 0;
            while (cursor < lineEnd && consumed < expectedIndent && prettyText[cursor] == ' ')
            {
                consumed++;
                cursor++;
            }

            return cursor;
        }

        private static List<LineSlice> SplitPhysicalLines(string text, int start, int end)
        {
            var lines = new List<LineSlice>();
            int cursor = start;
            while (cursor <= end)
            {
                int lineStart = cursor;
                while (cursor < end && text[cursor] != '\r' && text[cursor] != '\n')
                    cursor++;
                int lineEnd = cursor;

                if (cursor >= end)
                {
                    lines.Add(new LineSlice(lineStart, lineEnd, lineEnd));
                    break;
                }

                if (text[cursor] == '\r' && cursor + 1 < end && text[cursor + 1] == '\n')
                    cursor += 2;
                else
                    cursor += 1;

                lines.Add(new LineSlice(lineStart, lineEnd, cursor));
            }
            return lines;
        }

        private static bool IsAllSpacesOrTabs(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                if (c != ' ' && c != '\t')
                    return false;
            }
            return true;
        }

        private static bool IsStrictlyLineBreaks(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != '\r' && c != '\n')
                    return false;
            }
            return true;
        }
    }
}
