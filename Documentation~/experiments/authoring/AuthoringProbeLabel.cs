using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace TextPipeline.Runtime.Tests
{
    // Copy into Tests/Runtime only for the experiment. Differences are observations, not assertions.
    public sealed class AuthoringProbeLabel : TextMeshProUGUI
    {
        public int ReadInput(string input, bool preferred)
        {
            text = input;
            bool previous = m_isCalculatingPreferredValues;
            try
            {
                m_isCalculatingPreferredValues = preferred;
                ParseInputText();
                return m_totalCharacterCount;
            }
            finally
            {
                m_isCalculatingPreferredValues = previous;
            }
        }
    }

    [Category("Performance")]
    public sealed class AuthoringProbeTests
    {
        private enum Path { Full, DontRender, Input, Preferred }
        private GameObject _canvas;

        [SetUp]
        public void SetUp()
        {
            _canvas = new GameObject("Authoring experiment", typeof(RectTransform), typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_canvas);

        private AuthoringProbeLabel CreateLabel()
        {
            var go = new GameObject("TMP", typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(_canvas.transform, false);
            var label = go.AddComponent<AuthoringProbeLabel>();
            label.rectTransform.sizeDelta = new Vector2(680, 1200);
            label.font = TMP_Settings.defaultFontAsset;
            label.spriteAsset = Resources.Load<TMP_SpriteAsset>("Sprite Assets/EmojiOne");
            label.enableAutoSizing = false;
            label.fontSize = 22;
            label.overflowMode = TextOverflowModes.Overflow;
            label.richText = true;
            go.SetActive(true);
            return label;
        }

        private static int Read(AuthoringProbeLabel label, Path path, string input)
        {
            switch (path)
            {
                case Path.Full:
                    label.text = input;
                    label.ForceMeshUpdate();
                    return label.textInfo.characterCount;
                case Path.DontRender:
                    return label.GetTextInfo(input).characterCount;
                default:
                    return label.ReadInput(input, path == Path.Preferred);
            }
        }

        private static string Diff(TMP_CharacterInfo[] expected, int count, TMP_CharacterInfo[] actual, int n)
        {
            string delta = n == count ? "" : $"len:{count}/{n}";
            for (int i = 0; i < Math.Min(count, n); i++)
            {
                ref var x = ref expected[i];
                ref var y = ref actual[i];
                if (x.character != y.character) return $"{delta}@{i}:U+{(int)x.character:X4}/{(int)y.character:X4}";
                if (x.index != y.index || x.stringLength != y.stringLength)
                    return $"{delta}@{i}:span({x.index},{x.stringLength})/({y.index},{y.stringLength})";
                if (x.elementType != y.elementType || x.spriteAsset != y.spriteAsset || x.spriteIndex != y.spriteIndex)
                    return $"{delta}@{i}:type/sprite";
            }
            return delta == "" ? "ok" : delta;
        }

        private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));

        [Test]
        public void Compare()
        {
            var settings = new TextUpdatePerformanceTests();
            settings.SetUp();
            try
            {
                var labels = Enumerable.Range(0, 4).Select(_ => CreateLabel()).ToArray();
                var counts = new int[4];
                var views = labels.Select(_ => new TMP_TextInfo()).ToArray();
                var sprites = labels[0].spriteAsset != null;
                Check("plain", "A simple line.");
                Check("lift", "A <lift>B</lift>.");
                Check("rich", "<b>A</b><color=#ff0000><lift>Red</lift></color><br>Z");
                Check("cross", "<li<b>ft>A</b></lift>");
                Check("upper", "<uppercase><lift>Abc</lift></uppercase>");
                Check("smallcaps", "<smallcaps><lift>Abc</lift></smallcaps>");
                Check("lower", "<lowercase><LIFT>Abc</LIFT></lowercase>");
                Check("noparse", "<noparse><lift>A</lift></noparse>");
                Check("wrap", Repeat("A simple line. ", 12) + "<lift>Z</lift>", width: 96);
                Check("auto", "<lift>A simple line.</lift>", width: 96, auto: true);
                Check("autoFit", "A simple line <lift>with more words</lift>.", TextOverflowModes.Truncate, 100, true);
                Check("breaks", "A\\n<lift>B</lift>\r\nC\u00adD");
                Check("softBreak", "Hel\u00adloWorld<lift>A</lift>", width: 48);
                Check("control", "A\u0003<lift>B</lift>");
                Check("empty", "");
                Check("onlyTags", "<b></b>");
                Check("angle", "<unknown><lift>A</lift></unknown>");
                if (sprites)
                {
                    Check("sprite", "<lift>A<sprite=0>B</lift>");
                    Check("afterSprite", "<lift>ABCD</lift>");
                    Check("emoji", "<lift>\U0001F600</lift>");
                }
                var overflow = "A long sentence before <lift>A</lift> and more.";
                Check("truncate", overflow, TextOverflowModes.Truncate, 100);
                Check("ellipsis", overflow, TextOverflowModes.Ellipsis, 100);
                Check("page", overflow, TextOverflowModes.Page, 100);
                Check("visible", overflow, limit: 4);
                Check("cutLift", "<lift>A long sentence will overflow</lift>", TextOverflowModes.Truncate, 100);
                Check("multiline", "A\nB\nC\n<lift>D</lift>", TextOverflowModes.Ellipsis, 100);

                void Check(string name, string source, TextOverflowModes mode = TextOverflowModes.Overflow,
                    int width = 680, bool auto = false, int limit = 99999)
                {
                    string baseline = null;
                    string report = $"[AuthoringProbe] {name}";
                    for (int j = 0; j < labels.Length; j++)
                    {
                        var label = labels[j];
                        label.rectTransform.sizeDelta = new Vector2(width, mode == TextOverflowModes.Overflow ? 1200 : 34);
                        label.overflowMode = mode;
                        label.fontSizeMin = 10;
                        label.fontSizeMax = 26;
                        label.enableAutoSizing = auto;
                        label.fontSize = 22;
                        label.enableWordWrapping = true;
                        label.maxVisibleCharacters = limit;
                        label.ComputeMarginSize();
                        counts[j] = Read(label, (Path)j, source);
                        views[j].characterInfo = label.textInfo.characterInfo;
                        views[j].characterCount = counts[j];
                    }
                    var full = labels[0];
                    int spriteElements = full.textInfo.characterInfo.Take(counts[0])
                        .Count(c => c.elementType == TMP_TextElementType.Sprite && c.spriteAsset != null);
                    report += $" lines={full.textInfo.lineCount} truncated={full.isTextTruncated} overflow={full.firstOverflowCharacterIndex} font={full.fontSize} sprites={spriteElements}";
                    if (name == "sprite") Assert.That(spriteElements, Is.EqualTo(1));
                    if (name.StartsWith("auto")) Assert.That(full.fontSize, Is.InRange(10f, 26f));
                    if (name == "truncate" || name == "ellipsis") Assert.That(full.isTextTruncated, Is.True);
                    var diffs = views.Select(v => Diff(views[0].characterInfo, counts[0],
                        v.characterInfo, v.characterCount)).ToArray();
                    for (int j = 0; j < labels.Length; j++)
                    {
                        var diff = diffs[j];
                        string result;
                        string step = "analyse";
                        try
                        {
                            var plan = Postprocess.TextInfoMarkupParser.Analyse(source, views[j]);
                            if (j == 0) baseline = plan.FormalisedText;
                            step = "layout";
                            Read(labels[j], Path.Full, plan.FormalisedText);
                            step = "bind";
                            plan.Bind(labels[j].textInfo);
                            result = "bound";
                            if (name == "lift") Assert.That(plan.FormalisedText, Is.EqualTo("A B."));
                            if (plan.FormalisedText != baseline) result += "-differentText";
                        }
                        catch (Exception ex) when (!(ex is AssertionException))
                        {
                            result = step + "-" + ex.GetType().Name;
                        }
                        report += $" {(Path)j}={counts[j]}/{diff}/{result}";
                    }
                    Debug.Log(report);
                }
            }
            finally { settings.TearDown(); }
        }

        [Test]
        public void Measure()
        {
            const string line = "A simple line.", tag = "<lift>A</lift>";
            Sample("short", "A short <lift>line</lift> of text.");
            Sample("plain", Repeat(line, 64));
            Sample("sparse", Repeat(Repeat(line, 15) + tag, 4));
            Sample("dense", Repeat(tag, 64));
            Sample("rich", Repeat("<b>A simple</b> <lift>line</lift> of text. ", 20));
        }

        private void Sample(string name, string input)
        {
            var labels = Enumerable.Range(0, 4).Select(_ => CreateLabel()).ToArray();
            var authoring = new[] { input, input.Replace('A', 'B') };
            var formal = authoring.Select(s => s.Replace("<lift>", "").Replace("</lift>", "")).ToArray();
            int calls = input.Length < 80 ? 40 : 8;
            var samples = labels.Select(_ => new (double first, double total)[7]).ToArray();
            for (int round = -1; round < 7; round++)
            for (int k = 0; k < labels.Length; k++)
            {
                int j = (k + round + 1) % labels.Length;
                var label = labels[j];
                long first = 0, total = 0;
                int count = 0, rendered = 0;
                for (int i = 0; i < calls; i++)
                {
                    long t = Stopwatch.GetTimestamp();
                    count = Read(label, (Path)j, authoring[i & 1]);
                    long middle = Stopwatch.GetTimestamp();
                    rendered = Read(label, Path.Full, formal[i & 1]);
                    long end = Stopwatch.GetTimestamp();
                    first += middle - t;
                    total += end - t;
                }
                Assert.That(count, Is.EqualTo(input.Replace("<b>", "").Replace("</b>", "").Length));
                Assert.That(rendered, Is.EqualTo(formal[0].Replace("<b>", "").Replace("</b>", "").Length));
                if (round < 0) continue;
                double scale = 1000000d / Stopwatch.Frequency / calls;
                samples[j][round] = (first * scale, total * scale);
            }
            string report = $"[AuthoringTime] {name}";
            for (int j = 0; j < labels.Length; j++)
            {
                var median = samples[j].OrderBy(x => x.total).ElementAt(3);
                report += FormattableString.Invariant($" {(Path)j}={median.first:F2}/{median.total:F2}");
            }
            Debug.Log(report);
        }
    }
}
