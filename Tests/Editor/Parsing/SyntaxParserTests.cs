using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class SyntaxParserTests
    {
        [Test]
        public void SharedPrefix_DistinguishesPropertyMethodAndScope()
        {
            const string input = "<w-1_ : x = -00.50, y = true | scope = 002>" +
                                 "<w-1_ : x |scope=3><w-1_:x(a:1,b:false)></w-1_ >";
            var tree = SyntaxParser.Parse(input);
            Assert.IsEmpty(tree.Diagnostics);
            var block = (BlockNode)tree.Root.Children.Single();
            Assert.AreEqual("w-1_", block.Markup);
            Assert.AreEqual("002", block.ScopeText);
            Assert.AreEqual(new[] { "x", "y" }, block.Properties.Select(p => p.Name));
            Assert.AreEqual("-00.50", block.Properties[0].Value.Text);
            Assert.AreEqual("-00.50", tree.GetText(block.Properties[0].Value.InputSpan));
            var first = (SingleMarkerNode)block.Children[0];
            Assert.AreEqual("x", first.MethodName);
            Assert.AreEqual("3", first.ScopeText);
            var second = (SingleMarkerNode)block.Children[1];
            Assert.AreEqual(new[] { "a", "b" }, second.Parameters.NamedValues.Select(p => p.Name));
        }

        [TestCase("<wave:x=>", "wave")]
        [TestCase("<wave:x=1.>", "wave")]
        [TestCase("<wave:x=1,>", "wave")]
        [TestCase("<wave:x(1,)>", "wave")]
        [TestCase("<wave|scope=>", "wave")]
        [TestCase("</wave x>", "wave")]
        [TestCase("<wave.foo>", null)]
        [TestCase("</wave.foo>", null)]
        public void SharedPrefix_RecoveryUsesOriginalNameBoundary(string input, string owner)
        {
            var tree = SyntaxParser.Parse(input + "<ok:run>");
            Assert.AreEqual(1, tree.Diagnostics.Count);
            Assert.AreEqual(2, tree.Candidates.Count);
            Assert.AreEqual(CandidateKind.Invalid, tree.Candidates[0].Kind);
            Assert.AreEqual(owner, tree.Candidates[0].Markup);
            Assert.AreEqual(input, tree.GetText(tree.Candidates[0].InputSpan));
            Assert.AreEqual(CandidateKind.Single, tree.Candidates[1].Kind);
        }

        [Test]
        public void Parse_PreservesInputCoordinatesValuesAndUnnamedParameters()
        {
            const string input = "A\n<wave : speed = 1.25, label = \"Captain \\\"Nova\\\"\" | scope = 02>B<wave:pause(0.5)>C</wave>D";
            var tree = SyntaxParser.Parse(input);
            var wave = (BlockNode)tree.Root.Children[1];
            var marker = (SingleMarkerNode)wave.Children[1];
            Assert.That(tree.Diagnostics, Is.Empty);
            Assert.That(tree.Root.Children.Count, Is.EqualTo(3));
            Assert.That(tree.Nodes.Select(node => node.NodeId), Is.EqualTo(Enumerable.Range(0, 7)));
            Assert.That(tree.GetText(tree.Root.InputSpan), Is.EqualTo(input));
            Assert.That(tree.GetText(tree.Root.Children[0].InputSpan), Is.EqualTo("A\n"));
            Assert.That(tree.GetText(wave.InputSpan), Is.EqualTo("B<wave:pause(0.5)>C"));
            Assert.That(tree.GetText(wave.ClosingSpan.Value), Is.EqualTo("</wave>"));
            Assert.That(wave.ScopeText, Is.EqualTo("02"));
            Assert.That(wave.Properties[0].Value.Kind, Is.EqualTo(ValueKind.Number));
            Assert.That(tree.GetText(wave.Properties[0].Value.InputSpan), Is.EqualTo("1.25"));
            Assert.That(wave.Properties[1].Value.Text, Is.EqualTo("Captain \"Nova\""));
            Assert.That(tree.GetText(wave.Properties[1].Value.InputSpan), Is.EqualTo("\"Captain \\\"Nova\\\"\""));
            Assert.That(marker.Parent, Is.SameAs(wave));
            Assert.That(marker.ScopeText, Is.Null);
            Assert.That(marker.MethodName, Is.EqualTo("pause"));
            Assert.That(marker.Parameters.IsSingleValue, Is.True);
            Assert.That(marker.Parameters.NamedValues, Is.Empty);
            Assert.That(tree.GetText(marker.Parameters.SingleValue.InputSpan), Is.EqualTo("0.5"));
            Assert.That(tree.Candidates.Select(c => c.Node), Is.EqualTo(new Node[] { wave, marker, wave }));
            Assert.Throws<System.NotSupportedException>(() => ((IList<Node>)wave.Children).Clear());
            Assert.Throws<System.NotSupportedException>(() => ((IList<NamedValue>)wave.Properties).Clear());
        }

        [Test]
        public void Parse_ClosesUnfinishedBlocksAtEndOfInput()
        {
            var tree = SyntaxParser.Parse("<wave><wave>text</wave>");
            var outer = (BlockNode)tree.Root.Children.Single();
            var inner = (BlockNode)outer.Children.Single();
            Assert.That(outer.ClosingSpan, Is.Null);
            Assert.That(outer.InputSpan.EndIndex, Is.EqualTo(tree.Input.Length));
            Assert.That(tree.GetText(inner.InputSpan), Is.EqualTo("text"));
            Assert.That(tree.Candidates, Has.Count.EqualTo(3));
            Assert.That(tree.Diagnostics, Is.Empty);
        }

        [Test]
        public void Parse_ImplicitlyClosesNestedBlocksAndRecordsOrphanEndTags()
        {
            var tree = SyntaxParser.Parse("<wave><echo>text</wave></wave>");
            var outer = (BlockNode)tree.Root.Children.Single();
            var inner = (BlockNode)outer.Children.Single();
            Assert.That(inner.ClosingSpan, Is.Null);
            Assert.That(inner.InputSpan.EndIndex, Is.EqualTo(outer.InputSpan.EndIndex));
            Assert.That(tree.Candidates.Last().Node, Is.Null);
            Assert.That(tree.Diagnostics.Single().Message, Does.Contain("孤立"));
        }

        [Test]
        public void Parse_UsesQuotedRecoveryBoundaryAndLeavesNonTagsAsContent()
        {
            var tree = SyntaxParser.Parse("x<Wave : label = \"a \\\" > b\">y<  z>&<&&>");
            Assert.That(tree.Root.Children, Has.Count.EqualTo(2));
            Assert.That(tree.GetText(tree.Root.Children[1].InputSpan), Is.EqualTo("y<  z>&<&&>"));
            Assert.That(tree.Diagnostics, Has.Count.EqualTo(3));
            Assert.That(tree.Diagnostics[0].Kind, Is.EqualTo(MarkupParseErrorKind.Lexical));
            Assert.That(tree.Candidates.Single().Kind, Is.EqualTo(CandidateKind.Invalid));
        }

        [TestCase("", 0)]
        [TestCase("</", 1)]
        [TestCase("<wave:pause()><wave:pause(><wave:", 3)]
        [TestCase("<wave : label = \"unfinished > <wave>", 1)]
        public void Parse_RecoveryAdvancesToEnd(string input, int candidates)
        {
            var tree = SyntaxParser.Parse(input);
            Assert.That(tree.Candidates.Count, Is.EqualTo(candidates));
            Assert.That(tree.Root.InputSpan.Length, Is.EqualTo(input.Length));
            Assert.That(tree.Root.Children, Is.Empty);
        }
    }
}
