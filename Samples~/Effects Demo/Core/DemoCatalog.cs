using System;

namespace TextPipeline.Samples
{
    /// <summary>示例界面左侧导航分类。</summary>
    public enum DemoTab
    {
        Overview,
        Lifecycle,
        VisualEffects,
        ScopeAndProbe,
        SchedulingAndPreprocess,
        Playground
    }

    /// <summary>Playground 可一键载入的预设。</summary>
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

    /// <summary>集中维护演示分类文案与 Playground 预设。</summary>
    public static class DemoCatalog
    {
        public static readonly (DemoTab tab, string title, string subtitle)[] Tabs =
        {
            (DemoTab.Overview, "Overview", "Dual hosts, 8 compact 2.0.0 sinks, and preprocessing."),
            (DemoTab.Lifecycle, "Modes & Exit", "appearance, persistence, disappearance, PlaybackSpeed, Skip, Stop, Redraw."),
            (DemoTab.VisualEffects, "Visual Effects", "typer, fade, wave, nested shake, rainbow, highlight, and dynamic scaling."),
            (DemoTab.ScopeAndProbe, "Scope & Probe", "Instance isolation by (type, scope, mode) and all 4 value types."),
            (DemoTab.SchedulingAndPreprocess, "Flow & Sources", "Serial vs parallel reveal and ITextSource chain ordering."),
            (DemoTab.Playground, "Playground", "Live markup editor, exit switching, speed, dynamic scaling, and diagnostics.")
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
                    "Combo 3-Phase",
                    "Combines persistence effects, appearance typer + pause, and disappearance fade.",
                    config.combo,
                    false,
                    true),
                new PlaygroundPreset(
                    "Exit Transition",
                    "Edit or press Switch to watch mode = disappearance fade out before replacing text.",
                    config.exitMessageA,
                    false,
                    true),
                new PlaygroundPreset(
                    "Nested Shake",
                    "Same-tag nesting overrides intensity inside and restores outer value afterwards.",
                    config.shake,
                    false,
                    false),
                new PlaygroundPreset(
                    "Dynamic Scaling",
                    "Mixed <size> and base font size comparing UseDynamicScaling and ReferenceFontSize.",
                    config.dynamicScaling,
                    false,
                    true),
                new PlaygroundPreset(
                    "Sync Highlight",
                    "Instant Freeze(Colors32) coloring plus single-marker note().",
                    config.highlight,
                    false,
                    true),
                new PlaygroundPreset(
                    "Probe & Scopes",
                    "Exercises String, Float, Int, Boolean, scope = 1, active = false, and mark().",
                    config.probe,
                    false,
                    true),
                new PlaygroundPreset(
                    "Preprocess Chain",
                    "Runs DemoVariablesSource then DemoMarkupSource before parsing.",
                    config.preprocessing,
                    true,
                    true),
                new PlaygroundPreset(
                    "Diagnostics Lab",
                    "Hits Lexical (&), Syntax, Contextual (dup prop), Contract (mode & allowDefault), plus unknown tag.",
                    "<highlight : color = \"cyan\">OK</highlight>  a & b  <unknown>kept</unknown>  <wave : speed = >syn</wave>  <wave | mode = Appearance>bad mode</wave>  <typer : pause(0)>req</typer>  <wave : speed = 1, speed = 2>dup</wave>  <shake : intensity = 4>unclosed",
                    false,
                    true)
            };
        }
    }
}
