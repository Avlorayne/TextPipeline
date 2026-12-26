using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Profiling;

namespace TextPipeline.Postprocess
{
    /// <summary>Adapts the first real TMP layout to the parser, before TMP reuses its arrays.</summary>
    public static class TextInfoMarkupParser
    {
        private static readonly ProfilerMarker Extract = new("TextPipeline.Extract");
        private static readonly ProfilerMarker Parse = new("TextPipeline.Parse");
        private static readonly ProfilerMarker Semantic = new("TextPipeline.Semantic");
        private static readonly ProfilerMarker Formalise = new("TextPipeline.Formalise");

        public static MarkupParsePlan Analyse(string source, TMP_TextInfo authoringTextInfo)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            ValidateLayout(authoringTextInfo, nameof(authoringTextInfo));
            var input = authoringTextInfo.characterInfo;
            string stream;
            using (Extract.Auto())
            {
                var characters = new char[authoringTextInfo.characterCount];
                for (int i = 0; i < characters.Length; i++) characters[i] = input[i].character;
                stream = new string(characters);
            }
            SyntaxTree tree;
            using (Parse.Auto())
                tree = SyntaxParser.Parse(stream);
            SemanticModel model;
            using (Semantic.Auto())
                model = SemanticAnalyzer.Analyse(tree);

            using var sample = Formalise.Auto();
            var formalised = RemoveSourceSpans(source, authoringTextInfo, model.RemovedSpans);
            var expected = new CharacterFingerprint[model.CharacterCount];
            int read = 0, write = 0;
            foreach (var span in model.RemovedSpans)
            {
                while (read < span.StartIndex) expected[write++] = new CharacterFingerprint(in input[read++]);
                read = span.EndIndex;
            }
            while (read < stream.Length) expected[write++] = new CharacterFingerprint(in input[read++]);
            return new MarkupParsePlan(model, formalised, expected);
        }

        internal static void ValidateLayout(TMP_TextInfo layout, string name)
        {
            if (layout == null) throw new ArgumentNullException(name);
            if (layout.characterInfo == null || layout.characterCount < 0 ||
                layout.characterCount > layout.characterInfo.Length)
                throw new ArgumentException("TMP character information is incomplete.", name);
        }

        private static string RemoveSourceSpans(string source, TMP_TextInfo layout, IReadOnlyList<InputSpan> removed)
        {
            if (removed.Count == 0) return source;
            var raw = new (int start, int end)[removed.Count];
            int previousEnd = 0;
            for (int i = 0; i < removed.Count; i++)
            {
                var span = removed[i];
                if (span.StartIndex < 0 || span.Length <= 0 || span.EndIndex > layout.characterCount)
                    throw new ArgumentException($"Invalid marker span {span}.", nameof(layout));

                // TMP may have consumed rich text between two visible characters. Such gaps
                // are fine between markers, but slicing across one inside a marker loses style.
                int start = layout.characterInfo[span.StartIndex].index;
                int next = start;
                for (int j = span.StartIndex; j < span.EndIndex; j++)
                {
                    ref readonly var c = ref layout.characterInfo[j];
                    if (start < previousEnd || c.index != next || c.stringLength <= 0 ||
                        c.index > source.Length - c.stringLength)
                        throw new ArgumentException(
                            $"Invalid TMP mapping for marker {span} at input {j}, source index {c.index}, " +
                            $"length {c.stringLength}, expected index {Math.Max(previousEnd, next)}.", nameof(layout));
                    next = c.index + c.stringLength;
                }
                raw[i] = (start, next);
                previousEnd = next;
            }

            var result = new StringBuilder(source.Length);
            int from = 0;
            foreach (var span in raw)
            {
                result.Append(source, from, span.start - from);
                from = span.end;
            }
            return result.Append(source, from, source.Length - from).ToString();
        }
    }

    internal readonly struct CharacterFingerprint
    {
        private readonly char character;
        private readonly TMP_TextElementType elementType;
        private readonly int stringLength;
        private readonly TMP_SpriteAsset spriteAsset;
        private readonly int spriteIndex;

        internal CharacterFingerprint(in TMP_CharacterInfo c)
        {
            character = c.character;
            elementType = c.elementType;
            stringLength = c.stringLength;
            spriteAsset = c.spriteAsset;
            spriteIndex = c.spriteIndex;
        }

        // Source index changes when earlier markers disappear.
        internal bool Matches(in TMP_CharacterInfo c) =>
            character == c.character && elementType == c.elementType && stringLength == c.stringLength &&
            spriteAsset == c.spriteAsset && spriteIndex == c.spriteIndex;
    }

    public sealed class MarkupParsePlan
    {
        private readonly CharacterFingerprint[] expected;
        public SemanticModel Model { get; }
        public RootNode Root => Model.Tree.Root;
        public string FormalisedText { get; }

        internal MarkupParsePlan(SemanticModel model, string formalisedText, CharacterFingerprint[] expected)
        {
            Model = model;
            FormalisedText = formalisedText;
            this.expected = expected;
        }

        public BoundDocument Bind(TMP_TextInfo formalTextInfo)
        {
            TextInfoMarkupParser.ValidateLayout(formalTextInfo, nameof(formalTextInfo));
            if (formalTextInfo.characterCount != expected.Length)
                throw new ArgumentException("Formal TMP character count does not match the predicted count.",
                    nameof(formalTextInfo));

            for (int i = 0; i < expected.Length; i++)
                if (!expected[i].Matches(in formalTextInfo.characterInfo[i]))
                    throw new ArgumentException($"Formal TMP character mismatch at index {i}.", nameof(formalTextInfo));

            return new BoundDocument(Model, formalTextInfo);
        }
    }

    /// <summary>Live ranges remain valid only until TMP replaces or updates this layout.</summary>
    public sealed class BoundDocument
    {
        private readonly TMP_TextInfo layout;
        public SemanticModel Model { get; }
        public RootNode Root => Model.Tree.Root;

        internal BoundDocument(SemanticModel model, TMP_TextInfo layout)
        {
            Model = model;
            this.layout = layout;
        }

        public TextInfoRange GetRange(Node node)
        {
            var span = Model.GetSpan(node);
            return GetRange(span.StartIndex, span.EndIndex);
        }

        public TextInfoRange GetRange(int start, int end) => new(layout, start, end);
    }
}
