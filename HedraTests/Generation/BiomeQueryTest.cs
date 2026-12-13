using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Hedra;
using Hedra.BiomeSystem;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.BiomeSystem.NormalBiome;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Game;
using Hedra.Engine.Rendering;
using Hedra.Engine.StructureSystem.VillageSystem;
using Hedra.Engine.TreeSystem;
using Hedra.Framework;
using Hedra.Numerics;
using HedraTests.Rendering;
using NUnit.Framework;

namespace HedraTests.Generation
{
    // Real selection, Voronoi noise, and color interpolation. Regions are preloaded
    // to exclude model/asset creation; both implementations share the same objects.
    [NonParallelizable]
    public unsafe class BiomeQueryTest
    {
        private sealed class Provider : SimpleWorldProviderMock
        {
            public int WorldSeed;
            public override int Seed => WorldSeed;
        }

        private sealed class TreeChoices : BiomeTreeDesign
        {
            public override TreeDesign[] AvailableTypes { get; } = new TreeDesign[] { null };
        }
        private sealed class NoStructures : BiomeStructureDesign
        {
            public override VillageType VillageType => VillageType.Woodland;
        }

        private IWorldProvider _previous;
        private Provider _provider;
        [SetUp] public void Setup() { _previous = World.Provider; World.Provider = _provider = new Provider(); }
        [TearDown] public void Cleanup() => World.Provider = _previous;

        private static void Set(object Target, string Name, object Value) => Target.GetType()
            .GetField(Name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Target, Value);

        private static (BiomePool Current, LegacyBiomePool Original, PreviousBiomePool Previous) Pools(int Designs)
        {
            var cache = new Dictionary<int, Region>();
            for (var biome = 0; biome < Designs; biome++)
            for (var region = 0; region < BiomePool.MaxRegionsPerBiome; region++)
            {
                var key = (region * 100 / 13 + biome * 100 / 11) * 100;
                var color = new Vector4((region + 1) * .071f, (biome + 1) * .17f, .37f, 1);
                cache[key] = new Region { Trees = (RegionTree)FormatterServices.GetUninitializedObject(typeof(RegionTree)), Colors = new RegionColor(key) {
                    DirtColor = color, SandColor = color * .91f, WaterColor = color * .72f,
                    SeafloorColor = color * .63f, StoneColor = color * .54f,
                    GrassColors = new[] { color, color * .81f }, WoodColors = new[] { color * .44f },
                    LeavesColors = new[] { color * .27f, color * .39f, color * .58f }
                }};
            }
            var current = (BiomePool)FormatterServices.GetUninitializedObject(typeof(BiomePool));
            var original = (LegacyBiomePool)FormatterServices.GetUninitializedObject(typeof(LegacyBiomePool));
            var previous = (PreviousBiomePool)FormatterServices.GetUninitializedObject(typeof(PreviousBiomePool));
            foreach (var pool in new object[] { current, original, previous })
            {
                Set(pool, "_regionCache", new Dictionary<int, Region>(cache));
                if (pool is LegacyBiomePool)
                {
                    Set(pool, "_regionDistribution", new RandomDistribution(true));
                    Set(pool, "_biomeDistribution", new RandomDistribution(true));
                }
                Set(pool, "_biomeDesigns", new BiomeDesign[Designs]);
                Set(pool, "_voronoi", new Voronoi());
            }
            return (current, original, previous);
        }

        private static Vector3[] Positions(bool Scattered)
        {
            var random = new Random(314159);
            return Enumerable.Range(0, 4096).Select(i => Scattered
                ? new Vector3(random.Next(-1000000, 1000000) + .37f, i % 19, random.Next(-1000000, 1000000) - .19f)
                : new Vector3(4992 + (i % 64) * 4.13f, i % 19, 4992 + (i / 64) * 4.17f)).ToArray();
        }

        [TestCase(0, 1)]
        [TestCase(43, 3)]
        [TestCase(546068172, 1)]
        [TestCase(-173, 3)]
        [TestCase(int.MinValue, 3)]
        [TestCase(int.MaxValue, 3)]
        public void RegionIdentityAndInterpolatedColorsMatchOriginal(int Seed, int Designs)
        {
            _provider.WorldSeed = Seed;
            var pools = Pools(Designs);
            var count = 0;
            foreach (var position in Positions(false).Concat(Positions(true)).Concat(new[] {
                Vector3.Zero, new Vector3(4999.99f,0,0), new Vector3(5000,0,0), new Vector3(5000.01f,0,0),
                new Vector3(-5000.01f,0,0), new Vector3(float.MaxValue,0,float.MinValue),
                new Vector3(float.NaN,0,0), new Vector3(float.PositiveInfinity,0,float.NegativeInfinity) }))
            {
                Assert.AreSame(pools.Original.GetRegion(position), pools.Current.GetRegion(position), position.ToString());
                Compare(pools.Original.GetAverageRegionColor(position), pools.Current.GetAverageRegionColor(position));
                count++;
            }
            TestContext.Progress.WriteLine($"BIOME_QUERY_CHECK seed={Seed} designs={Designs} positions={count} identical_identity_and_color_bits=true");
        }

        private static void Compare(RegionColor Expected, RegionColor Actual)
        {
            void Vector(Vector4 X, Vector4 Y)
            {
                if (BitConverter.SingleToInt32Bits(X.X) != BitConverter.SingleToInt32Bits(Y.X) ||
                    BitConverter.SingleToInt32Bits(X.Y) != BitConverter.SingleToInt32Bits(Y.Y) ||
                    BitConverter.SingleToInt32Bits(X.Z) != BitConverter.SingleToInt32Bits(Y.Z) ||
                    BitConverter.SingleToInt32Bits(X.W) != BitConverter.SingleToInt32Bits(Y.W)) Assert.Fail("Different interpolated color bits");
            }
            Vector(Expected.DirtColor, Actual.DirtColor); Vector(Expected.SandColor, Actual.SandColor);
            Vector(Expected.WaterColor, Actual.WaterColor); Vector(Expected.StoneColor, Actual.StoneColor);
            Vector(Expected.SeafloorColor, Actual.SeafloorColor);
            foreach (var pair in new[] { (Expected.GrassColors, Actual.GrassColors), (Expected.WoodColors, Actual.WoodColors), (Expected.LeavesColors, Actual.LeavesColors) })
            {
                Assert.AreEqual(pair.Item1.Length, pair.Item2.Length);
                for (var i = 0; i < pair.Item1.Length; i++) Vector(pair.Item1[i], pair.Item2[i]);
            }
            Vector(Expected.GrassColor, Actual.GrassColor); Vector(Expected.WoodColor, Actual.WoodColor);
            Vector(Expected.LeavesColor, Actual.LeavesColor); Vector(Expected.StonePathColor, Actual.StonePathColor);
        }

        [Test]
        public void ConcurrentReadsAndChangingWorldSeedsRetainSelection()
        {
            var pools = Pools(3);
            var positions = Positions(true);
            foreach (var seed in new[] { 37, int.MinValue, -37, 0, int.MaxValue })
            {
                _provider.WorldSeed = seed;
                var expected = positions.Select(pools.Original.GetRegion).ToArray();
                Parallel.For(0, positions.Length, i => Assert.AreSame(expected[i], pools.Current.GetRegion(positions[i])));
            }
        }

        [TestCase(37)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void ColdRegionConstructionKeepsSeedsColorsAndCachedIdentity(int Seed)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            _provider.WorldSeed = Seed;
            var pools = Pools(1);
            var design = new BiomeDesign { ColorDesign = new NormalBiomeColors(), TreeDesign = new TreeChoices(),
                StructureDesign = new NoStructures(), SkyDesign = new NormalBiomeSkyDesign(), GenerationDesign = new NormalBiomeGenerationDesign() };
            var caches = new[] { pools.Original, (object)pools.Current }.Select(pool => {
                Set(pool, "_biomeDesigns", new[] { design });
                var cache = (Dictionary<int, Region>)pool.GetType().GetField("_regionCache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pool);
                cache.Clear(); return cache;
            }).ToArray();
            try
            {
                foreach (var position in Positions(true).Take(128))
                {
                    var expected = pools.Original.GetRegion(position); var actual = pools.Current.GetRegion(position);
                    Compare(expected.Colors, actual.Colors);
                    Assert.AreSame(actual, pools.Current.GetRegion(position));
                    foreach (var pair in new (object, object)[] { (expected.Colors, actual.Colors), (expected.Trees, actual.Trees),
                        (expected.Structures, actual.Structures), (expected.Mob, actual.Mob), (expected.Environment, actual.Environment) })
                    {
                        var field = pair.Item1.GetType().GetField("_seed", BindingFlags.Instance | BindingFlags.NonPublic);
                        Assert.AreEqual(field.GetValue(pair.Item1), field.GetValue(pair.Item2), pair.Item1.GetType().Name);
                    }
                    var noise = typeof(RegionGeneration).GetField("_noise", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.AreEqual(((FastNoiseSIMD)noise.GetValue(expected.Generation)).Seed, ((FastNoiseSIMD)noise.GetValue(actual.Generation)).Seed);
                }
                CollectionAssert.AreEquivalent(caches[0].Keys, caches[1].Keys);
                Assert.Greater(caches[0].Count, 0);
                TestContext.Progress.WriteLine($"BIOME_COLD_CHECK seed={Seed} regions={caches[0].Count} seeds_colors_and_cached_identity_match=true");
            }
            finally { foreach (var cache in caches) foreach (var region in cache.Values) region.Generation.Dispose(); }
        }

        [Test]
        public void AverageRegionRetainsSampleOrderSpacingAndReferenceIdentity()
        {
            var pools = Pools(3);
            foreach (var position in Positions(true).Take(512))
            foreach (var spacing in new[] { 0f, 4f, -4f, 2000f, float.NaN, float.PositiveInfinity })
            {
                var expected = pools.Original.GetAverageRegion(position, spacing);
                var actual = pools.Current.GetAverageRegion(position, spacing);
                Assert.AreSame(expected.Trees, actual.Trees, "First sampled region determines trees");
                Compare(expected.Colors, actual.Colors);
                if (spacing == 0) Assert.AreSame(expected, actual, "Homogeneous samples return the existing region");
            }
        }

        [Test]
        public void InterpolatedColorsStayIndependentAndObservePaletteMutation()
        {
            var pools = Pools(3);
            var found = false;
            foreach (var position in Positions(true))
            {
                var source = pools.Original.GetRegion(position).Colors;
                var blended = pools.Current.GetAverageRegionColor(position);
                if (ReferenceEquals(source, blended)) continue;
                found = true;
                var expected = pools.Original.GetAverageRegionColor(position);
                Compare(expected, blended);
                blended.GrassColors[0] = Vector4.Zero;
                Compare(expected, pools.Current.GetAverageRegionColor(position));
                source.DirtColor += Vector4.One;
                var changed = pools.Current.GetAverageRegionColor(position);
                Compare(pools.Original.GetAverageRegionColor(position), changed);
                Assert.AreNotEqual(expected.DirtColor, changed.DirtColor);
                break;
            }
            Assert.IsTrue(found, "Fixture must exercise real interpolation");
        }

        private int BoundarySeed(LegacyBiomePool Pool)
        {
            for (var seed = 0; seed < 20000; seed++)
            {
                _provider.WorldSeed = seed;
                if (!ReferenceEquals(Pool.GetRegion(Vector3.Zero), Pool.GetRegion(new Vector3(Chunk.Width, 0, Chunk.Width)))) return seed;
            }
            throw new InvalidOperationException("Fixture needs a real Voronoi boundary inside the chunk");
        }

        private static void SelectPool(IBiomePool Pool)
        {
            ((SimpleWorldProviderMock)World.Provider).BiomePool = Pool;
            Utils.Rng = new Random(43);
            ChunkTerrainMeshBuilder.ClearMapping(Vector3.Zero);
        }

        [TestCase("materials")]
        [TestCase("caves")]
        [TestCase("water")]
        public void CompleteTerrainMeshesAtBiomeBoundariesRemainBitExact(string Shape)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            var pools = Pools(3); var seed = BoundarySeed(pools.Original);
            using var terrain = new HeadlessTerrainFixture(Shape, pools.Original, seed);
            Assert.IsNull(typeof(RegionCache).GetField("_predominantInterpolatedRegionColor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(terrain.Cache),
                "Real boundary must make RegionCache fall back to palette lookups");
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                SelectPool(pools.Original);
                var expected = terrain.Builder.CreateTerrainMesh(arena, lod, terrain.Cache); var next = Utils.Rng.Next();
                SelectPool(pools.Current);
                var actual = terrain.Builder.CreateTerrainMesh(arena, lod, terrain.Cache);
                try
                {
                    Assert.AreEqual(next, Utils.Rng.Next()); Assert.AreEqual(expected.Failed, actual.Failed);
                    Assert.IsFalse(actual.Failed); Assert.Greater(actual.StaticData.Vertices.Count, 0);
                    Mesh(expected.StaticData, actual.StaticData); Mesh(expected.WaterData, actual.WaterData); Mesh(expected.InstanceData, actual.InstanceData);
                }
                finally { expected.Dispose(); actual.Dispose(); }
                Assert.IsTrue(arena.IsEmpty);
            }
            TestContext.Progress.WriteLine($"BIOME_MESH_CHECK shape={Shape} boundary_seed={seed} lods=1,2,4,8 all_stream_bits_and_random_draws_identical=true");
        }

        private static void Mesh(NativeVertexData A, NativeVertexData B)
        {
            void Bits<T>(NativeList<T> X, NativeList<T> Y) where T : unmanaged
            {
                Assert.AreEqual(X.Count, Y.Count);
                Assert.IsTrue(new ReadOnlySpan<byte>((void*)X.Pointer, X.Count * sizeof(T)).SequenceEqual(
                    new ReadOnlySpan<byte>((void*)Y.Pointer, Y.Count * sizeof(T))), typeof(T).Name);
            }
            Bits(A.Vertices, B.Vertices); Bits(A.Normals, B.Normals); Bits(A.Colors, B.Colors); Bits(A.Extradata, B.Extradata); Bits(A.Indices, B.Indices);
        }

        [TestCase("materials", 1, true)]
        [TestCase("materials", 2, true)]
        [TestCase("caves", 1, true)]
        [TestCase("water", 1, true)]
        [TestCase("materials", 1, false)]
        [TestCase("caves", 1, false)]
        public void MeasureCompleteTerrainMesh(string Shape, int Lod, bool Boundary)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BIOME_QUERY_BENCHMARK") != "1") Assert.Ignore("Opt-in full CPU terrain meshing benchmark");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            var pools = Pools(3); var seed = Boundary ? BoundarySeed(pools.Original) : 0;
            using var terrain = new HeadlessTerrainFixture(Shape, pools.Original, seed);
            var cachedColor = typeof(RegionCache).GetField("_predominantInterpolatedRegionColor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(terrain.Cache);
            Assert.AreEqual(Boundary, cachedColor == null, "Control must use the existing region shortcut");
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            var times = new[] { new double[15], new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15], new long[15] };
            var counts = new int[3];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 3; order++)
            {
                var variant = (sample + order + 4) % 3;
                SelectPool(variant == 0 ? pools.Original : variant == 1 ? pools.Previous : pools.Current);
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                var output = terrain.Builder.CreateTerrainMesh(arena, Lod, terrain.Cache);
                if (sample >= 0)
                {
                    times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    bytes[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                counts[variant] = output.StaticData.Vertices.Count + output.WaterData.Vertices.Count;
                Assert.IsFalse(output.Failed); output.Dispose(); Assert.IsTrue(arena.IsEmpty);
            }
            Assert.AreEqual(counts[0], counts[1]); Assert.AreEqual(counts[0], counts[2]); foreach (var row in times) Array.Sort(row);
            TestContext.Progress.WriteLine($"BIOME_MESH_BENCH shape={Shape} lod={Lod} boundary={Boundary} seed={seed} original_ms={times[0][7]:F6} previous_ms={times[1][7]:F6} optimized_ms={times[2][7]:F6} original_bytes={bytes[0].Average():F0} previous_bytes={bytes[1].Average():F0} optimized_bytes={bytes[2].Average():F0} vertices={counts[0]} full_meshing=true");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void MeasureBiomeQueries(bool AverageColors, bool Scattered)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BIOME_QUERY_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU biome lookup benchmark");
            _provider.WorldSeed = 546068172;
            var pools = Pools(3); var positions = Positions(Scattered);
            var times = new[] { new double[15], new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15], new long[15] };
            var sums = new double[3];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 3; order++)
            {
                var variant = (sample + order + 4) % 3;
                IBiomePool pool = variant == 0 ? pools.Original : variant == 1 ? pools.Previous : pools.Current;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                var sum = 0.0;
                foreach (var position in positions) sum += (AverageColors ? pool.GetAverageRegionColor(position) : pool.GetRegion(position).Colors).WaterColor.X;
                if (sample >= 0)
                {
                    times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    bytes[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                sums[variant] = sum;
            }
            Assert.AreEqual(sums[0], sums[1]); Assert.AreEqual(sums[0], sums[2]); foreach (var row in times) Array.Sort(row);
            TestContext.Progress.WriteLine($"BIOME_QUERY_BENCH colors={AverageColors} scattered={Scattered} queries={positions.Length} original_ms={times[0][7]:F6} previous_ms={times[1][7]:F6} optimized_ms={times[2][7]:F6} original_bytes={bytes[0].Average():F0} previous_bytes={bytes[1].Average():F0} optimized_bytes={bytes[2].Average():F0} identical_sum=true");
        }
    }
}
