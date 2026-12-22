using System;
using System.Numerics;
using Hedra.WeaponSystem;
using NUnit.Framework;

namespace HedraTests.Player
{
    [TestFixture]
    public class AimTest
    {
        [TestCase(10f, 0f, 140f, 20f)]
        [TestCase(100f, 25f, 140f, 20f)]
        [TestCase(200f, -40f, 105f, 20f)]
        [TestCase(150f, 10f, 230f, 20f)]
        [TestCase(60f, 5f, 100f, 0f)]
        public void TestLaunchPassesThroughTheTarget(float Distance, float Height, float Speed, float Gravity)
        {
            var origin = new Vector3(3f, 50f, -7f);
            var target = origin + new Vector3(Distance * .6f, Height, Distance * .8f);
            var velocity = Aim.LaunchVelocity(origin, target, Speed, Gravity);
            Assert.AreEqual(Speed, velocity.Length(), .01f);
            var seconds = Distance / new Vector2(velocity.X, velocity.Z).Length();
            var position = origin + velocity * seconds - Vector3.UnitY * Gravity * seconds * seconds * .5f;
            Assert.Less((position - target).Length(), .05f);
        }

        [Test]
        public void TestLaunchOutOfReachStillFlies()
        {
            var velocity = Aim.LaunchVelocity(Vector3.Zero, Vector3.UnitX * 10000f, 50f, 40f);
            Assert.AreEqual(50f, velocity.Length(), .01f);
            Assert.Greater(velocity.X, 0f);
            Assert.Greater(velocity.Y, 0f);
        }

        [Test]
        public void TestLaunchStraightUp()
        {
            var velocity = Aim.LaunchVelocity(Vector3.Zero, Vector3.UnitY * 10f, 50f, 40f);
            Assert.Less((velocity - Vector3.UnitY * 50f).Length(), .01f);
        }

        [Test]
        public void TestRayEntersTheNearSide()
        {
            Assert.IsTrue(Aim.Intersects(Vector3.Zero, Vector3.UnitX, new Vector3(10f, .5f, 0f), Vector3.One,
                out var distance));
            Assert.AreEqual(9f, distance, .001f);
        }

        [TestCase(10f, 1.5f)]
        [TestCase(-10f, 0f)]
        [TestCase(0f, 0f)]
        public void TestRayMissesBesideBehindAndFromInside(float X, float Y)
        {
            Assert.IsFalse(Aim.Intersects(Vector3.Zero, Vector3.UnitX, new Vector3(X, Y, 0f), Vector3.One, out _));
        }
    }
}
