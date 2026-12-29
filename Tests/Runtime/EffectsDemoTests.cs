using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace TextPipeline.Runtime.Tests
{
    /// <summary>Optional integration tests against the imported Effects Demo, including live TMP arrays.</summary>
    public sealed class EffectsDemoTests : TextUpdateFixture
    {
        [SetUp]
        public void RegisterSample()
        {
            var demo = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                !assembly.IsDynamic && assembly.GetType("TextPipeline.Samples.WaveSink") != null);
            if (demo == null) Assert.Ignore("Import the Effects Demo sample to exercise its sinks.");
            MarkupRegistry.RegisterMarkups(new[] { demo });
        }

        private static Color32 ColorOf(TMP_Text label, int index)
        {
            ref var glyph = ref label.textInfo.characterInfo[index];
            return label.textInfo.meshInfo[glyph.materialReferenceIndex].colors32[glyph.vertexIndex];
        }

        private static Vector3 PositionOf(TMP_Text label, int index)
        {
            ref var glyph = ref label.textInfo.characterInfo[index];
            return label.textInfo.meshInfo[glyph.materialReferenceIndex].vertices[glyph.vertexIndex];
        }

        [UnityTest]
        public IEnumerator HighlightPersistsWhileWaveAndShakeComposeWithoutDrift()
        {
            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText("AB");
            var tmp = host.textMesh;
            var original = PositionOf(tmp, 1);
            host.SetOriginalText("<highlight:color=\"cyan\", intensity=1>A</highlight>" +
                "<wave:amplitude=5, frequency=1.57, speed=0><shake:intensity=0>B</shake></wave>");
            Assert.AreEqual("AB", tmp.text);
            for (int i = 0; i < 3; ++i)
            {
                Assert.AreEqual(0, ColorOf(tmp, 0).r);
                Assert.AreEqual(255, ColorOf(tmp, 0).b);
                Assert.That(PositionOf(tmp, 1).y - original.y, Is.EqualTo(5f).Within(.01f));
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator TyperPauseHidesFollowingContentAndSkipRestoresVisibility()
        {
            var host = CreateHost(false);
            yield return null;
            host.SetOriginalText("<typer>A<typer:pause(10)>B</typer><rainbow>C</rainbow>");
            var tmp = host.textMesh;
            Assert.AreEqual("ABC", tmp.text);
            yield return null;
            yield return null;
            Assert.Greater(ColorOf(tmp, 0).a, 0);
            Assert.AreEqual(0, ColorOf(tmp, 1).a);
            Assert.Greater(ColorOf(tmp, 2).a, 0);
            Assert.IsTrue(host.Redraw());
            Assert.AreEqual(0, ColorOf(tmp, 1).a);
            host.SkipEffects();
            Assert.Greater(ColorOf(tmp, 1).a, 0);
        }

        [UnityTest]
        public IEnumerator SerialAndParallelRevealAdvanceIndependently()
        {
            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText("<serial:frames=2>A</serial><serial:frames=2>B</serial>" +
                                 "<parallel:frames=2>C</parallel><parallel:frames=2>D</parallel>");
            var tmp = host.textMesh;
            Assert.AreEqual("ABCD", tmp.text);
            for (int i = 0; i < 4; ++i) Assert.AreEqual(0, ColorOf(tmp, i).a);
            for (int i = 0; i < 5 && ColorOf(tmp, 0).a == 0; ++i) yield return null;
            Assert.Greater(ColorOf(tmp, 0).a, 0);
            Assert.AreEqual(0, ColorOf(tmp, 1).a);
            Assert.Greater(ColorOf(tmp, 2).a, 0);
            Assert.Greater(ColorOf(tmp, 3).a, 0);
            for (int i = 0; i < 5 && ColorOf(tmp, 1).a == 0; ++i) yield return null;
            Assert.Greater(ColorOf(tmp, 1).a, 0);
        }

        [UnityTest]
        public IEnumerator ComboDialogueRevealsFullHighlightedPrefixWithoutZeroAlphaFreeze()
        {
            var bootstrapType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.IsDynamic ? null : assembly.GetType("TextPipeline.Samples.EffectsDemoBootstrap"))
                .FirstOrDefault(type => type != null);
            Assert.IsNotNull(bootstrapType);

            var probe = new GameObject("Bootstrap Probe");
            probe.SetActive(false);
            string combo;
            try
            {
                var bootstrap = probe.AddComponent(bootstrapType);
                combo = (string)bootstrapType.GetField("combo").GetValue(bootstrap);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText(combo);
            var tmp = host.textMesh;
            StringAssert.StartsWith("<b>Quest Ready:</b> cross the singing tide", tmp.text);
            StringAssert.StartsWith("Quest Ready: cross the singing tide", tmp.GetParsedText());

            var first = ColorOf(tmp, 0);
            Assert.AreEqual(255, first.a);
            Assert.Greater(first.r, 200);
            Assert.Less(first.b, 80);
            Assert.AreEqual(0, ColorOf(tmp, 1).a);

            for (int i = 0; i < 30 && ColorOf(tmp, 1).a == 0; ++i) yield return null;
            var second = ColorOf(tmp, 1);
            Assert.AreEqual(255, second.a);
            Assert.Greater(second.r, 200);
            Assert.Less(second.b, 80);

            host.SkipEffects();
            const string prefix = "Quest Ready:";
            for (int i = 0; i < prefix.Length; ++i)
            {
                if (prefix[i] == ' ') continue;
                var color = ColorOf(tmp, i);
                Assert.AreEqual(255, color.a);
                Assert.Greater(color.r, 200);
                Assert.Less(color.b, 80);
            }
        }
    }
}
