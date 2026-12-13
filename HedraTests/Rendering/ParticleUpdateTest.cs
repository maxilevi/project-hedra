using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Hedra;
using Hedra.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Particles;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Moq;
using NUnit.Framework;
using LegacyTime = HedraTests.Core.LegacyTime;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class ParticleUpdateTest
    {
        private IGLProvider _oldProvider;
        private IAssetProvider _oldAssets;
        private bool _testing, _paused;
        private float _delta;
        private Random _rng;
        private RecordingProvider _provider;

        private sealed class RecordingProvider : DummyGLProvider
        {
            public bool Record, FailNext;
            private uint _bound;
            public readonly Dictionary<uint, byte[]> Contents = new Dictionary<uint, byte[]>();
            public readonly List<byte[]> Uploads = new List<byte[]>();
            public override void BindBuffer(BufferTarget Target, uint Id) => _bound = Id;
            public override void BufferData(BufferTarget Target, IntPtr Size, IntPtr Data, BufferUsageHint Hint)
            {
                if (Record) Contents[_bound] = new byte[(int)Size];
            }
            public override void BufferSubData<T>(BufferTarget Target, IntPtr Offset, IntPtr Size, T[] Data)
            {
                if (FailNext) { FailNext = false; throw new InvalidOperationException("Simulated particle upload failure"); }
                if (!Record) return;
                var bytes = MemoryMarshal.AsBytes(Data.AsSpan()).Slice(0, (int)Size);
                bytes.CopyTo(Contents[_bound].AsSpan((int)Offset)); Uploads.Add(bytes.ToArray());
            }
            public override void DeleteBuffers(int Count, ref uint Id) => Contents.Remove(Id);
        }

        [SetUp]
        public void Setup()
        {
            _oldProvider = Renderer.Provider; _oldAssets = AssetManager.Provider;
            _testing = GameSettings.TestingMode; _paused = GameSettings.Paused; _rng = Utils.Rng;
            Time.RegisterThread(); _delta = Time.IndependentDeltaTime;
            GameSettings.TestingMode = true; GameSettings.Paused = false; Time.Set(1f / 90, false);
            LegacyTime.RegisterThread(); LegacyTime.Set(1f / 90, false);
            var assets = new Mock<IAssetProvider>(); assets.Setup(a => a.ReadShader(It.IsAny<string>())).Returns(string.Empty);
            AssetManager.Provider = assets.Object; Renderer.Provider = _provider = new RecordingProvider();
            RuntimeHelpers.RunClassConstructor(typeof(ParticleSystem).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(LegacyParticleSystem).TypeHandle);
            Executer.Clear(); VBOCache.Clear();
        }

        [TearDown]
        public void Cleanup()
        {
            Executer.Clear(); VBOCache.Clear();
            Renderer.Provider = _oldProvider; AssetManager.Provider = _oldAssets;
            Utils.Rng = _rng; GameSettings.TestingMode = _testing; GameSettings.Paused = _paused; Time.Set(_delta, false);
        }

        private sealed class Case : IDisposable
        {
            public readonly object System;
            public readonly List<Particle3D> Particles;
            public readonly VBO<Vector4> Buffer;
            private readonly ITickable _tick;
            private readonly Particle3D[] _seed, _instances;
            private readonly Type _type;
            public Case(bool Legacy, int Count, bool RandomRotation, bool PreviousClock = false)
            {
                _type = PreviousClock ? typeof(PreviousClockParticleSystem) : Legacy ? typeof(LegacyParticleSystem) : typeof(ParticleSystem);
                if (PreviousClock) RuntimeHelpers.RunClassConstructor(_type.TypeHandle);
                System = FormatterServices.GetUninitializedObject(_type);
                Particles = new List<Particle3D>(Count);
                _type.GetField("_lock", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(System, new object());
                _type.GetField("_particles", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(System, Particles);
                _type.GetProperty("HasMultipleOutputs").SetValue(System, true);
                _type.GetProperty("RandomRotation").SetValue(System, RandomRotation);
                Buffer = new VBO<Vector4>(Array.Empty<Vector4>(), 0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw);
                _type.GetField("_particleVbo", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(System, Buffer);
                _tick = (ITickable)System;
                _seed = Enumerable.Range(0, Count).Select(i => new Particle3D(new Vector3(i * .11f, 20, -i),
                    new Vector3(.3f, -.5f, .1f), new Vector3(i * .13f, i * .19f + .5f, -.75f),
                    new Vector4(i % 7 * .1f, .3f, .7f, i % 11 * .09f), new Vector3(1 + i * .001f, 2, 3), .5f, 30)).ToArray();
                _instances = _seed.Select(p => new Particle3D(p.Position, p.Velocity, p.Rotation, p.Color, p.Scale, p.GravityEffect, p.Lifetime)).ToArray();
                Reset(0);
            }
            public int UploadedCount => (int)_type.GetField("_particlesInMemory", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(System);
            public void MarkDisposed() => _type.GetField("<Disposed>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(System, true);
            public void Tick(float Delta = 1f / 90) => _tick.Update(Delta);
            public void Reset(int Pattern)
            {
                Particles.Clear();
                for (var i = 0; i < _instances.Length; i++)
                {
                    var seed = _seed[i]; var particle = _instances[i];
                    particle.Position = seed.Position; particle.Velocity = seed.Velocity; particle.Rotation = seed.Rotation;
                    particle.Color = seed.Color; particle.Scale = seed.Scale;
                    particle.Lifetime = Pattern == 2 || Pattern == 1 && i % 2 == 0 ? -.1f : seed.Lifetime;
                    Particles.Add(particle);
                }
            }
            public void Dispose() { Buffer.Dispose(); Executer.Update(); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SimulationAndUploadedRowsMatchOriginalAcrossTicks(bool RandomRotation)
        {
            _provider.Record = true;
            using var original = new Case(true, 129, RandomRotation);
            using var current = new Case(false, 129, RandomRotation);
            for (var pattern = 0; pattern < 3; pattern++)
            {
                original.Reset(pattern); current.Reset(pattern);
                for (var frame = 0; frame < 40; frame++)
                {
                    Utils.Rng = new Random(713 + frame); original.Tick(); var randomAfterOriginal = Utils.Rng.Next();
                    Utils.Rng = new Random(713 + frame); current.Tick(); Assert.AreEqual(randomAfterOriginal, Utils.Rng.Next());
                    AssertParticles(original.Particles, current.Particles);
                    Executer.Update();
                    // The reference keeps its last upload after every particle dies (ghost
                    // instances on the next Emit); the current system clears it.
                    Assert.AreEqual(original.Particles.Count == 0 ? 0 : original.UploadedCount, current.UploadedCount);
                    if (original.Particles.Count != 0)
                    {
                        CollectionAssert.AreEqual(_provider.Contents[original.Buffer.Id], _provider.Contents[current.Buffer.Id]);
                        Assert.AreEqual(current.Particles.Count * 5, current.Buffer.Count);
                        Assert.AreEqual(current.Particles.Count * 80, current.Buffer.SizeInBytes);
                    }
                }
            }
        }

        private static void AssertParticles(List<Particle3D> Original, List<Particle3D> Current)
        {
            Assert.AreEqual(Original.Count, Current.Count);
            for (var i = 0; i < Original.Count; i++)
            {
                var a = Original[i]; var b = Current[i];
                Bits(a.Position, b.Position); Bits(a.Velocity, b.Velocity); Bits(a.Rotation, b.Rotation);
                Bits(a.Scale, b.Scale); Bits(a.Color, b.Color); Bits(a.Lifetime, b.Lifetime);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CachedClockPreservesSimulationRandomDrawsAndUploadedRows(bool RandomRotation)
        {
            _provider.Record = true;
            using var previous = new Case(false, 129, RandomRotation, true);
            using var current = new Case(false, 129, RandomRotation);
            foreach (var pattern in new[] { 0, 1, 2 })
            {
                previous.Reset(pattern); current.Reset(pattern);
                for (var frame = 0; frame < 40; frame++)
                {
                    GameSettings.Paused = frame % 9 == 0;
                    var delta = frame % 7 == 0 ? .2f : frame % 3 == 0 ? 0f : 1f / 144;
                    Time.Set(delta, false); LegacyTime.Set(delta, false);
                    Utils.Rng = new Random(713 + frame); previous.Tick(); var next = Utils.Rng.Next();
                    Utils.Rng = new Random(713 + frame); current.Tick(); Assert.AreEqual(next, Utils.Rng.Next());
                    AssertParticles(previous.Particles, current.Particles); Executer.Update();
                    Assert.AreEqual(previous.Particles.Count == 0 ? 0 : previous.UploadedCount, current.UploadedCount);
                    if (current.Particles.Count > 0)
                        CollectionAssert.AreEqual(_provider.Contents[previous.Buffer.Id], _provider.Contents[current.Buffer.Id]);
                }
            }
            TestContext.Progress.WriteLine($"TIME_PARTICLE_CHECK random_rotation={RandomRotation} ticks=120 identical_particles_rng_and_uploaded_bytes=true");
        }
        private static void Bits<T>(T Original, T Current) where T : unmanaged => Assert.IsTrue(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Original, 1))
                .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Current, 1))), typeof(T).Name);

        [Test]
        public void WorkerSnapshotsRemainIndependentUntilRenderThreadConsumesThem()
        {
            _provider.Record = true;
            using var original = new Case(true, 65, false);
            using var current = new Case(false, 65, false);
            for (var frame = 0; frame < 24; frame++) { original.Tick(); Executer.Update(); }
            var expected = _provider.Uploads.ToArray(); _provider.Uploads.Clear();
            Task.Run(() => { for (var frame = 0; frame < 24; frame++) current.Tick(); }).GetAwaiter().GetResult();
            Assert.AreEqual(0, _provider.Uploads.Count, "Worker simulation must not upload on the worker");
            Executer.Update(); Assert.AreEqual(expected.Length, _provider.Uploads.Count);
            for (var i = 0; i < expected.Length; i++) CollectionAssert.AreEqual(expected[i], _provider.Uploads[i]);
            AssertParticles(original.Particles, current.Particles);
        }

        [Test]
        public void FailedUploadsKeepTheirSnapshotAndCompletedUploadsCannotReplayReturnedArrays()
        {
            _provider.Record = true;
            using var original = new Case(true, 3, false);
            using var current = new Case(false, 3, false);
            original.Tick(); Executer.Update(); current.Tick(); Executer.Update();
            original.Tick(); Executer.Update(); var expected = _provider.Contents[original.Buffer.Id].ToArray();
            current.Tick(); _provider.FailNext = true;
            Assert.Throws<InvalidOperationException>(() => Executer.Update());
            Poison(); Executer.Update();
            CollectionAssert.AreEqual(expected, _provider.Contents[current.Buffer.Id]);

            current.Tick(); var fail = true;
            Executer.ExecuteOnMainThread(() => { if (fail) { fail = false; throw new InvalidOperationException("Later queued work failed"); } });
            Assert.Throws<InvalidOperationException>(() => Executer.Update());
            expected = _provider.Contents[current.Buffer.Id].ToArray(); var uploads = _provider.Uploads.Count;
            Poison(); Executer.Update();
            Assert.AreEqual(uploads, _provider.Uploads.Count, "Completed pooled work must become a no-op on queue replay");
            CollectionAssert.AreEqual(expected, _provider.Contents[current.Buffer.Id]);
            void Poison()
            {
                var array = ArrayPool<Vector4>.Shared.Rent(15); Array.Fill(array, new Vector4(-999)); ArrayPool<Vector4>.Shared.Return(array);
            }
        }

        [Test]
        public void DisposedAndClearedQueuedWorkDoesNotBlockLaterUploads()
        {
            _provider.Record = true;
            using var disposed = new Case(false, 9, false);
            disposed.Tick(); disposed.MarkDisposed(); Executer.Update(); Assert.AreEqual(0, _provider.Uploads.Count);
            using var active = new Case(false, 9, false);
            active.Tick(); Executer.Flush(); active.Tick(); Executer.Update();
            Assert.AreEqual(1, _provider.Uploads.Count); Assert.AreEqual(9, active.UploadedCount);
            active.Tick(); Executer.Clear(); active.Tick(); Executer.Update();
            Assert.AreEqual(2, _provider.Uploads.Count); Assert.AreEqual(9, active.UploadedCount);
        }

        [Test]
        public void CountedBufferUpdatesIgnoreUnusedArrayCapacityAndValidateCounts()
        {
            _provider.Record = true;
            using var buffer = new VBO<Vector4>(Array.Empty<Vector4>(), 0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw);
            using var shared = new VBO<Vector4>(Array.Empty<Vector4>(), 0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer, BufferUsageHint.DynamicDraw);
            var values = Enumerable.Range(0, 17).Select(i => new Vector4(i, -i, .5f, 1)).ToArray();
            foreach (var count in new[] { 3, 17, 1, 0 })
            {
                buffer.Update(values, count, count * 16);
                Assert.AreEqual(count, buffer.Count); Assert.AreEqual(count * 16, buffer.SizeInBytes);
                CollectionAssert.AreEqual(MemoryMarshal.AsBytes(values.AsSpan(0, count)).ToArray(), _provider.Contents[buffer.Id]);
            }
            Assert.AreNotEqual(buffer.Id, shared.Id); Assert.AreEqual(0, shared.Count);
            var id = buffer.Id;
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Update(values, -1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Update(values, 18, 18 * 16));
            Assert.AreEqual(id, buffer.Id); Assert.AreEqual(0, buffer.Count);
        }

        private void WithNativeBuffers(Action<Silk.NET.OpenGL.GL> Action)
        {
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("Windowless CGL requires macOS");
            using var context = new HeadlessOpenGLContext();
            var provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
            typeof(GLProvider).GetField("_gl", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(provider, context.Api);
            Renderer.Provider = provider;
            try { Action(context.Api); Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, context.Api.GetError()); }
            finally { Renderer.BindBuffer(BufferTarget.CopyWriteBuffer, 0); Renderer.Provider = _provider; }
        }

        [Test]
        public void NativeParticleUploadsMatchOriginalWithoutUploadingPoolTails()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_PARTICLE_CHECK") != "1") Assert.Ignore("Opt-in native particle buffer check");
            WithNativeBuffers(gl =>
            {
                byte[] Read(VBO<Vector4> Buffer)
                {
                    gl.BindBuffer(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, Buffer.Id);
                    gl.GetBufferParameter(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, Silk.NET.OpenGL.GLEnum.BufferSize, out int size);
                    Assert.AreEqual(Buffer.SizeInBytes, size);
                    var bytes = new byte[size];
                    fixed (byte* data = bytes) if (size != 0) gl.GetBufferSubData(Silk.NET.OpenGL.BufferTargetARB.CopyReadBuffer, 0, (nuint)size, data);
                    return bytes;
                }
                using var original = new Case(true, 65, false); using var current = new Case(false, 65, false);
                for (var pattern = 0; pattern < 3; pattern++)
                {
                    original.Reset(pattern); current.Reset(pattern);
                    original.Tick(); current.Tick(); Executer.Update();
                    CollectionAssert.AreEqual(Read(original.Buffer), Read(current.Buffer));
                    Assert.AreEqual(original.Buffer.Count, current.Buffer.Count);
                }
                TestContext.Progress.WriteLine($"GL_PARTICLE_CHECK patterns=3 rows_and_sizes_identical=true renderer={gl.GetStringS(Silk.NET.OpenGL.StringName.Renderer)}");
            });
        }

        [TestCase(1000, 0)]
        [TestCase(15000, 0)]
        [TestCase(15000, 1)]
        [TestCase(15000, 2)]
        public void MeasureCompleteParticleTick(int Count, int Pattern)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_PARTICLE_BENCHMARK") != "1") Assert.Ignore("Opt-in particle simulation, packing, queue, and upload CPU benchmark");
            MeasureTicks(Count, Pattern, null);
        }

        [TestCase(15000, 0)]
        [TestCase(15000, 1)]
        public void MeasureNativeParticleTick(int Count, int Pattern)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_PARTICLE_BENCHMARK") != "1") Assert.Ignore("Opt-in native particle tick CPU benchmark; no draws");
            WithNativeBuffers(gl => MeasureTicks(Count, Pattern, gl));
        }

        private static void MeasureTicks(int Count, int Pattern, Silk.NET.OpenGL.GL Gl)
        {
            using var original = new Case(true, Count, true);
            using var current = new Case(false, Count, true);
            var cases = new[] { original, current };
            var times = new[] { new double[15], new double[15] }; var allocations = new[] { new long[15], new long[15] };
            for (var sample = -6; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 6) % 2;
                cases[variant].Reset(Pattern); Utils.Rng = new Random(123);
                Gl?.Finish();
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                cases[variant].Tick(); Executer.Update();
                if (sample >= 0)
                {
                    times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    allocations[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                Gl?.Finish();
            }
            foreach (var row in times) Array.Sort(row);
            TestContext.Progress.WriteLine($"PARTICLE_BENCH count={Count} pattern={Pattern} random_rotation=True original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} original_bytes={allocations[0].Average():F0} optimized_bytes={allocations[1].Average():F0} live={current.Particles.Count} backend={(Gl == null ? "managed_noop" : "native")} complete_tick=true draws=0");
        }

        [TestCase(15000, false)]
        [TestCase(15000, true)]
        public void MeasureCompleteParticleTickWithCachedClock(int Count, bool Native)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_TIME_BENCHMARK") != "1") Assert.Ignore("Opt-in particle tick comparison isolating clock lookup");
            void Measure(Silk.NET.OpenGL.GL Gl)
            {
                using var previous = new Case(false, Count, true, true);
                using var current = new Case(false, Count, true);
                var cases = new[] { previous, current };
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                for (var sample = -6; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + order + 6) % 2;
                    cases[variant].Reset(0); Utils.Rng = new Random(123); Gl?.Finish();
                    var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    cases[variant].Tick(); Executer.Update();
                    if (sample >= 0)
                    {
                        times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                        bytes[variant][sample] = GC.GetAllocatedBytesForCurrentThread() - before;
                    }
                    Gl?.Finish();
                }
                foreach (var row in times) Array.Sort(row);
                TestContext.Progress.WriteLine($"TIME_PARTICLE_BENCH count={Count} original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} original_bytes={bytes[0].Average():F0} optimized_bytes={bytes[1].Average():F0} backend={(Native ? "native" : "managed_noop")} complete_tick=true draws=0");
            }
            if (Native) WithNativeBuffers(Measure); else Measure(null);
        }
    }
}
