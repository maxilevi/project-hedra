using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using BulletSharp;
using Hedra;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.EntitySystem;
using Moq;
using NUnit.Framework;
using BulletVector = BulletSharp.Math.Vector3;
using BulletMatrix = BulletSharp.Math.Matrix;

namespace HedraTests.PhysicsSystem
{
    [NonParallelizable]
    public class NavigationCollisionTest
    {
        private Dictionary<FieldInfo, object> _previous;
        private IWorldProvider _world;
        private PhysicsComponent _component;
        private PreviousNavigationProbe _legacy;
        private static FieldInfo Field(string Name) => typeof(BulletPhysics).GetField(Name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static T State<T>(string Name) => (T)Field(Name).GetValue(null);
        private static T Part<T>(PhysicsComponent Component, string Name) => (T)typeof(PhysicsComponent)
            .GetField(Name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Component);

        [SetUp]
        public void Setup()
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            _previous = typeof(BulletPhysics).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => !f.IsLiteral && !f.IsInitOnly).ToDictionary(f => f, f => f.GetValue(null));
            foreach (var field in _previous.Keys)
                if (typeof(Delegate).IsAssignableFrom(field.FieldType)) field.SetValue(null, null);
            _world = World.Provider; World.Provider = new SimpleWorldProviderMock();
            BulletPhysics.Load(); BulletPhysics.UsedBytes = 0;
            Field("<ObjectsInSimulation>k__BackingField").SetValue(null, 0);
            var parent = new Mock<IEntity>(); parent.SetupGet(p => p.Name).Returns("headless navigation actor");
            _component = new PhysicsComponent(parent.Object); _legacy = new PreviousNavigationProbe(_component);
            Activate(Part<RigidBody>(_component, "_body")); Activate(Part<RigidBody>(_component, "_sensor"));
        }

        private static void Activate(RigidBody Body) => typeof(BulletPhysics)
            .GetMethod("AddToSimulation", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { Body, (PhysicsObjectInformation)Body.UserObject });

        [TearDown]
        public void Cleanup()
        {
            _legacy?.Dispose(); _component?.Dispose();
            foreach (var body in State<List<RigidBody>>("_bodies").ToArray()) RemoveObstacle(body);
            var world = State<DiscreteDynamicsWorld>("_dynamicsWorld"); world.DebugDrawer.Dispose(); world.Dispose();
            State<CollisionDispatcher>("_dispatcher").Dispose(); State<DbvtBroadphase>("_broadphase").Dispose();
            foreach (var entry in _previous) entry.Key.SetValue(null, entry.Value);
            World.Provider = _world;
        }

        private RigidBody Obstacle(Vector3 Position, CollisionFilterGroups Group = CollisionFilterGroups.StaticFilter,
            CollisionFilterGroups Mask = CollisionFilterGroups.AllFilter, int Shape = 0, bool NoContact = false,
            float HalfWidth = .9f)
        {
            CollisionShape shape;
            if (Shape == 1)
            {
                var compound = new CompoundShape();
                compound.AddChildShape(BulletMatrix.Identity, new SphereShape(1.3f)); shape = compound;
            }
            else if (Shape == 2)
            {
                var compound = new CompoundShape(); compound.AddChildShape(BulletMatrix.Translation(0, -.5f, 0), new BoxShape(.9f, 1, .9f));
                compound.AddChildShape(BulletMatrix.Translation(.7f, .5f, 0), new SphereShape(.7f)); shape = compound;
            }
            else if (Shape == 3)
                shape = BulletPhysics.CreateTriangleShape(new uint[] { 0, 1, 2, 0, 2, 3 },
                    new[] { new Vector3(-.9f, 0, -.9f), new Vector3(.9f, 0, -.9f),
                        new Vector3(.9f, 0, .9f), new Vector3(-.9f, 0, .9f) });
            else shape = new BoxShape(HalfWidth, 1.5f, HalfWidth);
            using var construction = new RigidBodyConstructionInfo(0, new DefaultMotionState(), shape);
            var body = new RigidBody(construction); body.Translate(new BulletVector(Position.X, Position.Y, Position.Z));
            if (NoContact) body.CollisionFlags |= CollisionFlags.NoContactResponse;
            BulletPhysics.Add(body, new PhysicsObjectInformation { Group = Group, Mask = Mask, StaticOffsets = new[] { Vector2.Zero } });
            Activate(body); return body;
        }

        private static void RemoveObstacle(RigidBody Body)
        {
            var shape = Body.CollisionShape;
            BulletPhysics.RemoveAndDispose(Body);
            // The game's disposer releases compound children and mesh backing data.
            // This fixture also owns their root shapes.
            if (!shape.IsDisposed) shape.Dispose();
        }

        private void Pose(Vector3 Position, bool Large)
        {
            _component.SetHitbox(new Hedra.Engine.PhysicsSystem.Box(new Vector3(-1, -4, -1), new Vector3(Large ? 4 : 1, 0, Large ? 4 : 1)));
            var transform = BulletMatrix.RotationY(.37f) * BulletMatrix.Translation(Position.X, Position.Y, Position.Z);
            foreach (var name in new[] { "_body", "_sensor" })
            {
                var body = Part<RigidBody>(_component, name); body.WorldTransform = transform;
                State<DiscreteDynamicsWorld>("_dynamicsWorld").UpdateSingleAabb(body);
            }
        }

        private void CompareGrid(int Radius, float Spacing)
        {
            var checks = 0; var blocked = 0;
            for (var x = -Radius; x <= Radius; x++)
            for (var z = -Radius; z <= Radius; z++)
            {
                var offset = new Vector3(x * Spacing, 0, z * Spacing);
                var expected = _legacy.CollidesWithOffset(offset); var actual = _component.CollidesWithOffset(offset);
                Assert.AreEqual(expected, actual, $"offset={offset}"); checks++; if (actual) blocked++;
            }
            TestContext.Progress.WriteLine($"NAVIGATION_COLLISION_CHECK checks={checks} blocked={blocked} identical=true");
        }

        [Test]
        public void SelfAndSensorAreExcludedWithoutSuppressingForeignSensors()
        {
            Assert.IsFalse(_legacy.CollidesWithOffset(Vector3.Zero)); Assert.IsFalse(_component.CollidesWithOffset(Vector3.Zero));
            var sensor = Obstacle(new Vector3(0, -1, 0), CollisionFilterGroups.SensorTrigger, NoContact: true);
            Assert.IsTrue(_legacy.CollidesWithOffset(Vector3.Zero)); Assert.IsTrue(_component.CollidesWithOffset(Vector3.Zero));
            RemoveObstacle(sensor);
            Assert.IsFalse(_component.CollidesWithOffset(Vector3.Zero)); CompareGrid(4, .7f);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void AllNineProbePositionsAndMovedHitboxesMatch(int Shape)
        {
            var random = new Random(43);
            for (var i = 0; i < 96; i++) Obstacle(new Vector3(random.Next(-8, 9) * 2, -1, random.Next(-8, 9) * 2), Shape: Shape);
            CompareGrid(12, 1.3f); Pose(new Vector3(7, .7f, -5), false); CompareGrid(12, 1.3f);
            Pose(new Vector3(-4, 2, 3), true); CompareGrid(12, 1.3f);
        }

        [Test]
        public void EachOfTheNineProbePositionsCanIndependentlyBlock()
        {
            Pose(Vector3.Zero, false);
            var body = Part<RigidBody>(_component, "_body");
            body.CollisionShape.GetAabb(BulletMatrix.Identity, out var min, out var max);
            var positions = new[] {
                new Vector3(min.X * .5f, -1, min.Z * .5f),
                new Vector3(min.X * .5f, -1, max.Z * .5f),
                new Vector3(max.X * .5f, -1, min.Z * .5f),
                new Vector3(max.X * .5f, -1, max.Z * .5f), new Vector3(0, -1, 0),
                new Vector3(min.X, -1, min.Z), new Vector3(min.X, -1, max.Z),
                new Vector3(max.X, -1, min.Z), new Vector3(max.X, -1, max.Z)
            };
            foreach (var position in positions)
            {
                Assert.IsFalse(_component.CollidesWithOffset(Vector3.Zero));
                var obstacle = Obstacle(position, HalfWidth: .01f);
                Assert.IsTrue(_legacy.CollidesWithOffset(Vector3.Zero), $"old probe={position}");
                Assert.IsTrue(_component.CollidesWithOffset(Vector3.Zero), $"new probe={position}");
                RemoveObstacle(obstacle);
            }
            Assert.IsFalse(_legacy.CollidesWithOffset(Vector3.Zero));
            Assert.IsFalse(_component.CollidesWithOffset(Vector3.Zero));
        }

        [TestCase(CollisionFilterGroups.StaticFilter, CollisionFilterGroups.AllFilter, true)]
        [TestCase(CollisionFilterGroups.CharacterFilter, CollisionFilterGroups.AllFilter, true)]
        [TestCase(CollisionFilterGroups.SensorTrigger, CollisionFilterGroups.AllFilter, true)]
        [TestCase(CollisionFilterGroups.DebrisFilter, CollisionFilterGroups.AllFilter, false)]
        [TestCase(CollisionFilterGroups.DefaultFilter, CollisionFilterGroups.AllFilter, false)]
        [TestCase(CollisionFilterGroups.StaticFilter, CollisionFilterGroups.SensorTrigger, false)]
        [TestCase(CollisionFilterGroups.StaticFilter, CollisionFilterGroups.DefaultFilter, true)]
        public void CollisionGroupAndMaskSelectionStayUnchanged(CollisionFilterGroups Group, CollisionFilterGroups Mask, bool Expected)
        {
            Obstacle(new Vector3(0, -1, 0), Group, Mask);
            Assert.AreEqual(Expected, _legacy.CollidesWithOffset(Vector3.Zero)); Assert.AreEqual(Expected, _component.CollidesWithOffset(Vector3.Zero));
            CompareGrid(3, .6f);
        }

        [Test]
        public void DenseOverlappingBlockersAndRemovalResetTheReusedCallback()
        {
            var obstacles = Enumerable.Range(0, 64).Select(i => Obstacle(new Vector3(i % 4 * .1f, -1, i / 4 * .01f), Shape: i % 3)).ToArray();
            for (var i = 0; i < 8; i++) CompareGrid(4, .3f);
            foreach (var obstacle in obstacles) RemoveObstacle(obstacle);
            CompareGrid(4, .3f); Assert.IsFalse(_component.CollidesWithOffset(Vector3.Zero));
        }

        private void BuildScene(string Kind)
        {
            if (Kind == "clear") return;
            var random = new Random(43);
            if (Kind == "overlap")
                for (var i = 0; i < 128; i++) Obstacle(new Vector3(random.Next(-4, 5) * .25f, -1, random.Next(-4, 5) * .25f));
            else
                for (var x = -8; x < 8; x++)
                for (var z = -8; z < 8; z++)
                    if (Kind == "blocked" || random.Next(4) == 0) Obstacle(new Vector3(x * 4, -1, z * 4), Shape: (x + z + 16) % 3);
        }

        [TestCase("clear")]
        [TestCase("sparse")]
        [TestCase("blocked")]
        [TestCase("overlap")]
        public void MeasureCompleteNavigationCollisionSampling(string Kind)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_NAVIGATION_COLLISION_BENCHMARK") != "1") Assert.Ignore("Opt-in native nine-ray/grid collision sampling benchmark");
            BuildScene(Kind);
            var probes = new Func<Vector3, bool>[] { _legacy.CollidesWithOffset, _component.CollidesWithOffset };
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
            var hitCounts = new int[2];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2; var hits = 0;
                var allocated = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < 4; frame++)
                for (var x = -8; x < 8; x++)
                for (var z = -8; z < 8; z++) if (probes[variant](new Vector3(x * 4, 0, z * 4))) hits++;
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / 4;
                var used = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 4;
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = used; }
                hitCounts[variant] = hits;
            }
            Assert.AreEqual(hitCounts[0], hitCounts[1]);
            var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]);
            TestContext.Progress.WriteLine($"NAVIGATION_COLLISION_BENCH kind={Kind} cells=256 previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]} blocked={hitCounts[1]/4}");
        }
    }
}
