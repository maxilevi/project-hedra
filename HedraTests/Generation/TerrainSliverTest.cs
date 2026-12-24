using System.Numerics;
using Hedra.Engine.Core;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Generation
{
    [TestFixture]
    public class TerrainSliverTest
    {
        [Test]
        public void SliversTakeTheNormalOfTheirSurroundings()
        {
            using var allocator = new HeapAllocator(Allocator.Megabyte);
            var data = new NativeVertexData(allocator);
            var a = new Vector3(0, 0, 0);
            var b = new Vector3(0, 0, 8);
            /* A hair wide step between two halves of flat ground. */
            var step = new Vector3(0, .1f, 4);
            Add(data, a, b, new Vector3(8, 0, 4));
            Add(data, b, a, new Vector3(-8, 0, 4));
            Add(data, a, b, step);
            /* A real wall keeps its own normal. */
            Add(data, a, b, new Vector3(0, 6, 4));
            Assert.Less(data.Normals[6].Y, .1f, "The step must start with a normal that points sideways");

            ChunkTerrainMeshBuilder.BlendSlivers(data);

            for (var i = 0; i < 6; i++) Assert.AreEqual(1f, data.Normals[i].Y, .001f);
            for (var i = 6; i < 9; i++) Assert.Greater(data.Normals[i].Y, .7f);
            for (var i = 9; i < 12; i++) Assert.AreEqual(0f, data.Normals[i].Y, .001f);
            data.Dispose();
        }

        private static void Add(NativeVertexData Data, Vector3 A, Vector3 B, Vector3 C)
        {
            var normal = Vector3.Normalize(Vector3.Cross(B - A, C - A));
            foreach (var vertex in new[] { A, B, C })
            {
                Data.Indices.Add((uint)Data.Vertices.Count);
                Data.Vertices.Add(vertex);
                Data.Normals.Add(normal);
                Data.Colors.Add(Vector4.One);
            }
        }
    }
}
