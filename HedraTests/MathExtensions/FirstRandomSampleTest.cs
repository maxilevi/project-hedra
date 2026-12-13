using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Hedra.Numerics;
using NUnit.Framework;

namespace HedraTests.MathExtensions
{
    public class FirstRandomSampleTest
    {
        private const long Modulus = int.MaxValue;
        private const long Initial = 161803398;
        private static (long A, long B) Subtract((long A, long B) X, (long A, long B) Y) =>
            ((X.A - Y.A + Modulus) % Modulus, (X.B - Y.B + Modulus) % Modulus);

        [Test]
        public void ReducedRecurrenceAndOverflowBoundariesDeriveTheFirstSample()
        {
            // Symbolically propagate a*s+b through the original recurrence.
            var values = new (long A, long B)[56];
            values[55] = (Modulus - 1, Initial);
            var previous = values[55]; var next = (A: 0L, B: 1L);
            for (var i = 1; i < 55; i++)
            {
                var index = 21 * i % 55; values[index] = next;
                next = Subtract(previous, next); previous = values[index];
            }
            var prefix24 = values[24]; var prefix31 = default((long A, long B));
            for (var pass = 0; pass < 4; pass++)
            for (var i = 1; i < 56; i++)
            {
                values[i] = Subtract(values[i], values[1 + (i + 30) % 55]);
                if (pass == 0 && i == 31) prefix31 = values[31];
            }
            var first = Subtract(values[1], values[22]);
            Assert.AreEqual((1121899819L, 1559595546L), first);

            // Only first-pass slots 24 and 55 can overflow while slot 55 still
            // contains the unnormalized initial value. Their error terms do not
            // reach either final sample slot. Later passes subtract normalized ints.
            var errors = new (long A, long B)[56];
            for (var pass = 0; pass < 4; pass++)
            for (var i = 1; i < 56; i++)
            {
                var other = errors[1 + (i + 30) % 55];
                errors[i] = (errors[i].A - other.A, errors[i].B - other.B);
                if (pass == 0 && i == 24) errors[i].A++;
                if (pass == 0 && i == 55) errors[i].B++;
            }
            Assert.AreEqual((0L, 0L), errors[1]); Assert.AreEqual((0L, 0L), errors[22]);

            // Four exceptional roots can leave -1 or MaxValue rather than a
            // canonical residue in that first pass. Check them and neighboring
            // seeds with the actual signed-int implementation, not a modular copy.
            var roots = new HashSet<int>();
            foreach (var target in new[] { 0, 1 }) roots.Add(Root(prefix24, target));
            foreach (var target in new[] { 1, 2 }) roots.Add(Root(prefix31, target));
            CollectionAssert.AreEquivalent(new[] { 1333158113, 1235545220, 614279151, 1235228408 }, roots);
            var reference = new RandomDistribution(0);
            var sample = (Func<RandomDistribution, int>)typeof(RandomDistribution).GetMethod("InternalSample", BindingFlags.NonPublic | BindingFlags.Instance)
                .CreateDelegate(typeof(Func<RandomDistribution, int>));
            foreach (var root in roots)
            for (var offset = -4; offset <= 4; offset++)
            foreach (var sign in new[] { -1, 1 })
            {
                var seed = (root + offset) * sign; reference.Seed = seed;
                var reduced = (first.A * Math.Abs((long)seed) + first.B) % Modulus;
                Assert.AreEqual(reduced, sample(reference), $"Boundary seed {seed}");
            }
            foreach (var target in new long[] { 0, 1, 63, 64, 127, 128, Modulus - 128, Modulus - 64, Modulus - 2, Modulus - 1 })
            {
                var seed = (int)(Inverse(first.A) * ((target - first.B + Modulus) % Modulus) % Modulus);
                reference.Seed = seed; Assert.AreEqual(target, sample(reference));
                Check(seed, reference); Check(-seed, reference);
                CheckIntegers(seed, reference); CheckIntegers(-seed, reference);
            }
        }

        private static int Root((long A, long B) Prefix, int Target)
        {
            var inverse = Inverse(Prefix.A + 1);
            var rhs = (Initial + Target - Prefix.B + Modulus) % Modulus;
            return (int)(inverse * rhs % Modulus);
        }

        private static long Inverse(long Value)
        {
            long oldR = Value, r = Modulus, oldS = 1, s = 0;
            while (r != 0)
            {
                var quotient = oldR / r;
                (oldR, r) = (r, oldR - quotient * r); (oldS, s) = (s, oldS - quotient * s);
            }
            Assert.AreEqual(1, oldR);
            return (oldS % Modulus + Modulus) % Modulus;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FirstFloatsMatchOriginalBitsAcrossSeedRanges(bool Scattered)
        {
            var reference = new RandomDistribution(0);
            uint state = 0x12345678;
            var count = Scattered ? 262144 : 65536;
            for (var i = 0; i < count; i++)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                var seed = Scattered ? unchecked((int)state) : i - 32768;
                Check(seed, reference);
            }
            foreach (var seed in new[] { int.MinValue, int.MaxValue, 0, 1, -1, 161803398, -161803398,
                546068172, -546068172, 1333158113, -1333158113, 1235545220, -1235545220,
                614279151, -614279151, 1235228408, -1235228408 }) Check(seed, reference);
            TestContext.Progress.WriteLine($"FIRST_RANDOM_CHECK scattered={Scattered} seeds={count + 17} identical_float_bits=true");
        }

        private static void Check(int Seed, RandomDistribution Reference)
        {
            Reference.Seed = Seed;
            var expected = Reference.NextFloat(); var actual = RandomDistribution.FirstFloatForSeed(Seed);
            if (BitConverter.SingleToInt32Bits(expected) != BitConverter.SingleToInt32Bits(actual))
                Assert.Fail($"Seed {Seed}: expected {expected:R}, actual {actual:R}");
        }

        private static void CheckIntegers(int Seed, RandomDistribution Reference)
        {
            foreach (var bound in new[] { 0, 1, 2, 3, 8, 127, 65535, int.MaxValue })
            {
                Reference.Seed = Seed;
                var expected = Reference.Next(0, bound);
                var actual = RandomDistribution.FirstIntForSeed(Seed, bound);
                if (expected != actual) Assert.Fail($"Seed {Seed}, bound {bound}: expected {expected}, actual {actual}");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FirstIntegersMatchOriginalAcrossSeedAndBoundRanges(bool Scattered)
        {
            var reference = new RandomDistribution(0);
            uint state = 0x97ab2371;
            const int count = 32768;
            for (var i = 0; i < count; i++)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                CheckIntegers(Scattered ? unchecked((int)state) : i - count / 2, reference);
            }
            foreach (var seed in new[] { int.MinValue, int.MaxValue, 0, 1, -1,
                1333158113, -1333158113, 1235545220, -1235545220, 614279151, -614279151, 1235228408, -1235228408 })
                CheckIntegers(seed, reference);
            Assert.Throws<ArgumentOutOfRangeException>(() => RandomDistribution.FirstIntForSeed(37, -1));
            TestContext.Progress.WriteLine($"FIRST_RANDOM_INT_CHECK scattered={Scattered} seeds={count + 13} bounds=8 identical_integers=true");
        }

        [Test]
        public void MeasureFirstSeededFloat()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_FIRST_RANDOM_BENCHMARK") != "1") Assert.Ignore("Opt-in first seeded float CPU benchmark");
            var reference = new RandomDistribution(0);
            var random = new Random(713); var seeds = Enumerable.Range(0, 8192).Select(_ => unchecked((int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1))).ToArray();
            var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] }; var sums = new double[2];
            for (var iteration = -4; iteration < 15; iteration++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (iteration + order + 4) % 2;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp(); var sum = 0.0;
                foreach (var seed in seeds)
                {
                    if (variant == 0) { reference.Seed = seed; sum += reference.NextFloat(); }
                    else sum += RandomDistribution.FirstFloatForSeed(seed);
                }
                if (iteration >= 0)
                {
                    times[variant][iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    bytes[variant][iteration] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                sums[variant] = sum;
            }
            Assert.AreEqual(sums[0], sums[1]); foreach (var row in times) Array.Sort(row);
            TestContext.Progress.WriteLine($"FIRST_RANDOM_BENCH samples={seeds.Length} original_ms={times[0][7]:F6} optimized_ms={times[1][7]:F6} original_bytes={bytes[0].Average():F0} optimized_bytes={bytes[1].Average():F0} identical_sum=true");
        }
    }
}
