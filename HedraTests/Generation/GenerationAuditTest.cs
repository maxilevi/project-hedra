using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Hedra;
using Hedra.Core;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.StructureSystem;
using NUnit.Framework;

namespace HedraTests.Generation
{
    /* Regression tests for the generation audit fixes. */
    [TestFixture]
    public class GenerationAuditTest
    {
        private static WorldProvider Provider()
        {
            /* The coordinate helpers read no provider state */
            return (WorldProvider)FormatterServices.GetUninitializedObject(typeof(WorldProvider));
        }

        [TestCase(-0.5f, -128)]
        [TestCase(-0.0001f, -128)]
        [TestCase(-128f, -128)]
        [TestCase(-128.25f, -256)]
        [TestCase(0f, 0)]
        [TestCase(127.99f, 0)]
        [TestCase(128f, 128)]
        public void ChunkSpaceFloorsNegativeCoordinates(float X, int Expected)
        {
            var provider = Provider();
            Assert.AreEqual(new Vector2(Expected, Expected), provider.ToChunkSpace(new Vector3(X, 0, X)));
        }

        [TestCase(-0.5f, 31)]
        [TestCase(-4.5f, 30)]
        [TestCase(-127.9f, 0)]
        [TestCase(0.5f, 0)]
        [TestCase(127.9f, 31)]
        public void BlockSpaceIsLocalToTheFlooredChunk(float X, int Expected)
        {
            var block = Provider().ToBlockSpace(new Vector3(X, 8, X));
            Assert.AreEqual(Expected, (int)block.X);
            Assert.AreEqual(Expected, (int)block.Z);
        }

        [Test]
        public void DensityCanChangeSign()
        {
            var block = new Block(BlockType.Stone, 1.5f);
            Assert.Greater(block.Density, 0);
            block.Density = -1.5f;
            Assert.Less(block.Density, 0);
            Assert.AreEqual(BlockType.Stone, block.Type);
            block.Density = 0.75f;
            Assert.AreEqual(0.75f, block.Density, 0.011f);
            Assert.AreEqual(BlockType.Stone, block.Type);
        }

        [Test]
        public void CoordinateSeedsDependOnWorldSeedAndAreNotMirrored()
        {
            var position = new Vector2(1280, 3840);
            Assert.AreNotEqual(Unique.GenerateSeed(position, 1), Unique.GenerateSeed(position, 2));
            Assert.AreNotEqual(Unique.GenerateSeed(position, 7), Unique.GenerateSeed(new Vector2(-1280, 3840), 7));
            Assert.AreNotEqual(Unique.GenerateSeed(position, 7), Unique.GenerateSeed(new Vector2(1280, -3840), 7));
            Assert.AreNotEqual(Unique.GenerateSeed(position, 7), Unique.GenerateSeed(new Vector2(3840, 1280), 7));
            Assert.AreEqual(Unique.GenerateSeed(position, 7), Unique.GenerateSeed(position, 7));
        }

        [Test]
        public void CoordinateSeedsNeverThrow()
        {
            /* The old implementation threw on Math.Abs(int.MinValue) */
            var values = new[] { int.MinValue, int.MaxValue, 0, -1, 1 << 30, -(1 << 30) };
            foreach (var x in values)
            foreach (var z in values)
            foreach (var seed in values)
                Assert.DoesNotThrow(() => Unique.GenerateSeed(new Vector2(x, z), seed));
        }

        [Test]
        public void SynchronizedRandomKeepsTheSeededSequence()
        {
            var expected = new Random(1234);
            var actual = new SynchronizedRandom(new Random(1234));
            for (var i = 0; i < 64; i++)
            {
                Assert.AreEqual(expected.Next(), actual.Next());
                Assert.AreEqual(expected.Next(10, 20), actual.Next(10, 20));
                Assert.AreEqual(expected.NextDouble(), actual.NextDouble());
            }
        }

        [Test]
        public void SharedRandomSurvivesConcurrentUse()
        {
            var previous = Utils.Rng;
            try
            {
                Utils.Rng = new Random(99);
                Assert.IsInstanceOf<SynchronizedRandom>(Utils.Rng);
                Parallel.For(0, 8, _ =>
                {
                    for (var i = 0; i < 200_000; i++) Utils.Rng.Next();
                });
                /* A corrupted System.Random returns 0 forever */
                var samples = Enumerable.Range(0, 32).Select(_ => Utils.Rng.Next()).Distinct().Count();
                Assert.Greater(samples, 16);
            }
            finally
            {
                Utils.Rng = previous;
            }
        }

        [Test]
        public void TreeSpacingHistoryStartsEmpty()
        {
            /* The shared array started with Vector3.Zero entries, which blocked trees near the origin */
            var history = new TreeGenerator.SpacingHistory();
            Assert.False(history.IsTooClose(Vector3.Zero, 16));
            history.Push(new Vector3(4, 0, 4));
            Assert.True(history.IsTooClose(new Vector3(8, 0, 4), 16));
            Assert.False(history.IsTooClose(new Vector3(64, 0, 4), 16));
        }

        [Test]
        public void OffsetReferencesFollowEveryHolder()
        {
            var checker = new OffsetChecker();
            var a = new Vector2(0, 0);
            var b = new Vector2(Chunk.Width, 0);
            var shared = new Vector2(Chunk.Width, Chunk.Width);

            var first = checker.RegisterRange(a, -2, 2);
            Assert.AreEqual(16, first.Count);
            foreach (var p in first) checker.CompletePosition(p);
            var second = checker.RegisterRange(b, -2, 2);
            Assert.AreEqual(4, second.Count, "Only the column not covered by the first range is new");
            foreach (var p in second) checker.CompletePosition(p);

            Assert.True(checker.IsReferenced(shared));
            checker.DeleteOffset(a, _ => { });
            Assert.True(checker.IsReferenced(shared), "The second holder still references the shared offset");
            checker.DeleteOffset(b, _ => { });
            Assert.False(checker.IsReferenced(shared));
            Assert.AreEqual(16, checker.RegisterRange(a, -2, 2).Count, "Released offsets are sampled again");
        }

        [TestCase("flat")]
        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("tall_caves")]
        [TestCase("water")]
        [TestCase("water_caves")]
        [TestCase("high_water")]
        [TestCase("water_missing")]
        [TestCase("materials")]
        public void SparsityFromColumnExtentsMatchesBlockScan(string Shape)
        {
            using var terrain = new HedraTests.Rendering.HeadlessTerrainFixture(Shape);
            var expected = ChunkSparsity.FromBlockScan(terrain.Parent);
            foreach (var chunk in World.Provider.SearcheableChunks.Values)
            {
                var blocks = (Block[])typeof(Chunk).GetField("_blocks",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(chunk);
                HedraTests.Rendering.HeadlessTerrainFixture.Set(typeof(Chunk), chunk, "_columnExtents",
                    (ChunkColumnExtents?)ChunkColumnExtents.Build(blocks));
            }

            var actual = ChunkSparsity.From(terrain.Parent);
            Assert.AreEqual(expected.IsComplete, actual.IsComplete);
            Assert.AreEqual(expected.MinimumHeight, actual.MinimumHeight);
            Assert.AreEqual(expected.MaximumHeight, actual.MaximumHeight);
        }

        [TestCase("flat")]
        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("tall_caves")]
        [TestCase("water")]
        [TestCase("materials")]
        public void CoarseLodMeshesAreValidAndSmaller(string Shape)
        {
            Hedra.Engine.Game.GameLoader.LoadArchitectureSpecificFilesIfNecessary(Hedra.Engine.Game.GameLoader.AppPath);
            using var terrain = new HedraTests.Rendering.HeadlessTerrainFixture(Shape);
            using var allocator = new Hedra.Framework.ResizableHeapAllocator(
                Hedra.Framework.Allocator.Megabyte * 128, Hedra.Framework.Allocator.Megabyte * 4);
            var full = terrain.Builder.CreateTerrainMesh(allocator, 1, terrain.Cache);
            var fullTriangles = full.StaticData.Indices.Count / 3;
            full.Dispose();
            foreach (var lod in new[] { 4, 8 })
            {
                var output = terrain.Builder.CreateTerrainMesh(allocator, lod, terrain.Cache);
                var data = output.StaticData;
                Assert.False(output.Failed);
                Assert.AreEqual(data.Vertices.Count, data.Colors.Count);
                Assert.AreEqual(data.Vertices.Count, data.Normals.Count);
                Assert.AreEqual(data.Vertices.Count, data.Extradata.Count);
                Assert.AreEqual(0, data.Indices.Count % 3);
                for (var i = 0; i < data.Indices.Count; i++) Assert.Less((int)data.Indices[i], data.Vertices.Count);
                for (var i = 0; i < data.Vertices.Count; i++)
                {
                    var v = data.Vertices[i];
                    Assert.False(float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z));
                    Assert.That(v.X, Is.InRange(-0.01f, Chunk.Width + 0.01f));
                    Assert.That(v.Z, Is.InRange(-0.01f, Chunk.Width + 0.01f));
                }
                if (fullTriangles > 0) Assert.Less(data.Indices.Count / 3, fullTriangles, $"LOD {lod}");
                output.Dispose();
            }
        }

        [Test]
        public void TransientKeysReleaseOnlyTheirOwnReferences()
        {
            var checker = new OffsetChecker();
            var center = new Vector2(0, 0);
            var released = new List<Vector2>();
            foreach (var p in checker.RegisterRange(center, -2, 2)) checker.CompletePosition(p);

            var key = new Vector2(float.MaxValue, 1);
            Assert.IsEmpty(checker.RegisterRange(key, center, -2, 2), "Everything is already registered by the chunk");
            checker.DeleteOffset(key, released.Add);
            Assert.IsEmpty(released);
            Assert.True(checker.IsReferenced(center));

            checker.DeleteOffset(center, released.Add);
            Assert.AreEqual(16, released.Count);
            Assert.False(checker.IsReferenced(center));
        }
    }
}
