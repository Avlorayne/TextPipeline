using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TextPipeline.Postprocess;
using UnityEngine;

namespace TextPipeline.Editor.Tests
{
    public sealed class MarkupPrettyConverterTests
    {
        [SetUp]
        public void SetUp()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(SemanticAnalyzerTests).Assembly });
        }

        [TearDown]
        public void TearDown()
        {
            MarkupEditorRegistryHelper.RefreshAllUserAssemblies();
        }

        [Test]
        public void BetweenTags_NoSpace_Vs_RealSpaces_UsesDirectNaturalSpacesWithoutEscape()
        {
            const string rawNoSpace = "<wave>Hello</wave><echo>World</echo>";
            string prettyNoSpace = MarkupPrettyFormatter.Format(rawNoSpace);
            Assert.That(prettyNoSpace, Is.EqualTo(
                "<wave>\n" +
                "    Hello\n" +
                "</wave>\n" +
                "<echo>\n" +
                "    World\n" +
                "</echo>"));
            Assert.That(MarkupPrettyCompiler.Compile(prettyNoSpace).RawText, Is.EqualTo(rawNoSpace));

            const string rawSingleSpace = "<wave>Hello</wave> <echo>World</echo>";
            string prettySingleSpace = MarkupPrettyFormatter.Format(rawSingleSpace);
            Assert.That(prettySingleSpace, Is.EqualTo(
                "<wave>\n" +
                "    Hello\n" +
                "</wave>\n" +
                " \n" +
                "<echo>\n" +
                "    World\n" +
                "</echo>"));
            Assert.That(prettySingleSpace, Does.Not.Contain("\\s"));
            Assert.That(MarkupPrettyCompiler.Compile(prettySingleSpace).RawText, Is.EqualTo(rawSingleSpace));

            const string rawTripleSpace = "<wave>Hello</wave>   <echo>World</echo>";
            string prettyTripleSpace = MarkupPrettyFormatter.Format(rawTripleSpace);
            Assert.That(prettyTripleSpace, Is.EqualTo(
                "<wave>\n" +
                "    Hello\n" +
                "</wave>\n" +
                "   \n" +
                "<echo>\n" +
                "    World\n" +
                "</echo>"));
            Assert.That(MarkupPrettyCompiler.Compile(prettyTripleSpace).RawText, Is.EqualTo(rawTripleSpace));
        }

        [Test]
        public void NestedBlocks_BoundarySpacesAndInlineTmpRichText_RoundTripWithoutEscape()
        {
            const string raw =
                "<wave : speed = 0.5>soft <wave : speed = 14><color=#FF9F43><b>HARD WAVE</b></color></wave> soft</wave>";

            string pretty = MarkupPrettyFormatter.Format(raw);
            Assert.That(pretty, Is.EqualTo(
                "<wave : speed = 0.5>\n" +
                "    soft \n" +
                "    <wave : speed = 14>\n" +
                "        <color=#FF9F43><b>HARD WAVE</b></color>\n" +
                "    </wave>\n" +
                "     soft\n" +
                "</wave>"));

            var compiled = MarkupPrettyCompiler.Compile(pretty);
            Assert.That(compiled.FormatDiagnostics, Is.Empty);
            Assert.That(compiled.RawText, Is.EqualTo(raw));
            Assert.That(compiled.RealBoundarySpaceSpans.Count, Is.EqualTo(2));
            Assert.That(MarkupPrettyFormatter.Format(compiled.RawText), Is.EqualTo(pretty));
        }

        [Test]
        public void BlankLines_RepresentRealNewlines_WhileSingleNewlinesAreSoftWraps()
        {
            const string raw = "<wave>第一行\n第二行\n\n第三段</wave>";
            string pretty = MarkupPrettyFormatter.Format(raw);
            Assert.That(pretty, Is.EqualTo(
                "<wave>\n" +
                "    第一行\n" +
                "\n" +
                "    第二行\n" +
                "\n" +
                "\n" +
                "    第三段\n" +
                "</wave>"));
            Assert.That(pretty, Does.Not.Contain("\\n"));

            var compiled = MarkupPrettyCompiler.Compile(pretty);
            Assert.That(compiled.BlankNewlineLines.Count, Is.EqualTo(3));
            Assert.That(compiled.RawText, Is.EqualTo(raw));
        }

        [Test]
        public void SingleMarker_DoesNotIncreaseIndentationDepth()
        {
            const string raw =
                "<wave : speed = 16 | mode = appearance>Hello, <wave : pause(0.4) | mode = appearance>welcome to Text Pipeline.</wave>";

            string pretty = MarkupPrettyFormatter.Format(raw);
            Assert.That(pretty, Is.EqualTo(
                "<wave : speed = 16 | mode = appearance>\n" +
                "    Hello, \n" +
                "    <wave : pause(0.4) | mode = appearance>\n" +
                "    welcome to Text Pipeline.\n" +
                "</wave>"));

            Assert.That(MarkupPrettyCompiler.Compile(pretty).RawText, Is.EqualTo(raw));
        }

        [TestCase("")]
        [TestCase("\n")]
        [TestCase("\n\n")]
        [TestCase("Plain dialogue without any markup.")]
        [TestCase("   Leading and trailing spaces   ")]
        [TestCase("<wave></wave>")]
        [TestCase("<wave>   </wave>")]
        [TestCase("<wave>\n</wave>")]
        [TestCase("<wave>第一行\n第二行</wave>")]
        [TestCase("<wave>第一段\n\n第二段\n</wave>")]
        [TestCase("<wave>\tTabbed\tContent\t</wave>")]
        [TestCase(@"<wave>Path C:\new\stone\secret and literal \s \n \\ text</wave>")]
        [TestCase("<wave>温度 &< 0°C && 能量 &> 80%</wave>")]
        [TestCase("<wave : label = \"Captain \\\"Nova\\\"\", speed = 2.5 | scope = 1 | mode = persistence>Quote</wave>")]
        [TestCase("<b>Bold</b> <color=#FF0000>Red</color> <#00FF00>Hex</color> <sprite=0>")]
        public void ArbitraryValidRawStrings_RoundTripLosslessly(string raw)
        {
            string pretty = MarkupPrettyFormatter.Format(raw);
            var compiled = MarkupPrettyCompiler.Compile(pretty);

            Assert.That(compiled.FormatDiagnostics, Is.Empty, $"Unexpected format diagnostic for Pretty:\n{pretty}");
            Assert.That(compiled.RawText, Is.EqualTo(raw));
        }

        [TestCase("<wave : speed = 4>unclosed tail")]
        [TestCase("orphan</wave>tail")]
        [TestCase("<wave : speed = >broken prop</wave>")]
        [TestCase("<unknown_effect>keep me</unknown_effect>  <wave : speed = 2>unclosed")]
        [TestCase("Dangling angle <wave without close")]
        public void MalformedOrIncompleteRawStrings_RoundTripWithoutDataLoss(string brokenRaw)
        {
            string pretty = MarkupPrettyFormatter.Format(brokenRaw);
            var compiled = MarkupPrettyCompiler.Compile(brokenRaw == null ? string.Empty : pretty);
            Assert.That(compiled.RawText, Is.EqualTo(brokenRaw));
        }

        [Test]
        public void SoftLineWrap_AndMultiLineTagProperties_CompileToCleanSingleLineRaw()
        {
            const string pretty =
                "<wave :\n" +
                "    speed = 4,\n" +
                "    label = \"hero\"\n" +
                "    | scope = 1>\n" +
                "    这是一段为了阅读舒适而在编辑器内\n" +
                "    手动软折行的长台词。\n" +
                "</wave>";

            var compiled = MarkupPrettyCompiler.Compile(pretty);
            Assert.That(compiled.FormatDiagnostics, Is.Empty);
            Assert.That(compiled.RawText,
                Is.EqualTo("<wave : speed = 4, label = \"hero\" | scope = 1>这是一段为了阅读舒适而在编辑器内手动软折行的长台词。</wave>"));
        }

        [Test]
        public void PreviewAnalyzer_SourceMap_AndHighlighter_RunLiveParserAndHighlightDiagnostics([Values(false, true)] bool useTmpParser)
        {
            const string pretty =
                "<wave : speed = 2>\n" +
                "    <color=#FF9F43><b>Intro</b></color> \n" +
                "    <wave : speed = \"invalid_float\">\n" +
                "        Bad value\n" +
                "    </wave>\n" +
                "    <typo_tag>\n" +
                "        Unknown\n" +
                "    </typo_tag>\n" +
                "</wave>";

            var options = new MarkupPreviewOptions(
                expandTmpTags: false,
                showVisibleWhitespace: true,
                runPreprocessors: false,
                useTmpRichTextParser: useTmpParser);

            var preview = MarkupPreviewAnalyzer.AnalyzePretty(pretty, options);

            Assert.That(preview.RawText, Does.Not.Contain("\n"));
            Assert.That(preview.FormalisedText,
                Is.EqualTo("<color=#FF9F43><b>Intro</b></color> Bad value<typo_tag>Unknown</typo_tag>"));

            var contractDiag = preview.Diagnostics.FirstOrDefault(d => d.Category == MarkupEditorDiagnosticCategory.Contract);
            Assert.That(contractDiag, Is.Not.Null);
            Assert.That(contractDiag.PrettySpan.Start.Line, Is.EqualTo(3));
            Assert.That(contractDiag.PrettySpan.Start.Column, Is.EqualTo(5));
            Assert.That(pretty.Substring(contractDiag.PrettySpan.StartOffset, contractDiag.PrettySpan.Length),
                Is.EqualTo("<wave : speed = \"invalid_float\">"));

            var unknownDiag = preview.Diagnostics.FirstOrDefault(d => d.Category == MarkupEditorDiagnosticCategory.UnregisteredTag);
            Assert.That(unknownDiag, Is.Not.Null);
            Assert.That(unknownDiag.PrettySpan.Start.Line, Is.EqualTo(6));
            Assert.That(unknownDiag.PrettySpan.Start.Column, Is.EqualTo(5));

            // Syntax & Error Highlighting output preserves 1:1 character alignment and highlights errors + matching tags
            string highlighted = MarkupSyntaxHighlighter.BuildHighlightedRichText(
                preview,
                cursorOffset: 2,
                darkSkin: true,
                showWhitespaceIndicators: true);

            Assert.That(highlighted, Does.Contain("<u>"));
            Assert.That(highlighted, Does.Contain("<mark=#FF4D4D38>"));
            Assert.That(highlighted, Does.Contain("<mark=#FFFFFF1D>"));
            Assert.That(highlighted, Does.Contain("<mark=#4FC1FF38>    </mark>"));
            Assert.That(highlighted, Does.Contain("<mark=#4FC1FF38> </mark>"));

            // Every single space (' ') in Pretty text must be wrapped inside a light-blue <mark=#4FC1FF38> span
            var spaceMarkMatches = Regex.Matches(highlighted, "<mark=#4FC1FF38>(?:<u>)?( +)(?:</u>)?</mark>");
            int markedSpaceCount = spaceMarkMatches.Cast<Match>().Sum(m => m.Groups[1].Value.Length);
            int totalSpaceCount = pretty.Count(c => c == ' ');
            Assert.That(markedSpaceCount, Is.EqualTo(totalSpaceCount));

            // Stripping rich-text styling tags from highlighted output must reconstruct exact Pretty characters
            string visibleChars = StripHighlighterRichTags(highlighted);
            Assert.That(visibleChars, Is.EqualTo(pretty));
        }

        [Test]
        public void IntelliSense_ProvidesContextualKeywordCompletionsAndSemanticCursorHints()
        {
            // 1. Typing "<w" suggests registered <wave> block and single-marker methods
            const string draftTag = "<w";
            var tagCompletions = MarkupEditorIntelliSense.GetCompletions(draftTag, draftTag.Length);
            Assert.That(tagCompletions.Any(c => c.DisplayLabel.StartsWith("<wave>")), Is.True);
            Assert.That(tagCompletions.Any(c => c.Badge == "单标记" && c.DisplayLabel.Contains("pause")), Is.True);

            // 2. Typing "<wave : " suggests properties (speed, count, label, enabled) and methods (ping, pause, cue)
            const string draftMember = "<wave : ";
            var memberCompletions = MarkupEditorIntelliSense.GetCompletions(draftMember, draftMember.Length);
            Assert.That(memberCompletions.Any(c => c.Badge == "属性" && c.InsertText.StartsWith("speed =")), Is.True);
            Assert.That(memberCompletions.Any(c => c.Badge == "方法" && c.InsertText.StartsWith("pause(")), Is.True);

            // 3. Typing "<wave : speed = 2, " filters out already-used 'speed' and suggests remaining properties
            const string draftSecondProp = "<wave : speed = 2, ";
            var secondPropCompletions = MarkupEditorIntelliSense.GetCompletions(draftSecondProp, draftSecondProp.Length);
            Assert.That(secondPropCompletions.Any(c => c.InsertText.StartsWith("speed =")), Is.False);
            Assert.That(secondPropCompletions.Any(c => c.InsertText.StartsWith("label =")), Is.True);

            // 4. Typing "<wave : play(" suggests named parameters (clip, loop)
            const string draftParams = "<wave : play(";
            var paramCompletions = MarkupEditorIntelliSense.GetCompletions(draftParams, draftParams.Length);
            Assert.That(paramCompletions.Any(c => c.Badge == "参数" && c.InsertText.StartsWith("clip:")), Is.True);
            Assert.That(paramCompletions.Any(c => c.Badge == "参数" && c.InsertText.StartsWith("loop:")), Is.True);

            // 5. Typing "<wave | mode = a" suggests "appearance"
            const string draftMode = "<wave | mode = a";
            var modeCompletions = MarkupEditorIntelliSense.GetCompletions(draftMode, draftMode.Length);
            Assert.That(modeCompletions.Select(c => c.InsertText), Contains.Item("appearance"));

            // 6. Typing "</" inside unclosed <wave> suggests paired "</wave>" first
            const string draftClosing = "<wave>\n    Hello\n</";
            var closeCompletions = MarkupEditorIntelliSense.GetCompletions(draftClosing, draftClosing.Length);
            Assert.That(closeCompletions.Count, Is.GreaterThan(0));
            Assert.That(closeCompletions[0].InsertText, Is.EqualTo("</wave>"));
            Assert.That(closeCompletions[0].Badge, Is.EqualTo("配对闭合"));

            // 7. Semantic cursor inspection reports active block scope stack inside body
            const string validDoc = "<wave : speed = 2>\n    Hello\n</wave>";
            var analyzed = MarkupPreviewAnalyzer.AnalyzePretty(validDoc, new MarkupPreviewOptions(false, true, false, false));
            int bodyOffset = validDoc.IndexOf("Hello", System.StringComparison.Ordinal);
            var inspection = MarkupEditorIntelliSense.InspectAtOffset(analyzed, bodyOffset);
            Assert.That(inspection.Kind, Is.EqualTo(MarkupInspectionKind.ActiveScopeBody));
            Assert.That(inspection.Title, Does.Contain("<wave>"));
        }

        [Test]
        public void IntelliSense_UsesEachAliasDefaultAndShowsTheEffectiveModeOfAnOverride()
        {
            const string draftTag = "<routeexit";
            var tags = MarkupEditorIntelliSense.GetCompletions(draftTag, draftTag.Length);
            Assert.That(tags.Single(item => item.DisplayLabel == "<routeexit>...</routeexit>").Tooltip,
                Does.Contain("默认阶段 disappearance"));

            const string draftOption = "<routeappear | mo";
            var options = MarkupEditorIntelliSense.GetCompletions(draftOption, draftOption.Length);
            Assert.That(options.Single(item => item.DisplayLabel == "mode = ...").InsertText, Is.EqualTo("mode = appearance"));

            const string defaultMode = "<routeexit | mode = d";
            var modes = MarkupEditorIntelliSense.GetCompletions(defaultMode, defaultMode.Length);
            Assert.That(modes.Single(item => item.InsertText == "disappearance").Tooltip, Does.Contain("标签默认阶段"));

            const string marker = "<routeexit:mark(3) | mode = persistence>";
            var analyzed = MarkupPreviewAnalyzer.AnalyzePretty(marker, new MarkupPreviewOptions(false, true, false, false));
            var inspection = MarkupEditorIntelliSense.InspectAtOffset(analyzed, 2);
            Assert.That(inspection.Kind, Is.EqualTo(MarkupInspectionKind.SingleMarkerTag));
            Assert.That(inspection.Detail, Does.Contain("mode = persistence").And.Contain("默认阶段 disappearance"));
        }

        [Test]
        public void WriteTargetOriginalText_PersistsCompactNonPrettyRawToBothHostTypes()
        {
            const string pretty =
                "<wave : speed = 3>\n" +
                "    Hello \n" +
                "    <echo>\n" +
                "        World\n" +
                "    </echo>\n" +
                "</wave>";

            string compiledRaw = MarkupPrettyCompiler.Compile(pretty).RawText;
            Assert.That(compiledRaw, Is.EqualTo("<wave : speed = 3>Hello <echo>World</echo></wave>"));

            var goUgui = new GameObject("TestPipelineUGUI");
            var goStandalone = new GameObject("TestPipelineStandalone");
            try
            {
                var ugui = goUgui.AddComponent<TextPipelineUGUI>();
                TextPipelineMarkupEditorWindow.WriteTargetOriginalText(ugui, compiledRaw);
                Assert.That(ugui.OriginalText, Is.EqualTo(compiledRaw));
                Assert.That(ugui.OriginalText, Does.Not.Contain("\n"));

                var standalone = goStandalone.AddComponent<TextPipeline>();
                TextPipelineMarkupEditorWindow.WriteTargetOriginalText(standalone, compiledRaw);
                Assert.That(standalone.OriginalText, Is.EqualTo(compiledRaw));
                Assert.That(standalone.OriginalText, Does.Not.Contain("\n"));
            }
            finally
            {
                Object.DestroyImmediate(goUgui);
                Object.DestroyImmediate(goStandalone);
            }
        }

        private static string StripHighlighterRichTags(string richText)
        {
            string unescapedAngles = richText.Replace("<noparse><</noparse>", "\u0001");
            string stripped = Regex.Replace(unescapedAngles, "</?(color|mark|u)(=[^>]*)?>", string.Empty);
            return stripped.Replace('\u0001', '<');
        }
    }
}
