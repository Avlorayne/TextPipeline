using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class TextSegmentSchedulingTests
    {
        [Markup("schedule")]
        public sealed class SchedulingSink : TextSink
        {
            [MarkupProperty("label", MarkupDataType.String)]
            public string Label { get; set; } = "default";

            public bool Serial;
            public readonly List<string> Events = new();
            private readonly HashSet<TextSegment> _started = new();

            [MarkupMethod("tick")]
            public void Tick() => Events.Add("tick");

            private bool Ready(IExecutionUnit target, ExecutionContext context) =>
                !Serial || !context.Segments.Any(unit => unit.Sink == this &&
                    unit.SourceOrder < target.SourceOrder && context.IsPending(unit));

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                if (!Ready(segment, context)) return;
                Events.Add((string)segment.Config["label"]);
                if (!_started.Add(segment)) context.TryComplete(segment);
            }

            public override void Execute(MethodSegment segment, ExecutionContext context)
            {
                if (Ready(segment, context)) base.Execute(segment, context);
            }
        }

        [OneTimeSetUp]
        public void Register() => MarkupRegistry.RegisterMarkups(new[] { typeof(SchedulingSink).Assembly });

        [TestCase(true, "A,A,tick,B,B")]
        [TestCase(false, "A,tick,B,A,B")]
        public void SinkControlsProgress_WithoutSharingMutableProperties(bool serial, string sequence)
        {
            var document = MarkupTestLayout.Bind("<schedule:label=\"A\">A</schedule><schedule:tick>" +
                                                 "<schedule:label=\"B\">B</schedule>");
            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            var sink = (SchedulingSink)units[0].Sink;
            sink.Serial = serial;
            var stage = new ExecutionStage(ExecutionMode.Persistence, units);
            for (int i = 0; i < 5; ++i) stage.Tick(.1f);
            Assert.That(stage.IsFinished, Is.True);
            Assert.That(sink.Label, Is.EqualTo("default"));
            Assert.That(string.Join(",", sink.Events), Is.EqualTo(sequence));
        }

        [Test]
        public void NestedMarker_WaitsForEarlierContentDespiteBreadthFirstOrder()
        {
            var document = MarkupTestLayout.Bind("<schedule:label=\"outer\"><schedule:label=\"inner\">" +
                                                 "A</schedule><schedule:tick>B</schedule>");
            using var plan = ExecutionPlanBuilder.Build(document);
            var units = plan[ExecutionMode.Persistence];
            var sink = (SchedulingSink)units[0].Sink;
            sink.Serial = true;
            var stage = new ExecutionStage(ExecutionMode.Persistence, units);
            for (int i = 0; i < 6; ++i) stage.Tick(.1f);
            Assert.That(stage.IsFinished, Is.True);
            Assert.That(string.Join(",", sink.Events), Is.EqualTo("inner,inner,tick,outer,outer"));
        }
    }
}
