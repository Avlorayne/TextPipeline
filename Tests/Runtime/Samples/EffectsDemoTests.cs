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
    /// <summary>Optional integration tests against the imported Effects Demo 2.0 sample.</summary>
    public sealed class EffectsDemoTests : TextUpdateFixture
    {
        private static Type FindSampleType(string fullName)
            => AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.IsDynamic ? null : assembly.GetType(fullName))
                .FirstOrDefault(type => type != null);

        [SetUp]
        public void RegisterSample()
        {
            var sampleType = FindSampleType("TextPipeline.Samples.WaveSink");
            if (sampleType == null) Assert.Ignore("Import the Effects Demo sample to exercise its sinks.");
            MarkupRegistry.RegisterMarkups(new[] { sampleType.Assembly });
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

        private static IEnumerator WaitFor(Func<bool> predicate, float gameSeconds = 1f, float realTimeoutSeconds = 3f)
        {
            float elapsed = 0f;
            float deadline = Time.realtimeSinceStartup + realTimeoutSeconds;
            while (!predicate() && elapsed < gameSeconds && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                elapsed += Time.deltaTime;
            }
        }

        [UnityTest]
        public IEnumerator HighlightPersistsWhileWaveAndShakeComposeWithoutDrift()
        {
            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText("AB");
            var tmp = host.textMesh;
            var original = PositionOf(tmp, 1);

            host.SetOriginalText(
                "<highlight : color = \"cyan\", intensity = 1>A</highlight>" +
                "<wave : amplitude = 5, frequency = 1.57, speed = 0><shake : intensity = 0>B</shake></wave>");

            Assert.AreEqual("AB", tmp.text);
            for (int i = 0; i < 3; ++i)
            {
                Assert.Less(ColorOf(tmp, 0).r, 80);
                Assert.Greater(ColorOf(tmp, 0).b, 200);
                Assert.That(PositionOf(tmp, 1).y - original.y, Is.EqualTo(5f).Within(0.01f));
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SkipRevealsPausedTyperAndKeepsWaveShakeAndRainbowRunning()
        {
            var host = CreateHost(false);
            yield return null;
            host.SetOriginalText("ABCDE");
            var tmp = host.textMesh;
            var waveBaseline = PositionOf(tmp, 2);
            var rainbowBaseline = ColorOf(tmp, 4);

            host.PlaybackSpeed = 0f;
            host.SetOriginalText("<typer>A<typer : pause(10)>B" +
                "<wave : amplitude = 9, frequency = 0.4, speed = 4>C</wave><shake>D</shake></typer>" +
                "<rainbow : speed = 1>E</rainbow>");
            Assert.AreEqual("ABCDE", tmp.text);

            yield return null;
            yield return null;
            Assert.Greater(ColorOf(tmp, 0).a, 0);
            Assert.AreEqual(0, ColorOf(tmp, 1).a);
            Assert.Greater(ColorOf(tmp, 4).a, 0);
            Assert.IsTrue(host.Redraw());
            Assert.AreEqual(0, ColorOf(tmp, 1).a);

            host.SkipEffects();
            for (int i = 0; i < 5; ++i) Assert.AreEqual(255, ColorOf(tmp, i).a);
            var waveAtSkip = PositionOf(tmp, 2);
            var shakeAtSkip = PositionOf(tmp, 3);
            var rainbowAtSkip = ColorOf(tmp, 4);
            Assert.Greater(Mathf.Abs(waveAtSkip.y - waveBaseline.y), 1f);
            Assert.AreNotEqual(rainbowBaseline, rainbowAtSkip);

            host.PlaybackSpeed = 1f;
            yield return WaitFor(() => Mathf.Abs(PositionOf(tmp, 2).y - waveAtSkip.y) > 0.01f &&
                PositionOf(tmp, 3) != shakeAtSkip && !ColorOf(tmp, 4).Equals(rainbowAtSkip));
            Assert.Greater(Mathf.Abs(PositionOf(tmp, 2).y - waveAtSkip.y), 0.01f);
            Assert.AreNotEqual(shakeAtSkip, PositionOf(tmp, 3));
            Assert.AreNotEqual(rainbowAtSkip, ColorOf(tmp, 4));
            for (int i = 0; i < 5; ++i) Assert.AreEqual(255, ColorOf(tmp, i).a);
        }

        [UnityTest]
        public IEnumerator RevealSerialAndParallelAdvanceIndependently()
        {
            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText(
                "<reveal : frames = 2, serial = true>A</reveal>" +
                "<reveal : frames = 2, serial = true>B</reveal>" +
                "<reveal : frames = 2, serial = false | scope = 1>C</reveal>" +
                "<reveal : frames = 2, serial = false | scope = 1>D</reveal>");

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
        public IEnumerator FadeDisappearancePlaysBeforeSwitchingText()
        {
            var host = CreateHost(true);
            yield return null;
            host.SetOriginalText("<fade : duration = 0.08, rise = 8 | mode = disappearance>OLD</fade>");
            var tmp = host.textMesh;
            Assert.AreEqual("OLD", tmp.text);
            Assert.AreEqual(255, ColorOf(tmp, 0).a);

            host.SetOriginalText("NEW");
            Assert.AreEqual("OLD", tmp.text);

            yield return WaitFor(() => tmp.text == "NEW");
            Assert.AreEqual("NEW", tmp.text);
            Assert.AreEqual(255, ColorOf(tmp, 0).a);
        }

        [UnityTest]
        public IEnumerator SkipCompletesDefaultFadeInAndExplicitFadeOut()
        {
            var host = CreateHost(true);
            yield return null;
            host.PlaybackSpeed = 0f;
            host.SetOriginalText("<fade | mode = disappearance><fade>OLD</fade></fade>");
            var tmp = host.textMesh;
            Assert.AreEqual(0, ColorOf(tmp, 0).a);

            host.SkipEffects();
            Assert.AreEqual(255, ColorOf(tmp, 0).a);

            host.SetOriginalText("NEW");
            yield return null;
            Assert.AreEqual("OLD", tmp.text);
            host.SkipEffects();
            Assert.AreEqual(0, ColorOf(tmp, 0).a);

            yield return WaitFor(() => tmp.text == "NEW");
            Assert.AreEqual("NEW", tmp.text);
            Assert.AreEqual(255, ColorOf(tmp, 0).a);
        }

        [UnityTest]
        public IEnumerator ComboDialogueRevealsFullHighlightedPrefixWithoutZeroAlphaFreeze()
        {
            var bootstrapType = FindSampleType("TextPipeline.Samples.EffectsDemoBootstrap");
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

            yield return WaitFor(() => ColorOf(tmp, 1).a > 0);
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

        [UnityTest]
        public IEnumerator PlaybackSpeedScalesAndPausesWaveAndFade()
        {
            var host = CreateHost(true);
            yield return null;
            Assert.AreEqual(1f, host.PlaybackSpeed);

            host.SetOriginalText("A");
            var tmp = host.textMesh;
            float baseY = PositionOf(tmp, 0).y;

            host.PlaybackSpeed = 0f;
            host.SetOriginalText("<wave : amplitude = 10, frequency = 0, speed = 1>A</wave>");
            yield return null;
            Assert.That(PositionOf(tmp, 0).y - baseY, Is.EqualTo(0f).Within(0.01f));
            yield return null;
            Assert.That(PositionOf(tmp, 0).y - baseY, Is.EqualTo(0f).Within(0.01f));

            host.PlaybackSpeed = 2f;
            yield return WaitFor(() => Mathf.Abs(PositionOf(tmp, 0).y - baseY) >= 0.01f);
            Assert.Greater(Mathf.Abs(PositionOf(tmp, 0).y - baseY), 0.01f);

            host.SetOriginalText("<fade : duration = 0.08, rise = 8 | mode = disappearance>OLD</fade>");
            yield return WaitFor(() => tmp.text == "OLD");
            Assert.AreEqual("OLD", tmp.text);

            host.PlaybackSpeed = 0f;
            host.SetOriginalText("NEW");
            float pausedElapsed = 0f;
            float pauseDeadline = Time.realtimeSinceStartup + 3f;
            for (int i = 0; (i < 3 || pausedElapsed < 0.12f) && Time.realtimeSinceStartup < pauseDeadline; ++i)
            {
                yield return null;
                pausedElapsed += Time.deltaTime;
            }
            Assert.AreEqual("OLD", tmp.text);

            host.PlaybackSpeed = 4f;
            yield return WaitFor(() => tmp.text == "NEW");
            Assert.AreEqual("NEW", tmp.text);
        }

        [UnityTest]
        public IEnumerator DynamicScalingScalesMixedFontSizesForFadeAndSamplePreset()
        {
            var host = CreateHost(true);
            yield return null;
            var tmp = host.textMesh;
            tmp.fontSize = 40f;
            host.PlaybackSpeed = 0f;
            host.UseDynamicScaling = false;
            host.ReferenceFontSize = 40f;

            host.SetOriginalText("<size=20>A</size>B<size=80>C</size>");
            yield return null;
            float base0 = PositionOf(tmp, 0).y;
            float base1 = PositionOf(tmp, 1).y;
            float base2 = PositionOf(tmp, 2).y;

            host.SetOriginalText("<fade : duration = 1, rise = 10><size=20>A</size>B<size=80>C</size></fade>");
            yield return null;
            Assert.That(PositionOf(tmp, 0).y - base0, Is.EqualTo(-10f).Within(0.01f));
            Assert.That(PositionOf(tmp, 1).y - base1, Is.EqualTo(-10f).Within(0.01f));
            Assert.That(PositionOf(tmp, 2).y - base2, Is.EqualTo(-10f).Within(0.01f));

            host.UseDynamicScaling = true;
            yield return null;
            Assert.That(PositionOf(tmp, 0).y - base0, Is.EqualTo(-5f).Within(0.01f));
            Assert.That(PositionOf(tmp, 1).y - base1, Is.EqualTo(-10f).Within(0.01f));
            Assert.That(PositionOf(tmp, 2).y - base2, Is.EqualTo(-20f).Within(0.01f));

            host.ReferenceFontSize = 20f;
            yield return null;
            Assert.That(PositionOf(tmp, 0).y - base0, Is.EqualTo(-10f).Within(0.01f));
            Assert.That(PositionOf(tmp, 1).y - base1, Is.EqualTo(-20f).Within(0.01f));
            Assert.That(PositionOf(tmp, 2).y - base2, Is.EqualTo(-40f).Within(0.01f));

            // Updating host base fontSize + Refresh rebinds untagged glyphs while preserving explicit <size>.
            tmp.fontSize = 20f;
            host.SetOriginalText("<size=20>A</size>B<size=80>C</size>");
            yield return null;
            float smallBase1 = PositionOf(tmp, 1).y;
            float smallBase2 = PositionOf(tmp, 2).y;
            host.SetOriginalText("<fade : duration = 1, rise = 10><size=20>A</size>B<size=80>C</size></fade>");
            yield return null;
            Assert.That(PositionOf(tmp, 1).y - smallBase1, Is.EqualTo(-10f).Within(0.01f));
            Assert.That(PositionOf(tmp, 2).y - smallBase2, Is.EqualTo(-40f).Within(0.01f));

            // Smoke-check the EffectsDemoBootstrap.dynamicScaling preset itself.
            var bootstrapType = FindSampleType("TextPipeline.Samples.EffectsDemoBootstrap");
            Assert.IsNotNull(bootstrapType);
            var probe = new GameObject("Bootstrap Scaling Probe");
            probe.SetActive(false);
            string preset;
            try
            {
                var bootstrap = probe.AddComponent(bootstrapType);
                preset = (string)bootstrapType.GetField("dynamicScaling").GetValue(bootstrap);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            tmp.fontSize = 24f;
            host.ReferenceFontSize = 40f;
            host.PlaybackSpeed = 1f;
            host.SetOriginalText(preset);
            yield return null;
            StringAssert.Contains("16 base 44", tmp.GetParsedText());
            StringAssert.Contains("lo mid HI", tmp.GetParsedText());
            Assert.AreEqual('1', tmp.textInfo.characterInfo[0].character);
            Assert.AreEqual(16f, tmp.textInfo.characterInfo[0].pointSize, 0.01f);
            Assert.AreEqual('b', tmp.textInfo.characterInfo[3].character);
            Assert.AreEqual(24f, tmp.textInfo.characterInfo[3].pointSize, 0.01f);
            Assert.AreEqual('4', tmp.textInfo.characterInfo[8].character);
            Assert.AreEqual(44f, tmp.textInfo.characterInfo[8].pointSize, 0.01f);
        }
    }
}
