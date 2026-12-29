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

        [Markup("partial-valid")]
        private sealed class InvalidMembersSink<T> : TextSink
        {
            [MarkupProperty("good", MarkupDataType.Int)]
            public int Good { get; set; } = 11;

            [MarkupProperty("BadUpper", MarkupDataType.Int)]
            public int BadUpper { get; set; }

            [MarkupProperty("good", MarkupDataType.Int)]
            public int DuplicateGood { get; set; }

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

            [MarkupMethod("good-call")]
            public void DuplicateGoodCall() { }

            [MarkupMethod("non-void")]
            public int NonVoid() => 0;

            [MarkupMethod("generic-method")]
            public void GenericMethod<U>() { }

            [MarkupMethod("out-param")]
            public void OutParam([MarkupParam("x", MarkupDataType.Int)] out int x) => x = 0;

            [MarkupMethod("ref-param")]
            public void RefParam([MarkupParam("x", MarkupDataType.Int)] ref int x) { }

            [MarkupMethod("dup-param")]
            public void DupParam(
                [MarkupParam("x", MarkupDataType.Int)] int a,
                [MarkupParam("x", MarkupDataType.Int)] int b)
            { }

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
        public void Registry_AllFourDataTypes_Aliases_AndNonPublicAccessors_GetSetAndSnapshot()
        {
            Assert.That(MarkupRegistry.LookupForType("regall"), Is.EqualTo(typeof(AllTypesAndVisibilitySink)));
            Assert.That(MarkupRegistry.LookupForType("regall-alias"), Is.EqualTo(typeof(AllTypesAndVisibilitySink)));
            Assert.That(MarkupRegistry.LookupForType("nonexistent-tag"), Is.Null);

            var sink = new AllTypesAndVisibilitySink();
            var snapshot = MarkupInject.Snapshot(sink);
            Assert.That(snapshot["f"], Is.EqualTo(1.5f));
            Assert.That(snapshot["i"], Is.EqualTo(7));
            Assert.That(snapshot["s"], Is.EqualTo("init"));
            Assert.That(snapshot["b"], Is.EqualTo(true));

            MarkupRegistry.Set(sink, "f", -3.25f);
            MarkupRegistry.Set(sink, "i", 42);
            MarkupRegistry.Set(sink, "s", "updated");
            MarkupRegistry.Set(sink, "b", false);

            Assert.That(MarkupRegistry.Get(sink, "f"), Is.EqualTo(-3.25f));
            Assert.That(MarkupRegistry.Get(sink, "i"), Is.EqualTo(42));
            Assert.That(MarkupRegistry.Get(sink, "s"), Is.EqualTo("updated"));
            Assert.That(MarkupRegistry.Get(sink, "b"), Is.EqualTo(false));
            Assert.That(sink.ReadPrivateString(), Is.EqualTo("updated"));

            // String setter explicitly supports null assignment.
            MarkupRegistry.Set(sink, "s", null);
            Assert.That(MarkupRegistry.Get(sink, "s"), Is.Null);
        }

        [Test]
        public void Registry_TypeMismatchSet_AndUnknownPropertyGetOrSet_LogsErrorsSafely()
        {
            var sink = new AllTypesAndVisibilitySink();

            LogAssert.Expect(LogType.Error, new Regex("Couldn't find property"));
            Assert.That(MarkupRegistry.Get(sink, "missing"), Is.Null);

            LogAssert.Expect(LogType.Error, new Regex("No Setter Found"));
            MarkupRegistry.Set(sink, "missing", 1);

            LogAssert.Expect(LogType.Error, new Regex("type is float"));
            MarkupRegistry.Set(sink, "f", 10); // int instead of float

            LogAssert.Expect(LogType.Error, new Regex("type is int"));
            MarkupRegistry.Set(sink, "i", 1.5f);

            LogAssert.Expect(LogType.Error, new Regex("type is string"));
            MarkupRegistry.Set(sink, "s", 123);

            LogAssert.Expect(LogType.Error, new Regex("type is bool"));
            MarkupRegistry.Set(sink, "b", "true");

            // Original values remain untouched after rejected sets.
            Assert.That(sink.FloatVal, Is.EqualTo(1.5f));
            Assert.That(sink.IntVal, Is.EqualTo(7));
            Assert.That(sink.ReadPrivateString(), Is.EqualTo("init"));
            Assert.That(sink.BoolVal, Is.True);
        }

        [Test]
        public void Registry_Methods_PrivateZeroArg_UnannotatedParameters_AndInvokeValidation()
        {
            Assert.That(MarkupRegistry.HasMethod("regall", "priv-zero"), Is.True);
            Assert.That(MarkupRegistry.HasMethod("regall-alias", "mixed-params"), Is.True);
            Assert.That(MarkupRegistry.HasMethod("regall", "unknown-method"), Is.False);
            Assert.That(MarkupRegistry.HasMethod("unknown-tag", "priv-zero"), Is.False);

            // Single-parameter shorthand requires total parameter count == 1 AND [MarkupParam] present.
            Assert.That(MarkupRegistry.GetSingleParameterName("regall", "priv-zero"), Is.Null);
            Assert.That(MarkupRegistry.GetSingleParameterName("regall", "mixed-params"), Is.Null);
            Assert.That(MarkupRegistry.GetSingleParameterName("regall", "raw-single"), Is.Null);
            Assert.That(MarkupRegistry.GetSingleParameterName("unknown-tag", "priv-zero"), Is.Null);

            // Declared params only include [MarkupParam]-annotated parameters.
            var declared = MarkupRegistry.LookupForDeclaredParams("regall", "mixed-params");
            Assert.That(declared.Length, Is.EqualTo(1));
            Assert.That(declared[0].name, Is.EqualTo("tag"));
            Assert.That(MarkupRegistry.TryGetParameter("regall", "mixed-params", "tag", out var tagType), Is.True);
            Assert.That(tagType, Is.EqualTo(MarkupDataType.String));
            Assert.That(MarkupRegistry.TryGetParameter("regall", "mixed-params", "rawInt", out _), Is.False);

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

            // Direct Invoke validation (positional and named).
            var direct = new AllTypesAndVisibilitySink();
            Assert.Throws<ArgumentNullException>(() => MarkupRegistry.Invoke(direct, "priv-zero", (object[])null));
            Assert.Throws<ArgumentException>(() => MarkupRegistry.Invoke(direct, "priv-zero", new object[] { 1 }));
            Assert.Throws<ArgumentNullException>(() =>
                MarkupRegistry.Invoke(direct, "mixed-params", (KeyValuePair<string, object>[])null));
            Assert.Throws<ArgumentException>(() => MarkupRegistry.Invoke(direct, "mixed-params",
                new[] { new KeyValuePair<string, object>("rawInt", 5) }));

            MarkupRegistry.Invoke(direct, "mixed-params", new object[] { 12, "refVal", "pos", 77 });
            Assert.That(direct.LastMixed, Is.EqualTo((12, "refVal", "pos", 77)));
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
                typeof(DuplicateMarkupSinkA<int>),
                typeof(DuplicateMarkupSinkB<int>),
                typeof(InvalidMembersSink<int>));

            // Expect 2 invalid markup names + 1 duplicate markup name + 5 invalid properties + 8 invalid methods = 16 errors.
            for (int i = 0; i < 16; i++)
                LogAssert.Expect(LogType.Error, new Regex("Invalid|\\[Markup"));

            MarkupRegistry.RegisterMarkups(new Assembly[] { null, dynamicAsm, faultyLoaderAsm, invalidDefsAsm });

            // Faulty assembly's loadable non-null type still registered.
            Assert.That(MarkupRegistry.LookupForType("regall"), Is.EqualTo(typeof(AllTypesAndVisibilitySink)));
            // First duplicate tag owner wins.
            Assert.That(MarkupRegistry.LookupForType("dup-tag"), Is.EqualTo(typeof(DuplicateMarkupSinkA<int>)));
            // Invalid markup names were rejected.
            Assert.That(MarkupRegistry.LookupForType("UpperInvalid"), Is.Null);
            Assert.That(MarkupRegistry.LookupForType("9digitbad"), Is.Null);

            // Valid siblings on InvalidMembersSink<int> remain operational despite invalid members on the same class.
            Assert.That(MarkupRegistry.LookupForType("partial-valid"), Is.EqualTo(typeof(InvalidMembersSink<int>)));
            Assert.That(MarkupRegistry.LookupForDeclaredProperties("partial-valid").Select(p => p.name),
                Is.EqualTo(new[] { "good" }));
            Assert.That(MarkupRegistry.HasMethod("partial-valid", "good-call"), Is.True);
            Assert.That(MarkupRegistry.HasMethod("partial-valid", "non-void"), Is.False);

            var partialInstance = new InvalidMembersSink<int>();
            MarkupRegistry.Set(partialInstance, "good", 88);
            Assert.That(MarkupRegistry.Get(partialInstance, "good"), Is.EqualTo(88));
            MarkupRegistry.Invoke(partialInstance, "good-call",
                new[] { new KeyValuePair<string, object>("v", 55) });
            Assert.That(partialInstance.LastGoodCall, Is.EqualTo(55));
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
