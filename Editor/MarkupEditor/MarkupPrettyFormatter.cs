using System;
using System.Collections.Generic;
using System.Text;

namespace TextPipeline.Editor
{
    public readonly struct MarkupPrettyFormatOptions
    {
        public string IndentUnit { get; }
        public bool NormalizeTagSpacing { get; }
        public bool ExpandTmpTags { get; }

        public static MarkupPrettyFormatOptions Default => new("    ", normalizeTagSpacing: false, expandTmpTags: false);
        public static MarkupPrettyFormatOptions Canonical => new("    ", normalizeTagSpacing: true, expandTmpTags: false);

        public MarkupPrettyFormatOptions(string indentUnit = "    ", bool normalizeTagSpacing = false, bool expandTmpTags = false)
        {
            IndentUnit = string.IsNullOrEmpty(indentUnit) ? "    " : indentUnit;
            NormalizeTagSpacing = normalizeTagSpacing;
            ExpandTmpTags = expandTmpTags;
        }
    }

    /// <summary>
    /// Formats Canonical Raw Text Pipeline markup into natural, escape-free Pretty-Printed markup:
    /// - Every structural tag sits alone on its own indented line.
    /// - Real spaces (' ') are preserved directly right after each content line's block indentation (no \s escape).
    /// - Single line breaks in Pretty are visual soft wraps / tag separators; real newlines ('\n') in Raw
    ///   are represented directly by blank lines (no \n escape).
    /// </summary>
    public static class MarkupPrettyFormatter
    {
        public static string Format(string rawText) => Format(rawText, MarkupPrettyFormatOptions.Default);

        public static string Format(string rawText, MarkupPrettyFormatOptions options)
        {
            if (string.IsNullOrEmpty(rawText)) return string.Empty;

            var outputLines = new List<string>();
            var openBlocks = new List<string>();
            string indentUnit = string.IsNullOrEmpty(options.IndentUnit) ? "    " : options.IndentUnit;
            bool hasNonEmptyLine = false;

            int contentStart = 0;
            int index = 0;
            while (index < rawText.Length)
            {
                if (rawText[index] == '<' &&
                    MarkupTagClassifier.TryReadStructuralTag(rawText, index, options.ExpandTmpTags, out var tag))
                {
                    if (index > contentStart)
                    {
                        EmitContentLines(rawText, contentStart, index, openBlocks.Count, indentUnit, outputLines, ref hasNonEmptyLine);
                    }

                    string rawTagText = rawText.Substring(tag.StartIndex, tag.Length);
                    string formattedTag = options.NormalizeTagSpacing
                        ? MarkupTagClassifier.NormalizeTagSpacing(rawTagText)
                        : CollapseTagNewlinesOnly(rawTagText);

                    switch (tag.Kind)
                    {
                        case StructuralTagKind.Closing:
                        {
                            int match = FindMatchingOpenBlock(openBlocks, tag.Name);
                            if (match >= 0)
                                openBlocks.RemoveRange(match, openBlocks.Count - match);
                            outputLines.Add(BuildIndent(indentUnit, openBlocks.Count) + formattedTag);
                            break;
                        }
                        case StructuralTagKind.SingleMarker:
                        {
                            outputLines.Add(BuildIndent(indentUnit, openBlocks.Count) + formattedTag);
                            break;
                        }
                        default:
                        {
                            outputLines.Add(BuildIndent(indentUnit, openBlocks.Count) + formattedTag);
                            openBlocks.Add(tag.Name);
                            break;
                        }
                    }

                    hasNonEmptyLine = true;
                    index = contentStart = tag.EndIndex;
                    continue;
                }

                index++;
            }

            if (contentStart < rawText.Length)
            {
                EmitContentLines(rawText, contentStart, rawText.Length, openBlocks.Count, indentUnit, outputLines, ref hasNonEmptyLine);
            }

            // If the entire Raw text consists strictly of K >= 1 newlines and nothing else,
            // K + 1 empty lines joined by "\n" yield K physical '\n' characters.
            if (!hasNonEmptyLine && outputLines.Count > 0)
            {
                outputLines.Add(string.Empty);
            }

            return string.Join("\n", outputLines);
        }

        internal static int FindMatchingOpenBlock(List<string> openBlocks, string closingName)
        {
            for (int i = openBlocks.Count - 1; i >= 0; i--)
            {
                if (string.Equals(openBlocks[i], closingName, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private static void EmitContentLines(
            string rawText,
            int start,
            int end,
            int indentLevel,
            string indentUnit,
            List<string> outputLines,
            ref bool hasNonEmptyLine)
        {
            string indent = BuildIndent(indentUnit, indentLevel);
            int segStart = start;
            int i = start;

            while (i < end)
            {
                char c = rawText[i];
                if (c == '\r' || c == '\n')
                {
                    if (i > segStart)
                    {
                        outputLines.Add(indent + rawText.Substring(segStart, i - segStart));
                        hasNonEmptyLine = true;
                    }

                    // Each real line break in Raw becomes a blank line in Pretty.
                    outputLines.Add(string.Empty);

                    if (c == '\r' && i + 1 < end && rawText[i + 1] == '\n')
                        i += 2;
                    else
                        i += 1;

                    segStart = i;
                    continue;
                }

                i++;
            }

            if (segStart < end)
            {
                outputLines.Add(indent + rawText.Substring(segStart, end - segStart));
                hasNonEmptyLine = true;
            }
        }

        private static string CollapseTagNewlinesOnly(string tagText)
        {
            if (tagText.IndexOf('\n') < 0 && tagText.IndexOf('\r') < 0)
                return tagText;

            var sb = new StringBuilder(tagText.Length);
            bool inQuotes = false;
            int i = 0;
            while (i < tagText.Length)
            {
                char c = tagText[i];
                if (inQuotes)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < tagText.Length)
                        sb.Append(tagText[++i]);
                    else if (c == '"')
                        inQuotes = false;
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = true;
                    sb.Append(c);
                    i++;
                    continue;
                }

                if (c == '\r' || c == '\n')
                {
                    while (i < tagText.Length && char.IsWhiteSpace(tagText[i])) i++;
                    if (i < tagText.Length && tagText[i] != '>' && sb.Length > 0 && sb[sb.Length - 1] != ' ' && sb[sb.Length - 1] != '<')
                        sb.Append(' ');
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }

        private static string BuildIndent(string unit, int level)
        {
            if (level <= 0) return string.Empty;
            if (level == 1) return unit;
            var sb = new StringBuilder(unit.Length * level);
            for (int i = 0; i < level; i++) sb.Append(unit);
            return sb.ToString();
        }
    }
}
