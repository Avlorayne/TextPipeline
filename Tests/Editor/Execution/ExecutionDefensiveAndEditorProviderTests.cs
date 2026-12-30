using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static TextPipeline.Editor.Tests.MarkupTestLayout;

namespace TextPipeline.Editor.Tests
{
    /// <summary>
    /// Covers defensive contracts and subtle failure recovery across ExecutionContext, MethodSegment, TextSegment,
    /// SinkContainer, ExecutionPlanBuilder, Executor (including Skip on invalidated layout), Settings ResetInstance,
    /// and TextPipelineSettingsProvider lifecycle.
    /// </summary>
    public sealed class ExecutionDefensiveAndEditorProviderTests
    {
        [Markup("defprobe")]
        private sealed class PrimaryProbeSink : TextSink
        {
            public int Disposals;
            public bool ThrowOnDispose;

            public override void Dispose()
            {
                ++Disposals;
                if (ThrowOnDispose) throw new InvalidOperationException("Simulated dispose failure");
            }
        }

        [Markup("defsecond")]
        private sealed class SecondaryProbeSink : ITextSink
        {
            public int Disposals;
            public readonly List<InterruptReason> Interrupts = new();

            public void Execute(TextSegment segment, ExecutionContext context) { }
            public void Execute(MethodSegment segment, ExecutionContext context) { }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
                => Interrupts.Add(reason);

            public void Dispose() => ++Disposals;
        }

        [SetUp]
        public void SetUp() => MarkupRegistry.RegisterMarkups(new[] { typeof(PrimaryProbeSink).Assembly });

        [Test]
        public void ExecutionUnits_AndContext_EnforceConstructorGuards()
        {
            var sink = new PrimaryProbeSink();
            var info = CreateTextInfo("AB");
            var validRange = new TextInfoRange(info, 0, 1);

            Assert.Throws<ArgumentNullException>(() =>
                _ = new TextSegment(null, 0, new Dictionary<string, object>(), validRange));
            Assert.Throws<ArgumentException>(() =>
                _ = new TextSegment(sink, 0, new Dictionary<string, object>(), default));

            Assert.Throws<ArgumentNullException>(() => _ = new MethodSegment(null, 0, 0, () => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MethodSegment(sink, -1, 0, () => { }));
            Assert.Throws<ArgumentNullException>(() => _ = new MethodSegment(sink, 0, 0, null));

            Assert.Throws<ArgumentNullException>(() =>
                _ = new ExecutionContext(ExecutionMode.Persistence, null));
            Assert.Throws<ArgumentException>(() =>
                _ = new ExecutionContext(ExecutionMode.Persistence, new IExecutionUnit[] { null }));
            Assert.Throws<ArgumentNullException>(() =>
                new ExecutionContext(ExecutionMode.Persistence, Array.Empty<IExecutionUnit>())
                    .Freeze(null, TextChannels.Colors32));
        }

        [Test]
        public void SinkContainer_RejectsNullFactoryNullTypeNullResultAndWrongType_DisposingMismatchedInstance()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new SinkContainer(null));

            using (var nullContainer = new SinkContainer(_ => null))
            {
                Assert.Throws<ArgumentNullException>(() =>
                    nullContainer.GetOrCreate(null, 0, ExecutionMode.Persistence));
                Assert.Throws<InvalidOperationException>(() =>
                    nullContainer.GetOrCreate(typeof(PrimaryProbeSink), 0, ExecutionMode.Persistence));
            }

            var wrongInstance = new PrimaryProbeSink();
            using (var mismatchContainer = new SinkContainer(_ => wrongInstance))
            {
                Assert.Throws<InvalidOperationException>(() =>
                    mismatchContainer.GetOrCreate(typeof(SecondaryProbeSink), 0, ExecutionMode.Persistence));
                Assert.That(wrongInstance.Disposals, Is.EqualTo(1),
                    "A factory instance whose runtime type does not match the requested key must be disposed immediately.");
            }
        }

        [Test]
        public void ExecutionPlanBuilder_AggregatesBuildFailureAndCleanupDisposalFailure()
        {
            Assert.Throws<ArgumentNullException>(() => ExecutionPlanBuilder.Build(null));

            var doc = Bind("<defprobe>A</defprobe><defsecond>B</defsecond>");
            var throwingOnDispose = new PrimaryProbeSink { ThrowOnDispose = true };

            var agg = Assert.Throws<AggregateException>(() => ExecutionPlanBuilder.Build(doc, type =>
            {
                if (type == typeof(PrimaryProbeSink)) return throwingOnDispose;
                throw new FormatException("Simulated factory failure");
            }));

            Assert.That(throwingOnDispose.Disposals, Is.EqualTo(1));
            var inner = agg.Flatten().InnerExceptions;
            Assert.That(inner.Count, Is.EqualTo(2));
            Assert.That(inner[0], Is.TypeOf<FormatException>());
            Assert.That(inner[1], Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void Executor_ConstructorGuards_AndSkipOnInvalidatedLayoutUpgradesToReplace()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new Executor(null, _ => { }));
            Assert.Throws<ArgumentNullException>(() => _ = new Executor(_ => { }, null));

            var tcs = new UniTaskCompletionSource();
            int submits = 0;
            using var executor = new Executor(_ => { }, _ => ++submits, () => tcs.Task, () => 0.1f);
            Assert.Throws<ArgumentNullException>(() => executor.RunAsync(null).GetAwaiter().GetResult());
            Assert.That(executor.Redraw(), Is.False);

            var info = new TMP_TextInfo
            {
                characterCount = 1,
                materialCount = 1,
                characterInfo = new[] { new TMP_CharacterInfo { character = 'A', isVisible = true } },
                meshInfo = new[]
                {
                    new TMP_MeshInfo
                    {
                        vertexCount = 4,
                        vertices = new Vector3[4],
                        colors32 = new Color32[4],
                        uvs0 = new Vector2[4],
                        uvs2 = new Vector2[4]
                    }
                }
            };

            var probe = new SecondaryProbeSink();
            var instances = new SinkContainer(_ => probe);
            var instance = instances.GetOrCreate(typeof(SecondaryProbeSink), 0, ExecutionMode.Persistence);
            var seg = new TextSegment(instance, 0, new Dictionary<string, object>(), new TextInfoRange(info, 0, 1));
            var plan = new ExecutionPlan(info, instances, new Dictionary<ExecutionMode, List<IExecutionUnit>>
            {
                [ExecutionMode.Persistence] = new() { seg }
            });

            var runTask = executor.RunAsync(() => plan);
            Assert.That(submits, Is.EqualTo(1));

            // Externally invalidate the layout by replacing mesh vertices storage, then request Skip.
            info.meshInfo[0].vertices = new Vector3[4];
            executor.Interrupt(InterruptReason.Skip);

            // Because layout is no longer current, Skip must safely upgrade to Replace and release the plan.
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, probe.Interrupts);
            Assert.That(probe.Disposals, Is.EqualTo(1));
            Assert.That(submits, Is.EqualTo(1), "Invalidated layout must not re-submit on downgraded Skip.");

            tcs.TrySetResult();
            runTask.GetAwaiter().GetResult();
        }

        [Test]
        public void TextPipelineSettings_ResetInstance_ClearsCachedSingleton_AndSettingsProviderLifecycleWorks()
        {
            var instanceField = typeof(TextPipelineSettings)
                .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
            var resetMethod = typeof(TextPipelineSettings)
                .GetMethod("ResetInstance", BindingFlags.Static | BindingFlags.NonPublic);
            var previous = (TextPipelineSettings)instanceField.GetValue(null);
            var temp = ScriptableObject.CreateInstance<TextPipelineSettings>();

            try
            {
                instanceField.SetValue(null, temp);
                Assert.That(TextPipelineSettings.Instance, Is.SameAs(temp));

                resetMethod.Invoke(null, null);
                Assert.That(instanceField.GetValue(null), Is.Null);
                Assert.That(TextPipelineSettings.Instance, Is.Not.Null);
                Assert.That(TextPipelineSettings.Instance, Is.Not.SameAs(temp));
            }
            finally
            {
                instanceField.SetValue(null, previous);
                UnityEngine.Object.DestroyImmediate(temp);
            }

            // Exercise TextPipelineSettingsProvider registration and editor lifecycle.
            var provider = TextPipelineSettingsProvider.CreateProvider();
            Assert.That(provider, Is.Not.Null);
            Assert.That(provider.settingsPath, Is.EqualTo("Project/Text Pipeline"));
            CollectionAssert.Contains(provider.keywords, "Pipeline");

            var editorField = typeof(TextPipelineSettingsProvider)
                .GetField("settingsEditor", BindingFlags.Instance | BindingFlags.NonPublic);
            provider.OnActivate(string.Empty, new VisualElement());
            try
            {
                Assert.That(editorField.GetValue(provider), Is.Not.Null);
            }
            finally
            {
                provider.OnDeactivate();
            }
            Assert.That(editorField.GetValue(provider), Is.Null);
        }
    }
}
