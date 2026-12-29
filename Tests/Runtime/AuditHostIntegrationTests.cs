using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace TextPipeline.Runtime.Tests
{
    public sealed class AuditHostIntegrationTests : TextUpdateFixture
    {
        [Markup("auditlive")]
        public sealed class LiveProbe : ITextSink
        {
            public static readonly List<LiveProbe> Instances = new();
            public static Action<LiveProbe, ExecutionContext> OnTick;

            public ExecutionMode? LastMode;
            public int Calls;
            public int Disposals;
            public int Interrupts;
            public InterruptReason? LastInterrupt;
            public int CompleteOnIteration;

            public LiveProbe() => Instances.Add(this);

            public void Execute(TextSegment segment, ExecutionContext context)
            {
                ++Calls;
                LastMode = context.Mode;
                OnTick?.Invoke(this, context);
                if (CompleteOnIteration > 0 && context.Iteration >= CompleteOnIteration)
                    context.TryComplete(segment);
            }

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                segment.TryInvoke();
                context.TryComplete(segment);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
            {
                ++Interrupts;
                LastInterrupt = reason;
            }

            public void Dispose() => ++Disposals;
        }

        private readonly List<GameObject> _extraObjects = new();

        [SetUp]
        public void ResetProbes()
        {
            LiveProbe.Instances.Clear();
            LiveProbe.OnTick = null;
        }

        [TearDown]
        public void CleanupExtra()
        {
            foreach (var go in _extraObjects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _extraObjects.Clear();
        }

        private ITextPipeline CreateIndependentHost(bool inherited, string name)
        {
            var canvas = new GameObject(name + "_Canvas", typeof(RectTransform), typeof(Canvas));
            _extraObjects.Add(canvas);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var go = new GameObject(name, typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(canvas.transform, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(680, 1200);

            ITextPipeline host;
            if (inherited)
            {
                var label = go.AddComponent<TextPipelineUGUI>();
                label.processTextOnEnable = false;
                host = label;
            }
            else
            {
                var label = go.AddComponent<TextMeshProUGUI>();
                var pipeline = go.AddComponent<TextPipeline>();
                pipeline.textMesh = label;
                pipeline.processTextOnEnable = false;
                host = pipeline;
            }

            var tmp = host.textMesh;
            tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = 22;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = true;
            go.SetActive(true);
            return host;
        }

        [UnityTest]
        public IEnumerator CrossHostIsolation_InterruptingOrDestroyingOneHostDoesNotAffectOther()
        {
            var attached = CreateIndependentHost(false, "AttachedHost");
            var inherited = CreateIndependentHost(true, "InheritedHost");
            yield return null;

            attached.SetOriginalText("<auditlive | scope=1>A</auditlive>");
            inherited.SetOriginalText("<auditlive | scope=1>B</auditlive>");

            Assert.AreEqual(2, LiveProbe.Instances.Count);
            var attachedSink = LiveProbe.Instances[0];
            var inheritedSink = LiveProbe.Instances[1];
            Assert.AreNotSame(attachedSink, inheritedSink);

            yield return null;
            Assert.Greater(attachedSink.Calls, 1);
            Assert.Greater(inheritedSink.Calls, 1);

            // Destroy attached host; inherited host must keep ticking normally.
            UnityEngine.Object.Destroy(((MonoBehaviour)attached).gameObject);
            yield return null;
            int inheritedCallsBefore = inheritedSink.Calls;
            yield return null;
            yield return null;

            // Unity invokes OnDisable before OnDestroy on active hosts, so active sinks receive Disable before Dispose.
            Assert.AreEqual(1, attachedSink.Interrupts);
            Assert.AreEqual(InterruptReason.Disable, attachedSink.LastInterrupt);
            Assert.AreEqual(1, attachedSink.Disposals);
            Assert.AreEqual(0, inheritedSink.Disposals);
            Assert.IsNull(inheritedSink.LastInterrupt);
            Assert.Greater(inheritedSink.Calls, inheritedCallsBefore);
        }

        [UnityTest]
        public IEnumerator AttachedHost_ReentrantSetter_RetiresOldFrameAndAppliesOnlyLatestInput()
        {
            var host = CreateHost(false);
            yield return null;

            LiveProbe.OnTick = (_, _) =>
            {
                LiveProbe.OnTick = null;
                host.SetOriginalText("<auditlive>obsolete</auditlive>");
                host.SetOriginalText("<auditlive>latest</auditlive>");
            };

            host.SetOriginalText("<auditlive>first</auditlive><auditlive>second</auditlive>");
            var first = LiveProbe.Instances[0];
            Assert.AreEqual(1, first.Calls);
            Assert.AreEqual(1, first.Disposals);

            yield return null;
            yield return null;

            Assert.AreEqual("latest", host.textMesh.text);
            Assert.AreEqual(2, LiveProbe.Instances.Count);
            Assert.AreEqual(1, first.Calls);
        }

        [UnityTest]
        public IEnumerator AttachedHost_DisableDuringPendingExit_CancelsDeferredWrite()
            => StopDuringExit(false, destroy: false);

        [UnityTest]
        public IEnumerator InheritedHost_DisableDuringPendingExit_CancelsDeferredWrite()
            => StopDuringExit(true, destroy: false);

        [UnityTest]
        public IEnumerator AttachedHost_DestroyDuringPendingExit_CancelsDeferredWrite()
            => StopDuringExit(false, destroy: true);

        [UnityTest]
        public IEnumerator InheritedHost_DestroyDuringPendingExit_CancelsDeferredWrite()
            => StopDuringExit(true, destroy: true);

        [UnityTest]
        public IEnumerator Attached_DisabledWrite_PreviewsOnceAndIsReleasedOnDestroy()
        {
            var host = CreateIndependentHost(false, "AttachedPreview");
            yield return null;
            var component = (MonoBehaviour)host;
            component.enabled = false;
            host.SetOriginalText("<auditlive>preview</auditlive>");
            Assert.AreEqual("preview", host.textMesh.text);
            Assert.AreEqual(1, LiveProbe.Instances.Count);
            var preview = LiveProbe.Instances[0];
            Assert.AreEqual(1, preview.Calls);
            yield return null;
            Assert.AreEqual(1, preview.Calls);
            Assert.AreEqual(0, preview.Disposals);

            UnityEngine.Object.Destroy(component.gameObject);
            yield return null;
            Assert.AreEqual(1, preview.Interrupts);
            Assert.AreEqual(InterruptReason.Destroy, preview.LastInterrupt);
            Assert.AreEqual(1, preview.Disposals);
        }

        [UnityTest]
        public IEnumerator Inherited_DisabledWrite_ProcessesOnlyLatestOnEnable()
        {
            var host = CreateIndependentHost(true, "InheritedPending");
            yield return null;
            var component = (MonoBehaviour)host;
            component.enabled = false;
            host.SetOriginalText("<auditlive>first</auditlive>");
            host.SetOriginalText("<auditlive>latest</auditlive>");
            yield return null;
            Assert.AreEqual(0, LiveProbe.Instances.Count);
            Assert.AreEqual("<auditlive>latest</auditlive>", host.OriginalText);

            component.enabled = true;
            yield return null;
            Assert.AreEqual("latest", host.textMesh.text);
            Assert.AreEqual(1, LiveProbe.Instances.Count);
            Assert.GreaterOrEqual(LiveProbe.Instances[0].Calls, 1);
        }

        [UnityTest]
        public IEnumerator Attached_DestroyedHost_RejectsWriteBeforeMutation() => WriteAfterDestroy(false);

        [UnityTest]
        public IEnumerator Inherited_DestroyedHost_RejectsWriteBeforeMutation() => WriteAfterDestroy(true);

        private IEnumerator WriteAfterDestroy(bool inherited)
        {
            var host = CreateIndependentHost(inherited, "DestroyedHost");
            yield return null;
            host.SetOriginalText("before");
            UnityEngine.Object.Destroy(((MonoBehaviour)host).gameObject);
            yield return null;
            Assert.IsTrue((MonoBehaviour)host == null);

            Assert.Throws<ObjectDisposedException>(() => host.SetOriginalText("<auditlive>after</auditlive>"));
            Assert.AreEqual("before", host.OriginalText);
            Assert.AreEqual(0, LiveProbe.Instances.Count);
        }

        private IEnumerator StopDuringExit(bool inherited, bool destroy)
        {
            var host = CreateHost(inherited);
            yield return null;

            host.SetOriginalText("<auditlive | mode=Disappearance>old</auditlive>");
            Assert.AreEqual(1, LiveProbe.Instances.Count);
            var exit = LiveProbe.Instances[0];

            // Request switch; exit never completes on its own.
            host.SetOriginalText("<auditlive>should-not-apply</auditlive>");
            yield return null;
            Assert.AreEqual("old", host.textMesh.text);
            Assert.GreaterOrEqual(exit.Calls, 1);

            var component = (MonoBehaviour)host;
            if (destroy)
                UnityEngine.Object.Destroy(component.gameObject);
            else
                component.enabled = false;

            yield return null;
            yield return null;

            Assert.AreEqual(1, exit.Interrupts);
            Assert.AreEqual(InterruptReason.Disable, exit.LastInterrupt);
            Assert.AreEqual(1, exit.Disposals);
            // The deferred write must never have created a second sink.
            Assert.AreEqual(1, LiveProbe.Instances.Count);
            if (!destroy)
                Assert.AreEqual("old", host.textMesh.text);
        }

        [UnityTest]
        public IEnumerator AttachedHost_ExternalLayoutRebuild_InvalidatesPlanAndRecoversOnRefresh()
            => ExternalRebuild(false);

        [UnityTest]
        public IEnumerator InheritedHost_ExternalLayoutRebuild_InvalidatesPlanAndRecoversOnRefresh()
            => ExternalRebuild(true);

        private IEnumerator ExternalRebuild(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;

            host.SetOriginalText("<auditlive>Hello</auditlive>");
            Assert.AreEqual(1, LiveProbe.Instances.Count);
            var initial = LiveProbe.Instances[0];
            Assert.IsTrue(host.Redraw());

            // Externally rebuild TMP layout (fires OnPreRenderText).
            host.textMesh.fontSize = 30;
            host.textMesh.ForceMeshUpdate();

            Assert.IsFalse(host.Redraw());
            yield return null;
            Assert.AreEqual(InterruptReason.Replace, initial.LastInterrupt);
            Assert.AreEqual(1, initial.Disposals);

            int callsAfterInvalidation = initial.Calls;
            yield return null;
            Assert.AreEqual(callsAfterInvalidation, initial.Calls);

            // Refresh rebinds and starts a fresh sink instance.
            host.Refresh();
            Assert.AreEqual(2, LiveProbe.Instances.Count);
            var refreshed = LiveProbe.Instances[1];
            Assert.IsTrue(host.Redraw());
            yield return null;
            Assert.Greater(refreshed.Calls, 1);
        }

        [UnityTest]
        public IEnumerator AttachedHost_DefaultPersistenceAndExplicitModes_RunInExpectedLifecycle()
            => ModesLifecycle(false);

        [UnityTest]
        public IEnumerator InheritedHost_DefaultPersistenceAndExplicitModes_RunInExpectedLifecycle()
            => ModesLifecycle(true);

        private IEnumerator ModesLifecycle(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;

            LiveProbe.OnTick = (probe, ctx) =>
            {
                if (ctx.Mode == ExecutionMode.Appearance && ctx.Iteration == 1)
                    probe.CompleteOnIteration = 1;
                if (ctx.Mode == ExecutionMode.Disappearance)
                    probe.CompleteOnIteration = 2;
            };

            host.SetOriginalText(
                "<auditlive>P</auditlive>" +
                "<auditlive | mode=Appearance>A</auditlive>" +
                "<auditlive | mode=Disappearance>D</auditlive>");

            Assert.AreEqual("PAD", host.textMesh.text);
            Assert.AreEqual(3, LiveProbe.Instances.Count);
            var persistence = LiveProbe.Instances[0];
            var appearance = LiveProbe.Instances[1];
            var disappearance = LiveProbe.Instances[2];

            Assert.AreEqual(ExecutionMode.Persistence, persistence.LastMode);
            Assert.AreEqual(ExecutionMode.Appearance, appearance.LastMode);
            Assert.AreEqual(0, disappearance.Calls);

            yield return null;
            Assert.Greater(persistence.Calls, 1);
            Assert.AreEqual(1, appearance.Calls); // Completed on iteration 1.
            Assert.AreEqual(0, disappearance.Calls);

            // Normal switch triggers Disappearance over Persistence before applying new text.
            host.SetOriginalText("done");
            Assert.AreEqual("PAD", host.textMesh.text);
            for (int i = 0; i < 6 && host.textMesh.text != "done"; ++i) yield return null;

            Assert.AreEqual("done", host.textMesh.text);
            Assert.AreEqual(2, disappearance.Calls);
            Assert.AreEqual(1, persistence.Disposals);
            Assert.AreEqual(1, appearance.Disposals);
            Assert.AreEqual(1, disappearance.Disposals);
        }
    }
}
