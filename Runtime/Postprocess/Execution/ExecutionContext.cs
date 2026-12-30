using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace TextPipeline.Postprocess
{
    /// <summary>Shared clock and completion state for one run of a lifecycle stage.</summary>
    public sealed class ExecutionContext
    {
        private readonly HashSet<IExecutionUnit> _pending = new(IdentityComparer<IExecutionUnit>.Instance);
        private readonly List<IExecutionUnit> _completed;
        private ExecutionFrame _frame;

        public ExecutionMode Mode { get; }
        public IReadOnlyList<IExecutionUnit> Segments { get; }
        public IReadOnlyList<IExecutionUnit> CompletedSegments { get; }
        /// <summary>Accumulated animation time for this stage.</summary>
        public float ElapsedTime { get; private set; }

        /// <summary>Animation time advanced on this tick.</summary>
        public float DeltaTime => _frame.RawDeltaTime * _frame.PlaybackSpeed;
        public int Iteration { get; private set; }
        public bool IsCompleted => _pending.Count == 0;

        private readonly TextRenderState _render;
        internal IExecutionUnit ActiveUnit { get; set; }

        internal ExecutionContext(ExecutionMode mode, IReadOnlyList<IExecutionUnit> segments,
            TextRenderState render = null)
        {
            if (segments == null) throw new ArgumentNullException(nameof(segments));
            _render = render;
            Mode = mode;
            var units = new IExecutionUnit[segments.Count];
            for (int i = 0; i < units.Length; ++i)
            {
                var unit = segments[i];
                if (unit?.Sink == null || !_pending.Add(unit))
                    throw new ArgumentException("Each unit must be bound and occur exactly once.", nameof(segments));
                units[i] = unit;
            }

            Segments = Array.AsReadOnly(units);
            _completed = new List<IExecutionUnit>(units.Length);
            CompletedSegments = _completed.AsReadOnly();
        }

        /// <summary>Returns false for a foreign or already completed unit.</summary>
        public bool TryComplete(IExecutionUnit unit)
        {
            if (unit == null || !_pending.Remove(unit)) return false;
            _completed.Add(unit);
            return true;
        }

        /// <summary>Persist selected channels for a local range of the currently executing segment.</summary>
        public void Freeze(TextSegment segment, TextChannels channels, int offset = 0, int? count = null)
        {
            if (segment == null) throw new ArgumentNullException(nameof(segment));
            if (_render == null || !ReferenceEquals(ActiveUnit, segment))
                throw new InvalidOperationException("Freeze requires the active text segment.");
            _render.Freeze(segment, channels, offset, count ?? (segment.CharacterCount - offset));
        }

        public bool IsPending(IExecutionUnit unit) => _pending.Contains(unit);

        internal void Advance(ExecutionFrame frame)
        {
            _frame = frame;
            ElapsedTime += DeltaTime;
            ++Iteration;
        }
    }

    internal readonly struct ExecutionFrame
    {
        internal readonly float RawDeltaTime;
        internal readonly float PlaybackSpeed;

        internal ExecutionFrame(float deltaTime, float playbackSpeed = 1f)
        {
            RawDeltaTime = deltaTime;
            PlaybackSpeed = playbackSpeed;
        }
    }

    internal sealed class IdentityComparer<T> : IEqualityComparer<T> where T : class
    {
        internal static readonly IdentityComparer<T> Instance = new();
        public bool Equals(T x, T y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
