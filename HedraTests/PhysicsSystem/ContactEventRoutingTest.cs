using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BulletSharp;
using Hedra;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.EntitySystem;
using Hedra.Framework;
using Moq;
using NUnit.Framework;
using BulletVector = BulletSharp.Math.Vector3;
using BulletMatrix = BulletSharp.Math.Matrix;

namespace HedraTests.PhysicsSystem
{
    [NonParallelizable]
    public class ContactEventRoutingTest
    {
        private static readonly Action<OnContactEvent, CollisionObject, CollisionObject> Routed =
            (Action<OnContactEvent, CollisionObject, CollisionObject>)typeof(BulletPhysics).Assembly
                .GetType("Hedra.Engine.Bullet.ContactEventRouter", true).GetMethod("Invoke",
                    BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(
                    typeof(Action<OnContactEvent, CollisionObject, CollisionObject>));
        private static readonly Action Scan = (Action)typeof(BulletPhysics)
            .GetMethod("CheckForCollisionEvents", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(Action));
        private static FieldInfo Field(string Name) => typeof(BulletPhysics).GetField(Name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo Contacts = typeof(PhysicsComponent).GetField("_sensorContacts", BindingFlags.Instance | BindingFlags.NonPublic);
        private Dictionary<FieldInfo, object> _previous;
        private IWorldProvider _previousWorld;
        private readonly List<Actor> _actors = new();
        private DiscreteDynamicsWorld NativeWorld => (DiscreteDynamicsWorld)Field("_dynamicsWorld").GetValue(null);

        [SetUp]
        public void Setup()
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            _previous = typeof(BulletPhysics).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => !f.IsLiteral && !f.IsInitOnly).ToDictionary(f => f, f => f.GetValue(null));
            foreach (var field in _previous.Keys)
                if (typeof(Delegate).IsAssignableFrom(field.FieldType)) field.SetValue(null, null);
            _previousWorld = World.Provider; World.Provider = new SimpleWorldProviderMock();
            BulletPhysics.Load(); BulletPhysics.UsedBytes = 0;
            Field("<ObjectsInSimulation>k__BackingField").SetValue(null, 0);
            NativeWorld.Gravity = BulletVector.Zero;
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (var actor in _actors)
            {
                void DisposeBody(RigidBody Body)
                {
                    if (Body.IsDisposed) return;
                    var shape = Body.CollisionShape;
                    BulletPhysics.RemoveAndDispose(Body);
                    if (!shape.IsDisposed) shape.Dispose();
                }
                DisposeBody(actor.Body); DisposeBody(actor.Sensor);
            }
            _actors.Clear();
            NativeWorld.DebugDrawer.Dispose(); NativeWorld.Dispose();
            ((CollisionDispatcher)Field("_dispatcher").GetValue(null)).Dispose();
            ((DbvtBroadphase)Field("_broadphase").GetValue(null)).Dispose();
            foreach (var entry in _previous) entry.Key.SetValue(null, entry.Value);
            World.Provider = _previousWorld;
        }

        private sealed class Actor
        {
            public PhysicsComponent Component;
            public RigidBody Body, Sensor;
            public OnContactEvent Collision, Separation;
            public int Count { get => (int)Contacts.GetValue(Component); set => Contacts.SetValue(Component, value); }
        }

        private Actor CreateActor()
        {
            RigidBody Body(bool Sensor)
            {
                var transform = BulletMatrix.Translation(_actors.Count / 2 * 4, 10, 0);
                using var construction = new RigidBodyConstructionInfo(1, new DefaultMotionState(transform), new BoxShape(.45f));
                var body = new RigidBody(construction) { CollisionFlags = CollisionFlags.NoContactResponse,
                    ActivationState = ActivationState.DisableDeactivation };
                var information = new PhysicsObjectInformation {
                    Group = Sensor ? CollisionFilterGroups.SensorTrigger : CollisionFilterGroups.CharacterFilter,
                    Mask = Sensor ? CollisionFilterGroups.AllFilter & ~CollisionFilterGroups.SensorTrigger : CollisionFilterGroups.AllFilter
                };
                BulletPhysics.Add(body, information);
                typeof(BulletPhysics).GetMethod("AddToSimulation", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { body, information });
                return body;
            }
            var actor = new Actor { Component = (PhysicsComponent)FormatterServices.GetUninitializedObject(typeof(PhysicsComponent)),
                Body = Body(false), Sensor = Body(true) };
            typeof(PhysicsComponent).GetField("_body", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(actor.Component, actor.Body);
            typeof(PhysicsComponent).GetField("_sensor", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(actor.Component, actor.Sensor);
            OnContactEvent Callback(string Name) => (OnContactEvent)typeof(PhysicsComponent)
                .GetMethod(Name, BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(OnContactEvent), actor.Component);
            actor.Collision = Callback("OnCollision"); actor.Separation = Callback("OnSeparation");
            typeof(PhysicsComponent).GetField("_collisionHandler", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(actor.Component, actor.Collision);
            typeof(PhysicsComponent).GetField("_separationHandler", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(actor.Component, actor.Separation);
            _actors.Add(actor); return actor;
        }

        private static void Invoke(bool UseRouter, OnContactEvent Handlers, CollisionObject A, CollisionObject B)
        {
            if (UseRouter) Routed(Handlers, A, B);
            else Handlers?.Invoke(A, B);
        }

        [Test]
        public void OrderedCallbacksDuplicatesAndAllBodyCombinationsMatchMulticast()
        {
            var actors = Enumerable.Range(0, 24).Select(_ => CreateActor()).ToArray();
            var trace = new List<string>();
            OnContactEvent handlers = null;
            for (var i = 0; i < actors.Length; i++)
            {
                var index = i;
                if (i % 4 == 0) handlers += (a, b) => trace.Add(index + ":" + string.Join(",", actors.Select(x => x.Count)));
                handlers += actors[i].Collision;
                if (i % 3 == 0) handlers += actors[i].Collision;
                if (i % 5 == 0) handlers += actors[i].Separation;
            }
            var bodies = actors.SelectMany(a => new[] { a.Body, a.Sensor }).Concat(new CollisionObject[] { null }).ToArray();
            var random = new Random(791);
            for (var tick = 0; tick < 1024; tick++)
            {
                var a = bodies[random.Next(bodies.Length)]; var b = tick % 8 == 0 ? a : bodies[random.Next(bodies.Length)];
                var before = actors.Select(x => x.Count).ToArray();
                trace.Clear(); handlers(a, b);
                var expected = actors.Select(x => x.Count).ToArray(); var expectedTrace = trace.ToArray();
                for (var i = 0; i < actors.Length; i++) actors[i].Count = before[i];
                trace.Clear(); Routed(handlers, a, b);
                CollectionAssert.AreEqual(expected, actors.Select(x => x.Count).ToArray());
                CollectionAssert.AreEqual(expectedTrace, trace);
            }
        }

        private string[] MutationTrace(bool UseRouter, bool Throw)
        {
            var a = CreateActor(); var b = CreateActor(); var trace = new List<string>();
            OnContactEvent handlers = null; var nested = false;
            OnContactEvent late = (x, y) => trace.Add($"late:{a.Count},{b.Count}");
            OnContactEvent first = (x, y) => {
                trace.Add($"first:{a.Count},{b.Count}");
                if (!nested)
                {
                    nested = true; handlers -= a.Collision; handlers += late;
                    Invoke(UseRouter, handlers, b.Sensor, a.Sensor);
                }
                if (Throw) throw new InvalidOperationException("contact observer");
            };
            handlers += first; handlers += a.Collision; handlers += b.Collision;
            handlers += (x, y) => trace.Add($"last:{a.Count},{b.Count}");
            for (var pass = 0; pass < 2; pass++)
                try { Invoke(UseRouter, handlers, a.Sensor, b.Sensor); }
                catch (InvalidOperationException ex) { trace.Add(ex.Message); }
            trace.Add($"final:{a.Count},{b.Count}");
            return trace.ToArray();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MutationReentrantDispatchAndExceptionsRetainDelegateSnapshot(bool Throw) =>
            CollectionAssert.AreEqual(MutationTrace(false, Throw), MutationTrace(true, Throw));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CacheTemporaryHandler()
        {
            var target = new object();
            OnContactEvent handler = (a, b) => GC.KeepAlive(target);
            Routed(handler, null, null);
            return new WeakReference(handler);
        }

        [Test]
        public void CachedRoutesDoNotRetainUnsubscribedDelegates()
        {
            var weak = CacheTemporaryHandler();
            for (var i = 0; i < 3 && weak.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            Assert.IsFalse(weak.IsAlive);
        }

        [Test]
        public void ConstructedPhysicsComponentsRouteAndUnsubscribeTheirActualHandlers()
        {
            var parent = new Mock<IEntity>(); parent.SetupGet(x => x.Name).Returns("contact routing actor");
            var first = new PhysicsComponent(parent.Object); var second = new PhysicsComponent(parent.Object);
            try
            {
                RigidBody Part(PhysicsComponent Component, string Name) => (RigidBody)typeof(PhysicsComponent)
                    .GetField(Name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Component);
                var sensor = Part(first, "_sensor"); var other = Part(second, "_body");
                Routed((OnContactEvent)Field("OnCollision").GetValue(null), sensor, other);
                Assert.AreEqual(1, Contacts.GetValue(first)); Assert.AreEqual(0, Contacts.GetValue(second));
                Routed((OnContactEvent)Field("OnSeparation").GetValue(null), sensor, other);
                Assert.AreEqual(0, Contacts.GetValue(first));
                first.Dispose();
                Assert.That(((OnContactEvent)Field("OnCollision").GetValue(null)).GetInvocationList()
                    .All(handler => !ReferenceEquals(handler.Target, first)));
                Routed((OnContactEvent)Field("OnCollision").GetValue(null), sensor, other);
                Assert.AreEqual(0, Contacts.GetValue(first)); Assert.AreEqual(0, Contacts.GetValue(second));
                first = null;
            }
            finally { first?.Dispose(); second.Dispose(); }
            Assert.IsNull(Field("OnCollision").GetValue(null)); Assert.IsNull(Field("OnSeparation").GetValue(null));
        }

        private void Pose(Actor[] Actors, int Tick)
        {
            for (var i = 0; i < Actors.Length; i++)
            {
                var x = i / 2 * 4 + ((i % 2 == 1 && Tick % 2 == 1) ? 2 : 0);
                var transform = BulletMatrix.Translation(x, 10, 0);
                Move(Actors[i].Body, transform); Move(Actors[i].Sensor, transform);
            }
        }

        private void Move(RigidBody Body, BulletMatrix Transform)
        {
            if (Body.IsDisposed) return;
            Body.WorldTransform = Transform; Body.InterpolationWorldTransform = Transform;
            NativeWorld.UpdateSingleAabb(Body);
        }

        private static void AddCompoundShapes(Actor[] Actors)
        {
            for (var i = 0; i < Actors.Length; i += 2)
            {
                var body = Actors[i].Body; var previous = body.CollisionShape; var compound = new CompoundShape();
                compound.AddChildShape(BulletMatrix.Translation(-.2f, 0, 0), new BoxShape(.45f));
                compound.AddChildShape(BulletMatrix.Translation(.2f, 0, 0), new BoxShape(.45f));
                body.CollisionShape = compound; previous.Dispose();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeContactEnterStayExitAndRemovalMatchFrozenEventLoop(bool Compound)
        {
            var actors = Enumerable.Range(0, 32).Select(_ => CreateActor()).ToArray();
            if (Compound) AddCompoundShapes(actors);
            var trace = new List<string>(); var enters = 0; var exits = 0;
            for (var i = 0; i < actors.Length; i++)
            {
                if (i % 8 == 0)
                {
                    BulletPhysics.OnCollision += (a, b) => { enters++; trace.Add("enter:" + string.Join(",", actors.Select(x => x.Count))); };
                    BulletPhysics.OnSeparation += (a, b) => { exits++; trace.Add("exit:" + string.Join(",", actors.Select(x => x.Count))); };
                }
                BulletPhysics.OnCollision += actors[i].Collision; BulletPhysics.OnSeparation += actors[i].Separation;
            }
            var old = new PreviousContactEvents { Dispatcher = (CollisionDispatcher)Field("_dispatcher").GetValue(null),
                OnCollision = (OnContactEvent)Field("OnCollision").GetValue(null),
                OnSeparation = (OnContactEvent)Field("OnSeparation").GetValue(null) };
            for (var tick = 0; tick < 120; tick++)
            {
                if (tick == 60)
                    for (var i = 1; i < actors.Length; i += 2) BulletPhysics.RemoveAndDispose(actors[i].Sensor);
                Pose(actors, tick / 3); NativeWorld.StepSimulation(1f / 90, 0);
                var before = actors.Select(x => x.Count).ToArray(); trace.Clear(); old.Scan();
                var expectedTrace = trace.ToArray(); var expectedCounts = actors.Select(x => x.Count).ToArray();
                for (var i = 0; i < actors.Length; i++) actors[i].Count = before[i];
                trace.Clear(); Scan();
                CollectionAssert.AreEqual(expectedTrace, trace, $"tick={tick}");
                CollectionAssert.AreEqual(expectedCounts, actors.Select(x => x.Count).ToArray(), $"tick={tick}");
            }
            Assert.Greater(enters, 0); Assert.Greater(exits, 0);
            TestContext.Progress.WriteLine($"CONTACT_ROUTING_CHECK actors=32 compound={Compound} native_ticks=120 enter_observations={enters} exit_observations={exits} identical=true");
        }

        [TestCase(32)]
        [TestCase(128)]
        [TestCase(512)]
        public void MeasureContactRouting(int ActorCount)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CONTACT_ROUTING_BENCHMARK") != "1") Assert.Ignore("Opt-in native collision event benchmark");
            var actors = Enumerable.Range(0, ActorCount).Select(_ => CreateActor()).ToArray();
            foreach (var actor in actors) { BulletPhysics.OnCollision += actor.Collision; BulletPhysics.OnSeparation += actor.Separation; }
            var old = new PreviousContactEvents { Dispatcher = (CollisionDispatcher)Field("_dispatcher").GetValue(null),
                OnCollision = (OnContactEvent)Field("OnCollision").GetValue(null),
                OnSeparation = (OnContactEvent)Field("OnSeparation").GetValue(null) };
            var dispatch = new Action[] { old.Scan, Scan };
            var collisionHandlers = old.OnCollision; var separationHandlers = old.OnSeparation;
            foreach (var mode in new[] { "persistent_event_scan", "contact_churn_scan", "native_step_and_events", "cold_route_churn_scan" })
            {
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 4 + order) % 2;
                    long elapsedTicks = 0, used = 0;
                    for (var tick = 0; tick < 16; tick++)
                    {
                        if (mode == "cold_route_churn_scan")
                        {
                            OnContactEvent observer = (a, b) => { };
                            old.OnCollision = collisionHandlers + observer; old.OnSeparation = separationHandlers + observer;
                            Field("OnCollision").SetValue(null, old.OnCollision); Field("OnSeparation").SetValue(null, old.OnSeparation);
                        }
                        var allocated = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                        Pose(actors, mode == "persistent_event_scan" ? 0 : tick);
                        NativeWorld.StepSimulation(1f / 90, 0);
                        if (mode != "native_step_and_events") { allocated = GC.GetAllocatedBytesForCurrentThread(); start = Stopwatch.GetTimestamp(); }
                        dispatch[variant]();
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        used += GC.GetAllocatedBytesForCurrentThread() - allocated;
                    }
                    var elapsed = elapsedTicks * 1000.0 / Stopwatch.Frequency / 16;
                    if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = used / 16; }
                }
                var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
                Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]);
                TestContext.Progress.WriteLine($"CONTACT_ROUTING_BENCH mode={mode} actors={ActorCount} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
            }
        }

        private delegate bool ReadBodies(int Index, out CollisionObject A, out CollisionObject B);

        [Test]
        public void DirectAndManagedManifoldReadsReturnIdenticalReferences()
        {
            var reader = Field("_contactReader").GetValue(null); var type = reader.GetType();
            Assert.IsTrue((bool)type.GetProperty("IsDirect", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(reader));
            ReadBodies Read(string Name) => (ReadBodies)type.GetMethod(Name, BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(ReadBodies), reader);
            var direct = Read("TryGetBodies"); var managed = Read("ReadManaged");
            var actors = Enumerable.Range(0, 32).Select(_ => CreateActor()).ToArray(); var count = 0;
            AddCompoundShapes(actors);
            var dispatcher = (CollisionDispatcher)Field("_dispatcher").GetValue(null);
            var empty = dispatcher.GetNewManifold(actors[0].Body, actors[1].Body);
            var emptyIndex = dispatcher.NumManifolds - 1;
            Assert.IsFalse(direct(emptyIndex, out var emptyA, out var emptyB)); Assert.IsNull(emptyA); Assert.IsNull(emptyB);
            Assert.IsFalse(managed(emptyIndex, out emptyA, out emptyB)); Assert.IsNull(emptyA); Assert.IsNull(emptyB);
            dispatcher.ReleaseManifold(empty);
            for (var tick = 0; tick < 120; tick++)
            {
                if (tick == 60)
                    for (var i = 1; i < actors.Length; i += 2) BulletPhysics.RemoveAndDispose(actors[i].Sensor);
                Pose(actors, tick / 3); NativeWorld.StepSimulation(1f / 90, 0);
                for (var i = 0; i < dispatcher.NumManifolds; i++)
                {
                    var expected = managed(i, out var a, out var b); var actual = direct(i, out var x, out var y);
                    Assert.AreEqual(expected, actual); Assert.AreSame(a, x); Assert.AreSame(b, y); count++;
                }
            }
            Assert.Greater(count, 0);
            TestContext.Progress.WriteLine($"CONTACT_SCAN_CHECK native_ticks=120 manifold_reads={count} identical_references=true");
        }

        private sealed class EqualBody : CollisionObject
        {
            public int Tag;
            public bool Reflexive = true;
            public override bool Equals(object Other) => Reflexive && Other is EqualBody body && body.Tag == Tag;
            public override int GetHashCode() => Tag;
        }

        [Test]
        public void ValuePairsRetainTupleEqualityAndHashesIncludingCustomBodies()
        {
            EqualBody Custom(int Tag, bool Reflexive = true)
            {
                // Pure equality stand-ins must not enter Bullet's object tracker,
                // whose keys assume the native object's stable equality/hash.
                var body = (EqualBody)FormatterServices.GetUninitializedObject(typeof(EqualBody));
                GC.SuppressFinalize(body); body.Tag = Tag; body.Reflexive = Reflexive;
                return body;
            }
            var a = Custom(7); var b = Custom(7); var c = Custom(int.MaxValue);
            var d = Custom(int.MinValue); var e = Custom(0, false);
            var actor = CreateActor();
            var bodies = new CollisionObject[] { null, a, b, c, d, e, actor.Body, actor.Sensor };
            var type = typeof(BulletPhysics).Assembly.GetType("Hedra.Engine.Bullet.CollisionPair", true);
            var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(CollisionObject), typeof(CollisionObject) }, null);
            var old = new List<Pair<CollisionObject, CollisionObject>>(); var current = new List<object>();
            foreach (var first in bodies)
            foreach (var second in bodies)
            {
                old.Add(new Pair<CollisionObject, CollisionObject>(first, second));
                current.Add(constructor.Invoke(new object[] { first, second }));
            }
            for (var i = 0; i < old.Count; i++)
            {
                Assert.AreEqual(old[i].GetHashCode(), current[i].GetHashCode());
                for (var j = 0; j < old.Count; j++)
                    Assert.AreEqual(old[i].Equals(old[j]), current[i].Equals(current[j]), $"pair={i},{j}");
            }
        }

        [TestCase(32)]
        [TestCase(128)]
        [TestCase(512)]
        public void MeasureContactScanning(int ActorCount)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CONTACT_SCAN_BENCHMARK") != "1") Assert.Ignore("Opt-in native manifold scanning benchmark");
            var actors = Enumerable.Range(0, ActorCount).Select(_ => CreateActor()).ToArray();
            foreach (var actor in actors) { BulletPhysics.OnCollision += actor.Collision; BulletPhysics.OnSeparation += actor.Separation; }
            var old = new PreviousRoutedContactEvents { Dispatcher = (CollisionDispatcher)Field("_dispatcher").GetValue(null),
                OnCollision = (OnContactEvent)Field("OnCollision").GetValue(null),
                OnSeparation = (OnContactEvent)Field("OnSeparation").GetValue(null) };
            var dispatch = new Action[] { old.Scan, Scan };
            foreach (var mode in new[] { "persistent_event_scan", "contact_churn_scan", "native_step_and_events" })
            {
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 4 + order) % 2; long elapsedTicks = 0, used = 0;
                    for (var tick = 0; tick < 16; tick++)
                    {
                        var allocated = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                        Pose(actors, mode == "persistent_event_scan" ? 0 : tick); NativeWorld.StepSimulation(1f / 90, 0);
                        if (mode != "native_step_and_events") { allocated = GC.GetAllocatedBytesForCurrentThread(); start = Stopwatch.GetTimestamp(); }
                        dispatch[variant](); elapsedTicks += Stopwatch.GetTimestamp() - start;
                        used += GC.GetAllocatedBytesForCurrentThread() - allocated;
                    }
                    if (sample >= 0)
                    {
                        times[variant][sample] = elapsedTicks * 1000.0 / Stopwatch.Frequency / 16;
                        bytes[variant][sample] = used / 16;
                    }
                }
                var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
                Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]);
                TestContext.Progress.WriteLine($"CONTACT_SCAN_BENCH mode={mode} actors={ActorCount} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
            }
        }
    }
}
