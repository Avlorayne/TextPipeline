using System;
using TextPipeline.Editor;
using UnityEditor;
using UnityEngine;

namespace TextPipeline.Samples.Editor
{
    /// <summary>
    /// 在示例导入后及进入 Play 模式前，自动向 Project Settings 补齐演示所需的 9 个 Sink 与 2 个 Source。
    /// 仅追加缺失类型，不会覆盖或清空用户已有的配置顺序。
    /// </summary>
    [InitializeOnLoad]
    public static class EffectsDemoSettingsSetup
    {
        // HighlightSink 为同步 ITextSink，排在最前以确保 RainbowSink 快照到已着色的基准颜色。
        private static readonly Type[] DemoSinkTypes =
        {
            typeof(HighlightSink),
            typeof(TyperSink),
            typeof(WaveSink),
            typeof(ShakeSink),
            typeof(RainbowSink),
            typeof(LifetimeSink),
            typeof(AuditSink),
            typeof(SerialRevealSink),
            typeof(ParallelRevealSink)
        };

        static EffectsDemoSettingsSetup()
        {
            EditorApplication.delayCall += ConfigureAfterImport;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void ConfigureAfterImport()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                Configure();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
                Configure();
        }

        [MenuItem("Tools/Text Pipeline/Configure Effects Demo")]
        public static void Configure()
        {
            try
            {
                // 先触发一次烘焙，确保旧版 Resources 配置完成首次迁移。
                TextPipelineSettingsBaker.Bake();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Effects Demo] 自动迁移/烘焙跳过：" + ex.Message);
                return;
            }

            var settings = TextPipelineProjectSettings.instance;
            var serialized = new SerializedObject(settings);
            var changed = false;

            var sinks = serialized.FindProperty("sinkSequenceTypeNames");
            foreach (var sinkType in DemoSinkTypes)
            {
                if (FindType(sinks, sinkType) >= 0) continue;
                var insertAt = sinkType == typeof(HighlightSink) ? 0 : sinks.arraySize;
                InsertType(sinks, insertAt, sinkType);
                changed = true;
            }

            var sources = serialized.FindProperty("sourceSequenceTypeNames");
            var varsIndex = FindType(sources, typeof(DemoVariablesSource));
            var markupIndex = FindType(sources, typeof(DemoMarkupSource));

            if (varsIndex < 0)
            {
                InsertType(sources, markupIndex < 0 ? sources.arraySize : markupIndex, typeof(DemoVariablesSource));
                changed = true;
            }

            if (FindType(sources, typeof(DemoMarkupSource)) < 0)
            {
                InsertType(sources, sources.arraySize, typeof(DemoMarkupSource));
                changed = true;
            }

            varsIndex = FindType(sources, typeof(DemoVariablesSource));
            markupIndex = FindType(sources, typeof(DemoMarkupSource));
            if (varsIndex >= 0 && markupIndex >= 0 && markupIndex < varsIndex)
            {
                Debug.LogWarning(
                    "[Effects Demo] 当前 Source Sequence 中 DemoMarkupSource 排在 DemoVariablesSource 之前，" +
                    "可能导致 {{effect}} 中的 [[wave]] 简写无法被展开。请在 Project Settings > Text Pipeline 中调整顺序。");
            }

            if (!changed) return;

            serialized.ApplyModifiedPropertiesWithoutUndo();
            settings.SaveSettings();
            TextPipelineSettingsBaker.Bake();
        }

        private static int FindType(SerializedProperty array, Type type)
        {
            for (var i = 0; i < array.arraySize; i++)
            {
                if (Type.GetType(array.GetArrayElementAtIndex(i).stringValue) == type)
                    return i;
            }
            return -1;
        }

        private static void InsertType(SerializedProperty array, int index, Type type)
        {
            array.arraySize++;
            for (var i = array.arraySize - 1; i > index; i--)
                array.GetArrayElementAtIndex(i).stringValue = array.GetArrayElementAtIndex(i - 1).stringValue;
            array.GetArrayElementAtIndex(index).stringValue = $"{type.FullName}, {type.Assembly.GetName().Name}";
        }
    }
}
