using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;

namespace TextPipeline.Editor.Tests
{
    public sealed class TextRenderStateTests
    {
        private sealed class Effect : ITextSink
        {
            internal Action<TextSegment, ExecutionContext> Apply;
            internal Action<TextSegment, ExecutionContext> Skip;
            internal int Calls;
            internal int Disposals;

            public void Execute(TextSegment segment, ExecutionContext context)
            {
                ++Calls;
                Apply?.Invoke(segment, context);
            }

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                segment.TryInvoke();
                context.TryComplete(segment);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
            {
                if (reason == InterruptReason.Skip && unit is TextSegment text) Skip?.Invoke(text, context);
            }

            public void Dispose() => ++Disposals;
        }

        private static TMP_MeshInfo Mesh(int length) => new()
        {
            vertexCount = length,
            vertices = new Vector3[length],
            colors32 = new Color32[length],
            uvs0 = new Vector2[length],
            uvs2 = new Vector2[length]
        };

        [Test]
        public void DynamicScaling_UsesOriginalGlyphCentersAndPreservesShape()
        {
            var info = Layout();
            info.characterInfo[0].pointSize = 20f;
            info.characterInfo[1].pointSize = 120f; // Space aliases B.
            info.characterInfo[2].pointSize = 80f;
            info.characterInfo[3].pointSize = 40f;
            using var state = new TextRenderState(info);
            foreach (var mesh in info.meshInfo)
                for (int i = 0; i < mesh.vertexCount; ++i)
                    mesh.vertices[i] = new Vector3(i % 2 == 0 ? -1 : 1, 8, 0);

            state.ScaleDisplacements(40f);
            Assert.AreEqual(new Vector3(-1, 4, 0), info.meshInfo[0].vertices[0]);
            Assert.AreEqual(new Vector3(1, 16, 0), info.meshInfo[1].vertices[1]);
            Assert.AreEqual(new Vector3(-1, 8, 0), info.meshInfo[1].vertices[4]);
            state.Restore();
            Assert.AreEqual(Vector3.zero, info.meshInfo[1].vertices[1]);
        }

        private static TMP_TextInfo Layout() => new()
        {
            characterCount = 4,
            materialCount = 2,
            characterInfo = new[]
            {
                new TMP_CharacterInfo { character = 'A', isVisible = true },
                new TMP_CharacterInfo { character = ' ', materialReferenceIndex = 1 },
                new TMP_CharacterInfo { character = 'B', materialReferenceIndex = 1, isVisible = true },
                new TMP_CharacterInfo { character = 'C', materialReferenceIndex = 1, vertexIndex = 4, isVisible = true }
            },
            meshInfo = new[] { Mesh(4), Mesh(8) }
        };

        private static TextSegment Segment(TMP_TextInfo info, Effect sink, int first = 0, int end = 4) =>
            new(sink, 0, new Dictionary<string, object>(), new TextInfoRange(info, first, end));

        private static ExecutionPlan Plan(TMP_TextInfo info, Effect sink, Action marker = null)
        {
            var instances = new SinkContainer(_ => sink);
            instances.GetOrCreate(typeof(Effect), 0, ExecutionMode.Appearance);
            var units = new List<IExecutionUnit> { Segment(info, sink, 0, info.characterCount) };
            if (marker != null) units.Add(new MethodSegment(sink, info.characterCount, 1, marker));
            return new ExecutionPlan(info, instances,
                new Dictionary<ExecutionMode, List<IExecutionUnit>> { [ExecutionMode.Appearance] = units });
        }

        [Test]
        public void Restore_CopiesActiveChannelsInPlace_WithoutSharingLiveArrays()
        {
            var info = Layout();
            var chars = info.characterInfo;
            var mesh = info.meshInfo[1];
            mesh.vertices[7] = Vector3.up;
            mesh.uvs2[6] = Vector2.left;
            using var render = new TextRenderState(info);
            chars[3].character = 'X';
            mesh.vertices[7] = Vector3.down;
            mesh.uvs0[2] = Vector2.up;
            mesh.uvs2[6] = Vector2.right;
            mesh.colors32[0].a = 128;
            render.Restore();
            Assert.That(info.characterInfo, Is.SameAs(chars));
            Assert.That(info.meshInfo[1].vertices, Is.SameAs(mesh.vertices));
            Assert.That(chars[3].character, Is.EqualTo('C'));
            Assert.That(mesh.vertices[7], Is.EqualTo(Vector3.up));
            Assert.That(mesh.uvs0[2], Is.EqualTo(Vector2.zero));
            Assert.That(mesh.uvs2[6], Is.EqualTo(Vector2.left));
            Assert.That(mesh.colors32[0].a, Is.Zero);
        }

        [Test]
        public void LocalFreeze_SkipsSpacesAndOtherMaterials_AndKeepsEarlierCommits()
        {
            var info = Layout();
            var segment = Segment(info, new Effect(), 1, 4);
            using var render = new TextRenderState(info);
            var mesh = info.meshInfo[1];
            info.meshInfo[0].colors32[0].a = 1;
            mesh.colors32[0].a = 2;
            mesh.colors32[4].a = 3;
            mesh.colors32[7].a = 4;
            mesh.vertices[4] = Vector3.up;
            mesh.uvs0[4] = Vector2.one;
            mesh.uvs2[4] = Vector2.one;
            info.characterInfo[3].color.a = 77;
            render.Freeze(segment, TextChannels.Colors32, 0, 1);
            render.Freeze(segment, TextChannels.Colors32 | TextChannels.Uv0, 2, 1);
            mesh.colors32[4].a = 99;
            render.Freeze(segment, TextChannels.Characters, 2, 1);
            render.Restore();
            Assert.That(info.meshInfo[0].colors32[0].a, Is.Zero);
            Assert.That(mesh.colors32[0].a, Is.Zero);
            Assert.That(mesh.colors32[4].a, Is.EqualTo(3));
            Assert.That(mesh.colors32[7].a, Is.EqualTo(4));
            Assert.That(mesh.vertices[4], Is.EqualTo(Vector3.zero));
            Assert.That(mesh.uvs0[4], Is.EqualTo(Vector2.one));
            Assert.That(mesh.uvs2[4], Is.EqualTo(Vector2.zero));
            Assert.That(info.characterInfo[3].color.a, Is.EqualTo(77));
        }

        [Test]
        public void Freeze_RejectsForeignOrInactiveUnitsAndOutOfRangeWrites()
        {
            var info = Layout();
            using var render = new TextRenderState(info);
            var effect = new Effect();
            var segment = Segment(info, effect, 1, 3);
            var stage = new ExecutionStage(ExecutionMode.Persistence, new[] { segment }, render);
            effect.Apply = (current, context) =>
            {
                Assert.Throws<InvalidOperationException>(() => context.Freeze(Segment(info, effect), TextChannels.Uv2));
                Assert.Throws<ArgumentOutOfRangeException>(() => context.Freeze(current, TextChannels.Uv2, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() => context.Freeze(current, TextChannels.Uv2, 1, 2));
                Assert.Throws<ArgumentOutOfRangeException>(() => context.Freeze(current, (TextChannels)128));
            };
            stage.Tick(0f);
            Assert.Throws<InvalidOperationException>(() => stage.Context.Freeze(segment, TextChannels.Characters));
        }

        [Test]
        public void CompletedColorEffect_LeavesOnlyFrozenColor_WhileMotionAndMarkersDoNotAccumulate()
        {
            var info = Layout();
            var frames = new UniTaskCompletionSource();
            int uploads = 0, marks = 0;
            using var executor = new Executor(_ => { }, _ => ++uploads, () => frames.Task, () => 0.1f);
            var wave = new Effect();
            var tint = new Effect();
            wave.Apply = (segment, context) =>
            {
                info.meshInfo[0].vertices[0].y += 1;
                if (context.Iteration == 2)
                {
                    Assert.That(info.meshInfo[0].colors32[0].a, Is.EqualTo(52));
                    info.meshInfo[0].colors32[0].a = 90;
                    context.TryComplete(segment);
                }
            };
            tint.Apply = (segment, context) =>
            {
                info.meshInfo[0].colors32[0].a = 52;
                context.Freeze(segment, TextChannels.Colors32);
                context.TryComplete(segment);
            };
            var sinks = new Queue<Effect>(new[] { wave, tint });
            var instances = new SinkContainer(_ => sinks.Dequeue());
            instances.GetOrCreate(typeof(Effect), 0, ExecutionMode.Persistence);
            instances.GetOrCreate(typeof(Effect), 0, ExecutionMode.Appearance);
            var task = executor.RunAsync(() => new ExecutionPlan(info, instances,
                new Dictionary<ExecutionMode, List<IExecutionUnit>>
                {
                    [ExecutionMode.Persistence] = new() { Segment(info, wave) },
                    [ExecutionMode.Appearance] = new() { Segment(info, tint), new MethodSegment(tint, 0, 1, () => ++marks) }
                }));
            Assert.That(uploads, Is.EqualTo(1));
            Assert.That(executor.Redraw(), Is.True);
            Assert.That(uploads, Is.EqualTo(2));
            Assert.That(wave.Calls, Is.EqualTo(1));
            frames.TrySetResult();
            task.GetAwaiter().GetResult();
            Assert.That(info.meshInfo[0].vertices[0].y, Is.EqualTo(1));
            Assert.That(info.meshInfo[0].colors32[0].a, Is.EqualTo(90));
            Assert.That(uploads, Is.EqualTo(3));
            Assert.That(tint.Calls, Is.EqualTo(1));
            Assert.That(marks, Is.EqualTo(1));
        }

        [Test]
        public void LayoutChangedBySink_RetiresWithoutSubmittingOrSchedulingAnotherFrame()
        {
            var info = Layout();
            var effect = new Effect { Apply = (_, _) => info.meshInfo[0].vertices = new Vector3[4] };
            using var executor = new Executor(_ => { },
                _ => Assert.Fail("Stale upload"), () => throw new AssertionException("Stale driver"));
            executor.RunAsync(() => Plan(info, effect)).GetAwaiter().GetResult();
            Assert.That(effect.Disposals, Is.EqualTo(1));
            Assert.That(executor.Redraw(), Is.False);
        }

        [Test]
        public void ReplacedMeshArray_DropsPendingWorkAndNeverWritesToNewStorage()
        {
            var info = Layout();
            var frames = new UniTaskCompletionSource();
            int uploads = 0;
            var sink = new Effect();
            using var executor = new Executor(_ => { }, _ => ++uploads, () => frames.Task);
            var task = executor.RunAsync(() => Plan(info, sink));
            info.meshInfo[0].vertices = new Vector3[4];
            info.meshInfo[0].vertices[0] = Vector3.one;
            Assert.That(executor.Redraw(), Is.False);
            frames.TrySetResult();
            task.GetAwaiter().GetResult();
            Assert.That(sink.Disposals, Is.EqualTo(1));
            Assert.That(info.meshInfo[0].vertices[0], Is.EqualTo(Vector3.one));
            Assert.That(uploads, Is.EqualTo(1));
        }

        [Test]
        public void Skip_RestoresBeforeFinalizing_AndAllowsExplicitFreeze()
        {
            var info = Layout();
            var frames = new UniTaskCompletionSource();
            var sink = new Effect
            {
                Apply = (_, _) => info.meshInfo[0].vertices[0] = Vector3.up,
                Skip = (segment, context) =>
                {
                    info.meshInfo[0].uvs2[0] = Vector2.one;
                    context.Freeze(segment, TextChannels.Uv2);
                }
            };
            using var executor = new Executor(_ => { }, _ => { }, () => frames.Task);
            var task = executor.RunAsync(() => Plan(info, sink));
            executor.Interrupt(InterruptReason.Skip);
            frames.TrySetResult();
            task.GetAwaiter().GetResult();
            Assert.That(info.meshInfo[0].vertices[0], Is.EqualTo(Vector3.zero));
            Assert.That(info.meshInfo[0].uvs2[0], Is.EqualTo(Vector2.one));
        }

        [Test]
        public void RealTmp_SpriteColorFreezeSurvivesRestoreWithoutTintingFontMaterial()
        {
            var sprites = Resources.Load<TMP_SpriteAsset>("Sprite Assets/EmojiOne");
            if (sprites == null) Assert.Ignore("Import the TMP EmojiOne sprite asset.");
            var go = new GameObject("Material test", typeof(RectTransform));
            try
            {
                go.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var label = go.AddComponent<TextMeshProUGUI>();
                label.font = TMP_Settings.defaultFontAsset;
                label.spriteAsset = sprites;
                label.fontSize = 12;
                label.text = "A<sprite=0>B";
                label.ForceMeshUpdate();
                var info = label.textInfo;
                Assert.AreEqual(3, info.characterCount);
                var letter = info.characterInfo[0];
                var sprite = info.characterInfo[1];
                Assert.AreEqual(TMP_TextElementType.Sprite, sprite.elementType);
                Assert.AreNotEqual(letter.materialReferenceIndex, sprite.materialReferenceIndex);
                ref var fontMesh = ref info.meshInfo[letter.materialReferenceIndex];
                ref var iconMesh = ref info.meshInfo[sprite.materialReferenceIndex];
                Color32 before = fontMesh.colors32[letter.vertexIndex];
                using var render = new TextRenderState(info);
                fontMesh.colors32[letter.vertexIndex].a = 29;
                iconMesh.colors32[sprite.vertexIndex].a = 83;
                render.Freeze(Segment(info, new Effect(), 0, info.characterCount), TextChannels.Colors32, 1, 1);
                iconMesh.colors32[sprite.vertexIndex].a = 51;
                render.Restore();
                TextRenderState.Upload(info);
                Assert.AreEqual(before, fontMesh.mesh.colors32[letter.vertexIndex]);
                Assert.AreEqual(83, iconMesh.mesh.colors32[sprite.vertexIndex].a);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RealTmp_UploadsMeshChannelsAndRejectsSameLengthRebuild(bool ui)
        {
            var go = new GameObject("Render test", typeof(RectTransform));
            try
            {
                go.SetActive(false);
                if (ui) go.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                TMP_Text label = ui ? go.AddComponent<TextMeshProUGUI>() : go.AddComponent<TextMeshPro>();
                go.SetActive(true);
                label.font = TMP_Settings.defaultFontAsset;
                label.text = "AB";
                label.fontSize = 12;
                label.ForceMeshUpdate();
                var info = label.textInfo;
                Assert.That(info.characterCount, Is.EqualTo(2));
                var effect = new Effect();
                effect.Apply = (segment, context) =>
                {
                    foreach (ref var glyph in segment)
                    {
                        if (!glyph.isVisible) continue;
                        glyph.color.a = 77;
                        ref var mesh = ref segment.TextInfo.meshInfo[glyph.materialReferenceIndex];
                        int first = glyph.vertexIndex;
                        mesh.vertices[first] += Vector3.right;
                        mesh.colors32[first].a = 93;
                        mesh.uvs0[first] = Vector2.right;
                        mesh.uvs2[first] = Vector2.up;
                    }
                    context.Freeze(segment, TextChannels.Colors32);
                    context.TryComplete(segment);
                };
                using var executor = new Executor();
                var before = info.meshInfo[0].vertices[0];
                executor.RunAsync(() => Plan(info, effect)).GetAwaiter().GetResult();
                Assert.That(info.characterInfo[0].color.a, Is.EqualTo(77));
                Assert.That(label.mesh.vertices[0], Is.EqualTo(before + Vector3.right));
                Assert.That(label.mesh.colors32[0].a, Is.EqualTo(93));
                Assert.That(label.mesh.uv[0], Is.EqualTo(Vector2.right));
                Assert.That(label.mesh.uv2[0], Is.EqualTo(Vector2.up));
                Assert.That(executor.Redraw(), Is.True);
                label.text = "CD";
                label.ForceMeshUpdate();
                Assert.That(executor.Redraw(), Is.False);
                Assert.That(info.characterInfo[0].character, Is.EqualTo('C'));
                Assert.That(effect.Calls, Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
