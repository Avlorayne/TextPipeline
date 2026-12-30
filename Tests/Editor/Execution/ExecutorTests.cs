using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TextPipeline.Postprocess;
using TMPro;
using static TextPipeline.Postprocess.ExecutionMode;

namespace TextPipeline.Editor.Tests
{
    public sealed class ExecutorTests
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

        private sealed class Probe : ITextSink
        {
            internal Action<MethodSegment, ExecutionContext> OnExecute;
            internal Action<InterruptReason> OnInterrupt;
            internal int Disposals;
            internal int Calls;
            internal readonly List<InterruptReason> Interrupts = new();

            public void Execute(TextSegment segment, ExecutionContext context) =>
                throw new AssertionException("Unexpected text unit.");

            public void Execute(MethodSegment segment, ExecutionContext context)
            {
                ++Calls;
                OnExecute?.Invoke(segment, context);
            }

            public void Interrupt(IExecutionUnit unit, ExecutionContext context, InterruptReason reason)
            {
                Interrupts.Add(reason);
                OnInterrupt?.Invoke(reason);
            }

            public void Dispose() => ++Disposals;
        }

        private static ExecutionPlan Plan(params (ExecutionMode mode, Probe sink)[] units)
        {
            var stages = new Dictionary<ExecutionMode, List<IExecutionUnit>>();
            Probe current = null;
            var instances = new SinkContainer(_ => current);
            int order = 0;
            foreach (var (mode, sink) in units)
            {
                current = sink;
                if (!stages.TryGetValue(mode, out var list))
                    stages.Add(mode, list = new List<IExecutionUnit>());
                var instance = instances.GetOrCreate(typeof(Probe), 0, mode);
                list.Add(new MethodSegment(instance, 0, order++, () => { }));
            }
            return new ExecutionPlan(new TMP_TextInfo(), instances, stages);
        }

        private readonly List<string> _log = new();
        private Frames _frames;
        private Executor _executor;

        [SetUp]
        public void SetUp()
        {
            _log.Clear();
            _frames = new Frames();
            _executor = CreateExecutor();
        }

        private Executor CreateExecutor() =>
            new(_ => _log.Add("restore"), _ => _log.Add("submit"), _frames.Wait, () => 0.25f);

        [TearDown]
        public void TearDown()
        {
            _executor.Dispose();
            _frames.Advance();
        }

        private static void Finished(UniTask task)
        {
            Assert.That(task.Status, Is.Not.EqualTo(UniTaskStatus.Pending));
            task.GetAwaiter().GetResult();
        }

        [Test]
        public void FirstFrameStartsBothStages_ThenOnlyPendingUnitsRunUntilIdle()
        {
            var persistent = new Probe();
            var appear = new Probe();
            var clocks = new List<ExecutionContext>();
            persistent.OnExecute = (unit, context) =>
            {
                _log.Add("p" + context.Iteration);
                clocks.Add(context);
                if (context.Iteration == 2) context.TryComplete(unit);
            };
            appear.OnExecute = (unit, context) =>
            {
                _log.Add("a" + context.Iteration);
                clocks.Add(context);
                context.TryComplete(unit);
            };
            var task = _executor.RunAsync(() => Plan((Appearance, appear), (Persistence, persistent)));
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Pending));
            _frames.Advance();
            Finished(task);
            _frames.Advance();
            CollectionAssert.AreEqual(new[] { "restore", "p1", "a1", "submit", "restore", "p2", "submit" }, _log);
            Assert.That(clocks[0], Is.SameAs(clocks[2]));
            Assert.That(clocks[1], Is.Not.SameAs(clocks[0]));
            Assert.That(clocks[1].ElapsedTime, Is.Zero);
            Assert.That(clocks[0].ElapsedTime, Is.EqualTo(0.25f));
            Assert.That(persistent.Disposals, Is.Zero);
        }

        [Test]
        public void PlaybackSpeed_IsSharedAcrossStagesAndAffectsOnlyFutureTime()
        {
            float speed = 2f;
            var persistence = new List<(float Delta, float Elapsed)>();
            var appearance = new List<(float Delta, float Elapsed)>();
            var persistent = new Probe
            {
                OnExecute = (_, context) =>
                {
                    persistence.Add((context.DeltaTime, context.ElapsedTime));
                    if (context.Iteration == 2) speed = 0f;
                }
            };
            var appear = new Probe
            {
                OnExecute = (_, context) => appearance.Add((context.DeltaTime, context.ElapsedTime))
            };

            _executor.Dispose();
            _executor = new Executor(_ => { }, _ => { }, _frames.Wait, () => 0.25f,
                deltaTime => new ExecutionFrame(deltaTime, speed));

            var playing = _executor.RunAsync(() => Plan((Persistence, persistent), (Appearance, appear)));
            _frames.Advance();
            _frames.Advance();
            speed = 0.5f;
            _frames.Advance();

            var expected = new[] { (0f, 0f), (0.5f, 0.5f), (0f, 0.5f), (0.125f, 0.625f) };
            CollectionAssert.AreEqual(expected, persistence);
            CollectionAssert.AreEqual(expected, appearance);

            _executor.Interrupt(InterruptReason.Replace);
            _frames.Advance();
            Finished(playing);
        }

        [Test]
        public void NormalSwitch_PresentsExitOverPersistenceBeforeReleasingAndWriting()
        {
            var persistenceDeltas = new List<float>();
            var exitDeltas = new List<float>();
            var persistent = new Probe
            {
                OnExecute = (_, c) =>
                {
                    persistenceDeltas.Add(c.DeltaTime);
                    _log.Add("p" + c.Iteration);
                }
            };
            var appear = new Probe { OnExecute = (_, c) => Assert.That(c.DeltaTime, Is.Zero) };
            var exit = new Probe
            {
                OnExecute = (unit, c) =>
                {
                    exitDeltas.Add(c.DeltaTime);
                    _log.Add("exit" + c.Iteration);
                    if (c.Iteration == 2) c.TryComplete(unit);
                }
            };
            var first = _executor.RunAsync(() =>
                Plan((Persistence, persistent), (Appearance, appear), (Disappearance, exit)));
            _log.Clear();
            var second = _executor.RunAsync(() =>
            {
                Assert.That(exit.Disposals, Is.EqualTo(1));
                Assert.That(persistent.Disposals, Is.EqualTo(1));
                _log.Add("write");
                return null;
            });
            Assert.That(_log, Is.Empty);
            _frames.Advance();
            Finished(first);
            _frames.Advance();
            Assert.That(exit.Disposals, Is.Zero);
            _frames.Advance();
            Finished(second);
            CollectionAssert.AreEqual(new[] { "restore", "p2", "exit1", "submit",
                "restore", "p3", "exit2", "submit", "write" }, _log);
            CollectionAssert.AreEqual(new[] { 0f, 0.25f, 0.25f }, persistenceDeltas);
            CollectionAssert.AreEqual(new[] { 0.25f, 0.25f }, exitDeltas);
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, appear.Interrupts);
            Assert.That(exit.Interrupts, Is.Empty);
        }

        [Test]
        public void ExitOnly_WaitsForSwitch_SecondRequestSupersedesPendingWrite()
        {
            var exit = new Probe();
            Finished(_executor.RunAsync(() => Plan((Disappearance, exit))));
            Assert.That(_log, Is.Empty);
            var pending = _executor.RunAsync(() => throw new AssertionException("Stale write"));
            _frames.Advance();
            Assert.That(exit.Calls, Is.EqualTo(1));
            Finished(_executor.RunAsync(() => null));
            _frames.Advance();
            Finished(pending);
            Assert.That(exit.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, exit.Interrupts);
            CollectionAssert.AreEqual(new[] { "restore", "submit" }, _log);
        }

        [Test]
        public void ReentrantReplace_StopsBetweenUnits_DefersWriteAndSuppressesStaleSubmit()
        {
            var old = new Probe();
            UniTask next = default;
            old.OnExecute = (_, _) =>
            {
                next = _executor.RunAsync(() =>
                {
                    Assert.That(old.Disposals, Is.EqualTo(1));
                    _log.Add("new");
                    return null;
                });
                Assert.That(old.Disposals, Is.Zero);
            };
            Finished(_executor.RunAsync(() => Plan((Persistence, old), (Persistence, old))));
            Assert.That(old.Calls, Is.EqualTo(1));
            Assert.That(old.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "restore" }, _log);
            _frames.Advance();
            Finished(next);
            CollectionAssert.AreEqual(new[] { "restore", "new" }, _log);
        }

        [Test]
        public void Skip_SubmitsFinalStateOnce_AndKeepsExitAvailable()
        {
            var appear = new Probe { OnInterrupt = r => _log.Add(r.ToString()) };
            var exit = new Probe();
            var first = _executor.RunAsync(() => Plan((Appearance, appear), (Disappearance, exit)));
            _log.Clear();
            _executor.Interrupt(InterruptReason.Skip);
            _executor.Interrupt(InterruptReason.Skip);
            _frames.Advance();
            Finished(first);
            CollectionAssert.AreEqual(new[] { "restore", "Skip", "submit" }, _log);
            Assert.That(appear.Disposals, Is.Zero);
            var next = _executor.RunAsync(() => null);
            _frames.Advance();
            Assert.That(exit.Calls, Is.EqualTo(1));
            _executor.Interrupt(InterruptReason.Skip);
            _frames.Advance();
            Finished(next);
            CollectionAssert.AreEqual(new[] { InterruptReason.Skip }, exit.Interrupts);
            Assert.That(exit.Disposals, Is.EqualTo(1));
        }

        [Test]
        public void ReentrantSkip_FinalizesAppearanceAndKeepsRenderingPersistence()
        {
            var elapsed = new List<float>();
            var persistent = new Probe
            {
                OnExecute = (_, context) =>
                {
                    elapsed.Add(context.ElapsedTime);
                    _executor.Interrupt(InterruptReason.Skip);
                }
            };
            var appear = new Probe();

            var task = _executor.RunAsync(() => Plan((Persistence, persistent), (Appearance, appear)));

            CollectionAssert.AreEqual(new[] { "restore", "restore", "submit" }, _log);
            CollectionAssert.AreEqual(new[] { InterruptReason.Skip }, appear.Interrupts);
            Assert.That(appear.Calls, Is.Zero);
            Assert.That(persistent.Interrupts, Is.Empty);
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Pending));

            _log.Clear();
            _executor.Interrupt(InterruptReason.Skip);
            Assert.That(_log, Is.Empty);
            _frames.Advance();

            CollectionAssert.AreEqual(new[] { "restore", "submit" }, _log);
            CollectionAssert.AreEqual(new[] { 0f, 0f, 0.25f }, elapsed);
        }

        [TestCase(InterruptReason.Disable)]
        [TestCase(InterruptReason.Destroy)]
        [TestCase(InterruptReason.Replace)]
        public void Stop_CleansOnlyStartedStages_AndRevokesDelayedWork(InterruptReason reason)
        {
            var running = new Probe();
            var unused = new Probe();
            var task = _executor.RunAsync(() => Plan((Persistence, running), (Disappearance, unused)));
            _executor.Interrupt(reason);
            _executor.Interrupt(reason);
            _frames.Advance();
            Finished(task);
            CollectionAssert.AreEqual(new[] { reason }, running.Interrupts);
            Assert.That(unused.Interrupts, Is.Empty);
            Assert.That(running.Disposals, Is.EqualTo(1));
            Assert.That(unused.Disposals, Is.EqualTo(1));
            Assert.That(running.Calls, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "restore", "submit" }, _log);
            if (reason == InterruptReason.Destroy)
                Assert.Throws<ObjectDisposedException>(() => Finished(_executor.RunAsync(() => null)));
            else Finished(_executor.RunAsync(() => null));
        }

        [Test]
        public void ForcedReplacementWithFailedBuild_DoesNotResumePreviousPlan()
        {
            var old = new Probe();
            var exit = new Probe();
            var task = _executor.RunAsync(() => Plan((Persistence, old), (Disappearance, exit)));
            Assert.Throws<FormatException>(() =>
                Finished(_executor.RunAsync(() => throw new FormatException(), replace: true)));
            _frames.Advance();
            Finished(task);
            Assert.That(old.Disposals, Is.EqualTo(1));
            Assert.That(exit.Calls, Is.Zero);
            Assert.That(exit.Disposals, Is.EqualTo(1));
            Finished(_executor.RunAsync(() => Plan()));
        }

        [Test]
        public void ExecuteFailure_InterruptsOtherStages_EvenWhenOneInterruptFails()
        {
            var failing = new Probe
            {
                OnExecute = (_, _) => throw new FormatException(),
                OnInterrupt = _ => throw new InvalidOperationException()
            };
            var other = new Probe();
            var error = Assert.Throws<AggregateException>(() =>
                Finished(_executor.RunAsync(() => Plan((Persistence, failing), (Appearance, other)))));
            Assert.That(error.Flatten().InnerExceptions, Has.Count.EqualTo(2));
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, other.Interrupts);
            Assert.That(failing.Disposals, Is.EqualTo(1));
            Assert.That(other.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "restore" }, _log);
            Finished(_executor.RunAsync(() => null));
        }

        [Test]
        public void FailedSkip_ReleasesTheWholePlan_WithoutAStaleContinuation()
        {
            var failing = new Probe { OnInterrupt = _ => throw new InvalidOperationException() };
            var other = new Probe();
            var task = _executor.RunAsync(() => Plan((Appearance, failing), (Persistence, other)));
            Assert.Throws<AggregateException>(() => _executor.Interrupt(InterruptReason.Skip));
            Assert.That(failing.Disposals, Is.EqualTo(1));
            Assert.That(other.Disposals, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { InterruptReason.Replace }, other.Interrupts);
            _frames.Advance();
            Finished(task);
            CollectionAssert.AreEqual(new[] { "restore", "submit", "restore" }, _log);
            Finished(_executor.RunAsync(() => null));
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator DefaultClock_ResumesThroughUniTaskPlayerLoop()
        {
            using var driver = new Executor(_ => { }, _ => _log.Add("submit"));
            var probe = new Probe
            {
                OnExecute = (unit, context) =>
                {
                    if (context.Iteration == 2) context.TryComplete(unit);
                }
            };
            var task = driver.RunAsync(() => Plan((Appearance, probe)));
            Assert.That(probe.Calls, Is.EqualTo(1));
            // Editor test updates can run many times without advancing a Unity player frame.
            double deadline = UnityEditor.EditorApplication.timeSinceStartup + 5;
            while (task.Status == UniTaskStatus.Pending && UnityEditor.EditorApplication.timeSinceStartup < deadline)
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
            Finished(task);
            Assert.That(probe.Calls, Is.EqualTo(2));
            Assert.That(_log.Count, Is.EqualTo(2));
        }

        [Test]
        public void SeparateHosts_AdvanceIndependently_AndStaleDriverCannotUnlockNewWriter()
        {
            using var second = CreateExecutor();
            var old = new Probe();
            var current = new Probe();
            var other = new Probe();
            var first = _executor.RunAsync(() => Plan((Persistence, old)));
            var parallel = second.RunAsync(() => Plan((Persistence, other)));
            var replacement = _executor.RunAsync(() => Plan((Persistence, current)), replace: true);
            _frames.Advance();
            Finished(first);
            Assert.That(old.Calls, Is.EqualTo(1));
            Assert.That(current.Calls, Is.EqualTo(2));
            Assert.That(other.Calls, Is.EqualTo(2));
            _executor.Dispose();
            _frames.Advance();
            Finished(replacement);
            Assert.That(current.Calls, Is.EqualTo(2));
            Assert.That(other.Calls, Is.EqualTo(3));
            second.Dispose();
            _frames.Advance();
            Finished(parallel);
        }
    }
}
