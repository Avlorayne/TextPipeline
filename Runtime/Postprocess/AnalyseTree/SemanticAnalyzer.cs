using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TextPipeline.Postprocess
{
    public static class SemanticAnalyzer
    {
        public static SemanticModel Analyse(SyntaxTree tree)
        {
            if (tree == null) throw new ArgumentNullException(nameof(tree));
            var removed = new List<InputSpan>();
            var bindings = new MarkupBinding[tree.Nodes.Count];
            var diagnostics = new List<MarkupParseDiagnostic>();
            int nextError = 0;

            foreach (var candidate in tree.Candidates)
            {
                // Merge ordinary text errors in input order. A candidate's own recovery error
                // belongs to the author only when the registry owns the complete tag name.
                while (nextError < tree.Diagnostics.Count &&
                       tree.Diagnostics[nextError].StartIndex < candidate.InputSpan.StartIndex)
                    diagnostics.Add(tree.Diagnostics[nextError++]);
                if (candidate.Diagnostic != null) nextError++;

                var type = candidate.Markup == null ? null : MarkupRegistry.LookupForType(candidate.Markup);
                if (type == null) continue;
                removed.Add(candidate.InputSpan);
                if (candidate.Diagnostic != null)
                    diagnostics.Add(candidate.Diagnostic);
                else if (candidate.Kind is CandidateKind.Opening or CandidateKind.Single)
                    bindings[candidate.Node.NodeId] = Bind(candidate, type, diagnostics);
            }

            while (nextError < tree.Diagnostics.Count) diagnostics.Add(tree.Diagnostics[nextError++]);
            return new SemanticModel(tree, bindings, removed, diagnostics);
        }

        private static MarkupBinding Bind(MarkupCandidate candidate, Type type, List<MarkupParseDiagnostic> diagnostics)
        {
            MarkupBinding Fail(MarkupParseErrorKind kind, string message)
            {
                var span = candidate.InputSpan;
                diagnostics.Add(new MarkupParseDiagnostic(kind, span.StartIndex, span.EndIndex, message));
                return null;
            }

            string markup = candidate.Markup;
            var marker = candidate.Node as SingleMarkerNode;
            var block = candidate.Node as BlockNode;
            string scopeText = marker != null ? marker.ScopeText : block.ScopeText;
            int scope = 0;
            if (scopeText != null && !int.TryParse(scopeText, NumberStyles.None, CultureInfo.InvariantCulture, out scope))
                return Fail(MarkupParseErrorKind.Contract, "scope 必须是 Int32 范围内的非负整数。");

            string modeText = marker != null ? marker.ModeText : block.ModeText;
            var mode = ExecutionMode.Persistence;
            if (modeText != null)
            {
                switch (modeText)
                {
                    case nameof(ExecutionMode.Persistence): break;
                    case nameof(ExecutionMode.Appearance): mode = ExecutionMode.Appearance; break;
                    case nameof(ExecutionMode.Disappearance): mode = ExecutionMode.Disappearance; break;
                    default: return Fail(MarkupParseErrorKind.Contract,
                        "mode 必须为 Appearance、Persistence 或 Disappearance。");
                }
            }

            string method = marker?.MethodName;
            IReadOnlyList<NamedValue> pairs;
            if (marker == null)
                pairs = block.Properties;
            else
            {
                if (!MarkupRegistry.HasMethod(markup, method))
                    return Fail(MarkupParseErrorKind.Contextual, $"标签 <{markup}> 未声明函数 \"{method}\"。");

                if (marker.Parameters.IsSingleValue)
                {
                    string name = MarkupRegistry.GetSingleParameterName(markup, method);
                    if (name == null)
                        return Fail(MarkupParseErrorKind.Contextual, $"函数 {markup}:{method} 不能使用无参数名的单值形式。");
                    pairs = new[] { new NamedValue(name, marker.Parameters.SingleValue) };
                }
                else
                    pairs = marker.Parameters.NamedValues;
            }

            var declarations = method == null
                ? MarkupRegistry.LookupForDeclaredProperties(markup)
                : MarkupRegistry.LookupForDeclaredParams(markup, method);
            var values = new KeyValuePair<string, object>[pairs.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string field = method == null ? "属性" : "参数";
            string target = method == null ? $"标签 <{markup}>" : $"函数 {markup}:{method}";
            for (int i = 0; i < pairs.Count; i++)
            {
                var pair = pairs[i];
                if (!seen.Add(pair.Name))
                    return Fail(MarkupParseErrorKind.Contextual, $"{field} \"{pair.Name}\" 重复出现。");

                MarkupDataType dataType;
                bool declared = method == null
                    ? MarkupRegistry.TryGetProperty(markup, pair.Name, out dataType)
                    : MarkupRegistry.TryGetParameter(markup, method, pair.Name, out dataType);
                if (!declared)
                    return Fail(MarkupParseErrorKind.Contextual, $"{target} 不接受{field} \"{pair.Name}\"。");

                object value = ConvertValue(dataType, pair.Value);
                if (value == null)
                    return Fail(MarkupParseErrorKind.Contract, $"{field} \"{pair.Name}\" 的值类型不匹配。");
                if (value is "" or false or 0 or 0f && declarations.Any(d => d.name == pair.Name && !d.allowDefault))
                    return Fail(MarkupParseErrorKind.Contract, $"{field} \"{pair.Name}\" 不允许使用默认值。");
                values[i] = new KeyValuePair<string, object>(pair.Name, value);
            }

            foreach (var declaration in declarations)
                if (!declaration.allowDefault && !seen.Contains(declaration.name))
                    return Fail(MarkupParseErrorKind.Contract, $"{target} 的{field} \"{declaration.name}\" 不允许省略。");

            return new MarkupBinding(type, scope, mode, values);
        }

        private static object ConvertValue(MarkupDataType type, ParsedValue value)
        {
            switch (type)
            {
                case MarkupDataType.String when value.Kind == ValueKind.String:
                    return value.Text;
                case MarkupDataType.Boolean when value.Kind == ValueKind.Boolean:
                    return value.Text == "true";
                case MarkupDataType.Int when value.Kind == ValueKind.Number:
                    if (int.TryParse(value.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                        out int integer)) return integer;
                    break;
                case MarkupDataType.Float when value.Kind == ValueKind.Number:
                    if (float.TryParse(value.Text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out float number) && !float.IsNaN(number) && !float.IsInfinity(number))
                        return number;
                    break;
            }
            return null;
        }
    }
}
