using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Hedra.Engine.Rendering.Frustum;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public partial class FrustumCullingTest
    {
        private struct Bounds { public Vector3 Min, Max; }
        private static int[] Bits(Vector3[] Points) => Points.SelectMany(p => new[]
        {
            BitConverter.SingleToInt32Bits(p.X), BitConverter.SingleToInt32Bits(p.Y), BitConverter.SingleToInt32Bits(p.Z)
        }).ToArray();
        private static (Matrix4x4 Projection, Matrix4x4 View) Camera(int Mode)
        {
            var eye = Mode == 0 ? Vector3.Zero : new Vector3(731, 123, -492);
            var view = Matrix4x4.CreateLookAt(eye, eye + Vector3.Normalize(new Vector3(.3f, -.1f, -1)), Vector3.UnitY);
            var projection = Mode == 2 ? Matrix4x4.CreateOrthographic(500, 500, 1, 2000)
                : Matrix4x4.CreatePerspectiveFieldOfView(.9f, 16f / 9, 2, 2048);
            return (projection, view);
        }
        private static Bounds[] Boxes(int Count, int Distribution)
        {
            var random = new Random(947 + Distribution); var result = new Bounds[Count];
            for (var i = 0; i < Count; i++)
            {
                var center = Distribution == 0 ? new Vector3(random.Next(-1800, 1801), random.Next(-200, 401), random.Next(-1800, 1801))
                    : Distribution == 1 ? new Vector3(random.Next(-100, 101), random.Next(-100, 101), random.Next(-1200, -100))
                    : new Vector3(random.Next(-1800, 1801), random.Next(-100, 101), random.Next(500, 1801));
                var size = new Vector3(random.Next(1, 128), random.Next(1, 64), random.Next(1, 128));
                result[i] = new Bounds { Min = center - size, Max = center + size };
            }
            return result;
        }
        [Test]
        public void MixedBoxesMatchOriginalIndividually()
        {
            var (projection, view) = Camera(0);
            var actual = new BoundingFrustum(); var legacy = new LegacyBoundingFrustum();
            actual.SetMatrices(projection, view); legacy.SetMatrices(projection, view);
            var a = (Vector3[])typeof(BoundingFrustum).GetField("_corners", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(actual);
            var b = (Vector3[])typeof(LegacyBoundingFrustum).GetField("_corners", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(legacy);
            CollectionAssert.AreEqual(Bits(b), Bits(a));
            var boxes = Boxes(4096, 0);
            for (var i = 0; i < boxes.Length; i++)
            {
                var expected = legacy.Contains(ref boxes[i].Min, ref boxes[i].Max);
                var result = actual.Contains(ref boxes[i].Min, ref boxes[i].Max);
                Assert.AreEqual(expected, result, $"box={i} min={boxes[i].Min} max={boxes[i].Max}");
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void RandomBoundsAndMatrixChangesMatchOriginal(int Mode)
        {
            var actual = new BoundingFrustum(); var legacy = new LegacyBoundingFrustum();
            var random = new Random(127 + Mode);
            for (var camera = 0; camera < 12; camera++)
            {
                var (projection, view) = Camera(Mode);
                view *= Matrix4x4.CreateRotationY(camera * .37f) * Matrix4x4.CreateTranslation(camera * 21, -camera * 3, camera * 17);
                actual.SetMatrices(projection, view); legacy.SetMatrices(projection, view);
                var a = (Vector3[])typeof(BoundingFrustum).GetField("_corners", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(actual);
                var b = (Vector3[])typeof(LegacyBoundingFrustum).GetField("_corners", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(legacy);
                CollectionAssert.AreEqual(Bits(b), Bits(a));
                for (var i = 0; i < 4096; i++)
                {
                    var center = new Vector3(random.Next(-4000, 4001), random.Next(-2000, 2001), random.Next(-4000, 4001));
                    var extent = i % 8 == 0 ? Vector3.Zero : new Vector3(random.Next(1, 1025), random.Next(1, 1025), random.Next(1, 1025));
                    var min = center - extent; var max = center + extent;
                    if (i % 13 == 0) (min, max) = (max, min);
                    Assert.AreEqual(legacy.Contains(ref min, ref max), actual.Contains(ref min, ref max), $"camera={camera} box={i}");
                }
            }
        }

        [Test]
        public void ExtremeBoundsDegeneracyAndUninitializedFrustumMatchOriginal()
        {
            var actual = new BoundingFrustum(); var legacy = new LegacyBoundingFrustum();
            var cameras = new[] { (default(Matrix4x4), default(Matrix4x4)), (Matrix4x4.Identity, Matrix4x4.Identity), Camera(0) };
            var values = new[] { 0f, BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)), float.Epsilon, -float.Epsilon, 1f, -1f, 1e-20f, 1e20f, float.MaxValue, float.MinValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (var value in values)
            {
                var min = new Vector3(value); var max = -min;
                Assert.AreEqual(legacy.Contains(ref min, ref max), actual.Contains(ref min, ref max));
            }
            foreach (var (projection, view) in cameras)
            {
                actual.SetMatrices(projection, view); legacy.SetMatrices(projection, view);
                foreach (var x in values)
                foreach (var y in values)
                {
                    var min = new Vector3(x, y, -1); var max = new Vector3(y, x, 1);
                    Assert.AreEqual(legacy.Contains(ref min, ref max), actual.Contains(ref min, ref max));
                }
            }
        }

        [Test]
        public void ArbitraryPointSetsPreserveSupportTiesNonfiniteValuesAndArrayContracts()
        {
            var random = new Random(7129);
            foreach (var count in new[] { 0, 1, 2, 3, 4, 8, 16, 32 })
            for (var sample = 0; sample < 1024; sample++)
            {
                var a = new Vector3[count]; var b = new Vector3[(sample % 17)];
                Vector3 Point() => new Vector3(random.Next(-30, 31), random.Next(-30, 31), random.Next(-30, 31));
                for (var i = 0; i < a.Length; i++) a[i] = Point();
                for (var i = 0; i < b.Length; i++) b[i] = Point();
                if (sample % 7 == 0) Array.Fill(a, Vector3.One);
                if (sample % 11 == 0 && a.Length > 0) a[0] = new Vector3(float.NaN, 0, float.PositiveInfinity);
                Assert.AreEqual(LegacyFrustumGJK.Collides(a, b), FrustumGJK.Collides(a, b), $"count={count} sample={sample}");
                Assert.AreEqual(LegacyFrustumGJK.Collides(b, a), FrustumGJK.Collides(b, a), $"reverse count={count} sample={sample}");
            }
            Assert.Throws<NullReferenceException>(() => FrustumGJK.Collides(null, Array.Empty<Vector3>()));
            Assert.Throws<NullReferenceException>(() => FrustumGJK.Collides(Array.Empty<Vector3>(), null));
            Assert.Throws<NullReferenceException>(() => LegacyFrustumGJK.Collides(null, Array.Empty<Vector3>()));
            Assert.Throws<NullReferenceException>(() => LegacyFrustumGJK.Collides(Array.Empty<Vector3>(), null));
        }

        [Test]
        public void ConcurrentReadOnlyFrustumChecksKeepIndependentSimplexAndBoxState()
        {
            var (projection, view) = Camera(0);
            var actual = new BoundingFrustum(); var legacy = new LegacyBoundingFrustum();
            actual.SetMatrices(projection, view); legacy.SetMatrices(projection, view);
            var bounds = Boxes(8192, 0); var expected = new bool[bounds.Length];
            for (var i = 0; i < bounds.Length; i++) expected[i] = legacy.Contains(ref bounds[i].Min, ref bounds[i].Max);
            Parallel.For(0, bounds.Length * 8, index =>
            {
                var i = index % bounds.Length;
                var min = bounds[i].Min; var max = bounds[i].Max;
                Assert.AreEqual(expected[i], actual.Contains(ref min, ref max), $"box={i}");
            });
        }

        [TestCase(0, 0, false)]
        [TestCase(0, 1, false)]
        [TestCase(0, 2, false)]
        [TestCase(1, 0, false)]
        [TestCase(2, 0, false)]
        [TestCase(0, 0, true)]
        [TestCase(1, 0, true)]
        public void MeasureCulling(int CameraMode, int Distribution, bool Moving)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CULLING_BENCHMARK") != "1") Assert.Ignore("Opt-in frustum CPU benchmark");
            var (projection, view) = Camera(CameraMode);
            var actual = new BoundingFrustum(); var legacy = new LegacyBoundingFrustum();
            actual.SetMatrices(projection, view); legacy.SetMatrices(projection, view);
            var bounds = Boxes(4096, Distribution);
            var times = new[] { new double[15], new double[15] }; var allocations = new[] { new long[15], new long[15] };
            var accepted = new int[2]; const int frames = 16;
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1;
                accepted[variant] = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                {
                    if (Moving)
                    {
                        var moved = view * Matrix4x4.CreateTranslation(frame * .125f, frame * .1f, 0);
                        if (variant == 0) legacy.SetMatrices(projection, moved); else actual.SetMatrices(projection, moved);
                    }
                    for (var i = 0; i < bounds.Length; i++)
                        if (variant == 0 ? legacy.Contains(ref bounds[i].Min, ref bounds[i].Max) : actual.Contains(ref bounds[i].Min, ref bounds[i].Max)) accepted[variant]++;
                }
                if (sample < 0) continue;
                times[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Assert.AreEqual(accepted[0], accepted[1]);
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(times[variant]);
                TestContext.Progress.WriteLine($"CULLING_BENCH camera={CameraMode} distribution={Distribution} moving={Moving} boxes={bounds.Length} legacy={variant == 0} median_frame_ms={times[variant][7]:F6} allocated_per_frame={allocations[variant].Average():F0} accepted_total={accepted[variant]}");
            }
        }
    }
}
