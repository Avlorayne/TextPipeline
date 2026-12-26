using System;
using System.Diagnostics;
using Unity.Profiling;

namespace TextPipeline.Editor.Tests
{
    internal static class PerformanceSampler
    {
        private const int Samples = 5;
        private static readonly bool HasThreadBytes = CheckThreadCounter();

        private static bool CheckThreadCounter()
        {
            try
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                var buffer = new byte[16384];
                var delta = GC.GetAllocatedBytesForCurrentThread() - start;
                GC.KeepAlive(buffer);
                return delta >= buffer.Length && delta < buffer.Length + 1024;
            }
            catch (NotSupportedException) { return false; }
            catch (NotImplementedException) { return false; }
        }

        internal readonly struct Result
        {
            internal readonly double Nanoseconds;
            internal readonly double Bytes;
            internal readonly double Allocations;
            private readonly int _iterations;
            private readonly int _allocationIterations;
            private readonly string _markerUnit;

            internal Result(double nanoseconds, double bytes, double allocations, int iterations,
                int allocationIterations, string markerUnit)
            {
                Nanoseconds = nanoseconds;
                Bytes = bytes;
                Allocations = allocations;
                _iterations = iterations;
                _allocationIterations = allocationIterations;
                _markerUnit = markerUnit;
            }

            public override string ToString() =>
                $"median {Nanoseconds:F1} ns/op, {(double.IsNaN(Bytes) ? "N/A" : Bytes.ToString("F2"))} B/op, " +
                $"{Allocations:F2} allocations/op (GC.Alloc unit={_markerUnit}, thread bytes={HasThreadBytes}) " +
                $"({_iterations} timed and {_allocationIterations} allocation operations x {Samples} samples)";
        }

        internal static Result Measure(Action operation, int iterations, int warmup, bool collectBeforeSample = false)
        {
            for (var i = 0; i < warmup; i++) operation();

            var nanoseconds = new double[Samples];
            var bytes = new double[Samples];
            var allocations = new double[Samples];
            var stopwatch = new Stopwatch();
            for (var sample = 0; sample < Samples; sample++)
            {
                if (collectBeforeSample) GC.Collect();
                stopwatch.Restart();
                for (var i = 0; i < iterations; i++) operation();
                stopwatch.Stop();
                nanoseconds[sample] = stopwatch.ElapsedTicks * (1e9 / Stopwatch.Frequency) / iterations;
            }

            // Collect allocation events in separate windows so profiling does not skew timings.
            var allocationIterations = Math.Min(iterations, 1000);
            string markerUnit = null;
            for (var sample = 0; sample < Samples; sample++)
            {
                if (collectBeforeSample) GC.Collect();
                using (var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "GC.Alloc", 1,
                           ProfilerRecorderOptions.SumAllSamplesInFrame |
                           ProfilerRecorderOptions.CollectOnlyOnCurrentThread))
                {
                    var start = HasThreadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
                    for (var i = 0; i < allocationIterations; i++) operation();
                    var delta = HasThreadBytes ? GC.GetAllocatedBytesForCurrentThread() - start : 0;
                    recorder.Stop();
                    if (!recorder.Valid) throw new InvalidOperationException("GC.Alloc recorder is unavailable.");
                    markerUnit = recorder.UnitType.ToString();
                    // GC.Alloc may be a timed marker. Its event count is useful even when Value is a duration.
                    bytes[sample] = HasThreadBytes ? (double)delta / allocationIterations : double.NaN;
                    if (!HasThreadBytes && markerUnit == "Bytes") bytes[sample] = 0;
                    if (recorder.Count == 0) continue;
                    var value = recorder.GetSample(0);
                    if (!HasThreadBytes && markerUnit == "Bytes")
                        bytes[sample] = (double)value.Value / allocationIterations;
                    allocations[sample] = (double)value.Count / allocationIterations;
                }
            }

            Array.Sort(nanoseconds);
            Array.Sort(bytes);
            Array.Sort(allocations);
            return new Result(nanoseconds[Samples / 2], bytes[Samples / 2], allocations[Samples / 2],
                iterations, allocationIterations, markerUnit);
        }
    }
}
