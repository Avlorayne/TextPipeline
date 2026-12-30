using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

namespace TextPipeline.Runtime.Tests
{
    public sealed class TextPipelineLifecycleTests
    {
        [Markup("runprobe")]
        public sealed class RunningSink : TextSink
        {
            public static readonly Dictionary<int, int> Ticks = new();
            public static int RunCount;
            internal static Action<ExecutionContext> OnTick;
            private readonly int _run = ++RunCount;

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                Ticks.TryGetValue(_run, out int previous);
                Ticks[_run] = previous + 1;
                OnTick?.Invoke(context);
            }
        }

        private static readonly FieldInfo SettingsField = typeof(TextPipelineSettings)
            .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
        private TextPipelineSettings _previousSettings;
        private TextPipelineSettings _settings;
        private GameObject _object;

        [SetUp]
        public void SetUp()
        {
            _previousSettings = (TextPipelineSettings)SettingsField.GetValue(null);
            _settings = ScriptableObject.CreateInstance<TextPipelineSettings>();
            SettingsField.SetValue(null, _settings);
            MarkupRegistry.RegisterMarkups(new[] { typeof(RunningSink).Assembly });
            RunningSink.Ticks.Clear();
            RunningSink.RunCount = 0;
            RunningSink.OnTick = null;
        }

        [TearDown]
        public void TearDown()
        {
            RunningSink.OnTick = null;
            if (_object != null) UnityEngine.Object.DestroyImmediate(_object);
            SettingsField.SetValue(null, _previousSettings);
            UnityEngine.Object.DestroyImmediate(_settings);
        }

        [UnityTest]
        public IEnumerator AttachedComponent_CancelsOldEffectsOnReplacementAndDisable()
            => ExerciseLifecycle(false);

        [UnityTest]
        public IEnumerator InheritedComponent_CancelsOldEffectsAndStopsWithoutHidingText()
            => ExerciseLifecycle(true);

        [UnityTest]
        public IEnumerator AttachedComponent_ChangesPlaybackSpeedDuringPlayback() => ExercisePlaybackSpeed(false);

        [UnityTest]
        public IEnumerator InheritedComponent_ChangesPlaybackSpeedDuringPlayback() => ExercisePlaybackSpeed(true);

        [UnityTest]
        public IEnumerator AttachedComponent_ChangesEffectScalingDuringPlayback() => ExerciseEffectScaling(false);

        [UnityTest]
        public IEnumerator InheritedComponent_ChangesEffectScalingDuringPlayback() => ExerciseEffectScaling(true);

        private IEnumerator ExerciseEffectScaling(bool inherited)
        {
            var pipeline = CreateHost(inherited, out _);
            Assert.That(pipeline.UseDynamicScaling, Is.False);
            Assert.That(pipeline.ReferenceFontSize, Is.EqualTo(40f));

            foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.ReferenceFontSize = invalid);
            Assert.That(pipeline.ReferenceFontSize, Is.EqualTo(40f));

            var label = pipeline.textMesh;
            label.fontSize = 40f;
            pipeline.SetOriginalText("<size=20>A</size><size=80>B</size>");
            yield return null;
            float baseY0 = GlyphY(label, 0);
            float baseY1 = GlyphY(label, 1);

            pipeline.SetOriginalText("<shiftprobe><size=20>A</size><size=80>B</size></shiftprobe>");
            yield return null;
            float rawDelta0 = GlyphY(label, 0) - baseY0;
            float rawDelta1 = GlyphY(label, 1) - baseY1;
            Assert.That(rawDelta0, Is.EqualTo(10f).Within(0.01f));
            Assert.That(rawDelta1, Is.EqualTo(10f).Within(0.01f));

            pipeline.UseDynamicScaling = true;
            yield return null;
            Assert.That(GlyphY(label, 0) - baseY0, Is.EqualTo(5f).Within(0.01f));
            Assert.That(GlyphY(label, 1) - baseY1, Is.EqualTo(20f).Within(0.01f));

            pipeline.ReferenceFontSize = 20f;
            yield return null;
            Assert.That(GlyphY(label, 0) - baseY0, Is.EqualTo(10f).Within(0.01f));
            Assert.That(GlyphY(label, 1) - baseY1, Is.EqualTo(40f).Within(0.01f));
        }

        private static float GlyphY(TMP_Text label, int index)
        {
            ref var glyph = ref label.textInfo.characterInfo[index];
            return label.textInfo.meshInfo[glyph.materialReferenceIndex].vertices[glyph.vertexIndex].y;
        }

        [Markup("shiftprobe")]
        public sealed class ShiftProbeSink : TextSink
        {
            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                foreach (ref var glyph in segment)
                {
                    if (!glyph.isVisible) continue;
                    var vertices = segment.TextInfo.meshInfo[glyph.materialReferenceIndex].vertices;
                    for (int i = 0; i < 4; ++i)
                        vertices[glyph.vertexIndex + i].y += 10f;
                }
            }
        }

        private IEnumerator ExercisePlaybackSpeed(bool inherited)
        {
            var pipeline = CreateHost(inherited, out _);
            Assert.That(pipeline.PlaybackSpeed, Is.EqualTo(1f));
            foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.PlaybackSpeed = invalid);
            Assert.That(pipeline.PlaybackSpeed, Is.EqualTo(1f));

            float elapsed = 0f;
            RunningSink.OnTick = context =>
            {
                float expectedDelta = context.Iteration == 1 ? 0f : Time.deltaTime * pipeline.PlaybackSpeed;
                elapsed += expectedDelta;
                Assert.That(context.DeltaTime, Is.EqualTo(expectedDelta));
                Assert.That(context.ElapsedTime, Is.EqualTo(elapsed));
            };

            pipeline.PlaybackSpeed = 2f;
            pipeline.SetOriginalText("<runprobe>A</runprobe>");
            yield return null;
            yield return null;
            Assert.That(elapsed, Is.GreaterThan(0f));

            pipeline.PlaybackSpeed = 0f;
            float pausedAt = elapsed;
            yield return null;
            yield return null;
            Assert.That(elapsed, Is.EqualTo(pausedAt));

            pipeline.PlaybackSpeed = 0.5f;
            yield return null;
            yield return null;
            Assert.That(elapsed, Is.GreaterThan(pausedAt));
            Assert.That(RunningSink.RunCount, Is.EqualTo(1));
        }

        private ITextPipeline CreateHost(bool inherited, out MonoBehaviour owner)
        {
            _object = new GameObject("Pipeline lifecycle", typeof(RectTransform), typeof(Canvas));
            _object.SetActive(false);
            _object.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            ITextPipeline pipeline;
            if (inherited)
            {
                var derived = _object.AddComponent<TextPipelineUGUI>();
                derived.processTextOnEnable = false;
                pipeline = derived;
                owner = derived;
            }
            else
            {
                var label = _object.AddComponent<TextMeshProUGUI>();
                var attached = _object.AddComponent<TextPipeline>();
                attached.textMesh = label;
                attached.processTextOnEnable = false;
                pipeline = attached;
                owner = attached;
            }
            pipeline.textMesh.font = TMP_Settings.defaultFontAsset;
            _object.SetActive(true);
            return pipeline;
        }

        private IEnumerator ExerciseLifecycle(bool inherited)
        {
            var pipeline = CreateHost(inherited, out var owner);
            if (inherited)
                pipeline.textMesh.text = "<runprobe>A</runprobe>";
            else
                pipeline.SetOriginalText("<runprobe>A</runprobe>");
            yield return null;
            yield return null;
            Assert.That(RunningSink.Ticks[1], Is.GreaterThan(1));

            pipeline.SetOriginalText("<runprobe>B</runprobe>");
            int stoppedTicks = RunningSink.Ticks[1];
            yield return null;
            yield return null;
            Assert.That(RunningSink.Ticks[1], Is.EqualTo(stoppedTicks));
            Assert.That(RunningSink.Ticks[2], Is.GreaterThan(1));
            Assert.That(pipeline.textMesh.text, Is.EqualTo("B"));

            if (inherited)
                ((TextPipelineUGUI)owner).StopEffects();
            else
                owner.enabled = false;
            stoppedTicks = RunningSink.Ticks[2];
            yield return null;
            yield return null;
            Assert.That(RunningSink.Ticks[2], Is.EqualTo(stoppedTicks));
            Assert.That(pipeline.textMesh.enabled, Is.True);
            Assert.That(pipeline.textMesh.text, Is.EqualTo("B"));

            owner.enabled = true;
            pipeline.Refresh();
            yield return null;
            Assert.That(RunningSink.Ticks[3], Is.GreaterThan(1));
            owner.enabled = false;
            stoppedTicks = RunningSink.Ticks[3];
            yield return null;
            yield return null;
            Assert.That(RunningSink.Ticks[3], Is.EqualTo(stoppedTicks));
        }
    }
}
