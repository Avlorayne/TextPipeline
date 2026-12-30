using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TextPipeline.Samples
{
    /// <summary>单个页签的运行时状态与卡片集合。</summary>
    internal sealed class DemoTabPage
    {
        public GameObject Root;
        public RectTransform Content;
        public readonly List<DemoCardHandle> Cards = new();
        public bool HasActivatedOnce;
    }

    /// <summary>构建 6 个演示页签的模块化内容，将页面布局从 DemoShellView 抽离。</summary>
    internal sealed class DemoPageBuilder
    {
        private static readonly float[] RefSizePresets = { 20f, 40f, 60f };
        private static readonly float[] BaseFontSizePresets = { 16f, 24f, 40f };

        private readonly EffectsDemoBootstrap _config;
        private readonly Action<DemoTab> _selectTab;
        private readonly Action<string, bool, bool> _openInPlayground;
        private readonly Action _replayScopeWithDisable;
        private readonly Action<bool> _setDynamicScaling;
        private readonly Action<float> _setReferenceFontSize;

        public DemoCardHandle ProbeScopeCard { get; private set; }
        public TMP_Text ProbeSummaryText { get; private set; }
        public TMP_InputField PreprocessPlayerInput { get; private set; }
        public readonly List<TMP_Text> PreprocessStep1Texts = new();
        public readonly List<TMP_Text> PreprocessStep2Texts = new();
        public readonly List<DemoVariablesSource> PreprocessVariables = new();

        private Button _scalingToggleBtn;
        private TMP_Text _scalingToggleLabel;
        private readonly List<(float size, Button button)> _refSizeButtons = new();
        private readonly List<(float size, Button button)> _cardFontSizeButtons = new();
        private TMP_Text _scalingStatusText;
        private float _scalingCardBaseFontSize = 24f;
        private bool _currentUseDynamicScaling;
        private float _currentReferenceFontSize = 40f;
        private bool _exitToggleB;

        public DemoPageBuilder(
            EffectsDemoBootstrap config,
            Action<DemoTab> selectTab,
            Action<string, bool, bool> openInPlayground,
            Action replayScopeWithDisable,
            Action<bool> setDynamicScaling,
            Action<float> setReferenceFontSize)
        {
            _config = config;
            _selectTab = selectTab;
            _openInPlayground = openInPlayground;
            _replayScopeWithDisable = replayScopeWithDisable;
            _setDynamicScaling = setDynamicScaling;
            _setReferenceFontSize = setReferenceFontSize;
        }

        public void UpdateScalingVisuals(bool enabled, float referenceFontSize)
        {
            _currentUseDynamicScaling = enabled;
            _currentReferenceFontSize = referenceFontSize;

            if (_scalingToggleBtn != null)
                _scalingToggleBtn.targetGraphic.color = enabled ? DemoTheme.ButtonActive : DemoTheme.CardAlt;
            if (_scalingToggleLabel != null)
                _scalingToggleLabel.text = enabled ? "Scaling: ON" : "Scaling: OFF";

            foreach (var (size, button) in _refSizeButtons)
                button.targetGraphic.color = Mathf.Approximately(size, referenceFontSize)
                    ? DemoTheme.ButtonActive
                    : DemoTheme.CardAlt;

            RefreshScalingStatusText();
        }

        private void RefreshScalingStatusText()
        {
            if (_scalingStatusText == null) return;
            string mode = _currentUseDynamicScaling ? "ON" : "OFF";
            _scalingStatusText.text =
                $"Global: {mode}, ref {_currentReferenceFontSize:0.##} (controlled in Scaling above)";
        }

        public void Populate(DemoTab tab, DemoTabPage page)
        {
            switch (tab)
            {
                case DemoTab.Overview:
                    BuildOverview(page);
                    break;
                case DemoTab.Lifecycle:
                    BuildLifecycle(page);
                    break;
                case DemoTab.VisualEffects:
                    BuildVisualEffects(page);
                    break;
                case DemoTab.ScopeAndProbe:
                    BuildScopeAndProbe(page);
                    break;
                case DemoTab.SchedulingAndPreprocess:
                    BuildSchedulingAndPreprocess(page);
                    break;
            }
        }

        private void BuildOverview(DemoTabPage page)
        {
            var intro = DemoUiFactory.CreatePanel("Hero", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(intro.gameObject, padding: 14, spacing: 8);
            DemoUiFactory.CreateText("Title", intro.transform,
                "Text Pipeline 2.0  -  8 Compact Sinks, 3 Lifecycle Phases", 16f,
                DemoTheme.TextPrimary, FontStyles.Bold, TextAlignmentOptions.TopLeft, false);
            DemoUiFactory.CreateText("Body", intro.transform,
                "Every frame restores baseline, runs <b>Persistence -> Appearance -> Disappearance</b> in order, " +
                "and uploads mesh changes once. Use header <b>Speed</b> for <b>PlaybackSpeed</b> and " +
                "<b>Visual Effects</b> / <b>Playground</b> for <b>UseDynamicScaling</b> & <b>ReferenceFontSize</b>. " +
                "Tags: <b>highlight, typer, fade, wave, shake, rainbow, reveal, probe</b>.",
                12.5f, DemoTheme.TextSecondary);

            var jumps = DemoUiFactory.CreateRect("Quick Jumps", intro.transform);
            DemoUiFactory.AddHorizontalLayout(jumps, spacing: 8);
            DemoUiFactory.CreateButton(jumps.transform, "Modes & Exit", () => _selectTab(DemoTab.Lifecycle), DemoTheme.BadgeDisappearance, height: 28f);
            DemoUiFactory.CreateButton(jumps.transform, "Visual Effects", () => _selectTab(DemoTab.VisualEffects), DemoTheme.ButtonActive, height: 28f);
            DemoUiFactory.CreateButton(jumps.transform, "Scope & Probe", () => _selectTab(DemoTab.ScopeAndProbe), DemoTheme.ButtonBg, height: 28f);
            DemoUiFactory.CreateButton(jumps.transform, "Playground", () => _selectTab(DemoTab.Playground), DemoTheme.BadgeSync, height: 28f);

            AddCard(page, "Instant Highlight + Freeze",
                "Synchronous ITextSink tints and freezes Colors32 in one pass, then triggers note().",
                "SYNC", DemoTheme.BadgeSync, useUGUI: true, attachSources: false,
                () => _config.highlight, minHeight: 42f, showPlaybackControls: false);

            AddCard(page, "Wave on TextPipelineUGUI",
                "Subclassed TMP host using the lightweight ParseInputText() authoring path.",
                "UGUI", DemoTheme.BadgeUGUI, useUGUI: true, attachSources: false,
                () => _config.wave, minHeight: 46f, showPlaybackControls: false);

            AddCard(page, "Nested Shake on TextPipeline",
                "Attached MonoBehaviour host; inner intensity overrides outer and restores on close.",
                "TMP", DemoTheme.BadgePipeline, useUGUI: false, attachSources: false,
                () => _config.shake, minHeight: 46f, showPlaybackControls: false);
        }

        private void BuildLifecycle(DemoTabPage page)
        {
            var modeLegend = DemoUiFactory.CreatePanel("Mode Legend", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddHorizontalLayout(modeLegend.gameObject, padding: 10, spacing: 8);
            DemoUiFactory.CreateBadge(modeLegend.transform, "persistence", DemoTheme.BadgePersistence);
            DemoUiFactory.CreateBadge(modeLegend.transform, "appearance", DemoTheme.BadgeAppearance);
            DemoUiFactory.CreateBadge(modeLegend.transform, "disappearance", DemoTheme.BadgeDisappearance);
            var legend = DemoUiFactory.CreateText("Note", modeLegend.transform,
                "Use lowercase mode values. Omitted mode uses the tag's declared default.",
                11.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            DemoUiFactory.SetLayout(legend.gameObject, flexWidth: 1f);

            var exitCard = AddCard(page, "Exit Transition (mode = disappearance)",
                "Press <b>Switch Text</b> to interrupt Appearance and run the 0.55s fade-out before replacing text.",
                "EXIT", DemoTheme.BadgeDisappearance, useUGUI: true, attachSources: false,
                () => _exitToggleB ? _config.exitMessageB : _config.exitMessageA,
                minHeight: 62f, showPlaybackControls: true,
                extraActionLabel: "Switch Text", extraActionColor: DemoTheme.BadgeDisappearance,
                extraAction: handle =>
                {
                    _exitToggleB = !_exitToggleB;
                    handle.Submit(_exitToggleB ? _config.exitMessageB : _config.exitMessageA);
                    DemoTrace.Record($"Switched target to Phase {(_exitToggleB ? "B" : "A")}", DemoTraceCategory.System);
                });
            exitCard.AfterReplay = () => { };

            AddCard(page, "Combo 3-Phase Composition",
                "Single TMP object combining <b>appearance</b> (typer + pause), <b>persistence</b> (highlight/wave/shake/rainbow), and <b>disappearance</b> (fade).",
                "3-PHASE", DemoTheme.BadgeAppearance, useUGUI: true, attachSources: false,
                () => _config.combo, minHeight: 70f, showPlaybackControls: true);
        }

        private void BuildVisualEffects(DemoTabPage page)
        {
            var notePanel = DemoUiFactory.CreatePanel("Speed Note", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddHorizontalLayout(notePanel.gameObject, padding: 10, spacing: 8);
            DemoUiFactory.CreateBadge(notePanel.transform, "SPEED", DemoTheme.ButtonActive);
            var note = DemoUiFactory.CreateText("Note", notePanel.transform,
                "Header <b>Speed</b> sets <b>ITextPipeline.PlaybackSpeed</b> (scales <b>ElapsedTime</b> / <b>DeltaTime</b> for typer, fade, wave, rainbow, probe). " +
                "Frame-based <b>reveal</b> and per-frame random <b>shake</b> are not clock-scaled.",
                11.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            DemoUiFactory.SetLayout(note.gameObject, flexWidth: 1f);

            var scalingPanel = DemoUiFactory.CreatePanel("Scaling Controls", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddVerticalLayout(scalingPanel.gameObject, padding: 10, spacing: 6);
            var scalingRow = DemoUiFactory.CreateRect("Scaling Row", scalingPanel.transform);
            DemoUiFactory.AddHorizontalLayout(scalingRow, spacing: 6, alignment: TextAnchor.MiddleLeft);
            DemoUiFactory.CreateBadge(scalingRow.transform, "SCALE", DemoTheme.BadgePersistence);
            _scalingToggleBtn = DemoUiFactory.CreateButton(scalingRow.transform, "Scaling: OFF",
                () => _setDynamicScaling?.Invoke(!_currentUseDynamicScaling),
                DemoTheme.CardAlt, minWidth: 96f, height: 26f, fontSize: 11f);
            _scalingToggleLabel = _scalingToggleBtn.GetComponentInChildren<TMP_Text>();
            var refCaption = DemoUiFactory.CreateText("Ref Caption", scalingRow.transform, "Ref:",
                11f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineRight, false, false);
            DemoUiFactory.SetLayout(refCaption.gameObject, minWidth: 32f, prefWidth: 32f, flexWidth: 0f);
            _refSizeButtons.Clear();
            foreach (float refSize in RefSizePresets)
            {
                float captured = refSize;
                var btn = DemoUiFactory.CreateButton(scalingRow.transform, $"{captured:0}",
                    () => _setReferenceFontSize?.Invoke(captured),
                    DemoTheme.CardAlt, minWidth: 36f, height: 26f, fontSize: 11f);
                _refSizeButtons.Add((captured, btn));
            }
            var scaleNote = DemoUiFactory.CreateText("Scale Note", scalingPanel.transform,
                "<b>UseDynamicScaling</b> multiplies each visible glyph's centroid displacement by <b>pointSize / referenceFontSize</b> while keeping glyph shape, rotation, and scale intact.",
                11.5f, DemoTheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            DemoUiFactory.SetLayout(scaleNote.gameObject, flexWidth: 1f);

            var scalingCard = AddCard(page, "Dynamic Scaling (Mixed Size)",
                "Compare <b><noparse><size=16></noparse></b>, untagged base text, and <b><noparse><size=44></noparse></b> / <b><noparse><size=40></noparse></b> under <b>fade</b>, <b>wave</b>, and <b>shake</b>. Switch <b>Base Size</b> to update TMP fontSize and refresh.",
                "SCALE", DemoTheme.BadgePersistence, true, false, () => _config.dynamicScaling, 62f, true, fontSize: _scalingCardBaseFontSize);
            var cardSizeRow = DemoUiFactory.CreateRect("Card Font Size Row", scalingCard.CardRoot.transform);
            DemoUiFactory.AddHorizontalLayout(cardSizeRow, spacing: 6, alignment: TextAnchor.MiddleLeft);
            var baseCaption = DemoUiFactory.CreateText("Base Size Caption", cardSizeRow.transform, "Base Size:",
                11f, DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);
            DemoUiFactory.SetLayout(baseCaption.gameObject, minWidth: 66f, prefWidth: 66f, flexWidth: 0f);
            _cardFontSizeButtons.Clear();
            foreach (float fontSize in BaseFontSizePresets)
            {
                float captured = fontSize;
                var btn = DemoUiFactory.CreateButton(cardSizeRow.transform, $"{captured:0}",
                    () =>
                    {
                        _scalingCardBaseFontSize = captured;
                        if (scalingCard.Text != null) scalingCard.Text.fontSize = captured;
                        scalingCard.Refresh();
                        foreach (var (s, b) in _cardFontSizeButtons)
                            b.targetGraphic.color = Mathf.Approximately(s, _scalingCardBaseFontSize)
                                ? DemoTheme.ButtonActive
                                : DemoTheme.CardAlt;
                        RefreshScalingStatusText();
                    },
                    Mathf.Approximately(captured, _scalingCardBaseFontSize) ? DemoTheme.ButtonActive : DemoTheme.CardAlt,
                    minWidth: 36f, height: 24f, fontSize: 11f);
                _cardFontSizeButtons.Add((captured, btn));
            }
            _scalingStatusText = DemoUiFactory.CreateText("Scaling Status", cardSizeRow.transform, string.Empty,
                11f, DemoTheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.MidlineLeft, false, true);
            DemoUiFactory.SetLayout(_scalingStatusText.gameObject, flexWidth: 1f);
            UpdateScalingVisuals(_currentUseDynamicScaling, _currentReferenceFontSize);

            AddCard(page, "Typer + Required pause(seconds)",
                "Uses per-segment state and allowDefault = false on pause(seconds).",
                "UGUI", DemoTheme.BadgeUGUI, true, false, () => _config.typer, 44f, showPlaybackControls: true);

            AddCard(page, "Fade (appearance)",
                "Smooth alpha + vertical drift driven by ElapsedTime.",
                "APPEAR", DemoTheme.BadgeAppearance, true, false,
                () => "<fade : duration = 0.7, rise = 14>Fading smoothly into place.</fade>", 44f, true);

            AddCard(page, "Wave", "Continuous vertical sine wave.",
                "PERSIST", DemoTheme.BadgePersistence, true, false, () => _config.wave, 44f, false);

            AddCard(page, "Nested Shake", "Outer 0.5 -> inner 14 -> restored outer 0.5.",
                "TMP", DemoTheme.BadgePipeline, false, false, () => _config.shake, 44f, false);

            AddCard(page, "Rainbow", "HSV hue cycle preserving vertex alpha.",
                "PERSIST", DemoTheme.BadgePersistence, true, false, () => _config.rainbow, 44f, false);

            AddCard(page, "Highlight + note()", "Freezes Colors32 once and invokes single marker.",
                "SYNC", DemoTheme.BadgeSync, true, false, () => _config.highlight, 42f, false);
        }

        private void BuildScopeAndProbe(DemoTabPage page)
        {
            ProbeScopeCard = AddCard(page, "Scope Isolation (scope = 0 vs scope = 1)",
                "Disable & Replay pauses the host for 1.0s; both instances dispose and rebuild with new #id and age 0.",
                "SCOPE", DemoTheme.BadgeUGUI, true, false, () => _config.lifetime, 46f,
                showPlaybackControls: true,
                extraActionLabel: "Disable 1.0s", extraActionColor: DemoTheme.BadgeWarn,
                extraAction: _ => _replayScopeWithDisable());

            var trackerPanel = DemoUiFactory.CreatePanel("Tracker", ProbeScopeCard.CardRoot.transform, DemoTheme.InputBg);
            DemoUiFactory.AddVerticalLayout(trackerPanel.gameObject, padding: 8, spacing: 2);
            DemoUiFactory.CreateText("Hdr", trackerPanel.transform, "ACTIVE PROBE INSTANCES", 10.5f,
                DemoTheme.Accent, FontStyles.Bold, TextAlignmentOptions.TopLeft, false);
            ProbeSummaryText = DemoUiFactory.CreateText("Summary", trackerPanel.transform,
                "No probe instances active yet.", 12f, DemoTheme.TraceText);

            AddCard(page, "Probe Contract (4 Value Types + Nesting)",
                "Exercises String, Float, Int, Boolean, inheritance, scope = 1, active = false, and mark().",
                "PROBE", DemoTheme.BadgePipeline, true, false, () => _config.probe, 56f, true);
        }

        private void BuildSchedulingAndPreprocess(DemoTabPage page)
        {
            AddCard(page, "Serial Reveal (serial = true)",
                "Segment B waits until A completes via SourceOrder + IsPending; mark() runs after B.",
                "SERIAL", DemoTheme.BadgeAppearance, true, false, () => _config.serial, 42f, true);

            AddCard(page, "Parallel Reveal (serial = false)",
                "Both segments advance independently every frame.",
                "PARALLEL", DemoTheme.BadgeSync, true, false, () => _config.parallel, 42f, true);

            var controls = DemoUiFactory.CreatePanel("Preprocess Controls", page.Content, DemoTheme.Surface);
            DemoUiFactory.AddHorizontalLayout(controls.gameObject, padding: 10, spacing: 8);
            var lbl = DemoUiFactory.CreateText("Label", controls.transform, "playerName:", 12f,
                DemoTheme.TextSecondary, FontStyles.Bold, TextAlignmentOptions.MidlineLeft, false, false);
            DemoUiFactory.SetLayout(lbl.gameObject, minWidth: 84f, flexWidth: 0f);
            PreprocessPlayerInput = DemoUiFactory.CreateInputField("Player Input", controls.transform,
                _config.playerName, "Ada", prefHeight: 28f);
            DemoUiFactory.CreateButton(controls.transform, "Apply", () =>
            {
                _config.playerName = PreprocessPlayerInput.text;
                DemoTrace.Clear();
                foreach (var card in page.Cards)
                    if (card.Variables != null) card.Replay(_config.playerName);
            }, DemoTheme.ButtonActive, height: 28f);

            AddPreprocessCard(page, "Preprocess Chain (TextPipelineUGUI)", true, DemoTheme.BadgeUGUI);
            AddPreprocessCard(page, "Preprocess Chain (TextPipeline)", false, DemoTheme.BadgePipeline);
        }

        private void AddPreprocessCard(DemoTabPage page, string title, bool useUGUI, Color badgeColor)
        {
            TMP_Text step1 = null, step2 = null;
            var card = AddCard(page, title,
                "DemoMarkupSource is intentionally attached BEFORE DemoVariablesSource; Source Sequence still runs Variables -> Markup.",
                useUGUI ? "UGUI" : "TMP", badgeColor, useUGUI, true, () => _config.preprocessing, 44f, false);

            var body = card.CardRoot.transform;
            step1 = DemoUiFactory.CreateText("Step1", body, "", 11f, DemoTheme.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.TopLeft, false);
            step2 = DemoUiFactory.CreateText("Step2", body, "", 11f, DemoTheme.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.TopLeft, false);
            PreprocessStep1Texts.Add(step1);
            PreprocessStep2Texts.Add(step2);
            PreprocessVariables.Add(card.Variables);

            card.AfterReplay = () =>
            {
                var s1 = DemoVariablesSource.Apply(_config.preprocessing, _config.playerName);
                var s2 = DemoMarkupSource.Expand(s1);
                step1.text = "Step 1 (Variables): " + s1;
                step2.text = "Step 2 (Markup):    " + s2;
            };
        }

        private DemoCardHandle AddCard(DemoTabPage page, string title, string description,
            string badge, Color badgeColor, bool useUGUI, bool attachSources,
            Func<string> markupProvider, float minHeight, bool showPlaybackControls,
            string extraActionLabel = null, Color? extraActionColor = null,
            Action<DemoCardHandle> extraAction = null, float fontSize = 20f)
        {
            var cardGo = DemoUiFactory.CreateCard(title, page.Content, title, description, badge, badgeColor, out var actions);
            var stage = DemoUiFactory.CreatePanel("Stage", cardGo.transform, DemoTheme.Stage);
            DemoUiFactory.AddVerticalLayout(stage.gameObject, padding: 10, spacing: 4);

            var (pipeline, tmp, vars) = DemoUiFactory.CreatePipelineHost(
                "Host", stage.transform, useUGUI, attachSources, _config.playerName, fontSize: fontSize, minHeight: minHeight);

            var snippet = DemoUiFactory.CreateInputField("Snippet", cardGo.transform,
                markupProvider(), string.Empty, multiline: false, readOnly: true, fontSize: 11f, prefHeight: 26f);

            var handle = new DemoCardHandle
            {
                CardRoot = cardGo,
                Pipeline = pipeline,
                Text = tmp,
                Variables = vars,
                SnippetField = snippet,
                MarkupProvider = markupProvider,
                UseUGUI = useUGUI
            };
            page.Cards.Add(handle);

            if (!string.IsNullOrEmpty(extraActionLabel) && extraAction != null)
                DemoUiFactory.CreateButton(actions.transform, extraActionLabel, () => extraAction(handle), extraActionColor ?? DemoTheme.ButtonActive, height: 24f, fontSize: 11f);

            DemoUiFactory.CreateButton(actions.transform, "Replay", () => handle.Replay(_config.playerName), DemoTheme.ButtonBg, height: 24f, fontSize: 11f);
            if (showPlaybackControls)
            {
                DemoUiFactory.CreateButton(actions.transform, "Skip", handle.Skip, DemoTheme.CardAlt, height: 24f, fontSize: 11f);
                DemoUiFactory.CreateButton(actions.transform, "Stop", handle.Stop, DemoTheme.ButtonDanger, height: 24f, fontSize: 11f);
                DemoUiFactory.CreateButton(actions.transform, "Redraw", handle.Redraw, DemoTheme.CardAlt, height: 24f, fontSize: 11f);
            }
            DemoUiFactory.CreateButton(actions.transform, "Try", () => _openInPlayground(markupProvider(), attachSources, useUGUI), DemoTheme.AccentSoft, height: 24f, fontSize: 11f);

            return handle;
        }
    }
}
