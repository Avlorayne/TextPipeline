using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace TextPipeline.Editor.Tests
{
    public sealed class TextPipelineSettingsBakeTests
    {
        public sealed class FirstSource : ITextSource
        {
            public ITextPipeline TextPipeline { private get; set; }
            public string PreProcess(string text) => text;
        }

        public sealed class SecondSource : ITextSource
        {
            public ITextPipeline TextPipeline { private get; set; }
            public string PreProcess(string text) => text;
        }

        private TextPipelineProjectSettings settings;
        private string settingsJson;
        private byte[] settingsFile;
        private TextPipelineSettings originalAsset;
        private string originalAssetJson;
        private string bakedPath;
        private const string DuplicateFolder = "Assets/TextPipelineSettingsBakeTests";

        [SetUp]
        public void SetUp()
        {
            settings = TextPipelineProjectSettings.instance;
            settingsJson = EditorJsonUtility.ToJson(settings);
            settingsFile = File.Exists(TextPipelineProjectSettings.SettingsPath)
                ? File.ReadAllBytes(TextPipelineProjectSettings.SettingsPath) : null;
            originalAsset = Resources.Load<TextPipelineSettings>(TextPipelineSettings.ResourceName);
            if (originalAsset != null) originalAssetJson = EditorJsonUtility.ToJson(originalAsset);
            bakedPath = AssetDatabase.GetAssetPath(TextPipelineSettingsBaker.Bake());
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(DuplicateFolder);
            if (originalAsset == null) AssetDatabase.DeleteAsset(bakedPath);
            else
            {
                EditorJsonUtility.FromJsonOverwrite(originalAssetJson, originalAsset);
                EditorUtility.SetDirty(originalAsset);
                AssetDatabase.SaveAssetIfDirty(originalAsset);
            }
            EditorJsonUtility.FromJsonOverwrite(settingsJson, settings);
            if (settingsFile == null) File.Delete(TextPipelineProjectSettings.SettingsPath);
            else File.WriteAllBytes(TextPipelineProjectSettings.SettingsPath, settingsFile);
        }

        [Test]
        public void Bake_ResourceContainsConfiguredOrder_AndPreservesGuid()
        {
            ConfigureSources(typeof(SecondSource), typeof(FirstSource));
            var guid = AssetDatabase.AssetPathToGUID(bakedPath);
            var baked = TextPipelineSettingsBaker.Bake();
            Assert.That(Resources.Load<TextPipelineSettings>(TextPipelineSettings.ResourceName), Is.SameAs(baked));
            Assert.That(baked.TextSources[typeof(SecondSource)], Is.EqualTo(0));
            Assert.That(baked.TextSources[typeof(FirstSource)], Is.EqualTo(1));
            TextPipelineSettingsBaker.Bake();
            Assert.That(AssetDatabase.AssetPathToGUID(bakedPath), Is.EqualTo(guid));
        }

        [Test]
        public void Bake_AfterOrderChange_InvalidatesPreviouslyReadCache()
        {
            ConfigureSources(typeof(FirstSource), typeof(SecondSource));
            var baked = TextPipelineSettingsBaker.Bake();
            Assert.That(baked.TextSources[typeof(FirstSource)], Is.EqualTo(0));
            ConfigureSources(typeof(SecondSource), typeof(FirstSource));
            TextPipelineSettingsBaker.Bake();
            Assert.That(baked.TextSources[typeof(FirstSource)], Is.EqualTo(1));
        }

        [Test]
        public void BuildPreprocessor_BakesLatestProjectSettings()
        {
            ConfigureSources(typeof(SecondSource));
            new TextPipelineSettingsBaker().OnPreprocessBuild(null);
            var baked = Resources.Load<TextPipelineSettings>(TextPipelineSettings.ResourceName);
            Assert.That(baked.TextSources.Count, Is.EqualTo(1));
            Assert.That(baked.TextSources[typeof(SecondSource)], Is.EqualTo(0));
            StringAssert.Contains(typeof(SecondSource).FullName,
                File.ReadAllText(TextPipelineProjectSettings.SettingsPath));
        }

        [Test]
        public void FirstBake_MigratesLegacyResourceOrder()
        {
            ConfigureSources(typeof(SecondSource), typeof(FirstSource));
            TextPipelineSettingsBaker.Bake();
            ConfigureSources();
            var serialized = new SerializedObject(settings);
            serialized.FindProperty("initialized").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var baked = TextPipelineSettingsBaker.Bake();
            Assert.That(baked.TextSources[typeof(SecondSource)], Is.EqualTo(0));
            Assert.That(baked.TextSources[typeof(FirstSource)], Is.EqualTo(1));
        }

        [Test]
        public void Import_UndoAndRedoPersistWithoutAnOpenSettingsEditor()
        {
            ConfigureSources(typeof(FirstSource));
            var imported = ScriptableObject.CreateInstance<TextPipelineSettings>();
            try
            {
                var serialized = new SerializedObject(imported);
                var names = serialized.FindProperty("sourceSequenceTypeNames");
                names.arraySize = 1;
                names.GetArrayElementAtIndex(0).stringValue = typeof(SecondSource).AssemblyQualifiedName;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                settings.ImportFrom(imported);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                StringAssert.Contains(typeof(FirstSource).FullName,
                    File.ReadAllText(TextPipelineProjectSettings.SettingsPath));
                Undo.PerformRedo();
                StringAssert.Contains(typeof(SecondSource).FullName,
                    File.ReadAllText(TextPipelineProjectSettings.SettingsPath));
            }
            finally { UnityEngine.Object.DestroyImmediate(imported); }
        }

        [Test]
        public void Bake_DuplicateResourceKeys_FailsBeforeOverwriting()
        {
            ConfigureSources(typeof(FirstSource));
            var baked = TextPipelineSettingsBaker.Bake();
            var before = EditorJsonUtility.ToJson(baked);
            AssetDatabase.CreateFolder("Assets", "TextPipelineSettingsBakeTests");
            AssetDatabase.CreateFolder(DuplicateFolder, "Resources");
            var duplicate = ScriptableObject.CreateInstance<TextPipelineSettings>();
            AssetDatabase.CreateAsset(duplicate, DuplicateFolder + "/Resources/" + TextPipelineSettings.ResourceName + ".asset");
            ConfigureSources(typeof(SecondSource));
            Assert.Throws<BuildFailedException>(() => TextPipelineSettingsBaker.Bake());
            Assert.That(EditorJsonUtility.ToJson(baked), Is.EqualTo(before));
        }

        private void ConfigureSources(params Type[] sources)
        {
            var serialized = new SerializedObject(settings);
            var names = serialized.FindProperty("sourceSequenceTypeNames");
            names.arraySize = sources.Length;
            for (var i = 0; i < sources.Length; i++)
                names.GetArrayElementAtIndex(i).stringValue = sources[i].AssemblyQualifiedName;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            settings.SaveSettings();
        }
    }
}
