using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TextPipeline.Editor
{
    [CustomEditor(typeof(TextPipeline), true), CanEditMultipleObjects]
    public class TextPipelineEditor : UnityEditor.Editor
    {
        private SerializedProperty _originalTextProp;
        private SerializedProperty _processOnEnableProp;
        private SerializedProperty _textMeshProp;
        private SerializedProperty _temporaryTextsProp;

        internal static void DrawEffectScaling(SerializedObject serialized)
        {
            var settings = serialized.FindProperty("effectScaling");
            var enabled = settings.FindPropertyRelative("useDynamicScaling");
            EditorGUILayout.PropertyField(enabled);
            if (!enabled.hasMultipleDifferentValues && enabled.boolValue)
                using (new EditorGUI.IndentLevelScope())
                    EditorGUILayout.PropertyField(settings.FindPropertyRelative("referenceFontSize"));
        }

        private void OnEnable()
        {
            _originalTextProp = serializedObject.FindProperty("originalText");
            _processOnEnableProp = serializedObject.FindProperty("processTextOnEnable");
            _textMeshProp = serializedObject.FindProperty("textMesh");
            _temporaryTextsProp = serializedObject.FindProperty("temporaryTexts");
            Undo.undoRedoPerformed += RefreshPreview;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= RefreshPreview;
        }

        public override void OnInspectorGUI()
        {
            var pipelines = targets.Cast<TextPipeline>().ToArray();
            var previousTexts = pipelines.Select(p => p.OriginalText).ToArray();

            serializedObject.Update();

            EditorGUILayout.LabelField("文本母本 (Canonical Non-Pretty Text)", EditorStyles.boldLabel);
            _originalTextProp.stringValue = EditorGUILayout.TextArea(
                _originalTextProp.stringValue ?? string.Empty,
                GUILayout.MinHeight(56));

            if (pipelines.Length == 1)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("打开优质打印编辑器 (Markup Editor)"))
                        TextPipelineMarkupEditorWindow.OpenForTarget(pipelines[0]);

                    if (GUILayout.Button("Refresh", GUILayout.Width(90)))
                    {
                        serializedObject.ApplyModifiedProperties();
                        RefreshPreview();
                        return;
                    }
                }
            }
            else if (GUILayout.Button("Refresh"))
            {
                serializedObject.ApplyModifiedProperties();
                RefreshPreview();
                return;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.PropertyField(_processOnEnableProp);
            DrawEffectScaling(serializedObject);
            EditorGUILayout.PropertyField(_textMeshProp);

            serializedObject.ApplyModifiedProperties();

            for (int i = 0; i < pipelines.Length; i++)
            {
                if (pipelines[i].OriginalText != previousTexts[i])
                    UpdatePreview(pipelines[i]);
            }

            using (new EditorGUI.DisabledScope(true))
            {
                if (pipelines.Length == 1 && pipelines[0].textMesh != null)
                {
                    EditorGUILayout.LabelField("显示文本预览");
                    EditorGUILayout.TextArea(pipelines[0].textMesh.text ?? string.Empty, GUILayout.MinHeight(40));
                }

                if (_temporaryTextsProp != null)
                    EditorGUILayout.PropertyField(_temporaryTextsProp, true);
            }
        }

        private void RefreshPreview()
        {
            foreach (var targetObject in targets)
            {
                if (targetObject is TextPipeline pipeline && pipeline != null)
                    UpdatePreview(pipeline);
            }
        }

        private static void UpdatePreview(TextPipeline pipeline)
        {
            if (pipeline.textMesh != null)
            {
                pipeline.Refresh();
                EditorUtility.SetDirty(pipeline.textMesh);
                PrefabUtility.RecordPrefabInstancePropertyModifications(pipeline.textMesh);
            }
            EditorUtility.SetDirty(pipeline);
            PrefabUtility.RecordPrefabInstancePropertyModifications(pipeline);
        }
    }
}
