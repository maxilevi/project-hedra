using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.Rendering;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Rendering;
using NUnit.Framework;
using GameWindow = Hedra.Engine.Loader.Hedra;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class LightUploadTest
    {
        private IGLProvider _previousGl;
        private int _previousThread;
        private PointLight[] _previousLights;
        private Vector3 _previousColor;
        private LightSettings _previousData;
        private RecordingGl _gl;

        private sealed class RecordingGl : DummyGLProvider
        {
            public int Uploads;
            public bool Record = true;
            public readonly byte[] LastBytes = new byte[Marshal.SizeOf<LightSettings>()];
            public override void BufferSubData<T>(BufferTarget Target, IntPtr Start, IntPtr Size, ref T Data)
            {
                Uploads++;
                if (!Record) return;
                Assert.AreEqual((int)Size, LastBytes.Length);
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Data, 1)).CopyTo(LastBytes);
            }
        }

        private static readonly FieldInfo LightList = typeof(ShaderManager).GetField("PointLights", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo LastData = typeof(UBO<LightSettings>).GetField("_lastValue", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly PropertyInfo RenderThread = typeof(GameWindow).GetProperty(nameof(GameWindow.RenderingThreadId));
        private static System.Collections.Generic.List<PointLight> Lights => (System.Collections.Generic.List<PointLight>)LightList.GetValue(null);

        [SetUp]
        public void Setup()
        {
            _previousGl = Renderer.Provider;
            Renderer.Provider = _gl = new RecordingGl();
            _previousThread = GameWindow.RenderingThreadId;
            RenderThread.SetValue(null, Thread.CurrentThread.ManagedThreadId);
            _previousLights = ShaderManager.Lights;
            _previousColor = ShaderManager.LightColor;
            _previousData = (LightSettings)LastData.GetValue(ShaderManager.LightsUBO);
            Lights.Clear();
            LastData.SetValue(ShaderManager.LightsUBO, default(LightSettings));
        }

        [TearDown]
        public void Cleanup()
        {
            Lights.Clear(); Lights.AddRange(_previousLights);
            ShaderManager.SetLightColorInTheSameThread(_previousColor);
            LastData.SetValue(ShaderManager.LightsUBO, _previousData);
            RenderThread.SetValue(null, _previousThread);
            Renderer.Provider = _previousGl;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(31)]
        [TestCase(32)]
        public void PackedLightBufferMatchesOriginalBytes(int Count)
        {
            var lights = MakeLights(Count);
            var expected = new LegacyLightSettings(lights, new Vector3(.2f, .4f, .7f), new Vector3(-500, 800, 0), Count);
            var actual = new LightSettings(lights, expected.LightColor, expected.LightPosition, Count);
            Assert.AreEqual(Marshal.SizeOf<LegacyLightSettings>(), Marshal.SizeOf<LightSettings>());
            CollectionAssert.AreEqual(new ReadOnlySpan<byte>(expected.LightsData, 1024).ToArray(), new ReadOnlySpan<byte>(actual.LightsData, 1024).ToArray());
            Assert.AreEqual(expected.LightCount, actual.LightCount);
            Assert.AreEqual(expected.LightPosition, actual.LightPosition);
            Assert.AreEqual(expected.LightColor, actual.LightColor);
            var spanCopy = new LightSettings(lights.AsSpan(), expected.LightColor, expected.LightPosition, Count);
            Assert.IsTrue(actual.Equals(spanCopy));
        }

        [Test]
        public void EqualityMatchesOriginalForEveryLightByteAndHeaderField()
        {
            var values = MakeLights(32);
            var original = new LegacyLightSettings(values, Vector3.One, new Vector3(-500, 800, 0), 32);
            var current = new LightSettings(values, original.LightColor, original.LightPosition, 32);
            void Compare(LegacyLightSettings oldOther, LightSettings newOther)
            {
                Assert.AreEqual(original.Equals(oldOther), current.Equals(newOther));
                Assert.AreEqual(original.Equals(oldOther), current.Equals((object)newOther));
            }
            Compare(original, current);
            for (var offset = 0; offset < 1024; offset++)
            {
                var a = original; var b = current;
                a.LightsData[offset] ^= 0x80; b.LightsData[offset] ^= 0x80;
                Compare(a, b);
            }
            var oldChanged = original; var newChanged = current;
            oldChanged.LightCount--; newChanged.LightCount--; Compare(oldChanged, newChanged);
            foreach (var value in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            {
                oldChanged = original; newChanged = current;
                oldChanged.LightColor = newChanged.LightColor = new Vector3(value); Compare(oldChanged, newChanged);
                oldChanged = original; newChanged = current;
                oldChanged.LightPosition = newChanged.LightPosition = new Vector3(value); Compare(oldChanged, newChanged);
            }
            var globalNaN = new LightSettings(values, new Vector3(float.NaN), Vector3.Zero, 32);
            Assert.IsFalse(globalNaN.Equals(globalNaN), "Preserve the existing Vector3 operator equality semantics");
            Assert.IsFalse(current.Equals(null));
            Assert.Throws<InvalidCastException>(() => current.Equals((object)1));
            Assert.Throws<NullReferenceException>(() => new LightSettings((AlignedPointLight[])null, Vector3.One, Vector3.Zero, 0));
            Assert.Throws<ArgumentException>(() => new LightSettings(new AlignedPointLight[33], Vector3.One, Vector3.Zero, 33));
        }

        [Test]
        public void ManagerUploadsCurrentLightsAndClearsUnusedSlotsOnRemoval()
        {
            var lights = new PointLight[32];
            for (var i = 0; i < lights.Length; i++)
            {
                lights[i] = ShaderManager.GetAvailableLight(true);
                lights[i].Position = new Vector3(i, -i, .25f * i);
                lights[i].Color = new Vector3(.2f, .4f, .8f);
                lights[i].Radius = i + 3;
            }
            Assert.IsNull(ShaderManager.GetAvailableLight(true));
            ShaderManager.UpdateLight(lights[0]);
            AssertRecordedState();
            var count = _gl.Uploads;
            ShaderManager.UpdateLight(lights[0]);
            Assert.AreEqual(count, _gl.Uploads, "Unchanged data should skip the buffer upload");
            lights[9].Locked = false;
            ShaderManager.UpdateLight(lights[9]);
            Assert.AreEqual(31, ShaderManager.UsedLights);
            AssertRecordedState();
            foreach (var light in lights.Where(light => light.Locked)) { light.Locked = false; ShaderManager.UpdateLight(light); }
            Assert.AreEqual(0, ShaderManager.UsedLights);
            AssertRecordedState();
        }

        [Test]
        public void BackgroundUpdatesStillReadLatestStateWhenTheRenderQueueRuns()
        {
            Executer.Clear();
            try
            {
                var light = ShaderManager.GetAvailableLight(); light.Color = Vector3.One;
                Task.Run(() => ShaderManager.UpdateLight(light)).GetAwaiter().GetResult();
                Assert.AreEqual(0, _gl.Uploads, "Background work must not upload OpenGL state");
                light.Color = new Vector3(.25f, .5f, .75f);
                Executer.Update(); AssertRecordedState();
                var uploads = _gl.Uploads;
                Task.Run(() => { for (var i = 0; i < 32; i++) ShaderManager.UpdateLight(light); }).GetAwaiter().GetResult();
                light.Position = new Vector3(13, -7, 19);
                Executer.Update(); AssertRecordedState();
                Assert.AreEqual(uploads + 1, _gl.Uploads, "Queued duplicate states retain upload suppression");
                light.Locked = false;
                Task.Run(() => ShaderManager.UpdateLight(light)).GetAwaiter().GetResult();
                Assert.AreEqual(0, ShaderManager.UsedLights);
                Executer.Update(); AssertRecordedState();
            }
            finally { Executer.Clear(); }
        }

        [Test]
        public void ConcurrentReservationsRespectCapacityAndSnapshotOwnership()
        {
            Parallel.For(0, 128, _ => ShaderManager.GetAvailableLight());
            Assert.AreEqual(31, ShaderManager.UsedLights);
            var snapshot = ShaderManager.Lights;
            var reserved = ShaderManager.GetAvailableLight(true);
            Assert.NotNull(reserved); Assert.AreEqual(32, ShaderManager.UsedLights);
            Assert.IsNull(ShaderManager.GetAvailableLight(true));
            snapshot[0] = null;
            Assert.IsTrue(ShaderManager.Lights.All(light => light != null));
            ShaderManager.UpdateLight(reserved); AssertRecordedState();
        }

        [Test]
        public void GenericUniformBuffersRetainTheirOriginalEqualityRules()
        {
            _gl.Record = false;
            using var fog = new UBO<FogData>("testFog");
            using var objects = new UBO<ObjectMeshBufferData>("testObjects");
            void Compare<T>(UBO<T> buffer, T[] data) where T : unmanaged
            {
                var last = default(T);
                foreach (var value in data)
                {
                    var count = _gl.Uploads;
                    var same = value.Equals(last); // Original UBO predicate.
                    buffer.Update(value);
                    Assert.AreEqual(count + (same ? 0 : 1), _gl.Uploads, typeof(T).Name);
                    if (!same) last = value;
                }
            }
            Compare(fog, new[] { default(FogData), new FogData(1, 100, 720, Vector4.One, Vector4.Zero),
                new FogData(1, 100, 720, Vector4.One, Vector4.Zero), new FogData(float.NaN, -0f, 1, Vector4.One, Vector4.Zero),
                new FogData(float.NaN, 0f, 1, Vector4.One, Vector4.Zero), default(FogData) });
            Compare(objects, new[] { default(ObjectMeshBufferData), new ObjectMeshBufferData { Alpha = 1, Scale = Vector3.One },
                new ObjectMeshBufferData { Alpha = 1, Scale = Vector3.One }, new ObjectMeshBufferData { Alpha = float.NaN },
                new ObjectMeshBufferData { Alpha = float.NaN }, new ObjectMeshBufferData { Alpha = -0f } });
        }

        [Test]
        public void ObjectUniformEqualityMatchesFrozenOriginalForEveryByte()
        {
            var original = new ObjectMeshBufferData {
                Alpha = .75f, Scale = new Vector3(1, 2, 3), Position = new Vector3(-5, 7, 11),
                RotationMatrix = Matrix4x4.CreateRotationX(.25f), LocalRotationMatrix = Matrix4x4.CreateRotationY(.7f),
                TransformationMatrix = Matrix4x4.CreateScale(2), Tint = Vector4.One, BaseTint = new Vector4(.25f),
                PlayerPosition = new Vector3(3, 5, 7), IgnoreSSAO = 1, DitherFogTextureShadows = Vector4.One };
            LegacyObjectMeshBufferData Legacy(ObjectMeshBufferData value) => MemoryMarshal.Read<LegacyObjectMeshBufferData>(
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));
            void Compare(ObjectMeshBufferData other)
            {
                var expected = Legacy(original).Equals(Legacy(other));
                Assert.AreEqual(expected, original.Equals(other));
                Assert.AreEqual(expected, original.Equals((object)other));
            }
            Assert.AreEqual(Marshal.SizeOf<LegacyObjectMeshBufferData>(), Marshal.SizeOf<ObjectMeshBufferData>());
            Compare(original);
            for (var offset = 0; offset < Marshal.SizeOf<ObjectMeshBufferData>(); offset++)
            {
                var other = original;
                var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref other, 1));
                bytes[offset] ^= 0x80; Compare(other);
            }
            foreach (var value in new[] { 0f, -0f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            for (var offset = 0; offset < Marshal.SizeOf<ObjectMeshBufferData>(); offset += 4)
            {
                var other = original;
                var floats = MemoryMarshal.Cast<ObjectMeshBufferData, float>(MemoryMarshal.CreateSpan(ref other, 1));
                floats[offset / 4] = value; Compare(other);
            }
        }

        [Test]
        public void NativeUniformBufferReadbackMatchesOriginalPacking()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_LIGHT_CHECK") != "1") Assert.Ignore("Opt-in windowless OpenGL light-buffer check");
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("CGL requires macOS");
            using var context = new HeadlessOpenGLContext();
            var provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, context.Api);
            Renderer.Provider = provider;
            try
            {
                using var ubo = new UBO<LightSettings>("testLights");
                foreach (var count in new[] { 32, 31, 1, 0 })
                {
                    var values = MakeLights(count);
                    var color = new Vector3(.2f, .4f, .8f); var position = new Vector3(-500, 800, 0);
                    var expected = new LegacyLightSettings(values, color, position, count);
                    ubo.Update(new LightSettings(values, color, position, count));
                    var bytes = new byte[Marshal.SizeOf<LightSettings>()];
                    context.Api.BindBuffer(Silk.NET.OpenGL.BufferTargetARB.UniformBuffer, ubo.Id);
                    fixed (byte* target = bytes) context.Api.GetBufferSubData(Silk.NET.OpenGL.BufferTargetARB.UniformBuffer, 0, (nuint)bytes.Length, target);
                    var actual = MemoryMarshal.Read<LightSettings>(bytes);
                    CollectionAssert.AreEqual(new ReadOnlySpan<byte>(expected.LightsData, 1024).ToArray(), new ReadOnlySpan<byte>(actual.LightsData, 1024).ToArray());
                    Assert.AreEqual(count, actual.LightCount); Assert.AreEqual(color, actual.LightColor); Assert.AreEqual(position, actual.LightPosition);
                }
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, context.Api.GetError());
                TestContext.Progress.WriteLine($"GL_LIGHT_CHECK counts=32,31,1,0 buffer_bytes={Marshal.SizeOf<LightSettings>()} identical_light_bits=true renderer={context.Api.GetStringS(Silk.NET.OpenGL.StringName.Renderer)}");
            }
            finally { Renderer.Provider = _gl; }
        }

        [TestCase(0, false)]
        [TestCase(32, false)]
        [TestCase(32, true)]
        public void MeasureLightBufferUpdates(int Count, bool Unchanged)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_LIGHT_BENCHMARK") != "1") Assert.Ignore("Opt-in light-buffer CPU benchmark; recording backend");
            for (var i = 0; i < Count; i++)
            {
                var light = ShaderManager.GetAvailableLight(true);
                light.Position = new Vector3(i, i * .5f, -i); light.Color = Vector3.One; light.Radius = i + 3;
            }
            _gl.Record = false;
            var elapsed = new double[15]; var allocated = new long[15];
            const int updates = 256;
            var light0 = Count > 0 ? ShaderManager.Lights[0] : null;
            for (var iteration = -6; iteration < 15; iteration++)
            {
                _gl.Uploads = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var update = 0; update < updates; update++)
                {
                    var color = new Vector3(Unchanged ? .25f : (update & 1) * .5f);
                    if (light0 != null) { light0.Color = color; ShaderManager.UpdateLight(light0); }
                    else ShaderManager.SetLightColorInTheSameThread(color);
                }
                if (iteration < 0) continue;
                elapsed[iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / updates;
                allocated[iteration] = (GC.GetAllocatedBytesForCurrentThread() - before) / updates;
            }
            Array.Sort(elapsed);
            TestContext.Progress.WriteLine($"LIGHT_BENCH lights={Count} unchanged={Unchanged} median_update_ms={elapsed[7]:F6} allocated_per_update={allocated.Average():F0} uploads_per_sample={_gl.Uploads} backend=recording");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MeasureObjectUniformBufferUpdates(bool Unchanged)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_LIGHT_BENCHMARK") != "1") Assert.Ignore("Opt-in object UBO CPU benchmark; recording backend");
            _gl.Record = false;
            using var ubo = new UBO<ObjectMeshBufferData>("testObjects");
            var data = new ObjectMeshBufferData { RotationMatrix = Matrix4x4.Identity, LocalRotationMatrix = Matrix4x4.Identity,
                TransformationMatrix = Matrix4x4.Identity, Scale = Vector3.One, Position = new Vector3(1, 2, 3), Tint = Vector4.One, BaseTint = Vector4.One };
            var elapsed = new double[15]; var allocated = new long[15]; const int draws = 1024;
            for (var iteration = -6; iteration < 15; iteration++)
            {
                _gl.Uploads = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var draw = 0; draw < draws; draw++)
                {
                    data.Position.X = Unchanged ? 1 : draw & 1;
                    ubo.Update(data);
                }
                if (iteration < 0) continue;
                elapsed[iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                allocated[iteration] = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(elapsed);
            TestContext.Progress.WriteLine($"OBJECT_UBO_BENCH draws={draws} unchanged={Unchanged} median_ms={elapsed[7]:F6} allocated_per_sample={allocated.Average():F0} uploads_per_sample={_gl.Uploads} backend=recording");
        }

        private void AssertRecordedState()
        {
            var data = MemoryMarshal.Read<LightSettings>(_gl.LastBytes);
            var values = new AlignedPointLight[32]; var lights = ShaderManager.Lights;
            for (var i = 0; i < lights.Length; i++) values[i] = new AlignedPointLight(lights[i]);
            var expected = new LegacyLightSettings(values, ShaderManager.LightColor, new Vector3(-500, 800, 0), lights.Length);
            Assert.AreEqual(expected.LightCount, data.LightCount);
            Assert.AreEqual(expected.LightColor, data.LightColor);
            Assert.AreEqual(expected.LightPosition, data.LightPosition);
            CollectionAssert.AreEqual(new ReadOnlySpan<byte>(expected.LightsData, 1024).ToArray(), new ReadOnlySpan<byte>(data.LightsData, 1024).ToArray());
        }

        private static AlignedPointLight[] MakeLights(int Count)
        {
            var values = new AlignedPointLight[Count];
            for (var i = 0; i < Count; i++) values[i] = new AlignedPointLight(new PointLight {
                Position = new Vector3(i * .25f, -i, BitConverter.Int32BitsToSingle(unchecked((int)0x80000000))),
                Color = new Vector3(.2f, BitConverter.Int32BitsToSingle(0x7fc01234), float.PositiveInfinity), Radius = -i * .5f });
            var bytes = MemoryMarshal.AsBytes(values.AsSpan());
            for (var i = 0; i < Count; i++)
            for (var padding = 12; padding < 16; padding++) bytes[i * 32 + padding] = (byte)(i * 37 + padding);
            return values;
        }
    }
}
