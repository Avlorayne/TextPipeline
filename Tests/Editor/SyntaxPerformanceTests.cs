using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    [Category("Performance")]
    public sealed class SyntaxPerformanceTests
    {
        private const string Plain = "abcdefghijklmn";
        private const string Valid = "<wave>A</wave>";
        private const string Malformed = "<wave : x = >A";
        private object _box;

        [Markup("bulk")]
        public sealed class PropertySink : TextSink
        {
            [MarkupProperty("p0", MarkupDataType.Float)] public float P0 { get; set; }
            [MarkupProperty("p1", MarkupDataType.Float)] public float P1 { get; set; }
            [MarkupProperty("p2", MarkupDataType.Float)] public float P2 { get; set; }
            [MarkupProperty("p3", MarkupDataType.Float)] public float P3 { get; set; }
            [MarkupProperty("p4", MarkupDataType.Float)] public float P4 { get; set; }
            [MarkupProperty("p5", MarkupDataType.Float)] public float P5 { get; set; }
            [MarkupProperty("p6", MarkupDataType.Float)] public float P6 { get; set; }
            [MarkupProperty("p7", MarkupDataType.Float)] public float P7 { get; set; }
            [MarkupProperty("p8", MarkupDataType.Float)] public float P8 { get; set; }
            [MarkupProperty("p9", MarkupDataType.Float)] public float P9 { get; set; }
            [MarkupProperty("p10", MarkupDataType.Float)] public float P10 { get; set; }
            [MarkupProperty("p11", MarkupDataType.Float)] public float P11 { get; set; }
            [MarkupProperty("p12", MarkupDataType.Float)] public float P12 { get; set; }
            [MarkupProperty("p13", MarkupDataType.Float)] public float P13 { get; set; }
            [MarkupProperty("p14", MarkupDataType.Float)] public float P14 { get; set; }
            [MarkupProperty("p15", MarkupDataType.Float)] public float P15 { get; set; }
        }

        [OneTimeSetUp]
        public void Prepare()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(PropertySink).Assembly });
            var probe = PerformanceSampler.Measure(() => _box = 0.75f, 100, 10);
            Assert.That(_box, Is.EqualTo(0.75f));
            if (!double.IsNaN(probe.Bytes)) Assert.That(probe.Bytes, Is.Positive);
            Assert.That(probe.Allocations, Is.Positive);
        }

        [TestCase(Plain, Plain, 0, 0, "plain")]
        [TestCase(Valid, "A", 0, 1, "valid")]
        [TestCase(Malformed, "A", 64, 0, "malformed")]
        public void Baseline(string fragment, string retained, int errors, int sinks, string label)
        {
            MeasureText(label, Repeat(fragment, 64), Repeat(retained, 64), errors, sinks, 20);
        }

        [TestCase(64)]
        [TestCase(256)]
        [TestCase(1024)]
        [TestCase(4096)]
        [TestCase(16384)]
        public void PlainTextLength(int length)
        {
            var text = new string('a', length);
            MeasureText($"length-{length}", text, text, 0, 0);
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(50)]
        [TestCase(90)]
        public void TagDensity(int percent)
        {
            // Vary the fraction of equal-width slots occupied by a block, keeping input length fixed.
            var tagged = percent / 10;
            var input = Repeat(Repeat(Valid, tagged) + Repeat(Plain, 10 - tagged), 7);
            var expected = Repeat(new string('A', tagged) + Repeat(Plain, 10 - tagged), 7);
            MeasureText($"density-{percent}", input, expected, 0, tagged == 0 ? 0 : 1);
        }

        [TestCase(1)]
        [TestCase(8)]
        [TestCase(32)]
        [TestCase(128)]
        public void NestedBlocks(int depth)
        {
            MeasureText($"depth-{depth}", Repeat("<wave>", depth) + "A" + Repeat("</wave>", depth), "A", 0, 1);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(4)]
        [TestCase(16)]
        public void TypedProperties(int count)
        {
            var values = Enumerable.Range(0, count).Select(i => $"p{i}=1.25");
            var attributes = count == 0 ? "" : " : " + string.Join(", ", values);
            MeasureText($"properties-{count}", Repeat($"<bulk{attributes}>A</bulk>", 8), "AAAAAAAA", 0, 1);
        }

        [TestCase("<other>A</other>", "<other>A</other>", 0, 0, "unknown")]
        [TestCase("<other><wave>A</wave></other>", "<other>A</other>", 0, 1, "mixed")]
        [TestCase("<wave : speed=true>A</wave>", "A", 32, 0, "invalid-type")]
        [TestCase("<wave:pause(true)>A", "A", 32, 0, "invalid-argument")]
        [TestCase("<wave>A", "A", 0, 1, "unclosed")]
        public void OwnershipAndRecovery(string fragment, string retained, int errors, int sinks, string label)
        {
            MeasureText(label, Repeat(fragment, 32), Repeat(retained, 32), errors, sinks);
        }

        [Test]
        public void RichTextAndSpriteMapping()
        {
            const string source = "<b><wave>A<sprite=3>B</wave></b>";
            const string expected = "<b>A<sprite=3>B</b>";
            // Synthetic TMP streams after consuming <b> and replacing the sprite tag with one character.
            var first = SpriteLayout("<wave>A\uE003B</wave>", 7);
            var second = SpriteLayout("A\uE003B", 1);
            Measure("rich-sprite", source, first, expected, second, 0, 1, 100);
        }

        private static TMP_TextInfo SpriteLayout(string stream, int sprite)
        {
            var info = CreateTextInfo(stream);
            for (var i = 0; i < info.characterCount; i++)
                info.characterInfo[i].index += 3 + (i > sprite ? "<sprite=3>".Length - 1 : 0);
            info.characterInfo[sprite].elementType = TMP_TextElementType.Sprite;
            info.characterInfo[sprite].spriteIndex = 3;
            info.characterInfo[sprite].stringLength = "<sprite=3>".Length;
            return info;
        }

        private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        private static void MeasureText(string label, string input, string expected, int errors, int sinks,
            int iterations = 8)
        {
            Measure(label, input, CreateTextInfo(input), expected, CreateTextInfo(expected), errors, sinks, iterations);
        }

        private static void Measure(string label, string source, TMP_TextInfo first, string expected,
            TMP_TextInfo second, int errors, int sinks, int iterations)
        {
            var stream = GetText(first);
            var tree = SyntaxParser.Parse(stream);
            var plan = TextInfoMarkupParser.Analyse(source, first);
            Assert.That(plan.FormalisedText, Is.EqualTo(expected));
            Assert.That(plan.Model.GetText(), Is.EqualTo(GetText(second)));
            Assert.That(plan.Model.Diagnostics.Count, Is.EqualTo(errors));
            var document = plan.Bind(second);
            using (var built = ExecutionPlanBuilder.Build(document))
                Assert.That(built[ExecutionMode.Persistence].Select(unit => unit.Sink).Distinct().Count(), Is.EqualTo(sinks));

            var log = new StringBuilder($"[SyntaxPerf] {label} input={stream.Length} kept={second.characterCount}");
            void Record(string stage, Action operation, int count)
            {
                var result = PerformanceSampler.Measure(operation, count, warmup: 5);
                log.AppendLine().Append(stage).Append("  ").Append(result);
            }

            Record("Parse", () => SyntaxParser.Parse(stream), iterations);
            Record("Semantic", () => SemanticAnalyzer.Analyse(tree), iterations);
            Record("Analyse", () => TextInfoMarkupParser.Analyse(source, first), iterations);
            Record("Bind", () => plan.Bind(second), Math.Max(100, iterations));
            Record("Build", () => ExecutionPlanBuilder.Build(document).Dispose(), Math.Max(50, iterations));
            Debug.Log(log.ToString());
        }
    }
}
