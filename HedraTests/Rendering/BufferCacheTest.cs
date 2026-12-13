using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Windowing;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class BufferCacheTest
    {
        private IGLProvider _previousProvider;
        private bool _testing;
        private RecordingProvider _provider;
        private BufferTarget _boundTarget;
        private uint _boundBuffer;

        private sealed class RecordingProvider : DummyGLProvider
        {
            private uint _next;
            public bool Record;
            public readonly Dictionary<uint, byte[]> Contents = new Dictionary<uint, byte[]>();
            public readonly List<uint> Deleted = new List<uint>();
            private uint _bound;
            public override void GenBuffers(int Count, out uint Id) => Id = ++_next;
            public override void BindBuffer(BufferTarget Target, uint Id) => _bound = Id;
            public override void BufferData(BufferTarget Target, IntPtr Size, IntPtr Data, BufferUsageHint Hint)
            {
                if (Record) Contents[_bound] = new byte[(int)Size];
            }
            public override void BufferSubData<T>(BufferTarget Target, IntPtr Offset, IntPtr Size, T[] Data)
            {
                if (Record) MemoryMarshal.AsBytes(Data.AsSpan()).Slice(0, (int)Size).CopyTo(Contents[_bound].AsSpan((int)Offset));
            }
            public override void DeleteBuffers(int Count, ref uint Id)
            {
                if (Record) { Deleted.Add(Id); Contents.Remove(Id); }
            }
        }

        [SetUp]
        public void Setup()
        {
            _previousProvider = Renderer.Provider; _testing = GameSettings.TestingMode;
            _boundTarget = Renderer.BufferHandler.Target; _boundBuffer = Renderer.VBOBound;
            GameSettings.TestingMode = true;
            Renderer.Provider = _provider = new RecordingProvider();
            VBOCache.Clear(); LegacyVBOCache.Clear();
        }

        [TearDown]
        public void Cleanup()
        {
            VBOCache.Clear(); LegacyVBOCache.Clear();
            Renderer.Provider = _previousProvider;
            if (_previousProvider != null && _boundTarget != 0) Renderer.BindBuffer(_boundTarget, _boundBuffer);
            GameSettings.TestingMode = _testing;
        }

        private static Func<T[], int, VertexAttribPointerType, BufferTarget, BufferUsageHint, string> Hash<T>(bool Legacy)
        {
            var type = Legacy ? typeof(LegacyVBOCache) : typeof(VBOCache);
            var method = type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == "Hash" && m.IsGenericMethodDefinition).MakeGenericMethod(typeof(T));
            return (Func<T[], int, VertexAttribPointerType, BufferTarget, BufferUsageHint, string>)method.CreateDelegate(typeof(Func<T[], int, VertexAttribPointerType, BufferTarget, BufferUsageHint, string>));
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct CustomVertex
        {
            public float Position;
            [MarshalAs(UnmanagedType.U1)] public bool Visible;
            public ushort Material;
        }

        [Test]
        public void BufferKeysMatchMarshaledPayloadAndEveryUploadSetting()
        {
            var nan = BitConverter.Int32BitsToSingle(0x7fc01234);
            void Check<T>(T[] Values)
            {
                var hash = Hash<T>(false);
                foreach (var (extra, pointer, target, hint) in new[] {
                    (0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                    (4096, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                    (0, VertexAttribPointerType.UnsignedInt, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                    (0, VertexAttribPointerType.Float, BufferTarget.ElementArrayBuffer, BufferUsageHint.StaticDraw),
                    (0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw) })
                {
                    var size = Values.Length == 0 ? 0 : Marshal.SizeOf(Values[0]);
                    var payload = new byte[size * Values.Length + 16];
                    if (size != 0)
                    {
                        var pointerToValue = Marshal.AllocHGlobal(size);
                        try
                        {
                            for (var i = 0; i < Values.Length; i++)
                            {
                                Marshal.StructureToPtr(Values[i], pointerToValue, false);
                                Marshal.Copy(pointerToValue, payload, i * size, size);
                            }
                        }
                        finally { Marshal.FreeHGlobal(pointerToValue); }
                    }
                    var storage = size * Values.Length + extra;
                    Buffer.BlockCopy(new[] { storage, (int)pointer, (int)target, (int)hint }, 0, payload, payload.Length - 16, 16);
                    var expected = Convert.ToHexString(SHA256.HashData(payload));
                    Assert.AreEqual(expected, hash(Values, storage, pointer, target, hint), typeof(T).Name);
                }
            }
            Check(Array.Empty<Vector3>()); Check(Array.Empty<CustomVertex>());
            Check(new[] { -0f, nan, float.PositiveInfinity, float.NegativeInfinity, float.Epsilon, 1.234f });
            Check(new[] { -0d, double.NaN, double.Epsilon, 2.345d });
            Check(new[] { new Vector2(-0f, nan), new Vector2(.25f, -73) });
            Check(new[] { new Vector3(1, -0f, nan), new Vector3(-1, float.Epsilon, 3) });
            Check(new[] { new Vector4(1, nan, -0f, 4) });
            Check(new[] { Matrix4x4.CreateRotationX(.13f) * Matrix4x4.CreateTranslation(1, 2, 3) });
            Check(new[] { new Quaternion(nan, -0f, 1, 2) });
            Check(new[] { int.MinValue, -3, 7, int.MaxValue }); Check(new[] { 0u, 15u, uint.MaxValue });
            Check(new short[] { short.MinValue, 3, short.MaxValue }); Check(new ushort[] { 0, 2, ushort.MaxValue });
            Check(new[] { long.MinValue, 3, long.MaxValue }); Check(new[] { 0ul, 3ul, ulong.MaxValue });
            Check(new byte[] { 0, 3, 255 }); Check(new sbyte[] { -128, 1, 127 });
            Check(new[] { (IntPtr)(-7), IntPtr.Zero, (IntPtr)13 }); Check(new[] { UIntPtr.Zero, (UIntPtr)13u });
            Check(new[] { false, true, false }); Check(new[] { 'A', 'Z', '!' });
            Check(new[] { new CustomVertex { Position = nan, Visible = true, Material = 37 } });
        }

        [Test]
        public void UnusedPoolBytesCannotChangeKeysOrBufferSharing()
        {
            _provider.Record = true;
            var data = Enumerable.Range(0, 65).Select(i => new Vector3(i, -i, i * .25f)).ToArray();
            void Poison(byte Value)
            {
                var rented = ArrayPool<byte>.Shared.Rent(data.Length * 12 + 16);
                Assert.Greater(rented.Length, data.Length * 12 + 16, "Exercise unused pool capacity");
                Array.Fill(rented, Value); ArrayPool<byte>.Shared.Return(rented);
            }
            Poison(0xA5);
            VBOCache.Create(data, data.Length * 12, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, out var first);
            Poison(0x5A);
            Assert.IsTrue(VBOCache.Exists(data.ToArray(), data.Length * 12, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, out var second));
            Assert.AreEqual(first, second);
            VBOCache.Delete(ref first); Assert.AreEqual(0, _provider.Deleted.Count);
            VBOCache.Delete(ref second); Assert.AreEqual(1, _provider.Deleted.Count);
            Assert.AreEqual(0, VBOCache.CachedVBOs);
        }

        [Test]
        public void BitAndMetadataChangesCannotAliasDifferentBuffers()
        {
            var hash = Hash<float>(false);
            string Key(float Value) => hash(new[] { Value }, 4, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw);
            Assert.AreNotEqual(Key(0f), Key(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000))));
            Assert.AreNotEqual(Key(BitConverter.Int32BitsToSingle(0x7fc01234)), Key(BitConverter.Int32BitsToSingle(0x7fc05678)));
            var data = new[] { 1f };
            var keys = new[] {
                hash(data, 4, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                hash(data, 8, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                hash(data, 4, VertexAttribPointerType.UnsignedInt, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw),
                hash(data, 4, VertexAttribPointerType.Float, BufferTarget.ElementArrayBuffer, BufferUsageHint.StaticDraw),
                hash(data, 4, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw) };
            Assert.AreEqual(keys.Length, keys.Distinct().Count());
        }

        [Test]
        public void VboCopyOnWritePreservesSharedBytesAndRaisesIdChangedOnce()
        {
            _provider.Record = true;
            var values = Enumerable.Range(0, 5).Select(i => new Vector3(i, -i, i * .3f)).ToArray();
            using var first = new VBO<Vector3>(values, 60, VertexAttribPointerType.Float);
            using var second = new VBO<Vector3>(values.ToArray(), 60, VertexAttribPointerType.Float);
            Assert.AreEqual(first.Id, second.Id);
            var shared = second.Id; var changes = 0; first.IdChanged += () => changes++;
            first.Update(new[] { new Vector3(4, 5, 6) }, 512);
            Assert.AreNotEqual(shared, first.Id); Assert.AreEqual(1, changes);
            Assert.AreEqual(1, first.Count); Assert.AreEqual(512, first.SizeInBytes);
            CollectionAssert.AreEqual(MemoryMarshal.AsBytes(values.AsSpan()).ToArray(), _provider.Contents[shared]);
            first.Update(new[] { new Vector3(7, 8, 9) }, 512);
            Assert.AreEqual(1, changes, "Unique buffers update in place after leaving the content cache");
            first.Dispose(); second.Dispose(); Executer.Update();
            Assert.AreEqual(2, _provider.Deleted.Count); Assert.AreEqual(0, VBOCache.CachedVBOs);
            VBOCache.Create(values, 60, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, out var fresh);
            Assert.AreNotEqual(shared, fresh); VBOCache.Delete(ref fresh);
        }

        private static uint Acquire<T>(bool Legacy, T[] Values, VertexAttribPointerType Type = VertexAttribPointerType.Float, BufferTarget Target = BufferTarget.ArrayBuffer) where T : unmanaged
        {
            var bytes = Values.Length * Marshal.SizeOf<T>();
            uint id;
            if (Legacy)
            {
                if (!LegacyVBOCache.Exists(Values, bytes, Type, Target, BufferUsageHint.StaticDraw, out id))
                    LegacyVBOCache.Create(Values, bytes, Type, Target, BufferUsageHint.StaticDraw, out id);
            }
            else id = VBOCache.Acquire(Values, bytes, Type, Target, BufferUsageHint.StaticDraw);
            return id;
        }

        [Test]
        public void MixedCacheLifecyclesMatchReferenceSharingAndBytes()
        {
            _provider.Record = true;
            var slots = new List<(uint Original, uint Current, Vector3[] Values)>();
            var random = new Random(78191);
            Vector3[] Values(int Value) => Enumerable.Range(0, 4).Select(i => new Vector3(Value, i * .13f, -i)).ToArray();
            void Remove(int Index)
            {
                var slot = slots[Index]; var a = slot.Original; var b = slot.Current;
                LegacyVBOCache.Delete(ref a); VBOCache.Delete(ref b); slots.RemoveAt(Index);
            }
            for (var step = 0; step < 400; step++)
            {
                var operation = random.Next(3);
                if (slots.Count == 0 || operation == 0 && slots.Count < 64)
                {
                    var values = Values(random.Next(12));
                    slots.Add((Acquire(true, values), Acquire(false, values), values));
                }
                else if (operation == 1)
                {
                    var index = random.Next(slots.Count); var slot = slots[index];
                    var values = Values(random.Next(12));
                    var a = slot.Original; var b = slot.Current;
                    LegacyVBOCache.Update(values, 48, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref a);
                    VBOCache.Update(values, 48, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref b);
                    slots[index] = (a, b, values);
                }
                else Remove(random.Next(slots.Count));
                foreach (var slot in slots)
                {
                    var expected = MemoryMarshal.AsBytes(slot.Values.AsSpan());
                    Assert.IsTrue(expected.SequenceEqual(_provider.Contents[slot.Original]), "Reference upload bytes");
                    Assert.IsTrue(expected.SequenceEqual(_provider.Contents[slot.Current]), "Current upload bytes");
                    foreach (var other in slots)
                        if ((slot.Original == other.Original) != (slot.Current == other.Current)) Assert.Fail("Sharing groups changed");
                }
                Assert.AreEqual(LegacyVBOCache.CachedVBOs, VBOCache.CachedVBOs);
                if (step % 131 == 0)
                {
                    while (slots.Count != 0) Remove(0);
                    Assert.AreEqual(0, _provider.Contents.Count);
                    VBOCache.Clear(); LegacyVBOCache.Clear();
                }
            }
            while (slots.Count != 0) Remove(0);
            Assert.AreEqual(0, _provider.Contents.Count);
            Assert.AreEqual(0, VBOCache.CachedVBOs); Assert.AreEqual(0, LegacyVBOCache.CachedVBOs);
        }

        private void WithNativeBuffers(Action<Silk.NET.OpenGL.GL> Action)
        {
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("Windowless CGL buffer check requires macOS");
            using var context = new HeadlessOpenGLContext();
            var provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
            typeof(GLProvider).GetField("_gl", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(provider, context.Api);
            Renderer.Provider = provider;
            try { Action(context.Api); Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, context.Api.GetError()); }
            finally { Renderer.BindBuffer(BufferTarget.CopyWriteBuffer, 0); Renderer.Provider = _provider; }
        }

        [Test]
        public void SharedAndUpdatedNativeBuffersRetainEveryUploadedByte()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_BUFFER_CACHE_CHECK") != "1") Assert.Ignore("Opt-in windowless native buffer check");
            WithNativeBuffers(gl =>
            {
                byte[] Read(uint Id, int Count)
                {
                    gl.BindBuffer(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, Id);
                    var bytes = new byte[Count];
                    fixed (byte* data = bytes) gl.GetBufferSubData(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, 0, (nuint)Count, data);
                    return bytes;
                }
                foreach (var legacy in new[] { true, false })
                {
                    var original = new[] { new Vector3(1, -0f, 3), new Vector3(4, 5, BitConverter.Int32BitsToSingle(0x7fc01234)) };
                    var changed = new[] { new Vector3(-7, 8, 9), new Vector3(10, 11, 12) };
                    uint first = 0, second = 0;
                    try
                    {
                        first = Acquire(legacy, original); second = Acquire(legacy, original.ToArray());
                        Assert.AreEqual(first, second);
                        if (legacy) LegacyVBOCache.Update(changed, 24, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref first);
                        else VBOCache.Update(changed, 24, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref first);
                        Assert.AreNotEqual(first, second);
                        CollectionAssert.AreEqual(MemoryMarshal.AsBytes(original.AsSpan()).ToArray(), Read(second, 24));
                        CollectionAssert.AreEqual(MemoryMarshal.AsBytes(changed.AsSpan()).ToArray(), Read(first, 24));
                        if (legacy) LegacyVBOCache.Update(original, 64, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref second);
                        else VBOCache.Update(original, 64, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw, ref second);
                        gl.BindBuffer(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, second);
                        gl.GetBufferParameter(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, Silk.NET.OpenGL.GLEnum.BufferSize, out int size);
                        Assert.AreEqual(64, size);
                        CollectionAssert.AreEqual(MemoryMarshal.AsBytes(original.AsSpan()).ToArray(), Read(second, 24));
                    }
                    finally
                    {
                        if (legacy) { LegacyVBOCache.Delete(ref first); LegacyVBOCache.Delete(ref second); }
                        else { VBOCache.Delete(ref first); VBOCache.Delete(ref second); }
                    }
                }
                TestContext.Progress.WriteLine($"GL_BUFFER_CACHE_CHECK shared_and_copy_on_write=true signed_zero_and_nan=true identical_bytes=true renderer={gl.GetStringS(Silk.NET.OpenGL.StringName.Renderer)}");
            });
        }

        [TestCase(false, 256)]
        [TestCase(false, 16384)]
        [TestCase(true, 256)]
        [TestCase(true, 16384)]
        public void MeasureMeshBufferCreation(bool Native, int Vertices)
        {
            if (Environment.GetEnvironmentVariable(Native ? "HEDRA_GL_BUFFER_CACHE_BENCHMARK" : "HEDRA_BUFFER_CACHE_BENCHMARK") != "1") Assert.Ignore("Opt-in complete mesh-buffer creation CPU benchmark");
            var positions = Enumerable.Range(0, 3).Select(mesh => Enumerable.Range(0, Vertices).Select(i => new Vector3(mesh, i * .13f, -i)).ToArray()).ToArray();
            var normals = Enumerable.Range(0, 3).Select(mesh => Enumerable.Range(0, Vertices).Select(i => new Vector3(mesh * .1f, 1, i % 3 * .1f)).ToArray()).ToArray();
            var colors = Enumerable.Range(0, 3).Select(mesh => Enumerable.Range(0, Vertices).Select(i => new Vector4(mesh * .25f, i % 5 * .2f, .5f, 1)).ToArray()).ToArray();
            var indices = Enumerable.Range(0, Vertices).Select(i => (uint)i).ToArray();
            void Measure(Silk.NET.OpenGL.GL Gl)
            {
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                var ids = new uint[12]; var live = new int[2]; const int iterations = 4;
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + order + 4) % 2; var legacy = variant == 0;
                    Gl?.Finish(); var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var iteration = 0; iteration < iterations; iteration++)
                    {
                        for (var mesh = 0; mesh < 3; mesh++)
                        {
                            ids[mesh * 4] = Acquire(legacy, positions[mesh]); ids[mesh * 4 + 1] = Acquire(legacy, normals[mesh]);
                            ids[mesh * 4 + 2] = Acquire(legacy, colors[mesh]); ids[mesh * 4 + 3] = Acquire(legacy, indices, VertexAttribPointerType.UnsignedInt, BufferTarget.ElementArrayBuffer);
                        }
                        live[variant] = legacy ? LegacyVBOCache.CachedVBOs : VBOCache.CachedVBOs;
                        for (var i = 0; i < ids.Length; i++) { if (legacy) LegacyVBOCache.Delete(ref ids[i]); else VBOCache.Delete(ref ids[i]); }
                    }
                    if (sample >= 0)
                    {
                        times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / iterations;
                        bytes[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
                    }
                    Gl?.Finish();
                }
                foreach (var valuesToSort in times) Array.Sort(valuesToSort);
                Assert.AreEqual(0, VBOCache.CachedVBOs); Assert.AreEqual(0, LegacyVBOCache.CachedVBOs);
                TestContext.Progress.WriteLine($"MESH_BUFFER_BENCH native={Native} vertices={Vertices} meshes=3 original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} original_bytes={bytes[0].Average():F0} optimized_bytes={bytes[1].Average():F0} original_buffers={live[0]} optimized_buffers={live[1]} draws=0");
            }
            if (Native) WithNativeBuffers(Measure); else Measure(null);
        }

        [TestCase(0)]
        [TestCase(256)]
        [TestCase(16384)]
        public void MeasureBufferHashing(int Count)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BUFFER_CACHE_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU buffer hash benchmark");
            var values = Enumerable.Range(0, Count).Select(i => new Vector3(i * .13f, -i, i % 17)).ToArray();
            var hashes = new[] { Hash<Vector3>(true), Hash<Vector3>(false) };
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
            const int iterations = 16;
            var result = "";
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 4) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < iterations; i++) result = hashes[variant](values, Count * 12, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw);
                if (sample < 0) continue;
                times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / iterations;
                bytes[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
            }
            foreach (var valuesToSort in times) Array.Sort(valuesToSort);
            GC.KeepAlive(result);
            TestContext.Progress.WriteLine($"BUFFER_HASH_BENCH vectors={Count} original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} original_bytes={bytes[0].Average():F0} optimized_bytes={bytes[1].Average():F0}");
        }

        [TestCase(false, 128)]
        [TestCase(false, 2048)]
        [TestCase(true, 2048)]
        public void MeasureCachedBufferRelease(bool Update, int Count)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_BUFFER_CACHE_BENCHMARK") != "1") Assert.Ignore("Opt-in buffer cache lifecycle CPU benchmark");
            var times = new[] { new double[15], new double[15] };
            var ids = new uint[Count]; var empty = Array.Empty<float>();
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 4) % 2;
                for (var i = 0; i < Count; i++)
                {
                    if (variant == 0) LegacyVBOCache.Create(empty, i + 16, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw, out ids[i]);
                    else VBOCache.Create(empty, i + 16, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw, out ids[i]);
                }
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < Count; i++)
                {
                    if (Update)
                    {
                        if (variant == 0) LegacyVBOCache.Update(empty, i + 16, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw, ref ids[i]);
                        else VBOCache.Update(empty, i + 16, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw, ref ids[i]);
                    }
                    else if (variant == 0) LegacyVBOCache.Delete(ref ids[i]);
                    else VBOCache.Delete(ref ids[i]);
                }
                if (sample >= 0) times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                if (Update) for (var i = 0; i < Count; i++) { if (variant == 0) LegacyVBOCache.Delete(ref ids[i]); else VBOCache.Delete(ref ids[i]); }
                Assert.AreEqual(0, VBOCache.CachedVBOs); Assert.AreEqual(0, LegacyVBOCache.CachedVBOs);
            }
            foreach (var valuesToSort in times) Array.Sort(valuesToSort);
            TestContext.Progress.WriteLine($"BUFFER_LIFECYCLE_BENCH buffers={Count} update={Update} original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} backend=managed_noop");
        }
    }
}
