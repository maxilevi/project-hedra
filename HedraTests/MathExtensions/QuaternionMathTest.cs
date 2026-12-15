using System;
using System.Numerics;
using Hedra.Numerics;
using NUnit.Framework;

namespace HedraTests.MathExtensions;

public class QuaternionMathTest
{
    private static void AssertSameOrientation(Quaternion Expected, Quaternion Actual)
    {
        // q and -q describe the same orientation.
        var dot = Math.Abs(Quaternion.Dot(Quaternion.Normalize(Expected), Quaternion.Normalize(Actual)));
        Assert.AreEqual(1f, dot, 1e-4f, $"Expected {Expected} got {Actual}");
    }

    [Test]
    public void TestToEulerRoundTripsCombinedRotations()
    {
        var random = new Random(1234);
        for (var i = 0; i < 2000; i++)
        {
            var euler = new Vector3(
                (float)(random.NextDouble() * 170 - 85),
                (float)(random.NextDouble() * 720 - 360),
                (float)(random.NextDouble() * 720 - 360));
            var q = QuaternionMath.FromEuler(euler * Mathf.Radian);
            var back = QuaternionMath.FromEuler(QuaternionMath.ToEuler(q) * Mathf.Radian);
            AssertSameOrientation(q, back);
        }
    }

    [Test]
    public void TestToEulerRoundTripsAtGimbalLock()
    {
        foreach (var pitch in new[] { 90f, -90f })
        foreach (var yaw in new[] { 0f, 35f, -120f })
        {
            var q = QuaternionMath.FromEuler(new Vector3(pitch, yaw, 0) * Mathf.Radian);
            var back = QuaternionMath.FromEuler(QuaternionMath.ToEuler(q) * Mathf.Radian);
            AssertSameOrientation(q, back);
        }
    }

    [Test]
    public void TestToEulerReturnsYawForPureYaw()
    {
        var euler = QuaternionMath.ToEuler(QuaternionMath.FromEuler(new Vector3(0, 135f, 0) * Mathf.Radian));
        Assert.AreEqual(0f, euler.X, 1e-2f);
        Assert.AreEqual(135f, euler.Y, 1e-2f);
        Assert.AreEqual(0f, euler.Z, 1e-2f);
    }

    [Test]
    public void TestToEulerOfNegatedQuaternionIsSameOrientation()
    {
        var q = QuaternionMath.FromEuler(new Vector3(20f, 200f, -30f) * Mathf.Radian);
        var a = QuaternionMath.FromEuler(QuaternionMath.ToEuler(q) * Mathf.Radian);
        var b = QuaternionMath.FromEuler(QuaternionMath.ToEuler(-q) * Mathf.Radian);
        AssertSameOrientation(a, b);
    }

    [Test]
    public void TestDeltaAngleTakesShortestArc()
    {
        Assert.AreEqual(-0.2f, Mathf.DeltaAngle(0.1f, -0.1f), 1e-5f);
        Assert.AreEqual(0.4f, Mathf.DeltaAngle((float)Math.PI - 0.2f, -(float)Math.PI + 0.2f), 1e-5f);
        Assert.AreEqual(0.1f, Mathf.DeltaAngle(6.2f, 6.2f - (float)Math.PI * 4 + 0.1f), 1e-4f);
    }

    [Test]
    public void TestLerpAngleDoesNotSpinAcrossWrap()
    {
        // TargetYaw near 2*PI easing towards an Atan2 result near 0 must move by a few degrees, not a full turn.
        var from = (float)Math.PI * 2 - 0.1f;
        var result = Mathf.LerpAngle(from, 0.1f, 0.5f);
        Assert.AreEqual(from + 0.1f, result, 1e-4f);
    }

    [Test]
    public void TestSmoothFactorNeverOvershoots()
    {
        Assert.Less(Mathf.SmoothFactor(16f, 0.5f), 1f);
        Assert.GreaterOrEqual(Mathf.SmoothFactor(16f, 0.5f), 0f);
        Assert.AreEqual(0f, Mathf.SmoothFactor(16f, 0f));
        Assert.AreEqual(16f * 0.001f, Mathf.SmoothFactor(16f, 0.001f), 1e-3f);
    }
}
