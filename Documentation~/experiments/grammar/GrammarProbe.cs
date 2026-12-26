namespace TextPipeline.Postprocess
{
    using static MarkupGrammar;

    // Used only in the generated Editor experiment. All cached results belong to one input.
    public sealed class GrammarProbe
    {
        public enum Mode { Record, Live, All, Name, Tail, Closing, Simple }

        private readonly string text;
        private readonly Mode mode;
        private readonly Result<ParsedTag>[] tails;
        private readonly Result<char>[] closings;
        private readonly Result<string>[] names;
        private int simpleEnd;

        public GrammarProbe(string text, Mode mode)
        {
            this.text = text;
            this.mode = Mode.Record;
            tails = new Result<ParsedTag>[text.Length + 1];
            closings = new Result<char>[text.Length + 1];
            names = new Result<string>[text.Length + 1];
            Parse();
            this.mode = mode;
        }

        public SyntaxTree Parse() => ProbeParser.Parse(text, this);

        internal Result<string> Name(TextSpan input)
        {
            int i = input.Position.Absolute;
            if (mode is Mode.All or Mode.Name) return names[i];
            if (mode == Mode.Simple)
            {
                simpleEnd = SimpleEnd(i);
                if (simpleEnd > 0)
                {
                    int length = simpleEnd - 1 - i;
                    return Result.Value(text.Substring(i, length), input, input.Skip(length));
                }
            }
            var result = MarkupGrammar.Name(input);
            if (mode == Mode.Record) names[i] = result;
            return result;
        }

        internal Result<ParsedTag> TagTail(TextSpan input)
        {
            int i = input.Position.Absolute;
            if (mode is Mode.All or Mode.Tail) return tails[i];
            if (mode == Mode.Simple && simpleEnd == i + 1)
            {
                var block = new ParsedTag(Array.Empty<NamedValue>(), null, ParsedParameters.None, null);
                return Result.Value(block, input, input.Skip(1));
            }
            var result = MarkupGrammar.TagTail(input);
            if (mode == Mode.Record) tails[i] = result;
            return result;
        }

        internal Result<char> BlockEnd(TextSpan input)
        {
            int i = input.Position.Absolute;
            if (mode is Mode.All or Mode.Closing) return closings[i];
            if (mode == Mode.Simple && simpleEnd == i + 1)
                return Result.Value('>', input, input.Skip(1));
            var result = MarkupGrammar.BlockEnd(input);
            if (mode == Mode.Record) closings[i] = result;
            return result;
        }

        // Deliberately conservative. Whitespace, attributes, scopes and errors fall back.
        private int SimpleEnd(int i)
        {
            if (i == text.Length || text[i] < 'a' || text[i] > 'z') return -1;
            while (++i < text.Length)
            {
                char c = text[i];
                if (c == '>') return i + 1;
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-'))
                    return -1;
            }
            return -1;
        }
    }
}
