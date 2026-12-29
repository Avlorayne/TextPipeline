using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static TextPipeline.Editor.Tests.MarkupTestLayout;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class SemanticAnalyzerTests
    {
        [Markup("wave")]
        private sealed class WaveSink : TextSink
        {
            [MarkupProperty("speed", MarkupDataType.Float)]
            public float Speed { get; set; }

            [MarkupProperty("label", MarkupDataType.String)]
            public string Label { get; set; }


            [MarkupMethod("pause")]
            public void Pause([MarkupParam("duration", MarkupDataType.Float)] float duration)
            {
            }

            [MarkupMethod("play")]
            public void Play(
                [MarkupParam("clip", MarkupDataType.String)]
                string clip,
                [MarkupParam("loop", MarkupDataType.Boolean)]
                bool loop)
            {
            }

        }

        [Markup("echo")]
        private sealed class EchoSink : TextSink
        {
        }

        [Markup("required")]
        private sealed class RequiredSink : TextSink
        {
            [MarkupProperty("title", MarkupDataType.String, false)]
            public string Title { get; set; }

            [MarkupProperty("count", MarkupDataType.Int)]
            public int Count { get; set; }


            public readonly List<int> ObservedCounts = new();

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                ObservedCounts.Add((int)segment.Config["count"]);
                context.TryComplete(segment);
            }

            [MarkupMethod("set")]
            public void Set([MarkupParam("value", MarkupDataType.Float, false)] float value)
            {
            }

            [MarkupMethod("set-int")]
            public void SetInt([MarkupParam("value", MarkupDataType.Int, false)] int value)
            {
            }

            [MarkupMethod("set-bool")]
            public void SetBool([MarkupParam("value", MarkupDataType.Boolean, false)] bool value)
            {
            }

            [MarkupMethod("set-text")]
            public void SetText([MarkupParam("value", MarkupDataType.String, false)] string value)
            {
            }
        }

        [SetUp]
        public void RegisterTestMarkup()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(WaveSink).Assembly });
        }

        private static SemanticModel Analyse(string input) => SemanticAnalyzer.Analyse(SyntaxParser.Parse(input));

        private static int Valid<T>(SemanticModel model) where T : Node =>
            model.Tree.Nodes.OfType<T>().Count(n => model.GetBinding(n) != null);

        private static RequiredSink Execute(SemanticModel model)
        {
            var document = Bind(model.Tree.Input);
            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            var sink = units.Select(unit => unit.Sink).OfType<RequiredSink>().Distinct().Single();
            new ExecutionStage(ExecutionMode.Persistence, units).Tick(0f);
            return sink;
        }

        [Test]
        public void Analyse_SameTreeWithDifferentRegistrationsProjectsDifferentRanges()
        {
            const string input = "<unknown><wave>Hello</wave></unknown>";
            var tree = SyntaxParser.Parse(input);
            var wave = (BlockNode)((BlockNode)tree.Root.Children.Single()).Children.Single();
            Assert.That(wave.InputSpan.StartIndex, Is.EqualTo(15));
            Assert.That(wave.InputSpan.EndIndex, Is.EqualTo(20));
            MarkupRegistry.RegisterMarkups(System.Array.Empty<System.Reflection.Assembly>());
            try
            {
                var none = SemanticAnalyzer.Analyse(tree);
                Assert.That(none.GetText(), Is.EqualTo(input));
                Assert.That(none.Diagnostics, Is.Empty);
                Assert.That(none.GetBinding(wave), Is.Null);
            }
            finally
            {
                RegisterTestMarkup();
            }

            var model = SemanticAnalyzer.Analyse(tree);
            Assert.That(model.GetText(), Is.EqualTo("<unknown>Hello</unknown>"));
            Assert.That(model.GetSpan(wave).ToString(), Is.EqualTo("[9,14)"));
            Assert.That(model.RemovedSpans.Select(s => s.ToString()), Is.EqualTo(new[] { "[9,15)", "[20,27)" }));
            Assert.That(model.GetBinding(wave).SinkType, Is.EqualTo(typeof(WaveSink)));
            Assert.That(model.CharacterCount, Is.EqualTo(24));
            Assert.That(model.Diagnostics, Is.Empty);
            Assert.That(tree.Candidates.Count, Is.EqualTo(4));
            Assert.That(tree.GetText(wave.InputSpan), Is.EqualTo("Hello"));
            var both = Analyse("<echo><wave>Hello</wave></echo>");
            Assert.That(both.GetText(), Is.EqualTo("Hello"));
            Assert.That(both.GetSpan(both.Tree.Nodes[2]).ToString(), Is.EqualTo("[0,5)"));
            Assert.Throws<System.ArgumentException>(() => both.GetSpan(wave));
        }

        [Test]
        public void Analyse_BindsSingleValueAndKeepsEqualPositionOrder()
        {
            var model = Analyse("A<wave:pause(0.5) | scope=7><wave:pause(2)>B");
            var markers = model.Tree.Root.Children.OfType<SingleMarkerNode>().ToArray();
            Assert.That(markers.Select(m => model.GetSpan(m).ToString()), Is.EqualTo(new[] { "[1,1)", "[1,1)" }));
            Assert.That(model.GetBinding(markers[0]).ScopeNum, Is.EqualTo(7));
            Assert.That(model.GetBinding(markers[0]).Method.Value.SingleParameterName, Is.EqualTo("duration"));
            Assert.That(markers.Select(m => model.GetBinding(m).Arguments.Single()), Is.EqualTo(new[] { 0.5f, 2f }));
        }

        [Test]
        public void Analyse_ContractFailureDoesNotChangePairingOrInheritance()
        {
            var model = Analyse("<required : title=\"ok\", count=2>A<required : count=5 | scope=3>B</required>C</required>");
            var outer = (BlockNode)model.Tree.Root.Children.Single();
            var inner = (BlockNode)outer.Children[1];
            Assert.That(model.GetSpan(outer).ToString(), Is.EqualTo("[0,3)"));
            Assert.That(model.GetSpan(inner).ToString(), Is.EqualTo("[1,2)"));
            Assert.That(model.Tree.Diagnostics, Is.Empty);
            Assert.That(model.Diagnostics.Single().Message, Does.Contain("title"));
            Assert.That(model.GetBinding(inner), Is.Null);
            Assert.That(Execute(model).ObservedCounts, Is.EqualTo(new[] { 2, 2, 2 }));
        }

        [Test]
        public void Execute_PreservesIntegerPropertiesAcrossNestedBlocks()
        {
            var model = Analyse("<required : title = \"outer\", count = 2>a" +
                "<required : title = \"inner\", count = 3>b</required>c</required>");
            Assert.That(model.Diagnostics, Is.Empty);
            var sink = Execute(model);
            Assert.That(sink.ObservedCounts, Is.EqualTo(new[] { 2, 2, 3 }));
            Assert.That(sink.Count, Is.Zero);
        }

        [TestCase("<wave : speed=true>A</wave>", MarkupParseErrorKind.Contract)]
        [TestCase("<wave : speed=1, speed=2>A</wave>", MarkupParseErrorKind.Contextual)]
        [TestCase("<wave | scope=2147483648>A</wave>", MarkupParseErrorKind.Contract)]
        [TestCase("<wave:missing>A", MarkupParseErrorKind.Contextual)]
        [TestCase("<wave:play(1)>A", MarkupParseErrorKind.Contextual)]
        [TestCase("<wave:play(loop:true,loop:false)>A", MarkupParseErrorKind.Contextual)]
        public void Analyse_InvalidRegisteredNodesRemainInTreeWithoutEffects(string input, MarkupParseErrorKind kind)
        {
            var model = Analyse(input);
            Assert.That(model.GetText(), Is.EqualTo("A"));
            Assert.That(model.Diagnostics.Single().Kind, Is.EqualTo(kind));
            Assert.That(model.Tree.Candidates[0].Node, Is.Not.Null);
            Assert.That(model.GetBinding(model.Tree.Candidates[0].Node), Is.Null);
        }

        [Test]
        public void Analyse_OnlyReportsOwnedRecoveryAndOrdinaryTextInInputOrder()
        {
            const string foreign = "<other:mark(\"x > y\")></unknown><wave.foo><Wave>";
            var model = Analyse(foreign + "&<x<wave : speed = >A</wave><wave:missing> >");
            Assert.That(model.GetText(), Is.EqualTo(foreign + "&<xA >"));
            Assert.That(model.Diagnostics.Select(d => d.Kind), Is.EqualTo(new[]
            {
                MarkupParseErrorKind.Syntax, MarkupParseErrorKind.Contextual,
                MarkupParseErrorKind.Contextual, MarkupParseErrorKind.Lexical
            }));
            Assert.That(model.Diagnostics.Select(d => d.StartIndex), Is.Ordered);
        }

        [Test]
        public void Parse_RequiresDeclaredBlockPropertiesAndKeepsFollowingMarkers()
        {
            var model = Analyse(
                "a<required>bad</required><required : title = \"ok\">good</required><required:set(1)>b");

            Assert.That(model.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(model.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(model.Diagnostics[0].Message, Does.Contain("title"));
            Assert.That(model.Tree.Root.Children.OfType<BlockNode>().Count(), Is.EqualTo(2));
            Assert.That(Valid<BlockNode>(model), Is.EqualTo(1));
            Assert.That(Valid<SingleMarkerNode>(model), Is.EqualTo(1));
        }

        [Test]
        public void Parse_RequiresDeclaredMethodParameters()
        {
            var model = Analyse("a<required:set>b<required:set(value:2)>c");

            Assert.That(model.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(model.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(model.Diagnostics[0].Message, Does.Contain("value"));
            Assert.That(Valid<SingleMarkerNode>(model), Is.EqualTo(1));
        }

        [Test]
        public void Parse_RejectsExplicitDefaultForRequiredProperty()
        {
            var model = Analyse(
                "<required : title = \"\">bad</required>" +
                "<required : title = \"ok\", count = 0>good</required>");

            Assert.That(model.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(model.Diagnostics[0].Message, Does.Contain("title").And.Contain("默认值"));
            Assert.That(Valid<BlockNode>(model), Is.EqualTo(1));
        }

        [TestCase("<required:set(0)>")]
        [TestCase("<required:set(value:-0.0)>")]
        [TestCase("<required:set-int(00)>")]
        [TestCase("<required:set-bool(false)>")]
        [TestCase("<required:set-text(\"\")>")]
        public void Parse_RejectsExplicitDefaultForRequiredParameter(string invalidMarker)
        {
            var model = Analyse(invalidMarker + "<required:set(1)>");

            Assert.That(model.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(model.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(model.Diagnostics[0].Message, Does.Contain("value").And.Contain("默认值"));
            Assert.That(Valid<SingleMarkerNode>(model), Is.EqualTo(1));
        }

        [Test]
        public void Parse_AllowsExplicitDefaultWhenAttributeAllowsIt()
        {
            var model = Analyse(
                "<wave : speed = 0, label = \"\">text</wave><wave:play(clip:\"\", loop:false)>");

            Assert.That(model.Diagnostics, Is.Empty);
            Assert.That(Valid<BlockNode>(model), Is.EqualTo(1));
            Assert.That(Valid<SingleMarkerNode>(model), Is.EqualTo(1));
        }

        [Test]
        public void Parse_RejectsFractionalValuesForIntegerTargets()
        {
            var model = Analyse(
                "<required : title = \"ok\", count = 1.5>x</required>" +
                "<required : title = \"ok\", count = 2>y</required>");

            Assert.That(model.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
            Assert.That(model.Diagnostics[0].Message, Does.Contain("count"));
            Assert.That(Valid<BlockNode>(model), Is.EqualTo(1));
            var sink = Execute(model);
            Assert.That(sink.ObservedCounts, Is.EqualTo(new[] { 2 }));
            Assert.That(sink.Count, Is.Zero);
            Assert.That(sink.Title, Is.Null);
        }

        [Test]
        public void Analyse_OrdersNamedArgumentsAndKeepsEachCallIndependent()
        {
            var model = Analyse("<wave:play(loop:true,clip:\"demo\")><wave:play(clip:\"next\")>");
            Assert.That(model.Diagnostics, Is.Empty);
            var markers = model.Tree.Root.Children.OfType<SingleMarkerNode>().ToArray();
            var first = model.GetBinding(markers[0]);
            var second = model.GetBinding(markers[1]);
            Assert.That(first.Arguments, Is.EqualTo(new object[] { "demo", true }));
            Assert.That(second.Arguments, Is.EqualTo(new object[] { "next", false }));
            Assert.That(first.Arguments, Is.Not.SameAs(second.Arguments));
            Assert.That(first.Values, Is.Empty);
        }

        [Test]
        public void Registry_ExposesDistinctIntegerAndFloatTypes()
        {
            var integerType = MarkupRegistry.Find("required").FindProperty("count").Value.DataType;
            Assert.That(integerType, Is.EqualTo(MarkupDataType.Int));
            var floatType = MarkupRegistry.Find("wave").FindProperty("speed").Value.DataType;
            Assert.That(floatType, Is.EqualTo(MarkupDataType.Float));
        }

    }
}
