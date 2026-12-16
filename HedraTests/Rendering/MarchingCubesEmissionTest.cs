using System;
using System.Diagnostics;
using System.Numerics;
using Hedra.Engine.Generation;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    public class MarchingCubesEmissionTest
    {
        [Test]
        public void PolygoniseAndBuildMatchesPolygoniseThenBuild()
        {
            var random = new Random(91);
            // A small resizable arena relocates while emitting, as in production.
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 64, 1024);
            var expected = new NativeVertexData(allocator);
            var actual = new NativeVertexData(allocator);
            var cell = NewCell();
            var vertexBuffer = MarchingCubes.NewVertexBuffer();
            var triangleBuffer = MarchingCubes.NewTriangleBuffer();
            var emitted = 0;
            for (var batch = 0; batch < 100; ++batch)
            {
                for (var i = 0; i < 2000; ++i)
                {
                    RandomCell(ref cell, random);
                    var color = new Vector4((float)random.NextDouble(), (float)random.NextDouble(),
                        (float)random.NextDouble(), 1);
                    var isWater = random.Next(4) == 0;
                    var isRiverConstant = random.Next(2) == 0;
                    MarchingCubes.Polygonise(ref cell, ref vertexBuffer, ref triangleBuffer, out var count);
                    MarchingCubes.Build(ref expected, ref color, ref triangleBuffer, ref count, ref isWater,
                        ref isRiverConstant);
                    MarchingCubes.PolygoniseAndBuild(ref cell, actual, color, isWater, isRiverConstant);
                }
                emitted += expected.Vertices.Count;
                AssertSame(expected.Indices, actual.Indices);
                AssertSame(expected.Vertices, actual.Vertices);
                AssertSame(expected.Normals, actual.Normals);
                AssertSame(expected.Colors, actual.Colors);
                foreach (var data in new[] { expected, actual })
                {
                    data.Indices.Clear();
                    data.Vertices.Clear();
                    data.Normals.Clear();
                    data.Colors.Clear();
                }
            }
            Assert.Greater(emitted, 100000);
        }

        [Test]
        public void MeasureEmission()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_MC_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU benchmark");
            var random = new Random(3);
            const int cells = 4096;
            var inputs = new GridCell[cells];
            for (var i = 0; i < cells; ++i)
            {
                inputs[i] = NewCell();
                // Only cells with a surface reach the emitter.
                do RandomCell(ref inputs[i], random); while (!MarchingCubes.Usable(inputs[i]));
            }
            var color = Vector4.One;
            var vertexBuffer = MarchingCubes.NewVertexBuffer();
            var triangleBuffer = MarchingCubes.NewTriangleBuffer();
            using var allocator = new HeapAllocator(Allocator.Megabyte * 256);
            double Run(bool Legacy)
            {
                var best = double.MaxValue;
                for (var pass = 0; pass < 9; ++pass)
                {
                    var data = new NativeVertexData(allocator);
                    var start = Stopwatch.GetTimestamp();
                    var isWater = false;
                    var isRiverConstant = false;
                    for (var i = 0; i < cells; ++i)
                    {
                        if (Legacy)
                        {
                            MarchingCubes.Polygonise(ref inputs[i], ref vertexBuffer, ref triangleBuffer, out var count);
                            MarchingCubes.Build(ref data, ref color, ref triangleBuffer, ref count, ref isWater,
                                ref isRiverConstant);
                        }
                        else MarchingCubes.PolygoniseAndBuild(ref inputs[i], data, color, false, false);
                    }
                    best = Math.Min(best, (Stopwatch.GetTimestamp() - start) * 1e9 / Stopwatch.Frequency / cells);
                    data.Dispose();
                }
                return best;
            }
            Run(true); Run(false);
            var legacy = Run(true);
            var optimized = Run(false);
            TestContext.Progress.WriteLine($"MC_BENCH legacy_ns_per_cell={legacy:F1} optimized_ns_per_cell={optimized:F1} speedup={legacy / optimized:F2}");
        }

        private static GridCell NewCell() => new GridCell
        {
            P = new Vector3[8], Density = new float[8], Type = new BlockType[8]
        };

        // Corners laid out as ChunkTerrainMeshBuilderHelper.BuildCell does.
        private static void RandomCell(ref GridCell Cell, Random Random)
        {
            var horizontal = 4f * (1 << Random.Next(3));
            var vertical = 4f * (1 << Random.Next(2));
            var origin = new Vector3(Random.Next(33), Random.Next(256), Random.Next(33)) * 4f;
            Cell.P[0] = origin;
            Cell.P[1] = new Vector3(horizontal, 0, 0) + origin;
            Cell.P[2] = new Vector3(horizontal, 0, horizontal) + origin;
            Cell.P[3] = new Vector3(0, 0, horizontal) + origin;
            Cell.P[4] = new Vector3(0, vertical, 0) + origin;
            Cell.P[5] = new Vector3(horizontal, vertical, 0) + origin;
            Cell.P[6] = new Vector3(horizontal, vertical, horizontal) + origin;
            Cell.P[7] = new Vector3(0, vertical, horizontal) + origin;
            for (var i = 0; i < 8; ++i)
            {
                var kind = Random.Next(10);
                Cell.Density[i] = kind == 0 ? 0f : kind == 1 ? -0f : (float)(Random.NextDouble() * 40 - 20);
            }
        }

        private static unsafe void AssertSame<T>(NativeList<T> Expected, NativeList<T> Actual) where T : unmanaged
        {
            Assert.AreEqual(Expected.Count, Actual.Count, typeof(T).Name);
            var bytes = Expected.Count * sizeof(T);
            var expected = new ReadOnlySpan<byte>((void*)Expected.Pointer, bytes);
            var actual = new ReadOnlySpan<byte>((void*)Actual.Pointer, bytes);
            Assert.IsTrue(expected.SequenceEqual(actual), $"{typeof(T).Name} output differs");
        }
    }
}
