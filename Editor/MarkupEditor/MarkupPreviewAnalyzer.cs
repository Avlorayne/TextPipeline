using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TextPipeline.Editor
{
    public enum MarkupEditorDiagnosticCategory
    {
        Format,
        Lexical,
        Syntax,
        Contextual,
        Contract,
        UnregisteredTag,
        Preprocess
    }

    public sealed class MarkupEditorDiagnostic
    {
        public PrettyDiagnosticSeverity Severity { get; }
        public MarkupEditorDiagnosticCategory Category { get; }
        public PrettySpan PrettySpan { get; }
        public int RawStartIndex { get; }
        public int RawEndIndex { get; }
        public string Message { get; }
        public bool IsPostPreprocess { get; }

        public MarkupEditorDiagnostic(
            PrettyDiagnosticSeverity severity,
            MarkupEditorDiagnosticCategory category,
            PrettySpan prettySpan,
            int rawStartIndex,
            int rawEndIndex,
            string message,
            bool isPostPreprocess = false)
        {
            Severity = severity;
            Category = category;
            PrettySpan = prettySpan;
            RawStartIndex = rawStartIndex;
            RawEndIndex = rawEndIndex;
            Message = message;
            IsPostPreprocess = isPostPreprocess;
        }
    }

    /// <summary>
    /// Maps a parser <see cref="MarkupCandidate"/> and its semantic binding back to Pretty-Print coordinates
    /// for live syntax highlighting, bracket-pair matching, and hover/caret semantic hints.
    /// </summary>
    public sealed class MarkupEditorTagSpan
    {
        public CandidateKind Kind { get; }
        public string MarkupName { get; }
        public PrettySpan PrettySpan { get; }
        public PrettySpan? PartnerPrettySpan { get; internal set; }
        public PrettySpan? BodyPrettySpan { get; internal set; }
        public Node Node { get; }
        public MarkupDeclaration Declaration { get; }
        public MarkupBinding Binding { get; }
        public FormalSpan? FormalSpan { get; }
        public MarkupParseDiagnostic CandidateDiagnostic { get; }

        internal MarkupEditorTagSpan(
            CandidateKind kind,
            string markupName,
            PrettySpan prettySpan,
            Node node,
            MarkupDeclaration declaration,
            MarkupBinding binding,
            FormalSpan? formalSpan,
            MarkupParseDiagnostic candidateDiagnostic)
        {
            Kind = kind;
            MarkupName = markupName;
            PrettySpan = prettySpan;
            Node = node;
            Declaration = declaration;
            Binding = binding;
            FormalSpan = formalSpan;
            CandidateDiagnostic = candidateDiagnostic;
        }
    }

    public readonly struct PreprocessStepSnapshot
    {
        public string SourceName { get; }
        public string OutputText { get; }

        public PreprocessStepSnapshot(string sourceName, string outputText)
        {
            SourceName = sourceName;
            OutputText = outputText;
        }
    }

    public sealed class MarkupPreviewResult
    {
        public PrettyCompileResult Compiled { get; }
        public string PrettyText { get; }
        public string RawText { get; }
        public string EffectiveAnalyzedText { get; }
        public string FormalisedText { get; }
        public string RichPreviewDisplayHtml { get; }
        public int VisibleCharacterCount { get; }
        public bool IsPostPreprocess { get; }
        public PrettyRawSourceMap SourceMap { get; }
        public SyntaxTree SyntaxTree { get; }
        public SemanticModel SemanticModel { get; }
        public IReadOnlyList<MarkupEditorTagSpan> ParsedTags { get; }
        public IReadOnlyList<PreprocessStepSnapshot> PreprocessSteps { get; }
        public IReadOnlyList<MarkupEditorDiagnostic> Diagnostics { get; }
        public int ErrorCount { get; }
        public int WarningCount { get; }
        public int InfoCount { get; }

        internal MarkupPreviewResult(
            PrettyCompileResult compiled,
            string effectiveAnalyzedText,
            string formalisedText,
            string richPreviewDisplayHtml,
            int visibleCharacterCount,
            bool isPostPreprocess,
            SyntaxTree syntaxTree,
            SemanticModel semanticModel,
            List<MarkupEditorTagSpan> parsedTags,
            List<PreprocessStepSnapshot> preprocessSteps,
            List<MarkupEditorDiagnostic> diagnostics)
        {
            Compiled = compiled;
            PrettyText = compiled.SourceMap.PrettyText;
            RawText = compiled.RawText;
            EffectiveAnalyzedText = effectiveAnalyzedText;
            FormalisedText = formalisedText;
            RichPreviewDisplayHtml = richPreviewDisplayHtml;
            VisibleCharacterCount = visibleCharacterCount;
            IsPostPreprocess = isPostPreprocess;
            SourceMap = compiled.SourceMap;
            SyntaxTree = syntaxTree;
            SemanticModel = semanticModel;
            ParsedTags = parsedTags.AsReadOnly();
            PreprocessSteps = preprocessSteps.AsReadOnly();
            Diagnostics = diagnostics.AsReadOnly();

            int errors = 0, warnings = 0, infos = 0;
            for (int i = 0; i < diagnostics.Count; i++)
            {
                switch (diagnostics[i].Severity)
                {
                    case PrettyDiagnosticSeverity.Error: errors++; break;
                    case PrettyDiagnosticSeverity.Warning: warnings++; break;
                    default: infos++; break;
                }
            }
            ErrorCount = errors;
            WarningCount = warnings;
            InfoCount = infos;
        }
    }

    public readonly struct MarkupPreviewOptions
    {
        public bool ExpandTmpTags { get; }
        public bool ShowVisibleWhitespace { get; }
        public bool RunPreprocessors { get; }
        public bool UseTmpRichTextParser { get; }

        public static MarkupPreviewOptions Default => new(
            expandTmpTags: false,
            showVisibleWhitespace: false,
            runPreprocessors: false,
            useTmpRichTextParser: true);

        public MarkupPreviewOptions(
            bool expandTmpTags = false,
            bool showVisibleWhitespace = false,
            bool runPreprocessors = false,
            bool useTmpRichTextParser = true)
        {
            ExpandTmpTags = expandTmpTags;
            ShowVisibleWhitespace = showVisibleWhitespace;
            RunPreprocessors = runPreprocessors;
            UseTmpRichTextParser = useTmpRichTextParser;
        }
    }

    /// <summary>
    /// Runs end-to-end static compilation, optional ITextSource preprocessing, TMP-aware or headless
    /// Text Pipeline syntax/semantic analysis, rich-text preview generation, and Pretty-coordinate AST mapping.
    /// </summary>
    public static class MarkupPreviewAnalyzer
    {
        private static GameObject _scratchRoot;
        private static TextMeshProUGUI _scratchLabel;

        public static MarkupPreviewResult AnalyzePretty(
            string prettyText,
            MarkupPreviewOptions options = default,
            ITextPipeline targetPipeline = null)
        {
            MarkupEditorRegistryHelper.EnsureInitialized();
            var compiled = MarkupPrettyCompiler.Compile(prettyText ?? string.Empty, options.ExpandTmpTags);
            return AnalyzeCompiled(compiled, options, targetPipeline);
        }

        public static MarkupPreviewResult AnalyzeCompiled(
            PrettyCompileResult compiled,
            MarkupPreviewOptions options = default,
            ITextPipeline targetPipeline = null)
        {
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));

            var diagnostics = new List<MarkupEditorDiagnostic>();
            var sourceMap = compiled.SourceMap;

            // 1. Pretty-layer format diagnostics (already in Pretty offsets)
            foreach (var fmtDiag in compiled.FormatDiagnostics)
            {
                var span = sourceMap.CreatePrettySpan(fmtDiag.PrettyStartOffset, fmtDiag.PrettyEndOffset);
                diagnostics.Add(new MarkupEditorDiagnostic(
                    fmtDiag.Severity,
                    MarkupEditorDiagnosticCategory.Format,
                    span,
                    rawStartIndex: 0,
                    rawEndIndex: 0,
                    fmtDiag.Message));
            }

            // 2. Optional ITextSource preprocessing chain
            string effectiveInput = compiled.RawText;
            var preprocessSteps = new List<PreprocessStepSnapshot>();
            bool textChangedByPreprocess = false;

            if (options.RunPreprocessors && !ReferenceEquals(targetPipeline, null) && targetPipeline is Component hostComponent)
            {
                effectiveInput = RunPreprocessChain(hostComponent, targetPipeline, effectiveInput, preprocessSteps, diagnostics);
                textChangedByPreprocess = !string.Equals(effectiveInput, compiled.RawText, StringComparison.Ordinal);
            }

            // 3. Syntax & Semantic analysis (TMP character-stream path when TMP font is available & richText enabled; headless fallback otherwise)
            TMP_Text referenceTmp = null;
            bool richTextEnabled = ReferenceEquals(targetPipeline, null) || ResolveRichTextSetting(targetPipeline, out referenceTmp);

            SyntaxTree syntaxTree = null;
            SemanticModel semanticModel = null;
            string formalisedText = null;
            TMP_CharacterInfo[] tmpCharsSnapshot = null;
            int tmpCharCount = 0;

            if (options.UseTmpRichTextParser && richTextEnabled && TryGetScratchLabel(referenceTmp, out var scratch))
            {
                try
                {
                    var textInfo = scratch.GetTextInfo(effectiveInput);
                    tmpCharCount = textInfo.characterCount;
                    if (tmpCharCount > 0)
                    {
                        tmpCharsSnapshot = new TMP_CharacterInfo[tmpCharCount];
                        Array.Copy(textInfo.characterInfo, tmpCharsSnapshot, tmpCharCount);
                    }
                    else
                    {
                        tmpCharsSnapshot = Array.Empty<TMP_CharacterInfo>();
                    }

                    var plan = TextInfoMarkupParser.Analyse(effectiveInput, textInfo);
                    semanticModel = plan.Model;
                    syntaxTree = semanticModel.Tree;
                    formalisedText = plan.FormalisedText;
                }
                catch (Exception)
                {
                    syntaxTree = null;
                    tmpCharsSnapshot = null;
                }
            }

            int[] headlessStreamToSource = null;
            if (syntaxTree == null)
            {
                if (richTextEnabled)
                {
                    string strippedStream = StripKnownTmpTagsForHeadless(effectiveInput, out headlessStreamToSource);
                    syntaxTree = SyntaxParser.Parse(strippedStream);
                    semanticModel = SemanticAnalyzer.Analyse(syntaxTree);
                    formalisedText = ProjectHeadlessFormalisedText(effectiveInput, headlessStreamToSource, semanticModel.RemovedSpans);
                }
                else
                {
                    syntaxTree = SyntaxParser.Parse(effectiveInput);
                    semanticModel = SemanticAnalyzer.Analyse(syntaxTree);
                    formalisedText = semanticModel.GetText();
                }
                tmpCharsSnapshot = null;
            }

            // 4. Map pipeline diagnostics back to Raw -> Pretty coordinates
            foreach (var diag in semanticModel.Diagnostics)
            {
                var (rawStart, rawEnd) = MapStreamSpanToSourceSpan(
                    diag.StartIndex,
                    diag.EndIndex,
                    effectiveInput.Length,
                    tmpCharsSnapshot,
                    tmpCharCount,
                    headlessStreamToSource);

                var prettySpan = textChangedByPreprocess
                    ? sourceMap.CreatePrettySpan(0, 0)
                    : sourceMap.RawToPrettySpan(rawStart, rawEnd);

                diagnostics.Add(new MarkupEditorDiagnostic(
                    PrettyDiagnosticSeverity.Error,
                    ToEditorCategory(diag.Kind),
                    prettySpan,
                    rawStart,
                    rawEnd,
                    textChangedByPreprocess ? $"[预处理后] {diag.Message}" : diag.Message,
                    isPostPreprocess: textChangedByPreprocess));
            }

            // 5. Map all AST candidates into Pretty-coordinate tag spans + surface unregistered tags & unclosed blocks
            var parsedTags = new List<MarkupEditorTagSpan>(syntaxTree.Candidates.Count);
            var openingByBlockId = new Dictionary<int, MarkupEditorTagSpan>();

            foreach (var candidate in syntaxTree.Candidates)
            {
                var (rawStart, rawEnd) = MapStreamSpanToSourceSpan(
                    candidate.InputSpan.StartIndex,
                    candidate.InputSpan.EndIndex,
                    effectiveInput.Length,
                    tmpCharsSnapshot,
                    tmpCharCount,
                    headlessStreamToSource);

                var prettySpan = textChangedByPreprocess
                    ? sourceMap.CreatePrettySpan(0, 0)
                    : sourceMap.RawToPrettySpan(rawStart, rawEnd);

                MarkupDeclaration decl = !string.IsNullOrEmpty(candidate.Markup)
                    ? MarkupRegistry.Find(candidate.Markup)
                    : null;

                MarkupBinding binding = candidate.Node != null ? semanticModel.GetBinding(candidate.Node) : null;
                FormalSpan? formalSpan = candidate.Node != null ? semanticModel.GetSpan(candidate.Node) : (FormalSpan?)null;

                var tagSpan = new MarkupEditorTagSpan(
                    candidate.Kind,
                    candidate.Markup,
                    prettySpan,
                    candidate.Node,
                    decl,
                    binding,
                    formalSpan,
                    candidate.Diagnostic);
                parsedTags.Add(tagSpan);

                if (!textChangedByPreprocess && candidate.Node is BlockNode blockNode)
                {
                    if (candidate.Kind == CandidateKind.Opening)
                    {
                        var (bodyRawStart, bodyRawEnd) = MapStreamSpanToSourceSpan(
                            blockNode.InputSpan.StartIndex,
                            blockNode.InputSpan.EndIndex,
                            effectiveInput.Length,
                            tmpCharsSnapshot,
                            tmpCharCount,
                            headlessStreamToSource);
                        tagSpan.BodyPrettySpan = sourceMap.RawToPrettySpan(bodyRawStart, bodyRawEnd);
                        openingByBlockId[blockNode.NodeId] = tagSpan;
                    }
                    else if (candidate.Kind == CandidateKind.Closing &&
                             openingByBlockId.TryGetValue(blockNode.NodeId, out var openTagSpan))
                    {
                        openTagSpan.PartnerPrettySpan = prettySpan;
                        tagSpan.PartnerPrettySpan = openTagSpan.PrettySpan;
                    }
                }

                if ((candidate.Kind == CandidateKind.Opening || candidate.Kind == CandidateKind.Single) &&
                    !string.IsNullOrEmpty(candidate.Markup) &&
                    decl == null &&
                    !MarkupTagClassifier.IsKnownTmpTag(candidate.Markup))
                {
                    diagnostics.Add(new MarkupEditorDiagnostic(
                        PrettyDiagnosticSeverity.Info,
                        MarkupEditorDiagnosticCategory.UnregisteredTag,
                        prettySpan,
                        rawStart,
                        rawEnd,
                        $"未知标签 <{candidate.Markup}> 未在 MarkupRegistry 注册，运行时将保留原文。",
                        isPostPreprocess: textChangedByPreprocess));
                }
            }

            // Warn on unclosed registered block tags so authors get immediate visual feedback in the editor
            for (int i = 0; i < syntaxTree.Nodes.Count; i++)
            {
                if (syntaxTree.Nodes[i] is BlockNode block && !(block is RootNode))
                {
                    if (block.ClosingSpan == null && !string.IsNullOrEmpty(block.Markup) && MarkupRegistry.Find(block.Markup) != null)
                    {
                        var (rawStart, rawEnd) = MapStreamSpanToSourceSpan(
                            block.OpeningSpan.StartIndex,
                            block.OpeningSpan.EndIndex,
                            effectiveInput.Length,
                            tmpCharsSnapshot,
                            tmpCharCount,
                            headlessStreamToSource);

                        var prettySpan = textChangedByPreprocess
                            ? sourceMap.CreatePrettySpan(0, 0)
                            : sourceMap.RawToPrettySpan(rawStart, rawEnd);

                        diagnostics.Add(new MarkupEditorDiagnostic(
                            PrettyDiagnosticSeverity.Warning,
                            MarkupEditorDiagnosticCategory.Contextual,
                            prettySpan,
                            rawStart,
                            rawEnd,
                            textChangedByPreprocess
                                ? $"[预处理后] 块标签 <{block.Markup}> 缺少结束标签 </{block.Markup}>，将默认作用至文本末尾。"
                                : $"块标签 <{block.Markup}> 缺少结束标签 </{block.Markup}>，将默认作用至文本末尾。",
                            isPostPreprocess: textChangedByPreprocess));
                    }
                }
            }

            diagnostics.Sort((a, b) =>
            {
                int cmp = a.PrettySpan.StartOffset.CompareTo(b.PrettySpan.StartOffset);
                return cmp != 0 ? cmp : b.Severity.CompareTo(a.Severity);
            });

            string richDisplay = BuildUiToolkitRichPreviewHtml(formalisedText, richTextEnabled, options.ShowVisibleWhitespace);

            return new MarkupPreviewResult(
                compiled,
                effectiveInput,
                formalisedText,
                richDisplay,
                semanticModel.CharacterCount,
                textChangedByPreprocess,
                syntaxTree,
                semanticModel,
                parsedTags,
                preprocessSteps,
                diagnostics);
        }

        public static void DisposeScratchResources()
        {
            if (_scratchRoot != null)
            {
                Object.DestroyImmediate(_scratchRoot);
                _scratchRoot = null;
                _scratchLabel = null;
            }
        }

        /// <summary>
        /// Converts TMP FormalisedText into UI Toolkit Label-compatible rich text, optionally visualizing spaces/tabs/newlines.
        /// </summary>
        public static string BuildUiToolkitRichPreviewHtml(string formalisedText, bool richTextEnabled, bool showVisibleWhitespace)
        {
            if (string.IsNullOrEmpty(formalisedText)) return string.Empty;

            var sb = new StringBuilder(formalisedText.Length + 32);
            int i = 0;
            while (i < formalisedText.Length)
            {
                char c = formalisedText[i];

                if (richTextEnabled && c == '<')
                {
                    int close = formalisedText.IndexOf('>', i + 1);
                    if (close > i)
                    {
                        string tagInner = formalisedText.Substring(i + 1, close - i - 1).Trim();
                        if (string.Equals(tagInner, "br", StringComparison.OrdinalIgnoreCase))
                        {
                            if (showVisibleWhitespace)
                                sb.Append("<color=#888888>↵</color>");
                            sb.Append('\n');
                            i = close + 1;
                            continue;
                        }

                        if (MarkupTagClassifier.IsInlineTmpRichTextTag(formalisedText, i, close + 1))
                        {
                            if (tagInner.Length >= 4 && tagInner[0] == '#')
                                sb.Append("<color=").Append(tagInner).Append('>');
                            else
                                sb.Append(formalisedText, i, close - i + 1);
                            i = close + 1;
                            continue;
                        }
                    }
                }

                if (c == '<')
                {
                    sb.Append("<noparse><</noparse>");
                    i++;
                    continue;
                }

                if (showVisibleWhitespace)
                {
                    switch (c)
                    {
                        case ' ':
                            sb.Append("<color=#888888>·</color>");
                            break;
                        case '\t':
                            sb.Append("<color=#888888>→   </color>");
                            break;
                        case '\n':
                            sb.Append("<color=#888888>↵</color>\n");
                            break;
                        case '\r':
                            sb.Append("<color=#888888>␍</color>");
                            break;
                        default:
                            sb.Append(c);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }

                i++;
            }

            return sb.ToString();
        }

        private static string StripKnownTmpTagsForHeadless(string source, out int[] streamToSourceIndex)
        {
            if (string.IsNullOrEmpty(source))
            {
                streamToSourceIndex = Array.Empty<int>();
                return string.Empty;
            }

            var chars = new StringBuilder(source.Length);
            var map = new List<int>(source.Length);
            int i = 0;

            while (i < source.Length)
            {
                if (source[i] == '<' && MarkupTagClassifier.TryReadInlineTmpTag(source, i, out int tmpEnd))
                {
                    string inner = source.Substring(i + 1, tmpEnd - i - 2).Trim();
                    if (string.Equals(inner, "br", StringComparison.OrdinalIgnoreCase))
                    {
                        chars.Append('\n');
                        map.Add(i);
                    }
                    i = tmpEnd;
                    continue;
                }

                chars.Append(source[i]);
                map.Add(i);
                i++;
            }

            streamToSourceIndex = map.ToArray();
            return chars.ToString();
        }

        private static string ProjectHeadlessFormalisedText(
            string source,
            int[] streamToSource,
            IReadOnlyList<InputSpan> removedSpans)
        {
            if (removedSpans == null || removedSpans.Count == 0 || streamToSource == null)
                return source;

            var sb = new StringBuilder(source.Length);
            int prevEnd = 0;
            for (int i = 0; i < removedSpans.Count; i++)
            {
                var span = removedSpans[i];
                if (span.Length <= 0 || span.StartIndex >= streamToSource.Length) continue;
                int rawStart = streamToSource[span.StartIndex];
                int lastIdx = Math.Min(span.EndIndex - 1, streamToSource.Length - 1);
                int rawEnd = streamToSource[lastIdx] + 1;
                if (rawStart >= prevEnd)
                {
                    sb.Append(source, prevEnd, rawStart - prevEnd);
                    prevEnd = rawEnd;
                }
            }
            sb.Append(source, prevEnd, source.Length - prevEnd);
            return sb.ToString();
        }

        private static string RunPreprocessChain(
            Component hostComponent,
            ITextPipeline pipeline,
            string input,
            List<PreprocessStepSnapshot> snapshots,
            List<MarkupEditorDiagnostic> diagnostics)
        {
            if (hostComponent == null) return input;
            var rawSources = hostComponent.GetComponentsInChildren<Component>(true)
                .OfType<ITextSource>()
                .ToArray();
            if (rawSources.Length == 0) return input;

            IReadOnlyDictionary<Type, int> orderMap = null;
            try
            {
                orderMap = TextPipelineSettings.Instance?.TextSources;
            }
            catch (Exception)
            {
                orderMap = null;
            }

            var sortedSources = rawSources
                .OrderBy(src =>
                {
                    var t = src.GetType();
                    if (orderMap != null && orderMap.TryGetValue(t, out int rank))
                        return rank;
                    return int.MaxValue;
                })
                .ToArray();

            string current = input;
            foreach (var src in sortedSources)
            {
                if (src == null) continue;
                var type = src.GetType();
                if (orderMap == null || !orderMap.ContainsKey(type))
                {
                    var zeroSpan = new PrettySpan(new PrettyLinePosition(1, 1, 0), new PrettyLinePosition(1, 1, 0));
                    diagnostics.Add(new MarkupEditorDiagnostic(
                        PrettyDiagnosticSeverity.Warning,
                        MarkupEditorDiagnosticCategory.Preprocess,
                        zeroSpan,
                        0,
                        0,
                        $"预处理器 {type.Name} 尚未在 Project Settings > Text Pipeline 中烘焙排序，已按默认末尾顺序模拟。"));
                }

                try
                {
                    src.TextPipeline = pipeline;
                    current = src.PreProcess(current) ?? string.Empty;
                    snapshots.Add(new PreprocessStepSnapshot(type.Name, current));
                }
                catch (Exception ex)
                {
                    var zeroSpan = new PrettySpan(new PrettyLinePosition(1, 1, 0), new PrettyLinePosition(1, 1, 0));
                    diagnostics.Add(new MarkupEditorDiagnostic(
                        PrettyDiagnosticSeverity.Warning,
                        MarkupEditorDiagnosticCategory.Preprocess,
                        zeroSpan,
                        0,
                        0,
                        $"预处理器 {type.Name} 在编辑态模拟时抛出异常: {ex.Message}"));
                    break;
                }
            }

            return current;
        }

        private static (int rawStart, int rawEnd) MapStreamSpanToSourceSpan(
            int streamStart,
            int streamEnd,
            int sourceLength,
            TMP_CharacterInfo[] tmpChars,
            int tmpCount,
            int[] headlessStreamToSource = null)
        {
            if (tmpChars != null)
            {
                if (tmpCount == 0)
                    return (0, 0);

                int rawStart = streamStart < tmpCount
                    ? tmpChars[Math.Max(0, streamStart)].index
                    : sourceLength;

                int rawEnd;
                if (streamEnd <= streamStart)
                {
                    rawEnd = rawStart;
                }
                else
                {
                    int lastIdx = Math.Clamp(streamEnd - 1, 0, tmpCount - 1);
                    rawEnd = tmpChars[lastIdx].index + Math.Max(1, tmpChars[lastIdx].stringLength);
                }

                rawStart = Math.Clamp(rawStart, 0, sourceLength);
                rawEnd = Math.Clamp(rawEnd, rawStart, sourceLength);
                return (rawStart, rawEnd);
            }

            if (headlessStreamToSource != null)
            {
                if (headlessStreamToSource.Length == 0)
                    return (0, 0);

                int hsStart = streamStart < headlessStreamToSource.Length
                    ? headlessStreamToSource[Math.Max(0, streamStart)]
                    : sourceLength;

                int hsEnd;
                if (streamEnd <= streamStart)
                {
                    hsEnd = hsStart;
                }
                else
                {
                    int lastIdx = Math.Clamp(streamEnd - 1, 0, headlessStreamToSource.Length - 1);
                    hsEnd = headlessStreamToSource[lastIdx] + 1;
                }

                hsStart = Math.Clamp(hsStart, 0, sourceLength);
                hsEnd = Math.Clamp(hsEnd, hsStart, sourceLength);
                return (hsStart, hsEnd);
            }

            int s = Math.Clamp(streamStart, 0, sourceLength);
            int e = Math.Clamp(streamEnd, s, sourceLength);
            return (s, e);
        }

        private static bool ResolveRichTextSetting(ITextPipeline targetPipeline, out TMP_Text referenceTmp)
        {
            referenceTmp = targetPipeline.textMesh;
            return referenceTmp == null || referenceTmp.richText;
        }

        private static bool TryGetScratchLabel(TMP_Text referenceTmp, out TextMeshProUGUI label)
        {
            label = null;
            TMP_FontAsset font = referenceTmp != null && referenceTmp.font != null
                ? referenceTmp.font
                : TMP_Settings.defaultFontAsset;
            if (font == null)
                return false;

            if (_scratchRoot == null || _scratchLabel == null)
            {
                _scratchRoot = new GameObject("__TextPipelineMarkupPreviewScratch__")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                var canvas = _scratchRoot.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;

                var child = new GameObject("PreviewTMP", typeof(RectTransform))
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                child.transform.SetParent(_scratchRoot.transform, false);
                _scratchLabel = child.AddComponent<TextMeshProUGUI>();
                _scratchLabel.rectTransform.sizeDelta = new Vector2(1024f, 1024f);
                _scratchLabel.enableWordWrapping = false;
                _scratchLabel.overflowMode = TextOverflowModes.Overflow;
            }

            _scratchLabel.font = font;
            _scratchLabel.richText = referenceTmp == null || referenceTmp.richText;
            if (referenceTmp != null && referenceTmp.spriteAsset != null)
                _scratchLabel.spriteAsset = referenceTmp.spriteAsset;

            label = _scratchLabel;
            return true;
        }

        private static MarkupEditorDiagnosticCategory ToEditorCategory(MarkupParseErrorKind kind)
        {
            return kind switch
            {
                MarkupParseErrorKind.Lexical => MarkupEditorDiagnosticCategory.Lexical,
                MarkupParseErrorKind.Syntax => MarkupEditorDiagnosticCategory.Syntax,
                MarkupParseErrorKind.Contextual => MarkupEditorDiagnosticCategory.Contextual,
                MarkupParseErrorKind.Contract => MarkupEditorDiagnosticCategory.Contract,
                _ => MarkupEditorDiagnosticCategory.Syntax
            };
        }
    }
}
