using System;
using System.Diagnostics;
using Hedra;
using Hedra.Engine.Game;
using Hedra.Framework;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class TerrainMeshingComponentBenchmark
    {
        [TestCase("caves")]
        [TestCase("materials")]
        public void MeasureColorSamplingCost(string Shape)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_MESH_COMPONENT_BENCHMARK") != "1")
                Assert.Ignore("Opt-in component diagnostic; excludes simplification and GPU work");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var terrain = new HeadlessTerrainFixture(Shape);
            using var allocator = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var samples = new[] { new double[25], new double[25] };
            for (var iteration = -4; iteration < 25; iteration++)
            for (var order = 0; order < 2; order++)
            {
                var colors = (iteration & 1) == 0 ? order : 1 - order;
                Utils.Rng = new Random(43);
                var start = Stopwatch.GetTimestamp();
                var output = terrain.RawTopologicalMesh(allocator, 1, colors != 0);
                var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                if (iteration >= 0) samples[colors][iteration] = elapsed;
                Assert.IsFalse(output.Failed);
                output.Dispose();
            }
            Array.Sort(samples[0]); Array.Sort(samples[1]);
            TestContext.Progress.WriteLine($"MESH_COLOR_COMPONENT shape={Shape} no_colors_ms={samples[0][12]:F4} colors_ms={samples[1][12]:F4}");
        }
    }
}
