using System;
using System.Linq;
using Superpower;
using Superpower.Model;
using Superpower.Parsers;

namespace TextPipeline.Postprocess
{
    internal static class MarkupGrammar
    {
        private static readonly TextParser<Unit> WhiteSpace = Character.WhiteSpace.IgnoreMany();

        // Match the source span once instead of accumulating characters and rebuilding the name.
        private static readonly TextParser<char> NameCharacter = Character.Matching(
            c => char.IsLower(c) || char.IsDigit(c) || c is '_' or '-', "name character");

        internal static readonly TextParser<string> Name = Span.MatchedBy(
            Character.Lower.IgnoreThen(NameCharacter.IgnoreMany())).Select(s => s.ToStringValue());

        private static readonly TextParser<TextSpan> Digits = Span.WithAll(char.IsDigit);

        private static readonly TextParser<string> Number = Span.MatchedBy(
            Character.EqualTo('-').OptionalOrDefault('\0')
                .IgnoreThen(Digits)
                .IgnoreThen(Character.EqualTo('.').IgnoreThen(Digits).OptionalOrDefault(default)))
            .Select(s => s.ToStringValue());

        private static readonly TextParser<char> EscapedStringCharacter = Character.EqualTo('\\')
            .IgnoreThen(Character.In('"', '\\'));

        private static readonly TextParser<char> StringCharacter = EscapedStringCharacter.Try()
            .Or(Character.ExceptIn('"', '\\'));

        private static readonly TextParser<ParsedValue> StringValue =
            from openingQuote in Character.EqualTo('"')
            from characters in StringCharacter.Many()
            from closingQuote in Character.EqualTo('"')
            select new ParsedValue(ValueKind.String, new string(characters.ToArray()));

        private static readonly TextParser<ParsedValue> Value = StringValue
            .Or(Number.Select(value => new ParsedValue(ValueKind.Number, value)))
            .Or(Span.EqualTo("true").Value(new ParsedValue(ValueKind.Boolean, "true")))
            .Or(Span.EqualTo("false").Value(new ParsedValue(ValueKind.Boolean, "false")));

        private static readonly TextParser<string> NameToken = Token(Name);
        // Mode literals are lowercase; allow an initial capital here so SemanticAnalyzer reports a Contract error.
        private static readonly TextParser<string> ModeToken = Token(Span.MatchedBy(
            Character.Matching(char.IsLetter, "mode name").IgnoreThen(NameCharacter.IgnoreMany()))
            .Select(s => s.ToStringValue()));
        private static readonly TextParser<ParsedValue> ValueToken = Token<ParsedValue>(ReadValue);
        private static readonly TextParser<string> IntegerToken = Token(Digits.Select(s => s.ToStringValue()));
        private static readonly TextParser<char> Colon = Token(Character.EqualTo(':'));
        private static readonly TextParser<char> Comma = Token(Character.EqualTo(','));
        private static readonly TextParser<char> EqualsSign = Token(Character.EqualTo('='));
        private static readonly TextParser<char> Pipe = Token(Character.EqualTo('|'));
        private static readonly TextParser<char> LeftParenthesis = Token(Character.EqualTo('('));
        private static readonly TextParser<char> RightParenthesis = Token(Character.EqualTo(')'));
        private static readonly TextParser<char> RightAngle = Character.EqualTo('>');

        private static readonly TextParser<NamedValue> Property =
            from name in NameToken
            from equalsSign in EqualsSign
            from value in ValueToken
            select new NamedValue(name, value);

        private static readonly TextParser<string> MemberName = Colon.IgnoreThen(NameToken);
        private static readonly TextParser<ParsedValue> FirstPropertyValue = EqualsSign.IgnoreThen(ValueToken);
        private static readonly TextParser<NamedValue[]> MoreProperties = Comma.IgnoreThen(Property).Many();

        private static readonly TextParser<NamedValue> NamedParameter =
            from name in NameToken
            from colon in Colon
            from value in ValueToken
            select new NamedValue(name, value);

        private static readonly TextParser<NamedValue[]> NamedParameterList = NamedParameter
            .AtLeastOnceDelimitedBy(Comma)
            .Select(values => values.ToArray());

        private static readonly TextParser<ParsedParameters> Parameters =
            from openingParenthesis in LeftParenthesis
            from parameters in NamedParameterList.Try()
                .Select(values => ParsedParameters.Named(values))
                .Or(ValueToken.Select(value => ParsedParameters.Single(value)))
            from closingParenthesis in RightParenthesis
            select parameters;

        private static readonly TextParser<string> OptionName =
            from pipe in Pipe
            from name in NameToken
            from equalsSign in EqualsSign
            select name;

        internal static readonly TextParser<char> BlockEnd = WhiteSpace.IgnoreThen(RightAngle);

        // The candidate scanner has already consumed '<' or '</' and matched the name.
        // After ': name', only '=' can introduce a property. A failed value cannot be a method.
        internal static Result<ParsedTag> TagTail(TextSpan input)
        {
            var rest = WhiteSpace(input).Remainder;
            var properties = Array.Empty<NamedValue>();
            string method = null;
            var parameters = ParsedParameters.None;
            string scope = null;
            string mode = null;

            if (StartsWith(rest, ':'))
            {
                var member = MemberName(rest);
                if (!member.HasValue) return Result.CastEmpty<string, ParsedTag>(member);
                rest = member.Remainder;
                if (StartsWith(rest, '='))
                {
                    var first = FirstPropertyValue(rest);
                    if (!first.HasValue) return Result.CastEmpty<ParsedValue, ParsedTag>(first);
                    var more = MoreProperties(first.Remainder);
                    if (!more.HasValue) return Result.CastEmpty<NamedValue[], ParsedTag>(more);
                    properties = new NamedValue[1 + more.Value.Length];
                    properties[0] = new NamedValue(member.Value, first.Value);
                    more.Value.CopyTo(properties, 1);
                    rest = more.Remainder;
                }
                else
                {
                    method = member.Value;
                    if (StartsWith(rest, '('))
                    {
                        var args = Parameters(rest);
                        if (!args.HasValue) return Result.CastEmpty<ParsedParameters, ParsedTag>(args);
                        parameters = args.Value;
                        rest = args.Remainder;
                    }
                }
            }

            while (StartsWith(rest, '|'))
            {
                var option = OptionName(rest);
                if (!option.HasValue) return Result.CastEmpty<string, ParsedTag>(option);
                bool isScope = option.Value == "scope";
                // Leave unknown or repeated options at the pipe for normal syntax recovery.
                if (isScope ? scope != null : option.Value != "mode" || mode != null) break;
                var parsed = (isScope ? IntegerToken : ModeToken)(option.Remainder);
                if (!parsed.HasValue) return Result.CastEmpty<string, ParsedTag>(parsed);
                if (isScope) scope = parsed.Value;
                else mode = parsed.Value;
                rest = parsed.Remainder;
            }

            var end = RightAngle(rest);
            if (!end.HasValue) return Result.CastEmpty<char, ParsedTag>(end);
            return Result.Value(new ParsedTag(properties, method, parameters, scope, mode), input, end.Remainder);
        }

        private static bool StartsWith(TextSpan input, char c) => !input.IsAtEnd && input[0] == c;

        private static Result<ParsedValue> ReadValue(TextSpan input)
        {
            var result = Value(input);
            if (!result.HasValue) return result;
            var span = new InputSpan(input.Position.Absolute, result.Remainder.Position.Absolute);
            return Result.Value(new ParsedValue(result.Value.Kind, result.Value.Text, span), input, result.Remainder);
        }

        private static TextParser<T> Token<T>(TextParser<T> parser)
        {
            return input =>
            {
                var result = parser(input);
                if (!result.HasValue) return result;
                return Result.Value(result.Value, input, WhiteSpace(result.Remainder).Remainder);
            };
        }

        internal readonly struct ParsedTag
        {
            public readonly NamedValue[] Properties;
            public readonly string Method;
            public readonly ParsedParameters Parameters;
            public readonly string ScopeText;
            public readonly string ModeText;

            public ParsedTag(NamedValue[] properties, string method, ParsedParameters parameters, string scopeText,
                string modeText = null)
            {
                Properties = properties;
                Method = method;
                Parameters = parameters;
                ScopeText = scopeText;
                ModeText = modeText;
            }
        }
    }
}
