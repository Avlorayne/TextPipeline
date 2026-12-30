using System;
using NUnit.Framework;
using TMPro;
using TextPipeline.Postprocess;
using UnityEngine;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    public sealed class TextInfoMarkupParserTests
    {
        [SetUp]
        public void SetUp() => MarkupRegistry.RegisterMarkups(new[] { GetType().Assembly });

        [Test]
        public void Bind_IndependentLiveLayoutsShareOnlyTheReadOnlyTree()
        {
            var plan = Plan("ab<wave:pause(0.5)>cd");
            var a = CreateTextInfo("abcd");
            var b = CreateTextInfo("abcd");
            var first = plan.Bind(a);
            var second = plan.Bind(b);
            var before = first.Root.Children[0];
            var after = first.Root.Children[2];
            Assert.That(first.Root, Is.SameAs(second.Root));
            Assert.That(GetText(first.GetRange(before)), Is.EqualTo("ab"));
            Assert.That(GetText(first.GetRange(after)), Is.EqualTo("cd"));
            first.GetRange(before).CharacterAt(0).character = 'A';
            first.GetRange(after).CharacterAt(0).character = 'C';
            Assert.Throws<ArgumentException>(() => plan.Bind(CreateTextInfo("axcd")));
            Assert.That(GetText(a), Is.EqualTo("AbCd"));
            Assert.That(GetText(second.GetRange(second.Root)), Is.EqualTo("abcd"));
            Assert.That(plan.Model.GetText(), Is.EqualTo("abcd"));
        }

        [Test]
        public void Analyse_UsesFirstLayoutAndPreservesRawRichTextAndShiftedIndices()
        {
            const string source = "<b>A</b><wave>B</wave>";
            var layout = CreateTextInfo("A<wave>B</wave>");
            layout.characterInfo[0].index = 3;
            for (int i = 1; i < layout.characterCount; i++) layout.characterInfo[i].index += 7;
            var plan = TextInfoMarkupParser.Analyse(source, layout);
            Assert.That(plan.FormalisedText, Is.EqualTo("<b>A</b>B"));
            Assert.That(plan.Model.GetText(), Is.EqualTo("AB"));
            Assert.That(plan.Model.GetSpan(plan.Root.Children[1]).ToString(), Is.EqualTo("[1,2)"));
            layout.characterCount = 2;
            layout.characterInfo[1].character = 'B';
            Assert.That(GetText(plan.Bind(layout).GetRange(plan.Root.Children[1])), Is.EqualTo("B"));
        }

        [Test]
        public void Analyse_PreservesUnknownTagsInFormalTextAndFingerprints()
        {
            var plan = Plan("<unknown><wave>Hello</wave></unknown>");
            Assert.That(plan.FormalisedText, Is.EqualTo("<unknown>Hello</unknown>"));
            var layout = CreateTextInfo(plan.FormalisedText);
            var document = plan.Bind(layout);
            Assert.That(GetText(document.GetRange(document.Model.Tree.Nodes[2])), Is.EqualTo("Hello"));
            Assert.That(GetText(document.GetRange(0, 9)), Is.EqualTo("<unknown>"));
            layout.characterInfo[23].character = 'X';
            Assert.Throws<ArgumentException>(() => plan.Bind(layout));
        }

        [Test]
        public void Analyse_EmptyBlocksAndAdjacentMarkersRetainNoPhantomCharacters()
        {
            var plan = Plan("<wave></wave><wave:pause(1)><wave:pause(2)>");
            Assert.That(plan.FormalisedText, Is.Empty);
            Assert.That(plan.Model.Diagnostics, Is.Empty);
            var document = plan.Bind(CreateTextInfo(""));
            Assert.That(document.Root.Children.Count, Is.EqualTo(3));
            foreach (var child in document.Root.Children)
                Assert.That(document.GetRange(child).CharacterCount, Is.Zero);
        }

        [Test]
        public void Analyse_ForeignMarkerNeedsNoContinuousSourceMapping()
        {
            const string source = "<ot<b>her>A</b></other>";
            var layout = CreateTextInfo("<other>A</other>");
            for (int i = 3; i < layout.characterCount; i++)
                layout.characterInfo[i].index += i < 8 ? 3 : 7;
            var plan = TextInfoMarkupParser.Analyse(source, layout);
            Assert.That(plan.FormalisedText, Is.EqualTo(source));
            Assert.That(plan.Model.RemovedSpans, Is.Empty);
            Assert.DoesNotThrow(() => plan.Bind(layout));
        }

        [Test]
        public void Analyse_RejectsDiscontinuousMarkerBeforeSlicing()
        {
            const string source = "<wa<b>ve>A</b></wave>";
            var first = CreateTextInfo("<wave>A</wave>");
            for (int i = 3; i < first.characterCount; i++)
                first.characterInfo[i].index += i < 7 ? 3 : 7;
            var error = Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse(source, first));
            Assert.That(error.Message, Does.Contain("[0,6)").And.Contain("source index 6"));
        }

        [TestCase(1, 0, 1)]
        [TestCase(1, 1, 0)]
        [TestCase(1, 1, -1)]
        [TestCase(0, -1, 1)]
        [TestCase(1, 1, int.MaxValue)]
        [TestCase(7, 5, 1)]
        public void Analyse_RejectsOverlappingAndInvalidMappings(int at, int index, int length)
        {
            const string source = "<wave>A</wave>";
            var first = CreateTextInfo(source);
            first.characterInfo[at].index = index;
            first.characterInfo[at].stringLength = length;
            Assert.Throws<ArgumentException>(() => TextInfoMarkupParser.Analyse(source, first));
        }

        [Test]
        public void Analyse_AllowsNonUnitLengthsAndSpriteCharacters()
        {
            var first = CreateTextInfo("<wave>A");
            first.characterInfo[1].stringLength = 2;
            for (int i = 2; i < first.characterCount; i++) first.characterInfo[i].index++;
            first.characterInfo[6].elementType = TMP_TextElementType.Sprite;
            first.characterInfo[6].spriteIndex = 3;
            first.characterInfo[6].stringLength = 10;
            var plan = TextInfoMarkupParser.Analyse("<wwave><sprite=3>", first);
            Assert.That(plan.FormalisedText, Is.EqualTo("<sprite=3>"));
            var second = CreateTextInfo("A");
            second.characterInfo[0] = first.characterInfo[6];
            second.characterInfo[0].index = 0;
            Assert.DoesNotThrow(() => plan.Bind(second));
        }

        [TestCase("character")]
        [TestCase("elementType")]
        [TestCase("stringLength")]
        [TestCase("spriteAsset")]
        [TestCase("spriteIndex")]
        public void Bind_RejectsEveryFingerprintMismatch(string field)
        {
            var plan = Plan("<wave>A</wave>");
            var layout = CreateTextInfo("A");
            ref var c = ref layout.characterInfo[0];
            TMP_SpriteAsset sprite = null;
            try
            {
                switch (field)
                {
                    case "character": c.character = 'X'; break;
                    case "elementType": c.elementType = TMP_TextElementType.Sprite; break;
                    case "stringLength": c.stringLength++; break;
                    case "spriteIndex": c.spriteIndex++; break;
                    case "spriteAsset": c.spriteAsset = sprite = ScriptableObject.CreateInstance<TMP_SpriteAsset>(); break;
                }
                Assert.That(() => plan.Bind(layout), Throws.ArgumentException.With.Message.Contains("index 0"));
            }
            finally
            {
                if (sprite != null) UnityEngine.Object.DestroyImmediate(sprite);
            }
        }

        [Test]
        public void Bind_RejectsCountBeforeComparingCharacters()
        {
            var plan = Plan("<wave>A</wave>");
            Assert.That(() => plan.Bind(CreateTextInfo("xy")), Throws.ArgumentException.With.Message.Contains("count"));
        }

        [Test]
        public void TextInfoRange_EnumeratesOnlyItsRangeAndSupportsRefMutation()
        {
            TMP_TextInfo textInfo = CreateTextInfo("abcd");
            var range = new TextInfoRange(textInfo, 1, 3);
            var characters = new char[range.CharacterCount];

            int index = 0;
            foreach (TMP_CharacterInfo characterInfo in range)
                characters[index++] = characterInfo.character;

            foreach (ref TMP_CharacterInfo characterInfo in range)
                characterInfo.character = char.ToUpperInvariant(characterInfo.character);

            Assert.That(new string(characters), Is.EqualTo("bc"));
            Assert.That(GetText(textInfo), Is.EqualTo("aBCd"));
        }
    }
}
