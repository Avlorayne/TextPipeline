using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using TextPipeline.Postprocess;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    public sealed class ExecutionPlanBuilderTests
    {
        private const ExecutionMode Mode = ExecutionMode.Persistence;

        private abstract class Probe : ITextSink
        {
            public int Disposals;
            public void Dispose() => ++Disposals;
            public void Execute(TextSegment segment, ExecutionContext context) => context.TryComplete(segment);
            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                segment.TryInvoke();
                context.TryComplete(segment);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason) { }
        }

        [Markup("routewave"), Markup("routealias")]
        [Markup("routeappear", defaultMode: ExecutionMode.Appearance)]
        [Markup("routeexit", defaultMode: ExecutionMode.Disappearance)]
        private sealed class Wave : Probe
        {
            [MarkupProperty("speed", MarkupDataType.Int)]
            public int Speed { get; set; } = 4;

            public readonly List<int> Marks = new();

            [MarkupMethod("mark")]
            public void Mark([MarkupParam("value", MarkupDataType.Int)] int value) => Marks.Add(value);
        }

        [Markup("routeshake")]
        private sealed class Shake : Probe { }

        [OneTimeSetUp]
        public void Register() =>
            MarkupRegistry.RegisterMarkups(new[] { typeof(ExecutionPlanBuilderTests).Assembly });

        private static ExecutionPlan Build(string text) => ExecutionPlanBuilder.Build(Bind(text));

        private static string Content(TextSegment segment)
        {
            var chars = new StringBuilder();
            foreach (ref var character in segment) chars.Append(character.character);
            return chars.ToString();
        }

        private static string Describe(IExecutionUnit unit) => unit.Sink.GetType().Name + Content((TextSegment)unit);

        [Test]
        public void OppositeNesting_PreservesPerCharacterEffectOrder_WithoutRegroupingBySink()
        {
            using var plan = Build("<routewave><routeshake>A</routeshake></routewave>" +
                                   "<routeshake><routewave>B</routewave></routeshake>");
            var units = plan[Mode];
            CollectionAssert.AreEqual(new[] { "WaveA", "ShakeB", "ShakeA", "WaveB" }, units.Select(Describe));
            Assert.That(units[0].Sink, Is.SameAs(units[3].Sink));
            Assert.That(units[1].Sink, Is.SameAs(units[2].Sink));
            Assert.That(((TextSegment)units[0]).TextInfo, Is.SameAs(plan.TextInfo));
            Assert.That(plan[ExecutionMode.Appearance], Is.Empty);
        }

        [Test]
        public void DifferentScope_ShadowsOuterReceiver_WhileOtherTypesStillReceiveTheBody()
        {
            using var plan = Build("<routewave : speed = 2 | scope = 1>A<routeshake>B" +
                                   "<routewave | scope = 2>C</routewave>D</routeshake>E</routewave>");
            var segments = plan[Mode].Cast<TextSegment>().ToArray();
            CollectionAssert.AreEqual(new[]
            {
                "WaveA", "WaveB", "WaveD", "WaveE", "ShakeB", "ShakeC", "ShakeD", "WaveC"
            }, segments.Select(Describe));
            Assert.That(segments[7].Sink, Is.Not.SameAs(segments[0].Sink));
            Assert.That(segments[7].Config["speed"], Is.EqualTo(4));
            Assert.That(segments[2].Config["speed"], Is.EqualTo(2));
            Assert.That(segments[2].CharacterIndex, Is.EqualTo(3));
            Assert.That(segments[7].SourceOrder, Is.LessThan(segments[2].SourceOrder));
        }

        [Test]
        public void Alias_InheritsNearestMatchingKeyAcrossScopes_AndRestoresOnExit()
        {
            using var plan = Build("<routewave : speed = 2>A<routealias | scope = 1>B" +
                                   "<routealias>C<routewave : speed = 5>D</routewave>E</routealias>" +
                                   "F</routealias>G</routewave><routealias>H</routealias>");
            var source = plan[Mode].Cast<TextSegment>().OrderBy(s => s.SourceOrder).ToArray();
            CollectionAssert.AreEqual(new[] { "A", "B", "C", "D", "E", "F", "G", "H" }, source.Select(Content));
            CollectionAssert.AreEqual(new[] { 2, 4, 2, 5, 2, 4, 2, 4 }, source.Select(s => s.Config["speed"]));
            Assert.That(source[2].Sink, Is.SameAs(source[0].Sink));
            Assert.That(source[7].Sink, Is.SameAs(source[0].Sink));
            Assert.That(source[5].Sink, Is.SameAs(source[1].Sink));
            Assert.That(((Wave)source[0].Sink).Speed, Is.EqualTo(4));
        }

        [Test]
        public void InvalidAndUnknownBlocks_KeepValidDescendantsAndRetainedTextExactlyOnce()
        {
            using var plan = Build("<routewave><unknown>A<routewave : speed = true>B" +
                                   "<routeshake>C</routeshake></routewave>D</unknown></routewave>");
            var segments = plan[Mode].Cast<TextSegment>().ToArray();
            var wave = segments.Where(s => s.Sink is Wave).OrderBy(s => s.SourceOrder);
            Assert.That(string.Concat(wave.Select(Content)), Is.EqualTo("<unknown>ABCD</unknown>"));
            Assert.That(Content(segments.Single(s => s.Sink is Shake)), Is.EqualTo("C"));
        }

        [Test]
        public void MethodOnly_UsesAnchorInputOrderAndBoundArguments_WithoutRunningDuringBuild()
        {
            using var plan = Build("A<routewave:mark(3)><routealias:mark(7)>");
            var methods = plan[Mode].Cast<MethodSegment>().ToArray();
            Assert.That(methods.Length, Is.EqualTo(2));
            Assert.That(methods[0].CharacterIndex, Is.EqualTo(1));
            Assert.That(methods[1].CharacterIndex, Is.EqualTo(1));
            Assert.That(methods[1].SourceOrder, Is.GreaterThan(methods[0].SourceOrder));
            Assert.That(methods[0].Sink, Is.SameAs(methods[1].Sink));
            var wave = (Wave)methods[0].Sink;
            Assert.That(wave.Marks, Is.Empty);
            var stage = new ExecutionStage(Mode, methods);
            stage.Tick(1f);
            stage.Tick(1f);
            CollectionAssert.AreEqual(new[] { 3, 7 }, wave.Marks);
        }

        [Test]
        public void MethodInsideBlock_HasSourceOrderIndependentOfFrameOrder()
        {
            using var plan = Build("<routewave>A<routewave:mark(5)>B</routewave>");
            var units = plan[Mode];
            CollectionAssert.AreEqual(new[] { 0, 2, 1 }, units.Select(s => s.SourceOrder));
            Assert.That(units[2], Is.TypeOf<MethodSegment>());
            Assert.That(units[2].Sink, Is.SameAs(units[0].Sink));
            Assert.That(units[2].CharacterIndex, Is.EqualTo(1));
        }

        [Test]
        public void Truncation_PrunesCutoffMethodsAndInvisibleSinks_AndClipsText()
        {
            var full = Bind("<routewave>A<routewave:mark(3)><routeshake>BC</routeshake></routewave>");
            var partial = new BoundDocument(full.Model, CreateTextInfo("A"), 1);
            var created = new List<Type>();
            using var plan = ExecutionPlanBuilder.Build(partial, type =>
            {
                created.Add(type);
                return new Wave();
            });
            CollectionAssert.AreEqual(new[] { typeof(Wave) }, created);
            Assert.That(Describe(plan[Mode].Single()), Is.EqualTo("WaveA"));

            var longRange = Bind("<routewave>ABC</routewave>");
            using var clipped = ExecutionPlanBuilder.Build(
                new BoundDocument(longRange.Model, CreateTextInfo("AB"), 2));
            Assert.That(Describe(clipped[Mode].Single()), Is.EqualTo("WaveAB"));
        }

        [Test]
        public void ModesAndRepeatedBuilds_IsolateInstancesAndDefaults()
        {
            var document = Bind("<routewave : speed = 9>A</routewave>" +
                                "<routealias | mode = appearance>B</routealias>");
            using var plan = ExecutionPlanBuilder.Build(document);
            using var other = ExecutionPlanBuilder.Build(document);
            var a = (TextSegment)plan[Mode].Single();
            var b = (TextSegment)plan[ExecutionMode.Appearance].Single();
            Assert.That(a.Sink, Is.Not.SameAs(b.Sink));
            Assert.That(a.Sink, Is.Not.SameAs(other[Mode].Single().Sink));
            Assert.That(a.Config["speed"], Is.EqualTo(9));
            Assert.That(b.Config["speed"], Is.EqualTo(4));
        }

        [Test]
        public void Options_BindBothOrdersAndRouteSameTypeIndependentlyAcrossModes()
        {
            using var plan = Build("<routewave | mode=appearance | scope=2>A" +
                                   "<routealias | scope=2>B</routealias>C</routewave>" +
                                   "<routewave:mark(7) | scope=2 | mode=appearance>");
            var appearance = plan[ExecutionMode.Appearance];
            var persistent = (TextSegment)plan[Mode].Single();
            Assert.AreEqual("ABC", string.Concat(appearance.OfType<TextSegment>().Select(Content)));
            Assert.AreEqual("B", Content(persistent));
            Assert.That(persistent.Sink, Is.Not.SameAs(appearance[0].Sink));
            Assert.That(appearance.Last(), Is.TypeOf<MethodSegment>());
            Assert.That(appearance.Last().Sink, Is.SameAs(appearance[0].Sink));
        }

        [Test]
        public void DefaultModes_RouteAliasesAndMethods_AndAllowExplicitOverrides()
        {
            var declaration = MarkupRegistry.Find(typeof(Wave));
            Assert.That(MarkupRegistry.Find("routeappear"), Is.SameAs(declaration));
            Assert.That(MarkupRegistry.Find("routeexit"), Is.SameAs(declaration));
            Assert.That(declaration.GetDefaultMode("routewave"), Is.EqualTo(Mode));

            using var plan = Build("<routeappear>A<routeappear:mark(1)></routeappear>" +
                                   "<routeexit>B<routeexit:mark(2)></routeexit>" +
                                   "<routewave>C<routeappear:mark(3) | mode=persistence></routewave>" +
                                   "<routeexit | mode=appearance>D</routeexit>");
            var appearance = plan[ExecutionMode.Appearance];
            var disappearance = plan[ExecutionMode.Disappearance];
            var persistence = plan[Mode];
            Assert.That(appearance.OfType<TextSegment>().Select(Content), Is.EqualTo(new[] { "A", "D" }));
            Assert.AreEqual("B", Content(disappearance.OfType<TextSegment>().Single()));
            Assert.AreEqual("C", Content(persistence.OfType<TextSegment>().Single()));

            foreach (var units in new[] { appearance, disappearance, persistence })
                Assert.That(units.OfType<MethodSegment>().Single().Sink, Is.SameAs(units.OfType<TextSegment>().First().Sink));
            Assert.That(appearance[0].Sink, Is.Not.SameAs(disappearance[0].Sink));
            Assert.That(persistence[0].Sink, Is.Not.SameAs(appearance[0].Sink));
        }

        [Test]
        public void UnknownMode_DoesNotFallBackToPersistence()
        {
            using var plan = Build("<routewave | mode=Other>A<routeshake>B</routeshake></routewave>");
            Assert.AreEqual("ShakeB", Describe(plan[Mode].Single()));
        }

        [Test]
        public void NoProjectedContent_DoesNotCreateAnInstance()
        {
            using var plan = ExecutionPlanBuilder.Build(Bind("plain<routewave></routewave>"),
                _ => throw new AssertionException("Unexpected allocation."));
            Assert.That(plan[Mode], Is.Empty);
        }

        [Test]
        public void FailureDuringAllocation_ReleasesEarlierInstancesOnce()
        {
            var document = Bind("<routewave>A</routewave><routeshake>B</routeshake>");
            var wave = new Wave();
            Assert.Throws<InvalidOperationException>(() =>
                ExecutionPlanBuilder.Build(document, type =>
                    type == typeof(Wave) ? wave : throw new InvalidOperationException()));
            Assert.That(wave.Disposals, Is.EqualTo(1));
        }
    }
}
