using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TextPipeline.Postprocess;
using UnityEngine;
using UnityEngine.TestTools;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    namespace TypeFinderFixtures
    {
        internal abstract class AbstractFixtureBase { }
        internal class DirectChild : AbstractFixtureBase { }
        internal abstract class StillAbstractChild : AbstractFixtureBase { }
        internal class OpenGenericChild<T> : AbstractFixtureBase { }

        namespace Nested
        {
            internal sealed class SubNamespaceChild : AbstractFixtureBase { }
        }
    }

    /// <summary>
    /// Exercises MarkupRegistry across all 4 data types, non-public members, unannotated C# parameters,
    /// invalid attribute declarations, ReflectionTypeLoadException resilience, TypeFinder, and Settings parsing.
    /// </summary>
    public sealed class MarkupRegistryAndCoreMetadataTests
    {
        [Markup("regall"), Markup("regall-alias")]
        private sealed class AllTypesAndVisibilitySink : TextSink
        {
            [MarkupProperty("f", MarkupDataType.Float)]
            public float FloatVal { get; set; } = 1.5f;

            [MarkupProperty("i", MarkupDataType.Int)]
            public int IntVal { get; private set; } = 7;

            [MarkupProperty("s", MarkupDataType.String)]
            private string StringVal { get; set; } = "init";

            [MarkupProperty("b", MarkupDataType.Boolean)]
            internal bool BoolVal { get; set; } = true;

            public string ReadPrivateString() => StringVal;

            public int ZeroCalls { get; private set; }
            public (int rawInt, string rawRef, string tag, int optInt) LastMixed { get; private set; }

            [MarkupMethod("priv-zero")]
            private void PrivateZero() => ++ZeroCalls;

            [MarkupMethod("mixed-params")]
            public void MixedParams(
                int rawInt,
                string rawRef,
                [MarkupParam("tag", MarkupDataType.String)] string tag,
                int optInt = 99)
            {
                LastMixed = (rawInt, rawRef, tag, optInt);
            }

            [MarkupMethod("raw-single")]
            public void RawSingle(int unannotatedOnly) => ZeroCalls += unannotatedOnly;
        }

        // Open generic sink types are skipped during normal assembly scanning (IsGenericTypeDefinition == true),
        // allowing closed generic instantiations (<int>) to be fed via SyntheticAssembly in negative tests only.
        [Markup("UpperInvalid"), Markup("9digitbad")]
        private sealed class InvalidMarkupNameSink<T> : TextSink { }

        [Markup("dup-tag")]
        private sealed class DuplicateMarkupSinkA<T> : TextSink { }

        [Markup("dup-tag")]
        private sealed class DuplicateMarkupSinkB<T> : TextSink { }

        [Markup("duplicate-property")]
        private sealed class DuplicatePropertySink<T> : TextSink
        {
            [MarkupProperty("good", MarkupDataType.Int)] public int First { get; set; }
            [MarkupProperty("good", MarkupDataType.Int)] public int Second { get; set; }
        }

        [Markup("duplicate-method")]
        private sealed class DuplicateMethodSink<T> : TextSink
        {
            [MarkupMethod("go")] public void First() { }
            [MarkupMethod("go")] public void Second() { }
        }

        [Markup("duplicate-parameter")]
        private sealed class DuplicateParameterSink<T> : TextSink
        {
            [MarkupMethod("go")]
            public void Go([MarkupParam("x", MarkupDataType.Int)] int a, [MarkupParam("x", MarkupDataType.Int)] int b) { }
        }

        [Markup("partial-valid")]
        private sealed class InvalidMembersSink<T> : TextSink
        {
            [MarkupProperty("good", MarkupDataType.Int)]
            public int Good { get; set; } = 11;

            [MarkupProperty("BadUpper", MarkupDataType.Int)]
            public int BadUpper { get; set; }

            [MarkupProperty("readonly", MarkupDataType.Int)]
            public int ReadOnly => 1;

            [MarkupProperty("writeonly", MarkupDataType.Int)]
            public int WriteOnly { set { } }

            [MarkupProperty("mismatch", MarkupDataType.Boolean)]
            public int TypeMismatch { get; set; }

            public int LastGoodCall { get; private set; }

            [MarkupMethod("good-call")]
            public void GoodCall([MarkupParam("v", MarkupDataType.Int)] int v) => LastGoodCall = v;

            [MarkupMethod("BadUpperMethod")]
            public void BadUpperMethod() { }

            [MarkupMethod("non-void")]
            public int NonVoid() => 0;

            [MarkupMethod("generic-method")]
            public void GenericMethod<U>() { }

            [MarkupMethod("out-param")]
            public void OutParam([MarkupParam("x", MarkupDataType.Int)] out int x) => x = 0;

            [MarkupMethod("ref-param")]
            public void RefParam([MarkupParam("x", MarkupDataType.Int)] ref int x) { }

            [MarkupMethod("mismatch-param")]
            public void MismatchParam([MarkupParam("x", MarkupDataType.Float)] string a) { }
        }

        private sealed class SyntheticAssembly : Assembly
        {
            private readonly Type[] _types;
            private readonly bool _throwTypeLoad;

            public SyntheticAssembly(bool throwTypeLoad, params Type[] types)
            {
                _throwTypeLoad = throwTypeLoad;
                _types = types;
            }

            public override bool IsDynamic => false;

            public override Type[] GetTypes()
            {
                if (_throwTypeLoad)
                    throw new ReflectionTypeLoadException(_types, new Exception[] { new TypeLoadException("Simulated") });
                return _types;
            }
        }

        [SetUp]
        public void SetUp() => MarkupRegistry.RegisterMarkups(new[] { typeof(AllTypesAndVisibilitySink).Assembly });

        [TearDown]
        public void TearDown() => MarkupRegistry.RegisterMarkups(new[] { typeof(AllTypesAndVisibilitySink).Assembly });

        [Test]
        public void Registry_AliasesShareReadOnlyMetadataAndAccessNonPublicProperties()
        {
            var declaration = MarkupRegistry.Find("regall");
            Assert.That(MarkupRegistry.Find("regall-alias"), Is.SameAs(declaration));
            Assert.That(MarkupRegistry.Find(typeof(AllTypesAndVisibilitySink)), Is.SameAs(declaration));
            Assert.That(MarkupRegistry.Find("unknown"), Is.Null);
            Assert.That(declaration.FindProperty("missing"), Is.Null);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)declaration.Names)[0] = "other");
            var sink = new AllTypesAndVisibilitySink();
            var snapshot = MarkupInject.Snapshot(sink, declaration);
            var names = new[] { "f", "i", "s", "b" };
            object[] initial = { 1.5f, 7, "init", true };
            object[] updated = { -3.25f, 42, "updated", false };
            for (int i = 0; i < names.Length; i++)
            {
                var property = declaration.FindProperty(names[i]).Value;
                Assert.That(snapshot[names[i]], Is.EqualTo(initial[i]));
                Assert.Throws<InvalidCastException>(() => property.Setter(sink, new object()));
                Assert.That(property.Getter(sink), Is.EqualTo(initial[i]));
                property.Setter(sink, updated[i]);
                Assert.That(property.Getter(sink), Is.EqualTo(updated[i]));
            }
            var text = declaration.FindProperty("s").Value;
            text.Setter(sink, null);
            Assert.That(text.Getter(sink), Is.Null);
        }

        [Test]
        public void Registry_Methods_PrivateZeroArg_UnannotatedParameters_AndInvokeValidation()
        {
            var declaration = MarkupRegistry.Find("regall-alias");
            var zero = declaration.FindMethod("priv-zero").Value;
            var mixed = declaration.FindMethod("mixed-params").Value;
            Assert.That(declaration.FindMethod("missing"), Is.Null);
            Assert.That(zero.SingleParameterName, Is.Null);
            Assert.That(mixed.SingleParameterName, Is.Null);
            Assert.That(declaration.FindMethod("raw-single").Value.SingleParameterName, Is.Null);
            Assert.That(mixed.Parameters.Count, Is.EqualTo(4));
            Assert.That(mixed.FindParameter("tag").Value.Position, Is.EqualTo(2));
            Assert.That(mixed.FindParameter("tag").Value.DataType, Is.EqualTo(MarkupDataType.String));
            Assert.That(mixed.FindParameter("rawInt"), Is.Null);
            Assert.That(mixed.Parameters[0].DataType, Is.Null);
            var direct = new AllTypesAndVisibilitySink();
            Assert.Throws<ArgumentNullException>(() => zero.Invoke(direct, null));
            Assert.Throws<ArgumentException>(() => zero.Invoke(direct, new object[] { 1 }));
            mixed.Invoke(direct, new object[] { 12, "refVal", "pos", 77 });
            Assert.That(direct.LastMixed, Is.EqualTo((12, "refVal", "pos", 77)));

            // Execute through full pipeline build to verify private method & unannotated parameter defaults.
            var doc = Bind("<regall:priv-zero><regall-alias:mixed-params(tag:\"hello\")><regall:raw-single>");
            using (var plan = ExecutionPlanBuilder.Build(doc))
            {
                var units = plan[ExecutionMode.Persistence];
                var instance = (AllTypesAndVisibilitySink)units[0].Sink;
                new ExecutionStage(ExecutionMode.Persistence, units).Tick(0f);
                Assert.That(instance.ZeroCalls, Is.EqualTo(1));
                Assert.That(instance.LastMixed, Is.EqualTo((0, (string)null, "hello", 99)));
            }

            // SemanticAnalyzer rejects single-value form on unannotated single parameter or multi-param method.
            var rejectedSingle = SemanticAnalyzer.Analyse(SyntaxParser.Parse("<regall:raw-single(5)>"));
            Assert.That(rejectedSingle.Diagnostics.Single().Kind, Is.EqualTo(MarkupParseErrorKind.Contextual));
        }

        [Test]
        public void Registry_ConflictsRejectWholeBatchAndPreservePublishedDeclarations()
        {
            var original = MarkupRegistry.Find("regall");
            var batches = new[]
            {
                new SyntheticAssembly(false, typeof(DuplicateMarkupSinkA<int>), typeof(DuplicateMarkupSinkB<int>)),
                new SyntheticAssembly(false, typeof(DuplicatePropertySink<int>)),
                new SyntheticAssembly(false, typeof(DuplicateMethodSink<int>)),
                new SyntheticAssembly(false, typeof(DuplicateParameterSink<int>))
            };
            foreach (var batch in batches)
            {
                Assert.Throws<InvalidOperationException>(() => MarkupRegistry.RegisterMarkups(new[] { batch }));
                Assert.That(MarkupRegistry.Find("regall"), Is.SameAs(original));
                Assert.That(MarkupRegistry.Find("dup-tag"), Is.Null);
            }
        }

        [Test]
        public void ExistingDocument_BuildsPropertiesAndMethodsAfterRegistryIsCleared()
        {
            var doc = Bind("<regall>A</regall><regall:priv-zero>");
            MarkupRegistry.RegisterMarkups(Array.Empty<Assembly>());
            using var plan = ExecutionPlanBuilder.Build(doc);
            var units = plan[ExecutionMode.Persistence];
            var sink = (AllTypesAndVisibilitySink)units[0].Sink;
            Assert.That(((TextSegment)units[0]).Config["i"], Is.EqualTo(7));
            new ExecutionStage(ExecutionMode.Persistence, units).Tick(0f);
            Assert.That(sink.ZeroCalls, Is.EqualTo(1));
        }

        [Test]
        public void Registry_InvalidDeclarations_DynamicAssembly_AndReflectionTypeLoadException_AreHandledCleanly()
        {
            var dynamicAsm = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("TextPipelineDynamicTestAsm"), AssemblyBuilderAccess.Run);
            var faultyLoaderAsm = new SyntheticAssembly(throwTypeLoad: true, typeof(AllTypesAndVisibilitySink), null);
            var invalidDefsAsm = new SyntheticAssembly(
                throwTypeLoad: false,
                typeof(InvalidMarkupNameSink<int>),
                typeof(InvalidMembersSink<int>));

            // Two invalid names, four invalid properties and six invalid methods.
            for (int i = 0; i < 12; i++)
                LogAssert.Expect(LogType.Error, new Regex("Invalid|\\[Markup"));

            MarkupRegistry.RegisterMarkups(new Assembly[] { null, dynamicAsm, faultyLoaderAsm, invalidDefsAsm });

            Assert.That(MarkupRegistry.Find("regall").SinkType, Is.EqualTo(typeof(AllTypesAndVisibilitySink)));
            Assert.That(MarkupRegistry.Find("UpperInvalid"), Is.Null);
            Assert.That(MarkupRegistry.Find("9digitbad"), Is.Null);
            var partial = MarkupRegistry.Find("partial-valid");
            Assert.That(partial.SinkType, Is.EqualTo(typeof(InvalidMembersSink<int>)));
            Assert.That(partial.Properties.Select(p => p.Name), Is.EqualTo(new[] { "good" }));
            Assert.That(partial.FindMethod("non-void"), Is.Null);
            var sink = new InvalidMembersSink<int>();
            var good = partial.FindProperty("good").Value;
            good.Setter(sink, 88);
            Assert.That(good.Getter(sink), Is.EqualTo(88));
            partial.FindMethod("good-call").Value.Invoke(sink, new object[] { 55 });
            Assert.That(sink.LastGoodCall, Is.EqualTo(55));
        }

        [Test]
        public void Attributes_AndMarkupDataTypeExtensions_CoverAllConversionsAndErrorGuards()
        {
            Assert.Throws<ArgumentException>(() => _ = new MarkupAttribute(null));
            Assert.Throws<ArgumentException>(() => _ = new MarkupAttribute(string.Empty));
            Assert.Throws<ArgumentException>(() => _ = new MarkupPropertyAttribute(null, MarkupDataType.String));
            Assert.Throws<ArgumentException>(() => _ = new MarkupPropertyAttribute(string.Empty, MarkupDataType.Int));

            Assert.That(MarkupDataType.String.GetCSharpType(), Is.EqualTo(typeof(string)));
            Assert.That(MarkupDataType.Float.GetCSharpType(), Is.EqualTo(typeof(float)));
            Assert.That(MarkupDataType.Int.GetCSharpType(), Is.EqualTo(typeof(int)));
            Assert.That(MarkupDataType.Boolean.GetCSharpType(), Is.EqualTo(typeof(bool)));
            Assert.Throws<ArgumentOutOfRangeException>(() => ((MarkupDataType)99).GetCSharpType());

            Assert.That(MarkupDataType.String.ValueValid("abc"), Is.True);
            Assert.That(MarkupDataType.String.ValueValid(null), Is.False);
            Assert.That(MarkupDataType.Float.ValueValid(1.5f), Is.True);
            Assert.That(MarkupDataType.Float.ValueValid(1), Is.False);
            Assert.That(MarkupDataType.Int.ValueValid(3), Is.True);
            Assert.That(MarkupDataType.Boolean.ValueValid(false), Is.True);
            Assert.That(((MarkupDataType)99).ValueValid("x"), Is.False);
            Assert.That(((MarkupDataType)99).TypeValid(typeof(string)), Is.False);

            Assert.That(MarkupDataType.String.ToValue("hello", typeof(string)), Is.EqualTo("hello"));
            Assert.That(MarkupDataType.Float.ToValue("-2.5", typeof(float)), Is.EqualTo(-2.5f));
            Assert.That(MarkupDataType.Int.ToValue("-12", typeof(int)), Is.EqualTo(-12));
            Assert.That(MarkupDataType.Boolean.ToValue("true", typeof(bool)), Is.EqualTo(true));
            Assert.That(MarkupDataType.Boolean.ToValue("not-a-bool"), Is.EqualTo(false));
            Assert.That(((MarkupDataType)99).ToValue("anything"), Is.EqualTo(false));
            Assert.Throws<ArgumentException>(() => MarkupDataType.Int.ToValue("1", typeof(float)));
        }

        [Test]
        public void TypeFinder_FiltersConcreteTypesByNamespaceAndSubNamespace_AndCachesUntilCleared()
        {
            TypeFinder.ClearCache();
            string exactNs = typeof(TypeFinderFixtures.DirectChild).Namespace;
            var asm = typeof(TypeFinderFixtures.DirectChild).Assembly;

            var exactOnly = TypeFinder.FindDerivedTypes<TypeFinderFixtures.AbstractFixtureBase>(
                targetNamespace: exactNs, includeSubNamespaces: false, asm);
            CollectionAssert.AreEquivalent(new[] { typeof(TypeFinderFixtures.DirectChild) }, exactOnly);

            // Second call returns the exact cached list instance.
            var cached = TypeFinder.FindDerivedTypes<TypeFinderFixtures.AbstractFixtureBase>(
                targetNamespace: exactNs, includeSubNamespaces: false, asm);
            Assert.That(cached, Is.SameAs(exactOnly));

            var withSubNs = TypeFinder.FindDerivedTypes<TypeFinderFixtures.AbstractFixtureBase>(
                targetNamespace: exactNs, includeSubNamespaces: true, asm);
            CollectionAssert.AreEquivalent(new[]
            {
                typeof(TypeFinderFixtures.DirectChild),
                typeof(TypeFinderFixtures.Nested.SubNamespaceChild)
            }, withSubNs);

            TypeFinder.ClearCache();
            var recomputed = TypeFinder.FindDerivedTypes<TypeFinderFixtures.AbstractFixtureBase>(
                targetNamespace: exactNs, includeSubNamespaces: false, asm);
            Assert.That(recomputed, Is.Not.SameAs(exactOnly));
            CollectionAssert.AreEquivalent(new[] { typeof(TypeFinderFixtures.DirectChild) }, recomputed);
        }

        private sealed class DummySettingsSource : ITextSource
        {
            public ITextPipeline TextPipeline { set { } }
            public string PreProcess(string text) => text;
        }

        [Test]
        public void TextPipelineSettings_SkipsMissingTypeWithWarning_AndMapsRemainingSources()
        {
            var settings = ScriptableObject.CreateInstance<TextPipelineSettings>();
            try
            {
                var namesField = typeof(TextPipelineSettings)
                    .GetField("sourceSequenceTypeNames", BindingFlags.Instance | BindingFlags.NonPublic);
                var names = (List<string>)namesField.GetValue(settings);
                names.Add("DeletedNamespace.MissingSource, NonExistentAssembly");
                names.Add(typeof(DummySettingsSource).AssemblyQualifiedName);

                LogAssert.Expect(LogType.Warning, new Regex("无法解析类型"));
                var map = settings.TextSources;
                Assert.That(map.Count, Is.EqualTo(1));
                Assert.That(map[typeof(DummySettingsSource)], Is.EqualTo(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }
    }
}
