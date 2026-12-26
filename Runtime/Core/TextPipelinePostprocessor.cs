using System;
using System.Linq;
using TextPipeline.Postprocess;
using TMPro;
using Unity.Profiling;

namespace TextPipeline
{
    /// <summary>两种宿主共用的解析、实例生命周期和效果执行流程。</summary>
    internal sealed class TextPipelinePostprocessor
    {
        internal static readonly ProfilerMarker Preprocess = new("TextPipeline.Preprocess");
        private static readonly ProfilerMarker AuthoringLayout = new("TextPipeline.TMP.Authoring");
        private static readonly ProfilerMarker FormalLayout = new("TextPipeline.TMP.Formal");
        private static readonly ProfilerMarker Bind = new("TextPipeline.Bind");
        private static readonly ProfilerMarker Build = new("TextPipeline.Build");
        private static readonly ProfilerMarker PrepareSinks = new("TextPipeline.PrepareSinks");
        private static readonly ProfilerMarker Execute = new("TextPipeline.Execute");
        private static readonly ProfilerMarker Upload = new("TextPipeline.UpdateVertexData");

        private readonly InstanceTreeBuilder _instanceTreeBuilder = new();

        public SemanticModel LastAnalysis { get; internal set; }

        public void Process(ITextPipeline host, string authoringText, Action<string> setTextAndUpdate)
        {
            using (AuthoringLayout.Auto())
                setTextAndUpdate(authoringText);
            MarkupParsePlan plan = TextInfoMarkupParser.Analyse(authoringText, host.textMesh.textInfo);
            LastAnalysis = plan.Model;
            using (FormalLayout.Auto())
                setTextAndUpdate(plan.FormalisedText);
            BoundDocument document;
            using (Bind.Auto())
                document = plan.Bind(host.textMesh.textInfo);

            InstanceTree tree;
            using (Build.Auto())
                tree = _instanceTreeBuilder.Build(document);
            ITextSinkBase[] sinks;
            using (PrepareSinks.Auto())
            {
                sinks = SortSinks(tree.Sinks.ToArray());
                foreach (var sink in sinks)
                    sink.TextPipeline = host;
            }
            using (Execute.Auto())
            {
                foreach (var sink in sinks)
                    PostProcessorExecute.Execute(sink, tree);
            }

            using (Upload.Auto())
                host.textMesh.UpdateVertexData(TMP_VertexDataUpdateFlags.All);
        }

        internal static ITextSinkBase[] SortSinks(ITextSinkBase[] sinks)
        {
            if (sinks == null || sinks.Length == 0) return Array.Empty<ITextSinkBase>();
            var sinkOrder = TextPipelineSettings.Instance.TextSinks;
            var unconfiguredTypes = sinks
                .Where(sink => sink == null || !sinkOrder.ContainsKey(sink.GetType()))
                .Select(sink => sink?.GetType().FullName ?? "<null>")
                .Distinct()
                .ToArray();
            if (unconfiguredTypes.Length > 0)
                throw new InvalidOperationException(
                    "TextPipeline 解析到了未在 TextPipelineSettings 的 Sink Sequence 中配置的 Sink 类型：" +
                    string.Join(", ", unconfiguredTypes) +
                    "。请在 Project Settings > Text Pipeline 中添加这些类型并设置执行顺序。");
            return sinks.OrderBy(sink => sinkOrder[sink.GetType()]).ToArray();
        }
    }
}
