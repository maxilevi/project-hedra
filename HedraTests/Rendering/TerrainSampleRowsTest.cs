using System;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Hedra;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class TerrainSampleRowsTest
    {
        [TestCase("flat")] [TestCase("hills")] [TestCase("caves")]
        [TestCase("water")] [TestCase("water_caves")] [TestCase("water_missing")]
        [TestCase("tall_caves")] [TestCase("high_water")]
        [TestCase("materials")] [TestCase("grass_palette")]
        public void MeshStreamsAndRandomDrawsMatchPerSampleLookup(string Shape)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 256, Allocator.Megabyte * 8);
            var reference = (ChunkTerrainMeshBuilder)Activator.CreateInstance(typeof(ChunkTerrainMeshBuilder),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { terrain.Parent, true, true, true, false }, null);
            reference.Sparsity = terrain.Builder.Sparsity;
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                Utils.Rng = new Random(43);
                ChunkTerrainMeshBuilder.ClearMapping(Vector3.Zero);
                var expected = reference.CreateTerrainMesh(arena, lod, terrain.Cache);
                var nextRandom = Utils.Rng.Next();
                Utils.Rng = new Random(43);
                ChunkTerrainMeshBuilder.ClearMapping(Vector3.Zero);
                var actual = terrain.Builder.CreateTerrainMesh(arena, lod, terrain.Cache);
                Assert.AreEqual(nextRandom, Utils.Rng.Next());
                Assert.AreEqual(expected.Failed, actual.Failed);
                AssertMesh(expected.StaticData, actual.StaticData);
                AssertMesh(expected.WaterData, actual.WaterData);
                AssertMesh(expected.InstanceData, actual.InstanceData);
                expected.Dispose(); actual.Dispose();
                Assert.IsTrue(arena.IsEmpty);
            }
        }

        private static void AssertMesh(NativeVertexData Expected, NativeVertexData Actual)
        {
            AssertStream(Expected.Vertices, Actual.Vertices);
            AssertStream(Expected.Indices, Actual.Indices);
            AssertStream(Expected.Normals, Actual.Normals);
            AssertStream(Expected.Colors, Actual.Colors);
            AssertStream(Expected.Extradata, Actual.Extradata);
        }

        private static void AssertStream<T>(NativeList<T> Expected, NativeList<T> Actual) where T : unmanaged
        {
            Assert.AreEqual(Expected.Count, Actual.Count);
            Assert.IsTrue(new ReadOnlySpan<byte>((void*)Expected.Pointer, Expected.Count * sizeof(T))
                .SequenceEqual(new ReadOnlySpan<byte>((void*)Actual.Pointer, Actual.Count * sizeof(T))), typeof(T).Name);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        public void PackedSamplesMasksAndTopBoundaryMatchPerSampleLookup(int NeighborState)
        {
            using var terrain = new HeadlessTerrainFixture("flat");
            var salt = 0;
            foreach (var chunk in World.Provider.SearcheableChunks.Values)
            {
                var blocks = (Block[])typeof(Chunk).GetField("_blocks", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(chunk);
                for (var i = 0; i < blocks.Length; i++) blocks[i]._bits = (ushort)((i * 40503 + salt) ^ (i >> 16));
                salt += 117;
            }
            if (NeighborState == 1) World.Provider.SearcheableChunks.Remove(new Vector2(0, Chunk.Width));
            if (NeighborState == 2 || NeighborState == 3)
            {
                var chunk = NeighborState == 2 ? terrain.Parent : World.GetChunkByOffset(Chunk.Width, Chunk.Width);
                HeadlessTerrainFixture.Set(typeof(BiomeGenerator), chunk.Landscape, "<BlocksSetted>k__BackingField", false);
            }
            using var expected = (ChunkTerrainMeshBuilderHelper)typeof(ChunkTerrainMeshBuilderHelper).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(Chunk), typeof(int), typeof(SampledBlock*), typeof(bool) }, null)
                .Invoke(new object[] { terrain.Parent, 1, System.Reflection.Pointer.Box(null, typeof(SampledBlock*)), false });
            using var actual = new ChunkTerrainMeshBuilderHelper(terrain.Parent, 1, null);
            var sampleCount = 33 * Chunk.BoundsY * 33;
            var expectedSamples = new SampledBlock[sampleCount]; var actualSamples = new SampledBlock[sampleCount];
            fixed (SampledBlock* e = expectedSamples, a = actualSamples)
            {
                expected.CacheCellSamples(e, 0, Chunk.BoundsY - 2, 1, 1);
                actual.CacheCellSamples(a, 0, Chunk.BoundsY - 2, 1, 1);
                for (var i = 0; i < sampleCount; i++)
                    if (e[i].Type != a[i].Type || BitConverter.SingleToInt32Bits(e[i].Density) != BitConverter.SingleToInt32Bits(a[i].Density))
                        Assert.Fail($"Sample {i} differs (including density sign bits)");
                foreach (var field in new[] { "_cellSignRows", "_grassRows", "_otherColorRows" })
                    AssertPrefix<ulong>(expected, actual, field, 33 * Chunk.BoundsY);
                expected.CacheWaterSamples(0, Chunk.BoundsY - 2);
                actual.CacheWaterSamples(0, Chunk.BoundsY - 2);
                AssertPrefix<BlockType>(expected, actual, "_waterTypes", sampleCount);
                AssertPrefix<ulong>(expected, actual, "_waterSignRows", 33 * Chunk.BoundsY);
                for (var x = 0; x < 32; x++)
                for (var y = 0; y < Chunk.BoundsY - 1; y++)
                {
                    Assert.AreEqual(expected.GetSurfaceMask(x, y, 1, 1), actual.GetSurfaceMask(x, y, 1, 1));
                    Assert.AreEqual(expected.GetWaterSurfaceMask(x, y), actual.GetWaterSurfaceMask(x, y));
                }
            }
        }

        private static void AssertPrefix<T>(object Expected, object Actual, string Field, int Count) where T : unmanaged
        {
            var field = typeof(ChunkTerrainMeshBuilderHelper).GetField(Field, BindingFlags.Instance | BindingFlags.NonPublic);
            var e = (T[])field.GetValue(Expected); var a = (T[])field.GetValue(Actual);
            Assert.IsTrue(MemoryMarshal.AsBytes(e.AsSpan(0, Count)).SequenceEqual(MemoryMarshal.AsBytes(a.AsSpan(0, Count))), Field);
        }
    }
}
