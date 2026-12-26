using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using TextPipeline.Postprocess;
using UnityEngine;
using Mode = TextPipeline.Postprocess.GrammarProbe.Mode;

namespace TextPipeline.Editor.Tests
{
    [Category("Performance")]
    public sealed class GeneratedGrammarProbeTests
    {
        [TestCase("plain", "abcdefghijklmn", 64)]
        [TestCase("valid", "<wave>A</wave>", 64)]
        [TestCase("malformed", "<wave : x = >A", 64)]
        [TestCase("properties", "<wave: x=-3.5, label=\"hi\", ok=true | scope=2>A</wave>", 16)]
        [TestCase("method", "<wave:play(x:1, flag:true)>A", 32)]
        [TestCase("mixed", "Some text here. <wave>A</wave> <other>B</other> <wave:x(1)>C<wave : x = >D", 12)]
        public void AttributeGrammar(string label, string fragment, int count)
        {
            string text = string.Concat(Enumerable.Repeat(fragment, count));
            var reference = SyntaxParser.Parse(text);
            var log = new StringBuilder($"[GrammarProbe] {label} chars={text.Length} candidates={reference.Candidates.Count} errors={reference.Diagnostics.Count}");
            void Record(string name, Action parse)
            {
                var sample = PerformanceSampler.Measure(parse, 12, 5);
                log.Append($" {name}={sample.Nanoseconds / 1000:F2}/{sample.Allocations:F1}");
            }

            Record("Production", () => SyntaxParser.Parse(text));
            foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            {
                if (mode == Mode.Record) continue;
                if (mode == Mode.Closing && !text.Contains("</")) continue;
                if (mode is Mode.Name or Mode.Tail && reference.Candidates.Count == 0) continue;
                var probe = new GrammarProbe(text, mode);
                Check(reference, probe.Parse());
                Record(mode.ToString(), () => probe.Parse());
            }
            Debug.Log(log.ToString());
        }

        [Test]
        public void CheckFallbacks()
        {
            string[] fragments = { "<a>", "</a>", "<x-1_>", "</x-1_>", "<wave  >", "<a|scope=2>",
                "<a:b>", "<a:b(x:true)>", "<a: x=\"a\\\"b\">", "<a:x=>", "<bad.name>", "<A>",
                "<unclosed", "</", "</>", "<a", "&<a&>", "&&", "<", "中\n", "<b>", "</b>", "X" };
            var random = new System.Random(5321);
            for (int i = 0; i < 256; i++)
            {
                string text = string.Concat(Enumerable.Range(0, 8).Select(_ => fragments[random.Next(fragments.Length)]));
                var expected = SyntaxParser.Parse(text);
                Check(expected, new GrammarProbe(text, Mode.Simple).Parse());
            }
        }

        private static void Check(SyntaxTree expected, SyntaxTree actual)
        {
            Assert.AreEqual(expected.Candidates.Select(c => (c.Kind, c.InputSpan, c.Markup, c.Node?.NodeId)),
                actual.Candidates.Select(c => (c.Kind, c.InputSpan, c.Markup, c.Node?.NodeId)));
            Assert.AreEqual(expected.Diagnostics.Select(d => (d.Kind, d.StartIndex, d.EndIndex, d.Message)),
                actual.Diagnostics.Select(d => (d.Kind, d.StartIndex, d.EndIndex, d.Message)));
            Assert.AreEqual(expected.Nodes.Count, actual.Nodes.Count);
            foreach (var a in expected.Nodes)
            {
                var b = actual.Nodes[a.NodeId];
                Assert.AreEqual((a.GetType(), a.InputSpan, a.Parent?.NodeId),
                    (b.GetType(), b.InputSpan, b.Parent?.NodeId));
                if (a is BlockNode block && b is BlockNode other)
                {
                    Assert.AreEqual((block.Markup, block.ScopeText, block.OpeningSpan, block.ClosingSpan),
                        (other.Markup, other.ScopeText, other.OpeningSpan, other.ClosingSpan));
                    Assert.AreEqual(block.Properties, other.Properties);
                    Assert.AreEqual(block.Children.Select(child => child.NodeId), other.Children.Select(child => child.NodeId));
                }
                if (a is SingleMarkerNode m && b is SingleMarkerNode n)
                {
                    Assert.AreEqual((m.Markup, m.MethodName, m.ScopeText, m.Parameters.IsSingleValue, m.Parameters.SingleValue),
                        (n.Markup, n.MethodName, n.ScopeText, n.Parameters.IsSingleValue, n.Parameters.SingleValue));
                    Assert.AreEqual(m.Parameters.NamedValues, n.Parameters.NamedValues);
                }
            }
        }
    }
}
