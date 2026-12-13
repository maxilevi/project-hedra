using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using Hedra.Engine;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Framework;
using Hedra.Game;
using GameWindow = Hedra.Engine.Loader.Hedra;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class WorldDrawCommandsTest
    {
        internal static (WorldBuffer Buffer, List<KeyValuePair<Vector2, ChunkRenderCommand>> Pairs, Dictionary<Vector2, Chunk> Visible) Scene(int Chunks, int Percent)
        {
            var pairs = new List<KeyValuePair<Vector2, ChunkRenderCommand>>();
            var visible = new Dictionary<Vector2, Chunk>();
            for (var i = 0; i < Chunks; i++)
            {
                var key = new Vector2((i % 64) * 128, (i / 64) * 128);
                pairs.Add(new KeyValuePair<Vector2, ChunkRenderCommand>(key, new ChunkRenderCommand
                {
                    DrawCount = 3, VertexCount = 3,
                    Entries = new[] { new MemoryEntry { Offset = i * 3 * sizeof(uint), Length = 3 * sizeof(uint) }, new MemoryEntry(), new MemoryEntry(), new MemoryEntry() }
                }));
                if (i % 100 < Percent) visible.Add(key, null);
            }
            var buffer = (WorldBuffer)FormatterServices.GetUninitializedObject(typeof(WorldBuffer));
            Set(buffer, "_lock", new object()); Set(buffer, "_chunkPairs", pairs);
            Set(buffer, "_chunkDict", pairs.ToDictionary(p => p.Key, p => p.Value));
            Set(buffer, "_counts", new uint[Chunks]); Set(buffer, "_offset", new IntPtr[Chunks]);
            var scratch = typeof(WorldBuffer).GetField("_visibleCommands", BindingFlags.Instance | BindingFlags.NonPublic);
            if (scratch != null) scratch.SetValue(buffer, Array.CreateInstance(scratch.FieldType.GetElementType(), 0));
            return (buffer, pairs, visible);
        }
        private static void Set(object Target, string Field, object Value) => Target.GetType().GetField(Field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Target, Value);
        private static (uint, IntPtr)[] Active(uint[] Counts, IntPtr[] Offsets, int Length) => Enumerable.Range(0, Length)
            .Where(i => Counts[i] != 0).Select(i => (Counts[i], Offsets[i])).ToArray();
        private static void AssertCommands(WorldBuffer Buffer, List<KeyValuePair<Vector2, ChunkRenderCommand>> Pairs, Dictionary<Vector2, Chunk> Visible)
        {
            var counts = new uint[Pairs.Count]; var offsets = new IntPtr[Pairs.Count];
            var length = LegacyBuildCounts(Pairs, Visible, counts, offsets);
            var expected = Active(counts, offsets, length);
            var actual = Buffer.BuildCounts(Visible);
            Assert.AreEqual(expected.Length, actual);
            CollectionAssert.AreEqual(expected, Active(Buffer.Counts, Buffer.Offsets, actual));
        }
        private sealed class ColumnComparer : IEqualityComparer<Vector2>
        {
            public bool Equals(Vector2 A, Vector2 B) => (int)(A.X / 256) == (int)(B.X / 256);
            public int GetHashCode(Vector2 Value) => (int)(Value.X / 256);
        }
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(5)]
        [TestCase(50)]
        [TestCase(100)]
        public void PackedPrefixPreservesSortedOrderAndReflectsChangingVisibilityAndCommands(int Percent)
        {
            var (buffer, pairs, visible) = Scene(256, Percent);
            pairs.Reverse();
            for (var i = 0; i < pairs.Count; i++)
            {
                if (i % 11 == 0) pairs[i].Value.DrawCount = 0;
                if (i % 19 == 0) pairs[i].Value.DrawCount = -3;
            }
            visible.Add(new Vector2(-1000, -1000), null);
            AssertCommands(buffer, pairs, visible);
            visible.Clear(); visible.Add(pairs[19].Key, null);
            AssertCommands(buffer, pairs, visible);
            pairs[19].Value.DrawCount = 21; pairs[19].Value.Entries[0].Offset = 456;
            AssertCommands(buffer, pairs, visible);
            visible.Clear(); Assert.AreEqual(0, buffer.BuildCounts(visible));
            var smallCounts = Array.Empty<uint>(); var smallOffsets = Array.Empty<IntPtr>();
            Assert.AreEqual(0, buffer.BuildCounts(visible, ref smallOffsets, ref smallCounts));
            visible.Add(pairs[19].Key, null);
            smallCounts = new uint[1]; smallOffsets = new IntPtr[1];
            Assert.AreEqual(1, buffer.BuildCounts(visible, ref smallOffsets, ref smallCounts));
            Assert.AreEqual(21u, smallCounts[0]); Assert.AreEqual((IntPtr)456, smallOffsets[0]);
        }
        [Test]
        public void CustomVisibleKeyComparerUsesOriginalMembershipSemantics()
        {
            var (buffer, pairs, _) = Scene(256, 0);
            var visible = new Dictionary<Vector2, Chunk>(new ColumnComparer()) { [new Vector2(128, 9999)] = null };
            AssertCommands(buffer, pairs, visible);
            Assert.Greater(buffer.BuildCounts(visible), 1);
        }
        private static void AttachMaps(WorldBuffer Buffer, List<KeyValuePair<Vector2, ChunkRenderCommand>> Pairs)
        {
            GeometryPool<T> Pool<T>(int Entry) where T : unmanaged
            {
                var pool = (GeometryPool<T>)FormatterServices.GetUninitializedObject(typeof(GeometryPool<T>));
                Set(pool, "<ObjectMap>k__BackingField", Pairs.Select(p => p.Value.Entries[Entry]).ToList());
                return pool;
            }
            Set(Buffer, "<Indices>k__BackingField", Pool<uint>(0));
            Set(Buffer, "<Vertices>k__BackingField", Pool<Vector3>(1));
            Set(Buffer, "<Normals>k__BackingField", Pool<Vector3>(2));
            Set(Buffer, "<Colors>k__BackingField", Pool<Vector4>(3));
        }
        [Test]
        public void RemovalAndDiscardCannotDrawStaleCommandsEvenWhenVisibilityRetainsTheirKeys()
        {
            var (buffer, pairs, visible) = Scene(256, 0);
            var nan = new Vector2(float.NaN, 0);
            pairs[0] = new KeyValuePair<Vector2, ChunkRenderCommand>(nan, pairs[0].Value);
            Set(buffer, "_chunkDict", pairs.ToDictionary(p => p.Key, p => p.Value));
            AttachMaps(buffer, pairs);
            visible.Add(nan, null); visible.Add(pairs[30].Key, null);
            AssertCommands(buffer, pairs, visible);
            Assert.IsTrue(buffer.Remove(nan));
            Assert.AreEqual(1, buffer.BuildCounts(visible)); Assert.IsFalse(buffer.Has(nan));
            AssertCommands(buffer, pairs, visible);
            buffer.Discard();
            Assert.AreEqual(0, buffer.BuildCounts(visible));
            Assert.IsEmpty(buffer.Indices.ObjectMap); Assert.IsEmpty(buffer.Vertices.ObjectMap);
            Assert.IsEmpty(buffer.Normals.ObjectMap); Assert.IsEmpty(buffer.Colors.ObjectMap);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void SparseScratchDoesNotRetainRemovedCommandsAfterSuccessOrFailure(bool Fail)
        {
            var (buffer, weak) = QueryRemove(Fail);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Assert.IsFalse(weak.IsAlive); GC.KeepAlive(buffer);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (WorldBuffer, WeakReference) QueryRemove(bool Fail)
        {
            var (buffer, pairs, visible) = Scene(256, 0); AttachMaps(buffer, pairs);
            var key = pairs[3].Key; var weak = new WeakReference(pairs[3].Value); visible.Add(key, null);
            if (Fail)
            {
                var counts = Array.Empty<uint>(); var offsets = Array.Empty<IntPtr>();
                Assert.Throws<IndexOutOfRangeException>(() => buffer.BuildCounts(visible, ref offsets, ref counts));
            }
            else Assert.AreEqual(1, buffer.BuildCounts(visible));
            buffer.Remove(key); Assert.AreEqual(0, buffer.BuildCounts(visible));
            return (buffer, weak);
        }
        [Test]
        public void UploadReplacementRemovalAndForceDiscardRefreshTheSparseIndexAndBalancerPrefix()
        {
            var previous = Renderer.Provider; var testing = GameSettings.TestingMode;
            var shader = Renderer.ShaderBound; var vao = Renderer.VAOBound;
            var thread = GameWindow.RenderingThreadId;
            var drawMethod = CompatibilityManager.MultiDrawElementsMethod;
            WorldBuffer buffer = null;
            try
            {
                Renderer.Provider = new DummyGLProvider(); GameSettings.TestingMode = true; VBOCache.Clear();
                Renderer.BindShader(1);
                typeof(GameWindow).GetProperty(nameof(GameWindow.RenderingThreadId)).SetValue(null, Environment.CurrentManagedThreadId);
                buffer = new WorldBuffer(PoolSize.VeryTiny) { Comparer = Comparer<KeyValuePair<Vector2, ChunkRenderCommand>>.Create((a, b) => b.Key.X.CompareTo(a.Key.X)) };
                using var allocator = new HeapAllocator(Allocator.Megabyte);
                NativeVertexData Mesh(int Triangles) => new NativeVertexData(allocator,
                    Enumerable.Range(0, Triangles * 3).Select(i => (uint)(i % 3)).ToArray(),
                    new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }, Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(),
                    Enumerable.Repeat(Vector4.One, 3).ToArray(), Array.Empty<float>());
                for (var i = 0; i < 64; i++) Assert.IsTrue(buffer.Update(new Vector2(i * 128, 0), Mesh(1)));
                var visible = new Dictionary<Vector2, Chunk> { [Vector2.Zero] = null };
                Assert.AreEqual(1, buffer.BuildCounts(visible)); Assert.AreEqual(3u, buffer.Counts[0]);
                Assert.IsTrue(buffer.Update(Vector2.Zero, Mesh(2)));
                Assert.AreEqual(1, buffer.BuildCounts(visible)); Assert.AreEqual(6u, buffer.Counts[0]);
                var last = new Vector2(63 * 128, 0); visible.Add(last, null);
                Assert.AreEqual(2, buffer.BuildCounts(visible));
                CollectionAssert.AreEqual(new[] { 3u, 6u }, buffer.Counts.Take(2));
                buffer.Comparer = Comparer<KeyValuePair<Vector2, ChunkRenderCommand>>.Create((a, b) => a.Key.X.CompareTo(b.Key.X));
                Assert.IsTrue(buffer.Update(Vector2.Zero, Mesh(2)));
                Assert.AreEqual(2, buffer.BuildCounts(visible));
                CollectionAssert.AreEqual(new[] { 6u, 3u }, buffer.Counts.Take(2));
                visible.Remove(last);
                var slots = new List<int>();
                Action<Hedra.Engine.Windowing.PrimitiveType, uint[], Hedra.Engine.Windowing.DrawElementsType, IntPtr[], int> record = (type, counts, elements, offsets, length) => slots.Add(length);
                typeof(CompatibilityManager).GetProperty(nameof(CompatibilityManager.MultiDrawElementsMethod)).SetValue(null, record);
                var balancer = new BufferBalancer(buffer); balancer.Draw(visible);
                var shadowOffsets = new IntPtr[64]; var shadowCounts = new uint[64];
                balancer.DrawShadows(visible, ref shadowOffsets, ref shadowCounts);
                CollectionAssert.AreEqual(new[] { 1, 1 }, slots);
                Assert.AreEqual(6u, shadowCounts[0]);
                Assert.IsTrue(buffer.Update(Vector2.Zero, new NativeVertexData(allocator)));
                Assert.AreEqual(0, buffer.BuildCounts(visible));
                Assert.IsTrue(buffer.Update(Vector2.Zero, Mesh(1)));
                Assert.AreEqual(1, buffer.BuildCounts(visible));
                buffer.ForceDiscard(); Assert.AreEqual(0, buffer.BuildCounts(visible));
                Assert.IsTrue(buffer.Update(Vector2.Zero, Mesh(2)));
                Assert.AreEqual(1, buffer.BuildCounts(visible)); Assert.AreEqual(6u, buffer.Counts[0]);
            }
            finally
            {
                if (buffer != null) { buffer.Data.Dispose(); buffer.Indices.Dispose(); buffer.Vertices.Dispose(); buffer.Normals.Dispose(); buffer.Colors.Dispose(); }
                VBOCache.Clear();
                Renderer.BindShader(shader); Renderer.BindVAO(vao);
                typeof(CompatibilityManager).GetProperty(nameof(CompatibilityManager.MultiDrawElementsMethod)).SetValue(null, drawMethod);
                typeof(GameWindow).GetProperty(nameof(GameWindow.RenderingThreadId)).SetValue(null, thread);
                GameSettings.TestingMode = testing; Renderer.Provider = previous;
            }
        }
        internal static int LegacyBuildCounts(List<KeyValuePair<Vector2, ChunkRenderCommand>> Pairs, Dictionary<Vector2, Chunk> ToDraw, uint[] Counts, IntPtr[] Offsets)
        {
            if (Pairs == null) return 0;
            lock (Pairs)
            {
            var index = 0;
            foreach (var pair in Pairs)
            {
                var count = 0; var offset = 0;
                if (ToDraw.ContainsKey(pair.Key)) { count = pair.Value.DrawCount; offset = pair.Value.Entries[0].Offset; }
                Counts[index] = (uint)count; Offsets[index] = (IntPtr)offset;
                index++;
            }
            return Pairs.Count;
            }
        }
        [TestCase(512, 0)]
        [TestCase(512, 5)]
        [TestCase(2048, 0)]
        [TestCase(2048, 5)]
        [TestCase(2048, 50)]
        [TestCase(2048, 100)]
        public void MeasureCommandBuilding(int Chunks, int Percent)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_DRAW_COMMAND_BENCHMARK") != "1") Assert.Ignore("Opt-in draw-command CPU benchmark");
            var (buffer, pairs, visible) = Scene(Chunks, Percent);
            var oldCounts = new uint[Chunks]; var oldOffsets = new IntPtr[Chunks];
            var elapsed = new[] { new double[15], new double[15] }; var allocated = new[] { new long[15], new long[15] };
            var calls = new int[2]; const int frames = 256, batches = 9;
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1; calls[variant] = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var batch = 0; batch < batches; batch++) calls[variant] += variant == 0
                    ? LegacyBuildCounts(pairs, visible, oldCounts, oldOffsets) : buffer.BuildCounts(visible);
                if (sample < 0) continue;
                elapsed[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocated[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            var oldLength = LegacyBuildCounts(pairs, visible, oldCounts, oldOffsets); var newLength = buffer.BuildCounts(visible);
            var expected = Enumerable.Range(0, oldLength).Where(i => oldCounts[i] != 0).Select(i => (oldCounts[i], oldOffsets[i])).ToArray();
            var actual = Enumerable.Range(0, newLength).Where(i => buffer.Counts[i] != 0).Select(i => (buffer.Counts[i], buffer.Offsets[i])).ToArray();
            CollectionAssert.AreEqual(expected, actual);
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(elapsed[variant]);
                TestContext.Progress.WriteLine($"DRAW_COMMAND_BENCH chunks={Chunks} visible_percent={Percent} batches={batches} legacy={variant == 0} median_frame_ms={elapsed[variant][7]:F6} allocated_per_frame={allocated[variant].Average():F0} command_slots={calls[variant] / frames / batches}");
            }
        }
    }
}
