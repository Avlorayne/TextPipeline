using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using UnityEngine;
using UnityEngine.Profiling;

namespace TextPipeline.Editor.Tests
{
    /// <summary>CPU and managed allocations only. Layout, GPU submission and real frame waits are excluded.</summary>
    public sealed class ExecutorPerformanceTests
    {
        private const int Segments = 64;
        private const int Characters = Segments * 4;
        private const int Frames = 256;
        private const int ExitFrames = 32;
        private const int Samples = 7;

        private sealed class Offset : TextSink
        {
            internal int Interrupts;
            internal int Disposals;

            public override void Execute(TextSegment segment, ExecutionContext context)
            {
                foreach (ref var glyph in segment)
                    segment.TextInfo.meshInfo[0].vertices[glyph.vertexIndex].y += 1;
                int duration = context.Mode == ExecutionMode.Persistence ? Frames : ExitFrames;
                if (context.Iteration == duration) context.TryComplete(segment);
            }

            public override void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
                => ++Interrupts;

            public override void Dispose() => ++Disposals;
        }

        private static TMP_TextInfo Layout()
        {
            int count = Characters * 4;
            var mesh = new TMP_MeshInfo
            {
                vertexCount = count,
                vertices = new Vector3[count],
                colors32 = new Color32[count],
                uvs0 = new Vector2[count],
                uvs2 = new Vector2[count]
            };
            var info = new TMP_TextInfo
            {
                characterCount = Characters,
                materialCount = 1,
                characterInfo = new TMP_CharacterInfo[Characters],
                meshInfo = new[] { mesh }
            };
            for (int i = 0; i < Characters; ++i)
                info.characterInfo[i] = new TMP_CharacterInfo { vertexIndex = i * 4, isVisible = true };
            return info;
        }

        private static ExecutionPlan Build(TMP_TextInfo info, Offset persistent, Offset exit)
        {
            var stages = new Dictionary<ExecutionMode, List<IExecutionUnit>>();
            Offset current = persistent;
            var instances = new SinkContainer(_ => current);
            Add(ExecutionMode.Persistence);
            current = exit;
            Add(ExecutionMode.Disappearance);
            return new ExecutionPlan(info, instances, stages);

            void Add(ExecutionMode mode)
            {
                var sink = instances.GetOrCreate(typeof(Offset), 0, mode);
                var units = new List<IExecutionUnit>(Segments);
                var config = new Dictionary<string, object>();
                for (int i = 0; i < Segments; ++i)
                    units.Add(new TextSegment(sink, i, config, new TextInfoRange(info, 4 * i, 4 * i + 4)));
                stages.Add(mode, units);
            }
        }

        private sealed class Measurement : IDisposable
        {
            private readonly double[] _micros = new double[Samples];
            private readonly int[] _allocations = new int[Samples];
            private long _start;
            private Recorder _recorder;

            internal void Start()
            {
                _recorder = Recorder.Get("GC.Alloc");
                if (!_recorder.isValid) throw new InvalidOperationException("GC.Alloc is unavailable.");
                _recorder.enabled = false;
                _recorder.FilterToCurrentThread();
                _recorder.enabled = true;
                _start = Stopwatch.GetTimestamp();
            }

            internal void End(int sample)
            {
                _micros[sample] = (Stopwatch.GetTimestamp() - _start) * 1e6 / Stopwatch.Frequency;
                _recorder.enabled = false;
                _allocations[sample] = _recorder.sampleBlockCount;
                _recorder.CollectFromAllThreads();
                _recorder = null;
            }

            public void Dispose()
            {
                if (_recorder == null) return;
                _recorder.enabled = false;
                _recorder.CollectFromAllThreads();
            }

            internal void Report(string name, int operations = 1)
            {
                Array.Sort(_micros);
                Array.Sort(_allocations);
                if (name == "plan")
                    Assert.Greater(_allocations[Samples / 2], 0, "Plan creation must register allocations.");
                UnityEngine.Debug.Log($"[SegmentPerf] {name} us={_micros[Samples/2]/operations:F3} " +
                                      $"allocations={_allocations[Samples/2]/(double)operations:F3}");
            }
        }

        [Test]
        public void MeasurePlanStableFramesExitAndInterrupt()
        {
            using var build = new Measurement();
            using var stable = new Measurement();
            using var exit = new Measurement();
            using var interrupt = new Measurement();
            for (int i = -1; i < Samples; ++i)
            {
                int index = Math.Max(0, i); // The first measured sample overwrites warmup.
                int uploads = 0;
                var info = Layout();
                var persistent = new Offset();
                var leaving = new Offset();
                using var driver = new Executor(_ => { }, _ => ++uploads, NextFrame, () => 1f / 60f);

                build.Start();
                var plan = Build(info, persistent, leaving);
                build.End(index);
                driver.RunAsync(() => plan).GetAwaiter().GetResult();
                Assert.AreEqual(Frames, uploads);
                Assert.AreEqual(1f, info.meshInfo[0].vertices[0].y);
                exit.Start();
                driver.RunAsync(() => null).GetAwaiter().GetResult();
                exit.End(index);
                Assert.AreEqual(Frames + ExitFrames, uploads);
                Assert.AreEqual(1, persistent.Disposals);
                Assert.AreEqual(1, leaving.Disposals);

                var stopped = new Offset();
                driver.RunAsync(() => Build(info, stopped, new Offset()), singleFrame: true).GetAwaiter().GetResult();
                interrupt.Start();
                driver.Interrupt(InterruptReason.Replace);
                interrupt.End(index);
                Assert.AreEqual(Segments, stopped.Interrupts);
                Assert.AreEqual(1, stopped.Disposals);

                UniTask NextFrame()
                {
                    // Exclude initial binding, the first frame and final completion bookkeeping.
                    if (uploads == 1) stable.Start();
                    if (uploads == Frames - 1) stable.End(index);
                    return UniTask.CompletedTask;
                }
            }
            build.Report("plan");
            stable.Report("stable-frame", Frames - 2);
            exit.Report("exit-total");
            interrupt.Report("interrupt");
        }
    }
}
