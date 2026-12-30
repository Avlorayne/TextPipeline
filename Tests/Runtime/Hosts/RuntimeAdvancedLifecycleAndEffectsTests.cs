using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace TextPipeline.Runtime.Tests
{
    /// <summary>
    /// PlayMode multi-frame integration tests covering StopEffects/SkipEffects during Disappearance transitions,
    /// GameObject SetActive(false/true) processTextOnEnable semantics, Appearance->Persistence channel Freeze
    /// composition, and full Effects Demo Source+Sink chain execution.
    /// </summary>
    public sealed class RuntimeAdvancedLifecycleAndEffectsTests : TextUpdateFixture
    {
        [Markup("advlife")]
        public sealed class AdvancedLifecycleSink : ITextSink
        {
            public static readonly List<AdvancedLifecycleSink> Instances = new();

            [MarkupProperty("frames", MarkupDataType.Int)]
            public int Frames { get; set; } = 0;

            [MarkupProperty("alpha", MarkupDataType.Int)]
            public int Alpha { get; set; } = -1;

            [MarkupProperty("skipalpha", MarkupDataType.Int)]
            public int SkipAlpha { get; set; } = -1;

            [MarkupProperty("offset", MarkupDataType.Float)]
            public float Offset { get; set; } = 0f;

            public int ExecuteCalls;
            public int Disposals;
            public InterruptReason? LastInterrupt;
            public ExecutionMode? LastMode;

            public AdvancedLifecycleSink() => Instances.Add(this);

            public void Execute(TextSegment segment, ExecutionContext context)
            {
                ++ExecuteCalls;
                LastMode = context.Mode;
                int frames = (int)segment.Config["frames"];
                int alpha = (int)segment.Config["alpha"];
                float offset = (float)segment.Config["offset"];

                foreach (ref var glyph in segment)
                {
                    if (!glyph.isVisible) continue;
                    var mesh = segment.TextInfo.meshInfo[glyph.materialReferenceIndex];
                    for (int i = 0; i < 4; i++)
                    {
                        if (alpha >= 0) mesh.colors32[glyph.vertexIndex + i].a = (byte)alpha;
                        if (Math.Abs(offset) > 0.0001f) mesh.vertices[glyph.vertexIndex + i].y += offset;
                    }
                }

                if (frames > 0 && context.Iteration >= frames)
                {
                    if (alpha >= 0) context.Freeze(segment, TextChannels.Colors32);
                    context.TryComplete(segment);
                }
            }

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                segment.TryInvoke();
                context.TryComplete(segment);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
            {
                LastInterrupt = reason;
                if (reason == InterruptReason.Skip && unit is TextSegment segment)
                {
                    int skipAlpha = (int)segment.Config["skipalpha"];
                    if (skipAlpha >= 0)
                    {
                        foreach (ref var glyph in segment)
                        {
                            if (!glyph.isVisible) continue;
                            var colors = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].colors32;
                            for (int i = 0; i < 4; i++)
                                colors[glyph.vertexIndex + i].a = (byte)skipAlpha;
                        }
                        context.Freeze(segment, TextChannels.Colors32);
                    }
                }
            }

            public void Dispose() => ++Disposals;
        }

        [SetUp]
        public void ClearInstances() => AdvancedLifecycleSink.Instances.Clear();

        private static Color32 GlyphColor(TMP_Text label, int charIndex)
        {
            ref var glyph = ref label.textInfo.characterInfo[charIndex];
            return label.textInfo.meshInfo[glyph.materialReferenceIndex].colors32[glyph.vertexIndex];
        }

        private static Vector3 GlyphVertex(TMP_Text label, int charIndex)
        {
            ref var glyph = ref label.textInfo.characterInfo[charIndex];
            return label.textInfo.meshInfo[glyph.materialReferenceIndex].vertices[glyph.vertexIndex];
        }

        [UnityTest]
        public IEnumerator AttachedHost_StopEffectsDuringExit_CancelsPendingWriteAndKeepsOldText()
            => VerifyStopEffectsDuringExit(false);

        [UnityTest]
        public IEnumerator InheritedHost_StopEffectsDuringExit_CancelsPendingWriteAndKeepsOldText()
            => VerifyStopEffectsDuringExit(true);

        private IEnumerator VerifyStopEffectsDuringExit(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;

            host.SetOriginalText("<advlife : frames = 30 | mode = disappearance>OLD</advlife>");
            Assert.AreEqual(1, AdvancedLifecycleSink.Instances.Count);
            var exitSink = AdvancedLifecycleSink.Instances[0];
            Assert.AreEqual("OLD", host.textMesh.text);

            // Request switch; Disappearance begins and defers writing "NEW".
            host.SetOriginalText("<advlife>NEW</advlife>");
            Assert.AreEqual("<advlife>NEW</advlife>", host.OriginalText);
            yield return null;
            Assert.AreEqual("OLD", host.textMesh.text);
            Assert.GreaterOrEqual(exitSink.ExecuteCalls, 1);

            // StopEffects cancels both the active exit and the pending write.
            host.StopEffects();
            Assert.AreEqual(InterruptReason.Replace, exitSink.LastInterrupt);
            Assert.AreEqual(1, exitSink.Disposals);

            yield return null;
            yield return null;
            Assert.AreEqual("OLD", host.textMesh.text);
            Assert.AreEqual(1, AdvancedLifecycleSink.Instances.Count, "Deferred write must not instantiate a new sink.");

            // Subsequent Refresh cleanly applies the stored OriginalText ("<advlife>NEW</advlife>").
            host.Refresh();
            Assert.AreEqual("NEW", host.textMesh.text);
            Assert.AreEqual(2, AdvancedLifecycleSink.Instances.Count);
        }

        [UnityTest]
        public IEnumerator AttachedHost_SkipEffectsDuringExit_AppliesExitFinalFreezeAndCompletesSwitch()
            => VerifySkipEffectsDuringExit(false);

        [UnityTest]
        public IEnumerator InheritedHost_SkipEffectsDuringExit_AppliesExitFinalFreezeAndCompletesSwitch()
            => VerifySkipEffectsDuringExit(true);

        private IEnumerator VerifySkipEffectsDuringExit(bool inherited)
        {
            var host = CreateHost(inherited);
            yield return null;

            host.SetOriginalText("<advlife : offset = 6>" +
                "<advlife : frames = 30, skipalpha = 42 | mode = disappearance>OLD</advlife></advlife>");
            var persistenceSink = AdvancedLifecycleSink.Instances.Single(sink => sink.LastMode == ExecutionMode.Persistence);
            var exitSink = AdvancedLifecycleSink.Instances.Single(sink => sink != persistenceSink);

            host.SetOriginalText("NEW_PLAIN");
            yield return null;
            Assert.AreEqual("OLD", host.textMesh.text);
            Assert.GreaterOrEqual(exitSink.ExecuteCalls, 1);

            var persistentPosition = GlyphVertex(host.textMesh, 0);
            host.SkipEffects();
            Assert.AreEqual(InterruptReason.Skip, exitSink.LastInterrupt);
            Assert.IsNull(persistenceSink.LastInterrupt);
            Assert.AreEqual(persistentPosition, GlyphVertex(host.textMesh, 0));
            Assert.AreEqual(42, GlyphColor(host.textMesh, 0).a);
            Assert.AreEqual("OLD", host.textMesh.text);

            for (int i = 0; i < 4 && host.textMesh.text != "NEW_PLAIN"; i++)
                yield return null;

            Assert.AreEqual("NEW_PLAIN", host.textMesh.text);
            Assert.AreEqual(1, exitSink.Disposals);
            Assert.AreEqual(InterruptReason.Replace, persistenceSink.LastInterrupt);
            Assert.AreEqual(1, persistenceSink.Disposals);
        }

        [UnityTest]
        public IEnumerator AttachedHost_GameObjectReactivation_HonoursProcessTextOnEnable()
            => VerifyGameObjectReactivation(false);

        [UnityTest]
        public IEnumerator InheritedHost_GameObjectReactivation_HonoursProcessTextOnEnable()
            => VerifyGameObjectReactivation(true);

        private IEnumerator VerifyGameObjectReactivation(bool inherited)
        {
            var host = CreateHost(inherited);
            var go = ((MonoBehaviour)host).gameObject;
            yield return null;

            host.SetOriginalText("<advlife>ACTIVE</advlife>");
            Assert.AreEqual(1, AdvancedLifecycleSink.Instances.Count);
            var first = AdvancedLifecycleSink.Instances[0];
            yield return null;
            Assert.Greater(first.ExecuteCalls, 1);

            // Deactivating with processTextOnEnable == false stops current sink and does not replay on re-enable.
            go.SetActive(false);
            Assert.AreEqual(InterruptReason.Disable, first.LastInterrupt);
            Assert.AreEqual(1, first.Disposals);

            go.SetActive(true);
            yield return null;
            Assert.AreEqual(1, AdvancedLifecycleSink.Instances.Count);

            // Enabling processTextOnEnable causes reactivation to rebuild and run a fresh sink instance.
            if (inherited) ((TextPipelineUGUI)host).processTextOnEnable = true;
            else ((TextPipeline)host).processTextOnEnable = true;

            go.SetActive(false);
            go.SetActive(true);
            Assert.AreEqual(2, AdvancedLifecycleSink.Instances.Count);
            var second = AdvancedLifecycleSink.Instances[1];
            yield return null;
            Assert.Greater(second.ExecuteCalls, 1);
            Assert.AreEqual("ACTIVE", host.textMesh.text);
        }

        [UnityTest]
        public IEnumerator AppearanceColorFreeze_PersistsWhilePersistenceVertexOffsetContinuesWithoutDrift()
        {
            var host = CreateHost(true);
            yield return null;

            host.SetOriginalText("Z");
            float baselineY = GlyphVertex(host.textMesh, 0).y;

            host.SetOriginalText(
                "<advlife : offset = 6 | mode = persistence>" +
                "<advlife : frames = 2, alpha = 111 | mode = appearance>Z</advlife>" +
                "</advlife>");

            Assert.AreEqual(2, AdvancedLifecycleSink.Instances.Count);
            yield return null; // Iteration 2 -> Appearance freezes alpha=111 and completes.
            yield return null; // Iteration 3 -> Only Persistence runs; Restore must keep alpha=111 and baselineY.

            Assert.AreEqual(111, GlyphColor(host.textMesh, 0).a);
            Assert.That(GlyphVertex(host.textMesh, 0).y - baselineY, Is.EqualTo(6f).Within(0.01f));

            yield return null;
            Assert.AreEqual(111, GlyphColor(host.textMesh, 0).a);
            Assert.That(GlyphVertex(host.textMesh, 0).y - baselineY, Is.EqualTo(6f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator EffectsDemo_FullSourceChain_AuditSkip_AndLifetimeTrackerIntegration()
        {
            var demoAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
                !a.IsDynamic && a.GetType("TextPipeline.Samples.DemoVariablesSource") != null);
            if (demoAsm == null)
                Assert.Ignore("Import Effects Demo sample to run full sample source/sink integration test.");

            var varsType = demoAsm.GetType("TextPipeline.Samples.DemoVariablesSource");
            var markupType = demoAsm.GetType("TextPipeline.Samples.DemoMarkupSource");
            var traceType = demoAsm.GetType("TextPipeline.Samples.DemoTrace");
            var trackerType = demoAsm.GetType("TextPipeline.Samples.DemoLifetimeTracker");

            Register("sourceSequenceTypeNames", varsType);
            Register("sourceSequenceTypeNames", markupType);
            MarkupRegistry.RegisterMarkups(new[] { demoAsm, typeof(AdvancedLifecycleSink).Assembly });

            traceType.GetMethod("Clear", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            trackerType.GetMethod("Clear", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);

            // Build a clean host GameObject with DemoVariablesSource -> DemoMarkupSource before activation.
            var host = CreateHost(true);
            var go = ((MonoBehaviour)host).gameObject;
            // Reset cached _textSources so newly attached sample sources are discovered in configured order.
            var varsComp = go.AddComponent(varsType);
            varsType.GetField("playerName", BindingFlags.Public | BindingFlags.Instance).SetValue(varsComp, "Nova");
            go.AddComponent(markupType);
            typeof(TextPipelineUGUI).GetField("_textSources", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(host, null);

            yield return null;

            host.SetOriginalText(
                "Hi~{{player}}!~{{highlight}}~" +
                "<probe : label = \"hero\", count = 0 | scope = 2>LIVE</probe>" +
                "<probe : label = \"off\", active = false>SKIP</probe>" +
                "<probe : mark(\"pre\")>" +
                "<probe : label = \"step\", count = 4, strength = 1>AUD<probe : mark(\"post\")></probe>");

            Assert.AreEqual("Hi Nova! key insight LIVESKIPAUD", host.textMesh.text);

            yield return null;
            string traceText = (string)traceType.GetProperty("Text", BindingFlags.Public | BindingFlags.Static)
                .GetValue(null);
            StringAssert.Contains("SOURCE 1 (variables)", traceText);
            StringAssert.Contains("SOURCE 2 (markup)", traceText);
            StringAssert.Contains("off skipped (active=false)", traceText);
            StringAssert.Contains("mark: pre", traceText);
            StringAssert.Contains("step begin", traceText);
            // Because ProbeSink gates units serially by SourceOrder, "post" waits behind unfinished "step".
            StringAssert.DoesNotContain("mark: post", traceText);

            string summaryRunning = (string)trackerType
                .GetMethod("BuildSummary", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, null);
            StringAssert.Contains("hero", summaryRunning);
            StringAssert.Contains("RUNNING", summaryRunning);

            // Persistence probes keep running through Skip until StopEffects retires them.
            host.SkipEffects();
            StringAssert.Contains("RUNNING", (string)trackerType
                .GetMethod("BuildSummary", BindingFlags.Public | BindingFlags.Static).Invoke(null, null));
            host.StopEffects();
            string summaryStopped = (string)trackerType
                .GetMethod("BuildSummary", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, null);
            StringAssert.Contains("STOPPED", summaryStopped);
        }
    }
}
