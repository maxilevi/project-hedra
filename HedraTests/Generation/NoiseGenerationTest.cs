using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Engine.Game;
using Hedra.Engine.BiomeSystem.NormalBiome;
using Hedra.Engine.Generation;
using Hedra.Engine.Native;
using NUnit.Framework;

namespace HedraTests.Generation
{
    [NonParallelizable]
    public class NoiseGenerationTest
    {
        private delegate float[] GenerateSet(Vector3 Offset, Vector3 Size, Vector3 Scale, float Frequency);

        [TestCase("Perlin")]
        [TestCase("PerlinFractal")]
        [TestCase("Simplex")]
        [TestCase("SimplexFractal")]
        [TestCase("Cubic")]
        [TestCase("CubicFractal")]
        [TestCase("Value")]
        [TestCase("ValueFractal")]
        [TestCase("Cellular")]
        public void SetsMatchNativeReferenceBitForBit(string Kind)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var reference = new ReferenceNoise(Kind);
            using var noise = new FastNoiseSIMD(43);
            var generate = Bind(noise, Kind);
            foreach (var seed in new[] { 43, -546068172 })
            foreach (PerturbType perturb in Enum.GetValues(typeof(PerturbType)))
            {
                noise.Seed = seed;
                noise.PerturbType = perturb;
                noise.PerturbAmp = .0075f;
                noise.PerturbFrequency = 32;
                reference.Configure(seed, perturb);
                foreach (var size in new[] { Vector3.One, new Vector3(2, 3, 2), new Vector3(7, 3, 5),
                    new Vector3(8, 4, 8), new Vector3(19, 9, 19), new Vector3(35, 1, 35) })
                {
                    var offset = new Vector3(-4096.25f, 17.5f, 12288.5f);
                    var scale = new Vector3(8, 32, 8);
                    var expected = reference.Generate(offset, size, scale, .0025f);
                    var actual = generate(offset, size, scale, .0025f);
                    Assert.AreEqual(expected.Length, actual.Length);
                    for (var i = 0; i < actual.Length; ++i)
                        Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]),
                            $"{Kind} seed={seed} perturb={perturb} size={size} index={i}");
                }
            }
        }

        [TestCase(19, 33, 8, 32, 3)]
        [TestCase(1, 256, 4, 4, 0)]
        [TestCase(7, 5, 8, 32, 1)]
        public void NormalDensityMatchesManagedSetsBitForBit(int Width, int Height, float HorizontalScale,
            float VerticalScale, int DiscardedTopLayers)
        {
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            var design = new NormalBiomeGenerationDesign();
            var random = new Random(77);
            var previous = NormalBiomeGenerationDesign.UseNativeDensity;
            try
            {
                foreach (var seed in new[] { 546068172, 43, -1234567 })
                foreach (var perturb in new[] { PerturbType.None, PerturbType.Gradient })
                for (var sample = 0; sample < 60; ++sample)
                {
                    var offset = new Vector3(random.Next(-400, 400) * 128 - 8, 0, random.Next(-400, 400) * 128 - 8);
                    float[][][] Build(bool Native)
                    {
                        using var noise = new FastNoiseSIMD(seed);
                        if (perturb != PerturbType.None)
                        {
                            noise.PerturbType = perturb;
                            noise.PerturbAmp = .0075f;
                            noise.PerturbFrequency = 32;
                        }
                        NormalBiomeGenerationDesign.UseNativeDensity = Native;
                        var map = CreateMap(Width, Height);
                        design.BuildDensityMap(noise, map, null, Width, Height, HorizontalScale, VerticalScale, offset,
                            DiscardedTopLayers);
                        return map;
                    }
                    var expected = Build(false);
                    var actual = Build(true);
                    for (var x = 0; x < Width; ++x)
                    for (var y = 0; y < Height - DiscardedTopLayers; ++y)
                    for (var z = 0; z < Width; ++z)
                        Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[x][y][z]),
                            BitConverter.SingleToInt32Bits(actual[x][y][z]),
                            $"seed={seed} perturb={perturb} offset={offset} x={x} y={y} z={z}");
                }
            }
            finally
            {
                NormalBiomeGenerationDesign.UseNativeDensity = previous;
            }
        }

        [Test]
        public void MeasureNormalDensity()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_NOISE_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU benchmark");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            var design = new NormalBiomeGenerationDesign();
            using var noise = new FastNoiseSIMD(546068172);
            var previous = NormalBiomeGenerationDesign.UseNativeDensity;
            var offsets = new Vector3[400];
            var random = new Random(5);
            for (var i = 0; i < offsets.Length; ++i)
                offsets[i] = new Vector3(random.Next(-300, 300) * 128 - 8, 0, random.Next(-300, 300) * 128 - 8);
            double Run(bool Native)
            {
                NormalBiomeGenerationDesign.UseNativeDensity = Native;
                var best = double.MaxValue;
                for (var pass = 0; pass < 7; ++pass)
                {
                    var start = Stopwatch.GetTimestamp();
                    foreach (var offset in offsets)
                        design.BuildDensityMap(noise, CreateMap(19, 33), null, 19, 33, 8, 32, offset, 3);
                    best = Math.Min(best, (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / offsets.Length);
                }
                return best;
            }
            try
            {
                Run(false); Run(true);
                var managed = Run(false);
                var native = Run(true);
                TestContext.Progress.WriteLine($"DENSITY_BENCH managed_ms={managed:F4} native_ms={native:F4} speedup={managed / native:F2}");
            }
            finally
            {
                NormalBiomeGenerationDesign.UseNativeDensity = previous;
            }
        }

        private static float[][][] CreateMap(int Width, int Height)
        {
            var map = new float[Width][][];
            for (var x = 0; x < Width; ++x)
            {
                map[x] = new float[Height][];
                for (var y = 0; y < Height; ++y) map[x][y] = new float[Width];
            }
            return map;
        }

        [TestCase("Perlin", 19, 33)]
        [TestCase("Simplex", 19, 33)]
        [TestCase("PerlinFractal", 19, 33)]
        [TestCase("Perlin", 35, 1)]
        [TestCase("Simplex", 35, 1)]
        [TestCase("PerlinFractal", 35, 1)]
        public void MeasureNoiseGeneration(string Kind, int Width, int Height)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_NOISE_BENCHMARK") != "1") Assert.Ignore("Opt-in CPU benchmark");
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            using var reference = new ReferenceNoise(Kind);
            using var noise = new FastNoiseSIMD(43);
            reference.Configure(43, PerturbType.None);
            var generate = Bind(noise, Kind);
            var offset = new Vector3(-4096, 0, 12288);
            var size = new Vector3(Width, Height, Width);
            var scale = new Vector3(8, 32, 8);
            var baseline = new double[15];
            var optimized = new double[15];
            Func<float[]> old = () => reference.Generate(offset, size, scale, .0025f);
            Func<float[]> next = () => generate(offset, size, scale, .0025f);
            for (var i = 0; i < 20; ++i) { old(); next(); }
            for (var i = 0; i < baseline.Length; ++i)
            {
                // Alternate order to avoid favoring one implementation during warmup.
                if ((i & 1) == 0) { baseline[i] = Measure(old); optimized[i] = Measure(next); }
                else { optimized[i] = Measure(next); baseline[i] = Measure(old); }
            }
            Array.Sort(baseline);
            Array.Sort(optimized);
            TestContext.Progress.WriteLine($"NOISE_BENCH kind={Kind} size={size} baseline_ms={baseline[7]:F5} optimized_ms={optimized[7]:F5} speedup={baseline[7] / optimized[7]:F2} runtime={RuntimeInformation.FrameworkDescription}");
        }

        private static double Measure(Func<float[]> Generate)
        {
            const int iterations = 300;
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < iterations; ++i) Generate();
            return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / iterations;
        }

        private static GenerateSet Bind(FastNoiseSIMD Noise, string Kind) =>
            (GenerateSet)typeof(FastNoiseSIMD).GetMethod($"Get{Kind}SetWithFrequency",
                new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float) })
                .CreateDelegate(typeof(GenerateSet), Noise);

        // Optional saved native library makes this a regression check across native
        // rebuilds. Without it, the scalar reference still checks managed copying.
        private sealed class ReferenceNoise : IDisposable
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate IntPtr Create(int Seed);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void Release(IntPtr Pointer);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void SetInt(IntPtr Pointer, int Value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void SetPerturb(IntPtr Pointer, PerturbType Value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void SetFloat(IntPtr Pointer, float Value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate IntPtr GetSet(IntPtr Pointer, float X, float Y, float Z,
                int Width, int Height, int Depth, float ScaleX, float ScaleY, float ScaleZ);

            private readonly IntPtr _library;
            private readonly IntPtr _noise;
            private readonly Release _delete, _free;
            private readonly SetInt _seed;
            private readonly SetPerturb _perturb;
            private readonly SetFloat _frequency, _amplitude, _perturbFrequency;
            private readonly GetSet _get;

            public ReferenceNoise(string Kind)
            {
                var path = Environment.GetEnvironmentVariable("HEDRA_NOISE_BASELINE_NATIVE");
                if (!string.IsNullOrEmpty(path)) _library = NativeLibrary.Load(path);
                T Resolve<T>(string Name) where T : Delegate => _library != IntPtr.Zero
                    ? Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, Name))
                    : (T)typeof(HedraCoreNative).GetMethod(Name).CreateDelegate(typeof(T));
                _delete = Resolve<Release>("fastnoise_deleteObject");
                _free = Resolve<Release>("fastnoise_freeNoise");
                _seed = Resolve<SetInt>("fastnoise_setSeed");
                _perturb = Resolve<SetPerturb>("fastnoise_setPerturbType");
                _frequency = Resolve<SetFloat>("fastnoise_setFrequency");
                _amplitude = Resolve<SetFloat>("fastnoise_setPerturbAmp");
                _perturbFrequency = Resolve<SetFloat>("fastnoise_setPerturbFrequency");
                _get = Resolve<GetSet>($"fastnoise_get{Kind}Set");
                _noise = Resolve<Create>("fastnoise_createObject")(43);
            }

            public void Configure(int Seed, PerturbType Perturb)
            {
                _seed(_noise, Seed);
                _perturb(_noise, Perturb);
                _amplitude(_noise, .0075f);
                _perturbFrequency(_noise, 32);
            }

            public unsafe float[] Generate(Vector3 Offset, Vector3 Size, Vector3 Scale, float Frequency)
            {
                _frequency(_noise, Frequency);
                var pointer = _get(_noise, Offset.X, Offset.Y, Offset.Z, (int)Size.X, (int)Size.Y, (int)Size.Z,
                    Scale.X, Scale.Y, Scale.Z);
                try
                {
                    var buffer = new float[(int)(Size.X * Size.Y * Size.Z)];
                    for (var i = 0; i < buffer.Length; ++i) buffer[i] = ((float*)pointer)[i];
                    return buffer;
                }
                finally { _free(pointer); }
            }

            public void Dispose()
            {
                _delete(_noise);
                if (_library != IntPtr.Zero) NativeLibrary.Free(_library);
            }
        }
    }
}
