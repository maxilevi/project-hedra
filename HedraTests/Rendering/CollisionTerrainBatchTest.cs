using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using BulletSharp;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using NUnit.Framework;
using BulletVector = BulletSharp.Math.Vector3;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class CollisionTerrainBatchTest
    {
        [OneTimeSetUp]
        public void LoadNative() => GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);

        private static ChunkTerrainMeshBuilder Previous(HeadlessTerrainFixture Fixture)
        {
            var builder = (ChunkTerrainMeshBuilder)Activator.CreateInstance(typeof(ChunkTerrainMeshBuilder),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { Fixture.Parent, true, true, false }, null);
            builder.Sparsity = Fixture.Builder.Sparsity;
            return builder;
        }

        private static readonly Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh> CreateIndexed =
            (Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>)typeof(BulletPhysics).Assembly
                .GetType("Hedra.Engine.Bullet.BulletMeshData", true).GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>));

        private static void Same(NativeVertexData Expected, NativeVertexData Actual)
        {
            void Bits<T>(NativeList<T> A, NativeList<T> B) where T : unmanaged
            {
                Assert.AreEqual(A.Count, B.Count);
                var a = MemoryMarshal.AsBytes(new ReadOnlySpan<T>((void*)A.Pointer, A.Count));
                var b = MemoryMarshal.AsBytes(new ReadOnlySpan<T>((void*)B.Pointer, B.Count));
                Assert.IsTrue(a.SequenceEqual(b), typeof(T).Name + " stream bits");
            }
            Bits(Expected.Vertices, Actual.Vertices); Bits(Expected.Indices, Actual.Indices);
            Bits(Expected.Normals, Actual.Normals); Bits(Expected.Colors, Actual.Colors);
            Bits(Expected.Extradata, Actual.Extradata);
        }

        [TestCase("flat")]
        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("water")]
        [TestCase("water_missing")]
        [TestCase("tall_caves")]
        [TestCase("high_water")]
        public void ProductionCollisionStreamsRetainEveryBitAcrossArenaGrowth(string Shape)
        {
            using var fixture = new HeadlessTerrainFixture(Shape);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, 1024);
            var expected = Previous(fixture).CreateTerrainCollisionMesh(fixture.Cache, arena);
            var actual = fixture.Builder.CreateTerrainCollisionMesh(fixture.Cache, arena);
            Same(expected, actual);
            // Grow after both outputs exist: no staged pointer may remain live.
            using (var growth = new NativeList<Vector4>(arena, new Vector4[65536])) Same(expected, actual);
            expected.Dispose(); actual.Dispose(); Assert.IsTrue(arena.IsEmpty);
        }

        [TestCase(128, 0)]
        [TestCase(0, 128)]
        public void FailedNeighbourCellsRetainTheCompletedPrefix(int X, int Z)
        {
            using var fixture = new HeadlessTerrainFixture("hills");
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, 1024);
            Hedra.World.Provider.SearcheableChunks.Remove(new Vector2(X, Z));
            var method = typeof(ChunkTerrainMeshBuilder).GetMethod("CreateTerrain", BindingFlags.Instance | BindingFlags.NonPublic);
            ChunkMeshBuildOutput Build(ChunkTerrainMeshBuilder Builder) => (ChunkMeshBuildOutput)method.Invoke(Builder,
                new object[] { arena, 1, fixture.Cache, false, false, 2, 1, false });
            var expected = Build(Previous(fixture)); var actual = Build(fixture.Builder);
            Assert.IsTrue(expected.Failed); Assert.AreEqual(expected.Failed, actual.Failed);
            Same(expected.StaticData, actual.StaticData); Same(expected.WaterData, actual.WaterData);
            Assert.Greater(expected.StaticData.Vertices.Count, 0);
            expected.Dispose(); actual.Dispose(); Assert.IsTrue(arena.IsEmpty);
        }

        private sealed class Built : IDisposable
        {
            private readonly IndexedMesh _mesh;
            private readonly TriangleIndexVertexArray _interface;
            public readonly BvhTriangleMeshShape Shape;
            public Built(NativeVertexData Data)
            {
                _mesh = CreateIndexed(Data.Indices, Data.Vertices);
                _interface = new TriangleIndexVertexArray(); _interface.AddIndexedMesh(_mesh);
                Shape = new BvhTriangleMeshShape(_interface, true);
            }
            public void Dispose() { Shape.Dispose(); _interface.Dispose(); _mesh.Dispose(); }
        }

        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("water")]
        public void BulletBvhBoundsAndRayHitsRetainTheirValues(string Shape)
        {
            using var fixture = new HeadlessTerrainFixture(Shape);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var expected = Previous(fixture).CreateTerrainCollisionMesh(fixture.Cache, arena);
            var actual = fixture.Builder.CreateTerrainCollisionMesh(fixture.Cache, arena);
            using var oldShape = new Built(expected); using var newShape = new Built(actual);
            Assert.AreEqual(oldShape.Shape.LocalAabbMin, newShape.Shape.LocalAabbMin);
            Assert.AreEqual(oldShape.Shape.LocalAabbMax, newShape.Shape.LocalAabbMax);
            using var configuration = new DefaultCollisionConfiguration();
            using var dispatcher = new CollisionDispatcher(configuration); using var broadphase = new DbvtBroadphase();
            using var world = new CollisionWorld(dispatcher, broadphase, configuration);
            using var body = new CollisionObject { CollisionShape = oldShape.Shape };
            world.AddCollisionObject(body);
            var hits = 0; var misses = 0;
            for (var i = 0; i < 1024; i++)
            {
                var start = new BulletVector(i % 32 * 5 - 15, 1100, i / 32 * 5 - 15);
                var end = new BulletVector(start.X, -20, start.Z);
                using var oldHit = new ClosestRayResultCallback(ref start, ref end);
                using var newHit = new ClosestRayResultCallback(ref start, ref end);
                body.CollisionShape = oldShape.Shape; world.UpdateSingleAabb(body); world.RayTest(start, end, oldHit);
                body.CollisionShape = newShape.Shape; world.UpdateSingleAabb(body); world.RayTest(start, end, newHit);
                Assert.AreEqual(oldHit.HasHit, newHit.HasHit);
                Assert.AreEqual(oldHit.ClosestHitFraction, newHit.ClosestHitFraction);
                Assert.AreEqual(oldHit.HitPointWorld, newHit.HitPointWorld); Assert.AreEqual(oldHit.HitNormalWorld, newHit.HitNormalWorld);
                if (oldHit.HasHit) hits++; else misses++;
            }
            world.RemoveCollisionObject(body);
            Assert.Greater(hits, 0); Assert.Greater(misses, 0);
            expected.Dispose(); actual.Dispose();
        }

        [TestCase("flat", false)]
        [TestCase("hills", false)]
        [TestCase("caves", false)]
        [TestCase("water", false)]
        [TestCase("hills", true)]
        [TestCase("caves", true)]
        [TestCase("water", true)]
        public void MeasureCollisionTerrainAndBvh(string Shape, bool Bvh)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_COLLISION_TERRAIN_BENCHMARK") != "1") Assert.Ignore("Opt-in collision terrain/BVH benchmark");
            using var fixture = new HeadlessTerrainFixture(Shape);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var builders = new[] { Previous(fixture), fixture.Builder };
            var times = new[] { new double[21], new double[21] }; var bytes = new[] { new long[21], new long[21] };
            var vertices = 0;
            for (var sample = -5; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 5 + order) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                var mesh = builders[variant].CreateTerrainCollisionMesh(fixture.Cache, arena);
                vertices = mesh.Vertices.Count;
                if (Bvh) using (var built = new Built(mesh)) { }
                mesh.Dispose();
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
                Assert.IsTrue(arena.IsEmpty);
            }
            var ratios = Enumerable.Range(0, 21).Select(i => times[0][i] / times[1][i]).OrderBy(v => v).ToArray();
            foreach (var values in times) Array.Sort(values); foreach (var values in bytes) Array.Sort(values);
            TestContext.Progress.WriteLine($"COLLISION_TERRAIN_BENCH shape={Shape} bvh={Bvh} vertices={vertices} previous_ms={times[0][10]:F6} current_ms={times[1][10]:F6} paired_speedup={ratios[10]:F4} previous_bytes={bytes[0][10]} current_bytes={bytes[1][10]}");
        }
    }
}
