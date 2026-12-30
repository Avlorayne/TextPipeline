using NUnit.Framework;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class MarkupRegistryTests
    {
        [Markup("type")]
        private sealed class TextTyper : TextSink
        {
            [MarkupProperty("speed", MarkupDataType.Float)]
            public float Speed { get; set; } = 0.15f;

            public float LastDelay { get; private set; }

            [MarkupMethod("delay")]
            public void Delay([MarkupParam("seconds", MarkupDataType.Float, false)] float seconds)
            {
                LastDelay = seconds;
            }
        }

        [SetUp]
        public void RegisterTemplateMarkup()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(TextTyper).Assembly });
        }

        [Test]
        public void Declaration_ExposesRegisteredMetadata()
        {
            var declaration = MarkupRegistry.Find("type");
            Assert.That(declaration.SinkType, Is.EqualTo(typeof(TextTyper)));
            Assert.That(declaration.Properties.Count, Is.EqualTo(1));
            var speed = declaration.FindProperty("speed").Value;
            Assert.That(speed.DataType, Is.EqualTo(MarkupDataType.Float));
            Assert.That(speed.AllowDefault, Is.True);
            var delay = declaration.FindMethod("delay").Value;
            Assert.That(delay.SingleParameterName, Is.EqualTo("seconds"));
            var seconds = delay.FindParameter("seconds").Value;
            Assert.That(seconds.DataType, Is.EqualTo(MarkupDataType.Float));
            Assert.That(seconds.AllowDefault, Is.False);
        }

        [Test]
        public void CachedDelegates_GetSetAndInvoke()
        {
            var sink = new TextTyper();
            var declaration = MarkupRegistry.Find(typeof(TextTyper));
            var speed = declaration.FindProperty("speed").Value;
            Assert.That(speed.Getter(sink), Is.EqualTo(0.15f));
            speed.Setter(sink, 0.5f);
            Assert.That(sink.Speed, Is.EqualTo(0.5f));
            declaration.FindMethod("delay").Value.Invoke(sink, new object[] { 1.25f });
            Assert.That(sink.LastDelay, Is.EqualTo(1.25f));
        }

        [Test]
        public void RepeatedRegistration_ReplacesBatchWithoutDuplicatingMembers()
        {
            var previous = MarkupRegistry.Find("type");
            var assembly = typeof(TextTyper).Assembly;
            MarkupRegistry.RegisterMarkups(new[] { assembly, assembly });
            var current = MarkupRegistry.Find(typeof(TextTyper));
            Assert.That(current, Is.Not.SameAs(previous));
            Assert.That(current.Properties.Count, Is.EqualTo(1));
        }
    }
}
