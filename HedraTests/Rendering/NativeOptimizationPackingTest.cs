using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Hedra.Engine.Game;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using Hedra.Rendering;
using NUnit.Framework;
using Pointer = Hedra.Framework.Pointer;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class NativeOptimizationPackingTest
    {
        [OneTimeSetUp]
        public void LoadNative() => GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);

        private static void Previous(IAllocator Arena, NativeVertexData Mesh) => MeshOperations.Optimize(Arena,
            Mesh.Indices, Mesh.Vertices, Mesh.Normals, Mesh.Colors, Mesh.Extradata);

        private static void Same(NativeVertexData Expected, NativeVertexData Actual)
        {
            void Bits<T>(NativeList<T> A, NativeList<T> B) where T : unmanaged
            {
                Assert.AreEqual(A.Count, B.Count);
                var a = MemoryMarshal.AsBytes(new ReadOnlySpan<T>((void*)A.Pointer, A.Count));
                var b = MemoryMarshal.AsBytes(new ReadOnlySpan<T>((void*)B.Pointer, B.Count));
                if (!a.SequenceEqual(b)) Assert.Fail($"{typeof(T).Name} stream differs");
            }
            Bits(Expected.Indices, Actual.Indices); Bits(Expected.Vertices, Actual.Vertices);
            Bits(Expected.Normals, Actual.Normals); Bits(Expected.Colors, Actual.Colors); Bits(Expected.Extradata, Actual.Extradata);
        }

        private static VertexData Synthetic(int Count, bool Extra, bool Exceptional)
        {
            var mesh = new VertexData(); var random = new Random(43);
            float Attribute() => Exceptional ? BitConverter.Int32BitsToSingle(unchecked((int)random.NextInt64(0, 1L << 32)))
                : (float)random.NextDouble();
            for (var i = 0; i < Count; i++)
            {
                var group = i % 17;
                mesh.Vertices.Add(new Vector3(group % 5, group % 3 * .2f, group / 5));
                mesh.Normals.Add(new Vector3(Attribute(), Attribute(), Attribute()));
                mesh.Colors.Add(new Vector4(Attribute(), Attribute(), Attribute(), Attribute()));
                if (Extra) mesh.Extradata.Add(Attribute());
                if (i > 0 && i % 5 == 0)
                {
                    mesh.Vertices[i] = mesh.Vertices[i - 1]; mesh.Normals[i] = mesh.Normals[i - 1];
                    mesh.Colors[i] = mesh.Colors[i - 1]; if (Extra) mesh.Extradata[i] = mesh.Extradata[i - 1];
                }
            }
            if (Count > 0)
            {
                mesh.Vertices[0] = new Vector3(-0f, float.Epsilon, 0);
                mesh.Colors[0] = new Vector4(-0f, float.NaN, float.PositiveInfinity,
                    BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042)));
                // Includes unused vertices, duplicate triangles and degenerate triangles.
                for (var i = 0; i < Count * 6; i++) mesh.Indices.Add((uint)random.Next(Math.Max(1, Count * 3 / 4)));
            }
            return mesh;
        }

        private sealed class MovingArena : Allocator
        {
            private IntPtr _buffer; private int _size;
            public int Moves;
            public MovingArena() : base(Megabyte * 64) { }
            protected override void* CreateBuffer() => null;
            protected override Pointer GetPointer(int Offset, int Size)
            {
                var end = checked(Offset + Size);
                if (end > _size)
                {
                    var next = Marshal.AllocHGlobal(end);
                    if (_buffer != IntPtr.Zero)
                    {
                        Buffer.MemoryCopy((void*)_buffer, (void*)next, end, _size);
                        new Span<byte>((void*)_buffer, _size).Fill(0xcc);
                        Marshal.FreeHGlobal(_buffer); Moves++;
                    }
                    _buffer = next; _size = end;
                }
                return new Pointer(() => _buffer, Offset);
            }
            protected override void FreeBuffer() { Marshal.FreeHGlobal(_buffer); _buffer = IntPtr.Zero; }
        }

        private static void Compare(VertexData Source, bool Shared)
        {
            using var expectedOwner = new MovingArena(); using var actualOwner = new MovingArena();
            using var expectedScratch = new MovingArena(); using var actualScratch = new MovingArena();
            var expected = Source.NativeClone(expectedOwner); var actual = Source.NativeClone(actualOwner);
            var moves = actualOwner.Moves;
            Previous(Shared ? expectedOwner : expectedScratch, expected);
            actual.Optimize(Shared ? actualOwner : actualScratch);
            Same(expected, actual);
            if (Source.Colors.Count > 0)
            {
                if (Shared) Assert.Greater(actualOwner.Moves, moves);
                else Assert.Greater(actualScratch.Moves, 0);
            }
            expected.Dispose(); actual.Dispose();
            Assert.IsTrue(expectedOwner.IsEmpty); Assert.IsTrue(actualOwner.IsEmpty);
            Assert.IsTrue(expectedScratch.IsEmpty); Assert.IsTrue(actualScratch.IsEmpty);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void EveryStreamRetainsBitsAcrossSharedAndSeparateMovingArenas(bool Extra, bool Shared)
        {
            foreach (var count in new[] { 1, 3, 17, 127, 1024 })
            foreach (var exceptional in new[] { false, true }) Compare(Synthetic(count, Extra, exceptional), Shared);
        }

        [TestCase("flat")]
        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("water")]
        public void ProductionTerrainStreamsMatchAtEveryLod(string Shape)
        {
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, 128);
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                var output = terrain.Builder.CreateTerrainMesh(arena, lod, terrain.Cache);
                try
                {
                    Compare(output.StaticData.ToVertexData(), lod % 4 == 0);
                    Compare(output.WaterData.ToVertexData(), lod % 4 != 0);
                }
                finally { output.Dispose(); }
            }
        }

        [Test]
        public void UncoloredAndEmptyMeshesStayUnchanged()
        {
            var mesh = Synthetic(127, true, false); mesh.Colors.Clear();
            Compare(mesh, true); Compare(new VertexData(), false);
        }

        private sealed class TracedColors : NativeList<Vector4>, IList<Vector4>
        {
            public readonly List<string> Trace = new List<string>();
            public TracedColors(IAllocator Owner, ICollection<Vector4> Values) : base(Owner, Values) { }
            int ICollection<Vector4>.Count { get { Trace.Add("count"); return Count; } }
            Vector4 IList<Vector4>.this[int Index] {
                get { Trace.Add("get"); return this[Index]; }
                set { Trace.Add("set"); this[Index] = value; }
            }
            void ICollection<Vector4>.Clear() { Trace.Add("clear"); Clear(); }
            void ICollection<Vector4>.Add(Vector4 Value) { Trace.Add("add"); Add(Value); }
        }

        [Test]
        public void CustomCollectionFallbackKeepsInterfaceReadsAndWrites()
        {
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var source = Synthetic(127, true, false);
            var expected = source.NativeClone(owner); var actual = source.NativeClone(owner);
            TracedColors Replace(NativeVertexData Mesh)
            {
                var colors = new TracedColors(owner, source.Colors); Mesh.Colors.Dispose();
                typeof(NativeVertexData).GetField("<Colors>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(Mesh, colors); return colors;
            }
            var oldColors = Replace(expected); var newColors = Replace(actual);
            Previous(scratch, expected); actual.Optimize(scratch);
            Same(expected, actual); CollectionAssert.AreEqual(oldColors.Trace, newColors.Trace);
            expected.Dispose(); actual.Dispose(); Assert.IsTrue(owner.IsEmpty); Assert.IsTrue(scratch.IsEmpty);
        }

        [Test]
        public void AliasedPositionAndNormalListsKeepTheOriginalMutationSemantics()
        {
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var source = Synthetic(127, true, false);
            var expected = source.NativeClone(owner); var actual = source.NativeClone(owner);
            foreach (var mesh in new[] { expected, actual })
            {
                mesh.Normals.Dispose();
                typeof(NativeVertexData).GetField("<Normals>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(mesh, mesh.Vertices);
            }
            Previous(scratch, expected); actual.Optimize(scratch); Same(expected, actual);
            expected.Dispose(); actual.Dispose(); Assert.IsTrue(owner.IsEmpty); Assert.IsTrue(scratch.IsEmpty);
        }

        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("water")]
        [TestCase("synthetic")]
        public void MeasureCompleteMeshOptimization(string Shape)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_OPTIMIZATION_PACKING_BENCHMARK") != "1")
                Assert.Ignore("Opt-in complete native mesh optimization CPU benchmark, no rendering/upload");
            VertexData source;
            if (Shape == "synthetic") source = Synthetic(16384, true, false);
            else
            {
                using var terrain = new HeadlessTerrainFixture(Shape);
                using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, 128);
                var output = terrain.Builder.CreateTerrainMesh(arena, 1, terrain.Cache);
                source = (Shape == "water" ? output.WaterData : output.StaticData).ToVertexData(); output.Dispose();
            }
            Assert.Greater(source.Vertices.Count, 0); Assert.Greater(source.Indices.Count, 0);
            Compare(source, false);
            using var oldOwner = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            using var newOwner = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            using var oldScratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            using var newScratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            var times = new[] { new double[15], new double[15] }; var allocations = new[] { new long[15], new long[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var owner = variant == 0 ? oldOwner : newOwner; var scratch = variant == 0 ? oldScratch : newScratch;
                var mesh = source.NativeClone(owner);
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                if (variant == 0) Previous(scratch, mesh); else mesh.Optimize(scratch);
                var ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (sample >= 0) { times[variant][sample] = ms; allocations[variant][sample] = bytes; }
                mesh.Dispose(); Assert.IsTrue(owner.IsEmpty); Assert.IsTrue(scratch.IsEmpty);
            }
            var ratios = new double[15];
            for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(allocations[0]); Array.Sort(allocations[1]);
            TestContext.Progress.WriteLine($"OPTIMIZATION_PACKING_BENCH shape={Shape} vertices={source.Vertices.Count} indices={source.Indices.Count} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={allocations[0][7]} current_bytes={allocations[1][7]}");
        }
    }
}
