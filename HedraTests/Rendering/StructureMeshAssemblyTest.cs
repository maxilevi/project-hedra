using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Hedra;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Framework;
using Hedra.Game;
using Hedra.Rendering;
using Moq;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class StructureMeshAssemblyTest
    {
        private IWorldProvider _world;
        private IAssetProvider _assets;
        private IGLProvider _gl;
        private ICacheProvider _cache;
        private bool _quality;

        [SetUp]
        public void Setup()
        {
            _world = World.Provider; _cache = CacheManager.Provider; _quality = GameSettings.Quality;
            _assets = AssetManager.Provider; _gl = Renderer.Provider;
            SetWorldSeed(37);
            var cache = new CacheProvider();
            Set(cache, "<CachedColors>k__BackingField", new Dictionary<object, List<Vector4>>());
            Set(cache, "<CachedExtradata>k__BackingField", new Dictionary<object, List<float>>());
            CacheManager.Provider = cache;
            var assets = new Mock<IAssetProvider>(); assets.Setup(a => a.ReadShader(It.IsAny<string>())).Returns(string.Empty);
            AssetManager.Provider = assets.Object; Renderer.Provider = new DummyGLProvider();
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
        }
        [TearDown]
        public void Cleanup()
        {
            World.Provider = _world; CacheManager.Provider = _cache; GameSettings.Quality = _quality;
            AssetManager.Provider = _assets; Renderer.Provider = _gl;
        }

        private static void Set(object Target, string Name, object Value) => Target.GetType().GetField(Name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(Target, Value);
        private static void SetWorldSeed(int Seed)
        {
            var world = (WorldProvider)FormatterServices.GetUninitializedObject(typeof(WorldProvider));
            Set(world, "<Seed>k__BackingField", Seed); World.Provider = world;
        }

        private sealed class Scene
        {
            public readonly Chunk Parent;
            public readonly ChunkStructuresMeshBuilder Current;
            public readonly LegacyChunkStructuresMeshBuilder Original;
            public readonly PreviousChunkStructuresMeshBuilder Previous;
            public readonly List<VertexData> Models = new List<VertexData>();
            public Scene(string Kind, int Scale = 1)
            {
                Parent = (Chunk)FormatterServices.GetUninitializedObject(typeof(Chunk));
                Set(Parent, "<OffsetX>k__BackingField", -4096); Set(Parent, "<OffsetZ>k__BackingField", 4992);
                var mesh = (ChunkMesh)FormatterServices.GetUninitializedObject(typeof(ChunkMesh));
                Set(mesh, "Elements", new List<VertexData>());
                Set(mesh, "_instanceElements", new List<InstanceData>()); Set(mesh, "_lodedInstanceElements", new List<InstanceData>());
                Set(Parent, "<Mesh>k__BackingField", mesh);
                var grass = Model(12); var prop = Model(96); var tree = Model(288); var small = Model(6);
                Models.AddRange(new[] { grass, prop, tree, small });
                var count = Kind == "grass" ? 512 : Kind == "trees" ? 96 : Kind == "props" ? 128 : 384;
                for (var i = 0; i < count * Scale; i++)
                {
                    var loded = Kind == "grass" || Kind == "mixed" && i % 3 == 0;
                    var model = Kind == "trees" ? tree : Kind == "props" ? prop : Kind == "mixed" && !loded ? (i % 2 == 0 ? tree : prop) : grass;
                    var item = Instance(model, i);
                    item.CanSimplifyProgramatically = false;
                    item.SkipOnLod = Kind == "mixed" && i % 19 == 0;
                    if (Kind == "mixed" && i % 17 == 0)
                    {
                        var lod = Instance(small, i + 193);
                        item.AddLOD(lod, 2); item.AddLOD(lod, 4); item.AddLOD(lod, 8);
                    }
                    mesh.AddInstance(item, loded);
                }
                if (Kind == "mixed") for (var i = 0; i < 4; i++) mesh.Elements.Add(prop);
                Current = new ChunkStructuresMeshBuilder(Parent); Original = new LegacyChunkStructuresMeshBuilder(Parent); Previous = new PreviousChunkStructuresMeshBuilder(Parent);
            }
            private static InstanceData Instance(VertexData Model, int Index)
            {
                var item = new InstanceData
                {
                    OriginalMesh = Model,
                    TransMatrix = Matrix4x4.CreateScale(1.1f, .7f, -1.3f) * Matrix4x4.CreateRotationY(Index * .13f) * Matrix4x4.CreateTranslation(-4096 + Index % 32, 20 + Index % 7, 4992 + Index / 32),
                    Colors = Index % 7 == 0 ? null : Model.Colors.ToList(),
                    ExtraData = Index % 11 == 0 ? null : Model.Extradata.ToList(),
                    VariateColor = Index % 3 != 0,
                    GraduateColor = Index % 13 == 0
                };
                if (Index % 5 == 0)
                {
                    item.ColorCache = new object(); CacheManager.CachedColors[item.ColorCache] = Model.Colors.ToList();
                    item.ExtraDataCache = new object(); CacheManager.CachedExtradata[item.ExtraDataCache] = Model.Extradata.ToList();
                }
                return item;
            }
            private static VertexData Model(int Count)
            {
                var model = new VertexData();
                for (var i = 0; i < Count; i++)
                {
                    model.Vertices.Add(new Vector3(i % 5 * .7f, i % 11 * .3f, i / 5 * .2f));
                    model.Normals.Add(Vector3.Normalize(new Vector3(.2f + i % 3, 1, -.3f)));
                    model.Colors.Add(new Vector4(i % 7 * .13f, .3f, .7f, i % 5 * .2f));
                    model.Extradata.Add(i % 5 == 0 ? -10f : i % 5 == 1 ? -0f : i % 5 * .1f);
                    model.Indices.Add((uint)i);
                }
                return model;
            }
            public ChunkMeshBuildOutput Build(IAllocator Allocator, int Lod, bool Legacy, bool Prior = false)
            {
                var input = new ChunkMeshBuildOutput(new NativeVertexData(Allocator), new NativeVertexData(Allocator), new NativeVertexData(Allocator), false);
                return Legacy ? Original.AddStructuresMeshes(Allocator, input, Lod) : Prior ? Previous.AddStructuresMeshes(Allocator, input, Lod) : Current.AddStructuresMeshes(Allocator, input, Lod);
            }
        }

        [TestCase("grass")]
        [TestCase("trees")]
        [TestCase("props")]
        [TestCase("mixed")]
        public void FullAttachmentOutputMatchesOriginalAtEveryLod(string Kind)
        {
            var scene = new Scene(Kind);
            foreach (var quality in new[] { true, false })
            foreach (var lod in new[] { 1, 2, 4, 8 })
            {
                GameSettings.Quality = quality;
                using var originalArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, 128);
                using var currentArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, 128);
                using var previousArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, 128);
                var original = scene.Build(originalArena, lod, true);
                var previous = scene.Build(previousArena, lod, false, true);
                var current = scene.Build(currentArena, lod, false);
                try { AssertOutput(original, previous); AssertOutput(original, current); }
                finally { original.Dispose(); previous.Dispose(); current.Dispose(); }
                Assert.IsTrue(originalArena.IsEmpty); Assert.IsTrue(previousArena.IsEmpty); Assert.IsTrue(currentArena.IsEmpty);
            }
        }
        private static void AssertOutput(ChunkMeshBuildOutput Original, ChunkMeshBuildOutput Current)
        {
            Assert.AreEqual(Original.Failed, Current.Failed);
            void Compare(NativeVertexData A, NativeVertexData B)
            {
                Bits(A.Vertices, B.Vertices); Bits(A.Normals, B.Normals); Bits(A.Colors, B.Colors);
                Bits(A.Extradata, B.Extradata); Bits(A.Indices, B.Indices);
            }
            Compare(Original.StaticData, Current.StaticData); Compare(Original.InstanceData, Current.InstanceData); Compare(Original.WaterData, Current.WaterData);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void EdgeValuesAndCollectionFallbacksMatchReference(bool CustomCache, bool CustomWorld)
        {
            var scene = new Scene("props");
            var items = scene.Parent.Mesh.InstanceElements;
            items[0].ColorCache = null; items[0].ExtraDataCache = null;
            items[0].Colors = items[0].OriginalMesh.Colors.ToArray();
            items[0].ExtraData = Array.Empty<float>(); // Reset wind values to zero.
            items[1].ColorCache = null; items[1].ExtraDataCache = null;
            items[1].Colors = items[1].OriginalMesh.Colors.AsReadOnly();
            items[1].ExtraData = items[1].OriginalMesh.Extradata.AsReadOnly();
            items[2].ColorCache = null; items[2].ExtraDataCache = null;
            items[2].GraduateColor = false;
            items[2].Colors = Enumerable.Repeat(new Vector4(float.NaN, -0f, float.PositiveInfinity, 1), items[2].OriginalMesh.Vertices.Count).ToArray();
            items[2].ExtraData = Enumerable.Range(0, items[2].OriginalMesh.Vertices.Count).Select(i => i % 3 == 0 ? float.NaN : i % 3 == 1 ? float.NegativeInfinity : -0f).ToArray();
            items[3].TransMatrix = Matrix4x4.CreateScale(0, 1, 2);
            if (CustomCache)
            {
                var colors = CacheManager.CachedColors; var extras = CacheManager.CachedExtradata;
                var cache = new Mock<ICacheProvider>(); cache.Setup(c => c.CachedColors).Returns(colors); cache.Setup(c => c.CachedExtradata).Returns(extras);
                CacheManager.Provider = cache.Object;
            }
            var snapshots = scene.Models.Select(m => m.Indices.ToArray()).ToArray();
            foreach (var seed in new[] { 37, int.MinValue, int.MaxValue })
            {
                SetWorldSeed(seed);
                var reads = 0;
                if (CustomWorld)
                {
                    var world = new Mock<IWorldProvider>(); world.Setup(w => w.Seed).Returns(() => { reads++; return seed; }); World.Provider = world.Object;
                }
                using var originalArena = new ResizableHeapAllocator(Allocator.Megabyte * 32, 128);
                using var currentArena = new ResizableHeapAllocator(Allocator.Megabyte * 32, 128);
                var original = scene.Build(originalArena, 1, true); var originalReads = reads; reads = 0;
                var current = scene.Build(currentArena, 1, false);
                try { AssertOutput(original, current); }
                finally { original.Dispose(); current.Dispose(); }
                Assert.AreEqual(originalReads, reads, "Custom world seed getter calls");
                Assert.IsTrue(originalArena.IsEmpty); Assert.IsTrue(currentArena.IsEmpty);
            }
            for (var i = 0; i < snapshots.Length; i++) CollectionAssert.AreEqual(snapshots[i], scene.Models[i].Indices, "Original model indices must not be rebased");
        }
        private static void Bits<T>(NativeList<T> A, NativeList<T> B) where T : unmanaged
        {
            Assert.AreEqual(A.Count, B.Count);
            Assert.IsTrue(new ReadOnlySpan<byte>((void*)A.Pointer, A.Count * sizeof(T)).SequenceEqual(new ReadOnlySpan<byte>((void*)B.Pointer, B.Count * sizeof(T))), typeof(T).Name);
        }

        [TestCase("grass", 1)]
        [TestCase("trees", 1)]
        [TestCase("props", 1)]
        [TestCase("mixed", 1)]
        [TestCase("mixed", 2)]
        public void MeasureCompleteStructureAttachment(string Kind, int Lod)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_STRUCTURE_MESH_BENCHMARK") != "1") Assert.Ignore("Opt-in structure mesh assembly CPU benchmark");
            GameSettings.Quality = true; var scene = new Scene(Kind);
            using var originalArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte);
            using var currentArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte);
            using var previousArena = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte);
            var arenas = new[] { originalArena, previousArena, currentArena };
            var times = new[] { new double[15], new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15], new long[15] };
            var vertices = new int[3];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 3; order++)
            {
                var variant = (sample + order + 6) % 3;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                var output = scene.Build(arenas[variant], Lod, variant == 0, variant == 1);
                if (sample >= 0)
                {
                    times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    bytes[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                vertices[variant] = output.StaticData.Vertices.Count + output.InstanceData.Vertices.Count;
                output.Dispose(); Assert.IsTrue(arenas[variant].IsEmpty);
            }
            foreach (var row in times) Array.Sort(row); Assert.AreEqual(vertices[0], vertices[1]); Assert.AreEqual(vertices[0], vertices[2]);
            TestContext.Progress.WriteLine($"STRUCTURE_MESH_BENCH scene={Kind} lod={Lod} original_ms={times[0][7]:F6} previous_ms={times[1][7]:F6} optimized_ms={times[2][7]:F6} original_bytes={bytes[0].Average():F0} previous_bytes={bytes[1].Average():F0} optimized_bytes={bytes[2].Average():F0} vertices={vertices[2]} full_attachment=true");
        }
    }
}
