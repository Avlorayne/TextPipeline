using System;

namespace TextPipeline.Samples
{
    /// <summary>示例界面左侧导航分类。</summary>
    public enum DemoTab
    {
        Overview,
        VisualEffects,
        ScopeAndNesting,
        Scheduling,
        Preprocessing,
        ComboDialogue,
        Playground
    }

    /// <summary>Playground 可直接载入的预设条目。</summary>
    public readonly struct PlaygroundPreset
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string Markup;
        public readonly bool UsePreprocessing;
        public readonly bool PreferUGUI;

        public PlaygroundPreset(string name, string description, string markup,
            bool usePreprocessing = false, bool preferUGUI = true)
        {
            Name = name;
            Description = description;
            Markup = markup;
            UsePreprocessing = usePreprocessing;
            PreferUGUI = preferUGUI;
        }
    }

    /// <summary>集中维护演示分类文案与 Playground 预设，避免散落在 UI 构建逻辑中。</summary>
    public static class DemoCatalog
    {
        public static readonly (DemoTab tab, string title, string subtitle)[] Tabs =
        {
            (DemoTab.Overview, "Overview", "Tour of dual hosts, 9 demo sinks, and preprocessing."),
            (DemoTab.VisualEffects, "Visual Effects", "typer, wave, shake (nested), rainbow, and sync highlight."),
            (DemoTab.ScopeAndNesting, "Scope & Lifetime", "Compare scope = 0 vs scope = 1 instances and audit properties."),
            (DemoTab.Scheduling, "Scheduling", "Serial segment sequencing vs manual MoveNext() interleaving."),
            (DemoTab.Preprocessing, "Preprocessing", "ITextSource chain order overriding reverse component attachment."),
            (DemoTab.ComboDialogue, "Combo Dialogue", "5 non-conflicting sinks composed on one TMP object."),
            (DemoTab.Playground, "Playground", "Live markup editor, host switcher, and parse diagnostics.")
        };

        public static string GetTitle(DemoTab tab)
        {
            foreach (var entry in Tabs)
                if (entry.tab == tab) return entry.title;
            return tab.ToString();
        }

        public static string GetSubtitle(DemoTab tab)
        {
            foreach (var entry in Tabs)
                if (entry.tab == tab) return entry.subtitle;
            return string.Empty;
        }

        public static PlaygroundPreset[] BuildPresets(EffectsDemoBootstrap config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            return new[]
            {
                new PlaygroundPreset(
                    "Combo Dialogue",
                    "Combines sync highlight, typer pause, wave, shake, and rainbow on disjoint ranges.",
                    config.combo,
                    false,
                    true),
                new PlaygroundPreset(
                    "Nested Shake",
                    "Same-tag nesting overrides intensity inside and restores outer intensity afterwards.",
                    config.shake,
                    false,
                    false),
                new PlaygroundPreset(
                    "Sync Highlight",
                    "Instant ITextSink coloring plus void single-marker note() call without coroutines.",
                    config.highlight,
                    false,
                    true),
                new PlaygroundPreset(
                    "Audit & Scopes",
                    "Exercises String, Float, Int, Boolean, scope = 1, enabled = false, and mark().",
                    config.audit,
                    false,
                    true),
                new PlaygroundPreset(
                    "Preprocess Chain",
                    "Runs DemoVariablesSource then DemoMarkupSource before parsing.",
                    config.preprocessing,
                    true,
                    true),
                new PlaygroundPreset(
                    "Recovery Diagnostics",
                    "Compare a preserved unknown tag, an invalid value and an implicitly closed block.",
                    "<highlight : color = \"cyan\">Valid</highlight>  <unknown>keep me</unknown>  <wave : amplitude = \"bad\">bad arg</wave>  <shake : intensity = 4>unclosed",
                    false,
                    true)
            };
        }
    }
}
