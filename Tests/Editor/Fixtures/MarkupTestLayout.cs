using TMPro;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    internal static class MarkupTestLayout
    {
        internal static MarkupParsePlan Plan(string text) => TextInfoMarkupParser.Analyse(text, CreateTextInfo(text));

        internal static BoundDocument Bind(string input)
        {
            var plan = Plan(input);
            return plan.Bind(CreateTextInfo(plan.FormalisedText));
        }

        internal static TMP_TextInfo CreateTextInfo(string text)
        {
            var textInfo = new TMP_TextInfo
            {
                characterCount = text.Length,
                characterInfo = new TMP_CharacterInfo[text.Length]
            };
            for (int index = 0; index < text.Length; index++)
            {
                textInfo.characterInfo[index].character = text[index];
                textInfo.characterInfo[index].index = index;
                textInfo.characterInfo[index].stringLength = 1;
            }

            return textInfo;
        }

        internal static string GetText(TMP_TextInfo textInfo)
        {
            var characters = new char[textInfo.characterCount];
            for (int index = 0; index < characters.Length; index++)
                characters[index] = textInfo.characterInfo[index].character;

            return new string(characters);
        }

        internal static string GetText(TextInfoRange range)
        {
            var characters = new char[range.CharacterCount];
            int index = 0;
            foreach (TMP_CharacterInfo characterInfo in range)
                characters[index++] = characterInfo.character;

            return new string(characters);
        }
    }
}
