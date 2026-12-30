using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using Unity.Profiling;
using UnityEngine;

namespace TextPipeline.Postprocess
{
    /// <summary>One main-thread writer and frame driver per TMP host.</summary>
    internal sealed class Executor : IDisposable
    {
        private static readonly ProfilerMarker Execute = new("TextPipeline.Execute");
        private static readonly ProfilerMarker Upload = new("TextPipeline.UpdateVertexData");
        private readonly Action<TMP_TextInfo> _restore;
        private readonly Action<TMP_TextInfo> _submit;
        private readonly Func<UniTask> _nextFrame;
        private readonly Func<float> _deltaTime;
        private readonly Func<float, ExecutionFrame> _createFrame;
        private readonly Func<bool> _stopRequested;

        private ExecutionPlan _plan;
        private TextRenderState _render;
        internal EffectScaling Scaling { get; set; }
        private ExecutionStage _persistence;
        private ExecutionStage _appearance;
        private ExecutionStage _disappearance;
        private long _version;
        private bool _busy;
        private bool _disposed;
        private bool _skipping;
        private InterruptReason? _stop;

        internal Executor(Func<float, ExecutionFrame> createFrame = null)
            : this(_ => { }, TextRenderState.Upload, createFrame: createFrame) { }

        internal Executor(Action<TMP_TextInfo> restore, Action<TMP_TextInfo> submit,
            Func<UniTask> nextFrame = null, Func<float> deltaTime = null,
            Func<float, ExecutionFrame> createFrame = null)
        {
            _restore = restore ?? throw new ArgumentNullException(nameof(restore));
            _submit = submit ?? throw new ArgumentNullException(nameof(submit));
            _nextFrame = nextFrame ?? (() => UniTask.NextFrame());
            _deltaTime = deltaTime ?? (() => Time.deltaTime);
            _createFrame = createFrame ?? (delta => new ExecutionFrame(delta));
            _stopRequested = () => IsStopping || _render.Invalidated;
        }

        /// <summary>
        /// Defer layout and binding until the old writer is gone. A null plan denotes plain text.
        /// Finishes when active effects become idle or a newer request takes ownership.
        /// </summary>
        internal async UniTask RunAsync(Func<ExecutionPlan> write, bool replace = false, bool singleFrame = false)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(Executor));
            if (write == null) throw new ArgumentNullException(nameof(write));

            long version = ++_version;
            // A second switch during an exit supersedes the pending layout.
            replace |= singleFrame || _disappearance != null;
            if (_busy)
            {
                // Never dispose a sink or change TMP layout under its own callback.
                RequestStop(InterruptReason.Replace);
                await _nextFrame();
            }

            try
            {
                while (version == _version)
                {
                    _busy = true;
                    bool more;
                    try { more = Step(ref write, replace); }
                    finally
                    {
                        try { DrainInterrupts(); }
                        finally { _busy = false; }
                    }

                    if (singleFrame || !more || version != _version || (_plan == null && write == null)) return;
                    await _nextFrame();
                }
            }
            catch (Exception failure)
            {
                if (version == _version)
                {
                    try { Interrupt(InterruptReason.Replace); }
                    catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
                }
                throw;
            }
        }

        private bool Step(ref Func<ExecutionPlan> write, bool replace)
        {
            if (_plan != null && !_render.IsCurrent)
            {
                Release(InterruptReason.Replace);
                if (write == null || _stop.HasValue) return false;
            }

            if (write == null)
            {
                if (_plan == null || !IsPlaying) return false;
                Render(_deltaTime());
                return IsPlaying;
            }

            if (_plan != null)
            {
                if (!replace && AdvanceExit()) return true;
                Release(InterruptReason.Replace);
                if (_stop.HasValue && _stop != InterruptReason.Skip) return false;
            }

            _plan = write();
            write = null;
            if (_plan == null) return false;
            _render = new TextRenderState(_plan.TextInfo);
            _persistence = Stage(ExecutionMode.Persistence);
            _appearance = Stage(ExecutionMode.Appearance);
            if (!IsPlaying) return false;
            if (!IsStopping) Render(0f);
            return IsPlaying;
        }

        private bool AdvanceExit()
        {
            if (_disappearance == null)
            {
                _appearance.Interrupt(InterruptReason.Replace);
                if (_stop.HasValue && _stop != InterruptReason.Skip) return true;
                _disappearance = Stage(ExecutionMode.Disappearance);
                // Persistence may already have advanced this frame.
                return !_disappearance.IsFinished;
            }

            if (_disappearance.IsFinished) return false;
            Render(_deltaTime());
            // Present the final exit frame before another layout can replace it.
            return true;
        }

        private bool IsPlaying => !_persistence.IsFinished || !_appearance.IsFinished;
        private ExecutionStage Transition => _disappearance ?? _appearance;
        private bool IsStopping => _stop.HasValue &&
            (_stop != InterruptReason.Skip || Transition is { IsFinished: false });

        private ExecutionStage Stage(ExecutionMode mode) => new(mode, _plan[mode], _render);

        private void Render(float deltaTime, bool skipTransition = false)
        {
            using (Execute.Auto())
            {
                var frame = _createFrame(deltaTime);
                _render.Restore();
                _restore(_plan.TextInfo);
                if (!_stopRequested()) _persistence.Tick(frame, _stopRequested);
                if (!_stopRequested())
                {
                    if (skipTransition) Transition.Interrupt(InterruptReason.Skip);
                    else Transition.Tick(frame, _stopRequested);
                }
            }
            Submit();
        }

        private void Submit()
        {
            if (IsStopping) return;
            if (_render.IsCurrent)
            {
                if (Scaling != null && Scaling.useDynamicScaling)
                    _render.ScaleDisplacements(Scaling.referenceFontSize);
                using (Upload.Auto()) _submit(_plan.TextInfo);
            }
            else RequestStop(InterruptReason.Replace);
        }

        /// <summary>Re-upload the current frame without advancing sinks, clocks or method markers.</summary>
        internal bool Redraw()
        {
            if (_busy || _plan == null || !_render.IsCurrent) return false;
            _busy = true;
            try { _submit(_plan.TextInfo); }
            finally
            {
                try { DrainInterrupts(); }
                finally { _busy = false; }
            }
            return true;
        }

        internal void Interrupt(InterruptReason reason)
        {
            if (_disposed || (_skipping && reason == InterruptReason.Skip)) return;
            if (reason == InterruptReason.Destroy) _disposed = true;
            if (reason != InterruptReason.Skip) ++_version;
            RequestStop(reason);
            if (_busy) return;
            _busy = true;
            try { DrainInterrupts(); }
            finally { _busy = false; }
        }

        private void RequestStop(InterruptReason reason)
        {
            // Never let a nested skip downgrade a destructive interruption.
            if (!_stop.HasValue || _stop == InterruptReason.Skip ||
                reason == InterruptReason.Destroy || reason == InterruptReason.Disable)
                _stop = reason;
        }

        private void DrainInterrupts()
        {
            while (_stop.HasValue)
            {
                var reason = _stop.Value;
                _stop = null;
                if (_plan == null) continue;
                if (reason == InterruptReason.Skip && !_render.IsCurrent)
                    reason = InterruptReason.Replace;
                if (reason != InterruptReason.Skip)
                {
                    Release(reason);
                    continue;
                }

                if (Transition.IsFinished) continue;
                _skipping = true;
                try
                {
                    // Recompose Persistence on the skip frame without advancing its animation time.
                    Render(0f, skipTransition: true);
                }
                catch (Exception failure)
                {
                    if (!_stop.HasValue || _stop == InterruptReason.Skip) ++_version;
                    var cleanupReason = _stop ?? InterruptReason.Replace;
                    _stop = null;
                    try { Release(cleanupReason); }
                    catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
                    throw;
                }
                finally { _skipping = false; }
            }
        }

        private void Release(InterruptReason reason)
        {
            var plan = _plan;
            _plan = null;
            _render?.Dispose();
            _render = null;
            List<Exception> errors = null;
            Notify(_persistence);
            Notify(_appearance);
            Notify(_disappearance);
            _persistence = _appearance = _disappearance = null;
            try { plan.Dispose(); }
            catch (Exception e) { (errors ??= new List<Exception>()).Add(e); }
            if (errors != null) throw new AggregateException(errors);

            void Notify(ExecutionStage stage)
            {
                try { stage?.Interrupt(reason); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
        }

        public void Dispose() => Interrupt(InterruptReason.Destroy);
    }
}
