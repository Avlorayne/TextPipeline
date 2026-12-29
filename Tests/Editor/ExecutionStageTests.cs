using System;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class ExecutionStageTests
    {
        private sealed class Probe : ITextSink
        {
            public Action<IExecutionUnit, ExecutionContext> OnExecute;
            public Action<IExecutionUnit, InterruptReason> OnInterrupt;
            public int Disposals;
            public bool FailDisposal;

            public void Execute(TextSegment segment, ExecutionContext context) => OnExecute(segment, context);
            public void Execute(MethodSegment segment, ExecutionContext context) => OnExecute(segment, context);

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason) =>
                OnInterrupt(unit, reason);

            public void Dispose()
            {
                ++Disposals;
                if (FailDisposal) throw new InvalidOperationException();
            }
        }

        private static TMP_TextInfo Layout() => new()
        {
            characterCount = 3,
            characterInfo = new TMP_CharacterInfo[3],
            meshInfo = new[]
            {
                new TMP_MeshInfo { colors32 = new Color32[4] },
                new TMP_MeshInfo { colors32 = new Color32[8] }
            }
        };

        [Test]
        public void SharedSink_SeesOneClockPerTick_AndCompletesEachUnitIndependently()
        {
            var sink = new Probe();
            var layout = Layout();
            var first = new TextSegment(sink, 0, new(), new TextInfoRange(layout, 0, 1));
            var second = new TextSegment(sink, 1, new(), new TextInfoRange(layout, 2, 3));
            var foreign = new MethodSegment(sink, 0, 2, () => { });
            var stage = new ExecutionStage(ExecutionMode.Appearance, new[] { first, second });
            var calls = new List<(int, int, float, float)>();
            sink.OnExecute = (unit, context) =>
            {
                Assert.That(context, Is.SameAs(stage.Context));
                Assert.That(context.Mode, Is.EqualTo(ExecutionMode.Appearance));
                calls.Add((unit.SourceOrder, context.Iteration, context.ElapsedTime, context.DeltaTime));
                Assert.That(context.TryComplete(foreign), Is.False);
                if (unit == first || context.Iteration == 2)
                {
                    Assert.That(context.TryComplete(unit), Is.True);
                    Assert.That(context.TryComplete(unit), Is.False);
                }
            };

            stage.Tick(0.25f);
            Assert.That(stage.IsFinished, Is.False);
            stage.Tick(0.5f);
            stage.Tick(2f);
            Assert.That(stage.Context.IsCompleted, Is.True);
            Assert.That(stage.Context.Iteration, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { first, second }, stage.Context.CompletedSegments);
            CollectionAssert.AreEqual(new[]
            {
                (0, 1, 0.25f, 0.25f), (1, 1, 0.25f, 0.25f), (1, 2, 0.75f, 0.5f)
            }, calls);
        }

        [Test]
        public void TextSegment_WritesThroughToSelectedCharacterAndMaterial_WithFixedConfig()
        {
            var layout = Layout();
            layout.characterInfo[1].isVisible = true;
            layout.characterInfo[1].materialReferenceIndex = 1;
            layout.characterInfo[1].vertexIndex = 4;
            var config = new Dictionary<string, object> { ["speed"] = 2 };
            var segment = new TextSegment(new Probe(), 3, config, new TextInfoRange(layout, 1, 2));
            config["speed"] = 5;

            int visited = 0;
            foreach (ref var character in segment)
            {
                ++visited;
                character.character = 'X';
                if (!character.isVisible) continue;
                ref var mesh = ref segment.TextInfo.meshInfo[character.materialReferenceIndex];
                for (int i = 0; i < 4; ++i)
                    mesh.colors32[character.vertexIndex + i].a = 128;
            }

            Assert.That(segment.Config["speed"], Is.EqualTo(2));
            Assert.That(visited, Is.EqualTo(1));
            Assert.That(segment.CharacterIndex, Is.EqualTo(1));
            Assert.That(layout.characterInfo[1].character, Is.EqualTo('X'));
            Assert.That(layout.meshInfo[0].colors32[0].a, Is.Zero);
            Assert.That(layout.meshInfo[1].colors32[3].a, Is.Zero);
            Assert.That(layout.meshInfo[1].colors32[4].a, Is.EqualTo(128));
            Assert.That(layout.meshInfo[1].colors32[7].a, Is.EqualTo(128));
        }

        [Test]
        public void Method_CanWaitBeforeAndAfterInvocation_WithoutReplaying()
        {
            var sink = new Probe();
            int calls = 0;
            MethodSegment method = null;
            method = new MethodSegment(sink, 2, 5, () =>
            {
                ++calls;
                Assert.That(method.TryInvoke(), Is.False);
            });
            var stage = new ExecutionStage(ExecutionMode.Persistence, new[] { method });
            sink.OnExecute = (unit, context) =>
            {
                if (context.Iteration < 2) return;
                method.TryInvoke();
                if (context.Iteration == 3) context.TryComplete(unit);
            };

            stage.Tick(1f);
            Assert.That(method.HasInvoked, Is.False);
            stage.Tick(1f);
            Assert.That(stage.IsFinished, Is.False);
            stage.Tick(1f);
            Assert.That(stage.IsFinished, Is.True);
            Assert.That(calls, Is.EqualTo(1));
        }

        [TestCase(InterruptReason.Skip)]
        [TestCase(InterruptReason.Replace)]
        [TestCase(InterruptReason.Disable)]
        [TestCase(InterruptReason.Destroy)]
        public void ReentrantInterrupt_StopsTheCurrentTick_AndOnlyNotifiesPendingUnits(InterruptReason reason)
        {
            var sink = new Probe();
            var done = new MethodSegment(sink, 0, 0, () => { });
            var current = new MethodSegment(sink, 0, 1, () => { });
            var last = new MethodSegment(sink, 0, 2, () => { });
            var stage = new ExecutionStage(ExecutionMode.Disappearance, new[] { done, current, last });
            var interrupted = new List<IExecutionUnit>();
            sink.OnExecute = (unit, context) =>
            {
                Assert.That(unit, Is.Not.SameAs(last));
                if (unit == done) context.TryComplete(unit);
                else stage.Interrupt(reason);
            };
            sink.OnInterrupt = (unit, received) =>
            {
                Assert.That(received, Is.EqualTo(reason));
                interrupted.Add(unit);
            };

            stage.Tick(1f);
            stage.Interrupt(reason);
            stage.Tick(1f);
            CollectionAssert.AreEqual(new[] { current, last }, interrupted);
            Assert.That(stage.IsFinished, Is.True);
            Assert.That(stage.Context.IsCompleted, Is.False);
            Assert.That(stage.Context.Iteration, Is.EqualTo(1));
        }

        [Test]
        public void EmptyStage_IsFinishedImmediately_AndDuplicateUnitsAreRejected()
        {
            var empty = new ExecutionStage(ExecutionMode.Appearance, Array.Empty<IExecutionUnit>());
            empty.Tick(1f);
            Assert.That(empty.Context.IsCompleted, Is.True);
            Assert.That(empty.Context.Iteration, Is.Zero);

            var unit = new MethodSegment(new Probe(), 1, 0, () => { });
            Assert.Throws<ArgumentException>(() => new ExecutionStage(ExecutionMode.Appearance, new[] { unit, unit }));
        }

        [Test]
        public void InterruptFailure_StillNotifiesLaterUnits_AndStopsTheStage()
        {
            var sink = new Probe();
            var first = new MethodSegment(sink, 0, 0, () => { });
            var last = new MethodSegment(sink, 1, 1, () => { });
            var stage = new ExecutionStage(ExecutionMode.Appearance, new[] { first, last });
            int notified = 0;
            sink.OnInterrupt = (unit, _) =>
            {
                ++notified;
                if (unit == first) throw new InvalidOperationException();
            };

            var error = Assert.Throws<AggregateException>(() => stage.Interrupt(InterruptReason.Disable));
            Assert.That(error.InnerExceptions.Count, Is.EqualTo(1));
            stage.Interrupt(InterruptReason.Destroy);
            Assert.That(notified, Is.EqualTo(2));
            Assert.That(stage.IsFinished, Is.True);
        }

        [Test]
        public void Container_RejectsSharedFactoryResult_WithoutDisposingTheOriginalOwner()
        {
            var shared = new Probe();
            using (var container = new SinkContainer(_ => shared))
            {
                container.GetOrCreate(typeof(Probe), 1, ExecutionMode.Persistence);
                Assert.Throws<InvalidOperationException>(() =>
                    container.GetOrCreate(typeof(Probe), 2, ExecutionMode.Persistence));
                Assert.That(shared.Disposals, Is.Zero);
            }

            Assert.That(shared.Disposals, Is.EqualTo(1));
        }

        [Test]
        public void Container_IsolatesScopeModeAndDocument_AndDisposesOnceEvenOnFailure()
        {
            var container = new SinkContainer(_ => new Probe());
            using var other = new SinkContainer(_ => new Probe());
            var one = (Probe)container.GetOrCreate(typeof(Probe), 0, ExecutionMode.Appearance);
            var two = (Probe)container.GetOrCreate(typeof(Probe), 1, ExecutionMode.Appearance);
            var three = (Probe)container.GetOrCreate(typeof(Probe), 0, ExecutionMode.Persistence);
            Assert.That(container.GetOrCreate(typeof(Probe), 0, ExecutionMode.Appearance), Is.SameAs(one));
            Assert.That(other.GetOrCreate(typeof(Probe), 0, ExecutionMode.Appearance), Is.Not.SameAs(one));
            Assert.That(two, Is.Not.SameAs(one));
            Assert.That(three, Is.Not.SameAs(one));

            one.FailDisposal = true;
            Assert.Throws<AggregateException>(() => container.Dispose());
            container.Dispose();
            Assert.That(one.Disposals, Is.EqualTo(1));
            Assert.That(two.Disposals, Is.EqualTo(1));
            Assert.That(three.Disposals, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() =>
                container.GetOrCreate(typeof(Probe), 0, ExecutionMode.Appearance));
        }
    }
}
