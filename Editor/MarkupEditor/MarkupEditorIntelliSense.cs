using System;
using System.Collections.Generic;
using System.Text;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor
{
    public enum MarkupInspectionKind
    {
        Idle,
        Diagnostic,
        BlockTag,
        SingleMarkerTag,
        ClosingTag,
        UnregisteredTag,
        ActiveScopeBody,
        BlankNewline,
        BoundarySpace
    }

    public sealed class MarkupCursorInspection
    {
        public MarkupInspectionKind Kind { get; }
        public PrettyDiagnosticSeverity? DiagnosticSeverity { get; }
        public string Title { get; }
        public string Detail { get; }

        public MarkupCursorInspection(
            MarkupInspectionKind kind,
            string title,
            string detail,
            PrettyDiagnosticSeverity? diagnosticSeverity = null)
        {
            Kind = kind;
            Title = title ?? string.Empty;
            Detail = detail ?? string.Empty;
            DiagnosticSeverity = diagnosticSeverity;
        }
    }

    public sealed class MarkupCompletionItem
    {
        public string DisplayLabel { get; }
        public string Badge { get; }
        public string Tooltip { get; }
        public int ReplaceStart { get; }
        public int ReplaceLength { get; }
        public string InsertText { get; }
        public int NextCursorOffset { get; }

        public MarkupCompletionItem(
            string displayLabel,
            string badge,
            string tooltip,
            int replaceStart,
            int replaceLength,
            string insertText,
            int nextCursorOffset)
        {
            DisplayLabel = displayLabel;
            Badge = badge;
            Tooltip = tooltip;
            ReplaceStart = replaceStart;
            ReplaceLength = replaceLength;
            InsertText = insertText;
            NextCursorOffset = nextCursorOffset;
        }
    }

    /// <summary>
    /// Parser- and registry-driven cursor inspector and contextual keyword completion engine for the Pretty-Print editor.
    /// </summary>
    public static class MarkupEditorIntelliSense
    {
        private static readonly string[] ExecutionModeLiterals = { "persistence", "appearance", "disappearance" };

        public static MarkupCursorInspection InspectAtOffset(MarkupPreviewResult result, int cursorOffset)
        {
            if (result == null)
                return new MarkupCursorInspection(MarkupInspectionKind.Idle, "就绪", string.Empty);

            string text = result.PrettyText ?? string.Empty;
            int offset = Math.Clamp(cursorOffset, 0, text.Length);

            // 1. Highest priority: exact diagnostic covering caret
            for (int i = 0; i < result.Diagnostics.Count; i++)
            {
                var diag = result.Diagnostics[i];
                if (diag.IsPostPreprocess) continue;
                int s = diag.PrettySpan.StartOffset;
                int e = Math.Max(s + 1, diag.PrettySpan.EndOffset);
                if (offset >= s && offset <= e)
                {
                    return new MarkupCursorInspection(
                        MarkupInspectionKind.Diagnostic,
                        $"[{diag.Category}] {diag.Message}",
                        $"位置: {diag.PrettySpan.Start}",
                        diag.Severity);
                }
            }

            // 2. Caret inside a parsed structural tag
            if (!result.IsPostPreprocess)
            {
                for (int i = 0; i < result.ParsedTags.Count; i++)
                {
                    var tag = result.ParsedTags[i];
                    if (offset < tag.PrettySpan.StartOffset || offset > tag.PrettySpan.EndOffset)
                        continue;

                    if (tag.Declaration == null)
                    {
                        return new MarkupCursorInspection(
                            MarkupInspectionKind.UnregisteredTag,
                            $"未注册标签 <{tag.MarkupName ?? "?"}>",
                            "当前程序集中未找到匹配的 [Markup] ITextSink 声明；运行时将原样保留文本。",
                            PrettyDiagnosticSeverity.Info);
                    }

                    string schema = DescribeDeclarationSchema(tag.Declaration, tag.MarkupName);
                    string modeInfo = tag.Binding != null
                        ? $"mode = {ModeLiteral(tag.Binding.Mode)}, scope = {tag.Binding.ScopeNum}"
                        : string.Empty;
                    if (tag.Kind == CandidateKind.Single)
                    {
                        string posInfo = tag.FormalSpan.HasValue
                            ? $"触发锚点: 第 {tag.FormalSpan.Value.StartIndex} 个可见字符处"
                            : string.Empty;
                        return new MarkupCursorInspection(
                            MarkupInspectionKind.SingleMarkerTag,
                            $"单标记 <{tag.MarkupName}> ({tag.Declaration.SinkType.Name})",
                            CombineNonEmpty(posInfo, modeInfo, schema));
                    }

                    if (tag.Kind == CandidateKind.Closing)
                    {
                        string matchInfo = tag.PartnerPrettySpan.HasValue
                            ? $"配对起始标签位于 Ln {tag.PartnerPrettySpan.Value.Start.Line}"
                            : "未找到配对起始标签";
                        return new MarkupCursorInspection(
                            MarkupInspectionKind.ClosingTag,
                            $"结束标签 </{tag.MarkupName}> ({tag.Declaration.SinkType.Name})",
                            CombineNonEmpty(matchInfo, schema));
                    }

                    string rangeInfo = tag.FormalSpan.HasValue
                        ? $"作用范围: {tag.FormalSpan.Value.CharacterCount} 个可见字符 [{tag.FormalSpan.Value.StartIndex}..{tag.FormalSpan.Value.EndIndex})"
                        : string.Empty;
                    return new MarkupCursorInspection(
                        MarkupInspectionKind.BlockTag,
                        $"块标签 <{tag.MarkupName}> ({tag.Declaration.SinkType.Name})",
                        CombineNonEmpty(rangeInfo, modeInfo, schema));
                }
            }

            // 3. Caret on a blank line (-> real '\n')
            if (result.Compiled != null)
            {
                var blanks = result.Compiled.BlankNewlineLines;
                for (int i = 0; i < blanks.Count; i++)
                {
                    if (offset >= blanks[i].StartOffset && offset <= blanks[i].EndOffset)
                    {
                        return new MarkupCursorInspection(
                            MarkupInspectionKind.BlankNewline,
                            "↵ 空行 (实际换行符)",
                            "空行在编译到 originalText 时会转换为 1 个真实换行符 \\n；普通单次换行仅作视觉软折行。");
                    }
                }

                // 4. Caret on a real boundary/standalone space
                var spaces = result.Compiled.RealBoundarySpaceSpans;
                for (int i = 0; i < spaces.Count; i++)
                {
                    if (offset >= spaces[i].StartOffset && offset <= spaces[i].EndOffset)
                    {
                        return new MarkupCursorInspection(
                            MarkupInspectionKind.BoundarySpace,
                            $"␣ 真实边界空格 ({spaces[i].Length} 个)",
                            "超出当前块缩进的空格或行尾空格会直接作为真实空格写入实际语言文本。");
                    }
                }
            }

            // 5. Caret inside active block body(s) -> show enclosing effect stack
            if (!result.IsPostPreprocess)
            {
                var activeBlocks = new List<MarkupEditorTagSpan>();
                for (int i = 0; i < result.ParsedTags.Count; i++)
                {
                    var tag = result.ParsedTags[i];
                    if (tag.Kind == CandidateKind.Opening && tag.BodyPrettySpan.HasValue)
                    {
                        var body = tag.BodyPrettySpan.Value;
                        if (offset >= body.StartOffset && offset <= body.EndOffset)
                            activeBlocks.Add(tag);
                    }
                }

                if (activeBlocks.Count > 0)
                {
                    var chain = new StringBuilder("当前生效块栈: ");
                    for (int i = 0; i < activeBlocks.Count; i++)
                    {
                        if (i > 0) chain.Append(" > ");
                        chain.Append('<').Append(activeBlocks[i].MarkupName).Append('>');
                    }

                    var innermost = activeBlocks[activeBlocks.Count - 1];
                    string innerDetail = innermost.Declaration != null
                        ? DescribeDeclarationSchema(innermost.Declaration)
                        : string.Empty;

                    return new MarkupCursorInspection(
                        MarkupInspectionKind.ActiveScopeBody,
                        chain.ToString(),
                        innerDetail);
                }
            }

            return new MarkupCursorInspection(
                MarkupInspectionKind.Idle,
                "输入 < 或按 Ctrl+Space 触发标签与关键词补全",
                "直接输入空格即为真实空格；留出空行即为真实换行。");
        }

        public static IReadOnlyList<MarkupCompletionItem> GetCompletions(
            string prettyText,
            int cursorOffset,
            bool forceSuggestAtCaret = false)
        {
            var items = new List<MarkupCompletionItem>();
            prettyText ??= string.Empty;

            int caret = Math.Clamp(cursorOffset, 0, prettyText.Length);
            var declarations = MarkupEditorRegistryHelper.GetRegisteredDeclarations();

            // Find the last unclosed '<' before caret on this line (or nearby multi-line tag)
            int searchFloor = Math.Max(0, caret - 256);
            int openAngle = -1;
            bool inQuotes = false;
            for (int i = searchFloor; i < caret; i++)
            {
                char c = prettyText[i];
                if (inQuotes)
                {
                    if (c == '\\' && i + 1 < caret) i++;
                    else if (c == '"') inQuotes = false;
                    continue;
                }
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == '<')
                {
                    openAngle = i;
                }
                else if (c == '>')
                {
                    openAngle = -1;
                }
            }

            if (inQuotes)
                return items;

            // Explicit Ctrl+Space outside '<...>' offers top-level block & single-marker tag snippets
            if (openAngle < 0)
            {
                if (!forceSuggestAtCaret)
                    return items;

                string indent = DetectLineIndent(prettyText, caret);
                string nearestOpen = FindNearestUnclosedBlockAbove(prettyText, caret);
                if (!string.IsNullOrEmpty(nearestOpen))
                {
                    string closeIns = $"</{nearestOpen}>";
                    items.Add(new MarkupCompletionItem(
                        closeIns,
                        "配对闭合",
                        $"闭合上方未关闭的 <{nearestOpen}>",
                        caret,
                        0,
                        closeIns,
                        caret + closeIns.Length));
                }

                PopulateTagSnippetCompletions(declarations, string.Empty, caret, caret, existingCloseAngle: -1, indent, items);
                return items;
            }

            // Check if there is an existing '>' after caret on the same line (editing inside an existing <...>)
            int lineEnd = caret;
            while (lineEnd < prettyText.Length && prettyText[lineEnd] != '\n' && prettyText[lineEnd] != '\r')
                lineEnd++;

            int existingCloseAngle = -1;
            for (int i = caret; i < lineEnd; i++)
            {
                if (prettyText[i] == '<') break;
                if (prettyText[i] == '>')
                {
                    existingCloseAngle = i;
                    break;
                }
            }

            string prefixInsideTag = prettyText.Substring(openAngle + 1, caret - (openAngle + 1));

            // If there is a newline between '<' and caret without ':' or '|', user just wrote literal '<' on an earlier line
            if ((prefixInsideTag.IndexOf('\n') >= 0 || prefixInsideTag.IndexOf('\r') >= 0) &&
                prefixInsideTag.IndexOf(':') < 0 && prefixInsideTag.IndexOf('|') < 0)
            {
                return items;
            }

            // Case 1: Closing tag completion "</..."
            if (prefixInsideTag.StartsWith("/", StringComparison.Ordinal))
            {
                string typedClose = prefixInsideTag.Substring(1).Trim();
                int replaceStart = openAngle;
                int replaceEnd = existingCloseAngle >= 0 ? existingCloseAngle + 1 : caret;

                string nearestOpen = FindNearestUnclosedBlockAbove(prettyText, openAngle);
                if (!string.IsNullOrEmpty(nearestOpen) &&
                    nearestOpen.StartsWith(typedClose, StringComparison.OrdinalIgnoreCase))
                {
                    string insert = $"</{nearestOpen}>";
                    items.Add(new MarkupCompletionItem(
                        insert,
                        "配对闭合",
                        $"闭合上方未关闭的 <{nearestOpen}>",
                        replaceStart,
                        replaceEnd - replaceStart,
                        insert,
                        replaceStart + insert.Length));
                }

                for (int d = 0; d < declarations.Count; d++)
                {
                    var decl = declarations[d];
                    for (int n = 0; n < decl.Names.Count; n++)
                    {
                        string tagName = decl.Names[n];
                        if (string.Equals(tagName, nearestOpen, StringComparison.Ordinal)) continue;
                        if (!tagName.StartsWith(typedClose, StringComparison.OrdinalIgnoreCase)) continue;
                        string insert = $"</{tagName}>";
                        items.Add(new MarkupCompletionItem(
                            insert,
                            decl.SinkType.Name,
                            $"插入结束标签 {insert}",
                            replaceStart,
                            replaceEnd - replaceStart,
                            insert,
                            replaceStart + insert.Length));
                    }
                }

                return items;
            }

            // Extract tag name
            int idx = 0;
            while (idx < prefixInsideTag.Length &&
                   (char.IsLetterOrDigit(prefixInsideTag[idx]) || prefixInsideTag[idx] == '_' || prefixInsideTag[idx] == '-'))
            {
                idx++;
            }

            // Case 2: Typing the tag name right after '<' (no ':', '|', or whitespace yet)
            if (idx == prefixInsideTag.Length)
            {
                string typedTag = prefixInsideTag;
                int replaceStart = openAngle;
                int replaceEnd = existingCloseAngle >= 0 ? existingCloseAngle + 1 : caret;
                string indent = DetectLineIndent(prettyText, openAngle);

                PopulateTagSnippetCompletions(declarations, typedTag, replaceStart, replaceEnd, existingCloseAngle, indent, items);
                return items;
            }

            string resolvedTagName = prefixInsideTag.Substring(0, idx);
            var activeDecl = MarkupRegistry.Find(resolvedTagName);
            string defaultMode = ModeLiteral(activeDecl?.GetDefaultMode(resolvedTagName) ?? ExecutionMode.Persistence);
            string modeOptionHelp = activeDecl == null ? "设置执行阶段" : $"显式设置执行阶段，省略时采用 {defaultMode}";
            string tail = prefixInsideTag.Substring(idx);

            int wordReplaceStart = caret;
            while (wordReplaceStart > openAngle + 1 + idx &&
                   (char.IsLetterOrDigit(prettyText[wordReplaceStart - 1]) ||
                    prettyText[wordReplaceStart - 1] == '_' ||
                    prettyText[wordReplaceStart - 1] == '-'))
            {
                wordReplaceStart--;
            }
            string currentWord = prettyText.Substring(wordReplaceStart, caret - wordReplaceStart);
            string beforeWord = prettyText.Substring(openAngle + 1 + idx, wordReplaceStart - (openAngle + 1 + idx)).TrimEnd();

            // Case 3: Inside "| ..." option section
            int lastPipe = tail.LastIndexOf('|');
            if (lastPipe >= 0)
            {
                string afterPipe = tail.Substring(lastPipe + 1);
                int eqIdx = afterPipe.IndexOf('=');
                if (eqIdx >= 0)
                {
                    string optKey = afterPipe.Substring(0, eqIdx).Trim();
                    if (optKey == "mode")
                    {
                        for (int m = 0; m < ExecutionModeLiterals.Length; m++)
                        {
                            string modeLit = ExecutionModeLiterals[m];
                            if (!modeLit.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)) continue;
                            items.Add(new MarkupCompletionItem(
                                modeLit,
                                "ExecutionMode",
                                activeDecl != null && modeLit == defaultMode ? $"标签默认阶段 {modeLit}" : $"执行阶段 {modeLit}",
                                wordReplaceStart,
                                caret - wordReplaceStart,
                                modeLit,
                                wordReplaceStart + modeLit.Length));
                        }
                    }
                    return items;
                }

                if ("mode".StartsWith(currentWord, StringComparison.OrdinalIgnoreCase))
                {
                    string ins = $"mode = {defaultMode}";
                    items.Add(new MarkupCompletionItem(
                        "mode = ...",
                        "Option",
                        modeOptionHelp,
                        wordReplaceStart,
                        caret - wordReplaceStart,
                        ins,
                        wordReplaceStart + ins.Length));
                }
                if ("scope".StartsWith(currentWord, StringComparison.OrdinalIgnoreCase))
                {
                    const string ins = "scope = 1";
                    items.Add(new MarkupCompletionItem(
                        "scope = 1",
                        "Option",
                        "设置同 Sink 实例共享分组编号 (非负整数)",
                        wordReplaceStart,
                        caret - wordReplaceStart,
                        ins,
                        wordReplaceStart + ins.Length));
                }
                return items;
            }

            if (activeDecl == null)
                return items;

            // Case 4: Right after "<tag " before ':' or '|'
            if (string.IsNullOrEmpty(beforeWord))
            {
                for (int p = 0; p < activeDecl.Properties.Count; p++)
                {
                    var prop = activeDecl.Properties[p];
                    string ins = $": {prop.Name} = {SampleLiteral(prop.DataType)}";
                    items.Add(new MarkupCompletionItem(
                        $": {prop.Name} ({prop.DataType})",
                        "属性",
                        $"设置属性 {prop.Name}: {prop.DataType}",
                        wordReplaceStart,
                        caret - wordReplaceStart,
                        ins,
                        wordReplaceStart + ins.Length));
                }

                for (int m = 0; m < activeDecl.Methods.Count; m++)
                {
                    var method = activeDecl.Methods[m];
                    string call = BuildMethodCallOnly(method);
                    string ins = $": {call}";
                    items.Add(new MarkupCompletionItem(
                        $": {call}",
                        "方法",
                        DescribeMethodSignature(method),
                        wordReplaceStart,
                        caret - wordReplaceStart,
                        ins,
                        wordReplaceStart + ins.Length));
                }

                string modeOption = $"| mode = {defaultMode}";
                items.Add(new MarkupCompletionItem(
                    "| mode = ...",
                    "Option",
                    modeOptionHelp,
                    wordReplaceStart,
                    caret - wordReplaceStart,
                    modeOption,
                    wordReplaceStart + modeOption.Length));

                items.Add(new MarkupCompletionItem(
                    "| scope = 1",
                    "Option",
                    "添加管线实例分组编号选项",
                    wordReplaceStart,
                    caret - wordReplaceStart,
                    "| scope = 1",
                    wordReplaceStart + "| scope = 1".Length));

                return items;
            }

            // Case 5: Inside method parameter parentheses "<tag : method(..."
            int openParen = tail.LastIndexOf('(');
            int closeParen = tail.LastIndexOf(')');
            if (openParen >= 0 && openParen > closeParen)
            {
                int colonPos = tail.IndexOf(':');
                if (colonPos >= 0 && colonPos < openParen)
                {
                    string methodName = tail.Substring(colonPos + 1, openParen - colonPos - 1).Trim();
                    var methodOpt = activeDecl.FindMethod(methodName);
                    if (methodOpt.HasValue && (beforeWord.EndsWith("(", StringComparison.Ordinal) || beforeWord.EndsWith(",", StringComparison.Ordinal)))
                    {
                        var parameters = methodOpt.Value.Parameters;
                        for (int p = 0; p < parameters.Count; p++)
                        {
                            var param = parameters[p];
                            if (string.IsNullOrEmpty(param.Name) || !param.DataType.HasValue) continue;
                            if (!param.Name.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)) continue;

                            string ins = $"{param.Name}: {SampleLiteral(param.DataType.Value)}";
                            items.Add(new MarkupCompletionItem(
                                $"{param.Name}: {param.DataType.Value}",
                                "参数",
                                $"具名参数 {param.Name} ({param.DataType.Value})",
                                wordReplaceStart,
                                caret - wordReplaceStart,
                                ins,
                                wordReplaceStart + ins.Length));
                        }
                    }
                }
                return items;
            }

            // Case 6: After ':' or ',' -> suggest properties (filtering already-assigned properties) and methods if right after ':'
            if (beforeWord.EndsWith(":", StringComparison.Ordinal) || beforeWord.EndsWith(",", StringComparison.Ordinal))
            {
                bool rightAfterMainColon = beforeWord.Trim() == ":";
                var usedProps = CollectUsedPropertyNames(beforeWord);

                for (int p = 0; p < activeDecl.Properties.Count; p++)
                {
                    var prop = activeDecl.Properties[p];
                    if (usedProps.Contains(prop.Name)) continue;
                    if (!prop.Name.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)) continue;

                    string ins = $"{prop.Name} = {SampleLiteral(prop.DataType)}";
                    items.Add(new MarkupCompletionItem(
                        $"{prop.Name} : {prop.DataType}",
                        "属性",
                        $"属性 {prop.Name} ({prop.DataType})",
                        wordReplaceStart,
                        caret - wordReplaceStart,
                        ins,
                        wordReplaceStart + ins.Length));
                }

                if (rightAfterMainColon)
                {
                    for (int m = 0; m < activeDecl.Methods.Count; m++)
                    {
                        var method = activeDecl.Methods[m];
                        if (!method.Name.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)) continue;

                        string ins = BuildMethodCallOnly(method);
                        items.Add(new MarkupCompletionItem(
                            ins,
                            "方法",
                            DescribeMethodSignature(method),
                            wordReplaceStart,
                            caret - wordReplaceStart,
                            ins,
                            wordReplaceStart + ins.Length));
                    }
                }
                return items;
            }

            // Case 7: After "prop = " for Boolean properties -> suggest true / false
            if (beforeWord.EndsWith("=", StringComparison.Ordinal))
            {
                string propName = ExtractPrecedingIdentifier(beforeWord.Substring(0, beforeWord.Length - 1));
                var propOpt = activeDecl.FindProperty(propName);
                if (propOpt.HasValue && propOpt.Value.DataType == MarkupDataType.Boolean)
                {
                    foreach (string boolLit in new[] { "true", "false" })
                    {
                        if (!boolLit.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)) continue;
                        items.Add(new MarkupCompletionItem(
                            boolLit,
                            "Boolean",
                            $"布尔字面量 {boolLit}",
                            wordReplaceStart,
                            caret - wordReplaceStart,
                            boolLit,
                            wordReplaceStart + boolLit.Length));
                    }
                }
            }

            return items;
        }

        private static void PopulateTagSnippetCompletions(
            IReadOnlyList<MarkupDeclaration> declarations,
            string typedTag,
            int replaceStart,
            int replaceEnd,
            int existingCloseAngle,
            string indent,
            List<MarkupCompletionItem> items)
        {
            for (int d = 0; d < declarations.Count; d++)
            {
                var decl = declarations[d];
                for (int n = 0; n < decl.Names.Count; n++)
                {
                    string tagName = decl.Names[n];
                    if (!tagName.StartsWith(typedTag, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (existingCloseAngle >= 0)
                    {
                        items.Add(new MarkupCompletionItem(
                            $"<{tagName}>",
                            decl.SinkType.Name,
                            DescribeDeclarationSchema(decl, tagName),
                            replaceStart + 1,
                            typedTag.Length,
                            tagName,
                            replaceStart + 1 + tagName.Length));
                        continue;
                    }

                    string blockInsert = decl.Properties.Count > 0
                        ? $"<{tagName} : {decl.Properties[0].Name} = {SampleLiteral(decl.Properties[0].DataType)}>\n{indent}    \n{indent}</{tagName}>"
                        : $"<{tagName}>\n{indent}    \n{indent}</{tagName}>";
                    int caretInBlock = decl.Properties.Count > 0
                        ? replaceStart + $"<{tagName} : {decl.Properties[0].Name} = ".Length
                        : replaceStart + $"<{tagName}>\n{indent}    ".Length;

                    items.Add(new MarkupCompletionItem(
                        $"<{tagName}>...</{tagName}>",
                        decl.SinkType.Name,
                        DescribeDeclarationSchema(decl, tagName),
                        replaceStart,
                        replaceEnd - replaceStart,
                        blockInsert,
                        caretInBlock));

                    for (int m = 0; m < decl.Methods.Count; m++)
                    {
                        string singleSnippet = BuildMethodTagSnippet(tagName, decl.Methods[m]);
                        items.Add(new MarkupCompletionItem(
                            singleSnippet,
                            "单标记",
                            CombineNonEmpty(DescribeMethodSignature(decl.Methods[m]), DescribeDefaultMode(decl, tagName)),
                            replaceStart,
                            replaceEnd - replaceStart,
                            singleSnippet,
                            replaceStart + singleSnippet.Length));
                    }
                }
            }
        }

        private static HashSet<string> CollectUsedPropertyNames(string clausePrefix)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(clausePrefix)) return set;

            int eq = clausePrefix.IndexOf('=');
            while (eq > 0)
            {
                string lhs = ExtractPrecedingIdentifier(clausePrefix.Substring(0, eq));
                if (!string.IsNullOrEmpty(lhs))
                    set.Add(lhs);
                eq = clausePrefix.IndexOf('=', eq + 1);
            }
            return set;
        }

        private static string ModeLiteral(ExecutionMode mode) => mode.ToString().ToLowerInvariant();

        private static string DescribeDefaultMode(MarkupDeclaration decl, string tagName) =>
            $"默认阶段 {ModeLiteral(decl.GetDefaultMode(tagName))}";

        private static string DescribeDeclarationSchema(MarkupDeclaration decl, string tagName) =>
            CombineNonEmpty(DescribeDefaultMode(decl, tagName), DescribeDeclarationSchema(decl));

        public static string DescribeDeclarationSchema(MarkupDeclaration decl)
        {
            if (decl == null) return string.Empty;
            var sb = new StringBuilder();

            if (decl.Properties.Count > 0)
            {
                sb.Append("属性: ");
                for (int i = 0; i < decl.Properties.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(decl.Properties[i].Name).Append(": ").Append(decl.Properties[i].DataType);
                }
            }

            if (decl.Methods.Count > 0)
            {
                if (sb.Length > 0) sb.Append("  |  ");
                sb.Append("方法: ");
                for (int i = 0; i < decl.Methods.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(DescribeMethodSignature(decl.Methods[i]));
                }
            }

            if (sb.Length == 0)
                sb.Append("无自定义属性/方法 (支持 | scope = Int | mode = persistence/appearance/disappearance)");

            return sb.ToString();
        }

        private static string DescribeMethodSignature(MarkupDeclaration.Method method)
        {
            var sb = new StringBuilder();
            sb.Append(method.Name).Append('(');
            bool any = false;
            for (int i = 0; i < method.Parameters.Count; i++)
            {
                var p = method.Parameters[i];
                if (string.IsNullOrEmpty(p.Name) || !p.DataType.HasValue) continue;
                if (any) sb.Append(", ");
                sb.Append(p.Name).Append(": ").Append(p.DataType.Value);
                any = true;
            }
            sb.Append(')');
            return sb.ToString();
        }

        private static string BuildMethodTagSnippet(string tagName, MarkupDeclaration.Method method) =>
            $"<{tagName} : {BuildMethodCallOnly(method)}>";

        private static string BuildMethodCallOnly(MarkupDeclaration.Method method)
        {
            var addressable = new List<MarkupDeclaration.Parameter>();
            for (int i = 0; i < method.Parameters.Count; i++)
            {
                if (!string.IsNullOrEmpty(method.Parameters[i].Name) && method.Parameters[i].DataType.HasValue)
                    addressable.Add(method.Parameters[i]);
            }

            if (addressable.Count == 0)
                return method.Name;

            if (method.SingleParameterName != null && addressable.Count == 1)
                return $"{method.Name}({SampleLiteral(addressable[0].DataType.Value)})";

            var sb = new StringBuilder();
            sb.Append(method.Name).Append('(');
            for (int i = 0; i < addressable.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(addressable[i].Name).Append(": ").Append(SampleLiteral(addressable[i].DataType.Value));
            }
            sb.Append(')');
            return sb.ToString();
        }

        private static string SampleLiteral(MarkupDataType dataType)
        {
            return dataType switch
            {
                MarkupDataType.String => "\"text\"",
                MarkupDataType.Int => "1",
                MarkupDataType.Float => "1.0",
                MarkupDataType.Boolean => "true",
                _ => "1"
            };
        }

        private static string FindNearestUnclosedBlockAbove(string text, int limitOffset)
        {
            var openBlocks = new List<string>();
            int index = 0;
            while (index < limitOffset)
            {
                if (text[index] == '<' && MarkupTagClassifier.TryReadStructuralTag(text, index, expandTmpTags: false, out var tag))
                {
                    if (tag.EndIndex <= limitOffset)
                    {
                        if (tag.Kind == StructuralTagKind.Opening)
                        {
                            openBlocks.Add(tag.Name);
                        }
                        else if (tag.Kind == StructuralTagKind.Closing)
                        {
                            int m = MarkupPrettyFormatter.FindMatchingOpenBlock(openBlocks, tag.Name);
                            if (m >= 0) openBlocks.RemoveRange(m, openBlocks.Count - m);
                        }
                    }
                    index = Math.Max(index + 1, tag.EndIndex);
                    continue;
                }
                index++;
            }
            return openBlocks.Count > 0 ? openBlocks[openBlocks.Count - 1] : null;
        }

        private static string DetectLineIndent(string text, int offset)
        {
            int ls = offset;
            while (ls > 0 && text[ls - 1] != '\n' && text[ls - 1] != '\r')
                ls--;
            int ie = ls;
            while (ie < offset && text[ie] == ' ')
                ie++;
            return text.Substring(ls, ie - ls);
        }

        private static string ExtractPrecedingIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            int end = s.Length - 1;
            while (end >= 0 && char.IsWhiteSpace(s[end])) end--;
            if (end < 0) return string.Empty;
            int start = end;
            while (start > 0 && (char.IsLetterOrDigit(s[start - 1]) || s[start - 1] == '_' || s[start - 1] == '-'))
                start--;
            return s.Substring(start, end - start + 1);
        }

        private static string CombineNonEmpty(params string[] parts)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                if (sb.Length > 0) sb.Append("  ·  ");
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }
    }
}
