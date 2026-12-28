using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace TextPipeline.Runtime.Tests
{
    public abstract class TextUpdateFixture
    {
        private static readonly FieldInfo Settings = typeof(TextPipelineSettings)
            .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
        private TextPipelineSettings _previous, _settings;
        private GameObject _canvas;

        public sealed class SpaceSource : MonoBehaviour, ITextSource
        {
            public ITextPipeline TextPipeline { get; set; }
            public string PreProcess(string text) => text.Replace('~', ' ');
        }

        [Markup("lift")]
        public sealed class LiftSink : ITextSink
        {
            public static int Calls;
            public static int Moved;
            public ITextPipeline TextPipeline { get; set; }

            public void PostProcess(TextSegment[] segments)
            {
                Calls++;
                foreach (var segment in segments) segment.DoEffect(this, Lift);
            }

            private void Lift(TextInfoRange range)
            {
                var meshes = TextPipeline.textMesh.textInfo.meshInfo;
                for (int i = 0; i < range.CharacterCount; ++i)
                {
                    ref var ch = ref range.CharacterAt(i);
                    if (!ch.isVisible) continue;
                    var vertices = meshes[ch.materialReferenceIndex].vertices;
                    for (int j = 0; j < 4; ++j) vertices[ch.vertexIndex + j].y += 1;
                    Moved++;
                }
            }
        }

        [SetUp]
        public void SetUp()
        {
            _previous = (TextPipelineSettings)Settings.GetValue(null);
            _settings = ScriptableObject.CreateInstance<TextPipelineSettings>();
            Register("sourceSequenceTypeNames", typeof(SpaceSource));
            Register("sinkSequenceTypeNames", typeof(LiftSink));
            Settings.SetValue(null, _settings);
            MarkupRegistry.RegisterMarkups(new[] { typeof(LiftSink).Assembly });
        }

        protected void Register(string field, Type type)
        {
            var names = typeof(TextPipelineSettings).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            ((List<string>)names.GetValue(_settings)).Add(type.AssemblyQualifiedName);
        }

        [TearDown]
        public void TearDown()
        {
            if (_canvas != null) UnityEngine.Object.DestroyImmediate(_canvas);
            Settings.SetValue(null, _previous);
            UnityEngine.Object.DestroyImmediate(_settings);
        }

        protected ITextPipeline CreateHost(bool inherited)
        {
            _canvas = new GameObject("Update benchmark", typeof(RectTransform), typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var go = new GameObject("Text", typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(_canvas.transform, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(680, 1200);
            go.AddComponent<SpaceSource>();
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
            tmp.enableAutoSizing = false;
            tmp.fontSize = 22;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = true;
            go.SetActive(true);
            return host;
        }

    }

    [Category("Performance")]
    public sealed class TextUpdatePerformanceTests : TextUpdateFixture
    {
        private static readonly string[] Stages =
        {
            "Preprocess", "TMP.Authoring", "Extract", "Parse", "Semantic", "Formalise",
            "TMP.Formal", "Bind", "Build", "PrepareSinks", "Execute", "UpdateVertexData"
        };

        private static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));

        private static string Input(string scenario)
        {
            const string text = "A~simple~line.";
            const string tag = "<lift>A</lift>";
            switch (scenario)
            {
                case "short": return "A~short~<lift>line</lift>~of~text.";
                case "plain": return Repeat(text, 64);
                case "sparse": return Repeat(Repeat(text, 15) + tag, 4);
                case "dense": return Repeat(tag, 64);
                case "rich": return Repeat("<b>A~simple</b>~<lift>line</lift>~of~text.~", 20);
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }

        [TestCase(false, "short"), TestCase(true, "short")]
        [TestCase(false, "plain"), TestCase(true, "plain")]
        [TestCase(false, "sparse"), TestCase(true, "sparse")]
        [TestCase(false, "dense"), TestCase(true, "dense")]
        [TestCase(false, "rich"), TestCase(true, "rich")]
        public void SetOriginalText_WarmUpdates(bool inherited, string scenario)
        {
            var host = CreateHost(inherited);
            var a = Input(scenario);
            var b = a.Replace('A', 'B');
            var authoring = a.Replace('~', ' ');
            var formal = authoring.Replace("<lift>", "").Replace("</lift>", "");
            var visible = formal.Replace("<b>", "").Replace("</b>", "");
            var tmp = host.textMesh;
            host.SetOriginalText(b);
            var layouts = new List<int>();
            void Capture(TMP_TextInfo info) => layouts.Add(info.characterCount);
            tmp.OnPreRenderText += Capture;
            LiftSink.Calls = LiftSink.Moved = 0;
            try { host.SetOriginalText(a); }
            finally { tmp.OnPreRenderText -= Capture; }
            Assert.AreEqual(formal, tmp.text);
            int inputLength = authoring.Replace("<b>", "").Replace("</b>", "").Length;
            var expectedLayouts = inherited
                ? new[] { visible.Length }
                : new[] { inputLength, visible.Length };
            Assert.AreEqual(expectedLayouts, layouts);
            Assert.AreEqual(scenario == "plain" ? 0 : 1, LiftSink.Calls);
            Assert.AreEqual(scenario != "plain", LiftSink.Moved > 0);

            // No assertions, input generation, recorder setup or logging inside the timed loop.
            const int samples = 7;
            int iterations = scenario == "short" ? 40 : 8;
            double Run()
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++) host.SetOriginalText((i & 1) == 0 ? b : a);
                return (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / iterations;
            }

            Run();
            Measure(Run, iterations); // Warm the profiler infrastructure.
            var control = new double[samples];
            var windows = new Window[samples];
            for (int i = 0; i < samples; ++i)
            {
                control[i] = Run();
                windows[i] = Measure(Run, iterations);
            }

            Array.Sort(control);
            Array.Sort(windows, (x, y) => x.Total.CompareTo(y.Total));
            var median = windows[samples / 2];
            double other = median.Total - median.Values.Sum();
            Assert.GreaterOrEqual(other, 0, "Marker timings exceed wall time. Check units or overlapping samples.");
            var log = new StringBuilder("[UpdatePerf] ");
            log.Append(inherited ? "UGUI " : "Attached ").Append(scenario)
                .Append($" chars={inputLength}/{visible.Length}")
                .Append($" layouts={layouts.Count} n={iterations}");
            void Add(string key, double value) => log.Append(' ').Append(key).Append('=')
                .Append(value.ToString("F3", CultureInfo.InvariantCulture));
            Add("control", control[samples / 2]);
            Add("total", median.Total);
            for (int i = 0; i < Stages.Length; i++) Add(Stages[i], median.Values[i]);
            Add("other", other);
            Debug.Log(log.ToString());
        }

        // The identity preprocessor selects the compatibility path without changing the input.
        private sealed class Identity : ITextPreprocessor
        {
            public string PreprocessText(string text) => text;
        }

        [TestCase("short"), TestCase("plain"), TestCase("sparse"), TestCase("dense"), TestCase("rich")]
        public void CompareAuthoringPaths(string scenario)
        {
            var host = CreateHost(true);
            var tmp = host.textMesh;
            var identity = new Identity();
            string a = Input(scenario), b = a.Replace('A', 'B');
            int iterations = scenario == "short" ? 40 : 8;
            const int pairs = 9;
            var full = new double[pairs];
            var light = new double[pairs];
            var savings = new double[pairs];

            double WindowTime(bool compatibility)
            {
                tmp.textPreprocessor = compatibility ? identity : null;
                host.SetOriginalText(b);
                host.SetOriginalText(a);
                long start = Stopwatch.GetTimestamp();
                for (int j = 0; j < iterations; ++j)
                    host.SetOriginalText((j & 1) == 0 ? b : a);
                return (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / iterations;
            }

            int callbacks = 0;
            void Capture(TMP_TextInfo _) => callbacks++;
            tmp.OnPreRenderText += Capture;
            try
            {
                tmp.textPreprocessor = identity;
                host.SetOriginalText(a);
                string formal = tmp.text;
                Assert.AreEqual(2, callbacks);
                callbacks = 0;
                tmp.textPreprocessor = null;
                host.SetOriginalText(a);
                Assert.AreEqual(1, callbacks);
                Assert.AreEqual(formal, tmp.text);
            }
            finally { tmp.OnPreRenderText -= Capture; }
            for (int i = 0; i < pairs; i++)
            {
                if ((i & 1) == 0) full[i] = WindowTime(true);
                light[i] = WindowTime(false);
                if ((i & 1) != 0) full[i] = WindowTime(true);
                savings[i] = 100 * (1 - light[i] / full[i]);
            }
            Array.Sort(full);
            Array.Sort(light);
            Array.Sort(savings);
            int mid = pairs / 2;
            Debug.Log(FormattableString.Invariant(
                $"[UpdatePair] {scenario} full={full[mid]:F3} light={light[mid]:F3} saving={savings[mid]:F2}%"));
        }

        private sealed class Window
        {
            public double Total;
            public readonly double[] Values = new double[Stages.Length];
        }

        private static Window Measure(Func<double> run, int iterations)
        {
            var result = new Window();
            var recorders = new ProfilerRecorder[Stages.Length];
            try
            {
                for (int i = 0; i < Stages.Length; ++i)
                    recorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "TextPipeline." + Stages[i], 1,
                        ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
                result.Total = run();
                foreach (var recorder in recorders) recorder.Stop();
                for (int i = 0; i < recorders.Length; ++i)
                {
                    var recorder = recorders[i];
                    Assert.IsTrue(recorder.Valid, Stages[i]);
                    Assert.AreEqual("TimeNanoseconds", recorder.UnitType.ToString(), Stages[i]);
                    Assert.AreEqual(1, recorder.Count, Stages[i]);
                    var sample = recorder.GetSample(0);
                    Assert.AreEqual(iterations, sample.Count, Stages[i]);
                    result.Values[i] = sample.Value / 1000.0 / iterations;
                }
                return result;
            }
            finally
            {
                foreach (var recorder in recorders)
                    if (recorder.Valid) recorder.Dispose();
            }
        }
    }
}
