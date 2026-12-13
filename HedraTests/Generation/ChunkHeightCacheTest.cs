using System;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using HedraTests.Rendering;
using NUnit.Framework;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class ChunkHeightCacheTest
    {
        private static readonly FieldInfo Cache = typeof(Chunk).GetField("_heightCache", BindingFlags.Instance | BindingFlags.NonPublic);
        private sealed class Fixture
        {
            public readonly Chunk Parent = (Chunk)FormatterServices.GetUninitializedObject(typeof(Chunk));
            public readonly ChunkSparsity Bounds = (ChunkSparsity)Activator.CreateInstance(typeof(ChunkSparsity), true);
            public readonly Action<Block[], bool> Fill;
            public Fixture()
            {
                HeadlessTerrainFixture.Set(typeof(Chunk), Parent, "_terrainBuilder", new ChunkTerrainMeshBuilder(Parent) { Sparsity = Bounds });
                Fill = (Action<Block[], bool>)typeof(Chunk).GetMethod("FillHeightCache", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(Block[]), typeof(bool) }, null).CreateDelegate(typeof(Action<Block[], bool>), Parent);
            }
            public byte[] Published => (byte[])Cache.GetValue(Parent);
        }

        private static Block[] Input(string Shape)
        {
            var blocks = new Block[Chunk.BoundsX * Chunk.BoundsY * Chunk.BoundsZ];
            for (var x = 0; x < Chunk.BoundsX; x++)
            for (var y = 0; y < Chunk.BoundsY; y++)
            for (var z = 0; z < Chunk.BoundsZ; z++)
            {
                var index = x * Chunk.BoundsY * Chunk.BoundsZ + y * Chunk.BoundsZ + z;
                var height = Shape == "flat" ? 103 : (x * 13 + z * 19) & 255;
                var type = Shape == "air" ? BlockType.Air : Shape == "water" ? BlockType.Water : Shape == "none" ? BlockType.None
                    : y < height ? BlockType.Grass : ((x + y + z) & 1) == 0 ? BlockType.Air : BlockType.Water;
                if (Shape == "sparse") type = x == 31 && z == 31 && y == 1 ? BlockType.Stone : BlockType.Air;
                blocks[index] = new Block(type, ((index & 1) == 0 ? 1 : -1) * (index % 2048) * .01f);
                if (Shape == "packed") blocks[index]._bits = (ushort)((index * 40503 + 117) ^ (index >> 16));
            }
            return blocks;
        }

        [TestCase("air")] [TestCase("water")] [TestCase("none")]
        [TestCase("flat")] [TestCase("slopes")] [TestCase("packed")] [TestCase("sparse")]
        public void MatchesColumnScanAcrossSampleBands(string Shape)
        {
            var fixture = new Fixture(); var blocks = Input(Shape);
            foreach (var band in new[] { (0, 255), (-1, 255), (64, 128), (254, 255), (0, 0), (255, 255), (100, 20) })
            {
                fixture.Bounds.MinimumHeight = band.Item1; fixture.Bounds.MaximumHeight = band.Item2;
                fixture.Fill(blocks, false); var expected = fixture.Published;
                fixture.Fill(blocks, true); var actual = fixture.Published;
                CollectionAssert.AreEqual(expected, actual, $"{Shape} range {band}");
                Assert.AreNotSame(expected, actual);
                for (var x = 0; x < 32; x++)
                for (var z = 0; z < 32; z++) Assert.AreEqual(actual[x * 32 + z], fixture.Parent.GetHighestY(x, z));
            }
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)]
        public void RetainsFallbackExceptionsAndPublication(int Case)
        {
            var fixture = new Fixture(); var blocks = Input("slopes");
            fixture.Bounds.MinimumHeight = 0; fixture.Bounds.MaximumHeight = 255;
            if (Case == 0 || Case == 4) blocks = null;
            if (Case == 1 || Case == 5) blocks = new Block[3];
            if (Case == 2) fixture.Bounds.MaximumHeight = 256;
            if (Case == 3) { fixture.Bounds.MinimumHeight = -2; fixture.Bounds.MaximumHeight = -1; }
            if (Case == 4) fixture.Bounds.MaximumHeight = 0;
            if (Case == 5) fixture.Bounds.MinimumHeight = 256;
            var sentinel = new byte[1024]; Array.Fill(sentinel, (byte)219);
            Cache.SetValue(fixture.Parent, sentinel);
            Exception expectedError = null, actualError = null;
            try { fixture.Fill(blocks, false); } catch (Exception error) { expectedError = error; }
            var expected = fixture.Published;
            Cache.SetValue(fixture.Parent, sentinel);
            try { fixture.Fill(blocks, true); } catch (Exception error) { actualError = error; }
            Assert.AreEqual(expectedError?.GetType(), actualError?.GetType());
            CollectionAssert.AreEqual(expected, fixture.Published);
            if (expectedError != null) Assert.AreSame(sentinel, fixture.Published);
        }

        [Test]
        public void EveryMaterialRetainsTheAirAndWaterExclusionRule()
        {
            var fixture = new Fixture(); fixture.Bounds.MaximumHeight = 255;
            var blocks = Input("air");
            for (var type = 0; type < 16; type++)
            {
                for (var z = 0; z < 32; z++)
                    blocks[type * 256 * 32 + (200 + z) * 32 + z] = new Block((BlockType)type, -1);
            }
            fixture.Fill(blocks, true);
            for (var type = 0; type < 16; type++)
            for (var z = 0; z < 32; z++)
                Assert.AreEqual((BlockType)type == BlockType.Air || (BlockType)type == BlockType.Water ? 0 : 200 + z,
                    fixture.Parent.GetHighestY(type, z));
        }

        [Test]
        public void RebuildPublishesANewArrayWithoutChangingThePreviousSnapshot()
        {
            var fixture = new Fixture(); fixture.Bounds.MaximumHeight = 255;
            fixture.Fill(Input("none"), true); var previous = fixture.Published;
            fixture.Fill(Input("air"), true);
            Assert.AreNotSame(previous, fixture.Published);
            Assert.That(previous, Is.All.EqualTo((byte)255));
            Assert.That(fixture.Published, Is.All.EqualTo((byte)0));
        }
    }
}
