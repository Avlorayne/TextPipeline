using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Routes bound ranges first, then creates sinks for the surviving units only.</summary>
    internal sealed class ExecutionPlanBuilder
    {
        private readonly BoundDocument _document;
        private readonly Dictionary<(Type, ExecutionMode), Receiver> _active = new();
        private readonly Dictionary<(Type, int, ExecutionMode), Receiver> _configs = new();
        private readonly List<List<Route>> _levels = new();
        private int _sourceOrder;

        private ExecutionPlanBuilder(BoundDocument document)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
        }

        internal static ExecutionPlan Build(BoundDocument document,
            Func<Type, ITextSink> create = null)
        {
            var builder = new ExecutionPlanBuilder(document);
            builder.Visit(document.Root, 0);
            return builder.Bind(create ?? CreateSink);
        }

        private static ITextSink CreateSink(Type type) => (ITextSink)Activator.CreateInstance(type);

        private void Visit(BlockNode parent, int depth)
        {
            var model = _document.Model;
            var body = model.GetSpan(parent);
            int cursor = body.StartIndex;
            foreach (var child in parent.Children)
            {
                var span = model.GetSpan(child);
                // Retained opening/closing tags and recovered text live between node spans.
                EmitText(cursor, span.StartIndex);
                if (!_document.ContainsAnchor(span.StartIndex)) return;
                cursor = span.EndIndex;

                var binding = model.GetBinding(child);
                if (child is BlockNode block)
                {
                    if (binding == null) Visit(block, depth);
                    else VisitEffect(block, binding, depth + 1);
                }
                else if (child is SingleMarkerNode marker && binding != null)
                {
                    var target = new Receiver(binding, binding.Mode, depth + 1, null);
                    Add(new Route(target, _sourceOrder++, _document.GetRange(marker), marker.MethodName));
                }
                else
                {
                    EmitText(span.StartIndex, span.EndIndex);
                }
            }

            EmitText(cursor, body.EndIndex);
        }

        private void VisitEffect(BlockNode block, MarkupBinding binding, int depth)
        {
            var mode = binding.Mode;
            var activeKey = (binding.SinkType, mode);
            var configKey = (binding.SinkType, binding.ScopeNum, mode);
            _active.TryGetValue(activeKey, out var previous);
            _configs.TryGetValue(configKey, out var inherited);
            var receiver = new Receiver(binding, mode, depth, inherited);
            _active[activeKey] = receiver;
            _configs[configKey] = receiver;

            Visit(block, depth);

            if (previous == null) _active.Remove(activeKey);
            else _active[activeKey] = previous;
            if (inherited == null) _configs.Remove(configKey);
            else _configs[configKey] = inherited;
        }

        private void EmitText(int start, int end)
        {
            if (start >= end || _active.Count == 0) return;
            var range = _document.GetRange(start, end);
            if (range.CharacterCount == 0) return;

            int order = _sourceOrder++;
            foreach (var receiver in _active.Values)
                Add(new Route(receiver, order, range, null));
        }

        private void Add(Route route)
        {
            int level = route.Target.Depth - 1;
            while (_levels.Count <= level) _levels.Add(new List<Route>());
            _levels[level].Add(route);
        }

        private ExecutionPlan Bind(Func<Type, ITextSink> create)
        {
            var instances = new SinkContainer(create);
            var stages = new Dictionary<ExecutionMode, List<IExecutionUnit>>();
            var defaults = new Dictionary<ITextSink, Dictionary<string, object>>(IdentityComparer<ITextSink>.Instance);
            try
            {
                // Stable per-depth order. Never group by instance; that would reorder overlapping effects.
                foreach (var level in _levels)
                foreach (var route in level)
                {
                    var target = route.Target;
                    var binding = target.Binding;
                    var sink = instances.GetOrCreate(binding.SinkType, binding.ScopeNum, target.Mode);
                    if (!stages.TryGetValue(target.Mode, out var units))
                        stages.Add(target.Mode, units = new List<IExecutionUnit>());

                    if (route.Method != null)
                    {
                        var invoke = MarkupRegistry.BindMethod(sink, route.Method, binding.Values);
                        units.Add(new MethodSegment(sink, route.Range.StartIndex, route.SourceOrder, invoke));
                    }
                    else
                    {
                        if (!defaults.TryGetValue(sink, out var initial))
                            defaults.Add(sink, initial = MarkupInject.Snapshot(sink));
                        units.Add(new TextSegment(sink, route.SourceOrder, target.Resolve(initial), route.Range));
                    }
                }

                return new ExecutionPlan(_document.Layout, instances, stages);
            }
            catch (Exception buildError)
            {
                try { instances.Dispose(); }
                catch (Exception cleanupError) { throw new AggregateException(buildError, cleanupError); }
                throw;
            }
        }

        private sealed class Receiver
        {
            internal readonly MarkupBinding Binding;
            internal readonly ExecutionMode Mode;
            internal readonly int Depth;
            private readonly Receiver _inherited;
            private Dictionary<string, object> _resolved;

            internal Receiver(MarkupBinding binding, ExecutionMode mode, int depth, Receiver inherited)
            {
                Binding = binding;
                Mode = mode;
                Depth = depth;
                _inherited = inherited;
            }

            internal Dictionary<string, object> Resolve(Dictionary<string, object> initial)
            {
                if (_resolved != null) return _resolved;
                var parent = _inherited?.Resolve(initial) ?? initial;
                if (Binding.Values.Count == 0) return _resolved = parent;
                _resolved = new Dictionary<string, object>(parent);
                foreach (var pair in Binding.Values) _resolved[pair.Key] = pair.Value;
                return _resolved;
            }
        }

        private readonly struct Route
        {
            internal readonly Receiver Target;
            internal readonly int SourceOrder;
            internal readonly TextInfoRange Range;
            internal readonly string Method;

            internal Route(Receiver target, int sourceOrder, TextInfoRange range, string method)
            {
                Target = target;
                SourceOrder = sourceOrder;
                Range = range;
                Method = method;
            }
        }
    }
}
