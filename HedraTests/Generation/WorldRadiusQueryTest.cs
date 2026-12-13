using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Hedra.Engine.Core;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.Generation;
using Hedra.Engine.StructureSystem;
using Hedra.Engine.WorldBuilding;
using Hedra.EntitySystem;
using NUnit.Framework;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class WorldRadiusQueryTest
    {
        private interface ITarget : ISearchable { }
        private class SearchEntity : Entity, IEntity
        {
            public Vector3 Location;
            public Action Read;
            public new Vector3 Position { get { Read?.Invoke(); return Location; } set => Location = value; }
        }
        private sealed class TargetEntity : SearchEntity, ITarget { }
        private class SearchStructure : BaseStructure
        {
            public Vector3 Location;
            public Action Read;
            public SearchStructure() : base(Vector3.Zero) { }
            public override Vector3 Position { get { Read?.Invoke(); return Location; } set => Location = value; }
        }
        private sealed class TargetStructure : SearchStructure, ITarget { }

        private static SearchEntity EntityAt(Vector3 Position, bool Target = false)
        {
            // Reimplement the position interface so queries need neither physics
            // nor a model. No game/window/asset initialization takes place.
            var result = (SearchEntity)FormatterServices.GetUninitializedObject(Target ? typeof(TargetEntity) : typeof(SearchEntity));
            result.Location = Position;
            Assert.AreEqual(Position, ((ISearchable)result).Position);
            return result;
        }
        private static (WorldProvider World, BaseStructure[] Structures) CreateWorld(int Entities, int Structures)
        {
            var world = new WorldProvider();
            var structures = new BaseStructure[Structures];
            for (var i = 0; i < Entities; i++)
                world.AddEntity(EntityAt(new Vector3((i % 32) * 8 - 128, i % 3, (i / 32) * 8 - 128), i % 8 == 0));
            for (var i = 0; i < Structures; i++)
            {
                var structure = i % 8 == 0 ? new TargetStructure() : new SearchStructure();
                structure.Position = new Vector3((i % 32) * 8 - 128, 0, (i / 32) * 8 - 128);
                structures[i] = structure;
            }
            var handler = (StructureHandler)FormatterServices.GetUninitializedObject(typeof(StructureHandler));
            typeof(StructureHandler).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(handler, new object());
            typeof(StructureHandler).GetField("_structureCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(handler, structures);
            typeof(WorldProvider).GetProperty(nameof(WorldProvider.StructureHandler)).SetValue(world, handler);
            return (world, structures);
        }
        private static T[] LegacyInRadius<T>(WorldProvider World, Vector3 Position, float Radius) where T : ISearchable
        {
            var results = new List<T>();
            var searchOptions = new List<T>();
            searchOptions.AddRange(World.Entities.OfType<T>());
            searchOptions.AddRange(World.StructureHandler.Structures.OfType<T>());
            for (var i = 0; i < searchOptions.Count; i++)
                if ((searchOptions[i].Position - Position).LengthSquared() < Radius * Radius)
                    results.Add(searchOptions[i]);
            return results.ToArray();
        }

        [Test]
        public void ResultsPreserveOrderTypesNullHandlingAndRadiusArithmetic()
        {
            var (world, structures) = CreateWorld(24, 16);
            world.AddEntity(null);
            structures[1] = structures[0];
            structures[2] = null;
            ((SearchEntity)world.Entities[0]).Location = Vector3.Zero;
            ((SearchEntity)world.Entities[1]).Location = new Vector3(32, 0, 0);
            ((SearchEntity)world.Entities[2]).Location = new Vector3(float.NaN, 0, 0);
            ((SearchEntity)world.Entities[3]).Location = new Vector3(float.PositiveInfinity, 0, 0);
            structures[0].Position = Vector3.Zero;
            foreach (var radius in new[] { 0f, -0f, 32f, -32f, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
            foreach (var position in new[] { Vector3.Zero, new Vector3(-128, 1, -128), new Vector3(float.NaN, 0, 0), new Vector3(float.PositiveInfinity, 0, 0) })
            {
                CollectionAssert.AreEqual(LegacyInRadius<IEntity>(world, position, radius), world.InRadius<IEntity>(position, radius));
                CollectionAssert.AreEqual(LegacyInRadius<ITarget>(world, position, radius), world.InRadius<ITarget>(position, radius));
                CollectionAssert.AreEqual(LegacyInRadius<SearchStructure>(world, position, radius), world.InRadius<SearchStructure>(position, radius));
                CollectionAssert.AreEqual(LegacyInRadius<ISearchable>(world, position, radius), world.InRadius<ISearchable>(position, radius));
            }
            Assert.That(world.InRadius<IEntity>(Vector3.Zero, 32), Does.Not.Contain(world.Entities[1]));
            var result = world.InRadius<ISearchable>(Vector3.Zero, 32);
            Assert.AreEqual(2, result.Count(item => ReferenceEquals(item, structures[0])));
            result[0] = null;
            Assert.IsNotNull(world.InRadius<ISearchable>(Vector3.Zero, 32)[0]);
        }

        [Test]
        public void QueriesReadCurrentPositionsAndRefreshMembershipAndPublicStructureArrayEdits()
        {
            var (world, structures) = CreateWorld(128, 64);
            var random = new Random(9471);
            var temporary = EntityAt(Vector3.Zero, true);
            for (var step = 0; step < 100; step++)
            {
                if (step % 2 == 0) world.AddEntity(temporary); else world.RemoveEntity(temporary);
                foreach (var entity in world.Entities.Cast<SearchEntity>())
                    entity.Location = new Vector3(random.Next(-64, 65), random.Next(-8, 9), random.Next(-64, 65));
                structures[step % structures.Length] = step % 3 == 0 ? new TargetStructure { Position = Vector3.Zero } : new SearchStructure { Position = new Vector3(1000) };
                var position = new Vector3(random.Next(-32, 33), 0, random.Next(-32, 33));
                CollectionAssert.AreEqual(LegacyInRadius<IEntity>(world, position, 32), world.InRadius<IEntity>(position, 32));
                CollectionAssert.AreEqual(LegacyInRadius<ITarget>(world, position, 32), world.InRadius<ITarget>(position, 32));
                CollectionAssert.AreEqual(LegacyInRadius<SearchStructure>(world, position, 32), world.InRadius<SearchStructure>(position, 32));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PositionCallbacksKeepTheCurrentCandidatesAndCanQueryReentrantly(bool Legacy)
        {
            var (world, structures) = CreateWorld(2, 2);
            var first = (SearchEntity)world.Entities[0]; var second = (SearchEntity)world.Entities[1];
            var third = EntityAt(Vector3.Zero);
            first.Location = second.Location = structures[0].Position = structures[1].Position = Vector3.Zero;
            var originalStructure = structures[1]; var replacement = new SearchStructure();
            ISearchable[] nested = null;
            first.Read = () =>
            {
                first.Read = null;
                world.RemoveEntity(second); world.AddEntity(third); structures[1] = replacement;
                nested = Legacy ? LegacyInRadius<ISearchable>(world, Vector3.Zero, 1) : world.InRadius<ISearchable>(Vector3.Zero, 1);
            };
            var result = Legacy ? LegacyInRadius<ISearchable>(world, Vector3.Zero, 1) : world.InRadius<ISearchable>(Vector3.Zero, 1);
            CollectionAssert.AreEqual(new ISearchable[] { first, second, structures[0], originalStructure }, result);
            CollectionAssert.AreEqual(new ISearchable[] { first, third, structures[0], replacement }, nested);
            CollectionAssert.AreEqual(nested, world.InRadius<ISearchable>(Vector3.Zero, 1));
        }

        [Test]
        public void PublicEntityCollectionsAreStableReadOnlySnapshots()
        {
            var (world, _) = CreateWorld(1, 0);
            var snapshot = world.Entities; var entity = snapshot[0];
            Assert.Throws<NotSupportedException>(() => ((IList<IEntity>)snapshot)[0] = null);
            world.AddEntity(entity); world.RemoveEntity(EntityAt(Vector3.Zero));
            Assert.AreSame(snapshot, world.Entities);
            world.RemoveEntity(entity);
            Assert.AreEqual(0, world.Entities.Count);
            Assert.AreEqual(1, snapshot.Count);
            Assert.AreSame(entity, snapshot[0]);
            world.AddEntity(null);
            Assert.AreEqual(1, world.Entities.Count);
            Assert.IsEmpty(world.InRadius<IEntity>(Vector3.Zero, 1));
        }

        [Test]
        public void ConcurrentRegistrationAndQueriesPreserveStableEntitiesAndPublishFinalMembership()
        {
            var (world, _) = CreateWorld(0, 0);
            var stable = EntityAt(Vector3.Zero, true); var temporary = EntityAt(Vector3.Zero);
            world.AddEntity(stable);
            Parallel.Invoke(() =>
            {
                for (var i = 0; i < 5000; i++) { world.AddEntity(temporary); world.RemoveEntity(temporary); }
            }, () =>
            {
                for (var i = 0; i < 5000; i++)
                {
                    var result = world.InRadius<IEntity>(Vector3.Zero, 1);
                    Assert.That(result, Does.Contain(stable));
                    Assert.That(result.Length, Is.InRange(1, 2));
                    CollectionAssert.AreEqual(new[] { stable }, world.InRadius<ITarget>(Vector3.Zero, 1));
                }
            }, () =>
            {
                for (var i = 0; i < 5000; i++)
                {
                    var result = world.InRadius<SearchEntity>(Vector3.Zero, 1);
                    Assert.That(result, Does.Contain(stable));
                    Assert.That(result.Length, Is.InRange(1, 2));
                }
            });
            CollectionAssert.AreEqual(new[] { stable }, world.InRadius<IEntity>(Vector3.Zero, 1));
            CollectionAssert.AreEqual(new[] { stable }, world.Entities);
            world.RemoveEntity(stable);
            Assert.IsEmpty(world.InRadius<ITarget>(Vector3.Zero, 1));
        }

        [Test]
        public void RemovedEntityCandidatesAndPooledStructuresDoNotRetainObjectsAfterExceptions()
        {
            var (world, removedEntity, removedStructure) = QueryAndReleaseCandidates();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Assert.IsFalse(removedEntity.IsAlive);
            Assert.IsFalse(removedStructure.IsAlive);
            GC.KeepAlive(world);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (WorldProvider, WeakReference, WeakReference) QueryAndReleaseCandidates()
        {
            var (world, structures) = CreateWorld(1, 1);
            var entity = (SearchEntity)world.Entities[0]; entity.Location = Vector3.Zero;
            var removed = EntityAt(Vector3.Zero, true); world.AddEntity(removed);
            world.InRadius<ITarget>(Vector3.Zero, 1);
            world.RemoveEntity(removed);
            var entityWeak = new WeakReference(removed);
            var structureWeak = new WeakReference(structures[0]);
            entity.Read = () => throw new InvalidOperationException("position getter");
            Assert.Throws<InvalidOperationException>(() => world.InRadius<ISearchable>(Vector3.Zero, 1));
            structures[0] = null;
            entity.Read = null;
            CollectionAssert.AreEqual(new[] { entity }, world.InRadius<ITarget>(Vector3.Zero, 1));
            return (world, entityWeak, structureWeak);
        }

        [TestCase(512, 128, 0, false)]
        [TestCase(512, 128, 1, false)]
        [TestCase(512, 128, 2, false)]
        [TestCase(2048, 512, 0, false)]
        [TestCase(2048, 512, 1, false)]
        [TestCase(2048, 512, 2, false)]
        [TestCase(512, 128, 0, true)]
        [TestCase(512, 128, 1, true)]
        [TestCase(2048, 512, 0, true)]
        [TestCase(2048, 512, 1, true)]
        public void MeasureRadiusQueries(int Entities, int Structures, int QueryType, bool Churn)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_RADIUS_QUERY_BENCHMARK") != "1") Assert.Ignore("Opt-in radius-query CPU benchmark");
            var (world, structures) = CreateWorld(Entities, Structures);
            var moving = (SearchEntity)world.Entities[0];
            var temporary = EntityAt(Vector3.Zero, true);
            const int frames = 32, queries = 64;
            var elapsed = new[] { new double[15], new double[15] };
            var allocations = new[] { new long[15], new long[15] };
            var matches = new int[2];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1;
                matches[variant] = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                {
                    moving.Location = new Vector3(frame - 16, 1, 0);
                    structures[0].Position = new Vector3(0, 0, frame - 16);
                    if (Churn) { if (frame % 2 == 0) world.AddEntity(temporary); else world.RemoveEntity(temporary); }
                    for (var query = 0; query < queries; query++)
                    {
                        var position = new Vector3((query % 8) * 8 - 32, 0, (query / 8) * 8 - 32);
                        if (QueryType == 0) matches[variant] += variant == 0 ? LegacyInRadius<IEntity>(world, position, 32).Length : world.InRadius<IEntity>(position, 32).Length;
                        else if (QueryType == 1) matches[variant] += variant == 0 ? LegacyInRadius<ITarget>(world, position, 32).Length : world.InRadius<ITarget>(position, 32).Length;
                        else matches[variant] += variant == 0 ? LegacyInRadius<SearchStructure>(world, position, 32).Length : world.InRadius<SearchStructure>(position, 32).Length;
                    }
                }
                if (sample < 0) continue;
                elapsed[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Assert.AreEqual(matches[0], matches[1]);
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(elapsed[variant]);
                TestContext.Progress.WriteLine($"RADIUS_QUERY_BENCH entities={Entities} structures={Structures} query_type={QueryType} churn={Churn} legacy={variant == 0} queries_per_frame={queries} median_frame_ms={elapsed[variant][7]:F6} allocated_per_frame={allocations[variant].Average():F0} matches={matches[variant]}");
            }
        }
    }
}
