using System;
using System.Text;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Runtime.Tests
{
    public sealed class TextUpdateBindingTests : TextUpdateFixture
    {
        [Markup("capture")]
        public sealed class CaptureSink : ITextSink
        {
            public static readonly StringBuilder Output = new();
            public static int Calls;
            public ITextPipeline TextPipeline { get; set; }

            [MarkupMethod("mark")]
            public void Mark() => Output.Append('|');

            public void PostProcess(TextSegment[] segments)
            {
                Calls++;
                foreach (var step in segments)
                    step.DoEffect(this, range =>
                    {
                        Assert.Greater(range.CharacterCount, 0);
                        for (int i = 0; i < range.CharacterCount; i++)
                        {
                            ref var c = ref range.CharacterAt(i);
                            Output.Append(c.elementType == TMP_TextElementType.Sprite ? '#' : c.character);
                        }
                    });
            }
        }

        private TextPipelineUGUI Label()
        {
            Register("sinkSequenceTypeNames", typeof(CaptureSink));
            var tmp = (TextPipelineUGUI)CreateHost(true);
            tmp.enableWordWrapping = true;
            tmp.spriteAsset = Resources.Load<TMP_SpriteAsset>("Sprite Assets/EmojiOne");
            CaptureSink.Output.Clear();
            CaptureSink.Calls = 0;
            return tmp;
        }

        [TestCase("<unknown><capture>Hello</capture></unknown>", "Hello")]
        [TestCase("<b>A<capture>B<capture>C</capture>D</capture>E</b>", "BCD")]
        [TestCase("AA<capture>AA</capture>AA<capture>AA</capture>", "AAAA")]
        [TestCase("<capture>A<br>B</capture>", "A\nB")]
        [TestCase("<capture>A…B</capture><capture:mark>", "A…B|")]
        [TestCase("<capture>A<sprite=0>B</capture>abcdefghijk", "A#B")]
        [TestCase("<capture>Hel\u00adloWorld</capture>A", "Hel-loWorld", 48)]
        [TestCase("<capture>ABC</capture>DEF", "\u200B\u200BC", 680, 2)]
        public void ReadsActualCharacterSlots(string source, string expected, int width = 680, int first = 0)
        {
            var tmp = Label();
            if (source.Contains("<sprite") && tmp.spriteAsset == null) Assert.Ignore("Requires EmojiOne.");
            tmp.rectTransform.sizeDelta = new Vector2(width, 1200);
            tmp.firstVisibleCharacter = first;
            tmp.SetOriginalText(source);
            Assert.AreEqual(expected, CaptureSink.Output.ToString());
        }

        [TestCase(TextOverflowModes.Ellipsis, 100, "AB <capture>CDEFGHIJ</capture> and more.", "CD")]
        [TestCase(TextOverflowModes.Ellipsis, 100, "A long sentence before <capture>A</capture> and more.", "")]
        [TestCase(TextOverflowModes.Ellipsis, 100, "<capture:mark>AB CD<capture:mark>EFGHIJ and more.", "|")]
        [TestCase(TextOverflowModes.Truncate, 100, "<capture>A long sentence will overflow</capture>", "A long se")]
        [TestCase(TextOverflowModes.Truncate, 1, "<capture>ABC</capture>", "")]
        [TestCase(TextOverflowModes.Ellipsis, 1, "<capture>ABC</capture>", "")]
        public void OnlyRetainedContentExecutes(TextOverflowModes mode, int width, string source, string expected)
        {
            var tmp = Label();
            tmp.rectTransform.sizeDelta = new Vector2(width, 34);
            tmp.overflowMode = mode;
            tmp.SetOriginalText(source);
            Assert.IsTrue(tmp.isTextTruncated);
            Assert.AreEqual(expected, CaptureSink.Output.ToString());
            if (expected.Length == 0) Assert.Zero(CaptureSink.Calls);
        }

        [TestCase("index"), TestCase("length"), TestCase("character"), TestCase("count"), TestCase("sprite")]
        public void RejectsUnexpectedLayoutBeforeEffects(string field)
        {
            var tmp = Label();
            if (field == "sprite" && tmp.spriteAsset == null) Assert.Ignore("Requires EmojiOne.");
            tmp.OnPreRenderText += info =>
            {
                ref var c = ref info.characterInfo[0];
                switch (field)
                {
                    case "index": c.index++; break;
                    case "length": c.stringLength++; break;
                    case "character": c.character = 'B'; break;
                    case "count": info.characterCount--; break;
                    case "sprite": c.spriteIndex++; break;
                }
            };
            string content = field == "sprite" ? "<sprite=0>" : "AA";
            Assert.Throws<InvalidOperationException>(() => tmp.SetOriginalText("<capture>" + content + "</capture>"));
            Assert.Zero(CaptureSink.Calls);
        }

        [Test]
        public void ReentrantUpdateDoesNotExecuteObsoleteEffects()
        {
            var tmp = Label();
            void Replace(TMP_TextInfo _)
            {
                tmp.OnPreRenderText -= Replace;
                tmp.SetOriginalText("<capture>next</capture>");
            }
            tmp.OnPreRenderText += Replace;
            tmp.SetOriginalText("<capture>old</capture>");
            Assert.Zero(CaptureSink.Calls);
            tmp.Refresh();
            Assert.AreEqual("next", CaptureSink.Output.ToString());
        }

        [Test]
        public void ReusedMeshDoesNotLeakCharactersAcrossEmptyUpdates()
        {
            var tmp = Label();
            tmp.SetOriginalText("Some previous content");
            tmp.SetOriginalText("<capture:mark>");
            Assert.Zero(tmp.textInfo.characterCount);
            tmp.SetOriginalText("<capture>A</capture>");
            Assert.AreEqual("|A", CaptureSink.Output.ToString());
        }
    }
}
