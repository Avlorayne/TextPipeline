using System;
using System.Collections.Generic;

namespace TextPipeline.Postprocess
{
    /// <summary>Advances one preordered stage synchronously. The executor owns frame timing.</summary>
    internal sealed class ExecutionStage
    {
        internal ExecutionContext Context { get; }
        internal bool IsInterrupted { get; private set; }
        internal bool IsFinished => IsInterrupted || Context.IsCompleted;

        internal ExecutionStage(ExecutionMode mode, IReadOnlyList<IExecutionUnit> segments, TextRenderState render = null)
        {
            Context = new ExecutionContext(mode, segments, render);
        }

        internal void Tick(float deltaTime) => Tick(new ExecutionFrame(deltaTime));

        internal void Tick(ExecutionFrame frame, Func<bool> stopRequested = null)
        {
            if (IsFinished) return;

            Context.Advance(frame);
            var units = Context.Segments;
            for (int i = 0; i < units.Count && !IsInterrupted; ++i)
            {
                if (stopRequested?.Invoke() == true) break;
                var unit = units[i];
                if (!Context.IsPending(unit)) continue;
                Context.ActiveUnit = unit;
                try { unit.Execute(Context); }
                finally { Context.ActiveUnit = null; }
            }
        }

        internal void Interrupt(InterruptReason reason)
        {
            if (IsFinished) return;

            IsInterrupted = true;
            List<Exception> errors = null;
            var units = Context.Segments;
            for (int i = 0; i < units.Count; ++i)
            {
                var unit = units[i];
                if (!Context.IsPending(unit)) continue;
                Context.ActiveUnit = reason == InterruptReason.Skip ? unit : null;
                try { unit.Interrupt(Context, reason); }
                catch (Exception e) { (errors ??= new List<Exception>()).Add(e); }
                finally { Context.ActiveUnit = null; }
            }

            if (errors != null) throw new AggregateException(errors);
        }
    }
}
