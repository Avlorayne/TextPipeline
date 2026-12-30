using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TextPipeline.Samples
{
    /// <summary>
    /// Effects Demo 精简 UI 外壳：管理顶部操作栏、左侧导航、页签容器、Playground 交互与右侧 Execution Trace。
    /// </summary>
    internal sealed class DemoShellView : IDisposable
    {
        private static readonly float[] SpeedPresets = { 0f, 0.5f, 1f, 2f, 4f };
        private static readonly float[] PlaygroundFontSizes = { 16f, 22f, 40f };

        private readonly EffectsDemoBootstrap _host;
        private readonly DemoPageBuilder _pageBuilder;
        private readonly PlaygroundPreset[] _presets;

        private readonly Dictionary<DemoTab, DemoTabPage> _pages = new();
        private readonly Dictionary<DemoTab, Button> _navButtons = new();
        private readonly Dictionary<DemoTab, Image> _navIndicators = new();
        private readonly List<(float speed, Button button)> _speedButtons = new();
        private readonly List<(float size, Button button)> _playgroundFontSizeButtons = new();

        private Canvas _canvas;
        private TMP_Text _headerTitle;
        private TMP_Text _headerSubtitle;
        private TMP_Text _speedLabel;
        private Button _consoleToggleBtn;
        private TMP_Text _consoleToggleLabel;
        private float _currentSpeed = 1f;
        private float _lastObservedInspectorSpeed = 1f;
        private bool _currentUseDynamicScaling;
        private float _currentReferenceFontSize = 40f;
        private bool _lastObservedInspectorScaling;
        private float _lastObservedInspectorRefSize = 40f;
        private float _playgroundFontSize = 22f;

        private TMP_Text _traceText;
        private TMP_Text _traceCountText;
        private ScrollRect _traceScroll;
        private bool _traceDirty;
        private int _lastLifetimeVersion = -1;
        private Coroutine _scopeReplayRoutine;
        private Coroutine _tabActivationRoutine;
        private DemoTab _activeTab = DemoTab.Overview;

        // Playground 控件
        private TMP_InputField _playgroundInput;
        private TMP_InputField _playgroundPlayerInput;
        private TMP_InputField _playgroundSpeedInput;
        private TMP_InputField _playgroundRefSizeInput;
        private Button _playgroundScalingBtn;
        private TMP_Text _playgroundScalingLabel;
        private TextPipelineUGUI _playgroundUgui;
        private TextPipeline _playgroundComponent;
        private DemoVariablesSource _playgroundUguiVars;
        private DemoVariablesSource _playgroundCompVars;
        private Button _hostUguiBtn;
        private Button _hostCompBtn;
        private Button _preprocessBtn;
        private TMP_Text _preprocessLabel;
        private DemoDiagnosticsPanel _diagnostics;
        private bool _useUGUI = true;
        private bool _usePreprocess;
        private bool _exitToggleB;

        public DemoShellView(EffectsDemoBootstrap host)
        {
            _host = host;
            _presets = DemoCatalog.BuildPresets(host);
            _pageBuilder = new DemoPageBuilder(
                host,
                SelectTab,
                LoadIntoPlayground,
                StartScopeReplay,
                enabled => TrySetEffectScaling(enabled, _currentReferenceFontSize, log: true),
                refSize => TrySetEffectScaling(_currentUseDynamicScaling, refSize, log: true));
        }

        public IEnumerator BuildAsync(DemoTab initialTab)
        {
            DemoTrace.Clear();
            DemoLifetimeTracker.Clear();
            DemoTrace.LogToConsole = _host.logTraceToConsole;
            DemoTrace.Changed += OnTraceChanged;

            BuildCanvasShell();
            if (!TrySetPlaybackSpeed(_host.playbackSpeed, log: false))
                TrySetPlaybackSpeed(1f, log: false);
            if (!TrySetEffectScaling(_host.useDynamicScaling, _host.referenceFontSize, log: false))
                TrySetEffectScaling(_host.useDynamicScaling, 40f, log: false);
            yield return null; // 等待 Overlay Canvas 完成首帧尺寸计算。

            SelectTab(initialTab);
            FlushTrace();
        }

        public void Tick()
        {
            if (!_host.playbackSpeed.Equals(_lastObservedInspectorSpeed))
                TrySetPlaybackSpeed(_host.playbackSpeed, log: true);

            if (_host.useDynamicScaling != _lastObservedInspectorScaling ||
                !_host.referenceFontSize.Equals(_lastObservedInspectorRefSize))
                TrySetEffectScaling(_host.useDynamicScaling, _host.referenceFontSize, log: true);

            if (_traceDirty)
            {
                _traceDirty = false;
                FlushTrace();
            }

            if (_pageBuilder.ProbeSummaryText != null && _lastLifetimeVersion != DemoLifetimeTracker.Version)
            {
                _lastLifetimeVersion = DemoLifetimeTracker.Version;
                _pageBuilder.ProbeSummaryText.text = DemoLifetimeTracker.BuildSummary();
            }
        }

        public void Dispose()
        {
            DemoTrace.Changed -= OnTraceChanged;
            CancelScopeReplay();
            _diagnostics?.Dispose();
            _diagnostics = null;
            if (_canvas != null)
            {
                UnityEngine.Object.Destroy(_canvas.gameObject);
                _canvas = null;
            }
        }

        private void BuildCanvasShell()
        {
            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var canvasGo = new GameObject("Demo Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(_host.transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = DemoUiFactory.CreatePanel("Background", _canvas.transform, DemoTheme.Background);
            DemoUiFactory.Stretch(bg.rectTransform);

            BuildHeader(bg.transform);
            BuildBody(bg.transform);
            UpdateConsoleVisual();
            UpdatePlaygroundToggles();
        }

        private void BuildHeader(Transform parent)
        {
            var bar = DemoUiFactory.CreatePanel("Header", parent, DemoTheme.Surface);
            var rect = bar.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(DemoTheme.OuterPadding, -(DemoTheme.OuterPadding + DemoTheme.HeaderHeight));
            rect.offsetMax = new Vector2(-DemoTheme.OuterPadding, -DemoTheme.OuterPadding);
            DemoUiFactory.AddHorizontalLayout(bar.gameObject, padding: 12, spacing: 10);

            var titles = DemoUiFactory.CreateRect("Titles", bar.transform);
            DemoUiFactory.AddVerticalLayout(titles, spacing: 1);
            DemoUiFactory.SetLayout(titles, flexWidth: 1f);
            _headerTitle = DemoUiFactory.CreateText("Title", titles.transform, "Effects Demo", 17f, DemoTheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);
            _headerSubtitle = DemoUiFactory.CreateText("Subtitle", titles.transform, "", 11.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.MidlineLeft, false, false);

            BuildHeaderSpeedControls(bar.transform);
            DemoUiFactory.CreateButton(bar.transform, "Replay Tab", ReplayActiveTab, DemoTheme.ButtonActive);
            DemoUiFactory.CreateButton(bar.transform, "Refresh", RefreshActiveTab, DemoTheme.ButtonBg);
            _consoleToggleBtn = DemoUiFactory.CreateButton(bar.transform, "Console: OFF", ToggleConsole, DemoTheme.CardAlt);
            _consoleToggleLabel = _consoleToggleBtn.GetComponentInChildren<TMP_Text>();
            DemoUiFactory.CreateButton(bar.transform, "Clear Trace", DemoTrace.Clear, DemoTheme.CardAlt);
        }

        private void BuildHeaderSpeedControls(Transform parent)
        {
            var speedGroup = DemoUiFactory.CreatePanel("Speed Group", parent, DemoTheme.InputBg);
            DemoUiFactory.AddHorizontalLayout(speedGroup.gameObject, padding: 4, spacing: 4, alignment: TextAnchor.MiddleCenter);
            DemoUiFactory.SetLayout(speedGroup.gameObject, flexWidth: 0f, flexHeight: 0f);

            _speedLabel = DemoUiFactory.CreateText("Speed Label", speedGroup.transform, "Speed 1x",
                10.5f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);
            DemoUiFactory.SetLayout(_speedLabel.gameObject, minWidth: 72f, prefWidth: 72f, flexWidth: 0f);

            _speedButtons.Clear();
            foreach (float preset in SpeedPresets)
            {
                float captured = preset;
                var btn = DemoUiFactory.CreateButton(speedGroup.transform, FormatSpeed(preset),
                    () => TrySetPlaybackSpeed(captured, log: true),
                    DemoTheme.CardAlt,
                    minWidth: Mathf.Approximately(preset, 0.5f) ? 42f : 32f,
                    height: 24f,
                    fontSize: 11f);
                _speedButtons.Add((preset, btn));
            }
        }

        private void BuildBody(Transform parent)
        {
            var body = DemoUiFactory.CreateRect("Body", parent);
            var bodyRect = body.GetComponent<RectTransform>();
            DemoUiFactory.Stretch(bodyRect,
                left: DemoTheme.OuterPadding,
                bottom: DemoTheme.OuterPadding,
                right: DemoTheme.OuterPadding,
                top: DemoTheme.OuterPadding + DemoTheme.HeaderHeight + DemoTheme.Gap);
            DemoUiFactory.AddHorizontalLayout(body, spacing: DemoTheme.Gap);

            BuildSidebar(body.transform);
            BuildCenterHost(body.transform);
            BuildTraceDrawer(body.transform);
        }

        private void BuildSidebar(Transform parent)
        {
            var sidebar = DemoUiFactory.CreatePanel("Sidebar", parent, DemoTheme.Surface);
            DemoUiFactory.SetLayout(sidebar.gameObject, minWidth: DemoTheme.SidebarWidth, prefWidth: DemoTheme.SidebarWidth, flexWidth: 0f, flexHeight: 1f);
            DemoUiFactory.AddVerticalLayout(sidebar.gameObject, padding: 10, spacing: 6);

            DemoUiFactory.CreateText("Nav Title", sidebar.transform, "DEMOS", 10.5f, DemoTheme.TextMuted, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);

            foreach (var entry in DemoCatalog.Tabs)
            {
                var tab = entry.tab;
                var row = DemoUiFactory.CreatePanel("Nav " + entry.title, sidebar.transform, DemoTheme.CardAlt);
                var btn = row.gameObject.AddComponent<Button>();
                btn.targetGraphic = row;
                btn.onClick.AddListener(() => SelectTab(tab));
                DemoUiFactory.AddHorizontalLayout(row.gameObject, spacing: 8);
                DemoUiFactory.SetLayout(row.gameObject, minHeight: 34f, prefHeight: 34f, flexWidth: 1f);

                var indicator = DemoUiFactory.CreatePanel("Indicator", row.transform, DemoTheme.Accent);
                DemoUiFactory.SetLayout(indicator.gameObject, minWidth: 3f, prefWidth: 3f, flexWidth: 0f, minHeight: 34f, flexHeight: 1f);
                indicator.enabled = false;

                DemoUiFactory.CreateText("Label", row.transform, entry.title, 12.5f, DemoTheme.TextPrimary,
                    FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);

                _navButtons[tab] = btn;
                _navIndicators[tab] = indicator;
            }
        }

        private void BuildCenterHost(Transform parent)
        {
            var host = DemoUiFactory.CreateRect("Center Host", parent);
            DemoUiFactory.SetLayout(host, flexWidth: 1f, flexHeight: 1f);

            foreach (var entry in DemoCatalog.Tabs)
            {
                var (scroll, content) = DemoUiFactory.CreateScrollView("Page " + entry.tab, host.transform, contentPadding: 4, contentSpacing: 10);
                DemoUiFactory.Stretch(scroll.GetComponent<RectTransform>());
                var page = new DemoTabPage { Root = scroll.gameObject, Content = content };
                _pages[entry.tab] = page;

                if (entry.tab == DemoTab.Playground)
                    BuildPlayground(page);
                else
                    _pageBuilder.Populate(entry.tab, page);

                page.Root.SetActive(false);
            }
        }

        private void BuildPlayground(DemoTabPage page)
        {
            var presetsRow = DemoUiFactory.CreatePanel("Presets", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(presetsRow.gameObject, padding: 10, spacing: 6);
            DemoUiFactory.CreateText("Label", presetsRow.transform, "PRESETS", 10.5f, DemoTheme.Accent, FontStyles.Bold, TextAlignmentOptions.TopLeft, false, false);
            var bar1 = DemoUiFactory.CreateRect("Presets Row 1", presetsRow.transform);
            DemoUiFactory.AddHorizontalLayout(bar1, spacing: 6);
            var bar2 = DemoUiFactory.CreateRect("Presets Row 2", presetsRow.transform);
            DemoUiFactory.AddHorizontalLayout(bar2, spacing: 6);
            for (int i = 0; i < _presets.Length; i++)
            {
                var captured = _presets[i];
                var row = i < 4 ? bar1.transform : bar2.transform;
                DemoUiFactory.CreateButton(row, captured.Name,
                    () => LoadIntoPlayground(captured.Markup, captured.UsePreprocessing, captured.PreferUGUI),
                    DemoTheme.CardAlt, height: 25f, fontSize: 11f);
            }

            var controls = DemoUiFactory.CreatePanel("Controls", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(controls.gameObject, padding: 10, spacing: 6);

            var topRow = DemoUiFactory.CreateRect("Host Row", controls.transform);
            DemoUiFactory.AddHorizontalLayout(topRow, spacing: 6);
            _hostUguiBtn = DemoUiFactory.CreateButton(topRow.transform, "UGUI", () => SetHost(true), DemoTheme.ButtonActive, height: 26f, fontSize: 11.5f);
            _hostCompBtn = DemoUiFactory.CreateButton(topRow.transform, "TextPipeline", () => SetHost(false), DemoTheme.CardAlt, height: 26f, fontSize: 11.5f);
            _preprocessBtn = DemoUiFactory.CreateButton(topRow.transform, "Preprocess: OFF", TogglePreprocess, DemoTheme.CardAlt, height: 26f, fontSize: 11.5f);
            _preprocessLabel = _preprocessBtn.GetComponentInChildren<TMP_Text>();
            _playgroundPlayerInput = DemoUiFactory.CreateInputField("Player", topRow.transform, _host.playerName, "playerName", prefHeight: 26f, fontSize: 11.5f);
            DemoUiFactory.SetLayout(_playgroundPlayerInput.gameObject, minWidth: 110f, flexWidth: 1f);

            var actionRow = DemoUiFactory.CreateRect("Action Row", controls.transform);
            DemoUiFactory.AddHorizontalLayout(actionRow, spacing: 6);
            DemoUiFactory.CreateButton(actionRow.transform, "Apply", ApplyPlayground, DemoTheme.ButtonActive, height: 26f, fontSize: 11.5f);
            DemoUiFactory.CreateButton(actionRow.transform, "Switch Exit", SwitchPlaygroundExit, DemoTheme.BadgeDisappearance, height: 26f, fontSize: 11.5f);
            DemoUiFactory.CreateButton(actionRow.transform, "Skip", () => ActivePlaygroundPipeline()?.SkipEffects(), DemoTheme.CardAlt, height: 26f, fontSize: 11.5f);
            DemoUiFactory.CreateButton(actionRow.transform, "Stop", () => ActivePlaygroundPipeline()?.StopEffects(), DemoTheme.ButtonDanger, height: 26f, fontSize: 11.5f);
            DemoUiFactory.CreateButton(actionRow.transform, "Refresh", RefreshPlayground, DemoTheme.CardAlt, height: 26f, fontSize: 11.5f);
            DemoUiFactory.CreateButton(actionRow.transform, "Redraw", () =>
            {
                var p = ActivePlaygroundPipeline();
                if (p != null) DemoTrace.Record($"Playground Redraw() -> {p.Redraw()}", DemoTraceCategory.System);
            }, DemoTheme.CardAlt, height: 26f, fontSize: 11.5f);

            var speedCaption = DemoUiFactory.CreateText("Speed Caption", actionRow.transform, "Speed:",
                11f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineRight, false, false);
            DemoUiFactory.SetLayout(speedCaption.gameObject, minWidth: 42f, prefWidth: 42f, flexWidth: 0f);
            _playgroundSpeedInput = DemoUiFactory.CreateInputField("Speed Input", actionRow.transform,
                FormatSpeedNumber(_currentSpeed), "1x", prefHeight: 26f, fontSize: 11.5f);
            DemoUiFactory.SetLayout(_playgroundSpeedInput.gameObject, minWidth: 54f, prefWidth: 60f, flexWidth: 0f);
            _playgroundSpeedInput.onEndEdit.AddListener(OnPlaygroundSpeedEdited);

            var scalingRow = DemoUiFactory.CreateRect("Scaling Row", controls.transform);
            DemoUiFactory.AddHorizontalLayout(scalingRow, spacing: 6);
            _playgroundScalingBtn = DemoUiFactory.CreateButton(scalingRow.transform, "Scaling: OFF",
                () => TrySetEffectScaling(!_currentUseDynamicScaling, _currentReferenceFontSize, log: true),
                DemoTheme.CardAlt, minWidth: 96f, height: 26f, fontSize: 11f);
            _playgroundScalingLabel = _playgroundScalingBtn.GetComponentInChildren<TMP_Text>();

            var refCaption = DemoUiFactory.CreateText("Ref Caption", scalingRow.transform, "Ref:",
                11f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineRight, false, false);
            DemoUiFactory.SetLayout(refCaption.gameObject, minWidth: 32f, prefWidth: 32f, flexWidth: 0f);
            _playgroundRefSizeInput = DemoUiFactory.CreateInputField("Ref Size Input", scalingRow.transform,
                FormatNumber(_currentReferenceFontSize), "40", prefHeight: 26f, fontSize: 11.5f);
            DemoUiFactory.SetLayout(_playgroundRefSizeInput.gameObject, minWidth: 54f, prefWidth: 60f, flexWidth: 0f);
            _playgroundRefSizeInput.onEndEdit.AddListener(OnPlaygroundRefSizeEdited);

            var sizeCaption = DemoUiFactory.CreateText("Size Caption", scalingRow.transform, "Size:",
                11f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineRight, false, false);
            DemoUiFactory.SetLayout(sizeCaption.gameObject, minWidth: 38f, prefWidth: 38f, flexWidth: 0f);
            _playgroundFontSizeButtons.Clear();
            foreach (float size in PlaygroundFontSizes)
            {
                float captured = size;
                var btn = DemoUiFactory.CreateButton(scalingRow.transform, $"{captured:0}",
                    () => SetPlaygroundFontSize(captured),
                    DemoTheme.CardAlt, minWidth: 36f, height: 26f, fontSize: 11f);
                _playgroundFontSizeButtons.Add((captured, btn));
            }

            _playgroundInput = DemoUiFactory.CreateInputField("Markup Editor", page.Content, _host.combo,
                "Type markup here...", multiline: true, readOnly: false, fontSize: 12.5f, prefHeight: 82f);

            var stage = DemoUiFactory.CreatePanel("Stage", page.Content, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 12, spacing: 4);
            var (uguiPipe, uguiTmp, uguiVars) = DemoUiFactory.CreatePipelineHost("UGUI Host", stage.transform, true, true, _host.playerName, 22f, 64f);
            var (compPipe, compTmp, compVars) = DemoUiFactory.CreatePipelineHost("Component Host", stage.transform, false, true, _host.playerName, 22f, 64f);
            _playgroundUgui = (TextPipelineUGUI)uguiPipe;
            _playgroundComponent = (TextPipeline)compPipe;
            _playgroundUguiVars = uguiVars;
            _playgroundCompVars = compVars;
            compTmp.gameObject.SetActive(false);
            UpdatePlaygroundFontSizeVisuals();

            _diagnostics = new DemoDiagnosticsPanel(page.Content);
        }

        private void BuildTraceDrawer(Transform parent)
        {
            var drawer = DemoUiFactory.CreatePanel("Trace Drawer", parent, DemoTheme.Surface);
            DemoUiFactory.SetLayout(drawer.gameObject, minWidth: DemoTheme.TraceDrawerWidth, prefWidth: DemoTheme.TraceDrawerWidth, flexWidth: 0f, flexHeight: 1f);
            DemoUiFactory.AddVerticalLayout(drawer.gameObject, padding: 10, spacing: 6);

            var header = DemoUiFactory.CreateRect("Header", drawer.transform);
            DemoUiFactory.AddHorizontalLayout(header, spacing: 6);
            var title = DemoUiFactory.CreateText("Title", header.transform, "EXECUTION TRACE", 11f, DemoTheme.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);
            DemoUiFactory.SetLayout(title.gameObject, flexWidth: 1f);
            _traceCountText = DemoUiFactory.CreateText("Count", header.transform, "0 lines", 10.5f, DemoTheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight, false, false);

            var (scroll, content) = DemoUiFactory.CreateScrollView("Trace Scroll", drawer.transform, contentPadding: 6, contentSpacing: 2, bgColor: DemoTheme.InputBg);
            DemoUiFactory.SetLayout(scroll.gameObject, flexHeight: 1f);
            _traceScroll = scroll;
            _traceText = DemoUiFactory.CreateText("Trace Text", content, "Waiting for pipeline events...", 10.5f, DemoTheme.TraceText, FontStyles.Normal, TextAlignmentOptions.TopLeft, false, true);
        }

        private void SelectTab(DemoTab tab)
        {
            CancelScopeReplay();
            _activeTab = tab;
            _headerTitle.text = DemoCatalog.GetTitle(tab);
            _headerSubtitle.text = DemoCatalog.GetSubtitle(tab);

            foreach (var pair in _pages)
                pair.Value.Root.SetActive(pair.Key == tab);
            foreach (var pair in _navButtons)
            {
                bool active = pair.Key == tab;
                pair.Value.targetGraphic.color = active ? DemoTheme.AccentSoft : DemoTheme.CardAlt;
                _navIndicators[pair.Key].enabled = active;
            }

            if (_tabActivationRoutine != null) _host.StopCoroutine(_tabActivationRoutine);
            _tabActivationRoutine = _host.StartCoroutine(ActivateTabNextFrame(tab));
        }

        private IEnumerator ActivateTabNextFrame(DemoTab tab)
        {
            yield return null;
            _tabActivationRoutine = null;
            if (tab == DemoTab.Playground) ApplyPlayground();
            else ReplayActiveTab();
        }

        private void ReplayActiveTab()
        {
            DemoTrace.Clear();
            if (_activeTab == DemoTab.ScopeAndProbe) DemoLifetimeTracker.Clear();
            if (_activeTab == DemoTab.Playground) { ApplyPlayground(); return; }
            if (!_pages.TryGetValue(_activeTab, out var page)) return;
            foreach (var card in page.Cards) card.Replay(_host.playerName);
            page.HasActivatedOnce = true;
        }

        private void RefreshActiveTab()
        {
            DemoTrace.Clear();
            if (_activeTab == DemoTab.Playground) { RefreshPlayground(); return; }
            if (!_pages.TryGetValue(_activeTab, out var page)) return;
            foreach (var card in page.Cards) card.Refresh();
        }

        private void StartScopeReplay()
        {
            if (_pageBuilder.ProbeScopeCard == null || _scopeReplayRoutine != null) return;
            _scopeReplayRoutine = _host.StartCoroutine(ReplayScopeRoutine());
        }

        private IEnumerator ReplayScopeRoutine()
        {
            DemoTrace.Clear();
            var behaviour = (Behaviour)_pageBuilder.ProbeScopeCard.Pipeline;
            behaviour.enabled = false;
            DemoLifetimeTracker.MarkAllStopped();
            DemoTrace.Record("Disable & Replay: host disabled (1.0s)", DemoTraceCategory.Lifetime);
            yield return new WaitForSecondsRealtime(1.0f);
            DemoTrace.Record("Disable & Replay: re-enabling and rebuilding", DemoTraceCategory.Lifetime);
            behaviour.enabled = true;
            _pageBuilder.ProbeScopeCard.Replay(_host.playerName);
            _scopeReplayRoutine = null;
        }

        private void CancelScopeReplay()
        {
            if (_scopeReplayRoutine == null) return;
            _host.StopCoroutine(_scopeReplayRoutine);
            _scopeReplayRoutine = null;
            if (_pageBuilder.ProbeScopeCard?.Pipeline is Behaviour b) b.enabled = true;
        }

        private ITextPipeline ActivePlaygroundPipeline() => _useUGUI ? (ITextPipeline)_playgroundUgui : _playgroundComponent;

        private void LoadIntoPlayground(string markup, bool usePreprocess, bool useUGUI)
        {
            _playgroundInput.text = markup ?? string.Empty;
            _playgroundPlayerInput.text = _host.playerName ?? "Ada";
            _usePreprocess = usePreprocess;
            _useUGUI = useUGUI;
            UpdatePlaygroundToggles();
            if (_activeTab != DemoTab.Playground) SelectTab(DemoTab.Playground);
            else ApplyPlayground();
        }

        private void SetHost(bool useUGUI) { _useUGUI = useUGUI; UpdatePlaygroundToggles(); ApplyPlayground(); }
        private void TogglePreprocess() { _usePreprocess = !_usePreprocess; UpdatePlaygroundToggles(); ApplyPlayground(); }

        private void UpdatePlaygroundToggles()
        {
            _hostUguiBtn.targetGraphic.color = _useUGUI ? DemoTheme.ButtonActive : DemoTheme.CardAlt;
            _hostCompBtn.targetGraphic.color = !_useUGUI ? DemoTheme.ButtonActive : DemoTheme.CardAlt;
            _preprocessLabel.text = _usePreprocess ? "Preprocess: ON" : "Preprocess: OFF";
            _preprocessBtn.targetGraphic.color = _usePreprocess ? DemoTheme.BadgeSync : DemoTheme.CardAlt;
        }

        private void SwitchPlaygroundExit()
        {
            _exitToggleB = !_exitToggleB;
            _playgroundInput.text = _exitToggleB ? _host.exitMessageB : _host.exitMessageA;
            _usePreprocess = false;
            UpdatePlaygroundToggles();
            ApplyPlayground();
        }

        private void ApplyPlayground()
        {
            if (_playgroundInput == null) return;
            DemoTrace.Clear();
            var raw = _playgroundInput.text ?? string.Empty;
            var player = _playgroundPlayerInput != null ? _playgroundPlayerInput.text : _host.playerName;
            _host.playerName = player;

            var active = ActivePlaygroundPipeline();
            var inactive = _useUGUI ? _playgroundComponent.textMesh.gameObject : _playgroundUgui.gameObject;
            inactive.SetActive(false);
            active.textMesh.gameObject.SetActive(true);
            (_useUGUI ? _playgroundUguiVars : _playgroundCompVars).playerName = player;

            string error = null;
            try { active.SetOriginalText(raw, withPreProcessing: _usePreprocess, withPostProcessing: true); }
            catch (Exception ex) { error = ex.Message; DemoTrace.Record("Playground error: " + ex.Message, DemoTraceCategory.Diagnostic); }
            _diagnostics.Inspect(raw, PreviewPreprocess(raw, player), active.textMesh, error);
        }

        private void RefreshPlayground()
        {
            var active = ActivePlaygroundPipeline();
            if (active == null) return;
            DemoTrace.Clear();
            string error = null;
            try { active.Refresh(); }
            catch (Exception ex) { error = ex.Message; DemoTrace.Record("Refresh error: " + ex.Message, DemoTraceCategory.Diagnostic); }
            var raw = _playgroundInput.text ?? string.Empty;
            _diagnostics.Inspect(raw, PreviewPreprocess(raw, _host.playerName), active.textMesh, error);
        }

        private string PreviewPreprocess(string raw, string player)
            => _usePreprocess ? DemoMarkupSource.Expand(DemoVariablesSource.Apply(raw, player)) : (raw ?? string.Empty);

        private void OnPlaygroundSpeedEdited(string text)
        {
            var trimmed = (text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                UpdateSpeedVisuals();
                return;
            }

            if (trimmed.EndsWith("x", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();

            if (!float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                DemoTrace.Record($"Invalid PlaybackSpeed input: \"{text}\"", DemoTraceCategory.Diagnostic);
                UpdateSpeedVisuals();
                return;
            }

            if (parsed == _currentSpeed)
            {
                UpdateSpeedVisuals();
                return;
            }

            TrySetPlaybackSpeed(parsed, log: true);
        }

        private bool TrySetPlaybackSpeed(float speed, bool log)
        {
            try
            {
                if (_playgroundUgui != null)
                    _playgroundUgui.PlaybackSpeed = speed;
                else if (speed < 0f || float.IsNaN(speed) || float.IsInfinity(speed))
                    throw new ArgumentOutOfRangeException(nameof(speed), speed, "Playback speed must be finite and non-negative.");
            }
            catch (ArgumentOutOfRangeException ex)
            {
                DemoTrace.Record($"PlaybackSpeed rejected ({speed}): {ex.Message}", DemoTraceCategory.Diagnostic);
                _host.playbackSpeed = _currentSpeed;
                _lastObservedInspectorSpeed = _currentSpeed;
                UpdateSpeedVisuals();
                return false;
            }

            _currentSpeed = speed == 0f ? 0f : speed;
            _host.playbackSpeed = _currentSpeed;
            _lastObservedInspectorSpeed = _currentSpeed;

            if (_playgroundComponent != null) _playgroundComponent.PlaybackSpeed = _currentSpeed;
            foreach (var page in _pages.Values)
                foreach (var card in page.Cards)
                    card.SetPlaybackSpeed(_currentSpeed);

            UpdateSpeedVisuals();
            if (log)
                DemoTrace.Record(
                    $"PlaybackSpeed -> {FormatSpeed(_currentSpeed)}" + (_currentSpeed == 0f ? " (paused)" : string.Empty),
                    DemoTraceCategory.System);
            return true;
        }

        private void UpdateSpeedVisuals()
        {
            if (_speedLabel != null)
            {
                _speedLabel.text = "Speed " + FormatSpeed(_currentSpeed);
                _speedLabel.color = _currentSpeed == 0f ? DemoTheme.BadgeWarn : DemoTheme.TextSecondary;
            }

            foreach (var (preset, button) in _speedButtons)
            {
                bool active = Mathf.Approximately(preset, _currentSpeed);
                button.targetGraphic.color = !active
                    ? DemoTheme.CardAlt
                    : (preset == 0f ? DemoTheme.BadgeWarn : DemoTheme.ButtonActive);
            }

            if (_playgroundSpeedInput != null)
                _playgroundSpeedInput.SetTextWithoutNotify(FormatSpeedNumber(_currentSpeed));
        }

        private static string FormatSpeedNumber(float speed)
            => FormatNumber(speed == 0f ? 0f : speed);

        private static string FormatNumber(float value)
            => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string FormatSpeed(float speed)
            => FormatSpeedNumber(speed) + "x";

        private void OnPlaygroundRefSizeEdited(string text)
        {
            var trimmed = (text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                UpdateScalingVisuals();
                return;
            }

            if (!float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                DemoTrace.Record($"Invalid ReferenceFontSize input: \"{text}\"", DemoTraceCategory.Diagnostic);
                UpdateScalingVisuals();
                return;
            }

            if (parsed == _currentReferenceFontSize)
            {
                UpdateScalingVisuals();
                return;
            }

            TrySetEffectScaling(_currentUseDynamicScaling, parsed, log: true);
        }

        private bool TrySetEffectScaling(bool enabled, float referenceFontSize, bool log)
        {
            try
            {
                if (_playgroundUgui != null)
                    _playgroundUgui.ReferenceFontSize = referenceFontSize;
                else if (!(referenceFontSize > 0f) || float.IsInfinity(referenceFontSize))
                    throw new ArgumentOutOfRangeException(nameof(referenceFontSize), referenceFontSize,
                        "Reference font size must be finite and positive.");
            }
            catch (ArgumentOutOfRangeException ex)
            {
                DemoTrace.Record($"ReferenceFontSize rejected ({referenceFontSize}): {ex.Message}", DemoTraceCategory.Diagnostic);
                _host.useDynamicScaling = _currentUseDynamicScaling;
                _host.referenceFontSize = _currentReferenceFontSize;
                _lastObservedInspectorScaling = _currentUseDynamicScaling;
                _lastObservedInspectorRefSize = _currentReferenceFontSize;
                UpdateScalingVisuals();
                return false;
            }

            _currentUseDynamicScaling = enabled;
            _currentReferenceFontSize = referenceFontSize;
            _host.useDynamicScaling = enabled;
            _host.referenceFontSize = referenceFontSize;
            _lastObservedInspectorScaling = enabled;
            _lastObservedInspectorRefSize = referenceFontSize;

            if (_playgroundUgui != null) _playgroundUgui.UseDynamicScaling = enabled;
            if (_playgroundComponent != null)
            {
                _playgroundComponent.UseDynamicScaling = enabled;
                _playgroundComponent.ReferenceFontSize = referenceFontSize;
            }
            foreach (var page in _pages.Values)
                foreach (var card in page.Cards)
                    card.SetEffectScaling(enabled, referenceFontSize);

            UpdateScalingVisuals();
            if (log)
                DemoTrace.Record(
                    $"EffectScaling -> {(enabled ? "ON" : "OFF")} (ref {FormatNumber(referenceFontSize)})",
                    DemoTraceCategory.System);
            return true;
        }

        private void UpdateScalingVisuals()
        {
            _pageBuilder.UpdateScalingVisuals(_currentUseDynamicScaling, _currentReferenceFontSize);

            if (_playgroundScalingBtn != null)
                _playgroundScalingBtn.targetGraphic.color = _currentUseDynamicScaling
                    ? DemoTheme.ButtonActive
                    : DemoTheme.CardAlt;
            if (_playgroundScalingLabel != null)
                _playgroundScalingLabel.text = _currentUseDynamicScaling ? "Scaling: ON" : "Scaling: OFF";

            if (_playgroundRefSizeInput != null)
                _playgroundRefSizeInput.SetTextWithoutNotify(FormatNumber(_currentReferenceFontSize));
        }

        private void SetPlaygroundFontSize(float fontSize)
        {
            _playgroundFontSize = fontSize;
            if (_playgroundUgui != null) _playgroundUgui.fontSize = fontSize;
            if (_playgroundComponent != null && _playgroundComponent.textMesh != null)
                _playgroundComponent.textMesh.fontSize = fontSize;
            UpdatePlaygroundFontSizeVisuals();
            RefreshPlayground();
            DemoTrace.Record($"Playground fontSize -> {FormatNumber(fontSize)}", DemoTraceCategory.System);
        }

        private void UpdatePlaygroundFontSizeVisuals()
        {
            foreach (var (size, button) in _playgroundFontSizeButtons)
                button.targetGraphic.color = Mathf.Approximately(size, _playgroundFontSize)
                    ? DemoTheme.ButtonActive
                    : DemoTheme.CardAlt;
        }

        private void ToggleConsole()
        {
            DemoTrace.LogToConsole = !DemoTrace.LogToConsole;
            _host.logTraceToConsole = DemoTrace.LogToConsole;
            UpdateConsoleVisual();
        }

        private void UpdateConsoleVisual()
        {
            _consoleToggleLabel.text = DemoTrace.LogToConsole ? "Console: ON" : "Console: OFF";
            _consoleToggleBtn.targetGraphic.color = DemoTrace.LogToConsole ? DemoTheme.BadgeSync : DemoTheme.CardAlt;
        }

        private void OnTraceChanged() => _traceDirty = true;

        private void FlushTrace()
        {
            if (_traceText == null) return;
            var content = DemoTrace.Text;
            _traceText.text = string.IsNullOrEmpty(content) ? "Waiting for pipeline events..." : content;
            _traceCountText.text = $"{DemoTrace.LineCount} lines";
            if (_traceScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_traceScroll.content);
                _traceScroll.verticalNormalizedPosition = 0f;
            }
        }
    }
}
