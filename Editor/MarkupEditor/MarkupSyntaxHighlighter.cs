using System;
using System.Collections.Generic;
using System.Text;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor
{
    public enum MarkupHighlightRole : byte
    {
        PlainText = 0,
        TagPunctuation,
        RegisteredBlockTag,
        RegisteredSingleTag,
        UnregisteredTag,
        InvalidTag,
        PropertyName,
        MethodName,
        OptionKeyword,
        NumberLiteral,
        StringLiteral,
        BooleanOrModeLiteral,
        TmpRichTextTag,
        PipelineEscape
    }

    /// <summary>
    /// Generates glyph-width-neutral UI Toolkit Rich-Text markup directly from <see cref="MarkupPreviewResult"/>
    /// (SyntaxTree + SemanticModel + MarkupRegistry + PrettyCompileResult) to render live syntax highlighting,
    /// diagnostic underlines/tints, matching tag pairs, light-blue space fills, and blank-line newline badges.
    /// </summary>
    public static class MarkupSyntaxHighlighter
    {
        private readonly struct ThemePalette
        {
            public readonly string PlainText;
            public readonly string TagPunctuation;
            public readonly string RegisteredBlockTag;
            public readonly string RegisteredSingleTag;
            public readonly string UnregisteredTag;
            public readonly string InvalidTag;
            public readonly string PropertyName;
            public readonly string MethodName;
            public readonly string OptionKeyword;
            public readonly string NumberLiteral;
            public readonly string StringLiteral;
            public readonly string BooleanOrModeLiteral;
            public readonly string TmpRichTextTag;
            public readonly string PipelineEscape;

            public readonly string ErrorMark;
            public readonly string WarningMark;
            public readonly string MatchTagMark;
            public readonly string SpaceMark;
            public readonly string BlankNewlineBadge;

            public ThemePalette(bool dark)
            {
                if (dark)
                {
                    PlainText = "#D4D4D4";
                    TagPunctuation = "#808B98";
                    RegisteredBlockTag = "#4EC9B0";
                    RegisteredSingleTag = "#C586C0";
                    UnregisteredTag = "#D7BA7D";
                    InvalidTag = "#F48771";
                    PropertyName = "#9CDCFE";
                    MethodName = "#DCDCAA";
                    OptionKeyword = "#569CD6";
                    NumberLiteral = "#B5CEA8";
                    StringLiteral = "#CE9178";
                    BooleanOrModeLiteral = "#569CD6";
                    TmpRichTextTag = "#7FA668";
                    PipelineEscape = "#D7BA7D";

                    ErrorMark = "#FF4D4D38";
                    WarningMark = "#FFBF002B";
                    MatchTagMark = "#FFFFFF1D";
                    SpaceMark = "#4FC1FF38";
                    BlankNewlineBadge = "#4F667D";
                }
                else
                {
                    PlainText = "#1F1F1F";
                    TagPunctuation = "#6B7785";
                    RegisteredBlockTag = "#007474";
                    RegisteredSingleTag = "#8B2282";
                    UnregisteredTag = "#9E5D00";
                    InvalidTag = "#C72E2E";
                    PropertyName = "#0451A5";
                    MethodName = "#795E26";
                    OptionKeyword = "#0000FF";
                    NumberLiteral = "#098658";
                    StringLiteral = "#A31515";
                    BooleanOrModeLiteral = "#0000FF";
                    TmpRichTextTag = "#3B7A2A";
                    PipelineEscape = "#AF6E00";

                    ErrorMark = "#E5140028";
                    WarningMark = "#D9820024";
                    MatchTagMark = "#005FB81E";
                    SpaceMark = "#38A3FF36";
                    BlankNewlineBadge = "#8396AA";
                }
            }

            public string GetColor(MarkupHighlightRole role)
            {
                return role switch
                {
                    MarkupHighlightRole.TagPunctuation => TagPunctuation,
                    MarkupHighlightRole.RegisteredBlockTag => RegisteredBlockTag,
                    MarkupHighlightRole.RegisteredSingleTag => RegisteredSingleTag,
                    MarkupHighlightRole.UnregisteredTag => UnregisteredTag,
                    MarkupHighlightRole.InvalidTag => InvalidTag,
                    MarkupHighlightRole.PropertyName => PropertyName,
                    MarkupHighlightRole.MethodName => MethodName,
                    MarkupHighlightRole.OptionKeyword => OptionKeyword,
                    MarkupHighlightRole.NumberLiteral => NumberLiteral,
                    MarkupHighlightRole.StringLiteral => StringLiteral,
                    MarkupHighlightRole.BooleanOrModeLiteral => BooleanOrModeLiteral,
                    MarkupHighlightRole.TmpRichTextTag => TmpRichTextTag,
                    MarkupHighlightRole.PipelineEscape => PipelineEscape,
                    _ => PlainText
                };
            }
        }

        [Flags]
        private enum CharDecoration : byte
        {
            None = 0,
            Underline = 1 << 0,
            ErrorBg = 1 << 1,
            WarningBg = 1 << 2,
            MatchPairBg = 1 << 3,
            SpaceBg = 1 << 4
        }

        public static string BuildHighlightedRichText(
            MarkupPreviewResult result,
            int cursorOffset,
            bool darkSkin,
            bool showWhitespaceIndicators)
        {
            if (result == null) return string.Empty;
            string text = result.PrettyText ?? string.Empty;
            if (text.Length == 0)
                return string.Empty;

            var palette = new ThemePalette(darkSkin);
            var roles = new MarkupHighlightRole[text.Length];
            var decorations = new CharDecoration[text.Length];

            // 1. Base scan: pipeline escapes (&<, &>, &&) and inline TMP rich-text tags (<color=...>, <b>, etc.)
            ClassifyContentTokens(text, roles);

            // 2. Overlay parser AST tag tokens (SyntaxTree + SemanticModel + MarkupRegistry)
            if (!result.IsPostPreprocess)
            {
                for (int i = 0; i < result.ParsedTags.Count; i++)
                {
                    var tag = result.ParsedTags[i];
                    ClassifyParsedTagTokens(text, tag, roles);

                    // Highlight matching <block> <-> </block> pair when caret touches either tag
                    if (cursorOffset >= 0 && IsCursorTouchingSpan(cursorOffset, tag.PrettySpan))
                    {
                        ApplyDecoration(decorations, tag.PrettySpan.StartOffset, tag.PrettySpan.EndOffset, CharDecoration.MatchPairBg);
                        if (tag.PartnerPrettySpan.HasValue)
                        {
                            var partner = tag.PartnerPrettySpan.Value;
                            ApplyDecoration(decorations, partner.StartOffset, partner.EndOffset, CharDecoration.MatchPairBg);
                        }
                    }
                }
            }

            // Also color any unclosed in-progress tag currently being typed (e.g. "<shake : int")
            ClassifyUnclosedDraftTags(text, roles);

            // 3. All spaces in the editor area (marked with light-blue background fill when visible whitespace is enabled)
            if (showWhitespaceIndicators)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == ' ')
                        decorations[i] |= CharDecoration.SpaceBg;
                }
            }

            // 4. Parser & Format diagnostics (Error / Warning / Info underlines & background tints)
            for (int i = 0; i < result.Diagnostics.Count; i++)
            {
                var diag = result.Diagnostics[i];
                if (diag.IsPostPreprocess) continue;

                int start = Math.Clamp(diag.PrettySpan.StartOffset, 0, text.Length);
                int end = Math.Clamp(diag.PrettySpan.EndOffset, start, text.Length);
                if (end == start && start < text.Length && text[start] != '\n' && text[start] != '\r')
                    end = start + 1;

                var flag = CharDecoration.Underline;
                if (diag.Severity == PrettyDiagnosticSeverity.Error)
                    flag |= CharDecoration.ErrorBg;
                else if (diag.Severity == PrettyDiagnosticSeverity.Warning)
                    flag |= CharDecoration.WarningBg;

                ApplyDecoration(decorations, start, end, flag);
            }

            // Index blank newline lines by their end offset so we can append a ghost ↵ badge at EOL without shifting characters
            HashSet<int> blankLineEnds = null;
            if (showWhitespaceIndicators && result.Compiled != null && result.Compiled.BlankNewlineLines.Count > 0)
            {
                blankLineEnds = new HashSet<int>();
                for (int i = 0; i < result.Compiled.BlankNewlineLines.Count; i++)
                    blankLineEnds.Add(result.Compiled.BlankNewlineLines[i].EndOffset);
            }

            // 5. Emit width-neutral UI Toolkit Rich Text (never uses <b> or <size> so glyph advance matches TextField 1:1)
            return EmitRichText(text, roles, decorations, blankLineEnds, in palette);
        }

        private static void ClassifyContentTokens(string text, MarkupHighlightRole[] roles)
        {
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '&' && i + 1 < text.Length && (text[i + 1] == '<' || text[i + 1] == '>' || text[i + 1] == '&'))
                {
                    roles[i] = MarkupHighlightRole.PipelineEscape;
                    roles[i + 1] = MarkupHighlightRole.PipelineEscape;
                    i += 2;
                    continue;
                }

                if (c == '<' && MarkupTagClassifier.TryReadInlineTmpTag(text, i, out int tmpEnd))
                {
                    for (int k = i; k < tmpEnd; k++)
                        roles[k] = MarkupHighlightRole.TmpRichTextTag;
                    i = tmpEnd;
                    continue;
                }

                i++;
            }
        }

        private static void ClassifyParsedTagTokens(string text, MarkupEditorTagSpan tag, MarkupHighlightRole[] roles)
        {
            int start = Math.Clamp(tag.PrettySpan.StartOffset, 0, text.Length);
            int end = Math.Clamp(tag.PrettySpan.EndOffset, start, text.Length);
            if (end - start < 2 || text[start] != '<') return;

            MarkupHighlightRole tagNameRole;
            if (tag.Kind == CandidateKind.Invalid)
            {
                tagNameRole = MarkupHighlightRole.InvalidTag;
            }
            else if (tag.Declaration == null)
            {
                tagNameRole = MarkupHighlightRole.UnregisteredTag;
            }
            else if (tag.Kind == CandidateKind.Single)
            {
                tagNameRole = MarkupHighlightRole.RegisteredSingleTag;
            }
            else
            {
                tagNameRole = MarkupHighlightRole.RegisteredBlockTag;
            }

            TokenizeStructuralTagSlice(text, start, end, tagNameRole, tag.Declaration, roles);
        }

        private static void ClassifyUnclosedDraftTags(string text, MarkupHighlightRole[] roles)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '<' || roles[i] != MarkupHighlightRole.PlainText)
                    continue;

                int lineEnd = i + 1;
                while (lineEnd < text.Length && text[lineEnd] != '\n' && text[lineEnd] != '\r' && text[lineEnd] != '>')
                    lineEnd++;

                if (lineEnd < text.Length && text[lineEnd] == '>')
                    lineEnd++;

                if (lineEnd > i + 1 && (text[i + 1] == '/' || char.IsLetter(text[i + 1])))
                {
                    int nameStart = text[i + 1] == '/' ? i + 2 : i + 1;
                    int nameEnd = nameStart;
                    while (nameEnd < lineEnd && (char.IsLetterOrDigit(text[nameEnd]) || text[nameEnd] == '_' || text[nameEnd] == '-'))
                        nameEnd++;

                    string draftName = nameEnd > nameStart ? text.Substring(nameStart, nameEnd - nameStart) : string.Empty;
                    var decl = !string.IsNullOrEmpty(draftName) ? MarkupRegistry.Find(draftName) : null;
                    var nameRole = decl != null
                        ? MarkupHighlightRole.RegisteredBlockTag
                        : MarkupTagClassifier.IsKnownTmpTag(draftName)
                            ? MarkupHighlightRole.TmpRichTextTag
                            : MarkupHighlightRole.UnregisteredTag;

                    TokenizeStructuralTagSlice(text, i, lineEnd, nameRole, decl, roles);
                    i = lineEnd - 1;
                }
            }
        }

        private static void TokenizeStructuralTagSlice(
            string text,
            int start,
            int end,
            MarkupHighlightRole tagNameRole,
            MarkupDeclaration decl,
            MarkupHighlightRole[] roles)
        {
            int i = start;
            roles[i++] = MarkupHighlightRole.TagPunctuation; // '<'
            if (i < end && text[i] == '/')
                roles[i++] = MarkupHighlightRole.TagPunctuation; // '/'

            // Tag name
            while (i < end && !char.IsWhiteSpace(text[i]) &&
                   text[i] != ':' && text[i] != '|' && text[i] != '>' && text[i] != '=')
            {
                roles[i++] = tagNameRole;
            }

            bool inParens = false;
            bool inOptionSection = false;
            bool expectingMemberAfterMainColon = false;
            bool expectingOptionName = false;
            bool expectingModeLiteral = false;
            MarkupDeclaration.Method? activeMethod = null;

            while (i < end)
            {
                char c = text[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    int strEnd = i + 1;
                    while (strEnd < end)
                    {
                        if (text[strEnd] == '\\' && strEnd + 1 < end)
                        {
                            strEnd += 2;
                            continue;
                        }
                        if (text[strEnd] == '"')
                        {
                            strEnd++;
                            break;
                        }
                        strEnd++;
                    }
                    for (int k = i; k < strEnd; k++)
                        roles[k] = MarkupHighlightRole.StringLiteral;
                    i = strEnd;
                    expectingModeLiteral = false;
                    continue;
                }

                if (c == ':')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    if (!inParens && !inOptionSection)
                        expectingMemberAfterMainColon = true;
                    continue;
                }

                if (c == ',')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    if (!inParens && !inOptionSection)
                        expectingMemberAfterMainColon = true;
                    continue;
                }

                if (c == '|')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    inOptionSection = true;
                    expectingOptionName = true;
                    expectingMemberAfterMainColon = false;
                    expectingModeLiteral = false;
                    continue;
                }

                if (c == '(')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    inParens = true;
                    expectingMemberAfterMainColon = false;
                    continue;
                }

                if (c == ')')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    inParens = false;
                    continue;
                }

                if (c == '=' || c == '>')
                {
                    roles[i++] = MarkupHighlightRole.TagPunctuation;
                    continue;
                }

                if (c == '-' || char.IsDigit(c))
                {
                    int numEnd = i + 1;
                    while (numEnd < end && (char.IsDigit(text[numEnd]) || text[numEnd] == '.'))
                        numEnd++;
                    for (int k = i; k < numEnd; k++)
                        roles[k] = MarkupHighlightRole.NumberLiteral;
                    i = numEnd;
                    expectingModeLiteral = false;
                    continue;
                }

                // Identifier word
                int wordStart = i;
                while (i < end && !char.IsWhiteSpace(text[i]) &&
                       text[i] != ':' && text[i] != ',' && text[i] != '=' &&
                       text[i] != '|' && text[i] != '(' && text[i] != ')' &&
                       text[i] != '>' && text[i] != '"')
                {
                    i++;
                }

                if (i == wordStart)
                {
                    roles[i++] = MarkupHighlightRole.InvalidTag;
                    continue;
                }

                string word = text.Substring(wordStart, i - wordStart);
                int nextNonWs = SkipWs(text, i, end);
                char nextChar = nextNonWs < end ? text[nextNonWs] : '\0';

                MarkupHighlightRole wordRole;
                if (inOptionSection && expectingOptionName)
                {
                    bool validOpt = word == "scope" || word == "mode";
                    wordRole = validOpt ? MarkupHighlightRole.OptionKeyword : MarkupHighlightRole.InvalidTag;
                    expectingOptionName = false;
                    expectingModeLiteral = word == "mode";
                }
                else if (expectingModeLiteral)
                {
                    bool validMode = word == "persistence" || word == "appearance" || word == "disappearance";
                    wordRole = validMode ? MarkupHighlightRole.BooleanOrModeLiteral : MarkupHighlightRole.InvalidTag;
                    expectingModeLiteral = false;
                }
                else if (word == "true" || word == "false")
                {
                    wordRole = MarkupHighlightRole.BooleanOrModeLiteral;
                }
                else if (inParens && nextChar == ':')
                {
                    wordRole = decl == null || !activeMethod.HasValue || activeMethod.Value.FindParameter(word).HasValue
                        ? MarkupHighlightRole.PropertyName
                        : MarkupHighlightRole.InvalidTag;
                }
                else if (expectingMemberAfterMainColon)
                {
                    expectingMemberAfterMainColon = false;
                    if (nextChar == '=')
                    {
                        wordRole = decl == null || decl.FindProperty(word).HasValue
                            ? MarkupHighlightRole.PropertyName
                            : MarkupHighlightRole.InvalidTag;
                    }
                    else
                    {
                        activeMethod = decl?.FindMethod(word);
                        wordRole = decl == null || activeMethod.HasValue
                            ? MarkupHighlightRole.MethodName
                            : MarkupHighlightRole.InvalidTag;
                    }
                }
                else if (nextChar == '=')
                {
                    wordRole = decl == null || decl.FindProperty(word).HasValue
                        ? MarkupHighlightRole.PropertyName
                        : MarkupHighlightRole.InvalidTag;
                }
                else
                {
                    wordRole = MarkupHighlightRole.InvalidTag;
                }

                for (int k = wordStart; k < i; k++)
                    roles[k] = wordRole;
            }
        }

        private static string EmitRichText(
            string text,
            MarkupHighlightRole[] roles,
            CharDecoration[] decorations,
            HashSet<int> blankLineEnds,
            in ThemePalette palette)
        {
            var sb = new StringBuilder(text.Length * 2 + 64);

            string activeColor = null;
            string activeMark = null;
            bool activeUnderline = false;

            void CloseStyles()
            {
                if (activeUnderline)
                {
                    sb.Append("</u>");
                    activeUnderline = false;
                }
                if (activeMark != null)
                {
                    sb.Append("</mark>");
                    activeMark = null;
                }
                if (activeColor != null)
                {
                    sb.Append("</color>");
                    activeColor = null;
                }
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '\r' || c == '\n')
                {
                    CloseStyles();
                    if (blankLineEnds != null && blankLineEnds.Contains(i))
                    {
                        sb.Append("<color=").Append(palette.BlankNewlineBadge).Append(">↵</color>");
                    }
                    sb.Append(c);
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        sb.Append('\n');
                        i++;
                    }
                    continue;
                }

                string desiredColor = palette.GetColor(roles[i]);
                CharDecoration dec = decorations[i];
                string desiredMark = ResolveMarkColor(dec, in palette);
                bool desiredUnderline = (dec & CharDecoration.Underline) != 0;

                if (activeColor != desiredColor || activeMark != desiredMark || activeUnderline != desiredUnderline)
                {
                    CloseStyles();
                    if (desiredColor != null)
                    {
                        sb.Append("<color=").Append(desiredColor).Append('>');
                        activeColor = desiredColor;
                    }
                    if (desiredMark != null)
                    {
                        sb.Append("<mark=").Append(desiredMark).Append('>');
                        activeMark = desiredMark;
                    }
                    if (desiredUnderline)
                    {
                        sb.Append("<u>");
                        activeUnderline = true;
                    }
                }

                if (c == '<')
                    sb.Append("<noparse><</noparse>");
                else
                    sb.Append(c);
            }

            CloseStyles();

            if (blankLineEnds != null && blankLineEnds.Contains(text.Length))
            {
                sb.Append("<color=").Append(palette.BlankNewlineBadge).Append(">↵</color>");
            }

            return sb.ToString();
        }

        private static string ResolveMarkColor(CharDecoration dec, in ThemePalette palette)
        {
            if ((dec & CharDecoration.SpaceBg) != 0)
                return palette.SpaceMark;
            if ((dec & CharDecoration.ErrorBg) != 0)
                return palette.ErrorMark;
            if ((dec & CharDecoration.WarningBg) != 0)
                return palette.WarningMark;
            if ((dec & CharDecoration.MatchPairBg) != 0)
                return palette.MatchTagMark;
            return null;
        }

        private static bool IsCursorTouchingSpan(int cursorOffset, PrettySpan span) =>
            cursorOffset >= span.StartOffset && cursorOffset <= span.EndOffset;

        private static void ApplyDecoration(CharDecoration[] decorations, int start, int end, CharDecoration flag)
        {
            int s = Math.Clamp(start, 0, decorations.Length);
            int e = Math.Clamp(end, s, decorations.Length);
            for (int i = s; i < e; i++)
                decorations[i] |= flag;
        }

        private static int SkipWs(string text, int index, int end)
        {
            while (index < end && char.IsWhiteSpace(text[index]))
                index++;
            return index;
        }
    }
}
