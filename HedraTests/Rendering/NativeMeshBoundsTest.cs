using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Hedra.Engine.Game;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class NativeMeshBoundsTest
    {
        private IAssetProvider _assets;
        private IGLProvider _gl;

        [OneTimeSetUp]
        public void Setup()
        {
            _assets = AssetManager.Provider; _gl = Renderer.Provider;
            AssetManager.Provider = new DummyAssetProvider(); Renderer.Provider = new DummyGLProvider();
        }

        [OneTimeTearDown]
        public void Cleanup() { AssetManager.Provider = _assets; Renderer.Provider = _gl; }

        private delegate void Bounds(NativeVertexData Mesh, out Vector3 Minimum, out Vector3 Maximum);
        private static readonly Bounds Current = (Bounds)typeof(NativeVertexData).Assembly
            .GetType("Hedra.Engine.Rendering.Geometry.NativeMeshBounds", true).GetMethod("Compute",
                BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(Bounds));
        private static readonly Func<NativeVertexData, float> MaximumY = (Func<NativeVertexData, float>)typeof(NativeVertexData).Assembly
            .GetType("Hedra.Engine.Rendering.Geometry.NativeMeshBounds", true).GetMethod("MaximumY",
                BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(Func<NativeVertexData, float>));

        private static void Previous(NativeVertexData Mesh, out Vector3 Minimum, out Vector3 Maximum)
        {
            Minimum = new Vector3(Mesh.SupportPoint(-Vector3.UnitX).X, Mesh.SupportPoint(-Vector3.UnitY).Y,
                Mesh.SupportPoint(-Vector3.UnitZ).Z);
            Maximum = new Vector3(Mesh.SupportPoint(Vector3.UnitX).X, Mesh.SupportPoint(Vector3.UnitY).Y,
                Mesh.SupportPoint(Vector3.UnitZ).Z);
        }

        private static void Bits(Vector3 A, Vector3 B)
        {
            var a = MemoryMarshal.Cast<Vector3, int>(MemoryMarshal.CreateReadOnlySpan(ref A, 1));
            var b = MemoryMarshal.Cast<Vector3, int>(MemoryMarshal.CreateReadOnlySpan(ref B, 1));
            for (var i = 0; i < 3; i++) Assert.AreEqual(a[i], b[i], $"Component {i}");
        }

        private static void Compare(NativeVertexData Mesh)
        {
            Previous(Mesh, out var oldMin, out var oldMax); Current(Mesh, out var newMin, out var newMax);
            Bits(oldMin, newMin); Bits(oldMax, newMax);
            Assert.AreEqual(BitConverter.SingleToInt32Bits(Mesh.SupportPoint(Vector3.UnitY).Y),
                BitConverter.SingleToInt32Bits(MaximumY(Mesh)));
            foreach (var offset in new[] { (X: 0, Z: 0), (X: -4096, Z: 4992), (X: int.MinValue, Z: int.MaxValue) })
            {
                var oldMesh = (ChunkMesh)FormatterServices.GetUninitializedObject(typeof(ChunkMesh));
                var newMesh = (ChunkMesh)FormatterServices.GetUninitializedObject(typeof(ChunkMesh));
                oldMesh.SetBounds(new Vector3(oldMin.X - offset.X, oldMin.Y, oldMin.Z - offset.Z),
                    new Vector3(oldMax.X - offset.X, oldMax.Y, oldMax.Z - offset.Z));
                var minimum = newMin; var maximum = newMax;
                minimum.X -= offset.X; minimum.Z -= offset.Z;
                maximum.X -= offset.X; maximum.Z -= offset.Z;
                newMesh.SetBounds(minimum, maximum);
                Bits(oldMesh.Min, newMesh.Min); Bits(oldMesh.Max, newMesh.Max); Bits(oldMesh.Position, newMesh.Position);
                // Uninitialized instances have no owned native/GL resources.
                GC.SuppressFinalize(oldMesh); GC.SuppressFinalize(newMesh);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FiniteFloatBitsAndReverseTiesMatchAllSixSupportScans(bool Colors)
        {
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var mesh = new NativeVertexData(owner); var random = new Random(163);
            float Finite()
            {
                var bits = unchecked((int)random.NextInt64(0, 1L << 32));
                var value = BitConverter.Int32BitsToSingle(bits);
                return float.IsFinite(value) ? value : BitConverter.Int32BitsToSingle(bits & unchecked((int)0xff7fffff));
            }
            foreach (var count in new[] { 0, 1, 3, 127, 65536 })
            {
                mesh.Vertices.Clear(); mesh.Colors.Clear();
                for (var i = 0; i < count; i++)
                {
                    mesh.Vertices.Add(new Vector3(Finite(), Finite(), Finite()));
                    if (Colors) mesh.Colors.Add(new Vector4(float.NaN, -0f, float.PositiveInfinity, -1));
                }
                Compare(mesh);
            }
            foreach (var value in new[] { -0f, 0f, float.Epsilon, -float.Epsilon, float.MaxValue, float.MinValue, 1f, -1f })
            {
                mesh.Vertices.Set(new[] { new Vector3(value), new Vector3(value) });
                mesh.Colors.Set(Vector4.One, Colors ? 2 : 0); Compare(mesh);
            }
            mesh.Vertices.Set(new[] { new Vector3(0f), new Vector3(-0f) });
            mesh.Colors.Set(Vector4.One, Colors ? 2 : 0); Compare(mesh);
            mesh.Vertices.Set(new[] { new Vector3(-0f), new Vector3(0f) }); Compare(mesh);
            mesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
        }

        [Test]
        public void NonfinitePointsRetainOriginalCrossComponentDotBehavior()
        {
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 8, 128);
            var mesh = new NativeVertexData(owner);
            var values = new[] { -0f, 0f, -7f, 11f, float.MinValue, float.MaxValue, float.NaN,
                BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042)), float.PositiveInfinity, float.NegativeInfinity };
            foreach (var x in values)
            foreach (var y in values)
            foreach (var z in values)
            {
                mesh.Vertices.Set(new[] { new Vector3(3, -5, 7), new Vector3(x, y, z), new Vector3(-2, 1, 4) });
                mesh.Colors.Set(Vector4.One, 3); Compare(mesh);
            }
            mesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
        }

        private sealed class TracedColors : NativeList<Vector4>, IList<Vector4>
        {
            public readonly List<int> Reads = new List<int>();
            public TracedColors(IAllocator Owner, int Count) : base(Owner) { Set(Vector4.One, Count); }
            Vector4 IList<Vector4>.this[int Index] { get { Reads.Add(Index); return this[Index]; } set => this[Index] = value; }
        }

        [Test]
        public void CustomCollectionAccessOrderKeepsTheOriginalFallback()
        {
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 8, 128);
            var mesh = new NativeVertexData(owner); mesh.Vertices.AddRange(Enumerable.Range(0, 127).Select(i => new Vector3(i, i % 3, -i)));
            var colors = new TracedColors(owner, mesh.Vertices.Count); mesh.Colors.Dispose();
            typeof(NativeVertexData).GetField("<Colors>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(mesh, colors);
            Previous(mesh, out var oldMin, out var oldMax); var expectedReads = colors.Reads.ToArray(); colors.Reads.Clear();
            Current(mesh, out var newMin, out var newMax);
            Bits(oldMin, newMin); Bits(oldMax, newMax); CollectionAssert.AreEqual(expectedReads, colors.Reads);
            colors.Reads.Clear(); var y = mesh.SupportPoint(Vector3.UnitY).Y;
            expectedReads = colors.Reads.ToArray(); colors.Reads.Clear();
            Assert.AreEqual(BitConverter.SingleToInt32Bits(y), BitConverter.SingleToInt32Bits(MaximumY(mesh)));
            CollectionAssert.AreEqual(expectedReads, colors.Reads);
            mesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
        }

        [Test]
        public void WarmBoundsScansAllocateNothing()
        {
            using var owner = new HeapAllocator(65536); var mesh = new NativeVertexData(owner);
            mesh.Vertices.AddRange(Enumerable.Range(0, 127).Select(i => new Vector3(i, -i, i % 7)));
            mesh.Colors.Set(Vector4.One, mesh.Vertices.Count);
            Current(mesh, out _, out _); MaximumY(mesh); var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 4096; i++) { Current(mesh, out _, out _); MaximumY(mesh); }
            Assert.Zero(GC.GetAllocatedBytesForCurrentThread() - before); mesh.Dispose();
        }

        [TestCase("hills", false)]
        [TestCase("caves", false)]
        [TestCase("water", false)]
        [TestCase("hills", true)]
        [TestCase("caves", true)]
        [TestCase("water", true)]
        public void MeasureBoundsAndMeshPreparation(string Shape, bool Optimize)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_NATIVE_BOUNDS_BENCHMARK") != "1") Assert.Ignore("Opt-in bounds/mesh preparation benchmark");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var fixture = new HeadlessTerrainFixture(Shape);
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var output = fixture.Builder.CreateTerrainMesh(owner, 1, fixture.Cache);
            var source = output.StaticData.ToVertexData(); var water = output.WaterData.ToVertexData(); output.Dispose();
            var methods = new Bounds[] { Previous, Current }; var times = new[] { new double[15], new double[15] };
            var height = new Func<NativeVertexData, float>[] { mesh => mesh.SupportPoint(Vector3.UnitY).Y, MaximumY };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var mesh = source.NativeClone(owner); var waterMesh = water.NativeClone(owner);
                var rendered = (ChunkMesh)FormatterServices.GetUninitializedObject(typeof(ChunkMesh)); GC.SuppressFinalize(rendered);
                var repeats = Optimize ? 1 : 16;
                var start = Stopwatch.GetTimestamp();
                for (var repeat = 0; repeat < repeats; repeat++)
                {
                    methods[variant](mesh, out var min, out var max);
                    rendered.SetBounds(min, new Vector3(max.X, Math.Max(max.Y, height[variant](waterMesh)), max.Z));
                    if (Optimize)
                    {
                        using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 8);
                        mesh.Optimize(scratch); waterMesh.Optimize(scratch);
                    }
                }
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / repeats;
                if (sample >= 0) times[variant][sample] = elapsed;
                mesh.Dispose(); waterMesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
            }
            var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]);
            TestContext.Progress.WriteLine($"NATIVE_BOUNDS_BENCH shape={Shape} optimize={Optimize} vertices={source.Vertices.Count} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4}");
        }
    }
}
