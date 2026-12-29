using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Editor.Tests
{
    /// <summary>
    /// Exercises the public markup path as a consumer would: parse text, allocate
    /// sinks, and execute them against the resulting TMP character ranges.
    /// </summary>
    public sealed class TextPipelineUsageTests
    {
        [Markup("audit")]
        public sealed class AuditSink : TextSink
        {
            public static readonly List<(AuditSink sink, string tone, string text)> ProcessedContent = new();
            public static readonly List<(AuditSink sink, string message)> MarkerCalls = new();

            [MarkupProperty("tone", MarkupDataType.String)]
            public string Tone { get; set; } = "default";


            [MarkupMethod("mark")]
            public void Mark([MarkupParam("message", MarkupDataType.String)] string message)
            {
                MarkerCalls.Add((this, message));
            }

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                var characters = new char[segment.CharacterCount];
                int index = 0;
                foreach (ref var glyph in segment) characters[index++] = glyph.character;
                ProcessedContent.Add((this, (string)segment.Config["tone"], new string(characters)));
                context.TryComplete(segment);
            }

            public static void Reset()
            {
                ProcessedContent.Clear();
                MarkerCalls.Clear();
            }
        }

        public sealed class AuthoringSource : MonoBehaviour, ITextSource
        {
            public string ReplacementText { get; set; }
            public ITextPipeline Pipeline { get; private set; }

            ITextPipeline ITextSource.TextPipeline
            {
                set => Pipeline = value;
            }

            public string PreProcess(string text)
            {
                return ReplacementText;
            }
        }

        private TextPipelineSettings _previousSettings;
        private TextPipelineSettings _testSettings;
        private GameObject _pipelineObject;

        [SetUp]
        public void SetUp()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(AuditSink).Assembly });
            AuditSink.Reset();
            _previousSettings = GetSettingsInstance();
        }

        [TearDown]
        public void TearDown()
        {
            SetSettingsInstance(_previousSettings);
            if (_testSettings != null)
                UnityEngine.Object.DestroyImmediate(_testSettings);
            if (_pipelineObject != null)
                UnityEngine.Object.DestroyImmediate(_pipelineObject);
        }

        [Test]
        public void Execute_ReusesScopes_RestoresNestedProperties_AndPreventsSiblingWriteLeaks()
        {
            var document = MarkupTestLayout.Bind(
                "<audit : tone = \"outer\"><audit : tone = \"inner\">A</audit>B</audit>" +
                "<audit : tone = \"sibling\">C</audit>" +
                "<audit:mark(message:\"scope-one\") | scope = 1>" +
                "<audit : tone = \"scope-one\" | scope = 1>D</audit>");

            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            new ExecutionStage(ExecutionMode.Persistence, units).Tick(0f);

            var defaultScopeSink = AuditSink.ProcessedContent.Single(item => item.text == "B").sink;
            var scopeOneSink = AuditSink.ProcessedContent.Single(item => item.text == "D").sink;

            Assert.That(AuditSink.ProcessedContent.Select(item => (item.tone, item.text)), Is.EqualTo(new[]
            {
                ("outer", "B"),
                ("sibling", "C"),
                ("scope-one", "D"),
                ("inner", "A")
            }));
            Assert.That(defaultScopeSink, Is.Not.SameAs(scopeOneSink));
            Assert.That(AuditSink.MarkerCalls, Is.EqualTo(new[] { (scopeOneSink, "scope-one") }));
            Assert.That(defaultScopeSink.Tone, Is.EqualTo("default"),
                "The outer and sibling writes must be restored after their blocks finish.");
            Assert.That(scopeOneSink.Tone, Is.EqualTo("default"),
                "Each scoped instance must be restored after its block finishes.");
        }

        [Test]
        public void Execute_ForeignCandidatesAreContentAndInvalidBlocksAreTransparent()
        {
            var document = MarkupTestLayout.Bind(
                "<audit>A<x>B</x>C<other:mark(\"x > y\")></orphan><x.foo>" +
                "<audit : tone=true>D<audit : tone=\"valid\">E</audit></audit>" +
                "<audit:mark(\"one\")><audit:mark(\"two\")></audit>");
            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            new ExecutionStage(ExecutionMode.Persistence, units).Tick(0f);
            Assert.That(string.Concat(AuditSink.ProcessedContent.Select(item => item.text)),
                Is.EqualTo("A<x>B</x>C<other:mark(\"x > y\")></orphan><x.foo>DE"));
            Assert.That(AuditSink.ProcessedContent.Last().tone, Is.EqualTo("valid"));
            Assert.That(AuditSink.MarkerCalls.Select(call => call.message), Is.EqualTo(new[] { "one", "two" }));
            Assert.That(document.Model.Diagnostics.Single().Kind, Is.EqualTo(MarkupParseErrorKind.Contract));
        }

        [Test]
        public void Build_NoInactiveCachedSinkIsScheduledForInvalidInput()
        {
            using var first = ExecutionPlanBuilder.Build(MarkupTestLayout.Bind("<audit>A</audit>"));
            using var invalid = ExecutionPlanBuilder.Build(MarkupTestLayout.Bind("<audit : tone=true>B</audit>"));
            using var unknown = ExecutionPlanBuilder.Build(MarkupTestLayout.Bind("<other>C</other>"));
            using var last = ExecutionPlanBuilder.Build(MarkupTestLayout.Bind("<audit>D</audit>"));
            const ExecutionMode mode = ExecutionMode.Persistence;
            Assert.That(invalid[mode], Is.Empty);
            Assert.That(unknown[mode], Is.Empty);
            Assert.That(last[mode].Single().Sink, Is.Not.SameAs(first[mode].Single().Sink));
        }

        [Test]
        public void SetOriginalText_UsesRegisteredSinksThroughThePublicPipelineEntryPoint()
        {
            ConfigureSettings();

            _pipelineObject = new GameObject("TextPipeline public-use test", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasRenderer));
            _pipelineObject.SetActive(false);
            _pipelineObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var textMesh = _pipelineObject.AddComponent<TMPro.TextMeshProUGUI>();
            textMesh.font = TMPro.TMP_Settings.defaultFontAsset;
            var pipeline = _pipelineObject.AddComponent<TextPipeline>();
            pipeline.textMesh = textMesh;
            pipeline.processTextOnEnable = false;
            _pipelineObject.SetActive(true);

            const string authoringText = "<audit : tone = \"public\">A</audit>";
            var result = pipeline.SetOriginalText(authoringText);

            Assert.That(result, Is.EqualTo(authoringText));
            Assert.That(textMesh.text, Is.EqualTo("A"),
                "The public API must display formal text, with successful markup compacted away.");
            Assert.That(AuditSink.ProcessedContent, Has.Count.EqualTo(1));
            Assert.That(AuditSink.ProcessedContent[0].tone, Is.EqualTo("public"));
            Assert.That(AuditSink.ProcessedContent[0].text, Is.EqualTo("A"));

            var firstInstance = AuditSink.ProcessedContent[0].sink;
            AuditSink.Reset();
            pipeline.SetOriginalText("<audit : tone = \"second\">B</audit>");

            Assert.That(AuditSink.ProcessedContent, Has.Count.EqualTo(1));
            Assert.That(AuditSink.ProcessedContent[0].sink, Is.Not.SameAs(firstInstance));
            Assert.That(AuditSink.ProcessedContent[0].tone, Is.EqualTo("second"));
            Assert.That(AuditSink.ProcessedContent[0].text, Is.EqualTo("B"));
        }

        [Test]
        public void SetOriginalText_PreservesTmpRichTextWhileRemovingPipelineMarkup()
        {
            ConfigureSettings();

            _pipelineObject = new GameObject("TextPipeline rich-text test", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasRenderer));
            _pipelineObject.SetActive(false);
            _pipelineObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var textMesh = _pipelineObject.AddComponent<TextMeshProUGUI>();
            textMesh.font = TMPro.TMP_Settings.defaultFontAsset;
            var pipeline = _pipelineObject.AddComponent<TextPipeline>();
            pipeline.textMesh = textMesh;
            pipeline.processTextOnEnable = false;
            _pipelineObject.SetActive(true);

            const string authoringText = "<audit : tone = \"rich\"><b>A</b></audit>";
            pipeline.SetOriginalText(authoringText);

            Assert.That(textMesh.text, Is.EqualTo("<b>A</b>"));
            Assert.That(textMesh.textInfo.characterCount, Is.EqualTo(1));
            Assert.That(textMesh.textInfo.characterInfo[0].character, Is.EqualTo('A'));
            Assert.That(AuditSink.ProcessedContent.Select(item => (item.tone, item.text)),
                Is.EqualTo(new[] { ("rich", "A") }));
        }

        [Test]
        public void SetOriginalText_RunsConfiguredSourcesBeforeMarkupParsing()
        {
            ConfigureSettings();
            ConfigureSourceSequence(typeof(AuthoringSource));

            _pipelineObject = new GameObject("TextPipeline source test", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasRenderer));
            _pipelineObject.SetActive(false);
            _pipelineObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var textMesh = _pipelineObject.AddComponent<TMPro.TextMeshProUGUI>();
            textMesh.font = TMPro.TMP_Settings.defaultFontAsset;
            var source = _pipelineObject.AddComponent<AuthoringSource>();
            source.ReplacementText = "<audit : tone = \"source\">S</audit>";
            var pipeline = _pipelineObject.AddComponent<TextPipeline>();
            pipeline.textMesh = textMesh;
            pipeline.processTextOnEnable = false;
            _pipelineObject.SetActive(true);

            var result = pipeline.SetOriginalText("unprocessed input");

            Assert.That(result, Is.EqualTo(source.ReplacementText));
            Assert.That(source.Pipeline, Is.SameAs(pipeline));
            Assert.That(textMesh.text, Is.EqualTo("S"));
            Assert.That(AuditSink.ProcessedContent.Select(item => (item.tone, item.text)),
                Is.EqualTo(new[] { ("source", "S") }));
        }

        [Test]
        public void Lifecycle_OnEnableThenStart_ProcessesInitialTextOnlyOnce()
        {
            ConfigureSettings();

            _pipelineObject = new GameObject("TextPipeline lifecycle test", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasRenderer));
            _pipelineObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var textMesh = _pipelineObject.AddComponent<TMPro.TextMeshProUGUI>();
            textMesh.font = TMPro.TMP_Settings.defaultFontAsset;
            var pipeline = _pipelineObject.AddComponent<TextPipeline>();
            pipeline.textMesh = textMesh;
            pipeline.processTextOnEnable = false;

            typeof(TextPipeline).GetField("originalText", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pipeline, "<audit : tone = \"lifecycle\">A</audit>");
            AuditSink.Reset();
            pipeline.processTextOnEnable = true;

            InvokeLifecycleMethod(pipeline, "OnEnable");
            // Unity only calls Start when the component declares it.
            typeof(TextPipeline).GetMethod("Start", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.Invoke(pipeline, null);

            Assert.That(AuditSink.ProcessedContent.Select(item => (item.tone, item.text)),
                Is.EqualTo(new[] { ("lifecycle", "A") }));
        }

        [Test]
        public void Build_CreatesOneInstancePerScopeWithinAParsedDocument()
        {
            var document = MarkupTestLayout.Bind(
                "<audit>A</audit><audit | scope = 0>B</audit><audit | scope = 2>C</audit>");

            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            Assert.That(units[0].Sink, Is.SameAs(units[1].Sink));
            Assert.That(units[2].Sink, Is.Not.SameAs(units[0].Sink));
        }

        [Test]
        public void RegisteredSink_RequiresNoSettingsEntry()
        {
            var document = MarkupTestLayout.Bind("<audit>A</audit>");
            using var plan = ExecutionPlanBuilder.Build(document);
            Assert.That(plan[ExecutionMode.Persistence].Single().Sink, Is.TypeOf<AuditSink>());
        }

        private void ConfigureSettings()
        {
            _testSettings = ScriptableObject.CreateInstance<TextPipelineSettings>();
            SetSettingsInstance(_testSettings);
        }

        private void ConfigureSourceSequence(params Type[] sourceTypes)
        {
            var names = (List<string>)typeof(TextPipelineSettings)
                .GetField("sourceSequenceTypeNames", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(_testSettings);
            names.AddRange(sourceTypes.Select(type => type.AssemblyQualifiedName));
        }

        private static void InvokeLifecycleMethod(TextPipeline pipeline, string methodName)
        {
            typeof(TextPipeline).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(pipeline, null);
        }

        private static TextPipelineSettings GetSettingsInstance()
        {
            return (TextPipelineSettings)typeof(TextPipelineSettings)
                .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
        }

        private static void SetSettingsInstance(TextPipelineSettings settings)
        {
            typeof(TextPipelineSettings)
                .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, settings);
        }
    }
}
