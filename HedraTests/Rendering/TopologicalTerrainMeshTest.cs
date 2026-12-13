using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra;
using Hedra.Engine.Game;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class TopologicalTerrainMeshTest
    {
        [Test]
        public void ZeroDensityCornersShareTheirFirstVertexAcrossEdgesAndBatches()
        {
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var reference = new NativeVertexData(allocator);
            var actual = new NativeVertexData(allocator);
            using var buffer = new MarchingCubes.IndexedCellBuffer(1, 8, UseTopology: true, BatchEmission: true);
            var triangles = MarchingCubes.NewTriangleBuffer();
            var vertices = MarchingCubes.NewVertexBuffer();
            var corners = new[] { (0,0,0), (1,0,0), (1,0,1), (0,0,1), (0,1,0), (1,1,0), (1,1,1), (0,1,1) };
            var cell = new GridCell { P = new Vector3[8], Density = new float[8] };
            var water = false;
            var river = false;
            for (var x = 0; x < 8; x++)
            for (var y = 1; y <= 8; y++)
            for (var z = 0; z < 8; z++)
            {
                for (var i = 0; i < corners.Length; i++)
                {
                    var (dx, dy, dz) = corners[i];
                    var px = x + dx; var py = y + dy; var pz = z + dz;
                    cell.P[i] = new Vector3(px, py, pz) * 4;
                    cell.Density[i] = ((px * 73856093) ^ (py * 19349663) ^ (pz * 83492791)) % 7 - 3;
                }
                var color = new Vector4(x * .1f, y * .1f, z * .1f, 1);
                MarchingCubes.Polygonise(ref cell, ref vertices, ref triangles, out var count);
                MarchingCubes.Build(ref reference, ref color, ref triangles, ref count, ref water, ref river);
                buffer.PrepareCell(x, y, z);
                MarchingCubes.PolygoniseIndexedForRendering(ref cell, vertices, actual, color, false, false, null, buffer);
            }
            buffer.Flush(actual);
            Assert.Greater(actual.Vertices.Count, 256, "Exercise several native emission batches");
            AssertPhysicalSurface(reference, actual);
            reference.Dispose(); actual.Dispose();
        }

        [TestCase("flat")]
        [TestCase("hills")]
        [TestCase("caves")]
        [TestCase("materials")]
        [TestCase("grass_palette")]
        [TestCase("tall_caves")]
        public void PhysicalEdgeWeldingPreservesTrianglesFirstColorsAndRandomDraws(string Shape)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                Utils.Rng = new Random(43);
                var reference = terrain.RawMesh(allocator, lod, true);
                var nextRandom = Utils.Rng.Next();
                Utils.Rng = new Random(43);
                var actual = terrain.RawTopologicalMesh(allocator, lod, true);
                Assert.AreEqual(nextRandom, Utils.Rng.Next());
                Assert.AreEqual(reference.Failed, actual.Failed);
                AssertPhysicalSurface(reference.StaticData, actual.StaticData);
                if (Shape == "hills" || Shape == "flat")
                {
                    AssertNoInternalBoundaryEdges(actual.StaticData);
                    // Check the unsimplified field surface here. Final LOD
                    // reduction retains the existing native algorithm/error policy,
                    // verified separately on these inputs against the saved DLL.
                }
                reference.Dispose(); actual.Dispose();
            }
        }

        [TestCase("water")]
        [TestCase("water_caves")]
        [TestCase("high_water")]
        [TestCase("water_missing")]
        public void PhysicalEdgeWeldingPreservesWaterAndCollisionMeshes(string Shape)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var builder = terrain.TopologicalBuilder();
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                Utils.Rng = new Random(43);
                Hedra.Engine.Generation.ChunkSystem.ChunkTerrainMeshBuilder.ClearMapping(Vector3.Zero);
                var reference = terrain.LegacyOptimizedBuilder().CreateTerrainMesh(allocator, lod, terrain.Cache);
                Utils.Rng = new Random(43);
                Hedra.Engine.Generation.ChunkSystem.ChunkTerrainMeshBuilder.ClearMapping(Vector3.Zero);
                var actual = builder.CreateTerrainMesh(allocator, lod, terrain.Cache);
                Assert.AreEqual(reference.Failed, actual.Failed);
                CollectionAssert.AreEqual(reference.WaterData.Vertices, actual.WaterData.Vertices);
                CollectionAssert.AreEqual(reference.WaterData.Indices, actual.WaterData.Indices);
                CollectionAssert.AreEqual(reference.WaterData.Normals, actual.WaterData.Normals);
                CollectionAssert.AreEqual(reference.WaterData.Colors, actual.WaterData.Colors);
                reference.Dispose(); actual.Dispose();
            }
            var expectedCollision = terrain.Builder.CreateTerrainCollisionMesh(terrain.Cache, allocator);
            var collision = builder.CreateTerrainCollisionMesh(terrain.Cache, allocator);
            CollectionAssert.AreEqual(expectedCollision.Vertices, collision.Vertices);
            CollectionAssert.AreEqual(expectedCollision.Indices, collision.Indices);
            CollectionAssert.AreEqual(expectedCollision.Normals, collision.Normals);
            expectedCollision.Dispose(); collision.Dispose();
        }

        private static void AssertPhysicalSurface(NativeVertexData Reference, NativeVertexData Actual)
        {
            Assert.AreEqual(Reference.Indices.Count, Actual.Indices.Count, "Welding must not omit or insert faces");
            Assert.LessOrEqual(Actual.Vertices.Count, Reference.Vertices.Count);
            var unique = new HashSet<Vector3>(Actual.Vertices);
            Assert.AreEqual(Actual.Vertices.Count, unique.Count, "Every emitted position must be unique");
            var first = new bool[Actual.Vertices.Count];
            for (var i = 0; i < Reference.Indices.Count; i++)
            {
                var expectedId = Reference.Indices[i];
                var actualId = Actual.Indices[i];
                var expected = Reference.Vertices[(int)expectedId];
                var actual = Actual.Vertices[(int)actualId];
                Assert.LessOrEqual(Vector3.Distance(expected, actual), .00002f, "Only interpolation roundoff may change");
                if (first[actualId]) continue;
                first[actualId] = true;
                Assert.AreEqual(expected, actual, "Keep the first referenced position for each physical edge");
                Assert.AreEqual(Reference.Colors[(int)expectedId], Actual.Colors[(int)actualId]);
            }
        }

        [TestCase("water")]
        [TestCase("water_caves")]
        public void RepeatedWaterBuildsReleaseAllNativeBuffers(string Shape)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte);
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                var output = terrain.TopologicalBuilder().CreateTerrainMesh(allocator, lod, terrain.Cache);
                output.Dispose();
                Assert.IsTrue(allocator.IsEmpty, $"Temporary native buffer retained after LOD {lod}: {allocator.UsedMemory} bytes");
            }
        }

        private static void AssertNoInternalBoundaryEdges(NativeVertexData Mesh, string Context = "raw")
        {
            var edges = new Dictionary<(uint, uint), int>();
            for (var i = 0; i < Mesh.Indices.Count; i += 3)
            {
                var p = Mesh.Indices[i];
                var q = Mesh.Indices[i + 1];
                var r = Mesh.Indices[i + 2];
                if (p == q || q == r || r == p) continue;
                for (var j = 0; j < 3; j++)
                {
                    var a = Mesh.Indices[i + j];
                    var b = Mesh.Indices[i + (j + 1) % 3];
                    if (a == b) continue;
                    var key = a < b ? (a, b) : (b, a);
                    edges.TryGetValue(key, out var count);
                    edges[key] = count + 1;
                }
            }
            foreach (var edge in edges)
            {
                Assert.LessOrEqual(edge.Value, 2, $"{Context}: edge {Mesh.Vertices[(int)edge.Key.Item1]} -> {Mesh.Vertices[(int)edge.Key.Item2]} has {edge.Value} adjacent faces");
                if (edge.Value != 1) continue;
                var a = Mesh.Vertices[(int)edge.Key.Item1];
                var b = Mesh.Vertices[(int)edge.Key.Item2];
                Assert.IsTrue((a.X == b.X && (a.X == 0 || a.X == 128)) ||
                              (a.Z == b.Z && (a.Z == 0 || a.Z == 128)), "A continuous height surface must not have interior cracks");
            }
        }
    }
}
