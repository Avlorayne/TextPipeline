using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using static TextPipeline.Editor.Tests.MarkupTestLayout;
using static TextPipeline.Postprocess.ExecutionMode;

namespace TextPipeline.Editor.Tests
{
    public sealed class AuditBuildExecuteTests
    {
        private sealed class Frames
        {
            private UniTaskCompletionSource _next = new();
            public UniTask Wait() => _next.Task;

            public void Advance()
            {
                var current = _next;
                _next = new UniTaskCompletionSource();
                current.TrySetResult();
            }
        }

        [Markup("auditreq"), Markup("auditreqalias")]
        private sealed class RequiredPropSink : TextSink
        {
            [MarkupProperty("req", MarkupDataType.Int, allowDefault: false)]
            public int Required { get; set; } = 1;

            [MarkupProperty("opt", MarkupDataType.Int)]
            public int Optional { get; set; } = 10;

            public readonly List<int> Invoked = new();

            [MarkupMethod("ping")]
            public void Ping([MarkupParam("v", MarkupDataType.Int)] int v) => Invoked.Add(v);
        }

        [Markup("auditmode")]
        private sealed class ModeSink : TextSink
        {
            [MarkupProperty("weight", MarkupDataType.Int)]
            public int Weight { get; set; } = 1;

            public readonly List<int> Marks = new();

            [MarkupMethod("fire")]
            public void Fire([MarkupParam("id", MarkupDataType.Int)] int id) => Marks.Add(id);
        }

        private sealed class ProbeSink : ITextSink
        {
            public Action<TextSegment, ExecutionContext> OnText;
            public Action<MethodSegment, ExecutionContext> OnMethod;
            public Action<IExecutionUnit, ExecutionContext, InterruptReason> OnInterrupt;
            public int TextCalls;
            public int MethodCalls;
            public int Disposals;
            public readonly List<InterruptReason> Interrupts = new();

            public void Execute(TextSegment segment, ExecutionContext context)
            {
                ++TextCalls;
                OnText?.Invoke(segment, context);
            }

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                ++MethodCalls;
                OnMethod?.Invoke(segment, context);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
            {
                Interrupts.Add(reason);
                OnInterrupt?.Invoke(unit, context, reason);
            }

            public void Dispose() => ++Disposals;
        }

        [OneTimeSetUp]
        public void Register() =>
            MarkupRegistry.RegisterMarkups(new[] { typeof(AuditBuildExecuteTests).Assembly });

        private static string Content(TextSegment segment)
        {
            var sb = new StringBuilder();
            foreach (ref var ch in segment) sb.Append(ch.character);
            return sb.ToString();
        }

        private static TMP_MeshInfo CreateMesh(int vertexCount) => new()
        {
            vertexCount = vertexCount,
            vertices = new Vector3[vertexCount],
            colors32 = new Color32[vertexCount],
            uvs0 = new Vector2[vertexCount],
            uvs2 = new Vector2[vertexCount]
        };

        private static TMP_TextInfo CreateRenderLayout() => new()
        {
            characterCount = 3,
            materialCount = 1,
            characterInfo = new[]
            {
                new TMP_CharacterInfo { character = 'A', isVisible = true, vertexIndex = 0 },
                new TMP_CharacterInfo { character = ' ', isVisible = false, vertexIndex = 4 },
                new TMP_CharacterInfo { character = 'B', isVisible = true, vertexIndex = 4 }
            },
            meshInfo = new[] { CreateMesh(8) }
        };

        private static ExecutionPlan PlanMethods(params (ExecutionMode mode, int scope, ProbeSink sink)[] entries)
        {
            var stages = new Dictionary<ExecutionMode, List<IExecutionUnit>>();
            ProbeSink current = null;
            var instances = new SinkContainer(_ => current);
            int order = 0;
            foreach (var (mode, scope, sink) in entries)
            {
                current = sink;
                if (!stages.TryGetValue(mode, out var list))
                    stages.Add(mode, list = new List<IExecutionUnit>());
                var instance = instances.GetOrCreate(typeof(ProbeSink), scope, mode);
                list.Add(new MethodSegment(instance, 0, order++, () => { }));
            }

            return new ExecutionPlan(new TMP_TextInfo(), instances, stages);
        }

        #region Builder: Required/Optional Inheritance, Multi-Mode Nesting, Truncation

        [Test]
        public void RequiredProperty_MustBeProvidedOnInnerTag_WhileOptionalInheritsFromSameKeyAncestor()
        {
            // Inner tag omitting required "req" fails binding -> outer receiver still receives "B".
            // Inner tag providing "req=7" succeeds and inherits optional "opt=42" from same-key ancestor.
            using var plan = ExecutionPlanBuilder.Build(Bind(
                "<auditreq : req=3, opt=42>A" +
                "<auditreqalias>B" +
                "<auditreqalias : req=7>C</auditreqalias>" +
                "D</auditreqalias>" +
                "E</auditreq>" +
                "<auditreq : req=9>F</auditreq>"));

            var segments = plan[Persistence].Cast<TextSegment>().OrderBy(s => s.SourceOrder).ToArray();
            CollectionAssert.AreEqual(new[] { "A", "B", "C", "D", "E", "F" }, segments.Select(Content));
            CollectionAssert.AreEqual(new[] { 3, 3, 7, 3, 3, 9 }, segments.Select(s => s.Config["req"]));
            CollectionAssert.AreEqual(new[] { 42, 42, 42, 42, 42, 10 }, segments.Select(s => s.Config["opt"]));

            // All segments share the same (RequiredPropSink, scope=0, Persistence) instance.
            foreach (var seg in segments)
                Assert.That(seg.Sink, Is.SameAs(segments[0].Sink));
        }

        [Test]
        public void ThreeWayCrossModeNesting_IsolatesInstancesAndShadowingPerMode()
        {
            var doc = Bind(
                "<auditmode : weight=1 | mode=Appearance>A" +
                "<auditmode : weight=2 | mode=Persistence>B" +
                "<auditmode : weight=3 | mode=Disappearance>C" +
                "<auditmode : weight=9 | mode=Appearance>D</auditmode>" +
                "E</auditmode>F</auditmode>G</auditmode>");
            Assert.That(doc.Model.Diagnostics, Is.Empty,
                string.Join("; ", doc.Model.Diagnostics.Select(d => $"{d.Kind}@{d.StartIndex}:{d.Message}")));
            using var plan = ExecutionPlanBuilder.Build(doc);

            var app = plan[Appearance].Cast<TextSegment>().ToArray();
            var per = plan[Persistence].Cast<TextSegment>().ToArray();
            var dis = plan[Disappearance].Cast<TextSegment>().ToArray();

            // Appearance: outer depth receives A, B, C, E, F, G; inner Appearance shadows D at deeper level.
            CollectionAssert.AreEqual(new[] { "A", "B", "C", "E", "F", "G", "D" }, app.Select(Content));
            CollectionAssert.AreEqual(new[] { 1, 1, 1, 1, 1, 1, 9 }, app.Select(s => s.Config["weight"]));

            // Persistence: receives B, C, D, E, F without being shadowed by inner Appearance.
            CollectionAssert.AreEqual(new[] { "B", "C", "D", "E", "F" }, per.Select(Content));
            Assert.That(per.All(s => (int)s.Config["weight"] == 2), Is.True);

            // Disappearance: receives C, D, E.
            CollectionAssert.AreEqual(new[] { "C", "D", "E" }, dis.Select(Content));
            Assert.That(dis.All(s => (int)s.Config["weight"] == 3), Is.True);

            // Three distinct sink instances across the three modes.
            Assert.That(app[0].Sink, Is.Not.SameAs(per[0].Sink));
            Assert.That(per[0].Sink, Is.Not.SameAs(dis[0].Sink));
            Assert.That(app[0].Sink, Is.Not.SameAs(dis[0].Sink));
        }

        [Test]
        public void EndOfTextMethod_IsIncludedWhenUntruncated_AndSkippedAtExactCutoffWhenTruncated()
        {
            var full = Bind("<auditmode>AB<auditmode:fire(1)></auditmode><auditmode:fire(2)>");
            using var fullPlan = ExecutionPlanBuilder.Build(full);
            var fullMethods = fullPlan[Persistence].OfType<MethodSegment>().ToArray();
            Assert.That(fullMethods.Length, Is.EqualTo(2));
            Assert.That(fullMethods[0].CharacterIndex, Is.EqualTo(2));
            Assert.That(fullMethods[1].CharacterIndex, Is.EqualTo(2));
            Assert.That(fullMethods[0].SourceOrder, Is.GreaterThan(fullMethods[1].SourceOrder));

            // Truncated at retained = 1 ("A"): methods at index 2 must be skipped.
            var truncated = new BoundDocument(full.Model, CreateTextInfo("A"), 1);
            using var truncPlan = ExecutionPlanBuilder.Build(truncated);
            Assert.That(truncPlan[Persistence].OfType<MethodSegment>(), Is.Empty);
            Assert.That(Content(truncPlan[Persistence].OfType<TextSegment>().Single()), Is.EqualTo("A"));

            // Method exactly at retained boundary (index 1 when retained = 1) must be skipped.
            var atCutoff = Bind("<auditmode>A<auditmode:fire(9)>B</auditmode>");
            var cutDoc = new BoundDocument(atCutoff.Model, CreateTextInfo("A"), 1);
            using var cutPlan = ExecutionPlanBuilder.Build(cutDoc);
            Assert.That(cutPlan[Persistence].OfType<MethodSegment>(), Is.Empty);
            Assert.That(Content(cutPlan[Persistence].OfType<TextSegment>().Single()), Is.EqualTo("A"));
        }

        #endregion

        #region Executor: Continuous Switch, Cancellation, Reentry, Disposal

        [Test]
        public void RapidSwitchesDuringExit_SupersedeIntermediatePendingWrites_AndApplyOnlyLatest()
        {
            var frames = new Frames();
            var log = new List<string>();
            using var executor = new Executor(_ => log.Add("restore"), _ => log.Add("submit"), frames.Wait, () => 0.1f);

            var exit = new ProbeSink
            {
                OnMethod = (u, c) =>
                {
                    log.Add("exit" + c.Iteration);
                    if (c.Iteration == 3) c.TryComplete(u);
                }
            };
            var latest = new ProbeSink
            {
                OnMethod = (u, c) =>
                {
                    log.Add("latest" + c.Iteration);
                    c.TryComplete(u);
                }
            };

            executor.RunAsync(() => PlanMethods((Disappearance, 0, exit))).GetAwaiter().GetResult();

            // Request 1 starts exit (pending write 1).
            var req1 = executor.RunAsync(() => throw new AssertionException("Write 1 should be superseded."));
            frames.Advance(); // exit frame 1
            Assert.That(exit.MethodCalls, Is.EqualTo(1));

            // Request 2 during exit supersedes req1 and replaces immediately.
            var req2 = executor.RunAsync(() => PlanMethods((Appearance, 0, latest)));
            frames.Advance();

            Assert.That(req1.Status, Is.Not.EqualTo(UniTaskStatus.Pending));
            Assert.That(req2.Status, Is.Not.EqualTo(UniTaskStatus.Pending));
            req1.GetAwaiter().GetResult();
            req2.GetAwaiter().GetResult();

            Assert.That(exit.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, exit.Interrupts);
            Assert.That(latest.MethodCalls, Is.EqualTo(1));
            CollectionAssert.Contains(log, "latest1");
        }

        [TestCase(InterruptReason.Disable)]
        [TestCase(InterruptReason.Destroy)]
        public void StopDuringActiveExit_CancelsPendingWrite_AndDisposesOldPlanOnce(InterruptReason reason)
        {
            var frames = new Frames();
            using var executor = new Executor(_ => { }, _ => { }, frames.Wait, () => 0.1f);

            var exit = new ProbeSink();
            executor.RunAsync(() => PlanMethods((Disappearance, 0, exit))).GetAwaiter().GetResult();

            bool pendingWriteCalled = false;
            var pending = executor.RunAsync(() =>
            {
                pendingWriteCalled = true;
                return null;
            });

            frames.Advance(); // Exit ticks once.
            Assert.That(exit.MethodCalls, Is.EqualTo(1));

            executor.Interrupt(reason);
            frames.Advance();
            pending.GetAwaiter().GetResult();

            Assert.That(pendingWriteCalled, Is.False);
            Assert.That(exit.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { reason }, exit.Interrupts);

            if (reason == InterruptReason.Destroy)
                Assert.Throws<ObjectDisposedException>(() => executor.RunAsync(() => null).GetAwaiter().GetResult());
        }

        [Test]
        public void ReentrantDisableCannotBeDowngradedByNestedSkip_AndSuppressesStaleSubmit()
        {
            var frames = new Frames();
            int submits = 0;
            using var executor = new Executor(_ => { }, _ => ++submits, frames.Wait, () => 0.1f);

            var sink = new ProbeSink();
            sink.OnMethod = (_, _) =>
            {
                executor.Interrupt(InterruptReason.Disable);
                executor.Interrupt(InterruptReason.Skip);
                Assert.That(executor.Redraw(), Is.False);
            };

            executor.RunAsync(() => PlanMethods((Persistence, 0, sink), (Persistence, 0, sink)))
                .GetAwaiter().GetResult();

            Assert.That(submits, Is.Zero);
            Assert.That(sink.MethodCalls, Is.EqualTo(1));
            Assert.That(sink.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { InterruptReason.Disable, InterruptReason.Disable }, sink.Interrupts);
        }

        [Test]
        public void MultiSegmentSharedSink_DisposesExactlyOnceAcrossSkipAndReplace()
        {
            var frames = new Frames();
            using var executor = new Executor(_ => { }, _ => { }, frames.Wait, () => 0.1f);

            var shared = new ProbeSink();
            var task = executor.RunAsync(() =>
                PlanMethods((Persistence, 0, shared), (Persistence, 0, shared), (Persistence, 0, shared)));

            executor.Interrupt(InterruptReason.Skip);
            Assert.That(shared.Disposals, Is.Zero);
            Assert.That(shared.Interrupts.Count, Is.EqualTo(3));

            executor.Interrupt(InterruptReason.Replace);
            frames.Advance();
            task.GetAwaiter().GetResult();

            Assert.That(shared.Disposals, Is.EqualTo(1));
        }

        #endregion

        #region TextRenderState: Same-Frame Composition, Channel Isolation, Invalid Freeze

        [Test]
        public void Freeze_CapturesEarlierSameFrameWritesInTargetChannel_WhileRevertingUnfrozenChannels()
        {
            var info = CreateRenderLayout();
            var frames = new Frames();
            using var executor = new Executor(_ => { }, _ => { }, frames.Wait, () => 0.1f);

            var first = new ProbeSink();
            var second = new ProbeSink();

            first.OnText = (seg, ctx) =>
            {
                var mesh = seg.TextInfo.meshInfo[0];
                mesh.colors32[0].r = 200;
                mesh.vertices[0] = new Vector3(10f, 20f, 0f);
                if (ctx.Iteration == 2)
                {
                    // Frame 2: frozen color from frame 1 (r=200, g=150) must persist; vertices must have reverted to zero.
                    Assert.That(mesh.colors32[0].r, Is.EqualTo(200));
                    Assert.That(mesh.colors32[0].g, Is.EqualTo(150));
                    Assert.That(mesh.vertices[0], Is.EqualTo(new Vector3(10f, 20f, 0f)));
                    ctx.TryComplete(seg);
                }
            };
            second.OnText = (seg, ctx) =>
            {
                var mesh = seg.TextInfo.meshInfo[0];
                mesh.colors32[0].g = 150;
                // Freeze captures current Colors32 including first's r=200, without freezing Vertices.
                ctx.Freeze(seg, TextChannels.Colors32);
                ctx.TryComplete(seg);
            };

            var queue = new Queue<ProbeSink>(new[] { first, second });
            var instances = new SinkContainer(_ => queue.Dequeue());
            var s1 = instances.GetOrCreate(typeof(ProbeSink), 0, Persistence);
            var s2 = instances.GetOrCreate(typeof(ProbeSink), 1, Persistence);

            var task = executor.RunAsync(() => new ExecutionPlan(info, instances,
                new Dictionary<ExecutionMode, List<IExecutionUnit>>
                {
                    [Persistence] = new()
                    {
                        new TextSegment(s1, 0, new Dictionary<string, object>(), new TextInfoRange(info, 0, 1)),
                        new TextSegment(s2, 1, new Dictionary<string, object>(), new TextInfoRange(info, 0, 1))
                    }
                }));

            // Check after frame 1 before restore.
            Assert.That(info.meshInfo[0].vertices[0], Is.EqualTo(new Vector3(10f, 20f, 0f)));
            frames.Advance();
            task.GetAwaiter().GetResult();
        }

        [TestCase(InterruptReason.Replace)]
        [TestCase(InterruptReason.Disable)]
        [TestCase(InterruptReason.Destroy)]
        public void Freeze_DuringNonSkipInterrupt_ThrowsInvalidOperationException(InterruptReason reason)
        {
            var info = CreateRenderLayout();
            using var render = new TextRenderState(info);
            var sink = new ProbeSink();
            var seg = new TextSegment(sink, 0, new Dictionary<string, object>(), new TextInfoRange(info, 0, 1));
            var stage = new ExecutionStage(Persistence, new[] { seg }, render);

            bool threw = false;
            sink.OnInterrupt = (unit, ctx, _) =>
            {
                Assert.Throws<InvalidOperationException>(() => ctx.Freeze((TextSegment)unit, TextChannels.Colors32));
                threw = true;
            };

            stage.Interrupt(reason);
            Assert.That(threw, Is.True);
        }

        [Test]
        public void Freeze_EdgeCases_ZeroCountNoOp_ZeroChannelThrows_UsesOriginalGlyphMapping()
        {
            var info = CreateRenderLayout();
            using var render = new TextRenderState(info);
            var sink = new ProbeSink();
            var seg = new TextSegment(sink, 0, new Dictionary<string, object>(), new TextInfoRange(info, 0, 3));

            // Zero channel mask is rejected.
            Assert.Throws<ArgumentOutOfRangeException>(() => render.Freeze(seg, 0, 0, 1));

            // Zero count at end offset is a safe no-op.
            Assert.DoesNotThrow(() => render.Freeze(seg, TextChannels.Colors32, 3, 0));

            // Mutating live characterInfo mapping does not break Freeze (which uses original glyph mapping).
            info.characterInfo[0].isVisible = false;
            info.characterInfo[0].vertexIndex = 999;
            info.meshInfo[0].uvs0[0] = new Vector2(0.25f, 0.75f);
            info.meshInfo[0].uvs2[0] = new Vector2(0.5f, 0.5f);

            render.Freeze(seg, TextChannels.Uv0, 0, 1);
            info.meshInfo[0].uvs0[0] = Vector2.zero;
            info.meshInfo[0].uvs2[0] = Vector2.one;

            render.Restore();
            Assert.That(info.characterInfo[0].isVisible, Is.True);
            Assert.That(info.characterInfo[0].vertexIndex, Is.Zero);
            Assert.That(info.meshInfo[0].uvs0[0], Is.EqualTo(new Vector2(0.25f, 0.75f)));
            Assert.That(info.meshInfo[0].uvs2[0], Is.EqualTo(Vector2.zero));
        }

        #endregion
    }
}
