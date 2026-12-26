using NUnit.Framework;
using TextPipeline.Postprocess;

namespace TextPipeline.Editor.Tests
{
    public sealed class InstanceTreeBuilderTests
    {
        [Markup("instancea")]
        public sealed class InstanceASink : ITextSinkBase
        {
            public ITextPipeline TextPipeline { get; set; }

            [MarkupMethod("mark")]
            public void Mark() { }
        }

        [Markup("instanceb")]
        public sealed class InstanceBSink : ITextSinkBase
        {
            public ITextPipeline TextPipeline { get; set; }

            [MarkupMethod("mark")]
            public void Mark() { }
        }

        [SetUp]
        public void RegisterTestMarkups()
        {
            MarkupRegistry.RegisterMarkups(new[] { typeof(InstanceTreeBuilderTests).Assembly });
        }

        [Test]
        public void Build_BindsPostProcessorsAndAggregatesEveryBlockSignPost()
        {
            var document = MarkupTestLayout.Bind(
                "<instancea | scope=1><instancea:mark | scope=1>" +
                "<instanceb | scope=1><instanceb:mark | scope=1><instancea:mark | scope=1>" +
                "<instanceb:mark | scope=2></instanceb></instancea>" +
                "<instanceb | scope=1><instanceb:mark | scope=1></instanceb>");
            var outer = (BlockNode)document.Root.Children[0];
            var outerMarker = outer.Children[0];
            var inner = (BlockNode)outer.Children[1];
            var innerSharedTypeMarker = inner.Children[0];
            var innerOuterTypeMarker = inner.Children[1];
            var innerDifferentScopeMarker = inner.Children[2];
            var sibling = (BlockNode)document.Root.Children[1];
            var siblingMarker = sibling.Children[0];

            var tree = new InstanceTreeBuilder().Build(document);

            Assert.That(tree.GetProcessor(outer), Is.TypeOf<InstanceASink>());
            Assert.That(tree.GetProcessor(inner), Is.TypeOf<InstanceBSink>());
            Assert.That(tree.GetProcessor(innerDifferentScopeMarker), Is.TypeOf<InstanceBSink>());

            Assert.That(tree.GetProcessor(outerMarker), Is.SameAs(tree.GetProcessor(outer)));
            Assert.That(tree.GetProcessor(innerOuterTypeMarker), Is.SameAs(tree.GetProcessor(outer)));
            Assert.That(tree.GetProcessor(innerSharedTypeMarker), Is.SameAs(tree.GetProcessor(inner)));
            Assert.That(tree.GetProcessor(sibling), Is.SameAs(tree.GetProcessor(inner)));
            Assert.That(tree.GetProcessor(siblingMarker), Is.SameAs(tree.GetProcessor(inner)));
            Assert.That(tree.GetProcessor(innerDifferentScopeMarker), Is.Not.SameAs(tree.GetProcessor(inner)));

            CollectionAssert.AreEqual(new[]
            {
                tree.GetProcessor(inner),
                tree.GetProcessor(outer),
                tree.GetProcessor(innerDifferentScopeMarker)
            }, tree.GetSignPost(inner));
            CollectionAssert.AreEqual(new[]
            {
                tree.GetProcessor(outer),
                tree.GetProcessor(inner),
                tree.GetProcessor(innerDifferentScopeMarker)
            }, tree.GetSignPost(outer));
            CollectionAssert.AreEqual(new[] { tree.GetProcessor(sibling) }, tree.GetSignPost(sibling));
        }
    }
}
