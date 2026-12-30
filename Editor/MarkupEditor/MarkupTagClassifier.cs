using System;
using System.Collections.Generic;
using System.Text;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor
{
    public enum StructuralTagKind
    {
        Opening,
        Closing,
        SingleMarker
    }

    public readonly struct StructuralTagToken
    {
        public StructuralTagKind Kind { get; }
        public string Name { get; }
        public int StartIndex { get; }
        public int EndIndex { get; }
        public int Length => EndIndex - StartIndex;
        public bool IsTmpTag { get; }

        public StructuralTagToken(StructuralTagKind kind, string name, int startIndex, int endIndex, bool isTmpTag = false)
        {
            Kind = kind;
            Name = name;
            StartIndex = startIndex;
            EndIndex = endIndex;
            IsTmpTag = isTmpTag;
        }
    }

    /// <summary>
    /// Classifies markup spans into Text Pipeline structural tags vs inline TMP rich-text / plain content.
    /// </summary>
    public static class MarkupTagClassifier
    {
        private static readonly HashSet<string> TmpBuiltInTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "a", "align", "allcaps", "alpha", "b", "br", "color", "cspace",
            "font", "font-weight", "gradient", "i", "indent", "line-height", "line-indent",
            "link", "lowercase", "margin", "margin-left", "margin-right", "mark", "material",
            "mspace", "nobr", "noparse", "page", "pos", "rotate", "s", "size",
            "smallcaps", "space", "sprite", "strikethrough", "style", "sub", "sup",
            "u", "uppercase", "voffset", "width"
        };

        private static readonly HashSet<string> TmpVoidTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "br", "line-indent", "page", "pos", "space", "sprite"
        };

        public static bool IsKnownTmpTag(string name) =>
            !string.IsNullOrEmpty(name) && TmpBuiltInTags.Contains(name);

        public static bool IsValidPipelineIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name) || !IsAsciiLower(name[0])) return false;
            for (int i = 1; i < name.Length; i++)
            {
                if (!IsPipelineNameChar(name[i])) return false;
            }
            return true;
        }

        /// <summary>
        /// Attempts to read an inline TMP rich-text tag starting at <paramref name="startIndex"/>
        /// (such as &lt;b&gt;, &lt;/b&gt;, &lt;color=#FF9F43&gt;, &lt;#FF9F43&gt;, &lt;sprite=0&gt;, &lt;br&gt;).
        /// Registered Text Pipeline tags and tags using Text Pipeline syntax (: or |) return false.
        /// </summary>
        public static bool TryReadInlineTmpTag(string text, int startIndex, out int endIndex)
        {
            endIndex = -1;
            if (string.IsNullOrEmpty(text) || startIndex < 0 || startIndex + 2 >= text.Length)
                return false;
            if (text[startIndex] != '<')
                return false;

            int cursor = startIndex + 1;
            bool isClosing = text[cursor] == '/';
            if (isClosing)
            {
                cursor++;
                if (cursor >= text.Length) return false;
            }

            // Hex color shorthand <#RGB>, <#RGBA>, <#RRGGBB>, <#RRGGBBAA>
            if (!isClosing && text[cursor] == '#')
            {
                int hexStart = cursor + 1;
                int hexCursor = hexStart;
                while (hexCursor < text.Length && IsHexDigit(text[hexCursor]))
                    hexCursor++;

                int hexLen = hexCursor - hexStart;
                if ((hexLen == 3 || hexLen == 4 || hexLen == 6 || hexLen == 8) &&
                    hexCursor < text.Length && text[hexCursor] == '>')
                {
                    endIndex = hexCursor + 1;
                    return true;
                }
                return false;
            }

            if (!IsAsciiLetter(text[cursor]))
                return false;

            int nameStart = cursor;
            cursor++;
            while (cursor < text.Length && IsAnyLetterNameChar(text[cursor], allowUpper: true))
                cursor++;

            string name = text.Substring(nameStart, cursor - nameStart);
            if (!IsKnownTmpTag(name) || cursor >= text.Length)
                return false;

            // Registered Text Pipeline markups always take priority over TMP tag names.
            if (IsValidPipelineIdentifier(name) && MarkupRegistry.Find(name) != null)
                return false;

            char boundary = text[cursor];
            if (boundary != '>' && boundary != '=' && boundary != '"' && !char.IsWhiteSpace(boundary))
                return false;

            int closeEnd = FindClosingAngleBracket(text, cursor);
            if (closeEnd < 0)
                return false;

            int tailCursor = SkipWhiteSpace(text, cursor, closeEnd - 1);
            char firstTail = tailCursor < closeEnd - 1 ? text[tailCursor] : '>';

            if (isClosing)
            {
                if (firstTail != '>') return false;
                endIndex = closeEnd;
                return true;
            }

            // Exclude Text Pipeline property/method ':' or option '|' clauses.
            if (firstTail == ':' || firstTail == '|')
                return false;

            endIndex = closeEnd;
            return true;
        }

        public static bool IsInlineTmpRichTextTag(string text, int startIndex, int endExclusive) =>
            TryReadInlineTmpTag(text, startIndex, out int parsedEnd) && parsedEnd == endExclusive;

        /// <summary>
        /// Attempts to read a structural tag starting at <paramref name="startIndex"/>.
        /// Inline TMP tags return false unless <paramref name="expandTmpTags"/> is true.
        /// </summary>
        public static bool TryReadStructuralTag(
            string text,
            int startIndex,
            bool expandTmpTags,
            out StructuralTagToken token)
        {
            token = default;
            if (string.IsNullOrEmpty(text) || startIndex < 0 || startIndex + 2 >= text.Length)
                return false;
            if (text[startIndex] != '<')
                return false;

            int cursor = startIndex + 1;
            bool isClosing = text[cursor] == '/';
            if (isClosing)
            {
                cursor++;
                if (cursor >= text.Length) return false;
            }

            // TMP hex color shorthand <#FF9F43>
            if (text[cursor] == '#')
            {
                if (!expandTmpTags || isClosing) return false;
                if (!TryReadInlineTmpTag(text, startIndex, out int closeHex)) return false;
                token = new StructuralTagToken(StructuralTagKind.Opening, "color", startIndex, closeHex, isTmpTag: true);
                return true;
            }

            bool startsLower = IsAsciiLower(text[cursor]);
            bool startsUpper = text[cursor] >= 'A' && text[cursor] <= 'Z';
            if (!startsLower && !(expandTmpTags && startsUpper))
                return false;

            int nameStart = cursor;
            cursor++;
            while (cursor < text.Length && IsAnyLetterNameChar(text[cursor], allowUpper: !startsLower || expandTmpTags))
                cursor++;

            string name = text.Substring(nameStart, cursor - nameStart);
            if (cursor >= text.Length)
                return false;

            char boundary = text[cursor];
            bool validPipelineBoundary = boundary == '>' || boundary == ':' || boundary == '|' || char.IsWhiteSpace(boundary);
            bool validTmpAttrBoundary = boundary == '=' || boundary == '"';
            if (!validPipelineBoundary && !validTmpAttrBoundary)
                return false;

            int endIndex = FindClosingAngleBracket(text, cursor);
            if (endIndex < 0)
                return false;

            bool isRegistered = startsLower && IsValidPipelineIdentifier(name) && MarkupRegistry.Find(name) != null;
            int tailCursor = SkipWhiteSpace(text, cursor, endIndex - 1);
            char firstTail = tailCursor < endIndex - 1 ? text[tailCursor] : '>';

            bool hasPipelineSyntax = !isClosing && startsLower && IsValidPipelineIdentifier(name) &&
                                     (firstTail == ':' || firstTail == '|');

            if (validTmpAttrBoundary)
            {
                // '=' immediately after tag name (e.g. <color=#FF9F43>, <sprite=0>) is TMP syntax, not Text Pipeline.
                if (!expandTmpTags || !IsKnownTmpTag(name)) return false;
                var tmpKind = isClosing
                    ? StructuralTagKind.Closing
                    : TmpVoidTags.Contains(name) ? StructuralTagKind.SingleMarker : StructuralTagKind.Opening;
                token = new StructuralTagToken(tmpKind, name.ToLowerInvariant(), startIndex, endIndex, isTmpTag: true);
                return true;
            }

            // Closing tags must only contain optional whitespace before '>' in Text Pipeline grammar.
            if (isClosing && firstTail != '>' && !isRegistered)
            {
                return false;
            }

            if (!isRegistered && !hasPipelineSyntax)
            {
                if (IsKnownTmpTag(name))
                {
                    if (!expandTmpTags) return false;
                    var tmpKind = isClosing
                        ? StructuralTagKind.Closing
                        : TmpVoidTags.Contains(name) ? StructuralTagKind.SingleMarker : StructuralTagKind.Opening;
                    token = new StructuralTagToken(tmpKind, name.ToLowerInvariant(), startIndex, endIndex, isTmpTag: true);
                    return true;
                }

                // Uppercase non-TMP tags (e.g. <Wave>) are lexical errors in Text Pipeline;
                // keep only valid lowercase candidate identifiers as structural tags.
                if (!IsValidPipelineIdentifier(name))
                    return false;
            }

            var kind = ClassifyPipelineTagKind(text, tailCursor, endIndex - 1, isClosing);
            token = new StructuralTagToken(kind, name, startIndex, endIndex, isTmpTag: false);
            return true;
        }

        private static StructuralTagKind ClassifyPipelineTagKind(string text, int tailIndex, int closeBracketIndex, bool isClosing)
        {
            if (isClosing) return StructuralTagKind.Closing;
            if (tailIndex >= closeBracketIndex || text[tailIndex] != ':')
                return StructuralTagKind.Opening;

            int memberStart = SkipWhiteSpace(text, tailIndex + 1, closeBracketIndex);
            if (memberStart >= closeBracketIndex || !IsAsciiLower(text[memberStart]))
                return StructuralTagKind.Opening;

            int cursor = memberStart + 1;
            while (cursor < closeBracketIndex && IsPipelineNameChar(text[cursor]))
                cursor++;

            int afterMember = SkipWhiteSpace(text, cursor, closeBracketIndex);
            if (afterMember < closeBracketIndex && text[afterMember] == '=')
                return StructuralTagKind.Opening;

            return StructuralTagKind.SingleMarker;
        }

        /// <summary>
        /// Normalizes internal whitespace of a structural tag onto a single canonical line,
        /// preserving quoted string literals verbatim.
        /// </summary>
        public static string NormalizeTagSpacing(string tagText)
        {
            if (string.IsNullOrEmpty(tagText) || tagText.Length < 3) return tagText;

            var sb = new StringBuilder(tagText.Length + 8);
            int i = 0;
            int n = tagText.Length;
            bool inQuotes = false;

            while (i < n)
            {
                char c = tagText[i];
                if (inQuotes)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < n)
                    {
                        sb.Append(tagText[++i]);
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
                    sb.Append(c);
                    i++;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    while (i < n && char.IsWhiteSpace(tagText[i])) i++;
                    if (i < n && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        char next = tagText[i];
                        if (prev != '<' && prev != '/' && prev != '(' &&
                            next != '>' && next != ')' && next != ',' && next != '(')
                        {
                            sb.Append(' ');
                        }
                    }
                    continue;
                }

                if ((c == '=' || c == '|') && sb.Length > 0 && sb[sb.Length - 1] != ' ')
                {
                    bool isTmpInlineEquals = c == '=' && !ContainsUnquotedCharBefore(tagText, i, ':') &&
                                             !PrecededByOptionKeyword(sb);
                    if (!isTmpInlineEquals)
                        sb.Append(' ');
                }

                sb.Append(c);

                if (c == ',' || c == '|')
                {
                    int nextNonWs = SkipWhiteSpace(tagText, i + 1, n);
                    if (nextNonWs < n && tagText[nextNonWs] != '>')
                        sb.Append(' ');
                    i = nextNonWs;
                    continue;
                }

                if (c == '=' && sb.Length >= 2 && sb[sb.Length - 2] == ' ')
                {
                    int nextNonWs = SkipWhiteSpace(tagText, i + 1, n);
                    if (nextNonWs < n && tagText[nextNonWs] != '>')
                        sb.Append(' ');
                    i = nextNonWs;
                    continue;
                }

                if (c == ':')
                {
                    bool insideParens = IsInsideParentheses(tagText, i);
                    if (!insideParens)
                    {
                        if (sb.Length >= 2 && sb[sb.Length - 2] != ' ')
                        {
                            sb.Insert(sb.Length - 1, ' ');
                        }
                        int nextNonWs = SkipWhiteSpace(tagText, i + 1, n);
                        if (nextNonWs < n && tagText[nextNonWs] != '>')
                            sb.Append(' ');
                        i = nextNonWs;
                        continue;
                    }
                }

                i++;
            }

            return sb.ToString();
        }

        private static bool PrecededByOptionKeyword(StringBuilder sb)
        {
            string current = sb.ToString().TrimEnd();
            return current.EndsWith("scope", StringComparison.Ordinal) ||
                   current.EndsWith("mode", StringComparison.Ordinal);
        }

        private static bool ContainsUnquotedCharBefore(string text, int limit, char target)
        {
            bool inQuotes = false;
            for (int i = 0; i < limit; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '\\' && i + 1 < limit) i++;
                    else if (c == '"') inQuotes = false;
                }
                else
                {
                    if (c == '"') inQuotes = true;
                    else if (c == target) return true;
                }
            }
            return false;
        }

        private static bool IsInsideParentheses(string text, int limit)
        {
            bool inQuotes = false;
            int depth = 0;
            for (int i = 0; i < limit; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '\\' && i + 1 < limit) i++;
                    else if (c == '"') inQuotes = false;
                }
                else
                {
                    if (c == '"') inQuotes = true;
                    else if (c == '(') depth++;
                    else if (c == ')' && depth > 0) depth--;
                }
            }
            return depth > 0;
        }

        private static int FindClosingAngleBracket(string text, int startIndex)
        {
            bool inQuotes = false;
            for (int i = startIndex; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '\\' && i + 1 < text.Length)
                    {
                        i++;
                        continue;
                    }
                    if (c == '"')
                    {
                        inQuotes = false;
                    }
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == '>')
                {
                    return i + 1;
                }
                else if (c == '<')
                {
                    return -1;
                }
            }
            return -1;
        }

        private static int SkipWhiteSpace(string text, int index, int endExclusive)
        {
            while (index < endExclusive && char.IsWhiteSpace(text[index]))
                index++;
            return index;
        }

        private static bool IsAsciiLower(char c) => c >= 'a' && c <= 'z';

        private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        private static bool IsHexDigit(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        private static bool IsPipelineNameChar(char c) =>
            (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-';

        private static bool IsAnyLetterNameChar(char c, bool allowUpper) =>
            IsPipelineNameChar(c) || (allowUpper && c >= 'A' && c <= 'Z');
    }
}
