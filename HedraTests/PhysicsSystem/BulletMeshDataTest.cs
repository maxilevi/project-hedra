using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using BulletSharp;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Framework;
using Hedra.Rendering;
using NUnit.Framework;
using BulletVector = BulletSharp.Math.Vector3;
using GameShape = Hedra.Engine.PhysicsSystem.CollisionShape;

namespace HedraTests.PhysicsSystem
{
    [NonParallelizable]
    public class BulletMeshDataTest
    {
        private static readonly Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh> Current =
            (Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>)typeof(BulletPhysics).Assembly
                .GetType("Hedra.Engine.Bullet.BulletMeshData", true).GetMethod("Create",
                    BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(
                    typeof(Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>));

        private static readonly Func<GameShape[], GameShape> Combine = (Func<GameShape[], GameShape>)typeof(BulletPhysics).Assembly
            .GetType("Hedra.Engine.Bullet.BulletMeshData", true).GetMethod("Combine", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<GameShape[], GameShape>));

        private static GameShape PreviousCombine(GameShape[] Shapes)
        {
            var accumulator = new VertexData();
            for (var i = 0; i < Shapes.Length; ++i)
                accumulator += new VertexData {
                    Vertices = Shapes[i].Vertices.ToList(), Indices = Shapes[i].Indices.ToList()
                };
            accumulator.UniqueVertices();
            return new GameShape(accumulator);
        }

        [OneTimeSetUp]
        public void LoadNative() => GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);

        // Frozen pre-change BulletPhysics.CreateIndexedMesh, including allocation.
        private static IndexedMesh Previous(ICollection<uint> Indices, ICollection<Vector3> Vertices)
        {
            var indexedMesh = new IndexedMesh();
            indexedMesh.Allocate(Indices.Count / 3, Vertices.Count);
            indexedMesh.SetData(Indices.Select(I => (int)I).ToList(),
                Vertices.SelectMany(V => new[] { V.X, V.Y, V.Z }).ToList());
            return indexedMesh;
        }

        private sealed class Traced<T> : ICollection<T>
        {
            private readonly T[] _values;
            public readonly List<string> Trace = new List<string>();
            public Traced(T[] Values) => _values = Values;
            public int Count { get { Trace.Add("count"); return _values.Length; } }
            public bool IsReadOnly => true;
            public IEnumerator<T> GetEnumerator()
            {
                Trace.Add("enumerate");
                foreach (var value in _values) { Trace.Add("next"); yield return value; }
            }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            public void CopyTo(T[] Array, int Index) { Trace.Add("copy"); _values.CopyTo(Array, Index); }
            public bool Contains(T Value) => throw new NotSupportedException();
            public void Add(T Value) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public bool Remove(T Value) => throw new NotSupportedException();
        }

        private sealed class DerivedList<T> : List<T>
        {
            public DerivedList(IEnumerable<T> Values) : base(Values) { }
        }

        private static ICollection<T> Collection<T>(T[] Values, string Kind, IAllocator Arena) where T : unmanaged =>
            Kind switch {
                "array" => Values, "list" => Values.ToList(), "native" => new NativeList<T>(Arena, Values),
                "readonly" => Array.AsReadOnly(Values), "custom" => new Traced<T>(Values),
                "derived" => new DerivedList<T>(Values), _ => throw new ArgumentException(Kind)
            };

        private static void Same(IndexedMesh Expected, IndexedMesh Actual)
        {
            Assert.AreEqual(Expected.IndexType, Actual.IndexType); Assert.AreEqual(Expected.VertexType, Actual.VertexType);
            Assert.AreEqual(Expected.NumTriangles, Actual.NumTriangles); Assert.AreEqual(Expected.NumVertices, Actual.NumVertices);
            Assert.AreEqual(Expected.TriangleIndexStride, Actual.TriangleIndexStride);
            Assert.AreEqual(Expected.VertexStride, Actual.VertexStride);
            void Bytes(IntPtr A, IntPtr B, int Count)
            {
                var a = new byte[Count]; var b = new byte[Count];
                Marshal.Copy(A, a, 0, Count); Marshal.Copy(B, b, 0, Count);
                CollectionAssert.AreEqual(a, b);
            }
            Bytes(Expected.TriangleIndexBase, Actual.TriangleIndexBase, Expected.NumTriangles * Expected.TriangleIndexStride);
            Bytes(Expected.VertexBase, Actual.VertexBase, Expected.NumVertices * Expected.VertexStride);
        }

        [TestCase("array")]
        [TestCase("list")]
        [TestCase("native")]
        [TestCase("readonly")]
        [TestCase("custom")]
        [TestCase("derived")]
        public void NativeBuffersRetainEveryBitAndCollectionBehavior(string Kind)
        {
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 8, 128);
            var random = new Random(931);
            foreach (var count in new[] { 1, 3, 17, 256, 8193 })
            {
                var vertices = new Vector3[count]; var indices = new uint[count * 3];
                float Value() => BitConverter.Int32BitsToSingle(unchecked((int)random.NextInt64(0, 1L << 32)));
                for (var i = 0; i < count; i++) vertices[i] = new Vector3(Value(), Value(), Value());
                vertices[0] = new Vector3(-0f, float.Epsilon, BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042)));
                for (var i = 0; i < indices.Length; i++) indices[i] = (uint)random.NextInt64(0, 1L << 32);
                var oldIndices = Collection(indices, Kind, arena); var oldVertices = Collection(vertices, Kind, arena);
                var newIndices = Collection(indices, Kind, arena); var newVertices = Collection(vertices, Kind, arena);
                using var expected = Previous(oldIndices, oldVertices); using var actual = Current(newIndices, newVertices);
                Same(expected, actual);
                if (Kind == "custom")
                {
                    CollectionAssert.AreEqual(((Traced<uint>)oldIndices).Trace, ((Traced<uint>)newIndices).Trace);
                    CollectionAssert.AreEqual(((Traced<Vector3>)oldVertices).Trace, ((Traced<Vector3>)newVertices).Trace);
                }
                if (Kind == "native")
                {
                    ((IDisposable)oldIndices).Dispose(); ((IDisposable)oldVertices).Dispose();
                    ((IDisposable)newIndices).Dispose(); ((IDisposable)newVertices).Dispose();
                }
            }
        }

        private static (uint[] Indices, Vector3[] Vertices) Grid(int Side)
        {
            var vertices = new Vector3[(Side + 1) * (Side + 1)]; var indices = new uint[Side * Side * 6];
            for (var z = 0; z <= Side; z++)
            for (var x = 0; x <= Side; x++)
                vertices[z * (Side + 1) + x] = new Vector3(x - Side * .5f,
                    MathF.Sin(x * .13f) * MathF.Cos(z * .17f) * 3, z - Side * .5f);
            var at = 0;
            for (var z = 0; z < Side; z++)
            for (var x = 0; x < Side; x++)
            {
                var a = (uint)(z * (Side + 1) + x); var b = a + (uint)Side + 1;
                indices[at++] = a; indices[at++] = b; indices[at++] = a + 1;
                indices[at++] = a + 1; indices[at++] = b; indices[at++] = b + 1;
            }
            return (indices, vertices);
        }

        [TestCase(0, 0)]
        [TestCase(0, 3)]
        [TestCase(3, 0)]
        public void EmptyCollectionsRetainTheOriginalBufferLayout(int Indices, int Vertices)
        {
            var indices = new uint[Indices]; var vertices = new Vector3[Vertices];
            using var expected = Previous(indices, vertices); using var actual = Current(indices, vertices);
            Same(expected, actual);
        }

        [Test]
        public void BulletOwnsCopiedDataAfterSourceArenaGrowsAndIsDisposed()
        {
            var grid = Grid(16);
            using var expected = Previous(grid.Indices, grid.Vertices);
            IndexedMesh actual;
            using (var arena = new ResizableHeapAllocator(Allocator.Megabyte * 8, 128))
            {
                using var indices = new NativeList<uint>(arena, grid.Indices);
                using var vertices = new NativeList<Vector3>(arena, grid.Vertices);
                actual = Current(indices, vertices);
                // Grow the arena after copying, then overwrite both sources.
                using var growth = new NativeList<Vector3>(arena, new Vector3[32768]);
                for (var i = 0; i < indices.Count; i++) indices[i] = uint.MaxValue;
                for (var i = 0; i < vertices.Count; i++) vertices[i] = new Vector3(float.NaN);
                Same(expected, actual);
            }
            using (actual) Same(expected, actual);
        }

        private static GameShape[] Shapes(int Count, bool Exceptional = false)
        {
            var shapes = new GameShape[Count]; var grid = Grid(4);
            for (var i = 0; i < Count; i++)
            {
                var vertices = grid.Vertices.Select(v => v + new Vector3(i % 16 * 7 - 64, i % 7, i / 16 * 7)).ToList();
                if (Exceptional)
                {
                    vertices[0] = new Vector3(-0f, float.Epsilon, float.MaxValue);
                    vertices[1] = new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity);
                }
                shapes[i] = new GameShape(new VertexData { Vertices = vertices, Indices = grid.Indices.ToList() });
            }
            return shapes;
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(16, false)]
        [TestCase(256, false)]
        [TestCase(16, true)]
        public void CombinedGeometryRetainsOrderingBitsBoundsAndInputIndependence(int Count, bool Exceptional)
        {
            var shapes = Shapes(Count, Exceptional);
            var expected = PreviousCombine(shapes); var actual = Combine(shapes);
            CollectionAssert.AreEqual(expected.Indices, actual.Indices);
            CollectionAssert.AreEqual(MemoryMarshal.AsBytes(expected.Vertices.AsSpan()).ToArray(),
                MemoryMarshal.AsBytes(actual.Vertices.AsSpan()).ToArray());
            void Bits(float A, float B) => Assert.AreEqual(BitConverter.SingleToInt32Bits(A), BitConverter.SingleToInt32Bits(B));
            Bits(expected.BroadphaseCenter.X, actual.BroadphaseCenter.X);
            Bits(expected.BroadphaseCenter.Y, actual.BroadphaseCenter.Y);
            Bits(expected.BroadphaseCenter.Z, actual.BroadphaseCenter.Z);
            Bits(expected.BroadphaseRadius, actual.BroadphaseRadius); Bits(expected.Height, actual.Height);
            if (Count > 0)
            {
                var old = shapes[0].Vertices[0]; actual.Vertices[0] = Vector3.One;
                Assert.AreEqual(old, shapes[0].Vertices[0]); actual.Indices[0] = 99;
                Assert.AreEqual(0, shapes[0].Indices[0]);
            }
        }

        private sealed class Built : IDisposable
        {
            public readonly IndexedMesh Mesh;
            public readonly TriangleIndexVertexArray Interface;
            public readonly BvhTriangleMeshShape Shape;
            public Built(IndexedMesh Mesh)
            {
                this.Mesh = Mesh; Interface = new TriangleIndexVertexArray(); Interface.AddIndexedMesh(Mesh);
                Shape = new BvhTriangleMeshShape(Interface, true);
            }
            public void Dispose() { Shape.Dispose(); Interface.Dispose(); Mesh.Dispose(); }
        }

        [TestCase(8, false)]
        [TestCase(32, false)]
        [TestCase(128, false)]
        [TestCase(64, true)]
        public void BvhBoundsAndActualRayHitsMatch(int Side, bool StaticShapes)
        {
            var grid = Grid(Side);
            var currentGrid = grid;
            if (StaticShapes)
            {
                var shapes = Shapes(Side); var oldCombined = PreviousCombine(shapes); var newCombined = Combine(shapes);
                grid = (oldCombined.Indices, oldCombined.Vertices.Select(v => v - oldCombined.BroadphaseCenter).ToArray());
                currentGrid = (newCombined.Indices, newCombined.Vertices.Select(v => v - newCombined.BroadphaseCenter).ToArray());
            }
            using var expected = new Built(Previous(grid.Indices, grid.Vertices));
            using var actual = new Built(Current(currentGrid.Indices, currentGrid.Vertices));
            Assert.AreEqual(expected.Shape.LocalAabbMin, actual.Shape.LocalAabbMin);
            Assert.AreEqual(expected.Shape.LocalAabbMax, actual.Shape.LocalAabbMax);
            using var configuration = new DefaultCollisionConfiguration();
            using var dispatcher = new CollisionDispatcher(configuration); using var broadphase = new DbvtBroadphase();
            using var world = new CollisionWorld(dispatcher, broadphase, configuration);
            using var body = new CollisionObject { CollisionShape = expected.Shape };
            world.AddCollisionObject(body);
            var random = new Random(37);
            var hits = 0; var misses = 0;
            for (var ray = 0; ray < 256; ray++)
            {
                var x = (float)(random.NextDouble() - .5) * Side * 1.2f;
                var z = (float)(random.NextDouble() - .5) * Side * 1.2f;
                var start = new BulletVector(x, 20, z); var end = new BulletVector(x + .3f, -20, z - .7f);
                using var oldHit = new ClosestRayResultCallback(ref start, ref end);
                using var newHit = new ClosestRayResultCallback(ref start, ref end);
                body.CollisionShape = expected.Shape; world.UpdateSingleAabb(body); world.RayTest(start, end, oldHit);
                body.CollisionShape = actual.Shape; world.UpdateSingleAabb(body); world.RayTest(start, end, newHit);
                Assert.AreEqual(oldHit.HasHit, newHit.HasHit);
                Assert.AreEqual(oldHit.ClosestHitFraction, newHit.ClosestHitFraction);
                Assert.AreEqual(oldHit.HitPointWorld, newHit.HitPointWorld);
                Assert.AreEqual(oldHit.HitNormalWorld, newHit.HitNormalWorld);
                if (oldHit.HasHit) hits++; else misses++;
            }
            world.RemoveCollisionObject(body);
            Assert.Greater(hits, 0); Assert.Greater(misses, 0);
        }

        [TestCase(16, false, "array")]
        [TestCase(64, false, "array")]
        [TestCase(128, false, "array")]
        [TestCase(128, false, "list")]
        [TestCase(128, false, "native")]
        [TestCase(16, true, "array")]
        [TestCase(64, true, "array")]
        [TestCase(128, true, "array")]
        [TestCase(128, true, "native")]
        public void MeasureNativeSubmissionAndCompleteBvhBuild(int Side, bool Bvh, string Kind)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BULLET_MESH_BENCHMARK") != "1")
                Assert.Ignore("Opt-in actual Bullet buffer/BVH construction benchmark; no game or window");
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var grid = Grid(Side); var indices = Collection(grid.Indices, Kind, arena);
            var vertices = Collection(grid.Vertices, Kind, arena);
            var builders = new Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>[] { Previous, Current };
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
            var iterations = Bvh ? 2 : 16;
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < iterations; i++)
                {
                    var mesh = builders[variant](indices, vertices);
                    if (Bvh) using (var built = new Built(mesh)) { }
                    else mesh.Dispose();
                }
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / iterations;
                var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
            }
            var ratios = new double[15];
            for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]);
            TestContext.Progress.WriteLine($"BULLET_MESH_BENCH side={Side} bvh={Bvh} kind={Kind} vertices={grid.Vertices.Length} indices={grid.Indices.Length} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
            if (Kind == "native") { ((IDisposable)indices).Dispose(); ((IDisposable)vertices).Dispose(); }
        }

        [TestCase(1, false)]
        [TestCase(64, false)]
        [TestCase(256, false)]
        [TestCase(1, true)]
        [TestCase(64, true)]
        [TestCase(256, true)]
        public void MeasureStaticCollisionAssembly(int Count, bool Bvh)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BULLET_MESH_BENCHMARK") != "1")
                Assert.Ignore("Opt-in static collision combination/Bullet construction benchmark");
            var shapes = Shapes(Count); var combiners = new Func<GameShape[], GameShape>[] { PreviousCombine, Combine };
            var builders = new Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>[] { Previous, Current };
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
            var iterations = Bvh ? 2 : 8;
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < iterations; i++)
                {
                    var combined = combiners[variant](shapes);
                    if (Bvh)
                    {
                        // Same center/subtraction as CreateShapesRigidbody; no weld.
                        var center = combined.BroadphaseCenter;
                        var local = combined.Vertices.Select(v => v - center).ToArray();
                        using var built = new Built(builders[variant](combined.Indices, local));
                    }
                }
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / iterations;
                var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
                if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = allocated; }
            }
            var ratios = new double[15];
            for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]);
            TestContext.Progress.WriteLine($"BULLET_STATIC_BENCH shapes={Count} bvh={Bvh} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
        }
    }
}
