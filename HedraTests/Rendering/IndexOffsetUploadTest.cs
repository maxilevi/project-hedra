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
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Windowing;
using Hedra.Framework;
using Hedra.Game;
using NUnit.Framework;
using GL = Silk.NET.OpenGL.GL;
using GlTarget = Silk.NET.OpenGL.BufferTargetARB;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class IndexOffsetUploadTest
    {
        private static readonly Action<NativeArray<uint>, uint> Apply = (Action<NativeArray<uint>, uint>)typeof(WorldBuffer).Assembly
            .GetType("Hedra.Engine.Rendering.NativeIndexOffsets", true).GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(Action<NativeArray<uint>, uint>));
        private static void Previous(NativeArray<uint> Data, uint Offset)
        {
            for (var i = 0; i < Data.Length; i++) Data[i] += Offset;
        }

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(15)]
        [TestCase(16)]
        [TestCase(17)]
        [TestCase(255)]
        [TestCase(257)]
        [TestCase(65537)]
        public void UnsignedOverflowVectorTailsAndRepeatedCallsMatchEveryBit(int Length)
        {
            using var owner = new HeapAllocator(Allocator.Megabyte * 4);
            var expected = new NativeArray<uint>(owner, Length); var actual = new NativeArray<uint>(owner, Length);
            var neighbor = new NativeArray<uint>(owner, 16); var random = new Random(37);
            for (var i = 0; i < 16; i++) neighbor[i] = 0x12345678u + (uint)i;
            foreach (var offset in new[] { 0u, 1u, 3u, 397u, 0x80000000u, uint.MaxValue })
            {
                for (var i = 0; i < Length; i++) expected[i] = actual[i] = (uint)random.NextInt64(0, 1L << 32);
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    Previous(expected, offset); Apply(actual, offset);
                    CollectionAssert.AreEqual(expected, actual);
                    for (var i = 0; i < 16; i++) Assert.AreEqual(0x12345678u + (uint)i, neighbor[i]);
                }
            }
            Apply(default, 0); Apply(default, 397);
            expected.Dispose(); actual.Dispose(); neighbor.Dispose(); Assert.IsTrue(owner.IsEmpty);
        }

        [Test]
        public void RepeatedIndexPassesAllocateNothingAfterWarmup()
        {
            using var owner = new HeapAllocator(65536);
            var data = new NativeArray<uint>(owner, 1025);
            for (var i = 0; i < data.Length; i++) data[i] = (uint)i;
            Apply(data, 397); var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 4096; i++) Apply(data, 397);
            Assert.Zero(GC.GetAllocatedBytesForCurrentThread() - before); data.Dispose();
        }

        private sealed class RecordingProvider : DummyGLProvider
        {
            private uint _next, _bound;
            private readonly Dictionary<uint, byte[]> _contents = new Dictionary<uint, byte[]>();
            public override void GenBuffers(int Count, out uint Id) => Id = ++_next;
            public override void BindBuffer(BufferTarget Target, uint Id) => _bound = Id;
            public override void BufferData(BufferTarget Target, IntPtr Size, IntPtr Data, BufferUsageHint Hint) =>
                _contents[_bound] = new byte[(int)Size];
            public override void BufferSubData(BufferTarget Target, IntPtr Offset, IntPtr Size, IntPtr Data) =>
                new ReadOnlySpan<byte>((void*)Data, (int)Size).CopyTo(_contents[_bound].AsSpan((int)Offset));
            public override void BufferSubData<T>(BufferTarget Target, IntPtr Offset, IntPtr Size, T[] Data) =>
                MemoryMarshal.AsBytes(Data.AsSpan()).Slice(0, (int)Size).CopyTo(_contents[_bound].AsSpan((int)Offset));
            public override void DeleteBuffers(int Count, ref uint Id) => _contents.Remove(Id);
            public byte[] Read(uint Id, int Bytes) => _contents[Id].AsSpan(0, Bytes).ToArray();
        }

        private sealed class Scene : IDisposable
        {
            private readonly object _source;
            public readonly Func<Vector2, NativeVertexData, bool> Update;
            public readonly Func<Dictionary<Vector2, Chunk>, int> Build;
            public readonly GeometryPool<uint> Indices;
            public readonly GeometryPool<Vector3> Vertices, Normals;
            public readonly GeometryPool<Vector4> Colors;
            private readonly VAO<Vector3, Vector4, Vector3> _vao;
            public Scene(bool Legacy)
            {
                _source = Legacy ? (object)new PreviousWorldUploadBuffer(PoolSize.VeryTiny) : new WorldBuffer(PoolSize.VeryTiny);
                var type = _source.GetType();
                Update = (Func<Vector2, NativeVertexData, bool>)type.GetMethod("Update").CreateDelegate(typeof(Func<Vector2, NativeVertexData, bool>), _source);
                Build = (Func<Dictionary<Vector2, Chunk>, int>)type.GetMethod("BuildCounts", new[] { typeof(Dictionary<Vector2, Chunk>) })
                    .CreateDelegate(typeof(Func<Dictionary<Vector2, Chunk>, int>), _source);
                Indices = (GeometryPool<uint>)type.GetProperty("Indices").GetValue(_source);
                Vertices = (GeometryPool<Vector3>)type.GetProperty("Vertices").GetValue(_source);
                Normals = (GeometryPool<Vector3>)type.GetProperty("Normals").GetValue(_source);
                Colors = (GeometryPool<Vector4>)type.GetProperty("Colors").GetValue(_source);
                _vao = (VAO<Vector3, Vector4, Vector3>)type.GetProperty("Data").GetValue(_source);
                type.GetProperty("Comparer").SetValue(_source,
                    Comparer<KeyValuePair<Vector2, ChunkRenderCommand>>.Create((a, b) => b.Key.X.CompareTo(a.Key.X)));
            }
            public (uint Count, IntPtr Offset)[] Commands(Dictionary<Vector2, Chunk> Visible)
            {
                var count = Build(Visible); var type = _source.GetType();
                var counts = (uint[])type.GetProperty("Counts").GetValue(_source);
                var offsets = (IntPtr[])type.GetProperty("Offsets").GetValue(_source);
                return Enumerable.Range(0, count).Select(i => (counts[i], offsets[i])).ToArray();
            }
            public void Dispose() { _vao.Dispose(); Indices.Dispose(); Vertices.Dispose(); Normals.Dispose(); Colors.Dispose(); }
        }

        private sealed class Backend : IDisposable
        {
            private readonly IGLProvider _provider;
            private readonly bool _testing;
            private readonly uint _buffer, _vao;
            private readonly BufferTarget _target;
            private readonly HeadlessOpenGLContext _context;
            private readonly RecordingProvider _recording;
            public GL Gl => _context?.Api;
            public Backend(bool Native)
            {
                _provider = Renderer.Provider; _testing = GameSettings.TestingMode;
                _target = Renderer.BufferHandler.Target; _buffer = Renderer.VBOBound; _vao = Renderer.VAOBound;
                if (Native)
                {
                    _context = new HeadlessOpenGLContext();
                    var provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
                    typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, Gl);
                    Renderer.Provider = provider;
                }
                else Renderer.Provider = _recording = new RecordingProvider();
                GameSettings.TestingMode = true; VBOCache.Clear(); Executer.Clear(); Renderer.BindVAO(0);
            }
            public byte[] Read(uint Id, int Bytes)
            {
                if (_recording != null) return _recording.Read(Id, Bytes);
                var data = new byte[Bytes]; Gl.BindBuffer(GlTarget.CopyReadBuffer, Id);
                fixed (byte* ptr = data) Gl.GetBufferSubData(GlTarget.CopyReadBuffer, 0, (nuint)Bytes, ptr);
                Gl.BindBuffer(GlTarget.CopyReadBuffer, 0); Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, Gl.GetError());
                return data;
            }
            public void Finish() => Gl?.Finish();
            public void Dispose()
            {
                Executer.Update(); VBOCache.Clear(); _context?.Dispose();
                Renderer.Provider = _provider; GameSettings.TestingMode = _testing;
                if (_provider != null) { Renderer.BindVAO(_vao); if (_target != 0) Renderer.BindBuffer(_target, _buffer); }
            }
        }

        private static NativeVertexData Mesh(IAllocator Owner, int Triangles, int Vertices)
        {
            var mesh = new NativeVertexData(Owner);
            for (var i = 0; i < Vertices; i++)
            {
                mesh.Vertices.Add(new Vector3(i % 32, i % 7, i / 32)); mesh.Normals.Add(Vector3.UnitY);
                mesh.Colors.Add(new Vector4(i % 13 * .07f, .3f, .7f, 1));
            }
            for (var i = 0; i < Triangles * 3; i++) mesh.Indices.Add((uint)(i % Vertices));
            var capacity = mesh.Indices.InternalArray;
            for (var i = mesh.Indices.Count; i < capacity.Length; i++) capacity[i] = 0x89abcdefu + (uint)i;
            return mesh;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteUploadsKeepAllBuffersCommandsAndInputCapacityTails(bool Native)
        {
            if (Native && (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("HEDRA_GL_INDEX_UPLOAD_CHECK") != "1"))
                Assert.Ignore("Opt-in windowless native buffer readback; game stays closed");
            using var backend = new Backend(Native); using var previous = new Scene(true); using var current = new Scene(false);
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 64, 128);
            var visible = new Dictionary<Vector2, Chunk>();
            var scenarios = new[] { (0, 1, 3), (128, 13, 17), (256, 85, 127), (128, 97, 33),
                (0, 17, 4), (256, 8193, 4097), (128, 5, 5), (256, 3, 9) };
            foreach (var (x, triangles, vertices) in scenarios)
            {
                var oldMesh = Mesh(owner, triangles, vertices); var newMesh = Mesh(owner, triangles, vertices);
                var key = new Vector2(x, 0); visible[key] = null;
                try
                {
                    Assert.AreEqual(previous.Update(key, oldMesh), current.Update(key, newMesh));
                    CollectionAssert.AreEqual(oldMesh.Indices.InternalArray, newMesh.Indices.InternalArray);
                    CollectionAssert.AreEqual(previous.Commands(visible), current.Commands(visible));
                    void Bytes<T>(GeometryPool<T> A, GeometryPool<T> B) where T : unmanaged
                    {
                        Assert.AreEqual(A.UsedMemory, B.UsedMemory);
                        CollectionAssert.AreEqual(backend.Read(A.Buffer.Id, A.UsedMemory), backend.Read(B.Buffer.Id, B.UsedMemory));
                    }
                    Bytes(previous.Indices, current.Indices); Bytes(previous.Vertices, current.Vertices);
                    Bytes(previous.Normals, current.Normals); Bytes(previous.Colors, current.Colors);
                }
                finally { oldMesh.Dispose(); newMesh.Dispose(); }
            }
            Assert.IsTrue(owner.IsEmpty);
            TestContext.Progress.WriteLine($"INDEX_UPLOAD_CHECK native={Native} scenarios={scenarios.Length} all_gpu_bytes_commands_and_capacity_tails_equal=true");
        }

        [TestCase(1024, 0u)]
        [TestCase(1024, 397u)]
        [TestCase(65536, 397u)]
        [TestCase(131073, 397u)]
        public void MeasureFullCapacityIndexOffsets(int Length, uint Offset)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_INDEX_UPLOAD_BENCHMARK") != "1") Assert.Ignore("Opt-in index offset CPU benchmark");
            using var owner = new HeapAllocator(Allocator.Megabyte * 8); var data = new NativeArray<uint>(owner, Length);
            var actions = new Action<NativeArray<uint>, uint>[] { Previous, Apply }; var times = new[] { new double[15], new double[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2; var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < 64; i++) actions[variant](data, Offset);
                if (sample >= 0) times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / 64;
            }
            Array.Sort(times[0]); Array.Sort(times[1]); data.Dispose();
            TestContext.Progress.WriteLine($"INDEX_OFFSET_BENCH length={Length} offset={Offset} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} speedup={times[0][7]/times[1][7]:F3} simd={Vector.IsHardwareAccelerated} width={Vector<uint>.Count}");
        }

        [TestCase(512, false)]
        [TestCase(8192, false)]
        [TestCase(32768, false)]
        [TestCase(512, true)]
        [TestCase(8192, true)]
        [TestCase(32768, true)]
        public void MeasureCompleteWorldBufferReplacement(int Triangles, bool Native)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_INDEX_UPLOAD_BENCHMARK") != "1") Assert.Ignore("Opt-in full buffer upload benchmark");
            if (Native && (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("HEDRA_GL_INDEX_UPLOAD_CHECK") != "1")) Assert.Ignore("Opt-in macOS native upload");
            using var backend = new Backend(Native); using var previous = new Scene(true); using var current = new Scene(false);
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            var anchor = Mesh(owner, 1, 3); previous.Update(Vector2.Zero, anchor); current.Update(Vector2.Zero, anchor); anchor.Dispose();
            var scenes = new[] { previous, current }; var times = new[] { new double[15], new double[15] };
            var capacities = new int[2];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2; var mesh = Mesh(owner, Triangles, 1024);
                capacities[variant] = mesh.Indices.InternalArray.Length; backend.Finish(); var start = Stopwatch.GetTimestamp();
                scenes[variant].Update(new Vector2(128, 0), mesh); backend.Finish();
                if (sample >= 0) times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                mesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
            }
            var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]);
            TestContext.Progress.WriteLine($"INDEX_UPLOAD_BENCH native={Native} triangles={Triangles} indices={Triangles*3} capacity={capacities[1]} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4}");
        }

        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("water")]
        public void MeasureProductionChunkUploads(string Shape)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_INDEX_UPLOAD_BENCHMARK") != "1") Assert.Ignore("Opt-in production mesh upload benchmark");
            if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("HEDRA_GL_INDEX_UPLOAD_CHECK") != "1") Assert.Ignore("Opt-in macOS native upload");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var fixture = new HeadlessTerrainFixture(Shape);
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            var output = fixture.Builder.CreateTerrainMesh(owner, 1, fixture.Cache);
            var input = Shape == "water" ? output.WaterData : output.StaticData;
            input.Optimize(scratch); var capacity = input.Indices.InternalArray.Length;
            var source = input.ToVertexData(); output.Dispose(); Assert.IsTrue(owner.IsEmpty);
            using var backend = new Backend(true); using var previous = new Scene(true); using var current = new Scene(false);
            var anchor = Mesh(owner, 1, 3); previous.Update(Vector2.Zero, anchor); current.Update(Vector2.Zero, anchor); anchor.Dispose();
            var scenes = new[] { previous, current }; var times = new[] { new double[15], new double[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 4 + order) % 2;
                var mesh = source.NativeClone(owner); var indices = source.Indices.ToArray();
                // Restore the builder's retained capacity, rather than benchmarking
                // the smaller backing array produced by cloning a logical prefix.
                var fullIndices = new NativeList<uint>(owner, new uint[capacity]); fullIndices.Set(indices);
                mesh.Indices.Dispose();
                typeof(NativeVertexData).GetField("<Indices>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(mesh, fullIndices);
                Assert.AreEqual(capacity, mesh.Indices.InternalArray.Length);
                backend.Finish(); var start = Stopwatch.GetTimestamp();
                scenes[variant].Update(new Vector2(128, 0), mesh); backend.Finish();
                if (sample >= 0) times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                mesh.Dispose(); Assert.IsTrue(owner.IsEmpty);
            }
            void Bytes<T>(GeometryPool<T> A, GeometryPool<T> B) where T : unmanaged
            {
                Assert.AreEqual(A.UsedMemory, B.UsedMemory);
                CollectionAssert.AreEqual(backend.Read(A.Buffer.Id, A.UsedMemory), backend.Read(B.Buffer.Id, B.UsedMemory));
            }
            Bytes(previous.Indices, current.Indices); Bytes(previous.Vertices, current.Vertices);
            Bytes(previous.Normals, current.Normals); Bytes(previous.Colors, current.Colors);
            var ratios = new double[15]; for (var i = 0; i < 15; i++) ratios[i] = times[0][i] / times[1][i];
            Array.Sort(ratios); Array.Sort(times[0]); Array.Sort(times[1]);
            TestContext.Progress.WriteLine($"INDEX_PRODUCTION_UPLOAD_BENCH shape={Shape} vertices={source.Vertices.Count} indices={source.Indices.Count} capacity={capacity} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} exact_gpu_bytes=true");
        }
    }
}
