using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    /// <summary>
    /// Covers lexical, grammatical, semantic, numeric-overflow, and layout-range boundary contracts.
    /// </summary>
    public sealed class MarkupGrammarAndDiagnosticBoundaryTests
    {
        [Markup("gramprobe")]
        private sealed class GrammarProbeSink : TextSink
        {
            [MarkupProperty("num", MarkupDataType.Float)]
            public float Num { get; set; }

            [MarkupProperty("count", MarkupDataType.Int)]
            public int Count { get; set; }

            [MarkupProperty("text", MarkupDataType.String)]
            public string Text { get; set; }

            [MarkupProperty("flag", MarkupDataType.Boolean)]
            public bool Flag { get; set; }

            [MarkupMethod("act")]
            public void Act([MarkupParam("v", MarkupDataType.Int)] int v) { }
        }

        [SetUp]
        public void SetUp() => MarkupRegistry.RegisterMarkups(new[] { typeof(GrammarProbeSink).Assembly });

        [Test]
        public void NullArguments_IncompleteLayouts_AndDoubleBlockClose_ThrowExpectedExceptions()
        {
            Assert.Throws<ArgumentNullException>(() => SyntaxParser.Parse(null));
            Assert.Throws<ArgumentNullException>(() => SemanticAnalyzer.Analyse(null));

            var model = SemanticAnalyzer.Analyse(SyntaxParser.Parse("plain"));
            Assert.Throws<ArgumentNullException>(() => model.GetBinding(null));
            Assert.Throws<ArgumentNullException>(() => model.GetSpan(null));

            Assert.Throws<ArgumentNullException>(() => TextInfoMarkupParser.Analyse(null, CreateTextInfo("a")));
            Assert.Throws<ArgumentNullException>(() => TextInfoMarkupParser.Analyse("a", (TMP_TextInfo)null));
            Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse("a", null, 0));
            Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse("a", new TMP_CharacterInfo[1], 2));
            Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse("a",
                new TMP_TextInfo { characterInfo = null, characterCount = 0 }));
            Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse("a",
                new TMP_TextInfo { characterInfo = new TMP_CharacterInfo[1], characterCount = -1 }));

            var tree = SyntaxParser.Parse("<gramprobe>x</gramprobe>");
            var block = (BlockNode)tree.Root.Children.Single();
            Assert.Throws<InvalidOperationException>(() => block.Close(new List<Node>(), 1, null));
        }

        [Test]
        public void ContentEscapes_UnescapedReservedChars_AndNonTagAngles_EmitExactLexicalSpans()
        {
            var validEscapes = SyntaxParser.Parse("A &< B && C &> D");
            Assert.That(validEscapes.Diagnostics, Is.Empty);
            Assert.That(validEscapes.Candidates, Is.Empty);
            Assert.That(validEscapes.GetText(validEscapes.Root.Children.Single().InputSpan),
                Is.EqualTo("A &< B && C &> D"));

            var trailingAmp = SyntaxParser.Parse("abc&");
            Assert.That(trailingAmp.Diagnostics.Count, Is.EqualTo(1));
            Assert.That(trailingAmp.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Lexical));
            Assert.That(trailingAmp.Diagnostics[0].StartIndex, Is.EqualTo(3));
            Assert.That(trailingAmp.Diagnostics[0].EndIndex, Is.EqualTo(4));

            var invalidAmpAndGt = SyntaxParser.Parse(">a&b>c& >");
            Assert.That(invalidAmpAndGt.Diagnostics.Select(d => (d.Kind, d.StartIndex, d.EndIndex)), Is.EqualTo(new[]
            {
                (MarkupParseErrorKind.Lexical, 0, 1),
                (MarkupParseErrorKind.Lexical, 2, 3),
                (MarkupParseErrorKind.Lexical, 4, 5),
                (MarkupParseErrorKind.Lexical, 6, 7),
                (MarkupParseErrorKind.Lexical, 8, 9)
            }));

            const string nonCandidateAngles = "a<3 b<=c d< e <&> tail<";
            var anglesTree = SyntaxParser.Parse(nonCandidateAngles);
            Assert.That(anglesTree.Candidates, Is.Empty);
            Assert.That(anglesTree.Diagnostics, Is.Empty);
            Assert.That(SemanticAnalyzer.Analyse(anglesTree).GetText(), Is.EqualTo(nonCandidateAngles));
        }

        [TestCase("<gramprobe | scope=1 | scope=2>A</gramprobe>")]
        [TestCase("<gramprobe | mode=Appearance | mode=Persistence>A</gramprobe>")]
        [TestCase("<gramprobe | unknown=1>A</gramprobe>")]
        [TestCase("<gramprobe | scope=-1>A</gramprobe>")]
        [TestCase("<gramprobe | mode=123>A</gramprobe>")]
        public void OptionsGrammar_RejectsMalformedOptionsAtSyntaxLevel_AndStripsOwnedTags(string input)
        {
            var tree = SyntaxParser.Parse(input);
            Assert.That(tree.Candidates[0].Kind, Is.EqualTo(CandidateKind.Invalid));
            Assert.That(tree.Candidates[0].Markup, Is.EqualTo("gramprobe"));

            var model = SemanticAnalyzer.Analyse(tree);
            Assert.That(model.GetText(), Is.EqualTo("A"));
            // Opening tag fails with Syntax, causing closing tag to become an orphan Contextual error.
            Assert.That(model.Diagnostics.Select(d => d.Kind),
                Is.EqualTo(new[] { MarkupParseErrorKind.Syntax, MarkupParseErrorKind.Contextual }));
        }

        [Test]
        public void OptionsGrammar_CaseMismatchModeFailsContract_WhileMultilineWhitespaceSucceeds()
        {
            var wrongCase = SemanticAnalyzer.Analyse(
                SyntaxParser.Parse("<gramprobe | mode=appearance>A</gramprobe>"));
            Assert.That(wrongCase.GetText(), Is.EqualTo("A"));
            Assert.That(wrongCase.Diagnostics.Single().Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(wrongCase.GetBinding(wrongCase.Tree.Root.Children.Single()), Is.Null);

            const string multiline =
                "<gramprobe\r\n:\tnum\n=\t-2.5 ,\r\ncount = 07 ,\tflag = true\n" +
                "|\tmode\n=\tDisappearance\r\n|\tscope = 003 >" +
                "A<gramprobe\n:\tact ( v : -4 )\t|\nscope = 3 |\tmode = Disappearance >" +
                "</gramprobe\r\n\t>";
            var ok = SemanticAnalyzer.Analyse(SyntaxParser.Parse(multiline));
            Assert.That(ok.Diagnostics, Is.Empty);
            Assert.That(ok.GetText(), Is.EqualTo("A"));

            var block = (BlockNode)ok.Tree.Root.Children.Single();
            var blockBinding = ok.GetBinding(block);
            Assert.That(blockBinding, Is.Not.Null);
            Assert.That(blockBinding.ScopeNum, Is.EqualTo(3));
            Assert.That(blockBinding.Mode, Is.EqualTo(ExecutionMode.Disappearance));
            Assert.That(blockBinding.Values.ToDictionary(k => k.Key, v => v.Value)["num"], Is.EqualTo(-2.5f));
            Assert.That(blockBinding.Values.ToDictionary(k => k.Key, v => v.Value)["count"], Is.EqualTo(7));
            Assert.That(blockBinding.Values.ToDictionary(k => k.Key, v => v.Value)["flag"], Is.EqualTo(true));

            var marker = block.Children.OfType<SingleMarkerNode>().Single();
            var markerBinding = ok.GetBinding(marker);
            Assert.That(markerBinding, Is.Not.Null);
            Assert.That(markerBinding.ScopeNum, Is.EqualTo(3));
            Assert.That(markerBinding.Mode, Is.EqualTo(ExecutionMode.Disappearance));
            Assert.That(markerBinding.Values.Single().Value, Is.EqualTo(-4));
        }

        [Test]
        public void StringLiterals_ConsecutiveEscapes_InvalidEscapeWithQuotedAngle_AndTrailingBackslashAtEof()
        {
            var valid = SemanticAnalyzer.Analyse(SyntaxParser.Parse(
                "<gramprobe : text = \"dir\\\\\\\\file\\\"ok\\\"\">A</gramprobe>"));
            Assert.That(valid.Diagnostics, Is.Empty);
            var block = (BlockNode)valid.Tree.Root.Children.Single();
            Assert.That(valid.GetBinding(block).Values.Single().Value, Is.EqualTo("dir\\\\file\"ok\""));

            // Invalid \n escape fails StringValue, but FindTagRecoveryBoundary must still honour quotes around '>'.
            var invalidEscape = SemanticAnalyzer.Analyse(SyntaxParser.Parse(
                "<gramprobe : text = \"bad \\n > still_in_quotes\">A</gramprobe>"));
            Assert.That(invalidEscape.GetText(), Is.EqualTo("A"));
            Assert.That(invalidEscape.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Syntax));

            // Trailing backslash inside unclosed quote at EOF must not throw IndexOutOfRangeException.
            const string eofBackslash = "<gramprobe : text = \" trailing\\";
            var eofModel = SemanticAnalyzer.Analyse(SyntaxParser.Parse(eofBackslash));
            Assert.That(eofModel.GetText(), Is.Empty);
            Assert.That(eofModel.Diagnostics.Single().Kind, Is.EqualTo(MarkupParseErrorKind.Syntax));
            Assert.That(eofModel.Diagnostics.Single().EndIndex, Is.EqualTo(eofBackslash.Length));
        }

        [Test]
        public void NumericLiterals_Int32Extremes_FloatInfinityRejection_AndMalformedSyntax()
        {
            var extremes = SemanticAnalyzer.Analyse(SyntaxParser.Parse(
                "<gramprobe : count = 2147483647>A</gramprobe>" +
                "<gramprobe : count = -2147483648>B</gramprobe>"));
            Assert.That(extremes.Diagnostics, Is.Empty);
            var blocks = extremes.Tree.Root.Children.OfType<BlockNode>().ToArray();
            Assert.That(extremes.GetBinding(blocks[0]).Values.Single().Value, Is.EqualTo(int.MaxValue));
            Assert.That(extremes.GetBinding(blocks[1]).Values.Single().Value, Is.EqualTo(int.MinValue));

            // Int32 overflow and Float overflow to +/-Infinity must fail at Contract level.
            const string hugeFloat = "9999999999999999999999999999999999999999.0";
            foreach (var contractFail in new[]
            {
                "<gramprobe : count = 2147483648>A</gramprobe>",
                "<gramprobe : count = -2147483649>A</gramprobe>",
                $"<gramprobe : num = {hugeFloat}>A</gramprobe>",
                $"<gramprobe : num = -{hugeFloat}>A</gramprobe>"
            })
            {
                var model = SemanticAnalyzer.Analyse(SyntaxParser.Parse(contractFail));
                Assert.That(model.GetText(), Is.EqualTo("A"), contractFail);
                Assert.That(model.Diagnostics.Single().Kind, Is.EqualTo(MarkupParseErrorKind.Contract), contractFail);
            }

            // Scientific notation, leading '+', leading '.', trailing '.', and bare '-' fail at Syntax level.
            foreach (var syntaxFail in new[] { "1e3", "+5", ".5", "5.", "-" })
            {
                var tree = SyntaxParser.Parse($"<gramprobe : num = {syntaxFail}>A");
                Assert.That(tree.Candidates[0].Kind, Is.EqualTo(CandidateKind.Invalid), syntaxFail);
                Assert.That(tree.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Syntax), syntaxFail);
            }
        }

        [Test]
        public void BoundDocument_AndTextInfoRange_EnforceBoundsAndEnumeratorContracts()
        {
            var plan = Plan("<gramprobe>ABCD</gramprobe>");
            Assert.Throws<ArgumentNullException>(() => plan.Bind(null));
            Assert.Throws<ArgumentException>(() => plan.Bind(
                new TMP_TextInfo { characterInfo = new TMP_CharacterInfo[2], characterCount = 4 }));

            var doc = Bind("<gramprobe>ABCD</gramprobe>");
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.GetRange(-1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.GetRange(3, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.GetRange(0, 5));

            var info = CreateTextInfo("ABCD");
            Assert.Throws<ArgumentNullException>(() => _ = new TextInfoRange(null, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TextInfoRange(info, -1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TextInfoRange(info, 3, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TextInfoRange(info, 0, 5));

            var range = doc.GetRange(1, 3);
            Assert.That(range.CharacterCount, Is.EqualTo(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = range.CharacterAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = range.CharacterAt(2));
            Assert.That(range.CharacterAt(0).character, Is.EqualTo('B'));
            Assert.That(range.CharacterAt(1).character, Is.EqualTo('C'));

            // Exercise generic and non-generic IEnumerable interfaces and Reset() contract.
            var viaGeneric = ((IEnumerable<TMP_CharacterInfo>)range).Select(c => c.character).ToArray();
            CollectionAssert.AreEqual(new[] { 'B', 'C' }, viaGeneric);

            var viaUntyped = new List<char>();
            IEnumerator untyped = ((IEnumerable)range).GetEnumerator();
            while (untyped.MoveNext())
                viaUntyped.Add(((TMP_CharacterInfo)untyped.Current).character);
            CollectionAssert.AreEqual(new[] { 'B', 'C' }, viaUntyped);
            Assert.Throws<NotSupportedException>(() => untyped.Reset());
        }
    }
}
