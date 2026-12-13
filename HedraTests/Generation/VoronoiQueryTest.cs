using System;
using System.Collections.Generic;
using System.Reflection;
using Hedra.Engine.BiomeSystem;
using NUnit.Framework;

namespace HedraTests.Generation
{
    public class VoronoiQueryTest
    {
        private static Func<double, double, double> Query(Voronoi Source)
        {
            var type = typeof(Voronoi).Assembly.GetType("Hedra.Engine.BiomeSystem.VoronoiQuery", true);
            var instance = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { Source }, null);
            return (Func<double, double, double>)type.GetMethod("GetValue", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<double, double, double>), instance);
        }

        private static void Same(double Expected, double Actual, string Scenario)
        {
            if (BitConverter.DoubleToInt64Bits(Expected) != BitConverter.DoubleToInt64Bits(Actual))
                Assert.Fail($"{Scenario}: {Expected:R} vs {Actual:R}");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CandidateReuseMatchesOriginalBitsAcrossPropertyAndCoordinateChanges(bool Distance)
        {
            var source = new Voronoi { DistanceEnabled = Distance };
            var query = Query(source);
            var random = new Random(15371);
            var points = new List<(double X, double Z)>();
            for (var i = 0; i < 4096; i++)
                points.Add((13.37 + (i % 64) * .0013, -13.27 + (i / 64) * .0017));
            for (var i = 0; i < 4096; i++)
            {
                points.Add((random.NextDouble() * 2048 - 1024, random.NextDouble() * 2048 - 1024));
            }
            foreach (var coordinate in new[] { -2.0, -1.0, -0.0, 0.0, 1.0, 2.0 })
            {
                points.Add((coordinate, coordinate)); points.Add((Math.BitDecrement(coordinate), Math.BitIncrement(coordinate)));
                points.Add((Math.BitIncrement(coordinate), Math.BitDecrement(coordinate)));
            }
            points.AddRange(new[] { (double.MaxValue, double.MinValue), (double.NaN, 1.0),
                (double.PositiveInfinity, double.NegativeInfinity), (1e100, 1e100) });
            var cases = 0;
            foreach (var seed in new[] { 0, 1, -1, 37, int.MinValue, int.MaxValue })
            foreach (var frequency in new[] { 0.0, 1.0, -.37, 12.7 })
            foreach (var displacement in new[] { 0.0, 1.0, -1.7 })
            {
                source.Seed = seed; source.Frequency = frequency; source.Displacement = displacement;
                foreach (var point in points)
                {
                    // Repetition covers admission and hits even for scattered points.
                    var expected = source.GetValue(point.X, point.Z);
                    for (var i = 0; i < 3; i++)
                    {
                        var actual = query(point.X, point.Z);
                        if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
                            Assert.Fail($"seed={seed} frequency={frequency} displacement={displacement} point={point}: {expected:R} vs {actual:R}");
                        cases++;
                    }
                }
            }
            TestContext.Progress.WriteLine($"VORONOI_QUERY_CHECK distance={Distance} cases={cases} identical_double_bits=true");
        }

        [Test]
        public void MidpointsAndNeighboringFloatingPointValuesRetainTieOrder()
        {
            var source = new Voronoi(); var query = Query(source); var cases = 0;
            foreach (var seed in new[] { 0, 1, -37, int.MaxValue })
            {
                source.Seed = seed;
                for (var z = -3; z <= 3; z++)
                for (var x = -3; x < 3; x++)
                {
                    var ax = x + source.ValueNoise(x, z, seed); var az = z + source.ValueNoise(x, z, unchecked(seed + 2));
                    var bx = x + 1 + source.ValueNoise(x + 1, z, seed); var bz = z + source.ValueNoise(x + 1, z, unchecked(seed + 2));
                    var mx = (ax + bx) * .5; var mz = (az + bz) * .5;
                    foreach (var px in new[] { Math.BitDecrement(mx), mx, Math.BitIncrement(mx) })
                    foreach (var pz in new[] { Math.BitDecrement(mz), mz, Math.BitIncrement(mz) })
                    for (var repeat = 0; repeat < 3; repeat++)
                    {
                        Same(source.GetValue(px, pz), query(px, pz), "Midpoint neighbor"); cases++;
                    }
                }
            }
            TestContext.Progress.WriteLine($"VORONOI_TIE_CHECK cases={cases} identical_double_bits=true");
        }

        [Test]
        public void NeighborhoodReuseAndReplacementAllocateNothingAfterConstruction()
        {
            var source = new Voronoi(); var query = Query(source);
            query(.1, .3); query(.1, .3);
            var before = GC.GetAllocatedBytesForCurrentThread(); var sum = 0.0;
            for (var i = 0; i < 65536; i++)
            {
                var x = (i / 9) % 17 + .13 + i % 7 * .001;
                var z = (i / 13) % 19 + .37;
                sum += query(x, z);
            }
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.IsTrue(double.IsFinite(sum)); Assert.Zero(bytes);
        }

        [Test]
        public void ResultCacheObservesEveryPropertyIncludingNonfiniteAndSignedZeroChanges()
        {
            var source = new Voronoi(); var query = Query(source);
            var nan = BitConverter.Int64BitsToDouble(unchecked((long)0x7ff8000000000042UL));
            var cases = 0;
            foreach (var frequency in new[] { 1.0, -0.0, 0.0, -.37, double.PositiveInfinity, nan })
            foreach (var displacement in new[] { 1.0, -0.0, 0.0, -1.7, double.NegativeInfinity, nan })
            foreach (var distance in new[] { false, true })
            foreach (var seed in new[] { 1, -37, int.MinValue, int.MaxValue })
            {
                source.Frequency = frequency; source.Displacement = displacement;
                source.DistanceEnabled = distance; source.Seed = seed;
                foreach (var point in new[] { (.37, -.19), (-0.0, 0.0), (0.0, -0.0), (nan, .5) })
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    Same(source.GetValue(point.Item1, point.Item2), query(point.Item1, point.Item2), "Property change"); cases++;
                }
            }
            TestContext.Progress.WriteLine($"VORONOI_PROPERTY_CHECK cases={cases} identical_double_bits=true");
        }

        [Test]
        public void RevisionWrapClearsEntriesBeforeReusingTheirGeneration()
        {
            var source = new Voronoi { Frequency = 0, Displacement = 0, Seed = 0 };
            var query = Query(source);
            Assert.AreEqual(0, query(.37, -.19));
            query.Target.GetType().GetField("_revision", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(query.Target, -1);
            source.Displacement = 1;
            var expected = source.GetValue(.37, -.19);
            Assert.AreNotEqual(0, expected);
            Same(expected, query(.37, -.19), "Revision wrap");
        }
    }
}
