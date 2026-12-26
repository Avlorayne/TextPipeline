using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TextPipeline.Samples
{
    /// <summary>
    /// 负责构建与驱动整个 Effects Demo 界面外壳：
    /// 顶部操作栏、左侧分组导航、中间 Showcase / Playground 视图与右侧 Execution Trace 抽屉。
    /// </summary>
    internal sealed class DemoShellView
    {
        private readonly EffectsDemoBootstrap _host;
        private readonly MonoBehaviour _runner;

        private readonly Dictionary<DemoTab, TabPage> _pages = new();
        private readonly Dictionary<DemoTab, Button> _navButtons = new();
        private readonly Dictionary<DemoTab, Image> _navIndicators = new();

        private Canvas _canvas;
        private TMP_Text _headerTitle;
        private TMP_Text _headerSubtitle;
        private Button _consoleToggleButton;
        private TMP_Text _consoleToggleLabel;

        private TMP_Text _traceText;
        private TMP_Text _traceCountText;
        private ScrollRect _traceScroll;
        private bool _traceDirty;

        private TMP_Text _lifetimeSummaryText;
        private int _lastLifetimeVersion = -1;
        private Coroutine _scopeReplayRoutine;
        private Coroutine _tabActivationRoutine;

        private readonly List<TMP_Text> _preprocessStep1Texts = new();
        private readonly List<TMP_Text> _preprocessStep2Texts = new();
        private readonly List<DemoVariablesSource> _preprocessVariables = new();
        private TMP_InputField _preprocessPlayerInput;

        private PipelineCardHandle _lifetimeCard;
        private DemoTab _activeTab = DemoTab.Overview;

        // Playground 控件
        private TMP_InputField _playgroundInput;
        private TMP_InputField _playgroundPlayerInput;
        private TextPipelineUGUI _playgroundUgui;
        private TextPipeline _playgroundComponentPipeline;
        private DemoVariablesSource _playgroundUguiVars;
        private DemoVariablesSource _playgroundCompVars;
        private Button _hostUguiBtn;
        private Button _hostCompBtn;
        private Button _preprocessToggleBtn;
        private TMP_Text _preprocessToggleLabel;
        private DemoDiagnosticsPanel _diagnostics;
        private bool _playgroundUseUGUI = true;
        private bool _playgroundUsePreprocess;
        private PlaygroundPreset[] _presets;

        private sealed class PipelineCardHandle
        {
            public ITextPipeline Pipeline;
            public TMP_Text Text;
            public DemoVariablesSource Variables;
            public TMP_InputField SnippetField;
            public Func<string> MarkupProvider;
            public bool UseUGUI;
            public Action AfterReplay;

            public void Replay(string playerName)
            {
                if (Pipeline == null) return;
                if (Variables != null) Variables.playerName = playerName;
                var authored = MarkupProvider != null ? MarkupProvider() : string.Empty;
                if (SnippetField != null && SnippetField.text != authored)
                    SnippetField.text = authored;
                if (UseUGUI && Text != null)
                    Text.text = authored;
                else
                    Pipeline.SetOriginalTextSimply(authored);
                AfterReplay?.Invoke();
            }

            public void Refresh()
            {
                Pipeline?.Refresh();
                AfterReplay?.Invoke();
            }
        }

        private sealed class TabPage
        {
            public GameObject Root;
            public RectTransform Content;
            public readonly List<PipelineCardHandle> Cards = new();
            public bool HasActivatedOnce;
        }

        public DemoShellView(EffectsDemoBootstrap host)
        {
            _host = host;
            _runner = host;
            _presets = DemoCatalog.BuildPresets(host);
        }

        public IEnumerator BuildAsync(DemoTab initialTab)
        {
            DemoTrace.Clear();
            DemoLifetimeTracker.Clear();
            DemoTrace.LogToConsole = _host.logTraceToConsole;
            DemoTrace.Changed += OnTraceChanged;

            BuildCanvas();
            // 等待一帧让 Overlay Canvas 完成初始尺寸计算，避免 TMP 首帧在 0 宽度下排版。
            yield return null;

            BuildRootLayout();
            UpdateConsoleToggleVisual();
            SelectTab(initialTab);
            FlushTrace();
        }

        public void Dispose()
        {
            DemoTrace.Changed -= OnTraceChanged;
            CancelScopeReplay();
        }

        public void Tick()
        {
            if (_traceDirty)
            {
                _traceDirty = false;
                FlushTrace();
            }

            if (_lifetimeSummaryText != null && _lastLifetimeVersion != DemoLifetimeTracker.Version)
            {
                _lastLifetimeVersion = DemoLifetimeTracker.Version;
                _lifetimeSummaryText.text = DemoLifetimeTracker.BuildSummary();
            }
        }

        private void BuildCanvas()
        {
            var canvasGo = new GameObject("Effects Demo Canvas", typeof(RectTransform),
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var bg = DemoUiFactory.CreatePanel("Background", canvasGo.transform, DemoTheme.Background);
            DemoUiFactory.Stretch(bg.rectTransform);
        }

        private void BuildRootLayout()
        {
            var root = DemoUiFactory.CreateRect("Shell", _canvas.transform);
            DemoUiFactory.Stretch(root.GetComponent<RectTransform>());
            DemoUiFactory.AddVerticalLayout(root, padding: (int)DemoTheme.OuterPadding, spacing: DemoTheme.Gap);

            BuildHeader(root.transform);

            var body = DemoUiFactory.CreateRect("Body", root.transform);
            DemoUiFactory.AddHorizontalLayout(body, padding: 0, spacing: DemoTheme.Gap);
            DemoUiFactory.SetLayout(body, flexHeight: 1f, flexWidth: 1f);

            BuildSidebar(body.transform);
            BuildCenterHost(body.transform);
            BuildTraceDrawer(body.transform);
        }

        private void BuildHeader(Transform parent)
        {
            var bar = DemoUiFactory.CreatePanel("Header Bar", parent, DemoTheme.Surface);
            DemoUiFactory.AddHorizontalLayout(bar.gameObject, padding: 12, spacing: 10, alignment: TextAnchor.MiddleLeft);
            DemoUiFactory.SetLayout(bar.gameObject, minHeight: DemoTheme.HeaderHeight, prefHeight: DemoTheme.HeaderHeight,
                flexHeight: 0f);

            var titleGroup = DemoUiFactory.CreateRect("Title Group", bar.transform);
            DemoUiFactory.AddVerticalLayout(titleGroup, padding: 0, spacing: 2, alignment: TextAnchor.MiddleLeft);
            DemoUiFactory.SetLayout(titleGroup, flexWidth: 1f);

            _headerTitle = DemoUiFactory.CreateText("Title", titleGroup.transform,
                "TEXT PIPELINE  /  EFFECTS DEMO", 18f, DemoTheme.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            _headerSubtitle = DemoUiFactory.CreateText("Subtitle", titleGroup.transform,
                "", 12f, DemoTheme.TextSecondary, FontStyles.Normal,
                TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);

            DemoUiFactory.CreateButton(bar.transform, "Replay Tab", ReplayCurrentTab,
                DemoTheme.ButtonActive, minWidth: 96f, height: 32f);
            DemoUiFactory.CreateButton(bar.transform, "Refresh", RefreshCurrentTab,
                DemoTheme.ButtonBg, minWidth: 80f, height: 32f);

            _consoleToggleButton = DemoUiFactory.CreateButton(bar.transform, "Console: OFF", ToggleConsoleLog,
                DemoTheme.CardAlt, minWidth: 104f, height: 32f);
            _consoleToggleLabel = _consoleToggleButton.GetComponentInChildren<TMP_Text>();

            DemoUiFactory.CreateButton(bar.transform, "Clear Trace", () => DemoTrace.Clear(),
                DemoTheme.CardAlt, minWidth: 92f, height: 32f);
        }

        private void BuildSidebar(Transform parent)
        {
            var sidebar = DemoUiFactory.CreatePanel("Sidebar", parent, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(sidebar.gameObject, padding: 10, spacing: 6);
            DemoUiFactory.SetLayout(sidebar.gameObject, minWidth: DemoTheme.SidebarWidth, prefWidth: DemoTheme.SidebarWidth,
                flexWidth: 0f, flexHeight: 1f);

            DemoUiFactory.CreateText("Nav Label", sidebar.transform, "SECTIONS", 11f, DemoTheme.TextMuted,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);

            foreach (var entry in DemoCatalog.Tabs)
            {
                var tab = entry.tab;
                var row = DemoUiFactory.CreatePanel(entry.title + " Nav", sidebar.transform, DemoTheme.Card);
                DemoUiFactory.AddHorizontalLayout(row.gameObject, padding: 0, spacing: 6, alignment: TextAnchor.MiddleLeft);
                DemoUiFactory.SetLayout(row.gameObject, minHeight: 36f, prefHeight: 36f);

                var indicator = DemoUiFactory.CreatePanel("Indicator", row.transform, Color.clear);
                DemoUiFactory.SetLayout(indicator.gameObject, minWidth: 4f, prefWidth: 4f, minHeight: 36f, prefHeight: 36f);

                var label = DemoUiFactory.CreateText("Label", row.transform, entry.title, 13f, DemoTheme.TextPrimary,
                    FontStyles.Normal, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
                DemoUiFactory.SetLayout(label.gameObject, flexWidth: 1f);

                var btn = row.gameObject.AddComponent<Button>();
                btn.targetGraphic = row;
                btn.onClick.AddListener(() => SelectTab(tab));

                _navButtons[tab] = btn;
                _navIndicators[tab] = indicator;
            }

            var spacer = DemoUiFactory.CreateRect("Spacer", sidebar.transform);
            DemoUiFactory.SetLayout(spacer, flexHeight: 1f);

            var foot = DemoUiFactory.CreatePanel("Meta Box", sidebar.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(foot.gameObject, padding: 8, spacing: 3);
            DemoUiFactory.CreateText("Pkg", foot.transform, "com.dotline.textpipeline", 11f,
                DemoTheme.Accent, FontStyles.Bold, TextAlignmentOptions.TopLeft, richText: false, wordWrap: false);
            DemoUiFactory.CreateText("Info", foot.transform, "v1.1.1  |  9 Demo Sinks\n2 Preprocessing Sources\nLiberationSans SDF",
                10.5f, DemoTheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft, richText: false, wordWrap: true);
        }

        private void BuildCenterHost(Transform parent)
        {
            var center = DemoUiFactory.CreateRect("Center Host", parent);
            DemoUiFactory.SetLayout(center, minWidth: 0f, prefWidth: 0f, flexWidth: 1f, flexHeight: 1f);

            _pages[DemoTab.Overview] = BuildOverviewPage(center.transform);
            _pages[DemoTab.VisualEffects] = BuildVisualEffectsPage(center.transform);
            _pages[DemoTab.ScopeAndNesting] = BuildScopePage(center.transform);
            _pages[DemoTab.Scheduling] = BuildSchedulingPage(center.transform);
            _pages[DemoTab.Preprocessing] = BuildPreprocessingPage(center.transform);
            _pages[DemoTab.ComboDialogue] = BuildComboPage(center.transform);
            _pages[DemoTab.Playground] = BuildPlaygroundPage(center.transform);

            foreach (var page in _pages.Values)
                page.Root.SetActive(false);
        }

        private void BuildTraceDrawer(Transform parent)
        {
            var drawer = DemoUiFactory.CreatePanel("Trace Drawer", parent, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(drawer.gameObject, padding: 10, spacing: 6);
            DemoUiFactory.SetLayout(drawer.gameObject, minWidth: DemoTheme.TraceDrawerWidth,
                prefWidth: DemoTheme.TraceDrawerWidth, flexWidth: 0f, flexHeight: 1f);

            var header = DemoUiFactory.CreateRect("Header", drawer.transform);
            DemoUiFactory.AddHorizontalLayout(header, spacing: 6, alignment: TextAnchor.MiddleLeft);
            var title = DemoUiFactory.CreateText("Title", header.transform, "EXECUTION TRACE", 11.5f,
                DemoTheme.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            DemoUiFactory.SetLayout(title.gameObject, flexWidth: 1f);
            _traceCountText = DemoUiFactory.CreateText("Count", header.transform, "0 lines", 11f,
                DemoTheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight, richText: false, wordWrap: false);

            var (scroll, content) = DemoUiFactory.CreateScrollView("Trace Scroll", drawer.transform,
                contentPadding: 6, contentSpacing: 4, bgColor: DemoTheme.InputBg);
            DemoUiFactory.SetLayout(scroll.gameObject, flexHeight: 1f, flexWidth: 1f);
            _traceScroll = scroll;

            _traceText = DemoUiFactory.CreateText("Trace Text", content, "Waiting for pipeline events...",
                11.5f, DemoTheme.TraceText, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                richText: false, wordWrap: true);
        }

        private TabPage CreateScrollPage(string name, Transform parent)
        {
            var (scroll, content) = DemoUiFactory.CreateScrollView(name, parent,
                contentPadding: 2, contentSpacing: 12, bgColor: Color.clear);
            DemoUiFactory.Stretch(scroll.GetComponent<RectTransform>());
            return new TabPage { Root = scroll.gameObject, Content = content };
        }

        private TabPage BuildOverviewPage(Transform parent)
        {
            var page = CreateScrollPage("Overview Page", parent);

            var hero = DemoUiFactory.CreatePanel("Hero Card", page.Content, DemoTheme.CardAlt);
            DemoUiFactory.AddVerticalLayout(hero.gameObject, padding: 14, spacing: 8);
            DemoUiFactory.CreateText("Hero Title", hero.transform,
                "Markup-driven TextMeshPro Post-Processing", 18f, DemoTheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.TopLeft, richText: false);
            DemoUiFactory.CreateText("Hero Copy", hero.transform,
                "Switch tabs on the left to inspect visual effects, instance lifetimes, serial vs parallel scheduling, " +
                "preprocessing order, and multi-sink composition. Inactive tabs disable their pipelines automatically " +
                "so Execution Trace stays focused on what you are viewing.",
                12.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.TopLeft);

            var quickRow = DemoUiFactory.CreateRect("Quick Buttons", hero.transform);
            DemoUiFactory.AddHorizontalLayout(quickRow, spacing: 8);
            DemoUiFactory.CreateButton(quickRow.transform, "Open Playground", () => SelectTab(DemoTab.Playground),
                DemoTheme.ButtonActive, minWidth: 132f, height: 30f);
            DemoUiFactory.CreateButton(quickRow.transform, "Inspect Scopes", () => SelectTab(DemoTab.ScopeAndNesting),
                DemoTheme.ButtonBg, minWidth: 120f, height: 30f);
            DemoUiFactory.CreateButton(quickRow.transform, "See Combo Dialogue", () => SelectTab(DemoTab.ComboDialogue),
                DemoTheme.ButtonBg, minWidth: 142f, height: 30f);

            AddShowcaseCard(page, "QUICK PREVIEW  /  highlight (sync ITextSink)",
                "Instant single-pass vertex tinting + synchronous note() marker — zero coroutines allocated.",
                "SYNC", DemoTheme.BadgeSync, true, false, () => _host.highlight, fontSize: 22f, minHeight: 42f);

            AddShowcaseCard(page, "QUICK PREVIEW  /  wave (vertex animation)",
                "Try TextPipelineUGUI with continuous vertex sine wave animation.",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _host.wave, fontSize: 23f, minHeight: 44f);

            AddShowcaseCard(page, "QUICK PREVIEW  /  nested shake",
                "Same-tag nesting overrides intensity inside HARD SHAKE and restores 0.5 outside.",
                "TextPipeline", DemoTheme.BadgePipeline, false, false, () => _host.shake, fontSize: 23f, minHeight: 44f);

            return page;
        }

        private TabPage BuildVisualEffectsPage(Transform parent)
        {
            var page = CreateScrollPage("Visual Effects Page", parent);

            AddShowcaseCard(page, "TYPER  /  maxVisibleCharacters + pause(seconds)",
                "Sequential character reveal with a coroutine single-marker pause in the middle.",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _host.typer);

            AddShowcaseCard(page, "WAVE  /  vertex sine animation",
                "Snapshots baseline vertices once and restores only this sink's own segments per frame.",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _host.wave);

            AddShowcaseCard(page, "SHAKE  /  same-tag nesting & TMP rich text",
                "Outer intensity=0.5, inner HARD SHAKE intensity=14 with TMP <color> and <b> preserved.",
                "TextPipeline", DemoTheme.BadgePipeline, false, false, () => _host.shake);

            AddShowcaseCard(page, "RAINBOW  /  HSV color wave",
                "Cycles RGB hue across visible characters while preserving alpha and non-rainbow segments.",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _host.rainbow);

            AddShowcaseCard(page, "HIGHLIGHT  /  sync ITextSink + void marker",
                "No coroutine required. Demonstrates named/hex colors and a synchronous note() marker in trace.",
                "SYNC", DemoTheme.BadgeSync, true, false, () => _host.highlight);

            return page;
        }

        private TabPage BuildScopePage(Transform parent)
        {
            var page = CreateScrollPage("Scope Page", parent);

            var card = DemoUiFactory.CreateCard("Lifetime Card", page.Content,
                "LIFETIME  /  scope = 0 vs scope = 1",
                "Click Replay Scope to disable this pipeline for 1.2s and rebuild. scope 0 keeps its instance id and cumulative age; scope 1 creates a new instance and resets age to 0.",
                "TextPipeline", DemoTheme.BadgePipeline, out var actions);

            DemoUiFactory.CreateButton(actions.transform, "Replay Scope (1.2s)", ReplayScope,
                DemoTheme.ButtonActive, minWidth: 146f, height: 26f, fontSize: 12f);
            DemoUiFactory.CreateButton(actions.transform, "Try", () => LoadIntoPlayground(_host.lifetime, false, false),
                DemoTheme.CardAlt, minWidth: 46f, height: 26f, fontSize: 12f);

            var stage = DemoUiFactory.CreatePanel("Stage", card.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 12, spacing: 6);
            var (pipeline, text, vars) = DemoUiFactory.CreatePipelineHost("Lifetime Text", stage.transform,
                false, false, _host.playerName, fontSize: 26f, minHeight: 42f);
            _lifetimeCard = new PipelineCardHandle
            {
                Pipeline = pipeline,
                Text = text,
                Variables = vars,
                MarkupProvider = () => _host.lifetime,
                UseUGUI = false
            };
            page.Cards.Add(_lifetimeCard);

            var statusBox = DemoUiFactory.CreatePanel("Live Status", stage.transform, DemoTheme.InputBg);
            DemoUiFactory.AddVerticalLayout(statusBox.gameObject, padding: 8, spacing: 2);
            _lifetimeSummaryText = DemoUiFactory.CreateText("Summary", statusBox.transform,
                DemoLifetimeTracker.BuildSummary(), 13f, DemoTheme.TextPrimary, FontStyles.Normal,
                TextAlignmentOptions.TopLeft, richText: true, wordWrap: true);

            var snippet = DemoUiFactory.CreateInputField("Markup Snippet", card.transform, _host.lifetime, "",
                multiline: true, readOnly: true, fontSize: 11.5f, prefHeight: 48f);
            _lifetimeCard.SnippetField = snippet;

            AddShowcaseCard(page, "AUDIT  /  4 data types, nesting, scope=1 & mark()",
                "Tests String, Float, Int, Boolean, same-tag nesting restore, enabled=false sibling, and parameterized/default mark().",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _host.audit, fontSize: 20f, minHeight: 54f);

            return page;
        }

        private TabPage BuildSchedulingPage(Transform parent)
        {
            var page = CreateScrollPage("Scheduling Page", parent);

            var topBar = DemoUiFactory.CreatePanel("Schedule Actions", page.Content, DemoTheme.CardAlt);
            DemoUiFactory.AddHorizontalLayout(topBar.gameObject, padding: 10, spacing: 10, alignment: TextAnchor.MiddleLeft);
            var note = DemoUiFactory.CreateText("Note", topBar.transform,
                "Compare Execution Trace timestamps: SERIAL finishes A before B begins; PARALLEL manually steps both IEnumerator MoveNext() loops together.",
                12.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            DemoUiFactory.SetLayout(note.gameObject, flexWidth: 1f);
            DemoUiFactory.CreateButton(topBar.transform, "Replay Both", ReplayCurrentTab,
                DemoTheme.ButtonActive, minWidth: 104f, height: 28f, fontSize: 12f);

            AddShowcaseCard(page, "SERIAL  /  yield return segment.DoEffect(...)",
                "Segment A completes all frames before Segment B starts revealing.",
                "TextPipeline", DemoTheme.BadgePipeline, false, false, () => _host.serial, fontSize: 26f, minHeight: 46f);

            AddShowcaseCard(page, "PARALLEL  /  manual MoveNext() interleaving",
                "Both segments start on the same tick and advance side by side; Disposes cleanly in finally.",
                "TextPipeline", DemoTheme.BadgePipeline, false, false, () => _host.parallel, fontSize: 26f, minHeight: 46f);

            return page;
        }

        private TabPage BuildPreprocessingPage(Transform parent)
        {
            var page = CreateScrollPage("Preprocessing Page", parent);

            var controlCard = DemoUiFactory.CreatePanel("Preprocess Controls", page.Content, DemoTheme.CardAlt);
            DemoUiFactory.AddHorizontalLayout(controlCard.gameObject, padding: 10, spacing: 8, alignment: TextAnchor.MiddleLeft);
            DemoUiFactory.CreateText("Label", controlCard.transform, "playerName:", 13f,
                DemoTheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            _preprocessPlayerInput = DemoUiFactory.CreateInputField("Player Input", controlCard.transform,
                _host.playerName, "Enter player name", prefHeight: 30f);
            _preprocessPlayerInput.onValueChanged.AddListener(value => _host.playerName = value);
            DemoUiFactory.CreateButton(controlCard.transform, "Apply & Replay", ReplayCurrentTab,
                DemoTheme.ButtonActive, minWidth: 122f, height: 30f, fontSize: 12f);

            AddPreprocessCard(page, "PREPROCESS  /  TextPipeline host (reverse attach order)", false);
            AddPreprocessCard(page, "PREPROCESS  /  TextPipelineUGUI host (reverse attach order)", true);

            return page;
        }

        private void AddPreprocessCard(TabPage page, string title, bool useUGUI)
        {
            var card = DemoUiFactory.CreateCard(title, page.Content, title,
                "DemoMarkupSource is attached before DemoVariablesSource, yet Source Sequence enforces Variables -> Markup -> Sinks.",
                useUGUI ? "UGUI" : "TextPipeline",
                useUGUI ? DemoTheme.BadgeUGUI : DemoTheme.BadgePipeline,
                out var actions);

            var stage = DemoUiFactory.CreatePanel("Stage", card.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 12, spacing: 6);
            var (pipeline, text, vars) = DemoUiFactory.CreatePipelineHost("Preprocess Text", stage.transform,
                useUGUI, true, _host.playerName, fontSize: 23f, minHeight: 42f);

            var step1 = DemoUiFactory.CreateText("Step 1", stage.transform, "Step 1 (Variables): -", 11.5f,
                DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.TopLeft, richText: false, wordWrap: true);
            var step2 = DemoUiFactory.CreateText("Step 2", stage.transform, "Step 2 (Markup): -", 11.5f,
                DemoTheme.TextMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft, richText: false, wordWrap: true);

            _preprocessStep1Texts.Add(step1);
            _preprocessStep2Texts.Add(step2);
            _preprocessVariables.Add(vars);

            var handle = new PipelineCardHandle
            {
                Pipeline = pipeline,
                Text = text,
                Variables = vars,
                MarkupProvider = () => _host.preprocessing,
                UseUGUI = useUGUI,
                AfterReplay = () => UpdatePreprocessPreview(step1, step2)
            };
            page.Cards.Add(handle);

            DemoUiFactory.CreateButton(actions.transform, "Replay", () => handle.Replay(_host.playerName),
                DemoTheme.ButtonBg, minWidth: 64f, height: 26f, fontSize: 12f);
            DemoUiFactory.CreateButton(actions.transform, "Try", () => LoadIntoPlayground(_host.preprocessing, true, useUGUI),
                DemoTheme.CardAlt, minWidth: 46f, height: 26f, fontSize: 12f);
        }

        private void UpdatePreprocessPreview(TMP_Text step1Text, TMP_Text step2Text)
        {
            var raw = _host.preprocessing ?? string.Empty;
            var afterVars = DemoVariablesSource.Apply(raw, _host.playerName);
            var afterMarkup = DemoMarkupSource.Expand(afterVars);

            step1Text.text = "Step 1 (Variables): " + afterVars;
            step2Text.text = "Step 2 (Markup):    " + afterMarkup;
        }

        private TabPage BuildComboPage(Transform parent)
        {
            var page = CreateScrollPage("Combo Page", parent);

            AddShowcaseCard(page, "COMBO DIALOGUE  /  5 sinks on one TextPipelineUGUI",
                "Stacks highlight (sync), typer (visibility + pause), wave (vertices), shake (vertices), and rainbow (colors32) " +
                "alongside TMP <b> tags. Because WaveSink and ShakeSink restore only their own segments, disjoint ranges coexist cleanly.",
                "COMBO", DemoTheme.BadgeSync, true, false, () => _host.combo, fontSize: 24f, minHeight: 74f);

            var tip = DemoUiFactory.CreatePanel("Overlap Note", page.Content, DemoTheme.CardAlt);
            DemoUiFactory.AddVerticalLayout(tip.gameObject, padding: 12, spacing: 6);
            DemoUiFactory.CreateText("Tip Title", tip.transform, "Single-Mesh Rule of Thumb", 13.5f,
                DemoTheme.WarnText, FontStyles.Bold, TextAlignmentOptions.TopLeft, richText: false);
            DemoUiFactory.CreateText("Tip Body", tip.transform,
                "1. Sync sinks (HighlightSink) run before coroutine sinks so RainbowSink snapshots tinted baseline colors.\n" +
                "2. Disjoint vertex sinks (wave vs shake on different words) coexist via per-segment baseline restore.\n" +
                "3. If two vertex sinks target the exact same characters, compose them explicitly or run them in one sink.",
                12f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.TopLeft, richText: false);

            return page;
        }

        private TabPage BuildPlaygroundPage(Transform parent)
        {
            var root = DemoUiFactory.CreateRect("Playground Page", parent);
            DemoUiFactory.Stretch(root.GetComponent<RectTransform>());
            DemoUiFactory.AddVerticalLayout(root, padding: 2, spacing: 10);

            // 预设栏
            var presetPanel = DemoUiFactory.CreatePanel("Preset Bar", root.transform, DemoTheme.CardAlt);
            DemoUiFactory.AddVerticalLayout(presetPanel.gameObject, padding: 8, spacing: 6);
            DemoUiFactory.SetLayout(presetPanel.gameObject, flexHeight: 0f);
            DemoUiFactory.CreateText("Preset Label", presetPanel.transform, "PRESETS", 11f,
                DemoTheme.TextMuted, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            var presetRow1 = DemoUiFactory.CreateRect("Preset Row 1", presetPanel.transform);
            DemoUiFactory.AddHorizontalLayout(presetRow1, spacing: 6);
            var presetRow2 = DemoUiFactory.CreateRect("Preset Row 2", presetPanel.transform);
            DemoUiFactory.AddHorizontalLayout(presetRow2, spacing: 6);

            for (var i = 0; i < _presets.Length; i++)
            {
                var preset = _presets[i];
                var row = i < 3 ? presetRow1.transform : presetRow2.transform;
                var btn = DemoUiFactory.CreateButton(row, preset.Name,
                    () => LoadIntoPlayground(preset.Markup, preset.UsePreprocessing, preset.PreferUGUI),
                    DemoTheme.ButtonBg, height: 26f, fontSize: 11.5f);
                DemoUiFactory.SetLayout(btn.gameObject, flexWidth: 1f);
            }

            // 编辑器卡片
            var editorCard = DemoUiFactory.CreatePanel("Editor Card", root.transform, DemoTheme.Card);
            DemoUiFactory.AddVerticalLayout(editorCard.gameObject, padding: 10, spacing: 8);
            DemoUiFactory.SetLayout(editorCard.gameObject, flexHeight: 0f);

            var toolbar = DemoUiFactory.CreateRect("Toolbar", editorCard.transform);
            DemoUiFactory.AddHorizontalLayout(toolbar, spacing: 6, alignment: TextAnchor.MiddleLeft);

            _hostUguiBtn = DemoUiFactory.CreateButton(toolbar.transform, "UGUI Host", () => SetPlaygroundHost(true),
                DemoTheme.ButtonActive, minWidth: 86f, height: 28f, fontSize: 12f);
            _hostCompBtn = DemoUiFactory.CreateButton(toolbar.transform, "TextPipeline", () => SetPlaygroundHost(false),
                DemoTheme.CardAlt, minWidth: 96f, height: 28f, fontSize: 12f);
            _preprocessToggleBtn = DemoUiFactory.CreateButton(toolbar.transform, "Preprocess: OFF", TogglePlaygroundPreprocess,
                DemoTheme.CardAlt, minWidth: 118f, height: 28f, fontSize: 12f);
            _preprocessToggleLabel = _preprocessToggleBtn.GetComponentInChildren<TMP_Text>();

            var spacer = DemoUiFactory.CreateRect("Spacer", toolbar.transform);
            DemoUiFactory.SetLayout(spacer, flexWidth: 1f);

            DemoUiFactory.CreateButton(toolbar.transform, "Refresh", RefreshPlayground,
                DemoTheme.ButtonBg, minWidth: 74f, height: 28f, fontSize: 12f);
            DemoUiFactory.CreateButton(toolbar.transform, "Apply", ApplyPlayground,
                DemoTheme.ButtonActive, minWidth: 74f, height: 28f, fontSize: 12f);

            var varRow = DemoUiFactory.CreateRect("Var Row", editorCard.transform);
            DemoUiFactory.AddHorizontalLayout(varRow, spacing: 8, alignment: TextAnchor.MiddleLeft);
            DemoUiFactory.CreateText("Var Label", varRow.transform, "playerName:", 12f,
                DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.MidlineLeft, richText: false, wordWrap: false);
            _playgroundPlayerInput = DemoUiFactory.CreateInputField("Playground Player", varRow.transform,
                _host.playerName, "Ada", fontSize: 12f, prefHeight: 28f);

            _playgroundInput = DemoUiFactory.CreateInputField("Markup Input", editorCard.transform,
                _host.combo, "Type Text Pipeline markup here...", multiline: true, readOnly: false,
                fontSize: 12.5f, prefHeight: 92f);

            // 预览舞台（双宿主互斥激活）
            var stage = DemoUiFactory.CreatePanel("Preview Stage", root.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 12, spacing: 6);
            DemoUiFactory.SetLayout(stage.gameObject, minHeight: 116f, flexHeight: 1f);
            DemoUiFactory.CreateText("Stage Label", stage.transform, "LIVE RENDER STAGE", 10.5f,
                DemoTheme.TextMuted, FontStyles.Bold, TextAlignmentOptions.TopLeft, richText: false, wordWrap: false);

            var (uguiPipe, uguiText, uguiVars) = DemoUiFactory.CreatePipelineHost("Playground UGUI",
                stage.transform, true, true, _host.playerName, fontSize: 22f, minHeight: 82f);
            _playgroundUgui = (TextPipelineUGUI)uguiPipe;
            _playgroundUguiVars = uguiVars;

            var (compPipe, compText, compVars) = DemoUiFactory.CreatePipelineHost("Playground Component",
                stage.transform, false, true, _host.playerName, fontSize: 22f, minHeight: 82f);
            _playgroundComponentPipeline = (TextPipeline)compPipe;
            _playgroundCompVars = compVars;

            compText.gameObject.SetActive(false);

            _diagnostics = new DemoDiagnosticsPanel(root.transform);

            return new TabPage { Root = root };
        }

        private void AddShowcaseCard(TabPage page, string title, string description, string badgeLabel,
            Color badgeColor, bool useUGUI, bool withPreprocessing, Func<string> markupProvider,
            float fontSize = 22f, float minHeight = 46f)
        {
            var card = DemoUiFactory.CreateCard(title, page.Content, title, description, badgeLabel, badgeColor,
                out var actions);

            var stage = DemoUiFactory.CreatePanel("Stage", card.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 12, spacing: 4);
            var (pipeline, text, vars) = DemoUiFactory.CreatePipelineHost("Example Text", stage.transform,
                useUGUI, withPreprocessing, _host.playerName, fontSize, minHeight);

            var snippet = DemoUiFactory.CreateInputField("Markup Snippet", card.transform, markupProvider(), "",
                multiline: true, readOnly: true, fontSize: 11.5f, prefHeight: 54f);

            var handle = new PipelineCardHandle
            {
                Pipeline = pipeline,
                Text = text,
                Variables = vars,
                SnippetField = snippet,
                MarkupProvider = markupProvider,
                UseUGUI = useUGUI
            };
            page.Cards.Add(handle);

            DemoUiFactory.CreateButton(actions.transform, "Replay", () => handle.Replay(_host.playerName),
                DemoTheme.ButtonBg, minWidth: 64f, height: 26f, fontSize: 12f);
            DemoUiFactory.CreateButton(actions.transform, "Try",
                () => LoadIntoPlayground(markupProvider(), withPreprocessing, useUGUI),
                DemoTheme.CardAlt, minWidth: 46f, height: 26f, fontSize: 12f);
        }

        public void SelectTab(DemoTab tab)
        {
            CancelScopeReplay();
            _activeTab = tab;

            _headerTitle.text = "TEXT PIPELINE  /  " + DemoCatalog.GetTitle(tab).ToUpperInvariant();
            _headerSubtitle.text = DemoCatalog.GetSubtitle(tab);

            foreach (var kv in _pages)
                kv.Value.Root.SetActive(kv.Key == tab);

            foreach (var kv in _navButtons)
            {
                var selected = kv.Key == tab;
                kv.Value.targetGraphic.color = selected ? DemoTheme.CardAlt : DemoTheme.Card;
                _navIndicators[kv.Key].color = selected ? DemoTheme.Accent : Color.clear;
            }

            if (_tabActivationRoutine != null)
                _runner.StopCoroutine(_tabActivationRoutine);
            _tabActivationRoutine = _runner.StartCoroutine(ActivateTabRoutine(tab));
        }

        private IEnumerator ActivateTabRoutine(DemoTab tab)
        {
            var page = _pages[tab];
            Canvas.ForceUpdateCanvases();
            if (page.Content != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(page.Content);

            if (!page.HasActivatedOnce)
            {
                // 首次展开该分页时等待一帧，确保所有新增 TMP RectTransform 已获取最终宽度再建立网格基准。
                yield return null;
                Canvas.ForceUpdateCanvases();
                if (page.Content != null)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(page.Content);
                page.HasActivatedOnce = true;
            }

            _tabActivationRoutine = null;
            if (_activeTab != tab) yield break;

            if (tab == DemoTab.Playground)
                ApplyPlayground();
            else
                ReplayTab(tab, clearTrace: false);
        }

        public void ReplayCurrentTab()
        {
            if (_activeTab == DemoTab.Playground)
            {
                ApplyPlayground();
                return;
            }

            ReplayTab(_activeTab, clearTrace: true);
        }

        private void ReplayTab(DemoTab tab, bool clearTrace)
        {
            CancelScopeReplay();
            if (clearTrace)
            {
                DemoTrace.Clear();
                if (tab == DemoTab.ScopeAndNesting)
                    DemoLifetimeTracker.Clear();
            }

            DemoTrace.Record($"tab '{DemoCatalog.GetTitle(tab)}' replay", DemoTraceCategory.System);

            if (_preprocessPlayerInput != null)
                _host.playerName = _preprocessPlayerInput.text;

            var page = _pages[tab];
            for (var i = 0; i < page.Cards.Count; i++)
                page.Cards[i].Replay(_host.playerName);
        }

        private void RefreshCurrentTab()
        {
            CancelScopeReplay();
            DemoTrace.Clear();
            if (_activeTab == DemoTab.Playground)
            {
                RefreshPlayground();
                return;
            }

            var page = _pages[_activeTab];
            for (var i = 0; i < page.Cards.Count; i++)
                page.Cards[i].Refresh();
        }

        private void ReplayScope()
        {
            if (_lifetimeCard == null || _scopeReplayRoutine != null) return;
            _scopeReplayRoutine = _runner.StartCoroutine(ReplayScopeRoutine());
        }

        private IEnumerator ReplayScopeRoutine()
        {
            DemoTrace.Clear();
            var behaviour = (Behaviour)_lifetimeCard.Pipeline;
            behaviour.enabled = false;
            DemoLifetimeTracker.MarkAllStopped();
            DemoTrace.Record("Replay Scope: lifetime disabled (1.2s pause)", DemoTraceCategory.Lifetime);
            yield return new WaitForSecondsRealtime(1.2f);

            DemoTrace.Record("Replay Scope: re-enabling and rebuilding", DemoTraceCategory.Lifetime);
            behaviour.enabled = true;
            _lifetimeCard.Replay(_host.playerName);
            _scopeReplayRoutine = null;
        }

        private void CancelScopeReplay()
        {
            if (_scopeReplayRoutine == null) return;
            _runner.StopCoroutine(_scopeReplayRoutine);
            _scopeReplayRoutine = null;
            if (_lifetimeCard?.Pipeline is Behaviour behaviour)
                behaviour.enabled = true;
        }

        private void LoadIntoPlayground(string markup, bool usePreprocess, bool useUGUI)
        {
            _playgroundInput.text = markup ?? string.Empty;
            _playgroundPlayerInput.text = _host.playerName ?? "Ada";
            _playgroundUsePreprocess = usePreprocess;
            _playgroundUseUGUI = useUGUI;
            UpdatePlaygroundToggles();

            if (_activeTab != DemoTab.Playground)
                SelectTab(DemoTab.Playground);
            else
                ApplyPlayground();
        }

        private void SetPlaygroundHost(bool useUGUI)
        {
            _playgroundUseUGUI = useUGUI;
            UpdatePlaygroundToggles();
            ApplyPlayground();
        }

        private void TogglePlaygroundPreprocess()
        {
            _playgroundUsePreprocess = !_playgroundUsePreprocess;
            UpdatePlaygroundToggles();
            ApplyPlayground();
        }

        private void UpdatePlaygroundToggles()
        {
            _hostUguiBtn.targetGraphic.color = _playgroundUseUGUI ? DemoTheme.ButtonActive : DemoTheme.CardAlt;
            _hostCompBtn.targetGraphic.color = !_playgroundUseUGUI ? DemoTheme.ButtonActive : DemoTheme.CardAlt;
            _preprocessToggleLabel.text = _playgroundUsePreprocess ? "Preprocess: ON" : "Preprocess: OFF";
            _preprocessToggleBtn.targetGraphic.color = _playgroundUsePreprocess ? DemoTheme.BadgeSync : DemoTheme.CardAlt;
        }

        private void ApplyPlayground()
        {
            if (_playgroundInput == null) return;
            DemoTrace.Clear();

            var raw = _playgroundInput.text ?? string.Empty;
            var player = _playgroundPlayerInput != null ? _playgroundPlayerInput.text : _host.playerName;
            _host.playerName = player;

            var useUGUI = _playgroundUseUGUI;
            var activePipeline = useUGUI ? (ITextPipeline)_playgroundUgui : _playgroundComponentPipeline;
            var activeVars = useUGUI ? _playgroundUguiVars : _playgroundCompVars;
            var inactiveGo = useUGUI ? _playgroundComponentPipeline.textMesh.gameObject : _playgroundUgui.gameObject;
            var activeGo = activePipeline.textMesh.gameObject;

            inactiveGo.SetActive(false);
            activeGo.SetActive(true);

            activeVars.playerName = player;
            var previewAfterSources = PreviewPreprocess(raw, player);

            string runtimeError = null;
            try
            {
                activePipeline.SetOriginalText(raw, withPreProcessing: _playgroundUsePreprocess, withPostProcessing: true);
            }
            catch (Exception ex)
            {
                runtimeError = ex.Message;
                DemoTrace.Record("Playground exception: " + ex.Message, DemoTraceCategory.Diagnostic);
            }

            _diagnostics.Inspect(raw, previewAfterSources, activePipeline.textMesh.text,
                _playgroundUseUGUI ? _playgroundUgui.LastAnalysis : _playgroundComponentPipeline.LastAnalysis, runtimeError);
        }

        private void RefreshPlayground()
        {
            var activePipeline = _playgroundUseUGUI ? (ITextPipeline)_playgroundUgui : _playgroundComponentPipeline;
            if (activePipeline == null) return;
            DemoTrace.Clear();
            string runtimeError = null;
            try
            {
                activePipeline.Refresh();
            }
            catch (Exception ex)
            {
                runtimeError = ex.Message;
                DemoTrace.Record("Refresh exception: " + ex.Message, DemoTraceCategory.Diagnostic);
            }
            var raw = _playgroundInput.text ?? string.Empty;
            var player = _playgroundPlayerInput != null ? _playgroundPlayerInput.text : _host.playerName;
            _diagnostics.Inspect(raw, PreviewPreprocess(raw, player), activePipeline.textMesh.text,
                _playgroundUseUGUI ? _playgroundUgui.LastAnalysis : _playgroundComponentPipeline.LastAnalysis, runtimeError);
        }

        private string PreviewPreprocess(string raw, string player)
        {
            if (!_playgroundUsePreprocess) return raw ?? string.Empty;
            return DemoMarkupSource.Expand(DemoVariablesSource.Apply(raw, player));
        }

        private void ToggleConsoleLog()
        {
            DemoTrace.LogToConsole = !DemoTrace.LogToConsole;
            _host.logTraceToConsole = DemoTrace.LogToConsole;
            UpdateConsoleToggleVisual();
        }

        private void UpdateConsoleToggleVisual()
        {
            if (_consoleToggleLabel == null) return;
            _consoleToggleLabel.text = DemoTrace.LogToConsole ? "Console: ON" : "Console: OFF";
            _consoleToggleButton.targetGraphic.color = DemoTrace.LogToConsole ? DemoTheme.BadgeSync : DemoTheme.CardAlt;
        }

        private void OnTraceChanged()
        {
            _traceDirty = true;
        }

        private void FlushTrace()
        {
            if (_traceText == null) return;
            var content = DemoTrace.Text;
            _traceText.text = string.IsNullOrEmpty(content) ? "Waiting for pipeline events..." : content;
            if (_traceCountText != null)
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
