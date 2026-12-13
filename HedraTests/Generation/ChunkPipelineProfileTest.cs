using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using BulletSharp;
using Hedra;
using Hedra.BiomeSystem;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Bullet;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Framework;
using HedraTests.Rendering;
using Moq;
using NUnit.Framework;
using Chunk = Hedra.Engine.Generation.ChunkSystem.Chunk;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public unsafe class ChunkPipelineProfileTest
    {
        private sealed class Provider : SimpleWorldProviderMock, IWorldProvider
        {
            public readonly Dictionary<Vector2, Chunk> Terrain = new();
            public int WorldSeed;
            public override int Seed => WorldSeed;
            public override Dictionary<Vector2, Chunk> SearcheableChunks => Terrain;
            public override Chunk GetChunkByOffset(int X, int Z) => Terrain.TryGetValue(new Vector2(X, Z), out var c) ? c : null;
            public override Vector2 ToChunkSpace(Vector3 P) => new Vector2(MathF.Floor(P.X / Chunk.Width) * Chunk.Width, MathF.Floor(P.Z / Chunk.Width) * Chunk.Width);
            float IWorldProvider.GetNoise(float X, float Y) => (float)OpenSimplexNoise.Evaluate(X, Y);
        }
        private sealed class Fixture : IDisposable
        {
            public readonly List<HeadlessGenerationFixture> Inputs = new();
            public readonly HeadlessGenerationFixture Center;
            public readonly ChunkTerrainMeshBuilder Builder;
            public readonly RegionCache Cache;
            public readonly Action<Block[]> FillHeight;
            public readonly Action<Block[], bool> FillHeightMode;
            public readonly Action<bool> SetRiverConstant;
            private readonly IWorldProvider _world = World.Provider;
            private readonly Random _random = Utils.Rng;
            public Fixture(int Seed, int X, int Z)
            {
                var provider = new Provider { WorldSeed = Seed };
                for (var x = -1; x <= 1; x++)
                for (var z = -1; z <= 1; z++)
                {
                    var f = new HeadlessGenerationFixture(Seed, X + x * Chunk.Width, Z + z * Chunk.Width, RealWorldNoise: true);
                    Inputs.Add(f); provider.Terrain.Add(new Vector2(f.Parent.OffsetX, f.Parent.OffsetZ), f.Parent);
                    var builder = new ChunkTerrainMeshBuilder(f.Parent);
                    HeadlessTerrainFixture.Set(typeof(Chunk), f.Parent, "_terrainBuilder", builder);
                    if (x == 0 && z == 0) { Center = f; Builder = builder; }
                }
                provider.WorldBuilding = World.WorldBuilding;
                var region = Center.Parent.Biome;
                region.Colors = new RegionColor(37) { GrassColors = new[] { new Vector4(.2f, .6f, .3f, 1) },
                    StoneColor = new Vector4(.4f, .35f, .3f, 1), DirtColor = new Vector4(.3f, .2f, .1f, 1),
                    WaterColor = new Vector4(.1f, .4f, .8f, 1), SeafloorColor = new Vector4(.3f, .4f, .5f, 1) };
                var biomes = new Mock<IBiomePool>();
                biomes.Setup(b => b.GetRegion(It.IsAny<Vector3>())).Returns(region);
                biomes.Setup(b => b.GetAverageRegionColor(It.IsAny<Vector3>())).Returns(region.Colors);
                provider.BiomePool = biomes.Object; World.Provider = provider;
                foreach (var f in Inputs)
                {
                    var details = f.Generate();
                    HeadlessTerrainFixture.Set(typeof(BiomeGenerator), f.Parent.Landscape, "<BlocksSetted>k__BackingField", true);
                    HeadlessTerrainFixture.Set(typeof(Chunk), f.Parent, "<IsRiverConstant>k__BackingField", details.IsRiverConstant);
                }
                Cache = new RegionCache(new Vector3(X, 0, Z), new Vector3(X + Chunk.Width, 0, Z + Chunk.Width));
                SetRiverConstant = (Action<bool>)typeof(Chunk).GetProperty("IsRiverConstant")
                    .GetSetMethod(true).CreateDelegate(typeof(Action<bool>), Center.Parent);
                FillHeightMode = (Action<Block[], bool>)typeof(Chunk).GetMethod("FillHeightCache", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Block[]), typeof(bool) }, null)
                    .CreateDelegate(typeof(Action<Block[], bool>), Center.Parent);
                FillHeight = (Action<Block[]>)typeof(Chunk).GetMethod("FillHeightCache", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Block[]) }, null)
                    .CreateDelegate(typeof(Action<Block[]>), Center.Parent);
            }
            public void Dispose()
            {
                ChunkTerrainMeshBuilder.ClearMapping(Center.Parent.Position);
                for (var i = Inputs.Count - 1; i >= 0; i--) Inputs[i].Dispose();
                World.Provider = _world; Utils.Rng = _random;
            }
        }
        private static readonly Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh> CreateIndexed =
            (Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>)typeof(BulletPhysics).Assembly.GetType("Hedra.Engine.Bullet.BulletMeshData", true)
                .GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<ICollection<uint>, ICollection<Vector3>, IndexedMesh>));
        private delegate void BoundsDelegate(NativeVertexData Data, out Vector3 Minimum, out Vector3 Maximum);
        private static readonly BoundsDelegate Bounds = (BoundsDelegate)typeof(NativeVertexData).Assembly.GetType("Hedra.Engine.Rendering.Geometry.NativeMeshBounds", true)
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(BoundsDelegate));
        private sealed class Built : IDisposable
        {
            private readonly IndexedMesh _mesh;
            private readonly TriangleIndexVertexArray _interface;
            private readonly BvhTriangleMeshShape _shape;
            public Built(NativeVertexData Data)
            {
                _mesh = CreateIndexed(Data.Indices, Data.Vertices); _interface = new TriangleIndexVertexArray(); _interface.AddIndexedMesh(_mesh);
                _shape = new BvhTriangleMeshShape(_interface, true);
            }
            public void Dispose() { _shape.Dispose(); _interface.Dispose(); _mesh.Dispose(); }
        }
        private static readonly FieldInfo HeightCache = typeof(Chunk).GetField("_heightCache", BindingFlags.Instance | BindingFlags.NonPublic);
        private static string Hash(NativeVertexData Data)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Stream<T>(NativeList<T> Values) where T : unmanaged => hash.AppendData(new ReadOnlySpan<byte>((void*)Values.Pointer, Values.Count * sizeof(T)));
            Stream(Data.Vertices); Stream(Data.Normals); Stream(Data.Colors); Stream(Data.Extradata); Stream(Data.Indices);
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        [TestCase(546068172, 4992, 4992)] [TestCase(43, -4096, 12288)] [TestCase(7, 0, 0)]
        public void MeasureCombinedCpuChunkPipeline(int Seed, int X, int Z)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CHUNK_PIPELINE_BENCHMARK") != "1") Assert.Ignore("Opt-in combined generation/meshing/BVH CPU profile");
            ExceptionDispatchInfo error = null; var lines = new List<string>();
            var thread = new Thread(() => {
                try
                {
                    GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
                    using var fixture = new Fixture(Seed, X, Z);
                    using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 256, Allocator.Megabyte * 8);
                    using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
                    var names = new[] { "blocks", "height_cache", "sparsity", "collision_mesh", "bullet_bvh", "terrain_mesh", "optimize_bounds", "cleanup", "total" };
                    var compareHeight = Environment.GetEnvironmentVariable("HEDRA_CHUNK_COMPARE_HEIGHT") == "1";
                    var compare = Environment.GetEnvironmentVariable("HEDRA_CHUNK_COMPARE_ROWS") == "1";
                    if (compare && compareHeight) throw new InvalidOperationException("Choose one pipeline comparison at a time");
                    var builders = compare ? new[] {
                        (ChunkTerrainMeshBuilder)Activator.CreateInstance(typeof(ChunkTerrainMeshBuilder),
                            BindingFlags.Instance | BindingFlags.NonPublic, null,
                            new object[] { fixture.Center.Parent, true, true, true, false }, null), fixture.Builder
                    } : compareHeight ? new[] { fixture.Builder, fixture.Builder } : new[] { fixture.Builder };
                    var samples = builders.Select(_ => names.ToDictionary(n => n, _ => new double[15])).ToArray();
                    var allocations = builders.Select(_ => new long[15]).ToArray(); string expected = null; var vertices = 0; var collisionVertices = 0;
                    for (var sample = -3; sample < 15; sample++)
                    {
                        if (sample == 0) GenerationMetrics.Reset();
                        for (var turn = 0; turn < builders.Length; turn++)
                        {
                            var variant = (turn + (sample & 1)) % builders.Length;
                            var builder = builders[variant];
                            Utils.Rng = new Random(43); ChunkTerrainMeshBuilder.ClearMapping(fixture.Center.Parent.Position);
                            fixture.Builder.Sparsity = null; builder.Sparsity = null;
                            var bytes = GC.GetAllocatedBytesForCurrentThread(); var totalStart = Stopwatch.GetTimestamp(); var last = totalStart;
                            void Mark(string Name)
                            {
                                var now = Stopwatch.GetTimestamp(); if (sample >= 0) samples[variant][Name][sample] = (now - last) * 1000.0 / Stopwatch.Frequency; last = now;
                            }
                            var details = fixture.Center.Generate();
                            fixture.SetRiverConstant(details.IsRiverConstant); Mark("blocks");
                            if (compareHeight) fixture.FillHeightMode(fixture.Center.Blocks, variant != 0);
                            else fixture.FillHeight(fixture.Center.Blocks);
                            Mark("height_cache");
                            builder.Sparsity = ChunkSparsity.From(fixture.Center.Parent); Mark("sparsity");
                            var collision = builder.CreateTerrainCollisionMesh(fixture.Cache, arena); Mark("collision_mesh");
                            using (var built = collision.IsEmpty ? null : new Built(collision)) { } Mark("bullet_bvh");
                            collisionVertices = collision.Vertices.Count; collision.Dispose();
                            var output = builder.CreateTerrainMesh(arena, 1, fixture.Cache); Mark("terrain_mesh");
                            Bounds(output.StaticData, out _, out _);
                            output.StaticData.Optimize(scratch); output.InstanceData.Optimize(scratch); output.WaterData.Optimize(scratch); Mark("optimize_bounds");
                            vertices = output.StaticData.Vertices.Count;
                            var done = Stopwatch.GetTimestamp();
                            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                            Assert.IsFalse(output.Failed);
                            var signature = Hash(output.StaticData) + Hash(output.WaterData) + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(fixture.Center.Blocks.AsSpan()))) + Convert.ToHexString(SHA256.HashData((byte[])HeightCache.GetValue(fixture.Center.Parent)));
                            if (expected == null) expected = signature; else Assert.That(signature, Is.EqualTo(expected));
                            var cleanupStart = Stopwatch.GetTimestamp(); output.Dispose(); var cleanupEnd = Stopwatch.GetTimestamp();
                            Assert.IsTrue(arena.IsEmpty && scratch.IsEmpty);
                            if (sample >= 0)
                            {
                                samples[variant]["cleanup"][sample] = (cleanupEnd - cleanupStart) * 1000.0 / Stopwatch.Frequency;
                                samples[variant]["total"][sample] = (done - totalStart + cleanupEnd - cleanupStart) * 1000.0 / Stopwatch.Frequency;
                                allocations[variant][sample] = allocated;
                            }
                        }
                    }
                    for (var variant = 0; variant < builders.Length; variant++)
                    {
                        foreach (var values in samples[variant].Values) Array.Sort(values); Array.Sort(allocations[variant]);
                        var label = (compare || compareHeight) && variant == 0 ? "reference" : compareHeight ? "height_rows" : "rows";
                        lines.Add($"CHUNK_PIPELINE variant={label} seed={Seed} x={X} z={Z} runtime={Environment.Version} vertices={vertices} collision_vertices={collisionVertices} managed_bytes={allocations[variant][7]} hash={expected}");
                        foreach (var name in names) lines.Add($"CHUNK_PIPELINE_PHASE variant={label} name={name} median_ms={samples[variant][name][7]:F6}");
                    }
                    GenerationMetrics.Report(lines.Add);
                }
                catch (Exception exception) { error = ExceptionDispatchInfo.Capture(exception); }
            }, 8 * 1024 * 1024);
            thread.Start(); thread.Join(); error?.Throw(); foreach (var line in lines) TestContext.Progress.WriteLine(line);
        }
    }
}
