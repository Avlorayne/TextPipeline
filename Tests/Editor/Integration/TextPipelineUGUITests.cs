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
    public sealed class TextPipelineUGUITests
    {
        [Markup("ugi")]
        public sealed class ProbeSink : TextSink
        {
            public static readonly List<(ProbeSink sink, string label, string text)> Runs = new();
            public static Action OnRun;

            [MarkupProperty("label", MarkupDataType.String)]
            public string Label { get; set; } = "default";


            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                var characters = new char[segment.CharacterCount];
                int index = 0;
                foreach (ref var glyph in segment) characters[index++] = glyph.character;
                Runs.Add((this, (string)segment.Config["label"], new string(characters)));
                OnRun?.Invoke();
                context.TryComplete(segment);
            }
        }

        public sealed class PrefixSource : MonoBehaviour, ITextSource
        {
            public ITextPipeline Pipeline { get; private set; }
            public string Prefix;

            ITextPipeline ITextSource.TextPipeline
            {
                set => Pipeline = value;
            }

            public string PreProcess(string input) => Prefix + input;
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
            ((List<string>)typeof(TextPipelineSettings)
                .GetField("sourceSequenceTypeNames", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(_settings)).Add(typeof(PrefixSource).AssemblyQualifiedName);
            SettingsField.SetValue(null, _settings);
            MarkupRegistry.RegisterMarkups(new[] { typeof(ProbeSink).Assembly });
            ProbeSink.Runs.Clear();
            ProbeSink.OnRun = null;
        }

        [TearDown]
        public void TearDown()
        {
            ProbeSink.OnRun = null;
            if (_object != null) UnityEngine.Object.DestroyImmediate(_object);
            SettingsField.SetValue(null, _previousSettings);
            UnityEngine.Object.DestroyImmediate(_settings);
        }

        [Test]
        public void Setter_ThroughTmpReference_ProcessesRichTextWithoutAnExtraComponent()
        {
            var pipeline = CreatePipeline();
            TMP_Text label = pipeline;
            const string input = "<ugi : label = \"rich\"><b>A</b></ugi>";
            label.text = input;

            Assert.That(pipeline.OriginalText, Is.EqualTo(input));
            Assert.That(label.text, Is.EqualTo("<b>A</b>"));
            Assert.That(label.textInfo.characterCount, Is.EqualTo(1));
            Assert.That(ProbeSink.Runs.Select(run => (run.label, run.text)), Is.EqualTo(new[] { ("rich", "A") }));
            Assert.That(_object.GetComponent<TextPipeline>(), Is.Null);
            Assert.That(_object.GetComponents<TMP_Text>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void Setter_PreservesTmpInputStateBeforeActivation_AndProcessesOnlyLatestRequest()
        {
            var pipeline = CreatePipeline(active: false);
            TMP_Text label = pipeline;
            label.SetText(new[] { 'X' });
            label.havePropertiesChanged = false;
            label.text = "<ugi>A</ugi>";
            label.text = "<ugi>B</ugi>";

            Assert.That(label.text, Is.EqualTo("<ugi>B</ugi>"));
            Assert.That(label.havePropertiesChanged, Is.True);
            Assert.That(typeof(TMP_Text).GetField("m_inputSource", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(label).ToString(), Is.EqualTo("TextString"));
            Assert.That(ProbeSink.Runs, Is.Empty);

            _object.SetActive(true);
            Assert.That(label.text, Is.EqualTo("B"));
            Assert.That(ProbeSink.Runs.Select(run => run.text), Is.EqualTo(new[] { "B" }));
            InvokeLateUpdate(pipeline);
            Assert.That(ProbeSink.Runs, Has.Count.EqualTo(1));
        }

        [Test]
        public void Setter_RepeatedInput_RebuildsDefaultScopeAndEffects()
        {
            var pipeline = CreatePipeline();
            pipeline.text = "<ugi : label = \"first\">A</ugi>";
            var sink = ProbeSink.Runs[0].sink;
            pipeline.text = "<ugi : label = \"second\">A</ugi>";
            pipeline.text = "<ugi : label = \"second\">A</ugi>";
            Assert.That(ProbeSink.Runs.Select(run => run.label), Is.EqualTo(new[] { "first", "second", "second" }));
            Assert.That(ProbeSink.Runs[1].sink, Is.Not.SameAs(sink));
            Assert.That(ProbeSink.Runs[2].sink, Is.Not.SameAs(ProbeSink.Runs[1].sink));
        }

        [Test]
        public void SourceAndRefresh_UseMotherText_AndHonourProcessingFlags()
        {
            var pipeline = CreatePipeline(active: false);
            var source = _object.AddComponent<PrefixSource>();
            source.Prefix = "<ugi : label = \"source\">";
            _object.SetActive(true);
            pipeline.text = "S</ugi>";
            Assert.That(source.Pipeline, Is.SameAs(pipeline));
            Assert.That(pipeline.text, Is.EqualTo("S"));
            pipeline.Refresh();
            Assert.That(ProbeSink.Runs.Select(run => run.text), Is.EqualTo(new[] { "S", "S" }));
            pipeline.SetOriginalText("unprocessed", false, false);
            Assert.That(pipeline.text, Is.EqualTo("unprocessed"));
            Assert.That(ProbeSink.Runs, Has.Count.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TemporaryTexts_TracksOnlyTheLatestPreprocessingPass(bool useUgui)
        {
            var host = CreateHost(useUgui, active: false);
            var source = _object.AddComponent<PrefixSource>();
            source.Prefix = "source: ";
            _object.SetActive(true);

            host.SetOriginalText("first");
            AssertTemporaryTexts(host, ("First Text", "first"), (nameof(PrefixSource), "source: first"));

            host.SetOriginalText("second");
            AssertTemporaryTexts(host, ("First Text", "second"), (nameof(PrefixSource), "source: second"));

            host.Refresh();
            AssertTemporaryTexts(host, ("First Text", "second"), (nameof(PrefixSource), "source: second"));

            host.SetOriginalText("raw", withPreProcessing: false);
            AssertTemporaryTexts(host, ("First Text", "raw"));
        }

        private static void AssertTemporaryTexts(ITextPipeline host, params (string tool, string text)[] expected)
        {
            using var serializedHost = new UnityEditor.SerializedObject((Component)host);
            var results = serializedHost.FindProperty("temporaryTexts");
            var actual = Enumerable.Range(0, results.arraySize).Select(index =>
            {
                var row = results.GetArrayElementAtIndex(index);
                return (row.FindPropertyRelative("pipelineTool").stringValue,
                    row.FindPropertyRelative("result").stringValue);
            });
            Assert.That(actual, Is.EqualTo(expected));
        }

        [Test]
        public void DisabledSetter_IsAppliedOnEnableEvenWhenAutomaticReprocessingIsOff()
        {
            var pipeline = CreatePipeline();
            pipeline.text = "<ugi>A</ugi>";
            pipeline.enabled = false;
            pipeline.text = "<ugi>B</ugi>";
            Assert.That(ProbeSink.Runs, Has.Count.EqualTo(1));
            pipeline.enabled = true;
            Assert.That(pipeline.text, Is.EqualTo("B"));
            Assert.That(ProbeSink.Runs.Select(run => run.text), Is.EqualTo(new[] { "A", "B" }));
        }

        [Test]
        public void ReentrantSinkInput_IsDeferredWithoutOverwritingTheCurrentParse()
        {
            var pipeline = CreatePipeline();
            ProbeSink.OnRun = () =>
            {
                ProbeSink.OnRun = null;
                pipeline.text = "<ugi>B</ugi>";
            };
            pipeline.text = "<ugi>A</ugi>";
            Assert.That(ProbeSink.Runs.Select(run => run.text), Is.EqualTo(new[] { "A" }));
            Assert.That(pipeline.OriginalText, Is.EqualTo("<ugi>B</ugi>"));
            InvokeLateUpdate(pipeline);
            Assert.That(pipeline.text, Is.EqualTo("B"));
            Assert.That(ProbeSink.Runs.Select(run => run.text), Is.EqualTo(new[] { "A", "B" }));
        }

        [Test]
        public void NullInput_ClearsText_AndRefreshDoesNotReportAMotherTextChange()
        {
            var pipeline = CreatePipeline();
            var changes = new List<string>();
            pipeline.OnOriginalTextChange += changes.Add;
            pipeline.text = "A";
            pipeline.Refresh();
            pipeline.text = null;
            Assert.That(pipeline.OriginalText, Is.Empty);
            Assert.That(pipeline.text, Is.Empty);
            Assert.That(pipeline.textInfo.characterCount, Is.Zero);
            Assert.That(changes, Is.EqualTo(new[] { "A", string.Empty }));
        }

        [Test]
        public void Inspector_BindsTextInputToMotherTextAndRestoresPreviewOnUndo()
        {
            var pipeline = CreatePipeline();
            const string original = "<ugi : label = \"original\">A</ugi>";
            pipeline.text = original;
            var editor = UnityEditor.Editor.CreateEditor(pipeline);
            try
            {
                Assert.That(editor.GetType().Name, Is.EqualTo("TextPipelineUGUIEditor"));
                var textProperty = (UnityEditor.SerializedProperty)editor.GetType()
                    .GetField("m_TextProp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);
                Assert.That(textProperty.propertyPath, Is.EqualTo("originalText"));
                Assert.That(textProperty.stringValue, Is.EqualTo(original));
                Assert.That(editor.serializedObject.FindProperty("m_text").stringValue, Is.EqualTo("A"));

                UnityEditor.Undo.RecordObject(pipeline, "Change mother text");
                pipeline.text = "<ugi>B</ugi>";
                UnityEditor.Undo.FlushUndoRecordObjects();
                UnityEditor.Undo.PerformUndo();
                Assert.That(pipeline.OriginalText, Is.EqualTo(original));
                Assert.That(pipeline.text, Is.EqualTo("A"));
                Assert.That(pipeline.textInfo.characterInfo[0].character, Is.EqualTo('A'));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
                UnityEditor.Undo.ClearUndo(pipeline);
            }
        }

        private const string MixedMarkup = "<b>A</b><unknown><ugi>Hello</ugi></unknown>";

        [Test]
        public void Analyse_ProjectsRegisteredBlockAfterTmpRichTextAndForeignMarkup()
        {
            var label = CreateAuthoringLabel();
            _object.SetActive(true);
            label.text = MixedMarkup;
            label.ForceMeshUpdate();
            var model = TextInfoMarkupParser.Analyse(MixedMarkup, label.textInfo).Model;
            Assert.That(model.Tree.Input, Is.EqualTo("A<unknown><ugi>Hello</ugi></unknown>"));
            Assert.That(model.Diagnostics, Is.Empty);
            Assert.That(model.GetSpan(model.Tree.Nodes.OfType<BlockNode>().Single(n => n.Markup == "ugi")).ToString(),
                Is.EqualTo("[10,15)"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Hosts_BindAfterTmpRichTextAndPassThroughForeignMarkup(bool useUgui)
        {
            var host = CreateHost(useUgui);
            host.SetOriginalText(MixedMarkup);
            Assert.That(host.textMesh.text, Is.EqualTo("<b>A</b><unknown>Hello</unknown>"));
            Assert.That(ProbeSink.Runs.Single().text, Is.EqualTo("Hello"));

            ProbeSink.Runs.Clear();
            host.SetOriginalText("<ugi><b>A</b></ugi>");
            Assert.That(host.textMesh.text, Is.EqualTo("<b>A</b>"));
            Assert.That(host.textMesh.textInfo.characterInfo[0].style & FontStyles.Bold, Is.EqualTo(FontStyles.Bold));
            Assert.That(ProbeSink.Runs.Single().text, Is.EqualTo("A"));

            ProbeSink.Runs.Clear();
            host.SetOriginalText("<ugi : label=true>A</ugi>");
            Assert.That(host.textMesh.text, Is.EqualTo("A"));
            Assert.That(ProbeSink.Runs, Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Hosts_DoNotSliceAcrossRichTextInsideAMarker(bool useUgui)
        {
            var host = CreateHost(useUgui);
            const string input = "<wa<b>ve>A</b></wave>";
            host.SetOriginalText(input, false, false);
            var layout = host.textMesh.textInfo;
            string stream = MarkupTestLayout.GetText(layout);
            TestContext.WriteLine(stream + " indices " +
                string.Join(",", layout.characterInfo.Take(layout.characterCount).Select(c => c.index)));
            Assert.That(stream, Is.EqualTo("<wave>A</wave>"));
            Assert.That(layout.characterInfo[2].index + layout.characterInfo[2].stringLength, Is.EqualTo(3));
            Assert.That(layout.characterInfo[3].index, Is.EqualTo(6));
            Assert.That(() => host.SetOriginalText(input), Throws.ArgumentException.With.Message.Contains("mapping"));
            Assert.That(host.textMesh.text, Is.EqualTo(input));
            Assert.That(ProbeSink.Runs, Is.Empty);
        }

        private TextMeshProUGUI CreateAuthoringLabel()
        {
            _object = new GameObject("TextPipeline test", typeof(RectTransform), typeof(Canvas));
            _object.SetActive(false);
            _object.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var text = _object.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            return text;
        }

        private ITextPipeline CreateHost(bool useUgui, bool active = true)
        {
            if (useUgui) return CreatePipeline(active);
            var text = CreateAuthoringLabel();
            var pipeline = _object.AddComponent<TextPipeline>();
            pipeline.textMesh = text;
            pipeline.processTextOnEnable = false;
            if (active) _object.SetActive(true);
            return pipeline;
        }

        private TextPipelineUGUI CreatePipeline(bool active = true)
        {
            _object = new GameObject("TextPipelineUGUI test", typeof(RectTransform), typeof(Canvas));
            _object.SetActive(false);
            _object.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var pipeline = _object.AddComponent<TextPipelineUGUI>();
            pipeline.font = TMP_Settings.defaultFontAsset;
            pipeline.processTextOnEnable = false;
            if (active) _object.SetActive(true);
            return pipeline;
        }

        private static void InvokeLateUpdate(TextPipelineUGUI pipeline)
            => typeof(TextPipelineUGUI).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(pipeline, null);
    }
}
