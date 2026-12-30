using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Profiling;

namespace TextPipeline.Postprocess
{
    /// <summary>Snapshots the TMP input stream before the formal layout reuses its arrays.</summary>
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
            return Analyse(source, authoringTextInfo.characterInfo, authoringTextInfo.characterCount);
        }

        internal static MarkupParsePlan Analyse(string source, TMP_CharacterInfo[] input, int count)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (input == null || (uint)count > (uint)input.Length)
                throw new ArgumentException("TMP character information is incomplete.", nameof(input));
            string stream;
            using (Extract.Auto())
            {
                var characters = new char[count];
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
            var expected = new CharacterFingerprint[model.CharacterCount];
            var formalised = Project(source, input, count, model.RemovedSpans, expected);
            return new MarkupParsePlan(model, formalised, expected);
        }

        internal static void ValidateLayout(TMP_TextInfo layout, string name)
        {
            if (layout == null) throw new ArgumentNullException(name);
            if (layout.characterInfo == null || layout.characterCount < 0 ||
                layout.characterCount > layout.characterInfo.Length)
                throw new ArgumentException("TMP character information is incomplete.", name);
        }

        private static string Project(string source, TMP_CharacterInfo[] input, int count,
            IReadOnlyList<InputSpan> removed, CharacterFingerprint[] expected)
        {
            var result = removed.Count == 0 ? null : new StringBuilder(source.Length);
            int previousEnd = 0, deleted = 0, read = 0, write = 0;
            for (int i = 0; i < removed.Count; i++)
            {
                var span = removed[i];
                if (span.StartIndex < read || span.Length <= 0 || span.EndIndex > count)
                    throw new ArgumentException($"Invalid marker span {span}.", nameof(input));

                // TMP may have consumed rich text between two visible characters. Such gaps
                // are fine between markers, but slicing across one inside a marker loses style.
                int start = input[span.StartIndex].index;
                int next = start;
                for (int j = span.StartIndex; j < span.EndIndex; j++)
                {
                    ref readonly var c = ref input[j];
                    if (start < previousEnd || c.index != next || c.stringLength <= 0 ||
                        c.index > source.Length - c.stringLength)
                        throw new ArgumentException(
                            $"Invalid TMP mapping for marker {span} at input {j}, source index {c.index}, " +
                            $"length {c.stringLength}, expected index {Math.Max(previousEnd, next)}.", nameof(input));
                    next = c.index + c.stringLength;
                }
                while (read < span.StartIndex)
                    expected[write++] = new CharacterFingerprint(in input[read++], deleted);
                read = span.EndIndex;
                result.Append(source, previousEnd, start - previousEnd);
                deleted += next - start;
                previousEnd = next;
            }
            while (read < count)
                expected[write++] = new CharacterFingerprint(in input[read++], deleted);
            return result == null ? source : result.Append(source, previousEnd, source.Length - previousEnd).ToString();
        }
    }

    internal readonly struct CharacterFingerprint
    {
        private readonly char character;
        private readonly TMP_TextElementType elementType;
        private readonly int stringLength;
        private readonly TMP_SpriteAsset spriteAsset;
        private readonly int spriteIndex;

        private readonly int formalIndex;

        internal CharacterFingerprint(in TMP_CharacterInfo c, int deleted)
        {
            formalIndex = c.index - deleted;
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

        internal bool IsTerminator => character == '\u0003';

        internal bool MatchesLayout(TMP_TextInfo layout, int i, int firstVisible)
        {
            ref readonly var c = ref layout.characterInfo[i];
            if (formalIndex != c.index || stringLength != c.stringLength || elementType != c.elementType)
                return false;
            // TMP reuses slots and can leave a previous sprite asset on ordinary characters.
            if (elementType == TMP_TextElementType.Sprite)
                return character == c.character && spriteAsset == c.spriteAsset && spriteIndex == c.spriteIndex;
            if (character == c.character) return true;
            if (i < firstVisible && c.character == '\u200B') return true;
            return character == '\u00AD' && c.character == '-' && i + 1 < layout.characterCount &&
                   c.lineNumber < layout.characterInfo[i + 1].lineNumber;
        }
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

        // Only the host that just generated this mesh can supply the layout's provenance.
        internal BoundDocument BindGenerated(TextPipelineUGUI label)
        {
            var layout = label.textInfo;
            TextInfoMarkupParser.ValidateLayout(layout, nameof(layout));
            if (label.text != FormalisedText)
                throw new InvalidOperationException("TMP text changed during formal layout.");
            int retained = layout.characterCount;
            if (label.isTextTruncated)
            {
                var mode = label.overflowMode;
                if (mode != TextOverflowModes.Truncate && mode != TextOverflowModes.Ellipsis)
                    throw new InvalidOperationException($"Unexpected TMP truncation in {mode} mode.");
                if (retained != 0)
                {
                    ConsumeSuffix('\u0003');
                    if (mode == TextOverflowModes.Ellipsis && retained != 0)
                        ConsumeSuffix('\u2026');
                }
                if (retained >= expected.Length)
                    throw new InvalidOperationException("TMP truncation did not remove any input.");
            }
            else if (retained != expected.Length)
                throw new InvalidOperationException("Unexpected TMP character count after formal layout.");

            int first = label.firstVisibleCharacter;
            for (int i = 0; i < expected.Length; i++)
            {
                if (expected[i].IsTerminator || (i < retained && !expected[i].MatchesLayout(layout, i, first)))
                    throw new InvalidOperationException($"Formal TMP character mismatch at index {i}.");
            }
            return new BoundDocument(Model, layout, retained);

            void ConsumeSuffix(char value)
            {
                ref readonly var c = ref layout.characterInfo[--retained];
                if (c.character != value || c.elementType != TMP_TextElementType.Character)
                    throw new InvalidOperationException("Unrecognized TMP truncation suffix.");
            }
        }
    }

    /// <summary>Live ranges remain valid only until TMP replaces or updates this layout.</summary>
    public sealed class BoundDocument
    {
        private readonly TMP_TextInfo layout;
        private readonly int retained;
        internal TMP_TextInfo Layout => layout;
        public SemanticModel Model { get; }
        public RootNode Root => Model.Tree.Root;

        internal BoundDocument(SemanticModel model, TMP_TextInfo layout) : this(model, layout, model.CharacterCount)
        {
        }

        internal BoundDocument(SemanticModel model, TMP_TextInfo layout, int retained)
        {
            Model = model;
            this.layout = layout;
            this.retained = retained;
        }

        public TextInfoRange GetRange(Node node)
        {
            var span = Model.GetSpan(node);
            return GetRange(span.StartIndex, span.EndIndex);
        }

        internal bool IsTruncated => retained < Model.CharacterCount;
        internal bool ContainsAnchor(int index) => !IsTruncated || index < retained;

        public TextInfoRange GetRange(int start, int end)
        {
            if (start < 0 || end < start || end > Model.CharacterCount)
                throw new ArgumentOutOfRangeException(nameof(end), "Range is outside the logical document.");
            return new TextInfoRange(layout, Math.Min(start, retained), Math.Min(end, retained));
        }
    }
}
