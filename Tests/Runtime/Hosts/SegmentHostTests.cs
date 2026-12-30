using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TextPipeline.Postprocess;
using UnityEngine;
using UnityEngine.TestTools;

namespace TextPipeline.Runtime.Tests
{
    public sealed class SegmentHostTests : TextUpdateFixture
    {
        [Markup("hostprobe")]
        public sealed class Probe : ITextSink
        {
            public static readonly List<Probe> Instances = new();
            public static readonly List<ExecutionMode> Ticks = new();
            public static Action OnTick;
            public int Calls;
            public int Marks;
            public int Disposals;
            public InterruptReason? LastInterrupt;

            public Probe() => Instances.Add(this);

            public void Execute(TextSegment segment, ExecutionContext context)
            {
                ++Calls;
                OnTick?.Invoke();
                Ticks.Add(context.Mode);
                if (context.Mode == ExecutionMode.Disappearance && Calls == 2)
                    context.TryComplete(segment);
            }

            [MarkupMethod("mark")]
            public void Mark() => ++Marks;

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                segment.TryInvoke();
                context.TryComplete(segment);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
                => LastInterrupt = reason;

            public void Dispose() => ++Disposals;
        }

        [SetUp]
        public void ClearProbes()
        {
            Probe.Instances.Clear();
            Probe.Ticks.Clear();
            Probe.OnTick = null;
        }

        [UnityTest]
        public IEnumerator AttachedHost_DrivesAndRetiresSegments() => Drive(false);

        [UnityTest]
        public IEnumerator InheritedHost_DrivesAndRetiresSegments() => Drive(true);

        private IEnumerator Drive(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;
            const string input = "<hostprobe | scope=3>A<hostprobe:mark | scope=3></hostprobe>" +
                                 "<hostprobe | mode=appearance>B</hostprobe>";
            if (inherited) host.textMesh.text = input;
            else host.SetOriginalText(input);
            Assert.AreEqual("AB", host.textMesh.text);
            CollectionAssert.AreEqual(new[] { ExecutionMode.Persistence, ExecutionMode.Appearance }, Probe.Ticks);
            Assert.AreEqual(2, Probe.Instances.Count);
            var initial = Probe.Instances[0];
            var appearance = Probe.Instances[1];
            Assert.AreEqual(1, initial.Marks);
            Assert.IsTrue(host.Redraw());
            Assert.AreEqual(1, initial.Calls);
            yield return null;
            yield return null;
            Assert.Greater(initial.Calls, 1);
            Assert.AreEqual(1, initial.Marks);
            host.SkipEffects();
            Assert.AreEqual(InterruptReason.Skip, appearance.LastInterrupt);
            Assert.IsNull(initial.LastInterrupt);
            int persistentCalls = initial.Calls;
            int appearanceCalls = appearance.Calls;
            yield return null;
            Assert.Greater(initial.Calls, persistentCalls);
            Assert.AreEqual(appearanceCalls, appearance.Calls);
            host.Refresh();
            Assert.AreEqual(1, initial.Disposals);
            Assert.AreEqual(4, Probe.Instances.Count);
            var refreshed = Probe.Instances[2];
            host.SetOriginalText("plain", false, false);
            Assert.AreEqual("plain", host.textMesh.text);
            Assert.AreEqual(InterruptReason.Replace, refreshed.LastInterrupt);
            Assert.AreEqual(1, refreshed.Disposals);
            Assert.IsFalse(host.Redraw());
            host.SetOriginalText("<hostprobe>X</hostprobe>");
            var active = Probe.Instances[4];
            ((Behaviour)host).enabled = false;
            Assert.AreEqual(InterruptReason.Disable, active.LastInterrupt);
            Assert.AreEqual(1, active.Disposals);
            yield return null;
            Assert.AreEqual(1, active.Calls);
        }

        [UnityTest]
        public IEnumerator AttachedHost_DefersWritesDuringExit() => Exit(false);

        [UnityTest]
        public IEnumerator InheritedHost_DefersWritesDuringExit() => Exit(true);

        private IEnumerator Exit(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;
            const string input = "<hostprobe | mode=disappearance>old</hostprobe>";
            host.SetOriginalText(input);
            Assert.AreEqual("old", host.textMesh.text);
            Assert.AreEqual(1, Probe.Instances.Count);
            var exit = Probe.Instances[0];
            Assert.AreEqual(0, exit.Calls);
            if (inherited) host.textMesh.text = "new";
            else host.SetOriginalText("new");
            Assert.AreEqual("new", host.OriginalText);
            Assert.AreEqual("old", host.textMesh.text);
            for (int i = 0; i < 6 && host.textMesh.text != "new"; ++i) yield return null;
            Assert.AreEqual(2, exit.Calls);
            Assert.AreEqual(1, exit.Disposals);
            Assert.AreEqual("new", host.textMesh.text);
            host.SetOriginalText(input);
            var superseded = Probe.Instances[1];
            host.SetOriginalText("<hostprobe>obsolete</hostprobe>");
            host.SetOriginalText(string.Empty);
            yield return null;
            Assert.AreEqual(2, Probe.Instances.Count);
            Assert.AreEqual(1, superseded.Disposals);
            Assert.AreEqual(string.Empty, host.textMesh.text);
        }

        [UnityTest]
        public IEnumerator ReentrantSetter_RetiresOldFrameAndAppliesOnlyLatestInput()
        {
            var host = CreateHost(true);
            yield return null;
            Probe.OnTick = () =>
            {
                Probe.OnTick = null;
                host.SetOriginalText("<hostprobe>obsolete</hostprobe>");
                host.SetOriginalText("<hostprobe>latest</hostprobe>");
            };
            host.SetOriginalText("<hostprobe>first</hostprobe><hostprobe>old</hostprobe>");
            var first = Probe.Instances[0];
            Assert.AreEqual(1, first.Calls);
            Assert.AreEqual(1, first.Disposals);
            yield return null;
            yield return null;
            Assert.AreEqual("latest", host.textMesh.text);
            Assert.AreEqual(2, Probe.Instances.Count);
            Assert.AreEqual(1, first.Calls);
        }

        [Test]
        public void MultipleSinkTypes_ShareOneLayoutWithoutPrioritySettings()
        {
            var host = CreateHost(true);
            LiftSink.Calls = 0;
            host.SetOriginalText("<lift>A</lift><hostprobe>B</hostprobe>");
            Assert.AreEqual("AB", host.textMesh.text);
            Assert.AreEqual(1, LiftSink.Calls);
            Assert.AreEqual(1, Probe.Ticks.Count);
        }
    }
}
