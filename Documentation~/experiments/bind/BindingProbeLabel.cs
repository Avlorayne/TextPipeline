using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TextPipeline.Runtime.Tests
{
    // Temporary PlayMode probe. See the adjacent README for setup and scope.
    public sealed class BindingProbeLabel : TextMeshProUGUI
    {
        public TMP_TextInfo ParseAuthoring(string source)
        {
            base.text = source;
            ParseInputText();
            return new TMP_TextInfo { characterCount = m_totalCharacterCount, characterInfo = textInfo.characterInfo };
        }
    }

    public sealed class BindingProbeTests
    {
        private GameObject canvas;
        private BindingProbeLabel tmp;
        private readonly TextUpdatePerformanceTests registration = new TextUpdatePerformanceTests();

        [SetUp]
        public void SetUp()
        {
            registration.SetUp();
            canvas = new GameObject("Binding probe", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var go = new GameObject("Text", typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(canvas.transform, false);
            tmp = go.AddComponent<BindingProbeLabel>();
            tmp.font = TMP_Settings.defaultFontAsset;
            tmp.spriteAsset = Resources.Load<TMP_SpriteAsset>("Sprite Assets/EmojiOne");
            tmp.enableAutoSizing = false;
            tmp.fontSize = 22;
            tmp.enableWordWrapping = true;
            tmp.richText = true;
            go.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            if (canvas != null) Object.DestroyImmediate(canvas);
            registration.TearDown();
        }

        private static string Describe(TMP_CharacterInfo c) =>
            $"{(int)c.character:X4}@{c.index}+{c.stringLength}";

        // Only for this experiment. Take a snapshot before the same component reuses characterInfo.
        private static TMP_CharacterInfo[] Project(MarkupParsePlan plan, TMP_TextInfo input)
        {
            var expected = new List<TMP_CharacterInfo>();
            int cursor = 0, removed = 0;
            void Keep(int end)
            {
                for (; cursor < end; cursor++)
                {
                    var c = input.characterInfo[cursor];
                    c.index -= removed;
                    expected.Add(c);
                }
            }
            foreach (var span in plan.Model.RemovedSpans)
            {
                Keep(span.StartIndex);
                var last = input.characterInfo[span.EndIndex - 1];
                removed += last.index + last.stringLength - input.characterInfo[span.StartIndex].index;
                cursor = span.EndIndex;
            }
            Keep(input.characterCount);
            Assert.That(expected.Count, Is.EqualTo(plan.Model.CharacterCount));
            return expected.ToArray();
        }

        private const TextOverflowModes Normal = TextOverflowModes.Overflow;
        private const TextOverflowModes Cut = TextOverflowModes.Truncate;
        private const TextOverflowModes Dots = TextOverflowModes.Ellipsis;

        [TestCase("adjacent", "<lift>A</lift><b><lift>B</lift></b>", Normal, 680, 0)]
        [TestCase("basic", "<b>A</b><lift>BC</lift>D", Normal, 680, 0)]
        [TestCase("repeat", "AA<lift>AA</lift>AA<lift>AA</lift>", Normal, 680, 0)]
        [TestCase("unknown", "<unknown><lift>Hello</lift></unknown>", Normal, 680, 0)]
        [TestCase("soft", "<lift>Hel\u00adloWorld</lift>A", Normal, 48, 0)]
        [TestCase("nobreak", "<lift>Hel\u00adloWorld</lift>A", Normal, 680, 0)]
        [TestCase("cut", "<lift>A long sentence will overflow</lift>", Cut, 100, 0)]
        [TestCase("dots", "<lift>A long sentence will overflow</lift>", Dots, 100, 0)]
        [TestCase("past", "A long sentence before <lift>A</lift> and more.", Dots, 100, 0)]
        [TestCase("fit", "Hi <lift>Bob</lift>", Dots, 100, 0)]
        [TestCase("nested", "<b>A<lift>B<lift>C</lift>D</lift>E</b>", Normal, 680, 0)]
        [TestCase("richDots", "<b>AB <lift>CDEFGHIJ</lift></b> and more.", Dots, 100, 0)]
        [TestCase("spriteShift", "<lift>A<sprite=0>B</lift>abcdefghijk", Normal, 680, 0)]
        [TestCase("mixed", "<lift>Hi</lift> <lift>A long sentence will overflow</lift>", Cut, 100, 0)]
        [TestCase("middle", "AB <lift>CDEFGHIJ</lift> and more.", Dots, 100, 0)]
        [TestCase("emptyCut", "<lift>ABC</lift>", Cut, 1, 0)]
        [TestCase("emptyDots", "<lift>ABC</lift>", Dots, 1, 0)]
        [TestCase("literalDots", "<lift>A…B</lift>", Normal, 680, 0)]
        [TestCase("br", "<lift>A<br>B</lift>", Normal, 680, 0)]
        [TestCase("sprite", "<lift>A<sprite=0>B</lift>", Normal, 680, 0)]
        [TestCase("emoji", "<lift>A\U0001F600B</lift>", Normal, 680, 0)]
        [TestCase("hidden", "<lift>ABC</lift>DEF", Normal, 680, 2)]
        [TestCase("control", "A\u0003<lift>B</lift>", Normal, 680, 0)]
        public void Probe(string name, string raw, TextOverflowModes mode, int width, int skip)
        {
            tmp.rectTransform.sizeDelta = new Vector2(width, mode == Normal ? 1200 : 34);
            tmp.overflowMode = mode;
            tmp.firstVisibleCharacter = skip;
            tmp.ComputeMarginSize();
            var input = tmp.ParseAuthoring(raw);
            var plan = TextInfoMarkupParser.Analyse(raw, input);
            var e = Project(plan, input);
            tmp.text = plan.FormalisedText;
            tmp.ForceMeshUpdate();
            Assert.That(tmp.text, Is.EqualTo(plan.FormalisedText));
            var layout = tmp.textInfo;
            var a = layout.characterInfo.Take(layout.characterCount).ToArray();
            bool old = true;
            try { plan.Bind(layout); }
            catch (ArgumentException) { old = false; }
            var blocks = plan.Model.Tree.Nodes.OfType<BlockNode>().Where(b => !(b is RootNode)
                && plan.Model.GetBinding(b) != null).Select(b => plan.Model.GetSpan(b)).ToArray();
            Assert.That(blocks.Length, Is.GreaterThan(0));
            int n = Align(e, a, mode, tmp.isTextTruncated, skip);
            if (name == "spriteShift" || name == "sprite")
            {
                for (int i = 0; i < a.Length; i++)
                {
                    var x = e[i];
                    var y = a[i];
                    if (x.spriteAsset != y.spriteAsset || x.spriteIndex != y.spriteIndex ||
                        x.elementType != y.elementType || x.index != y.index || x.stringLength != y.stringLength)
                        Debug.Log($"[BindProbe] metadata i={i} x={Describe(x)}/{x.elementType}/{x.spriteAsset?.name}/{x.spriteIndex} y={Describe(y)}/{y.elementType}/{y.spriteAsset?.name}/{y.spriteIndex}");
                }
                var wrong = a.ToArray();
                wrong[1].spriteIndex++;
                Assert.That(Align(e, wrong, mode, false, 0), Is.EqualTo(-1));
            }
            string spans = string.Join(",", blocks.Select(b => $"{b.StartIndex}-{b.EndIndex}=>{Math.Min(b.StartIndex,n)}-{Math.Min(b.EndIndex,n)}"));
            Debug.Log($"[BindProbe] {name} old={old} count={e.Length}/{a.Length} truncated={tmp.isTextTruncated} body={n} spans={spans} actual={string.Join(" ", a.Select(Describe))}");
            if (name == "control")
            {
                Assert.That(n, Is.EqualTo(-1));
                return;
            }
            Assert.That(n, Is.InRange(0, Math.Min(a.Length, e.Length)));
            string bound = string.Join("|", blocks.Select(b => new string(a
                .Take(Math.Min(n, b.EndIndex)).Skip(b.StartIndex).Select(c => c.character).ToArray())));
            switch (name)
            {
                case "adjacent": Assert.That(bound, Is.EqualTo("A|B")); break;
                case "basic": Assert.That(bound, Is.EqualTo("BC")); break;
                case "repeat": Assert.That(bound, Is.EqualTo("AA|AA")); break;
                case "unknown": Assert.That(bound, Is.EqualTo("Hello")); break;
                case "soft": Assert.That(bound, Is.EqualTo("Hel-loWorld")); break;
                case "nobreak": Assert.That(bound, Is.EqualTo("Hel\u00adloWorld")); break;
                case "nested": Assert.That(bound, Is.EqualTo("BCD|C")); break;
                case "fit": Assert.That(bound, Is.EqualTo("Bob")); break;
                case "cut": Assert.That(bound, Is.EqualTo("A long se")); break;
                case "dots": Assert.That(bound, Is.EqualTo("A long ")); break;
                case "past":
                case "emptyDots":
                case "emptyCut": Assert.That(bound, Is.Empty); break;
                case "middle":
                case "richDots": Assert.That(bound, Is.EqualTo("CD")); break;
                case "mixed": Assert.That(bound, Is.EqualTo("Hi|A long ")); break;
                case "literalDots": Assert.That(bound, Is.EqualTo("A…B")); break;
                case "br": Assert.That(bound, Is.EqualTo("A\nB")); break;
                case "hidden": Assert.That(bound, Is.EqualTo("\u200b\u200bC")); break;
                case "sprite":
                case "spriteShift":
                case "emoji":
                    Assert.That(bound.Length, Is.EqualTo(3));
                    Assert.That(a[1].elementType, Is.EqualTo(TMP_TextElementType.Sprite));
                    Assert.That(a[1].spriteAsset, Is.Not.Null);
                    break;
            }
            if (name == "past") Assert.That(blocks[0].StartIndex, Is.GreaterThanOrEqualTo(n));
            if (name == "cut" || name == "dots")
            {
                Assert.That(tmp.isTextTruncated, Is.True);
                Assert.That(n, Is.InRange(1, e.Length - 1));
            }
            if (name == "emptyCut" || name == "emptyDots")
            {
                Assert.That(tmp.isTextTruncated && a.Length == 0 && n == 0, Is.True);
                Assert.That(Align(e, a, mode, false, skip), Is.EqualTo(-1));
            }
            if (name == "soft") Assert.That(a[3].character, Is.EqualTo('-'));
            if (name == "literalDots") Assert.That(n, Is.EqualTo(3));
            if (name == "dots")
            {
                Assert.That(a.Length - n, Is.EqualTo(2));
                var forged = a.ToArray();
                forged[n].character = '!';
                Assert.That(Align(e, forged, mode, true, skip), Is.EqualTo(-1));
                Assert.That(Align(e, a, mode, false, skip), Is.EqualTo(-1));
            }
            if (name == "middle")
            {
                Assert.That(blocks[0].StartIndex, Is.LessThan(n));
                Assert.That(blocks[0].EndIndex, Is.GreaterThan(n));
            }
            if (name == "basic" || name == "repeat")
            {
                var wrong = a.ToArray();
                wrong[1].index++;
                Assert.That(Align(e, wrong, mode, false, 0), Is.EqualTo(-1));
                wrong = a.ToArray();
                wrong[1].stringLength++;
                Assert.That(Align(e, wrong, mode, false, 0), Is.EqualTo(-1));
                wrong = a.ToArray();
                wrong[1].character = 'Z';
                Assert.That(Align(e, wrong, mode, false, 0), Is.EqualTo(-1));
                Assert.That(Align(e, a.Take(1).ToArray(), mode, false, 0), Is.EqualTo(-1));
            }
        }

        // Candidate for a subset of TMP 3.0.9 layouts. No silent repair of unknown differences.
        private static int Align(TMP_CharacterInfo[] e, TMP_CharacterInfo[] a,
            TextOverflowModes mode, bool truncated, int first)
        {
            if (e.Any(c => c.character == '\u0003')) return -1;
            int n = a.Length;
            if (truncated)
            {
                if (mode != Cut && mode != Dots) return -1;
                if (n == 0) return e.Length > 0 ? 0 : -1;
                if (a[n - 1].character != '\u0003' ||
                    a[n - 1].elementType != TMP_TextElementType.Character) return -1;
                n--;
                if (mode == Dots && n > 0)
                {
                    if (a[n - 1].character != '\u2026' ||
                        a[n - 1].elementType != TMP_TextElementType.Character) return -1;
                    n--;
                }
                if (n >= e.Length) return -1;
            }
            else if (n != e.Length) return -1;
            for (int i = 0; i < n; i++)
            {
                var x = e[i];
                var y = a[i];
                if (x.index != y.index || x.stringLength != y.stringLength ||
                    x.elementType != y.elementType) return -1;
                // Diagnostic variant only. Production Bind still compares these on every element.
                if (y.elementType == TMP_TextElementType.Sprite &&
                    (x.spriteAsset != y.spriteAsset || x.spriteIndex != y.spriteIndex)) return -1;
                if (x.character == y.character) continue;
                if (y.elementType != TMP_TextElementType.Character) return -1;
                if (i < first && y.character == '\u200b') continue;
                if (x.character == '\u00ad' && y.character == '-' &&
                    i + 1 < a.Length && y.lineNumber < a[i + 1].lineNumber) continue;
                return -1;
            }
            return n;
        }
    }
}
