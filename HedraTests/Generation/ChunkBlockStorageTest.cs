using System.Linq;
using System.Reflection;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using HedraTests.Rendering;
using NUnit.Framework;

namespace HedraTests.Generation
{
    public class ChunkBlockStorageTest
    {
        /* Tall caves and high water reach the top of the chunk, so nothing can be dropped there. */
        [TestCase("hills", true)]
        [TestCase("tall_caves", false)]
        [TestCase("high_water", false)]
        [TestCase("water_missing", true)]
        public void CompactStorageReadsBackEveryBlock(string Shape, bool Shrinks)
        {
            using var terrain = new HeadlessTerrainFixture(Shape);
            var chunk = terrain.Parent;
            var expected = HeadlessTerrainFixture.GetBlocks(chunk).ToArray();
            var storageType = typeof(Chunk).GetNestedType("BlockStorage", BindingFlags.NonPublic)!;
            var compact = storageType.GetMethod("Compact")!.Invoke(null, new object[] { expected.ToArray() });
            typeof(Chunk).GetField("_storage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(chunk, compact);

            if (Shrinks) Assert.Less(chunk.StoredTop, Chunk.BoundsY);
            else Assert.AreEqual(Chunk.BoundsY, chunk.StoredTop);
            Assert.AreEqual(Chunk.BoundsX * chunk.StoredTop * Chunk.BoundsZ * sizeof(ushort), chunk.MemoryUsed);
            for (var i = 0; i < expected.Length; i++)
                if (chunk[i]._bits != expected[i]._bits)
                    Assert.Fail($"Block {i} reads {chunk[i]._bits} instead of {expected[i]._bits}");
            CollectionAssert.AreEqual(expected.Select(B => B._bits), HeadlessTerrainFixture.GetBlocks(chunk).Select(B => B._bits));
        }
    }
}
