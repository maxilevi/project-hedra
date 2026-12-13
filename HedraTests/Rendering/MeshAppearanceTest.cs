using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Hedra.Engine.Game;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Geometry;
using Hedra.Engine.TreeSystem;
using Hedra.Framework;
using Hedra.Rendering;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public class MeshAppearanceTest
    {
        [OneTimeSetUp]
        public void LoadNative() => GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);

        private sealed class Traced<T> : IList<T>
        {
            public readonly List<T> Values;
            public readonly List<string> Trace = new();
            public Traced(IEnumerable<T> Values) => this.Values = Values.ToList();
            public int Count { get { Trace.Add("count"); return Values.Count; } }
            public T this[int Index] { get { Trace.Add("get:" + Index); return Values[Index]; }
                set { Trace.Add("set:" + Index); Values[Index] = value; } }
            public bool IsReadOnly => false;
            public void Add(T Value) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public bool Contains(T Value) => throw new NotSupportedException();
            public void CopyTo(T[] Array, int Index) => Values.CopyTo(Array, Index);
            public IEnumerator<T> GetEnumerator() => Values.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            public int IndexOf(T Value) => throw new NotSupportedException();
            public void Insert(int Index, T Value) => throw new NotSupportedException();
            public bool Remove(T Value) => throw new NotSupportedException();
            public void RemoveAt(int Index) => throw new NotSupportedException();
        }

        private sealed class Derived<T> : List<T> { public Derived(IEnumerable<T> Values) : base(Values) { } }

        private sealed class Data : IDisposable
        {
            public readonly IList<Vector3> Vertices;
            public readonly IList<Vector4> Colors;
            public readonly IList<float> Extra;
            public Data(IAllocator Arena, int Backend, Vector3[] Vertices, Vector4[] Colors, float[] Extra)
            {
                IList<T> Make<T>(T[] Source, int Kind) where T : unmanaged => Kind switch {
                    0 => Source.ToList(), 1 => new NativeList<T>(Arena, Source), 2 => Source.ToArray(),
                    4 => new Traced<T>(Source), 5 => new Derived<T>(Source), _ => throw new ArgumentException()
                };
                this.Vertices = Make(Vertices, Backend == 3 ? 1 : Backend);
                this.Colors = Make(Colors, Backend == 3 ? 0 : Backend);
                this.Extra = Make(Extra, Backend == 3 ? 1 : Backend);
            }
            public void Dispose()
            {
                (Vertices as IDisposable)?.Dispose(); (Colors as IDisposable)?.Dispose(); (Extra as IDisposable)?.Dispose();
            }
        }

        private static void Bits<T>(IList<T> Expected, IList<T> Actual) where T : unmanaged
        {
            Assert.AreEqual(Expected.Count, Actual.Count);
            for (var i = 0; i < Expected.Count; i++)
            {
                var a = Expected[i]; var b = Actual[i];
                var first = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1));
                var second = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1));
                Assert.IsTrue(first.SequenceEqual(second), $"{typeof(T).Name} element={i}");
            }
        }

        private static void Apply(bool Previous, int Operation, Data Data, Vector3 Direction, Vector4 Filter,
            float Scalar = .3f)
        {
            var v = Data.Vertices; var c = Data.Colors; var e = Data.Extra;
            if (Previous)
                switch (Operation)
                {
                    case 0: PreviousMeshAppearance.PaintMesh(c, Filter); break;
                    case 1: PreviousMeshAppearance.ColorMesh(c, Filter, new Vector4(-0f, 2, 3, .7f)); break;
                    case 2: PreviousMeshAppearance.GraduateColor(v, c, Direction, Scalar); break;
                    case 3: PreviousMeshAppearance.AddWindValues(v, c, e, Filter, Scalar); break;
                    case 4: PreviousMeshAppearance.AddWindValues(v, c, e, Filter, new Vector3(0, -.3f, 0), new Vector3(1, 3, 1), Scalar); break;
                }
            else
                switch (Operation)
                {
                    case 0: MeshOperations.PaintMesh(c, Filter); break;
                    case 1: MeshOperations.ColorMesh(c, Filter, new Vector4(-0f, 2, 3, .7f)); break;
                    case 2: MeshOperations.GraduateColor(v, c, Direction, Scalar); break;
                    case 3: MeshOperations.AddWindValues(v, c, e, Filter, Scalar); break;
                    case 4: MeshOperations.AddWindValues(v, c, e, Filter, new Vector3(0, -.3f, 0), new Vector3(1, 3, 1), Scalar); break;
                }
        }

        private static (Vector3[] V, Vector4[] C, float[] E) Input(int Count, bool Exceptional)
        {
            var random = new Random(153); var v = new Vector3[Count]; var c = new Vector4[Count]; var e = new float[Count];
            float Number() => Exceptional ? BitConverter.Int32BitsToSingle(unchecked((int)random.NextInt64(0, 1L << 32))) : (float)random.NextDouble() * 8 - 4;
            for (var i = 0; i < Count; i++)
            {
                v[i] = new Vector3(Number(), Number(), Number());
                c[i] = i % 5 == 0 ? -Vector4.One : i % 5 == 1 ? AssetManager.ColorCode0 :
                    i % 5 == 2 ? AssetManager.ColorCode1 : new Vector4(Number(), Number(), Number(), Number());
                e[i] = Number();
            }
            if (Count > 0) { v[0] = new Vector3(-0f, 0, float.Epsilon); c[0] = -Vector4.One; }
            if (Exceptional && Count > 2)
            {
                v[1] = new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity);
                v[2] = new Vector3(float.MinValue, -0f, float.MaxValue);
            }
            return (v, c, e);
        }

        [TestCase(0, false)] [TestCase(1, false)] [TestCase(2, false)] [TestCase(3, false)]
        [TestCase(0, true)] [TestCase(1, true)] [TestCase(2, true)] [TestCase(3, true)]
        public void AppearanceStreamsRetainAllFloatBits(int Backend, bool Exceptional)
        {
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            var checks = 0;
            foreach (var count in new[] { 0, 1, 3, 127, 4097 })
            foreach (var direction in new[] { Vector3.UnitY, -Vector3.UnitY, Vector3.Zero, new Vector3(.3f, -1, .7f),
                new Vector3(float.NaN, 1, 0), new Vector3(float.PositiveInfinity, 0, 1) })
            foreach (var filter in new[] { -Vector4.One, AssetManager.ColorCode0, AssetManager.ColorCode1, Vector4.One,
                new Vector4(float.NaN) })
            for (var op = 0; op < 5; op++)
            {
                var input = Input(count, Exceptional);
                using var old = new Data(arena, Backend, input.V, input.C, input.E);
                using var current = new Data(arena, Backend, input.V, input.C, input.E);
                Apply(true, op, old, direction, filter); Apply(false, op, current, direction, filter);
                Bits(old.Colors, current.Colors); Bits(old.Extra, current.Extra); Bits(old.Vertices, current.Vertices); checks++;
            }
            Assert.IsTrue(arena.IsEmpty);
            TestContext.Progress.WriteLine($"MESH_APPEARANCE_CHECK backend={Backend} exceptional={Exceptional} cases={checks} identical_bits=true");
        }

        [TestCase(4)] [TestCase(5)]
        public void CustomCollectionsRetainAccessOrder(int Backend)
        {
            using var arena = new HeapAllocator(Allocator.Megabyte);
            for (var op = 0; op < 5; op++)
            {
                var input = Input(17, false);
                using var old = new Data(arena, Backend, input.V, input.C, input.E);
                using var current = new Data(arena, Backend, input.V, input.C, input.E);
                Apply(true, op, old, Vector3.UnitY, AssetManager.ColorCode1);
                Apply(false, op, current, Vector3.UnitY, AssetManager.ColorCode1);
                if (Backend == 4)
                {
                    CollectionAssert.AreEqual(((Traced<Vector3>)old.Vertices).Trace, ((Traced<Vector3>)current.Vertices).Trace);
                    CollectionAssert.AreEqual(((Traced<Vector4>)old.Colors).Trace, ((Traced<Vector4>)current.Colors).Trace);
                    CollectionAssert.AreEqual(((Traced<float>)old.Extra).Trace, ((Traced<float>)current.Extra).Trace);
                }
                Bits(old.Colors, current.Colors); Bits(old.Extra, current.Extra);
            }
        }

        [Test]
        public void ManagedListVersionsAndMalformedInputFailuresStayUnchanged()
        {
            using var arena = new HeapAllocator(Allocator.Megabyte);
            var versionC = typeof(List<Vector4>).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic);
            var versionE = typeof(List<float>).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic);
            for (var op = 0; op < 5; op++)
            foreach (var extraCount in new[] { 0, 3, 8 })
            foreach (var colorCount in new[] { 0, 3, 8 })
            {
                var input = Input(8, false);
                using var old = new Data(arena, 0, input.V, input.C.Take(colorCount).ToArray(), input.E.Take(extraCount).ToArray());
                using var current = new Data(arena, 0, input.V, input.C.Take(colorCount).ToArray(), input.E.Take(extraCount).ToArray());
                Exception Run(bool Previous, Data Data) { try { Apply(Previous, op, Data, Vector3.UnitY, AssetManager.ColorCode1); return null; } catch (Exception ex) { return ex; } }
                var expected = Run(true, old); var actual = Run(false, current);
                Assert.AreEqual(expected?.GetType(), actual?.GetType());
                Bits(old.Colors, current.Colors); Bits(old.Extra, current.Extra);
                Assert.AreEqual(versionC.GetValue(old.Colors), versionC.GetValue(current.Colors));
                Assert.AreEqual(versionE.GetValue(old.Extra), versionE.GetValue(current.Extra));
            }
        }

        [TestCase(0)] [TestCase(1)]
        public void ExceptionalScalarValuesAndFlatMeshesRetainFloatBits(int Backend)
        {
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 4, 128);
            var input = Input(17, true); Array.Fill(input.V, new Vector3(-0f, 3, 0));
            foreach (var scalar in new[] { -0f, 0f, -1f, float.MinValue, float.MaxValue, float.PositiveInfinity,
                float.NegativeInfinity, BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042)) })
            foreach (var operation in new[] { 2, 3, 4 })
            {
                using var old = new Data(arena, Backend, input.V, input.C, input.E);
                using var current = new Data(arena, Backend, input.V, input.C, input.E);
                Apply(true, operation, old, Vector3.UnitY, -Vector4.One, scalar);
                Apply(false, operation, current, Vector3.UnitY, -Vector4.One, scalar);
                Bits(old.Colors, current.Colors); Bits(old.Extra, current.Extra);
            }
        }

        [Test]
        public void NativeViewsRespectCapacityTailsAfterGrowthAndAllocateNothingWhenWarm()
        {
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 8, 128);
            var input = Input(17, false);
            using var old = new Data(arena, 1, input.V, input.C, input.E);
            using var current = new Data(arena, 1, input.V, input.C, input.E);
            var marker = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00042));
            void Tails(Data Data, bool Write)
            {
                void Check<T>(IList<T> Values, T Value) where T : unmanaged
                {
                    var native = (NativeList<T>)Values; var backing = native.InternalArray;
                    for (var i = native.Count; i < backing.Length; i++)
                    {
                        if (Write) backing[i] = Value;
                        else Bits(new[] { Value }, new[] { backing[i] });
                    }
                }
                Check(Data.Vertices, new Vector3(marker)); Check(Data.Colors, new Vector4(marker)); Check(Data.Extra, marker);
            }
            Tails(old, true); Tails(current, true);
            for (var operation = 0; operation < 5; operation++)
            {
                using var grow = new NativeList<byte>(arena);
                grow.Set(0x5a, 128 * 1024 * (operation + 1));
                Apply(true, operation, old, Vector3.UnitY, -Vector4.One);
                Apply(false, operation, current, Vector3.UnitY, -Vector4.One);
                Bits(old.Colors, current.Colors); Bits(old.Extra, current.Extra);
                Tails(old, false); Tails(current, false);
                Apply(false, operation, current, Vector3.UnitY, -Vector4.One);
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var repeat = 0; repeat < 128; repeat++) Apply(false, operation, current, Vector3.UnitY, -Vector4.One);
                var used = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Assert.AreEqual(0L, used, $"operation={operation}");
                // Reset the active streams after repeated warm writes.
                for (var i = 0; i < input.V.Length; i++)
                {
                    old.Vertices[i] = current.Vertices[i] = input.V[i];
                    old.Colors[i] = current.Colors[i] = input.C[i]; old.Extra[i] = current.Extra[i] = input.E[i];
                }
            }
        }

        [TestCase(0)] [TestCase(1)]
        public void MeasureAppearanceKernels(int Backend)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_MESH_APPEARANCE_BENCHMARK") != "1") Assert.Ignore("Opt-in mesh appearance benchmark");
            using var arena = new HeapAllocator(Allocator.Megabyte * 16); var input = Input(16384, false);
            using var old = new Data(arena, Backend, input.V, input.C, input.E);
            using var current = new Data(arena, Backend, input.V, input.C, input.E);
            for (var operation = 0; operation < 5; operation++)
            {
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 4 + order) % 2;
                    var selected = variant == 0 ? old : current;
                    if (operation == 1)
                        for (var i = 0; i < selected.Colors.Count; i++) selected.Colors[i] = input.C[i];
                    var repetitions = operation == 1 ? 1 : 8;
                    var allocated = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var repeat = 0; repeat < repetitions; repeat++)
                        Apply(variant == 0, operation, selected, Vector3.UnitY, -Vector4.One);
                    var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / repetitions;
                    if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / repetitions; }
                }
                var ratios = new double[15]; for (var i = 0; i < ratios.Length; i++) ratios[i] = times[0][i] / times[1][i];
                Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]); Array.Sort(ratios);
                TestContext.Progress.WriteLine($"MESH_APPEARANCE_BENCH backend={Backend} operation={operation} vertices=16384 previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
            }
        }

        private static string Root()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Hedra", "Hedra.csproj"))) dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("Repository source root not found");
        }

        private static VertexData Asset(string Kind)
        {
            var relative = Kind switch {
                "pine" => "Environment/Pines/Pine0", "oak" => "Environment/Oaks/Oak0",
                "dead" => "Environment/DeadTrees/DeadTree0", "fern" => "Models/Fern",
                _ => throw new ArgumentException(Kind)
            };
            var path = Path.Combine(Root(), "project-hedra-assets", relative);
            var loader = new CompressedAssetProvider();
            VertexData Load(string Name) => loader.PLYLoader(Name, Vector3.One, Vector3.Zero, Vector3.Zero);
            var model = Load(path + ".ply");
            foreach (var lod in new[] { 2, 4, 8 })
                if (File.Exists(path + $"_Lod{lod}.ply")) model.AddLOD(Load(path + $"_Lod{lod}.ply"), lod);
            return model;
        }

        private static void Nodes(VertexData Model, Action<VertexData> Operation)
        {
            Operation(Model);
            if (!Model.HasLod) return;
            foreach (var lod in new[] { 2, 4, 8 })
                if (Model.Get(lod, false) is { } child) Nodes(child, Operation);
        }

        private static void TreeAppearance(VertexData Model, string Kind, bool Previous, Vector4 Wood, Vector4 Leaf)
        {
            void Wind(Vector4 Filter) => Nodes(Model, node => {
                if (!node.HasExtradata) node.Extradata = Enumerable.Repeat(.01f, node.Vertices.Count).ToList();
                if (Previous) PreviousMeshAppearance.AddWindValues(node.Vertices, node.Colors, node.Extradata, Filter);
                else MeshOperations.AddWindValues(node.Vertices, node.Colors, node.Extradata, Filter);
            });
            void Color(Vector4 From, Vector4 To) => Nodes(Model, node => {
                if (Previous) PreviousMeshAppearance.ColorMesh(node.Colors, From, To);
                else MeshOperations.ColorMesh(node.Colors, From, To);
            });
            Wind(AssetManager.ColorCode1); Wind(AssetManager.ColorCode2);
            Color(AssetManager.ColorCode0, Wood);
            if (Kind == "dead") Wind(-Vector4.One);
            else Color(AssetManager.ColorCode1, Leaf * (Kind == "pine" ? .6f : .8f));
            Nodes(Model, node => {
                if (Previous) PreviousMeshAppearance.GraduateColor(node.Vertices, node.Colors, Vector3.UnitY);
                else MeshOperations.GraduateColor(node.Vertices, node.Colors, Vector3.UnitY);
            });
        }

        private static void FernAppearance(NativeVertexData Mesh, bool Previous, Vector4 Color)
        {
            if (!Mesh.HasExtradata) Mesh.Extradata.Set(.01f, Mesh.Vertices.Count);
            if (Previous)
            {
                PreviousMeshAppearance.AddWindValues(Mesh.Vertices, Mesh.Colors, Mesh.Extradata);
                PreviousMeshAppearance.PaintMesh(Mesh.Colors, Color);
                PreviousMeshAppearance.GraduateColor(Mesh.Vertices, Mesh.Colors, Vector3.UnitY);
            }
            else
            {
                MeshOperations.AddWindValues(Mesh.Vertices, Mesh.Colors, Mesh.Extradata);
                MeshOperations.PaintMesh(Mesh.Colors, Color);
                MeshOperations.GraduateColor(Mesh.Vertices, Mesh.Colors, Vector3.UnitY);
            }
        }

        [TestCase("pine")] [TestCase("oak")] [TestCase("dead")] [TestCase("fern")]
        public void RealAssetPreparationMatchesFrozenOperationsAndProductionTreeDesigns(string Kind)
        {
            var model = Asset(Kind);
            using var arena = new ResizableHeapAllocator(Allocator.Megabyte * 16, 128);
            for (var palette = 0; palette < 8; palette++)
            {
                var wood = new Vector4(.3f + palette * .03f, .2f, .1f, 1); var leaf = new Vector4(.1f, .5f + palette * .02f, .3f, 1);
                if (Kind == "fern")
                {
                    var old = model.NativeClone(arena); var current = model.NativeClone(arena);
                    FernAppearance(old, true, leaf); FernAppearance(current, false, leaf);
                    Bits(old.Colors, current.Colors); Bits(old.Extradata, current.Extradata);
                    Bits(old.Vertices, current.Vertices); Bits(old.Indices, current.Indices);
                    old.Dispose(); current.Dispose();
                    continue;
                }
                var reference = model.Clone(); var actual = model.Clone(); var production = model.Clone();
                TreeAppearance(reference, Kind, true, wood, leaf); TreeAppearance(actual, Kind, false, wood, leaf);
                production.AddWindValues(AssetManager.ColorCode1); production.AddWindValues(AssetManager.ColorCode2);
                TreeDesign design = Kind == "pine" ? new PineDesign() : Kind == "oak" ? new OakDesign() : new DeadTreeDesign();
                design.Paint(production, wood, leaf); production.GraduateColor(Vector3.UnitY);
                void Compare(VertexData A, VertexData B)
                {
                    Bits(A.Colors, B.Colors); Bits(A.Extradata, B.Extradata); Bits(A.Vertices, B.Vertices);
                    Bits(A.Normals, B.Normals); Bits(A.Indices, B.Indices);
                    if (A.HasLod)
                        foreach (var lod in new[] { 2, 4, 8 })
                            if (A.Get(lod, false) is { } child) Compare(child, B.Get(lod, false));
                }
                Compare(reference, actual); Compare(reference, production);
            }
            Assert.IsTrue(arena.IsEmpty);
        }

        private static CacheProvider Cache()
        {
            var cache = new CacheProvider();
            typeof(CacheProvider).GetField("<CachedColors>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(cache, new Dictionary<object, List<Vector4>>());
            typeof(CacheProvider).GetField("<CachedExtradata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(cache, new Dictionary<object, List<float>>());
            return cache;
        }

        [TestCase("pine")] [TestCase("oak")] [TestCase("dead")] [TestCase("fern")]
        public void MeasureRealAssetAppearancePreparation(string Kind)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_MESH_APPEARANCE_BENCHMARK") != "1") Assert.Ignore("Opt-in real mesh appearance preparation benchmark");
            var provider = CacheManager.Provider; CacheManager.Provider = Cache();
            try
            {
                var model = Asset(Kind); var vertices = 0; Nodes(model, node => vertices += node.Vertices.Count);
                var count = Kind == "fern" ? 128 : 32;
                using var arena = new HeapAllocator(Allocator.Megabyte * 16);
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                var output = new InstanceData[count];
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 4 + order) % 2;
                    var allocated = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var instance = 0; instance < count; instance++)
                    {
                        var wood = new Vector4(.3f + instance % 4 * .03f, .2f, .1f, 1);
                        var leaf = new Vector4(.1f, .5f + instance % 4 * .02f, .3f, 1);
                        var transform = Matrix4x4.CreateScale(1.5f) * Matrix4x4.CreateTranslation(instance, 3, 5);
                        if (Kind == "fern")
                        {
                            var clone = model.NativeClone(arena); FernAppearance(clone, variant == 0, leaf);
                            var item = new InstanceData { OriginalMesh = model, Colors = clone.Colors, ExtraData = clone.Extradata, TransMatrix = transform };
                            CacheManager.Check(item); output[instance] = item; clone.Dispose();
                        }
                        else
                        {
                            var clone = model.Clone(); TreeAppearance(clone, Kind, variant == 0, wood, leaf);
                            var item = clone.ToInstanceData(transform); item.CanSimplifyProgramatically = false; output[instance] = item;
                        }
                    }
                    var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    if (sample >= 0) { times[variant][sample] = elapsed; bytes[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - allocated; }
                }
                var ratios = new double[15]; for (var i = 0; i < ratios.Length; i++) ratios[i] = times[0][i] / times[1][i];
                Array.Sort(times[0]); Array.Sort(times[1]); Array.Sort(bytes[0]); Array.Sort(bytes[1]); Array.Sort(ratios);
                TestContext.Progress.WriteLine($"MESH_APPEARANCE_PREP_BENCH kind={Kind} instances={count} vertices_per_instance={vertices} previous_ms={times[0][7]:F6} current_ms={times[1][7]:F6} paired_speedup={ratios[7]:F4} previous_bytes={bytes[0][7]} current_bytes={bytes[1][7]}");
                Assert.IsTrue(arena.IsEmpty); GC.KeepAlive(output);
            }
            finally { CacheManager.Provider = provider; }
        }
    }
}
