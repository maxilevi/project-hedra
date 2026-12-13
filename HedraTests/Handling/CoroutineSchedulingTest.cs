using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra.Core;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.Management;
using Hedra.EntitySystem;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Handling
{
    [NonParallelizable]
    public class CoroutineSchedulingTest
    {
        private Dictionary<FieldInfo, object> _timeState;
        private float _timeScale;
        private bool _paused;
        private sealed class Scheduler
        {
            public Action<Func<IEnumerator>> Add;
            public Action Update, Clear;
            public Func<int> Count;
            public Func<float, IEnumerator> Wait;
            public Action<Func<object[], IEnumerator>, object[]> AddParameters;
        }
        private static Scheduler Create(bool Previous) => Previous ? new Scheduler {
            Add = PreviousRoutineManager.StartRoutine, Update = PreviousRoutineManager.Update,
            Clear = PreviousRoutineManager.Clear, Count = () => PreviousRoutineManager.Count,
            Wait = PreviousRoutineManager.WaitForSeconds, AddParameters = PreviousRoutineManager.StartRoutine
        } : new Scheduler {
            Add = RoutineManager.StartRoutine, Update = RoutineManager.Update,
            Clear = RoutineManager.Clear, Count = () => RoutineManager.Count,
            Wait = RoutineManager.WaitForSeconds, AddParameters = RoutineManager.StartRoutine
        };
        private sealed class Probe : IEnumerator, IDisposable
        {
            public int Remaining, Calls, Disposals;
            public Func<bool> Step;
            public bool MoveNext() { Calls++; return Step != null ? Step() : Remaining-- > 0; }
            public object Current => null;
            public void Reset() => throw new NotSupportedException();
            public void Dispose() { Disposals++; }
        }
        [SetUp]
        public void Setup()
        {
            Time.RegisterThread();
            _timeState = typeof(Time.TimeProvider).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .ToDictionary(field => field, field => field.GetValue(Time.Current));
            _timeScale = Time.TimeScale;
            _paused = GameSettings.Paused; GameSettings.Paused = false;
            Time.Set(1.0 / 60, false);
            RoutineManager.Clear(); PreviousRoutineManager.Clear();
        }
        [TearDown]
        public void Cleanup()
        {
            RoutineManager.Clear(); PreviousRoutineManager.Clear();
            foreach (var entry in _timeState) entry.Key.SetValue(Time.Current, entry.Value);
            typeof(Time).GetProperty(nameof(Time.TimeScale)).SetValue(null, _timeScale);
            GameSettings.Paused = _paused;
        }

        private static int Lifetime(int Id, int Pattern) => Pattern == 0 ? 0 : Pattern == 1 ? 8 :
            Pattern == 2 ? (Id < 16 ? 0 : 8) : Pattern == 3 ? Id % 3 : Pattern == 4 ? (Id < 16 ? 8 : 0) :
            Id == (Pattern == 5 ? 0 : Pattern == 6 ? 16 : 31) ? 0 : 8;
        private static List<string> Trace(bool Previous, int Pattern, bool ObserveCount)
        {
            var scheduler = Create(Previous); scheduler.Clear(); var log = new List<string>();
            var probes = new List<Probe>();
            for (var id = 0; id < 32; id++)
            {
                var captured = id; var remaining = Lifetime(id, Pattern);
                var probe = new Probe { Step = () => {
                    log.Add("step:" + captured + (ObserveCount ? ":count=" + scheduler.Count() : ""));
                    return remaining-- > 0;
                } };
                probes.Add(probe); scheduler.Add(() => probe);
            }
            for (var frame = 0; frame < 10; frame++)
            {
                log.Add("before:" + scheduler.Count()); scheduler.Update(); log.Add("after:" + scheduler.Count());
            }
            Assert.That(probes.Sum(p => p.Disposals), Is.Zero, "Removal must retain the existing no-Dispose contract");
            return log;
        }
        [TestCase(0, false)] [TestCase(1, false)] [TestCase(2, false)] [TestCase(3, false)] [TestCase(4, false)]
        [TestCase(0, true)] [TestCase(1, true)] [TestCase(2, true)] [TestCase(3, true)] [TestCase(4, true)]
        [TestCase(5, false)] [TestCase(6, false)] [TestCase(7, false)]
        [TestCase(5, true)] [TestCase(6, true)] [TestCase(7, true)]
        public void CompletionOrderAndVisibleCountsMatchImmediateRemoval(int Pattern, bool ObserveCount)
            => CollectionAssert.AreEqual(Trace(true, Pattern, ObserveCount), Trace(false, Pattern, ObserveCount));

        private static List<string> Mutations(bool Previous, int Scenario)
        {
            var scheduler = Create(Previous); scheduler.Clear(); var log = new List<string>();
            var acted = false; var nested = false;
            for (var id = 0; id < 6; id++)
            {
                var captured = id; var calls = 0;
                scheduler.Add(() => new Probe { Step = () => {
                    log.Add($"step:{captured}:{calls++}");
                    if (captured == (Scenario == 6 ? 2 : 3) && !acted)
                    {
                        acted = true;
                        if (Scenario == 0) scheduler.Add(() => {
                            log.Add("factory-count:" + scheduler.Count());
                            return new Probe { Step = () => { log.Add("added"); return false; } };
                        });
                        if (Scenario == 1) throw new InvalidOperationException("expected callback failure");
                        if (Scenario == 2 || Scenario == 3) scheduler.Clear();
                        if (Scenario == 7) scheduler.Add(() => new Probe { Step = () => { log.Add("nested-added"); return true; } });
                        if ((Scenario == 4 || Scenario == 6 || Scenario == 7) && !nested) { nested = true; scheduler.Update(); }
                        if (Scenario == 5) scheduler.Add(() => null);
                    }
                    return captured % 2 == 0 || Scenario == 3 && captured == 3;
                } });
            }
            for (var frame = 0; frame < 4; frame++)
            {
                try { scheduler.Update(); log.Add("ok"); }
                catch (Exception exception) { log.Add("throw:" + exception.GetType().Name); }
                log.Add("count:" + scheduler.Count());
            }
            return log;
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
        public void QueuedFactoriesExceptionsClearAndReentryMatchImmediateRemoval(int Scenario)
            => CollectionAssert.AreEqual(Mutations(true, Scenario), Mutations(false, Scenario));

        [Test]
        public void RealWaitAndParameterizedCoroutinesRetainFrameTiming()
        {
            List<string> Run(bool Previous)
            {
                var scheduler = Create(Previous); scheduler.Clear(); var log = new List<string>();
                IEnumerator Wait(object[] Args)
                {
                    var wait = scheduler.Wait((float)Args[0]);
                    while (wait.MoveNext()) { log.Add("wait:" + scheduler.Count()); yield return null; }
                    log.Add("done:" + scheduler.Count());
                }
                scheduler.AddParameters(Wait, new object[] { .05f });
                foreach (var delta in new[] { 0.0, .01, .015, 0, .025, .01 })
                {
                    Time.Set(delta, false); scheduler.Update(); log.Add("after:" + scheduler.Count());
                }
                return log;
            }
            CollectionAssert.AreEqual(Run(true), Run(false));
        }

        private sealed class TimedComponent : IComponent<IEntity>
        {
            public int Disposals;
            public Action OnDispose;
            public void Dispose() { Disposals++; OnDispose?.Invoke(); }
            public void Update() { }
            public void Draw() { }
        }
        private static (Entity Entity, EntityComponentManager Manager, Func<object[], IEnumerator> Factory) ComponentOwner()
        {
            var entity = (Entity)FormatterServices.GetUninitializedObject(typeof(Entity));
            typeof(Entity).GetField("_components", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(entity, new List<IComponent<IEntity>>());
            typeof(Entity).GetField("_componentsLock", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(entity, new object());
            var manager = new EntityComponentManager(entity);
            var factory = (Func<object[], IEnumerator>)typeof(EntityComponentManager)
                .GetMethod("ForCoroutine", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<object[], IEnumerator>), manager);
            return (entity, manager, factory);
        }

        [Test]
        public void TimedComponentRegistrationOwnershipAndDisposalRemainIdentical()
        {
            List<string> Run(bool Previous)
            {
                var scheduler = Create(Previous); scheduler.Clear(); var log = new List<string>();
                var owners = Enumerable.Range(0, 4).Select(_ => ComponentOwner()).ToArray();
                var components = new TimedComponent[32];
                for (var i = 0; i < components.Length; i++)
                {
                    var id = i; var owner = owners[i % owners.Length];
                    var component = components[i] = new TimedComponent { OnDispose = () => log.Add("dispose:" + id + ":count=" + scheduler.Count()) };
                    scheduler.AddParameters(owner.Factory, new object[] { component, i % 3 * .02f });
                }
                for (var frame = 0; frame < 8; frame++)
                {
                    Time.Set(.01f, false); scheduler.Update();
                    log.Add("count:" + scheduler.Count());
                    foreach (var owner in owners) log.Add("owned:" + owner.Entity.GetComponents<TimedComponent>().Length);
                }
                Assert.That(components.All(c => c.Disposals == 1));
                return log;
            }
            CollectionAssert.AreEqual(Run(true), Run(false));
        }

        [TestCase(128)] [TestCase(1024)] [TestCase(4096)]
        public void MeasureTimedComponentCompletion(int Components)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_COROUTINE_BENCHMARK") != "1") Assert.Ignore("Opt-in timed component workload");
            var schedulers = new[] { Create(true), Create(false) };
            var times = new[] { new double[21], new double[21] }; var bytes = new[] { new long[21], new long[21] };
            for (var sample = -5; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 5 + order) % 2; var scheduler = schedulers[variant]; scheduler.Clear();
                var owners = Enumerable.Range(0, Math.Min(128, Components)).Select(_ => ComponentOwner()).ToArray();
                var components = new TimedComponent[Components];
                for (var i = 0; i < Components; i++)
                {
                    var owner = owners[i % owners.Length]; var component = components[i] = new TimedComponent();
                    scheduler.AddParameters(owner.Factory, new object[] { component, .01f });
                }
                for (var i = 0; i < Components; i++) scheduler.Add(() => new Probe { Remaining = 2 });
                Time.Set(.02f, false); scheduler.Update();
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                scheduler.Update();
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(scheduler.Count(), Is.EqualTo(Components));
                Assert.That(components.All(c => c.Disposals == 1));
                Assert.That(owners.All(o => o.Entity.GetComponents<TimedComponent>().Length == 0));
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
            }
            var ratios = Enumerable.Range(0, 21).Select(i => times[0][i] / times[1][i]).OrderBy(v => v).ToArray();
            foreach (var values in times) Array.Sort(values); foreach (var values in bytes) Array.Sort(values);
            TestContext.Progress.WriteLine($"TIMED_COMPONENT_BENCH components={Components} owners={Math.Min(128, Components)} previous_ms={times[0][10]:F6} current_ms={times[1][10]:F6} paired_speedup={ratios[10]:F4} previous_bytes={bytes[0][10]} current_bytes={bytes[1][10]} runtime={Environment.Version}");
        }

        [TestCase(256, 0)] [TestCase(2048, 0)] [TestCase(8192, 0)]
        [TestCase(256, 1)] [TestCase(2048, 1)] [TestCase(8192, 1)]
        [TestCase(256, 2)] [TestCase(2048, 2)] [TestCase(8192, 2)]
        [TestCase(256, 3)] [TestCase(2048, 3)] [TestCase(8192, 3)]
        [TestCase(256, 4)] [TestCase(2048, 4)] [TestCase(8192, 4)]
        [TestCase(256, 5)] [TestCase(2048, 5)] [TestCase(8192, 5)]
        public void MeasureCompletionChurn(int Count, int Pattern)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_COROUTINE_BENCHMARK") != "1") Assert.Ignore("Opt-in scheduler workload");
            var schedulers = new[] { Create(true), Create(false) };
            var times = new[] { new double[21], new double[21] }; var bytes = new[] { new long[21], new long[21] };
            for (var sample = -5; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 5 + order) % 2; var scheduler = schedulers[variant]; scheduler.Clear();
                var probes = new Probe[Count]; var alive = 0;
                for (var i = 0; i < Count; i++)
                {
                    var survives = Pattern == 0 || Pattern == 1 && i >= Count / 2 ||
                        Pattern == 2 && i % 2 == 0 || Pattern == 4 && i < Count / 2 || Pattern == 5 && i != 0;
                    if (survives) alive++;
                    var probe = probes[i] = new Probe { Remaining = survives ? 2 : 1 };
                    scheduler.Add(() => probe);
                }
                scheduler.Update(); // Register and yield once before the measured frame.
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                scheduler.Update();
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(scheduler.Count(), Is.EqualTo(alive));
                Assert.That(probes.All(p => p.Calls == 2 && p.Disposals == 0));
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
            }
            var ratios = Enumerable.Range(0, 21).Select(i => times[0][i] / times[1][i]).OrderBy(v => v).ToArray();
            foreach (var values in times) Array.Sort(values); foreach (var values in bytes) Array.Sort(values);
            TestContext.Progress.WriteLine($"COROUTINE_BENCH count={Count} pattern={Pattern} previous_ms={times[0][10]:F6} current_ms={times[1][10]:F6} paired_speedup={ratios[10]:F4} previous_bytes={bytes[0][10]} current_bytes={bytes[1][10]} runtime={Environment.Version}");
        }
    }
}
