using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace TextPipeline.Editor.Tests
{
    /// <summary>
    /// Exercises host edge cases (inactive child sources, null PreProcess return, unregistered source errors,
    /// reentrant PreProcess updates, compatibility authoring paths, 3D TextMeshPro, volumetric 8-vertex Freeze,
    /// and SettingsBaker occupied-path protection).
    /// </summary>
    public sealed class HostAndSettingsEdgeCaseTests
    {
        [Markup("hostedge")]
        public sealed class HostEdgeSink : TextSink
        {
            public static readonly List<(string tag, string text)> Runs = new();

            [MarkupProperty("tag", MarkupDataType.String)]
            public string Tag { get; set; } = "default";

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                var chars = new char[segment.CharacterCount];
                int i = 0;
                foreach (ref var ch in segment) chars[i++] = ch.character;
                Runs.Add(((string)segment.Config["tag"], new string(chars)));
                context.TryComplete(segment);
            }
        }

        private sealed class StepOneNullOrPrefixSource : MonoBehaviour, ITextSource
        {
            public bool ReturnNull;
            public string Prefix = "[1]";
            public ITextPipeline Pipeline { get; private set; }
            ITextPipeline ITextSource.TextPipeline { set => Pipeline = value; }

            public string PreProcess(string text) => ReturnNull ? null : Prefix + text;
        }

        private sealed class StepTwoInactiveChildSource : MonoBehaviour, ITextSource
        {
            public string ObservedInput;
            public string WrapTag = "child";
            public ITextPipeline Pipeline { get; private set; }
            ITextPipeline ITextSource.TextPipeline { set => Pipeline = value; }

            public string PreProcess(string text)
            {
                ObservedInput = text;
                return $"<hostedge : tag = \"{WrapTag}\">{text}OK</hostedge>";
            }
        }

        private sealed class UnregisteredSource : MonoBehaviour, ITextSource
        {
            public ITextPipeline TextPipeline { set { } }
            public string PreProcess(string text) => text;
        }

        private sealed class ReentrantPreProcessSource : MonoBehaviour, ITextSource
        {
            public ITextPipeline Pipeline { get; private set; }
            public string ReentrantPayload;
            private bool _triggered;

            ITextPipeline ITextSource.TextPipeline { set => Pipeline = value; }

            public string PreProcess(string text)
            {
                if (!_triggered && !string.IsNullOrEmpty(ReentrantPayload))
                {
                    _triggered = true;
                    Pipeline.SetOriginalText(ReentrantPayload);
                }
                return text;
            }
        }

        private sealed class UppercaseHeroPreprocessor : ITextPreprocessor
        {
            public string PreprocessText(string text) => text?.Replace("hero", "HERO");
        }

        private sealed class LengthExpandingPreprocessor : ITextPreprocessor
        {
            public string PreprocessText(string text) => text?.Replace("[H]", "<b>Hero</b>");
        }

        private static readonly FieldInfo SettingsInstanceField = typeof(TextPipelineSettings)
            .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly FieldInfo SourceSequenceField = typeof(TextPipelineSettings)
            .GetField("sourceSequenceTypeNames", BindingFlags.Instance | BindingFlags.NonPublic);

        private TextPipelineSettings _previousSettings;
        private TextPipelineSettings _testSettings;
        private readonly List<GameObject> _createdObjects = new();

        [SetUp]
        public void SetUp()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(HostEdgeSink).Assembly });
            HostEdgeSink.Runs.Clear();
            _previousSettings = (TextPipelineSettings)SettingsInstanceField.GetValue(null);
            _testSettings = ScriptableObject.CreateInstance<TextPipelineSettings>();
            SettingsInstanceField.SetValue(null, _testSettings);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
            _createdObjects.Clear();
            SettingsInstanceField.SetValue(null, _previousSettings);
            if (_testSettings != null)
                UnityEngine.Object.DestroyImmediate(_testSettings);
        }

        private void ConfigureSources(params Type[] sourceTypes)
        {
            var list = (List<string>)SourceSequenceField.GetValue(_testSettings);
            list.Clear();
            list.AddRange(sourceTypes.Select(t => t.AssemblyQualifiedName));
            typeof(TextPipelineSettings).GetMethod("ClearCache", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(_testSettings, null);
        }

        private ITextPipeline CreateHostWithHierarchy(bool useUgui, Action<GameObject> setupBeforeActivate = null)
        {
            var root = new GameObject("HostEdgeTestRoot", typeof(RectTransform), typeof(Canvas));
            _createdObjects.Add(root);
            root.SetActive(false);
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(400, 200);

            ITextPipeline host;
            if (useUgui)
            {
                var ugui = root.AddComponent<TextPipelineUGUI>();
                ugui.font = TMP_Settings.defaultFontAsset;
                ugui.processTextOnEnable = false;
                host = ugui;
            }
            else
            {
                var tmp = root.AddComponent<TextMeshProUGUI>();
                tmp.font = TMP_Settings.defaultFontAsset;
                var attached = root.AddComponent<TextPipeline>();
                attached.textMesh = tmp;
                attached.processTextOnEnable = false;
                host = attached;
            }

            setupBeforeActivate?.Invoke(root);
            root.SetActive(true);
            return host;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SourceChain_DiscoversInactiveChildSource_OrdersSequence_AndNormalizesNullReturn(bool useUgui)
        {
            ConfigureSources(typeof(StepOneNullOrPrefixSource), typeof(StepTwoInactiveChildSource));
            StepOneNullOrPrefixSource stepOne = null;
            StepTwoInactiveChildSource stepTwo = null;

            var host = CreateHostWithHierarchy(useUgui, root =>
            {
                stepOne = root.AddComponent<StepOneNullOrPrefixSource>();
                stepOne.ReturnNull = true;

                var inactiveChild = new GameObject("InactiveSourceChild");
                inactiveChild.SetActive(false);
                inactiveChild.transform.SetParent(root.transform, false);
                stepTwo = inactiveChild.AddComponent<StepTwoInactiveChildSource>();
            });

            host.SetOriginalText("ignored");
            Assert.That(stepOne.Pipeline, Is.SameAs(host));
            Assert.That(stepTwo.Pipeline, Is.SameAs(host));
            Assert.That(stepTwo.ObservedInput, Is.EqualTo(string.Empty),
                "Null returned by an earlier ITextSource must be normalized to string.Empty.");
            Assert.That(host.textMesh.text, Is.EqualTo("OK"));
            CollectionAssert.AreEqual(new[] { ("child", "OK") }, HostEdgeSink.Runs);

            HostEdgeSink.Runs.Clear();
            stepOne.ReturnNull = false;
            stepOne.Prefix = "P:";
            host.SetOriginalText("X");
            Assert.That(host.textMesh.text, Is.EqualTo("P:XOK"));
            CollectionAssert.AreEqual(new[] { ("child", "P:XOK") }, HostEdgeSink.Runs);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnregisteredSource_ThrowsKeyNotFoundException_OnBothHosts(bool useUgui)
        {
            var host = CreateHostWithHierarchy(useUgui, root => root.AddComponent<UnregisteredSource>());
            Assert.Throws<KeyNotFoundException>(() => host.SetOriginalText("hello"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReentrantSetOriginalText_InsideSourcePreProcess_SkipsStaleBuildAndAppliesLatest(bool useUgui)
        {
            ConfigureSources(typeof(ReentrantPreProcessSource));
            ReentrantPreProcessSource source = null;

            var host = CreateHostWithHierarchy(useUgui, root =>
            {
                source = root.AddComponent<ReentrantPreProcessSource>();
                source.ReentrantPayload = "<hostedge : tag = \"latest\">NEW</hostedge>";
            });

            host.SetOriginalText("<hostedge : tag = \"stale\">OLD</hostedge>");
            if (useUgui)
            {
                // UGUI defers reentrant updates to LateUpdate while preventing the stale parse from running.
                Assert.That(HostEdgeSink.Runs, Is.Empty);
                typeof(TextPipelineUGUI).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(host, null);
            }

            Assert.That(host.OriginalText, Is.EqualTo("<hostedge : tag = \"latest\">NEW</hostedge>"));
            Assert.That(host.textMesh.text, Is.EqualTo("NEW"));
            CollectionAssert.AreEqual(new[] { ("latest", "NEW") }, HostEdgeSink.Runs);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessingFlags_PreOnly_AndPostOnly_IsolatePipelineStages(bool useUgui)
        {
            ConfigureSources(typeof(StepOneNullOrPrefixSource), typeof(StepTwoInactiveChildSource));
            var host = CreateHostWithHierarchy(useUgui, root =>
            {
                var s1 = root.AddComponent<StepOneNullOrPrefixSource>();
                s1.Prefix = "PRE_";
                root.AddComponent<StepTwoInactiveChildSource>();
            });

            // Pre-processing only: sources expand tags, but postprocessor leaves markup literal untouched.
            host.SetOriginalText("RAW", withPreProcessing: true, withPostProcessing: false);
            Assert.That(host.textMesh.text, Is.EqualTo("<hostedge : tag = \"child\">PRE_RAWOK</hostedge>"));
            Assert.That(HostEdgeSink.Runs, Is.Empty);

            // Post-processing only: sources are bypassed, explicit markup in input is parsed and executed.
            host.SetOriginalText("<hostedge : tag = \"direct\">POST</hostedge>",
                withPreProcessing: false, withPostProcessing: true);
            Assert.That(host.textMesh.text, Is.EqualTo("POST"));
            CollectionAssert.AreEqual(new[] { ("direct", "POST") }, HostEdgeSink.Runs);
        }

        [Test]
        public void TextPipelineUGUI_CompatibilityFallback_LengthPreservingPreprocessorWorks_WhileLengthChangingThrows()
        {
            var label = (TextPipelineUGUI)CreateHostWithHierarchy(useUgui: true);
            label.textPreprocessor = new UppercaseHeroPreprocessor();
            Assert.That(label.CanParseAuthoring, Is.False);

            int renderCallbacks = 0;
            void CountLayouts(TMP_TextInfo _) => ++renderCallbacks;
            label.OnPreRenderText += CountLayouts;
            try
            {
                label.SetOriginalText("Hi <hostedge : tag = \"prep\">hero</hostedge>!");
            }
            finally
            {
                label.OnPreRenderText -= CountLayouts;
            }

            // Compatibility path performs two ForceMeshUpdate passes (authoring + formal).
            Assert.That(renderCallbacks, Is.EqualTo(2));
            Assert.That(label.text, Is.EqualTo("Hi hero!"));
            CollectionAssert.AreEqual(new[] { ("prep", "HERO") }, HostEdgeSink.Runs);

            // A TMP ITextPreprocessor that changes string length shifts TMP_CharacterInfo.index relative to
            // authoringText and is rejected by TextInfoMarkupParser rather than silently misbinding ranges.
            HostEdgeSink.Runs.Clear();
            label.textPreprocessor = new LengthExpandingPreprocessor();
            Assert.Throws<ArgumentException>(() =>
                label.SetOriginalText("Hi <hostedge : tag = \"bad\">[H]</hostedge>!"));
            Assert.That(HostEdgeSink.Runs, Is.Empty);
        }

        [Test]
        public void TextPipelineUGUI_CompatibilityFallback_LinkedOverflow_SucceedsWithinPrimaryBox_AndCharacterizesOverflowBoundary()
        {
            var label = (TextPipelineUGUI)CreateHostWithHierarchy(useUgui: true);
            label.enableWordWrapping = true;
            label.fontSize = 20;

            var linkedGo = new GameObject("LinkedOverflowTarget", typeof(RectTransform));
            linkedGo.transform.SetParent(label.transform, false);
            var linkedTmp = linkedGo.AddComponent<TextMeshProUGUI>();
            linkedTmp.font = TMP_Settings.defaultFontAsset;
            linkedTmp.fontSize = 20;
            linkedTmp.rectTransform.sizeDelta = new Vector2(400, 200);

            label.overflowMode = TextOverflowModes.Linked;
            label.linkedTextComponent = linkedTmp;
            Assert.That(label.CanParseAuthoring, Is.False);

            // Case 1: Linked mode when authoring text fits within primary box runs two-pass compatibility path cleanly.
            label.rectTransform.sizeDelta = new Vector2(500, 200);
            label.SetOriginalText("<hostedge : tag = \"linked-fit\">Fits primary</hostedge>");
            Assert.That(label.text, Is.EqualTo("Fits primary"));
            CollectionAssert.AreEqual(new[] { ("linked-fit", "Fits primary") }, HostEdgeSink.Runs);

            // Case 2: When authoring text overflows into linkedTextComponent after the opening tag, removing the
            // opening tag pulls additional overflow characters back into primary.textInfo in pass 2, which
            // strict Bind rejects with ArgumentException (character count mismatch).
            HostEdgeSink.Runs.Clear();
            label.rectTransform.sizeDelta = new Vector2(180, 30);
            Assert.Throws<ArgumentException>(() =>
                label.SetOriginalText("<hostedge>Overflowing words into linked box</hostedge>"));
            Assert.That(HostEdgeSink.Runs, Is.Empty);
        }

        [Test]
        public void AttachedTextPipeline_Supports3DTextMeshPro_AndOnValidateInitializesEmptyOriginalTextOnly()
        {
            var go = new GameObject("3DTextPipelineHost");
            _createdObjects.Add(go);
            var tmp3d = go.AddComponent<TextMeshPro>();
            tmp3d.font = TMP_Settings.defaultFontAsset;
            tmp3d.text = "Initial 3D Text";

            go.SetActive(false);
            var pipeline = go.AddComponent<TextPipeline>();
            pipeline.processTextOnEnable = false;

            var onValidate = typeof(TextPipeline).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            onValidate.Invoke(pipeline, null);
            Assert.That(pipeline.textMesh, Is.SameAs(tmp3d));
            Assert.That(pipeline.OriginalText, Is.EqualTo("Initial 3D Text"));

            go.SetActive(true);
            pipeline.SetOriginalText("<hostedge : tag = \"3d\">Mesh3D</hostedge>");
            Assert.That(tmp3d.text, Is.EqualTo("Mesh3D"));
            CollectionAssert.AreEqual(new[] { ("3d", "Mesh3D") }, HostEdgeSink.Runs);

            // OnValidate must not overwrite non-empty OriginalText with the stripped display text.
            onValidate.Invoke(pipeline, null);
            Assert.That(pipeline.OriginalText, Is.EqualTo("<hostedge : tag = \"3d\">Mesh3D</hostedge>"));
        }

        [Test]
        public void TextRenderState_VolumetricCharacterFreezesEightVertices_AndRejectsOutOfBoundsGlyphMapping()
        {
            var go = new GameObject("VolumetricHost");
            _createdObjects.Add(go);
            var tmp3d = go.AddComponent<TextMeshPro>();
            tmp3d.font = TMP_Settings.defaultFontAsset;
            tmp3d.text = "V";
            tmp3d.ForceMeshUpdate();

            typeof(TMP_Text).GetField("m_isVolumetricText", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(tmp3d, true);
            Assert.That(tmp3d.isVolumetricText, Is.True);

            var liveInfo = tmp3d.textInfo;
            liveInfo.characterCount = 1;
            liveInfo.materialCount = 1;
            liveInfo.characterInfo = new[]
            {
                new TMP_CharacterInfo
                {
                    character = 'V',
                    isVisible = true,
                    elementType = TMP_TextElementType.Character,
                    materialReferenceIndex = 0,
                    vertexIndex = 0
                }
            };
            liveInfo.meshInfo = new[]
            {
                new TMP_MeshInfo
                {
                    vertexCount = 8,
                    vertices = new Vector3[8],
                    colors32 = new Color32[8],
                    uvs0 = new Vector2[8],
                    uvs2 = new Vector2[8]
                }
            };

            var sink = new HostEdgeSink();
            var seg = new TextSegment(sink, 0, new Dictionary<string, object>(), new TextInfoRange(liveInfo, 0, 1));
            using (var render = new TextRenderState(liveInfo))
            {
                for (int v = 0; v < 8; v++)
                    liveInfo.meshInfo[0].vertices[v] = new Vector3(v + 1, 0, 0);
                render.Freeze(seg, TextChannels.Vertices, 0, 1);

                for (int v = 0; v < 8; v++)
                    liveInfo.meshInfo[0].vertices[v] = Vector3.zero;
                render.Restore();

                // Both front (0..3) and back (4..7) volumetric vertices must be restored from frozen baseline.
                Assert.That(liveInfo.meshInfo[0].vertices[3].x, Is.EqualTo(4f));
                Assert.That(liveInfo.meshInfo[0].vertices[7].x, Is.EqualTo(8f));
            }

            // If vertexCount is only 4 while volumetric requires 8, Freeze throws InvalidOperationException.
            liveInfo.meshInfo = new[]
            {
                new TMP_MeshInfo
                {
                    vertexCount = 4,
                    vertices = new Vector3[4],
                    colors32 = new Color32[4],
                    uvs0 = new Vector2[4],
                    uvs2 = new Vector2[4]
                }
            };
            using (var shortRender = new TextRenderState(liveInfo))
            {
                Assert.Throws<InvalidOperationException>(() =>
                    shortRender.Freeze(seg, TextChannels.Vertices, 0, 1));
            }
        }

        [Test]
        public void SettingsBaker_ThrowsWhenDefaultPathOccupiedByForeignAsset_AndImportFromNullThrows()
        {
            Assert.Throws<ArgumentNullException>(() => TextPipelineProjectSettings.instance.ImportFrom(null));

            var projectSettings = TextPipelineProjectSettings.instance;
            var savedSettingsJson = EditorJsonUtility.ToJson(projectSettings);
            var existingBaked = Resources.Load<TextPipelineSettings>(TextPipelineSettings.ResourceName);
            string existingPath = existingBaked != null ? AssetDatabase.GetAssetPath(existingBaked) : null;
            byte[] existingBytes = !string.IsNullOrEmpty(existingPath) && File.Exists(existingPath)
                ? File.ReadAllBytes(existingPath)
                : null;
            byte[] existingMeta = !string.IsNullOrEmpty(existingPath) && File.Exists(existingPath + ".meta")
                ? File.ReadAllBytes(existingPath + ".meta")
                : null;

            try
            {
                if (!string.IsNullOrEmpty(existingPath))
                    AssetDatabase.DeleteAsset(existingPath);

                if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                    AssetDatabase.CreateFolder("Assets", "Resources");

                var foreign = new TextAsset("occupying settings slot");
                AssetDatabase.CreateAsset(foreign, TextPipelineSettingsBaker.DefaultAssetPath);

                var ex = Assert.Throws<BuildFailedException>(() => TextPipelineSettingsBaker.Bake());
                StringAssert.Contains("已被其他资产占用", ex.Message);
            }
            finally
            {
                AssetDatabase.DeleteAsset(TextPipelineSettingsBaker.DefaultAssetPath);
                EditorJsonUtility.FromJsonOverwrite(savedSettingsJson, projectSettings);
                projectSettings.SaveSettings();
                if (existingBytes != null && !string.IsNullOrEmpty(existingPath))
                {
                    File.WriteAllBytes(existingPath, existingBytes);
                    if (existingMeta != null)
                        File.WriteAllBytes(existingPath + ".meta", existingMeta);
                    AssetDatabase.Refresh();
                }
                else
                {
                    TextPipelineSettingsBaker.Bake();
                }
            }
        }
    }
}
