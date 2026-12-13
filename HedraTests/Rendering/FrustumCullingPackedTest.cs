using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using Hedra.Engine.Rendering.Frustum;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    public partial class FrustumCullingTest
    {
        private static readonly Func<Vector3, Vector3, Vector3, Vector3> PackedBoxProbe = CreateBoxProbe();
        private static readonly Func<object, Vector3, Vector3> PackedCloudProbe = CreateCloudProbe();
        private static readonly Func<Vector3[], Vector3, Vector3> ScalarSupportProbe = CreateScalarProbe();

        private static Func<Vector3, Vector3, Vector3, Vector3> CreateBoxProbe()
        {
            var shape = typeof(BoundingFrustum).Assembly.GetType("Hedra.Engine.Rendering.Frustum.PackedBoxSupport");
            var method = new DynamicMethod("ProbePackedBox", typeof(Vector3), new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3) }, typeof(BoundingFrustum).Module, true);
            var il = method.GetILGenerator(); var local = il.DeclareLocal(shape);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Newobj, shape.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(Vector3) }, null));
            il.Emit(OpCodes.Stloc, local); il.Emit(OpCodes.Ldloca, local); il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Call, shape.GetMethod("Support", BindingFlags.Instance | BindingFlags.NonPublic)); il.Emit(OpCodes.Ret);
            return (Func<Vector3, Vector3, Vector3, Vector3>)method.CreateDelegate(typeof(Func<Vector3, Vector3, Vector3, Vector3>));
        }
        private static Func<object, Vector3, Vector3> CreateCloudProbe()
        {
            var shape = typeof(BoundingFrustum).Assembly.GetType("Hedra.Engine.Rendering.Frustum.PackedSupportPoints");
            var method = new DynamicMethod("ProbePackedCloud", typeof(Vector3), new[] { typeof(object), typeof(Vector3) }, typeof(BoundingFrustum).Module, true);
            var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Unbox, shape); il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, shape.GetMethod("Support", BindingFlags.Instance | BindingFlags.NonPublic)); il.Emit(OpCodes.Ret);
            return (Func<object, Vector3, Vector3>)method.CreateDelegate(typeof(Func<object, Vector3, Vector3>));
        }
        private static Func<Vector3[], Vector3, Vector3> CreateScalarProbe()
        {
            var method = new DynamicMethod("ProbeScalarSupport", typeof(Vector3), new[] { typeof(Vector3[]), typeof(Vector3) }, typeof(ScalarFrustumGJK).Module, true);
            var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Newobj, typeof(ReadOnlySpan<Vector3>).GetConstructor(new[] { typeof(Vector3[]) })); il.Emit(OpCodes.Ldarg_1);
            var support = typeof(ScalarFrustumGJK).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "SupportPoint" && m.GetParameters()[0].ParameterType == typeof(ReadOnlySpan<Vector3>));
            il.Emit(OpCodes.Call, support); il.Emit(OpCodes.Ret);
            return (Func<Vector3[], Vector3, Vector3>)method.CreateDelegate(typeof(Func<Vector3[], Vector3, Vector3>));
        }
        private static void SamePointBits(Vector3 Expected, Vector3 Actual)
        {
            Assert.AreEqual(BitConverter.SingleToInt32Bits(Expected.X), BitConverter.SingleToInt32Bits(Actual.X));
            Assert.AreEqual(BitConverter.SingleToInt32Bits(Expected.Y), BitConverter.SingleToInt32Bits(Actual.Y));
            Assert.AreEqual(BitConverter.SingleToInt32Bits(Expected.Z), BitConverter.SingleToInt32Bits(Actual.Z));
        }
        private static void BoxCorners(Vector3[] Points, Vector3 Min, Vector3 Max)
        {
            Points[0] = Min; Points[1] = new Vector3(Max.X, Min.Y, Max.Z);
            Points[2] = new Vector3(Max.X, Min.Y, Min.Z); Points[3] = new Vector3(Min.X, Min.Y, Max.Z);
            Points[4] = new Vector3(Min.X, Max.Y, Min.Z); Points[5] = new Vector3(Min.X, Max.Y, Max.Z);
            Points[6] = new Vector3(Max.X, Max.Y, Min.Z); Points[7] = Max;
        }

        [Test]
        public void PackedBoxSupportPreservesWinnerBitsAcrossTiesAndNonfiniteValues()
        {
            var points = new Vector3[8]; var random = new Random(83173);
            var special = new[] { 0f, -0f, float.Epsilon, -float.Epsilon, 1f, -1f, MathF.BitIncrement(1), MathF.BitDecrement(1),
                1e-30f, -1e30f, float.MaxValue, float.MinValue, float.PositiveInfinity, float.NegativeInfinity,
                float.NaN, BitConverter.Int32BitsToSingle(0x7f800001) };
            for (var i = 0; i < 65536; i++)
            {
                float Value() => i % 2 == 0 ? special[random.Next(special.Length)] : BitConverter.Int32BitsToSingle(random.Next(int.MinValue, int.MaxValue));
                var min = new Vector3(Value(), Value(), Value()); var max = new Vector3(Value(), Value(), Value());
                var direction = new Vector3(Value(), Value(), Value());
                BoxCorners(points, min, max); SamePointBits(ScalarSupportProbe(points, direction), PackedBoxProbe(min, max, direction));
            }
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            {
                var direction = new Vector3(x, y, z); var min = -Vector3.One; var max = Vector3.One;
                BoxCorners(points, min, max); SamePointBits(ScalarSupportProbe(points, direction), PackedBoxProbe(min, max, direction));
            }
        }

        [Test]
        public void PackedFrustumSupportPreservesWinnerBitsAcrossCameraChanges()
        {
            var frustum = new BoundingFrustum(); var random = new Random(12481);
            var cornersField = typeof(BoundingFrustum).GetField("_corners", BindingFlags.Instance | BindingFlags.NonPublic);
            var packedField = typeof(BoundingFrustum).GetField("_support", BindingFlags.Instance | BindingFlags.NonPublic);
            for (var camera = 0; camera < 48; camera++)
            {
                var (projection, view) = Camera(camera % 3);
                if (camera != 0) frustum.SetMatrices(projection, view * Matrix4x4.CreateRotationY(camera * .171f));
                var points = (Vector3[])cornersField.GetValue(frustum); var packed = packedField.GetValue(frustum);
                for (var i = 0; i < 2048; i++)
                {
                    var direction = new Vector3(random.Next(-8, 9), random.Next(-8, 9), random.Next(-8, 9));
                    if (i % 7 == 0) direction *= MathF.Pow(10, i % 70 - 35);
                    if (i % 17 == 0) direction.X = float.NaN;
                    if (i % 19 == 0) direction.Y = float.PositiveInfinity;
                    SamePointBits(ScalarSupportProbe(points, direction), PackedCloudProbe(packed, direction));
                }
            }
        }

        [Test]
        public void PackedFrustumExtremeScaleFuzzMatchesImmediatePriorVisibility()
        {
            var current = new BoundingFrustum(); var previous = new ScalarBoundingFrustum(); var random = new Random(941872);
            for (var camera = 0; camera < 12; camera++)
            {
                var (projection, view) = Camera(camera % 3);
                view *= Matrix4x4.CreateRotationY(camera * .37f);
                current.SetMatrices(projection, view); previous.SetMatrices(projection, view);
                for (var i = 0; i < 8192; i++)
                {
                    var scale = i % 3 == 0 ? MathF.Pow(10, random.Next(-30, 31)) : 1f;
                    var center = new Vector3(random.Next(-4000, 4001), random.Next(-2000, 2001), random.Next(-4000, 4001)) * scale;
                    var extent = i % 7 == 0 ? Vector3.Zero : new Vector3(random.Next(1, 1025), random.Next(1, 1025), random.Next(1, 1025)) * scale;
                    var min = center - extent; var max = center + extent;
                    if (i % 11 == 0) (min, max) = (max, min);
                    Assert.AreEqual(previous.Contains(ref min, ref max), current.Contains(ref min, ref max), $"camera={camera} box={i}");
                }
            }
        }

        [Test]
        public void PackedFrustumSteadyQueriesAllocateNoManagedMemory()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_EXPECT_SCALAR_CULLING") == "1")
                Assert.IsFalse(Vector.IsHardwareAccelerated, "Scalar fallback probe must disable hardware intrinsics");
            var frustum = new BoundingFrustum(); var (projection, view) = Camera(0); frustum.SetMatrices(projection, view);
            var min = new Vector3(-10, -10, -100); var max = new Vector3(10, 10, -80);
            for (var i = 0; i < 1000; i++) frustum.Contains(ref min, ref max);
            var before = GC.GetAllocatedBytesForCurrentThread(); var visible = 0;
            for (var i = 0; i < 4096; i++) if (frustum.Contains(ref min, ref max)) visible++;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, allocated); Assert.AreEqual(4096, visible);
        }

        [TestCase(0, 0, false)]
        [TestCase(0, 1, false)]
        [TestCase(0, 2, false)]
        [TestCase(1, 0, false)]
        [TestCase(2, 0, false)]
        [TestCase(0, 0, true)]
        [TestCase(1, 0, true)]
        public void MeasurePackedCullingAgainstImmediatePrior(int CameraMode, int Distribution, bool Moving)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CULLING_BENCHMARK") != "1") Assert.Ignore("Opt-in packed frustum CPU benchmark");
            var (projection, view) = Camera(CameraMode);
            var current = new BoundingFrustum(); var previous = new ScalarBoundingFrustum();
            current.SetMatrices(projection, view); previous.SetMatrices(projection, view);
            var boxes = Boxes(4096, Distribution); const int frames = 16;
            var times = new[] { new double[21], new double[21] }; var allocated = new[] { new long[21], new long[21] };
            var accepted = new int[2];
            for (var sample = -8; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 8 + order) % 2; var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp(); var count = 0;
                for (var frame = 0; frame < frames; frame++)
                {
                    if (Moving)
                    {
                        var moved = view * Matrix4x4.CreateTranslation(frame * .125f, frame * .1f, 0);
                        if (variant == 0) previous.SetMatrices(projection, moved); else current.SetMatrices(projection, moved);
                    }
                    for (var i = 0; i < boxes.Length; i++) if (variant == 0 ? previous.Contains(ref boxes[i].Min, ref boxes[i].Max) : current.Contains(ref boxes[i].Min, ref boxes[i].Max)) count++;
                }
                var end = Stopwatch.GetTimestamp(); var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (sample >= 0) { times[variant][sample] = (end - start) * 1000.0 / Stopwatch.Frequency / frames; allocated[variant][sample] = bytes / frames; accepted[variant] = count; }
            }
            Assert.AreEqual(accepted[0], accepted[1]); Array.Sort(times[0]); Array.Sort(times[1]);
            Assert.IsTrue(allocated[0].All(n => n == 0) && allocated[1].All(n => n == 0));
            TestContext.Progress.WriteLine($"PACKED_CULLING_BENCH runtime={Environment.Version} camera={CameraMode} distribution={Distribution} moving={Moving} boxes={boxes.Length} previous_ms={times[0][10]:R} current_ms={times[1][10]:R} previous_bytes={allocated[0][10]} current_bytes={allocated[1][10]} accepted={accepted[1]}");
        }
    }
}
