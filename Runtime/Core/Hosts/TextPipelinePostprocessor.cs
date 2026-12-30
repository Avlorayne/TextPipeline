using System;
using Cysharp.Threading.Tasks;
using TextPipeline.Postprocess;
using Unity.Profiling;
using UnityEngine;

namespace TextPipeline
{
    [Serializable]
    internal sealed class EffectScaling
    {
        [Tooltip("按每个字符的实际字号与参考字号的比例缩放效果位移。")]
        public bool useDynamicScaling;
        [Min(0.01f), Tooltip("调试效果时使用的字号。此字号下保持原始位移。")]
        public float referenceFontSize = 40f;

        internal float ReferenceFontSize
        {
            get => referenceFontSize;
            set
            {
                if (!(value > 0f) || float.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(value), value,
                        "Reference font size must be finite and positive.");

                referenceFontSize = value;
            }
        }
    }

    /// <summary>Both hosts defer all layout writes until their own executor grants access.</summary>
    internal sealed class TextPipelinePostprocessor : IDisposable
    {
        internal static readonly ProfilerMarker Preprocess = new("TextPipeline.Preprocess");
        private static readonly ProfilerMarker AuthoringLayout = new("TextPipeline.TMP.Authoring");
        private static readonly ProfilerMarker FormalLayout = new("TextPipeline.TMP.Formal");
        private static readonly ProfilerMarker Bind = new("TextPipeline.Bind");
        private static readonly ProfilerMarker Build = new("TextPipeline.Build");

        private readonly Executor _executor;
        private long _request;
        private float _playbackSpeed = 1f;

        internal TextPipelinePostprocessor()
        {
            _executor = new Executor(deltaTime => new ExecutionFrame(deltaTime, _playbackSpeed));
        }

        internal float PlaybackSpeed
        {
            get => _playbackSpeed;
            set
            {
                if (value < 0f || float.IsNaN(value) || float.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Playback speed must be finite and non-negative.");

                _playbackSpeed = value;
            }
        }

        public void Process(ITextPipeline host, string authoringText, Action<string> setTextAndUpdate,
            bool withPostProcessing, EffectScaling scaling = null)
        {
            _executor.Scaling = scaling;
            long request = ++_request;
            var owner = (MonoBehaviour)host;
            bool preview = !Application.IsPlaying(owner) || !owner.isActiveAndEnabled;
            var task = _executor.RunAsync(Write, singleFrame: preview);
            // Preserve synchronous layout errors for the setter. Later failures go to UniTask.
            if (task.Status == UniTaskStatus.Pending) task.Forget();
            else task.GetAwaiter().GetResult();

            ExecutionPlan Write()
            {
                if (request != _request) return null;
                if (!withPostProcessing)
                {
                    setTextAndUpdate(authoringText);
                    return null;
                }

                var label = host as TextPipelineUGUI;
                bool lightweight = label != null && label.CanParseAuthoring;
                MarkupParsePlan plan;
                if (lightweight)
                {
                    int count;
                    using (AuthoringLayout.Auto())
                        count = label.ParseAuthoring(authoringText);
                    plan = TextInfoMarkupParser.Analyse(authoringText, label.textInfo.characterInfo, count);
                }
                else
                {
                    using (AuthoringLayout.Auto())
                        setTextAndUpdate(authoringText);
                    if (request != _request) return null;
                    plan = TextInfoMarkupParser.Analyse(authoringText, host.textMesh.textInfo);
                }
                using (FormalLayout.Auto())
                    setTextAndUpdate(plan.FormalisedText);
                if (request != _request || (lightweight && !label.CanBindGeneratedLayout)) return null;
                BoundDocument document;
                using (Bind.Auto())
                    document = lightweight ? plan.BindGenerated(label) : plan.Bind(host.textMesh.textInfo);
                if (!document.Model.HasBindings) return null;
                using (Build.Auto())
                    return ExecutionPlanBuilder.Build(document);
            }
        }

        internal bool Redraw() => _executor.Redraw();

        internal void Interrupt(InterruptReason reason)
        {
            if (reason != InterruptReason.Skip) ++_request;
            _executor.Interrupt(reason);
        }

        public void Dispose() => Interrupt(InterruptReason.Destroy);
    }
}
