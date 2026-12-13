using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.Management;
using Hedra.EntitySystem;
using NUnit.Framework;

namespace HedraTests.EntitySystem
{
    [NonParallelizable]
    public class EntityComponentDispatchTest
    {
        private class Counter : IComponent<IEntity>
        {
            public string Name;
            public List<string> Events;
            public Action OnUpdate;
            public int Updates;
            public int Disposals;
            public void Update() { Updates++; Events?.Add(Name); OnUpdate?.Invoke(); }
            public void Dispose() { Disposals++; Events?.Add("dispose:" + Name); }
            public void Draw() { }
        }

        private sealed class CriticalCounter : Counter { }
        private sealed class MiddleCounter : Counter { }
        private interface ITarget { }
        private sealed class TargetCounter : Counter, ITarget { }
        private sealed class MissingCounter : Counter { }
        private sealed class EqualTargetCounter : Counter, ITarget
        {
            public override bool Equals(object Other) => Other is Counter;
            public override int GetHashCode() => 0;
        }
        private struct ValueCounter : IComponent<IEntity>
        {
            public int Value;
            public void Update() { }
            public void Draw() { }
            public void Dispose() { }
        }
        private sealed class LegacyComponentSearch
        {
            private readonly List<IComponent<IEntity>> _components;
            public LegacyComponentSearch(Entity Entity) => _components = (List<IComponent<IEntity>>)typeof(Entity)
                .GetField("_components", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Entity);
            public T SearchComponent<T>()
            {
                for (var i = 0; i < _components.Count; i++)
                    if (_components[i] is T variable) return variable;
                return default;
            }
        }
        private static readonly Func<IComponent<IEntity>, bool> Normal = component => !(component is CriticalCounter);
        private static readonly Func<IComponent<IEntity>, bool> Critical = component => component is CriticalCounter;

        private static (Entity Entity, Action<Func<IComponent<IEntity>, bool>> Dispatch) CreateEntity()
        {
            // Exercise real component registration/dispatch without physics,
            // rendering, a model constructor, or any asset initialization.
            var entity = (Entity)FormatterServices.GetUninitializedObject(typeof(Entity));
            typeof(Entity).GetField("_components", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(entity, new List<IComponent<IEntity>>());
            typeof(Entity).GetField("_componentsLock", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(entity, new object());
            typeof(Entity).GetField("_tickSystem", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(entity, new TickSystem());
            var dispatch = (Action<Func<IComponent<IEntity>, bool>>)typeof(Entity)
                .GetMethod("UpdateComponents", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<Func<IComponent<IEntity>, bool>>), entity);
            return (entity, dispatch);
        }

        [Test]
        public void MutationDuringDispatchKeepsTheCurrentSnapshotAndRefreshesTheNextPhase()
        {
            var (entity, dispatch) = CreateEntity();
            var events = new List<string>();
            var a = new Counter { Name = "A", Events = events };
            var b = new Counter { Name = "B", Events = events };
            var c = new Counter { Name = "C", Events = events };
            var d = new CriticalCounter { Name = "D", Events = events };
            c.OnUpdate = () => { c.OnUpdate = null; entity.RemoveComponent(b); entity.AddComponent(d); };
            entity.AddComponent(a); entity.AddComponent(b); entity.AddComponent(c);
            dispatch(Normal);
            CollectionAssert.AreEqual(new[] { "C", "dispose:B", "B", "A" }, events);
            events.Clear(); dispatch(Critical);
            CollectionAssert.AreEqual(new[] { "D" }, events);
            CollectionAssert.AreEqual(new Counter[] { a, c, d }, entity.GetComponents<Counter>());
            var exposed = entity.GetComponents<Counter>(); exposed[0] = null;
            Assert.AreSame(a, entity.SearchComponent<Counter>());
            events.Clear(); dispatch(Normal);
            CollectionAssert.AreEqual(new[] { "C", "A" }, events);
        }

        [Test]
        public void RegistrationEventsRunBeforeInsertionAndAllowNestedRegistration()
        {
            var (entity, dispatch) = CreateEntity();
            var a = new Counter { Name = "A" };
            var outer = new Counter { Name = "outer" };
            var nested = new Counter { Name = "nested" };
            entity.AddComponent(a); dispatch(Normal);
            entity.ComponentAdded += component =>
            {
                Assert.That(entity.GetComponents<Counter>(), Does.Not.Contain(component));
                if (ReferenceEquals(component, outer)) entity.AddComponent(nested);
            };
            entity.AddComponent(outer);
            CollectionAssert.AreEqual(new[] { a, nested, outer }, entity.GetComponents<Counter>());
            dispatch(Normal);
            Assert.AreEqual(2, a.Updates);
            Assert.AreEqual(1, outer.Updates);
            Assert.AreEqual(1, nested.Updates);
        }

        [Test]
        public void DuplicatesFirstRemovalAndDisposalOfAbsentComponentsRemainUnchanged()
        {
            var (entity, dispatch) = CreateEntity();
            var component = new Counter();
            entity.AddComponent(component); entity.AddComponent(component);
            dispatch(Normal); Assert.AreEqual(2, component.Updates);
            entity.RemoveComponent(component, false);
            dispatch(Normal); Assert.AreEqual(3, component.Updates); Assert.AreEqual(0, component.Disposals);
            entity.RemoveComponent(component);
            dispatch(Normal); Assert.AreEqual(3, component.Updates); Assert.AreEqual(1, component.Disposals);
            entity.RemoveComponent(component);
            Assert.AreEqual(2, component.Disposals);
        }

        [Test]
        public void ReentrantDispatchAndExceptionsDoNotLoseMutations()
        {
            var (entity, dispatch) = CreateEntity();
            var events = new List<string>();
            var first = new Counter { Name = "first", Events = events };
            var last = new Counter { Name = "last", Events = events };
            var added = new CriticalCounter { Name = "added", Events = events };
            entity.AddComponent(first); entity.AddComponent(last);
            last.OnUpdate = () => { last.OnUpdate = null; entity.AddComponent(added); dispatch(Critical); };
            dispatch(Normal);
            CollectionAssert.AreEqual(new[] { "last", "added", "first" }, events);
            last.OnUpdate = () => { last.OnUpdate = null; entity.RemoveComponent(first, false); throw new InvalidOperationException(); };
            Assert.Throws<InvalidOperationException>(() => dispatch(Normal));
            events.Clear(); dispatch(Normal);
            CollectionAssert.AreEqual(new[] { "last" }, events);
        }

        [Test]
        public void ConcurrentMutationAndDispatchKeepWholeSnapshots()
        {
            var (entity, dispatch) = CreateEntity();
            var stable = new Counter();
            var temporary = new Counter();
            entity.AddComponent(stable);
            Parallel.Invoke(() =>
            {
                for (var i = 0; i < 1000; i++) { entity.AddComponent(temporary); entity.RemoveComponent(temporary, false); }
            }, () => { for (var i = 0; i < 1000; i++) dispatch(Normal); });
            Assert.AreEqual(1000, stable.Updates);
            CollectionAssert.AreEqual(new[] { stable }, entity.GetComponents<Counter>());
        }

        [Test]
        public void RemovedComponentsAreNotRetainedUntilAnotherUpdate()
        {
            var (entity, dispatch) = CreateEntity();
            var weak = AddDispatchAndRemove(entity, dispatch);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Assert.IsFalse(weak.IsAlive);
            GC.KeepAlive(entity);
        }

        [Test]
        public void CachedSearchPreservesFirstMatchDuplicatesAndMissingTypes()
        {
            var (entity, _) = CreateEntity();
            var first = new Counter(); var a = new TargetCounter(); var b = new TargetCounter();
            entity.AddComponent(first);
            Assert.IsNull(entity.SearchComponent<ITarget>());
            entity.AddComponent(a); entity.AddComponent(b); entity.AddComponent(a);
            Assert.AreSame(first, entity.SearchComponent<Counter>());
            Assert.AreSame(a, entity.SearchComponent<ITarget>());
            Assert.AreSame(a, entity.SearchComponent<TargetCounter>());
            entity.RemoveComponent(a, false);
            Assert.AreSame(b, entity.SearchComponent<ITarget>());
            entity.RemoveComponent(b, false);
            Assert.AreSame(a, entity.SearchComponent<ITarget>());
            entity.RemoveComponent(a, false);
            Assert.IsNull(entity.SearchComponent<ITarget>());
            entity.RemoveComponent(first, false);
            Assert.IsNull(entity.SearchComponent<Counter>());
            entity.AddComponent(b);
            Assert.AreSame(b, entity.SearchComponent<Counter>());
            Assert.AreSame(b, entity.SearchComponent<ITarget>());
        }

        [Test]
        public void CachedSearchSupportsBoxedValueTypesNullableTypesAndEqualityRemoval()
        {
            var (entity, _) = CreateEntity();
            entity.AddComponent(new Counter());
            Assert.IsNull(entity.SearchComponent<ValueCounter?>());
            Assert.AreEqual(0, entity.SearchComponent<int>());
            var value = (IComponent<IEntity>)new ValueCounter { Value = 42 };
            entity.AddComponent(value);
            Assert.AreEqual(42, entity.SearchComponent<ValueCounter>().Value);
            Assert.AreEqual(42, entity.SearchComponent<ValueCounter?>().Value.Value);
            entity.RemoveComponent(value, false);
            Assert.IsNull(entity.SearchComponent<ValueCounter?>());
            var target = new EqualTargetCounter();
            entity.AddComponent(target);
            Assert.AreSame(target, entity.SearchComponent<ITarget>());
            entity.RemoveComponent(new Counter(), false);
            Assert.IsNull(entity.SearchComponent<ITarget>());
        }

        [Test]
        public void SearchDuringRegistrationSeesNestedInsertionsBeforeOuterInsertion()
        {
            var (entity, _) = CreateEntity();
            entity.AddComponent(new Counter());
            var outer = new TargetCounter(); var nested = new TargetCounter();
            Assert.IsNull(entity.SearchComponent<ITarget>());
            entity.ComponentAdded += component =>
            {
                Assert.IsNull(entity.SearchComponent<ITarget>());
                if (!ReferenceEquals(component, outer)) return;
                entity.AddComponent(nested);
                Assert.AreSame(nested, entity.SearchComponent<ITarget>());
            };
            entity.AddComponent(outer);
            Assert.AreSame(nested, entity.SearchComponent<ITarget>());
            entity.RemoveComponent(nested, false);
            Assert.AreSame(outer, entity.SearchComponent<ITarget>());
        }

        [Test]
        public void ConcurrentSearchAndMembershipChangesKeepCachedResultsValid()
        {
            var (entity, _) = CreateEntity();
            entity.AddComponent(new Counter());
            var stable = new TargetCounter(); var temporary = new MissingCounter();
            entity.AddComponent(stable);
            Parallel.Invoke(() =>
            {
                for (var i = 0; i < 10000; i++) { entity.AddComponent(temporary); entity.RemoveComponent(temporary, false); }
            }, () =>
            {
                for (var i = 0; i < 10000; i++)
                {
                    Assert.AreSame(stable, entity.SearchComponent<ITarget>());
                    var result = entity.SearchComponent<MissingCounter>();
                    Assert.That(result == null || ReferenceEquals(result, temporary));
                }
            });
            Assert.IsNull(entity.SearchComponent<MissingCounter>());
            entity.RemoveComponent(stable, false);
            Assert.IsNull(entity.SearchComponent<ITarget>());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference AddDispatchAndRemove(Entity Entity, Action<Func<IComponent<IEntity>, bool>> Dispatch)
        {
            Entity.AddComponent(new Counter());
            var component = new TargetCounter();
            Entity.AddComponent(component); Dispatch(Normal);
            Assert.AreSame(component, Entity.SearchComponent<ITarget>());
            Entity.RemoveComponent(component, false);
            return new WeakReference(component);
        }

        [TestCase(8, false)]
        [TestCase(24, false)]
        [TestCase(64, false)]
        [TestCase(24, true)]
        public void MeasureComponentDispatch(int Components, bool Churn)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ENTITY_COMPONENT_BENCHMARK") != "1") Assert.Ignore("Opt-in dispatch benchmark; excludes model, physics and component workload");
            const int actors = 64;
            const int frames = 128;
            var entities = new Entity[actors];
            var dispatchers = new Action<Func<IComponent<IEntity>, bool>>[actors];
            var temporary = new Counter();
            for (var actor = 0; actor < actors; actor++)
            {
                (entities[actor], dispatchers[actor]) = CreateEntity();
                for (var i = 0; i < Components; i++)
                    entities[actor].AddComponent(i == 0 ? new CriticalCounter() : new Counter());
            }
            var elapsed = new double[15];
            var allocations = new long[15];
            for (var sample = -4; sample < elapsed.Length; sample++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++)
                {
                    dispatchers[actor](Normal);
                    if (Churn) { entities[actor].AddComponent(temporary); entities[actor].RemoveComponent(temporary, false); }
                    dispatchers[actor](Critical);
                }
                if (sample < 0) continue;
                elapsed[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Array.Sort(elapsed);
            TestContext.Progress.WriteLine($"ENTITY_COMPONENT_BENCH components={Components} churn={Churn} actors={actors} median_frame_ms={elapsed[7]:F4} allocated_per_frame={allocations.Average():F0}");
        }

        [TestCase(8, 0, true)]
        [TestCase(8, 0, false)]
        [TestCase(24, 0, true)]
        [TestCase(24, 0, false)]
        [TestCase(64, 0, true)]
        [TestCase(64, 0, false)]
        [TestCase(24, 1, true)]
        [TestCase(24, 1, false)]
        [TestCase(24, 8, true)]
        [TestCase(24, 8, false)]
        public void MeasureComponentSearch(int Components, int ChurnInterval, bool Legacy)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ENTITY_SEARCH_BENCHMARK") != "1") Assert.Ignore("Opt-in component-search CPU benchmark");
            const int actors = 64, frames = 128, queries = 32;
            var entities = new Entity[actors]; var legacy = new LegacyComponentSearch[actors]; var temporary = new Counter();
            for (var actor = 0; actor < actors; actor++)
            {
                (entities[actor], _) = CreateEntity();
                for (var i = 0; i < Components; i++) entities[actor].AddComponent(
                    i == Components - 1 ? new TargetCounter() : i == Components / 2 ? new MiddleCounter() : new Counter());
                legacy[actor] = new LegacyComponentSearch(entities[actor]);
            }
            var elapsed = new double[15]; var allocations = new long[15]; var matches = 0;
            for (var sample = -6; sample < 15; sample++)
            {
                matches = 0; var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++)
                {
                    var entity = entities[actor];
                    if (ChurnInterval > 0 && frame % ChurnInterval == 0) { entity.AddComponent(temporary); entity.RemoveComponent(temporary, false); }
                    if (Legacy)
                    {
                        var search = legacy[actor];
                        for (var query = 0; query < queries; query++)
                        {
                            var value = (query & 3) switch { 0 => search.SearchComponent<Counter>(), 1 => search.SearchComponent<MiddleCounter>(),
                                2 => search.SearchComponent<ITarget>(), _ => (object)search.SearchComponent<MissingCounter>() };
                            if (value != null) matches++;
                        }
                    }
                    else for (var query = 0; query < queries; query++)
                    {
                        var value = (query & 3) switch { 0 => entity.SearchComponent<Counter>(), 1 => entity.SearchComponent<MiddleCounter>(),
                            2 => entity.SearchComponent<ITarget>(), _ => (object)entity.SearchComponent<MissingCounter>() };
                        if (value != null) matches++;
                    }
                }
                if (sample < 0) continue;
                elapsed[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Array.Sort(elapsed); Assert.AreEqual(actors * frames * queries * 3 / 4, matches);
            TestContext.Progress.WriteLine($"ENTITY_SEARCH_BENCH legacy={Legacy} components={Components} churn_interval={ChurnInterval} actors={actors} queries_per_actor={queries} median_frame_ms={elapsed[7]:F6} allocated_per_frame={allocations.Average():F0}");
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void MeasureFirstComponentSearch(bool Legacy, bool Churn)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_ENTITY_SEARCH_BENCHMARK") != "1") Assert.Ignore("Opt-in first-component CPU benchmark");
            const int actors = 64, frames = 128, queries = 32;
            var entities = new Entity[actors]; var legacy = new LegacyComponentSearch[actors];
            var temporary = new Counter(); var matches = 0;
            for (var actor = 0; actor < actors; actor++)
            {
                (entities[actor], _) = CreateEntity();
                for (var i = 0; i < 24; i++) entities[actor].AddComponent(new Counter());
                legacy[actor] = new LegacyComponentSearch(entities[actor]);
            }
            Action search = Legacy ? () =>
            {
                for (var actor = 0; actor < actors; actor++)
                for (var query = 0; query < queries; query++)
                    if (legacy[actor].SearchComponent<Counter>() != null) matches++;
            } : () =>
            {
                for (var actor = 0; actor < actors; actor++)
                for (var query = 0; query < queries; query++)
                    if (entities[actor].SearchComponent<Counter>() != null) matches++;
            };
            var elapsed = new double[15]; var allocations = new long[15];
            for (var sample = -6; sample < 15; sample++)
            {
                matches = 0; var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                {
                    if (Churn) foreach (var entity in entities) { entity.AddComponent(temporary); entity.RemoveComponent(temporary, false); }
                    search();
                }
                if (sample < 0) continue;
                elapsed[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Array.Sort(elapsed); Assert.AreEqual(actors * frames * queries, matches);
            TestContext.Progress.WriteLine($"ENTITY_FIRST_SEARCH_BENCH legacy={Legacy} churn={Churn} actors={actors} queries_per_actor={queries} median_frame_ms={elapsed[7]:F6} allocated_per_frame={allocations.Average():F0}");
        }
    }
}
