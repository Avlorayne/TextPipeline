using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TextPipeline.Postprocess;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace TextPipeline.Editor
{
    /// <summary>
    /// Standalone Editor workbench for authoring Text Pipeline markup in natural escape-free Pretty-Print format
    /// with live parser execution, syntax &amp; diagnostic highlighting, contextual keyword completion, and static preview.
    /// </summary>
    public sealed class TextPipelineMarkupEditorWindow : EditorWindow
    {
        private const string PrefDraftPretty = "TextPipeline.MarkupEditor.DraftPrettyV2";
        private const string PrefAutoSync = "TextPipeline.MarkupEditor.AutoSync";
        private const string PrefShowWhitespace = "TextPipeline.MarkupEditor.ShowWhitespace";
        private const string PrefExpandTmp = "TextPipeline.MarkupEditor.ExpandTmp";
        private const string PrefFollowSelection = "TextPipeline.MarkupEditor.FollowSelection";
        private const string PrefRunPreprocess = "TextPipeline.MarkupEditor.RunPreprocess";

        private const string DefaultDraftMarkup =
            "<shake : intensity = 0.5>\n" +
            "    soft \n" +
            "    <shake : intensity = 14>\n" +
            "        <color=#FF9F43><b>HARD SHAKE</b></color>\n" +
            "    </shake>\n" +
            "     soft\n" +
            "</shake>";

        [SerializeField] private Component _targetComponent;
        private string _lastSyncedTargetRaw;
        private bool _suppressEditorCallback;

        private bool _autoSync = true;
        private bool _showVisibleWhitespace = true;
        private bool _expandTmpTags;
        private bool _followSelection;
        private bool _runPreprocessors;

        // Cached UI Toolkit references
        private ObjectField _targetField;
        private ToolbarToggle _followToggle;
        private ToolbarToggle _autoSyncToggle;
        private ToolbarButton _applyButton;
        private ToolbarToggle _expandTmpToggle;
        private ToolbarToggle _showWsToggle;
        private ToolbarToggle _preprocessToggle;

        private Label _editorStatusLabel;
        private Label _lineGutterLabel;
        private VisualElement _editorStack;
        private Label _highlightOverlayLabel;
        private TextField _prettyTextField;
        private TextElement _innerEditableTextElement;

        // Semantic Cursor Inspector bar
        private VisualElement _inspectorBar;
        private Label _inspectorTitleLabel;
        private Label _inspectorDetailLabel;

        // Floating Contextual Keyword Completion Popup
        private VisualElement _completionPopup;
        private ListView _completionListView;
        private Label _completionDetailLabel;
        private readonly List<MarkupCompletionItem> _completionItems = new();
        private bool _isCompletionOpen;
        private int _selectedCompletionIndex;
        private int _lastDismissedCaret = -1;

        // Preview cards
        private Label _richPreviewStatsLabel;
        private Label _richPreviewLabel;
        private VisualElement _preprocessSection;
        private Label _preprocessDetailsLabel;
        private Label _formalStatsLabel;
        private TextField _formalTextField;
        private Label _rawStatsLabel;
        private TextField _rawTextField;

        // Diagnostics pane
        private Label _diagnosticSummaryLabel;
        private Button _quickFormatFixButton;
        private ListView _diagnosticListView;

        private MarkupPreviewResult _currentResult;
        private readonly List<MarkupEditorDiagnostic> _diagnosticItems = new();

        [MenuItem("Window/Text Pipeline/Markup Editor")]
        public static TextPipelineMarkupEditorWindow ShowWindow()
        {
            var window = GetWindow<TextPipelineMarkupEditorWindow>();
            window.titleContent = new GUIContent("Markup Editor");
            window.minSize = new Vector2(820f, 520f);
            window.Show();
            return window;
        }

        public static TextPipelineMarkupEditorWindow OpenForTarget(Component target)
        {
            var window = ShowWindow();
            window.BindTarget(ResolvePipelineComponent(target), forceReloadFromTarget: true);
            window.Focus();
            return window;
        }

        public static Component ResolvePipelineComponent(Object candidate)
        {
            if (candidate == null) return null;
            if (candidate is Component comp && comp is ITextPipeline)
                return comp;
            if (candidate is GameObject go)
                return go.GetComponent<ITextPipeline>() as Component ?? go.GetComponentInChildren<ITextPipeline>(true) as Component;
            if (candidate is Component otherComp)
                return otherComp.GetComponent<ITextPipeline>() as Component;
            return null;
        }

        public static string ReadTargetOriginalText(Component pipelineComponent)
        {
            if (pipelineComponent == null) return string.Empty;
            using var so = new SerializedObject(pipelineComponent);
            var prop = so.FindProperty("originalText");
            return prop != null ? prop.stringValue ?? string.Empty : string.Empty;
        }

        public static void WriteTargetOriginalText(Component pipelineComponent, string rawText)
        {
            if (pipelineComponent == null) return;
            rawText ??= string.Empty;

            using (var so = new SerializedObject(pipelineComponent))
            {
                var prop = so.FindProperty("originalText");
                if (prop == null) return;
                if (string.Equals(prop.stringValue, rawText, StringComparison.Ordinal))
                    return;

                Undo.RecordObject(pipelineComponent, "Edit Text Pipeline Markup");
                prop.stringValue = rawText;
                so.ApplyModifiedProperties();
            }

            if (pipelineComponent is TextPipelineUGUI ugui)
            {
                ugui.text = rawText;
                EditorUtility.SetDirty(ugui);
                PrefabUtility.RecordPrefabInstancePropertyModifications(ugui);
            }
            else if (pipelineComponent is TextPipeline standalone)
            {
                if (standalone.textMesh != null)
                {
                    Undo.RecordObject(standalone.textMesh, "Update Text Pipeline Preview");
                    standalone.Refresh();
                    EditorUtility.SetDirty(standalone.textMesh);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(standalone.textMesh);
                }
                EditorUtility.SetDirty(standalone);
                PrefabUtility.RecordPrefabInstancePropertyModifications(standalone);
            }
        }

        private void OnEnable()
        {
            MarkupEditorRegistryHelper.RefreshAllUserAssemblies();
            LoadPreferences();
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
            Selection.selectionChanged += OnSelectionChanged;
            EditorApplication.update += PollExternalTargetChanges;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            Selection.selectionChanged -= OnSelectionChanged;
            EditorApplication.update -= PollExternalTargetChanges;
            SavePreferences();
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            bool dark = EditorGUIUtility.isProSkin;

            root.style.position = Position.Relative;
            root.style.flexGrow = 1f;
            root.style.flexDirection = FlexDirection.Column;
            root.style.backgroundColor = dark ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.78f, 0.78f, 0.78f);

            // 1. Top Toolbars
            root.Add(BuildTargetToolbar());
            root.Add(BuildActionToolbar());

            // 2. Vertical Split: Main Workspace (top) + Diagnostics Panel (bottom)
            var verticalSplit = new TwoPaneSplitView(1, 145f, TwoPaneSplitViewOrientation.Vertical)
            {
                style = { flexGrow = 1f }
            };

            var horizontalSplit = new TwoPaneSplitView(0, 460f, TwoPaneSplitViewOrientation.Horizontal)
            {
                style = { flexGrow = 1f }
            };
            horizontalSplit.Add(BuildPrettyEditorPane(dark));
            horizontalSplit.Add(BuildPreviewPane(dark));

            verticalSplit.Add(horizontalSplit);
            verticalSplit.Add(BuildDiagnosticsPane(dark));
            root.Add(verticalSplit);

            // 3. Top-layer Floating Keyword Completion Popup (last child of rootVisualElement so it draws above all panes)
            root.Add(BuildCompletionPopup(dark));

            // Initialize content from bound target or saved draft
            if (_targetComponent != null)
            {
                BindTarget(_targetComponent, forceReloadFromTarget: true);
            }
            else
            {
                string draft = EditorPrefs.GetString(PrefDraftPretty, DefaultDraftMarkup);
                SetPrettyEditorText(draft, syncToTarget: false);
            }
        }

        private VisualElement BuildTargetToolbar()
        {
            var toolbar = new Toolbar();

            toolbar.Add(new Label("绑定目标:")
            {
                style =
                {
                    unityTextAlign = TextAnchor.MiddleLeft,
                    marginLeft = 6,
                    marginRight = 4
                }
            });

            _targetField = new ObjectField
            {
                objectType = typeof(Object),
                allowSceneObjects = true,
                tooltip = "拖入挂载了 TextPipeline 或 TextPipelineUGUI 的 GameObject 或组件；留空则作为独立草稿台",
                style = { width = 220 }
            };
            _targetField.RegisterValueChangedCallback(evt =>
            {
                if (_suppressEditorCallback) return;
                var resolved = ResolvePipelineComponent(evt.newValue);
                if (evt.newValue != null && resolved == null)
                {
                    ShowNotification(new GUIContent("所选对象未挂载 TextPipeline 或 TextPipelineUGUI"));
                    _suppressEditorCallback = true;
                    _targetField.SetValueWithoutNotify(_targetComponent);
                    _suppressEditorCallback = false;
                    return;
                }
                BindTarget(resolved, forceReloadFromTarget: true);
            });
            toolbar.Add(_targetField);

            _followToggle = new ToolbarToggle
            {
                text = "跟随选中",
                value = _followSelection,
                tooltip = "开启后在 Hierarchy 中点击包含 TextPipeline 的对象时自动切换编辑目标"
            };
            _followToggle.RegisterValueChangedCallback(evt =>
            {
                _followSelection = evt.newValue;
                SavePreferences();
                if (_followSelection) OnSelectionChanged();
            });
            toolbar.Add(_followToggle);

            _autoSyncToggle = new ToolbarToggle
            {
                text = "实时写回母本",
                value = _autoSync,
                tooltip = "开启后编辑优质打印文本时自动将非优质打印 Raw 文本写回目标 originalText（支持 Undo）"
            };
            _autoSyncToggle.RegisterValueChangedCallback(evt =>
            {
                _autoSync = evt.newValue;
                UpdateApplyButtonState();
                SavePreferences();
                if (_autoSync && _targetComponent != null && _currentResult != null)
                    SyncRawToTarget(_currentResult.RawText);
            });
            toolbar.Add(_autoSyncToggle);

            _applyButton = new ToolbarButton(OnApplyClicked)
            {
                text = "写回目标",
                tooltip = "手动将当前编译出的非优质打印实际文本写入目标组件的 originalText"
            };
            toolbar.Add(_applyButton);

            var reloadBtn = new ToolbarButton(() =>
            {
                if (_targetComponent != null)
                    BindTarget(_targetComponent, forceReloadFromTarget: true);
            })
            {
                text = "从目标重载",
                tooltip = "重新读取目标组件的 originalText 并转换为优质打印视图"
            };
            toolbar.Add(reloadBtn);

            toolbar.Add(new ToolbarSpacer { flex = true });

            _preprocessToggle = new ToolbarToggle
            {
                text = "模拟预处理",
                value = _runPreprocessors,
                tooltip = "若绑定目标上挂载了 ITextSource 预处理器，在预览中按顺序模拟执行"
            };
            _preprocessToggle.RegisterValueChangedCallback(evt =>
            {
                _runPreprocessors = evt.newValue;
                SavePreferences();
                RebuildPreview(syncToTarget: false);
            });
            toolbar.Add(_preprocessToggle);

            return toolbar;
        }

        private VisualElement BuildActionToolbar()
        {
            var toolbar = new Toolbar();

            var formatBtn = new ToolbarButton(FormatCurrentBuffer)
            {
                text = "规范排版 (Alt+Shift+F)",
                tooltip = "将当前文本编译后重新生成标准缩进优质打印（并规范化标签内部空格）"
            };
            toolbar.Add(formatBtn);

            var completeBtn = new ToolbarButton(() => RefreshCompletionPopup(forceAtCaret: true))
            {
                text = "关键词提示 (Ctrl+Space)",
                tooltip = "在当前光标位置弹出标签、属性、方法与模式关键词自动补全列表"
            };
            toolbar.Add(completeBtn);

            var insertTagMenu = new ToolbarMenu
            {
                text = "插入标签 ▾",
                tooltip = "从当前已注册的 MarkupRegistry 声明中插入块标签或单标记模板"
            };
            insertTagMenu.RegisterCallback<PointerDownEvent>(_ => PopulateInsertTagMenu(insertTagMenu.menu), TrickleDown.TrickleDown);
            toolbar.Add(insertTagMenu);

            var insertSpecialMenu = new ToolbarMenu
            {
                text = "特殊字符 ▾",
                tooltip = "插入管线保留转义字符 (&< / &> / &&) 或空行换行"
            };
            PopulateSpecialMenu(insertSpecialMenu.menu);
            toolbar.Add(insertSpecialMenu);

            var pasteRawBtn = new ToolbarButton(PasteRawFromClipboard)
            {
                text = "粘贴 Raw",
                tooltip = "将剪贴板内容作为非优质打印原始文本导入，并自动转换为优质打印格式"
            };
            toolbar.Add(pasteRawBtn);

            var copyRawBtn = new ToolbarButton(CopyRawToClipboard)
            {
                text = "复制 Raw",
                tooltip = "复制编译后的非优质打印实际语言文本到剪贴板"
            };
            toolbar.Add(copyRawBtn);

            toolbar.Add(new ToolbarSpacer { flex = true });

            _expandTmpToggle = new ToolbarToggle
            {
                text = "展开 TMP 标签",
                value = _expandTmpTags,
                tooltip = "默认关闭（TMP 原生富文本保持在正文行内）；开启后也将 <b>、<color> 等按层级缩进展开"
            };
            _expandTmpToggle.RegisterValueChangedCallback(evt =>
            {
                string rawSnapshot = _currentResult != null
                    ? _currentResult.RawText
                    : MarkupPrettyCompiler.Compile(_prettyTextField?.value ?? string.Empty, _expandTmpTags).RawText;
                _expandTmpTags = evt.newValue;
                SavePreferences();
                var opts = new MarkupPrettyFormatOptions("    ", normalizeTagSpacing: false, expandTmpTags: _expandTmpTags);
                SetPrettyEditorText(MarkupPrettyFormatter.Format(rawSnapshot, opts), syncToTarget: false);
            });
            toolbar.Add(_expandTmpToggle);

            _showWsToggle = new ToolbarToggle
            {
                text = "显示空白 ·/↵",
                value = _showVisibleWhitespace,
                tooltip = "在编辑区用浅蓝色填充标记所有空格与空行 ↵，并在预览区显示 · / ↵ / →"
            };
            _showWsToggle.RegisterValueChangedCallback(evt =>
            {
                _showVisibleWhitespace = evt.newValue;
                SavePreferences();
                RebuildPreview(syncToTarget: false);
            });
            toolbar.Add(_showWsToggle);

            var refreshRegBtn = new ToolbarButton(() =>
            {
                int count = MarkupEditorRegistryHelper.RefreshAllUserAssemblies();
                RebuildPreview(syncToTarget: false);
                ShowNotification(new GUIContent($"已刷新标签注册表 ({count} 个 Sink 声明)"));
            })
            {
                text = "刷新注册表",
                tooltip = "扫描当前工程所有引用 TextPipeline 的程序集中的 [Markup] ITextSink 声明"
            };
            toolbar.Add(refreshRegBtn);

            return toolbar;
        }

        private VisualElement BuildPrettyEditorPane(bool dark)
        {
            var container = new VisualElement
            {
                style =
                {
                    flexGrow = 1f,
                    flexDirection = FlexDirection.Column,
                    paddingLeft = 6,
                    paddingRight = 4,
                    paddingTop = 6,
                    paddingBottom = 4
                }
            };

            // Header row
            var header = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    justifyContent = Justify.SpaceBetween,
                    marginBottom = 3
                }
            };
            header.Add(new Label("优质打印编辑区 (实时语法高亮 · 智能补全)")
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold }
            });
            _editorStatusLabel = new Label("Ln 1, Col 1")
            {
                style =
                {
                    fontSize = 11,
                    color = dark ? new Color(0.72f, 0.72f, 0.72f) : new Color(0.28f, 0.28f, 0.28f)
                }
            };
            header.Add(_editorStatusLabel);
            container.Add(header);

            // Rule hint banner
            var ruleHint = new Label("免转义规则：标签独占行；超出块缩进或行尾的空格即为真实空格；单次换行仅作软折行，留出空行即为真实换行。")
            {
                style =
                {
                    fontSize = 11,
                    whiteSpace = WhiteSpace.Normal,
                    marginBottom = 4,
                    color = dark ? new Color(0.62f, 0.78f, 0.94f) : new Color(0.12f, 0.32f, 0.56f)
                }
            };
            container.Add(ruleHint);

            // Scrollable synchronized Line Gutter + Highlighted Code Stack
            var editorScroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal)
            {
                style =
                {
                    flexGrow = 1f,
                    backgroundColor = dark ? new Color(0.115f, 0.115f, 0.12f) : new Color(0.96f, 0.96f, 0.96f),
                    borderTopWidth = 1,
                    borderBottomWidth = 1,
                    borderLeftWidth = 1,
                    borderRightWidth = 1,
                    borderTopColor = dark ? new Color(0.07f, 0.07f, 0.07f) : new Color(0.6f, 0.6f, 0.6f),
                    borderBottomColor = dark ? new Color(0.07f, 0.07f, 0.07f) : new Color(0.6f, 0.6f, 0.6f),
                    borderLeftColor = dark ? new Color(0.07f, 0.07f, 0.07f) : new Color(0.6f, 0.6f, 0.6f),
                    borderRightColor = dark ? new Color(0.07f, 0.07f, 0.07f) : new Color(0.6f, 0.6f, 0.6f)
                }
            };
            editorScroll.verticalScroller.valueChanged += _ => CloseCompletionPopup();
            editorScroll.horizontalScroller.valueChanged += _ => CloseCompletionPopup();

            var editorRow = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    flexGrow = 1f,
                    minHeight = 250f
                }
            };

            _lineGutterLabel = new Label("1")
            {
                pickingMode = PickingMode.Ignore,
                style =
                {
                    minWidth = 36f,
                    flexShrink = 0f,
                    paddingTop = 4f,
                    paddingRight = 6f,
                    paddingLeft = 4f,
                    paddingBottom = 12f,
                    marginTop = 0,
                    marginBottom = 0,
                    fontSize = 13f,
                    unityTextAlign = TextAnchor.UpperRight,
                    color = dark ? new Color(0.48f, 0.52f, 0.56f) : new Color(0.42f, 0.45f, 0.48f),
                    backgroundColor = dark ? new Color(0.14f, 0.14f, 0.15f) : new Color(0.90f, 0.90f, 0.91f),
                    borderRightWidth = 1,
                    borderRightColor = dark ? new Color(0.22f, 0.22f, 0.24f) : new Color(0.75f, 0.75f, 0.75f)
                }
            };

            _editorStack = new VisualElement
            {
                style =
                {
                    position = Position.Relative,
                    flexGrow = 1f,
                    flexShrink = 0f,
                    minWidth = 340f
                }
            };

            _highlightOverlayLabel = new Label
            {
                enableRichText = true,
                parseEscapeSequences = false,
                pickingMode = PickingMode.Ignore,
                style =
                {
                    position = Position.Absolute,
                    left = 6f,
                    top = 4f,
                    marginTop = 0,
                    marginBottom = 0,
                    marginLeft = 0,
                    marginRight = 0,
                    paddingTop = 0,
                    paddingBottom = 0,
                    paddingLeft = 0,
                    paddingRight = 0,
                    borderTopWidth = 0,
                    borderBottomWidth = 0,
                    borderLeftWidth = 0,
                    borderRightWidth = 0,
                    fontSize = 13f,
                    unityTextAlign = TextAnchor.UpperLeft,
                    whiteSpace = WhiteSpace.NoWrap
                }
            };

            _prettyTextField = new TextField
            {
                multiline = true,
                isDelayed = false,
                style =
                {
                    flexGrow = 1f,
                    flexShrink = 0f,
                    marginTop = 0,
                    marginBottom = 0,
                    marginLeft = 0,
                    marginRight = 0,
                    fontSize = 13f,
                    backgroundColor = Color.clear
                }
            };
            _prettyTextField.SetVerticalScrollerVisibility(ScrollerVisibility.Hidden);
            _prettyTextField.textSelection.cursorColor = dark
                ? new Color(0.94f, 0.94f, 0.94f, 1f)
                : new Color(0.08f, 0.08f, 0.08f, 1f);
            _prettyTextField.textSelection.selectionColor = dark
                ? new Color(0.22f, 0.48f, 0.80f, 0.40f)
                : new Color(0.18f, 0.46f, 0.86f, 0.28f);

            var textInput = _prettyTextField.Q("unity-text-input");
            if (textInput != null)
            {
                textInput.style.backgroundColor = Color.clear;
                textInput.style.color = Color.clear;
                textInput.style.borderTopWidth = 0;
                textInput.style.borderBottomWidth = 0;
                textInput.style.borderLeftWidth = 0;
                textInput.style.borderRightWidth = 0;
                textInput.style.paddingTop = 4f;
                textInput.style.paddingLeft = 6f;
                textInput.style.paddingRight = 18f;
                textInput.style.paddingBottom = 12f;
                textInput.style.fontSize = 13f;
                textInput.style.whiteSpace = WhiteSpace.NoWrap;

                _innerEditableTextElement = textInput.Q<TextElement>();
                if (_innerEditableTextElement != null)
                {
                    _innerEditableTextElement.style.color = Color.clear;
                    _innerEditableTextElement.RegisterCallback<GeometryChangedEvent>(_ => SyncOverlayMetrics());
                }
                textInput.RegisterCallback<GeometryChangedEvent>(_ => SyncOverlayMetrics());
            }

            _prettyTextField.RegisterValueChangedCallback(evt =>
            {
                if (_suppressEditorCallback) return;
                _lastDismissedCaret = -1;
                if (_targetComponent == null)
                    EditorPrefs.SetString(PrefDraftPretty, evt.newValue ?? string.Empty);

                RebuildPreview(syncToTarget: _autoSync);

                // Defer caret/completion check by one tick so TextField.cursorIndex reflects the newly typed character
                _prettyTextField.schedule.Execute(() =>
                {
                    UpdateCursorStatusAndHighlight();
                    RefreshCompletionPopup(forceAtCaret: false);
                });
            });

            _prettyTextField.RegisterCallback<KeyDownEvent>(OnPrettyFieldKeyDown, TrickleDown.TrickleDown);
            _prettyTextField.RegisterCallback<KeyUpEvent>(evt =>
            {
                UpdateCursorStatusAndHighlight();
                if (evt.keyCode != KeyCode.Escape &&
                    evt.keyCode != KeyCode.UpArrow &&
                    evt.keyCode != KeyCode.DownArrow &&
                    evt.keyCode != KeyCode.Return &&
                    evt.keyCode != KeyCode.KeypadEnter &&
                    evt.keyCode != KeyCode.Tab)
                {
                    if (_isCompletionOpen)
                        RefreshCompletionPopup(forceAtCaret: false);
                }
            });
            _prettyTextField.RegisterCallback<PointerUpEvent>(_ =>
            {
                UpdateCursorStatusAndHighlight();
                RefreshCompletionPopup(forceAtCaret: false);
            });
            _prettyTextField.RegisterCallback<FocusOutEvent>(_ =>
            {
                // Delay close briefly so pointer clicks on the completion popup execute first
                rootVisualElement.schedule.Execute(CloseCompletionPopup).StartingIn(120);
            });

            _editorStack.Add(_highlightOverlayLabel);
            _editorStack.Add(_prettyTextField);

            editorRow.Add(_lineGutterLabel);
            editorRow.Add(_editorStack);
            editorScroll.Add(editorRow);
            container.Add(editorScroll);

            // Live Semantic Cursor Inspector Bar at bottom of editor pane
            _inspectorBar = new VisualElement
            {
                style =
                {
                    marginTop = 4,
                    paddingLeft = 8,
                    paddingRight = 8,
                    paddingTop = 5,
                    paddingBottom = 5,
                    backgroundColor = dark ? new Color(0.13f, 0.14f, 0.16f) : new Color(0.89f, 0.91f, 0.94f),
                    borderLeftWidth = 3,
                    borderLeftColor = dark ? new Color(0.31f, 0.78f, 0.69f) : new Color(0.0f, 0.45f, 0.45f)
                }
            };
            _inspectorTitleLabel = new Label("就绪")
            {
                style =
                {
                    fontSize = 11.5f,
                    unityFontStyleAndWeight = FontStyle.Bold,
                    whiteSpace = WhiteSpace.Normal
                }
            };
            _inspectorDetailLabel = new Label
            {
                style =
                {
                    fontSize = 11f,
                    marginTop = 1,
                    whiteSpace = WhiteSpace.Normal,
                    color = dark ? new Color(0.70f, 0.74f, 0.78f) : new Color(0.28f, 0.32f, 0.36f)
                }
            };
            _inspectorBar.Add(_inspectorTitleLabel);
            _inspectorBar.Add(_inspectorDetailLabel);
            container.Add(_inspectorBar);

            return container;
        }

        private VisualElement BuildCompletionPopup(bool dark)
        {
            _completionPopup = new VisualElement
            {
                style =
                {
                    position = Position.Absolute,
                    width = 330f,
                    display = DisplayStyle.None,
                    flexDirection = FlexDirection.Column,
                    backgroundColor = dark ? new Color(0.15f, 0.16f, 0.18f, 0.98f) : new Color(0.96f, 0.97f, 0.98f, 0.98f),
                    borderTopWidth = 1,
                    borderBottomWidth = 1,
                    borderLeftWidth = 1,
                    borderRightWidth = 1,
                    borderTopColor = dark ? new Color(0.30f, 0.56f, 0.82f) : new Color(0.20f, 0.46f, 0.76f),
                    borderBottomColor = dark ? new Color(0.30f, 0.56f, 0.82f) : new Color(0.20f, 0.46f, 0.76f),
                    borderLeftColor = dark ? new Color(0.30f, 0.56f, 0.82f) : new Color(0.20f, 0.46f, 0.76f),
                    borderRightColor = dark ? new Color(0.30f, 0.56f, 0.82f) : new Color(0.20f, 0.46f, 0.76f)
                }
            };

            _completionListView = new ListView
            {
                itemsSource = (IList)_completionItems,
                fixedItemHeight = 22f,
                selectionType = SelectionType.Single,
                style =
                {
                    maxHeight = 154f,
                    flexGrow = 0f
                },
                makeItem = () =>
                {
                    var row = new VisualElement
                    {
                        style =
                        {
                            flexDirection = FlexDirection.Row,
                            justifyContent = Justify.SpaceBetween,
                            alignItems = Align.Center,
                            height = 22f,
                            paddingLeft = 8,
                            paddingRight = 8
                        }
                    };
                    var mainLabel = new Label
                    {
                        name = "label",
                        style =
                        {
                            fontSize = 12f,
                            unityFontStyleAndWeight = FontStyle.Bold,
                            overflow = Overflow.Hidden,
                            textOverflow = TextOverflow.Ellipsis,
                            whiteSpace = WhiteSpace.NoWrap,
                            flexShrink = 1f
                        }
                    };
                    var badgeLabel = new Label
                    {
                        name = "badge",
                        style =
                        {
                            fontSize = 10.5f,
                            marginLeft = 8,
                            flexShrink = 0f,
                            color = dark ? new Color(0.60f, 0.78f, 0.96f) : new Color(0.15f, 0.38f, 0.68f)
                        }
                    };
                    row.Add(mainLabel);
                    row.Add(badgeLabel);
                    row.RegisterCallback<PointerDownEvent>(evt =>
                    {
                        if (row.userData is int idx)
                        {
                            ApplyCompletion(idx);
                            evt.StopPropagation();
                            evt.PreventDefault();
                        }
                    }, TrickleDown.TrickleDown);
                    return row;
                },
                bindItem = (element, index) =>
                {
                    element.userData = index;
                    if (index < 0 || index >= _completionItems.Count) return;
                    var item = _completionItems[index];
                    element.Q<Label>("label").text = item.DisplayLabel;
                    element.Q<Label>("badge").text = item.Badge;
                    element.tooltip = item.Tooltip;
                },
                unbindItem = (element, _) =>
                {
                    element.userData = null;
                }
            };

            _completionDetailLabel = new Label
            {
                style =
                {
                    fontSize = 10.5f,
                    paddingLeft = 8,
                    paddingRight = 8,
                    paddingTop = 4,
                    paddingBottom = 4,
                    whiteSpace = WhiteSpace.Normal,
                    backgroundColor = dark ? new Color(0.11f, 0.12f, 0.13f) : new Color(0.90f, 0.92f, 0.95f),
                    color = dark ? new Color(0.75f, 0.78f, 0.82f) : new Color(0.25f, 0.28f, 0.32f),
                    borderTopWidth = 1,
                    borderTopColor = dark ? new Color(0.24f, 0.26f, 0.28f) : new Color(0.76f, 0.78f, 0.82f)
                }
            };

            _completionPopup.Add(_completionListView);
            _completionPopup.Add(_completionDetailLabel);
            return _completionPopup;
        }

        private VisualElement BuildPreviewPane(bool dark)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical)
            {
                style =
                {
                    flexGrow = 1f,
                    paddingLeft = 6,
                    paddingRight = 6,
                    paddingTop = 6,
                    paddingBottom = 6
                }
            };

            scroll.Add(new Label("静态全量预览区 (Live Static Preview)")
            {
                style =
                {
                    unityFontStyleAndWeight = FontStyle.Bold,
                    marginBottom = 6
                }
            });

            // Card 1: Rich Text Visual Preview
            scroll.Add(BuildSectionHeader("1. TMP 富文本渲染预览", out _richPreviewStatsLabel, dark));
            var richBox = CreateCardBox(dark, minHeight: 68f);
            _richPreviewLabel = new Label
            {
                enableRichText = true,
                parseEscapeSequences = false,
                style =
                {
                    fontSize = 15f,
                    whiteSpace = WhiteSpace.Normal,
                    color = dark ? new Color(0.92f, 0.92f, 0.92f) : new Color(0.1f, 0.1f, 0.1f)
                }
            };
            richBox.Add(_richPreviewLabel);
            scroll.Add(richBox);

            // Optional Card: ITextSource Preprocessing Snapshots
            _preprocessSection = new VisualElement { style = { marginTop = 8, display = DisplayStyle.None } };
            _preprocessSection.Add(new Label("预处理链输出快照 (ITextSource Chain)")
            {
                style =
                {
                    unityFontStyleAndWeight = FontStyle.Bold,
                    fontSize = 11,
                    marginBottom = 3
                }
            });
            var preBox = CreateCardBox(dark, minHeight: 36f);
            _preprocessDetailsLabel = new Label
            {
                enableRichText = false,
                parseEscapeSequences = false,
                style =
                {
                    fontSize = 12f,
                    whiteSpace = WhiteSpace.Normal
                }
            };
            preBox.Add(_preprocessDetailsLabel);
            _preprocessSection.Add(preBox);
            scroll.Add(_preprocessSection);

            // Card 2: FormalisedText
            var formalHeader = BuildSectionHeader("2. FormalisedText (剔除已注册管线标签后源码)", out _formalStatsLabel, dark);
            formalHeader.style.marginTop = 10;
            scroll.Add(formalHeader);

            _formalTextField = CreateReadOnlySelectableTextField(dark, minHeight: 54f);
            scroll.Add(_formalTextField);

            // Card 3: Canonical Non-Pretty Raw Language Text
            var rawHeader = BuildSectionHeader("3. 实际语言文本 (非优质打印 -> originalText)", out _rawStatsLabel, dark);
            rawHeader.style.marginTop = 10;
            scroll.Add(rawHeader);

            _rawTextField = CreateReadOnlySelectableTextField(dark, minHeight: 64f);
            scroll.Add(_rawTextField);

            return scroll;
        }

        private VisualElement BuildDiagnosticsPane(bool dark)
        {
            var container = new VisualElement
            {
                style =
                {
                    flexGrow = 1f,
                    flexDirection = FlexDirection.Column,
                    paddingLeft = 6,
                    paddingRight = 6,
                    paddingTop = 4,
                    paddingBottom = 4,
                    backgroundColor = dark ? new Color(0.14f, 0.14f, 0.14f) : new Color(0.84f, 0.84f, 0.84f)
                }
            };

            var header = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    justifyContent = Justify.SpaceBetween,
                    marginBottom = 4
                }
            };

            var titleRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            titleRow.Add(new Label("实时语法 / 契约 / 标签诊断 (点击条目定位光标)")
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold, marginRight = 10 }
            });
            _diagnosticSummaryLabel = new Label("就绪")
            {
                style = { fontSize = 11 }
            };
            titleRow.Add(_diagnosticSummaryLabel);
            header.Add(titleRow);

            _quickFormatFixButton = new Button(FormatCurrentBuffer)
            {
                text = "一键规范化排版修复",
                style = { display = DisplayStyle.None }
            };
            header.Add(_quickFormatFixButton);
            container.Add(header);

            _diagnosticListView = new ListView
            {
                itemsSource = (IList)_diagnosticItems,
                fixedItemHeight = 24f,
                selectionType = SelectionType.Single,
                style =
                {
                    flexGrow = 1f,
                    backgroundColor = dark ? new Color(0.11f, 0.11f, 0.11f) : new Color(0.93f, 0.93f, 0.93f)
                },
                makeItem = () =>
                {
                    var row = new VisualElement
                    {
                        style =
                        {
                            flexDirection = FlexDirection.Row,
                            alignItems = Align.Center,
                            paddingLeft = 6,
                            paddingRight = 6,
                            height = 24f
                        }
                    };
                    row.Add(new Label
                    {
                        name = "badge",
                        style =
                        {
                            width = 104f,
                            fontSize = 11f,
                            unityFontStyleAndWeight = FontStyle.Bold
                        }
                    });
                    row.Add(new Label
                    {
                        name = "location",
                        style =
                        {
                            width = 88f,
                            fontSize = 11f
                        }
                    });
                    row.Add(new Label
                    {
                        name = "message",
                        style =
                        {
                            flexGrow = 1f,
                            fontSize = 12f,
                            overflow = Overflow.Hidden,
                            textOverflow = TextOverflow.Ellipsis,
                            whiteSpace = WhiteSpace.NoWrap
                        }
                    });
                    row.RegisterCallback<PointerDownEvent>(_ =>
                    {
                        if (row.userData is int idx)
                            JumpToDiagnostic(idx);
                    });
                    return row;
                },
                bindItem = (element, index) =>
                {
                    element.userData = index;
                    if (index < 0 || index >= _diagnosticItems.Count) return;
                    var item = _diagnosticItems[index];

                    var badge = element.Q<Label>("badge");
                    var location = element.Q<Label>("location");
                    var msg = element.Q<Label>("message");

                    badge.text = $"[{item.Category}]";
                    badge.style.color = GetSeverityColor(item.Severity, dark);
                    location.text = item.IsPostPreprocess ? "预处理后" : item.PrettySpan.Start.ToString();
                    msg.text = item.Message;
                    element.tooltip = $"{badge.text} {location.text}: {item.Message}";
                },
                unbindItem = (element, _) =>
                {
                    element.userData = null;
                }
            };

            container.Add(_diagnosticListView);
            return container;
        }

        private void SyncOverlayMetrics()
        {
            if (_highlightOverlayLabel == null || _editorStack == null) return;

            if (_innerEditableTextElement != null)
            {
                _highlightOverlayLabel.style.unityFontDefinition = _innerEditableTextElement.resolvedStyle.unityFontDefinition;
                _highlightOverlayLabel.style.unityFont = _innerEditableTextElement.resolvedStyle.unityFont;
                _highlightOverlayLabel.style.fontSize = _innerEditableTextElement.resolvedStyle.fontSize;

                Vector2 delta = _innerEditableTextElement.worldBound.position - _editorStack.worldBound.position;
                if (!float.IsNaN(delta.x) && !float.IsNaN(delta.y))
                {
                    _highlightOverlayLabel.style.left = delta.x;
                    _highlightOverlayLabel.style.top = delta.y;
                    if (_lineGutterLabel != null)
                        _lineGutterLabel.style.paddingTop = Mathf.Max(0f, delta.y);
                }
            }
        }

        private void BindTarget(Component pipelineComponent, bool forceReloadFromTarget)
        {
            _targetComponent = pipelineComponent;
            _suppressEditorCallback = true;
            if (_targetField != null)
                _targetField.SetValueWithoutNotify(_targetComponent);
            _suppressEditorCallback = false;

            CloseCompletionPopup();
            UpdateApplyButtonState();

            if (_targetComponent != null && forceReloadFromTarget)
            {
                string raw = ReadTargetOriginalText(_targetComponent);
                _lastSyncedTargetRaw = raw;
                var opts = new MarkupPrettyFormatOptions("    ", normalizeTagSpacing: false, expandTmpTags: _expandTmpTags);
                string pretty = MarkupPrettyFormatter.Format(raw, opts);
                SetPrettyEditorText(pretty, syncToTarget: false);
            }
            else
            {
                RebuildPreview(syncToTarget: false);
            }
        }

        private void SetPrettyEditorText(string prettyText, bool syncToTarget)
        {
            prettyText ??= string.Empty;
            if (_prettyTextField == null) return;

            _suppressEditorCallback = true;
            _prettyTextField.SetValueWithoutNotify(prettyText);
            _suppressEditorCallback = false;

            if (_targetComponent == null)
                EditorPrefs.SetString(PrefDraftPretty, prettyText);

            RebuildPreview(syncToTarget);
            UpdateCursorStatusAndHighlight();
        }

        private void RebuildPreview(bool syncToTarget)
        {
            if (_prettyTextField == null) return;

            string pretty = _prettyTextField.value ?? string.Empty;
            UpdateLineGutter(pretty);

            var options = new MarkupPreviewOptions(
                expandTmpTags: _expandTmpTags,
                showVisibleWhitespace: _showVisibleWhitespace,
                runPreprocessors: _runPreprocessors,
                useTmpRichTextParser: true);

            var pipeline = _targetComponent as ITextPipeline;
            _currentResult = MarkupPreviewAnalyzer.AnalyzePretty(pretty, options, pipeline);

            // Update preview cards
            _richPreviewStatsLabel.text = $"可见字符数: {_currentResult.VisibleCharacterCount}";
            _richPreviewLabel.text = _currentResult.RichPreviewDisplayHtml;

            if (_currentResult.PreprocessSteps.Count > 0)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < _currentResult.PreprocessSteps.Count; i++)
                {
                    var step = _currentResult.PreprocessSteps[i];
                    if (i > 0) sb.Append('\n');
                    sb.Append(i + 1).Append(". ").Append(step.SourceName).Append(" -> ").Append(step.OutputText);
                }
                _preprocessDetailsLabel.text = sb.ToString();
                _preprocessSection.style.display = DisplayStyle.Flex;
            }
            else
            {
                _preprocessSection.style.display = DisplayStyle.None;
            }

            _formalStatsLabel.text = $"UTF-16 长度: {_currentResult.FormalisedText.Length}";
            _formalTextField.SetValueWithoutNotify(_currentResult.FormalisedText);

            _rawStatsLabel.text = $"UTF-16 长度: {_currentResult.RawText.Length} · 非优质打印母本";
            _rawTextField.SetValueWithoutNotify(_currentResult.RawText);

            // Update diagnostics
            _diagnosticItems.Clear();
            _diagnosticItems.AddRange(_currentResult.Diagnostics);
            _diagnosticListView.Rebuild();

            bool hasFormatDiag = false;
            for (int i = 0; i < _diagnosticItems.Count; i++)
            {
                if (_diagnosticItems[i].Category == MarkupEditorDiagnosticCategory.Format)
                {
                    hasFormatDiag = true;
                    break;
                }
            }
            _quickFormatFixButton.style.display = hasFormatDiag ? DisplayStyle.Flex : DisplayStyle.None;

            bool dark = EditorGUIUtility.isProSkin;
            int regCount = MarkupEditorRegistryHelper.GetRegisteredDeclarations().Count;
            if (_currentResult.ErrorCount == 0 && _currentResult.WarningCount == 0)
            {
                _diagnosticSummaryLabel.text = _currentResult.InfoCount > 0
                    ? $"✓ 0 错误 · {_currentResult.InfoCount} 提示 (已加载 {regCount} 个 Sink)"
                    : $"✓ 语法与语义契约校验通过 (已加载 {regCount} 个 Sink)";
                _diagnosticSummaryLabel.style.color = dark ? new Color(0.45f, 0.85f, 0.5f) : new Color(0.1f, 0.5f, 0.15f);
            }
            else
            {
                _diagnosticSummaryLabel.text =
                    $"{_currentResult.ErrorCount} 错误 · {_currentResult.WarningCount} 警告 · {_currentResult.InfoCount} 提示";
                _diagnosticSummaryLabel.style.color = _currentResult.ErrorCount > 0
                    ? GetSeverityColor(PrettyDiagnosticSeverity.Error, dark)
                    : GetSeverityColor(PrettyDiagnosticSeverity.Warning, dark);
            }

            if (syncToTarget && _targetComponent != null)
            {
                SyncRawToTarget(_currentResult.RawText);
            }

            UpdateApplyButtonState();
            UpdateCursorStatusAndHighlight();
        }

        private void UpdateCursorStatusAndHighlight()
        {
            if (_prettyTextField == null || _currentResult == null) return;

            string text = _prettyTextField.value ?? string.Empty;
            int cursor = Mathf.Clamp(_prettyTextField.cursorIndex, 0, text.Length);
            bool dark = EditorGUIUtility.isProSkin;

            if (_editorStatusLabel != null)
            {
                var pos = _currentResult.SourceMap.GetPrettyLinePosition(cursor);
                _editorStatusLabel.text =
                    $"{pos}  |  共 {_currentResult.SourceMap.PrettyLineCount} 行  |  已解析标签: {_currentResult.ParsedTags.Count}";
            }

            if (_highlightOverlayLabel != null)
            {
                _highlightOverlayLabel.text = MarkupSyntaxHighlighter.BuildHighlightedRichText(
                    _currentResult,
                    cursor,
                    dark,
                    _showVisibleWhitespace);
            }

            if (_inspectorBar != null && _inspectorTitleLabel != null && _inspectorDetailLabel != null)
            {
                var info = MarkupEditorIntelliSense.InspectAtOffset(_currentResult, cursor);
                _inspectorTitleLabel.text = info.Title;
                _inspectorDetailLabel.text = info.Detail;
                _inspectorDetailLabel.style.display = string.IsNullOrEmpty(info.Detail)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;

                Color accent = info.DiagnosticSeverity.HasValue
                    ? GetSeverityColor(info.DiagnosticSeverity.Value, dark)
                    : dark ? new Color(0.31f, 0.78f, 0.69f) : new Color(0.0f, 0.45f, 0.45f);
                _inspectorBar.style.borderLeftColor = accent;
                _inspectorTitleLabel.style.color = info.DiagnosticSeverity.HasValue
                    ? accent
                    : dark ? new Color(0.90f, 0.92f, 0.95f) : new Color(0.12f, 0.14f, 0.16f);
            }
        }

        private void RefreshCompletionPopup(bool forceAtCaret)
        {
            if (_prettyTextField == null || _completionPopup == null) return;

            string text = _prettyTextField.value ?? string.Empty;
            int caret = Mathf.Clamp(_prettyTextField.cursorIndex, 0, text.Length);

            if (!forceAtCaret && caret == _lastDismissedCaret)
            {
                CloseCompletionPopup();
                return;
            }

            var suggestions = MarkupEditorIntelliSense.GetCompletions(text, caret, forceSuggestAtCaret: forceAtCaret);
            if (suggestions.Count == 0)
            {
                CloseCompletionPopup();
                return;
            }

            _completionItems.Clear();
            _completionItems.AddRange(suggestions);
            _selectedCompletionIndex = Mathf.Clamp(_selectedCompletionIndex, 0, _completionItems.Count - 1);

            int visibleRows = Mathf.Min(_completionItems.Count, 7);
            _completionListView.style.height = visibleRows * 22f;
            _completionListView.Rebuild();
            _completionListView.SetSelectionWithoutNotify(new[] { _selectedCompletionIndex });
            _completionListView.ScrollToItem(_selectedCompletionIndex);
            _completionDetailLabel.text = _completionItems[_selectedCompletionIndex].Tooltip + "  [↑/↓ 选择 · Tab/Enter 确认 · Esc 关闭]";

            _isCompletionOpen = true;
            _completionPopup.style.display = DisplayStyle.Flex;
            PositionCompletionPopupNearCaret();
        }

        private void PositionCompletionPopupNearCaret()
        {
            if (_completionPopup == null || _prettyTextField == null) return;

            Vector2 localCaret = _prettyTextField.textSelection.cursorPosition;
            Vector2 worldCaret = _prettyTextField.LocalToWorld(localCaret);
            Vector2 rootLocal = rootVisualElement.WorldToLocal(worldCaret);

            float rootW = rootVisualElement.layout.width;
            float rootH = rootVisualElement.layout.height;
            const float popupW = 330f;
            float popupH = Mathf.Min(_completionItems.Count, 7) * 22f + 34f;

            float x = float.IsNaN(rootLocal.x) ? 48f : rootLocal.x;
            float y = float.IsNaN(rootLocal.y) ? 96f : rootLocal.y + 18f;

            if (!float.IsNaN(rootW) && rootW > popupW + 12f)
                x = Mathf.Clamp(x, 8f, rootW - popupW - 8f);
            if (!float.IsNaN(rootH) && rootH > popupH + 24f && y + popupH > rootH - 6f)
                y = Mathf.Max(28f, rootLocal.y - popupH - 4f);

            _completionPopup.style.left = x;
            _completionPopup.style.top = y;
        }

        private void CloseCompletionPopup()
        {
            _isCompletionOpen = false;
            if (_completionPopup != null)
                _completionPopup.style.display = DisplayStyle.None;
        }

        private void MoveCompletionSelection(int delta)
        {
            if (!_isCompletionOpen || _completionItems.Count == 0) return;
            _selectedCompletionIndex = (_selectedCompletionIndex + delta + _completionItems.Count) % _completionItems.Count;
            _completionListView.SetSelectionWithoutNotify(new[] { _selectedCompletionIndex });
            _completionListView.ScrollToItem(_selectedCompletionIndex);
            _completionDetailLabel.text = _completionItems[_selectedCompletionIndex].Tooltip + "  [↑/↓ 选择 · Tab/Enter 确认 · Esc 关闭]";
        }

        private void ApplyCompletion(int index)
        {
            if (_prettyTextField == null || index < 0 || index >= _completionItems.Count) return;

            var item = _completionItems[index];
            string value = _prettyTextField.value ?? string.Empty;
            int repStart = Mathf.Clamp(item.ReplaceStart, 0, value.Length);
            int repLen = Mathf.Clamp(item.ReplaceLength, 0, value.Length - repStart);

            string updated = value.Substring(0, repStart) + item.InsertText + value.Substring(repStart + repLen);
            int nextCursor = Mathf.Clamp(item.NextCursorOffset, 0, updated.Length);

            CloseCompletionPopup();
            SetPrettyEditorText(updated, syncToTarget: _autoSync);

            _prettyTextField.schedule.Execute(() =>
            {
                _prettyTextField.Focus();
                _prettyTextField.SelectRange(nextCursor, nextCursor);
                UpdateCursorStatusAndHighlight();
            });
        }

        private void SyncRawToTarget(string rawText)
        {
            if (_targetComponent == null) return;
            _lastSyncedTargetRaw = rawText;
            WriteTargetOriginalText(_targetComponent, rawText);
        }

        private void OnApplyClicked()
        {
            if (_targetComponent == null || _currentResult == null) return;
            SyncRawToTarget(_currentResult.RawText);
            UpdateApplyButtonState();
            ShowNotification(new GUIContent("已将非优质打印实际文本写回 originalText"));
        }

        private void UpdateApplyButtonState()
        {
            if (_applyButton == null) return;
            if (_targetComponent == null)
            {
                _applyButton.SetEnabled(false);
                _applyButton.text = "草稿模式";
                return;
            }

            string targetRaw = ReadTargetOriginalText(_targetComponent);
            string currentRaw = _currentResult != null ? _currentResult.RawText : targetRaw;
            bool dirty = !string.Equals(targetRaw, currentRaw, StringComparison.Ordinal);
            _applyButton.SetEnabled(dirty || !_autoSync);
            _applyButton.text = dirty ? "写回目标 *" : "已同步";
        }

        private void FormatCurrentBuffer()
        {
            if (_prettyTextField == null) return;
            CloseCompletionPopup();
            var compiled = MarkupPrettyCompiler.Compile(_prettyTextField.value ?? string.Empty, _expandTmpTags);
            var opts = new MarkupPrettyFormatOptions("    ", normalizeTagSpacing: true, expandTmpTags: _expandTmpTags);
            string formatted = MarkupPrettyFormatter.Format(compiled.RawText, opts);
            SetPrettyEditorText(formatted, syncToTarget: _autoSync);
        }

        private void PasteRawFromClipboard()
        {
            CloseCompletionPopup();
            string rawClipboard = EditorGUIUtility.systemCopyBuffer ?? string.Empty;
            var opts = new MarkupPrettyFormatOptions("    ", normalizeTagSpacing: false, expandTmpTags: _expandTmpTags);
            string pretty = MarkupPrettyFormatter.Format(rawClipboard, opts);
            SetPrettyEditorText(pretty, syncToTarget: _autoSync);
        }

        private void CopyRawToClipboard()
        {
            if (_currentResult == null) return;
            EditorGUIUtility.systemCopyBuffer = _currentResult.RawText;
            ShowNotification(new GUIContent($"已复制实际语言文本 ({_currentResult.RawText.Length} 字符)"));
        }

        private void JumpToDiagnostic(int index)
        {
            if (_prettyTextField == null || index < 0 || index >= _diagnosticItems.Count) return;
            CloseCompletionPopup();
            var diag = _diagnosticItems[index];
            _prettyTextField.Focus();
            int len = (_prettyTextField.value ?? string.Empty).Length;
            int start = Mathf.Clamp(diag.PrettySpan.StartOffset, 0, len);
            int end = Mathf.Clamp(diag.PrettySpan.EndOffset, start, len);
            _prettyTextField.SelectRange(start, end);
            UpdateCursorStatusAndHighlight();
        }

        private void OnPrettyFieldKeyDown(KeyDownEvent evt)
        {
            if (_prettyTextField == null) return;

            // Never intercept keystrokes while Chinese/CJK IME is actively composing characters
            if (!string.IsNullOrEmpty(Input.compositionString))
                return;

            // Ctrl + Space -> Open contextual keyword completion at caret
            if (evt.ctrlKey && !evt.altKey && evt.keyCode == KeyCode.Space)
            {
                _lastDismissedCaret = -1;
                _selectedCompletionIndex = 0;
                RefreshCompletionPopup(forceAtCaret: true);
                evt.StopPropagation();
                evt.PreventDefault();
                return;
            }

            // Completion popup keyboard navigation
            if (_isCompletionOpen && _completionItems.Count > 0)
            {
                if (evt.keyCode == KeyCode.DownArrow)
                {
                    MoveCompletionSelection(1);
                    evt.StopPropagation();
                    evt.PreventDefault();
                    return;
                }

                if (evt.keyCode == KeyCode.UpArrow)
                {
                    MoveCompletionSelection(-1);
                    evt.StopPropagation();
                    evt.PreventDefault();
                    return;
                }

                if (evt.keyCode == KeyCode.Escape)
                {
                    _lastDismissedCaret = _prettyTextField.cursorIndex;
                    CloseCompletionPopup();
                    evt.StopPropagation();
                    evt.PreventDefault();
                    return;
                }

                if ((evt.keyCode == KeyCode.Tab || evt.character == '\t' ||
                     evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) &&
                    !evt.ctrlKey && !evt.altKey && !evt.commandKey && !evt.shiftKey)
                {
                    ApplyCompletion(_selectedCompletionIndex);
                    evt.StopPropagation();
                    evt.PreventDefault();
                    return;
                }
            }

            // Alt + Shift + F -> Canonical Pretty Format
            if (evt.altKey && evt.shiftKey && evt.keyCode == KeyCode.F)
            {
                FormatCurrentBuffer();
                evt.StopPropagation();
                evt.PreventDefault();
                return;
            }

            // Tab / Shift+Tab -> Insert 4 spaces or outdent current line without losing focus
            if (evt.keyCode == KeyCode.Tab || evt.character == '\t')
            {
                if (!evt.ctrlKey && !evt.altKey && !evt.commandKey)
                {
                    HandleTabIndentation(outdent: evt.shiftKey);
                    evt.StopPropagation();
                    evt.PreventDefault();
                }
            }
        }

        private void HandleTabIndentation(bool outdent)
        {
            string value = _prettyTextField.value ?? string.Empty;
            int cursor = Mathf.Clamp(_prettyTextField.cursorIndex, 0, value.Length);
            int select = Mathf.Clamp(_prettyTextField.selectIndex, 0, value.Length);
            int selStart = Mathf.Min(cursor, select);
            int selEnd = Mathf.Max(cursor, select);

            if (!outdent && selStart == selEnd)
            {
                string updated = value.Insert(selStart, "    ");
                SetPrettyEditorText(updated, syncToTarget: _autoSync);
                int nextCursor = selStart + 4;
                _prettyTextField.schedule.Execute(() =>
                {
                    _prettyTextField.Focus();
                    _prettyTextField.SelectRange(nextCursor, nextCursor);
                    UpdateCursorStatusAndHighlight();
                });
                return;
            }

            int lineStart = selStart;
            while (lineStart > 0 && value[lineStart - 1] != '\n')
                lineStart--;

            int lineEnd = selEnd;
            while (lineEnd < value.Length && value[lineEnd] != '\n')
                lineEnd++;

            string block = value.Substring(lineStart, lineEnd - lineStart);
            string[] subLines = block.Split('\n');
            var sb = new StringBuilder(block.Length + subLines.Length * 4);

            for (int i = 0; i < subLines.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                string line = subLines[i];
                if (outdent)
                {
                    int remove = 0;
                    while (remove < 4 && remove < line.Length && line[remove] == ' ')
                        remove++;
                    if (remove == 0 && line.Length > 0 && line[0] == '\t')
                        remove = 1;
                    sb.Append(line, remove, line.Length - remove);
                }
                else
                {
                    sb.Append("    ").Append(line);
                }
            }

            string replacedBlock = sb.ToString();
            string finalValue = value.Substring(0, lineStart) + replacedBlock + value.Substring(lineEnd);
            SetPrettyEditorText(finalValue, syncToTarget: _autoSync);

            int newEnd = lineStart + replacedBlock.Length;
            _prettyTextField.schedule.Execute(() =>
            {
                _prettyTextField.Focus();
                _prettyTextField.SelectRange(lineStart, newEnd);
                UpdateCursorStatusAndHighlight();
            });
        }

        private void PopulateInsertTagMenu(DropdownMenu menu)
        {
            while (menu.MenuItems().Count > 0)
                menu.RemoveItemAt(0);

            var declarations = MarkupEditorRegistryHelper.GetRegisteredDeclarations();
            if (declarations.Count == 0)
            {
                menu.AppendAction("当前无已注册标签 (点击刷新注册表)", _ =>
                {
                    MarkupEditorRegistryHelper.RefreshAllUserAssemblies();
                    RebuildPreview(syncToTarget: false);
                });
                return;
            }

            foreach (var decl in declarations)
            {
                foreach (string tagName in decl.Names)
                {
                    string capturedName = tagName;
                    menu.AppendAction($"{capturedName}/块标签 <{capturedName}>...</{capturedName}>", _ =>
                        InsertBlockTemplate(capturedName, null));

                    if (decl.Properties.Count > 0)
                    {
                        string propSpec = BuildDefaultPropertyTemplate(decl.Properties);
                        menu.AppendAction($"{capturedName}/带属性块 <{capturedName} : {propSpec}>", _ =>
                            InsertBlockTemplate(capturedName, propSpec));
                    }

                    foreach (var method in decl.Methods)
                    {
                        string singleTag = BuildMethodTagTemplate(capturedName, method);
                        menu.AppendAction($"{capturedName}/单标记 {singleTag}", _ =>
                            InsertTextAtSelection(singleTag, placeOnOwnLine: true));
                    }
                }
            }
        }

        private void PopulateSpecialMenu(DropdownMenu menu)
        {
            menu.AppendAction("插入空行 (实际台词换行 \\n)", _ => InsertTextAtSelection("\n\n", placeOnOwnLine: false));
            menu.AppendAction("插入标签间独立空格行", _ => InsertTextAtSelection(" ", placeOnOwnLine: true));
            menu.AppendSeparator();
            menu.AppendAction("正文转义 < (&<)", _ => InsertTextAtSelection("&<", placeOnOwnLine: false));
            menu.AppendAction("正文转义 > (&>)", _ => InsertTextAtSelection("&>", placeOnOwnLine: false));
            menu.AppendAction("正文转义 & (&&)", _ => InsertTextAtSelection("&&", placeOnOwnLine: false));
        }

        private void InsertBlockTemplate(string tagName, string propertyClause)
        {
            if (_prettyTextField == null) return;
            string value = _prettyTextField.value ?? string.Empty;
            int selStart = Mathf.Clamp(Mathf.Min(_prettyTextField.cursorIndex, _prettyTextField.selectIndex), 0, value.Length);
            int selEnd = Mathf.Clamp(Mathf.Max(_prettyTextField.cursorIndex, _prettyTextField.selectIndex), 0, value.Length);

            string openTag = string.IsNullOrEmpty(propertyClause)
                ? $"<{tagName}>"
                : $"<{tagName} : {propertyClause}>";
            string closeTag = $"</{tagName}>";
            string selected = selEnd > selStart ? value.Substring(selStart, selEnd - selStart).Trim('\r', '\n') : "正文";

            string indent = DetectCurrentLineIndent(value, selStart);
            bool needLeadingNewline = selStart > 0 && value[selStart - 1] != '\n';
            bool needTrailingNewline = selEnd < value.Length && value[selEnd] != '\n';

            var sb = new StringBuilder();
            if (needLeadingNewline) sb.Append('\n').Append(indent);
            sb.Append(openTag).Append('\n')
              .Append(indent).Append("    ").Append(selected).Append('\n')
              .Append(indent).Append(closeTag);
            if (needTrailingNewline) sb.Append('\n').Append(indent);

            string snippet = sb.ToString();
            string updated = value.Substring(0, selStart) + snippet + value.Substring(selEnd);
            SetPrettyEditorText(updated, syncToTarget: _autoSync);

            int bodyStart = selStart + (needLeadingNewline ? 1 + indent.Length : 0) + openTag.Length + 1 + indent.Length + 4;
            int bodyEnd = bodyStart + selected.Length;
            _prettyTextField.schedule.Execute(() =>
            {
                _prettyTextField.Focus();
                _prettyTextField.SelectRange(bodyStart, bodyEnd);
                UpdateCursorStatusAndHighlight();
            });
        }

        private void InsertTextAtSelection(string snippet, bool placeOnOwnLine)
        {
            if (_prettyTextField == null) return;
            string value = _prettyTextField.value ?? string.Empty;
            int selStart = Mathf.Clamp(Mathf.Min(_prettyTextField.cursorIndex, _prettyTextField.selectIndex), 0, value.Length);
            int selEnd = Mathf.Clamp(Mathf.Max(_prettyTextField.cursorIndex, _prettyTextField.selectIndex), 0, value.Length);

            string indent = DetectCurrentLineIndent(value, selStart);
            string insertion = snippet;
            if (placeOnOwnLine)
            {
                bool needLead = selStart > 0 && value[selStart - 1] != '\n';
                bool needTrail = selEnd < value.Length && value[selEnd] != '\n';
                insertion = (needLead ? "\n" + indent : string.Empty) + snippet + (needTrail ? "\n" + indent : string.Empty);
            }

            string updated = value.Substring(0, selStart) + insertion + value.Substring(selEnd);
            SetPrettyEditorText(updated, syncToTarget: _autoSync);
            int cursor = selStart + insertion.Length;
            _prettyTextField.schedule.Execute(() =>
            {
                _prettyTextField.Focus();
                _prettyTextField.SelectRange(cursor, cursor);
                UpdateCursorStatusAndHighlight();
            });
        }

        private static string DetectCurrentLineIndent(string text, int offset)
        {
            int lineStart = offset;
            while (lineStart > 0 && text[lineStart - 1] != '\n')
                lineStart--;
            int indentEnd = lineStart;
            while (indentEnd < offset && text[indentEnd] == ' ')
                indentEnd++;
            return text.Substring(lineStart, indentEnd - lineStart);
        }

        private static string BuildDefaultPropertyTemplate(IReadOnlyList<MarkupDeclaration.Property> properties)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < properties.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(properties[i].Name).Append(" = ").Append(SampleLiteralFor(properties[i].DataType));
            }
            return sb.ToString();
        }

        private static string BuildMethodTagTemplate(string tagName, MarkupDeclaration.Method method)
        {
            var addressable = new List<MarkupDeclaration.Parameter>();
            for (int i = 0; i < method.Parameters.Count; i++)
            {
                if (!string.IsNullOrEmpty(method.Parameters[i].Name) && method.Parameters[i].DataType.HasValue)
                    addressable.Add(method.Parameters[i]);
            }

            if (addressable.Count == 0)
                return $"<{tagName} : {method.Name}>";

            if (method.SingleParameterName != null && addressable.Count == 1)
                return $"<{tagName} : {method.Name}({SampleLiteralFor(addressable[0].DataType.Value)})>";

            var sb = new StringBuilder();
            sb.Append('<').Append(tagName).Append(" : ").Append(method.Name).Append('(');
            for (int i = 0; i < addressable.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(addressable[i].Name).Append(": ").Append(SampleLiteralFor(addressable[i].DataType.Value));
            }
            sb.Append(")>");
            return sb.ToString();
        }

        private static string SampleLiteralFor(MarkupDataType dataType)
        {
            return dataType switch
            {
                MarkupDataType.String => "\"text\"",
                MarkupDataType.Int => "1",
                MarkupDataType.Float => "1.0",
                MarkupDataType.Boolean => "true",
                _ => "1"
            };
        }

        private void UpdateLineGutter(string prettyText)
        {
            if (_lineGutterLabel == null) return;
            int lineCount = 1;
            for (int i = 0; i < prettyText.Length; i++)
            {
                if (prettyText[i] == '\n') lineCount++;
            }

            var sb = new StringBuilder(lineCount * 4);
            for (int line = 1; line <= lineCount; line++)
            {
                if (line > 1) sb.Append('\n');
                sb.Append(line);
            }
            _lineGutterLabel.text = sb.ToString();
        }

        private void OnUndoRedoPerformed()
        {
            if (_targetComponent != null)
            {
                string currentTargetRaw = ReadTargetOriginalText(_targetComponent);
                if (!string.Equals(currentTargetRaw, _currentResult?.RawText, StringComparison.Ordinal))
                {
                    BindTarget(_targetComponent, forceReloadFromTarget: true);
                }
            }
        }

        private void OnSelectionChanged()
        {
            if (!_followSelection) return;
            var candidate = ResolvePipelineComponent(Selection.activeObject);
            if (candidate != null && candidate != _targetComponent)
            {
                BindTarget(candidate, forceReloadFromTarget: true);
            }
        }

        private void PollExternalTargetChanges()
        {
            if (_targetComponent == null)
            {
                if (!ReferenceEquals(_targetComponent, null))
                    BindTarget(null, forceReloadFromTarget: false);
                return;
            }

            if (_prettyTextField != null && _prettyTextField.focusController?.focusedElement == _prettyTextField)
                return;

            string targetRaw = ReadTargetOriginalText(_targetComponent);
            if (!string.Equals(targetRaw, _lastSyncedTargetRaw, StringComparison.Ordinal) &&
                !string.Equals(targetRaw, _currentResult?.RawText, StringComparison.Ordinal))
            {
                BindTarget(_targetComponent, forceReloadFromTarget: true);
            }
        }

        private void LoadPreferences()
        {
            _autoSync = EditorPrefs.GetBool(PrefAutoSync, true);
            _showVisibleWhitespace = EditorPrefs.GetBool(PrefShowWhitespace, true);
            _expandTmpTags = EditorPrefs.GetBool(PrefExpandTmp, false);
            _followSelection = EditorPrefs.GetBool(PrefFollowSelection, false);
            _runPreprocessors = EditorPrefs.GetBool(PrefRunPreprocess, false);
        }

        private void SavePreferences()
        {
            EditorPrefs.SetBool(PrefAutoSync, _autoSync);
            EditorPrefs.SetBool(PrefShowWhitespace, _showVisibleWhitespace);
            EditorPrefs.SetBool(PrefExpandTmp, _expandTmpTags);
            EditorPrefs.SetBool(PrefFollowSelection, _followSelection);
            EditorPrefs.SetBool(PrefRunPreprocess, _runPreprocessors);
        }

        private static VisualElement BuildSectionHeader(string title, out Label statsLabel, bool dark)
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    justifyContent = Justify.SpaceBetween,
                    alignItems = Align.Center,
                    marginBottom = 3
                }
            };
            row.Add(new Label(title)
            {
                style = { unityFontStyleAndWeight = FontStyle.Bold, fontSize = 12 }
            });
            statsLabel = new Label
            {
                style =
                {
                    fontSize = 11,
                    color = dark ? new Color(0.65f, 0.75f, 0.65f) : new Color(0.25f, 0.4f, 0.25f)
                }
            };
            row.Add(statsLabel);
            return row;
        }

        private static VisualElement CreateCardBox(bool dark, float minHeight)
        {
            return new VisualElement
            {
                style =
                {
                    minHeight = minHeight,
                    paddingLeft = 8,
                    paddingRight = 8,
                    paddingTop = 6,
                    paddingBottom = 6,
                    backgroundColor = dark ? new Color(0.12f, 0.12f, 0.12f) : new Color(0.94f, 0.94f, 0.94f),
                    borderTopWidth = 1,
                    borderBottomWidth = 1,
                    borderLeftWidth = 1,
                    borderRightWidth = 1,
                    borderTopColor = dark ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.68f, 0.68f, 0.68f),
                    borderBottomColor = dark ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.68f, 0.68f, 0.68f),
                    borderLeftColor = dark ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.68f, 0.68f, 0.68f),
                    borderRightColor = dark ? new Color(0.24f, 0.24f, 0.24f) : new Color(0.68f, 0.68f, 0.68f)
                }
            };
        }

        private static TextField CreateReadOnlySelectableTextField(bool dark, float minHeight)
        {
            var tf = new TextField
            {
                multiline = true,
                isReadOnly = true,
                style =
                {
                    minHeight = minHeight,
                    marginLeft = 0,
                    marginRight = 0,
                    fontSize = 12f
                }
            };
            var input = tf.Q("unity-text-input");
            if (input != null)
            {
                input.style.whiteSpace = WhiteSpace.Normal;
                input.style.backgroundColor = dark ? new Color(0.13f, 0.13f, 0.13f) : new Color(0.92f, 0.92f, 0.92f);
                input.style.paddingLeft = 6;
                input.style.paddingRight = 6;
                input.style.paddingTop = 5;
                input.style.paddingBottom = 5;
            }
            return tf;
        }

        private static Color GetSeverityColor(PrettyDiagnosticSeverity severity, bool dark)
        {
            return severity switch
            {
                PrettyDiagnosticSeverity.Error => dark ? new Color(1f, 0.42f, 0.42f) : new Color(0.75f, 0.12f, 0.12f),
                PrettyDiagnosticSeverity.Warning => dark ? new Color(0.98f, 0.78f, 0.32f) : new Color(0.65f, 0.42f, 0.0f),
                _ => dark ? new Color(0.55f, 0.78f, 1f) : new Color(0.12f, 0.38f, 0.72f)
            };
        }
    }
}
