using System;
using System.Collections.Generic;
using TMPro;

namespace TextPipeline.Postprocess
{
    /// <summary>Bound units for a single layout. No syntax or routing state survives the build.</summary>
    internal sealed class ExecutionPlan : IDisposable
    {
        private readonly SinkContainer _instances;
        private readonly Dictionary<ExecutionMode, IReadOnlyList<IExecutionUnit>> _stages = new();

        internal TMP_TextInfo TextInfo { get; }

        internal ExecutionPlan(TMP_TextInfo textInfo, SinkContainer instances,
            Dictionary<ExecutionMode, List<IExecutionUnit>> stages)
        {
            TextInfo = textInfo;
            _instances = instances;
            foreach (var stage in stages)
                _stages.Add(stage.Key, stage.Value.AsReadOnly());
        }

        internal IReadOnlyList<IExecutionUnit> this[ExecutionMode mode] =>
            _stages.TryGetValue(mode, out var units) ? units : Array.Empty<IExecutionUnit>();

        public void Dispose() => _instances.Dispose();
    }
}
