using System;
using System.Numerics;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Game;
using Hedra.Numerics;

namespace Hedra.Engine.BiomeSystem.NormalBiome
{
    public class NormalBiomeGenerationDesign : BaseBiomeGenerationDesign
    {
        public override bool HasRivers => true;
        public override bool HasPaths => true;
        public override bool HasDirt => true;

        /// <summary>
        ///     Build density maps with the fused native kernel when the noise settings allow it. Set
        ///     HEDRA_MANAGED_DENSITY=1 to always compose the separate sets in managed code.
        /// </summary>
        public static bool UseNativeDensity { get; set; } =
            Environment.GetEnvironmentVariable("HEDRA_MANAGED_DENSITY") != "1";

        [ThreadStatic] private static float[] _densityBuffer;

        public override void BuildDensityMap(FastNoiseSIMD Noise, float[][][] DensityMap, BlockType[][][] TypeMap,
            int Width, int Height, float HorizontalScale, float VerticalScale, Vector3 Offset, int DiscardedTopLayers = 0)
        {
            /* The native kernel computes DoBuildDensityMap's sets in one pass, bitwise identically, skipping work
             * behind zero column masks. It writes the sum, so it needs the fresh zero map the callers pass. */
            if (UseNativeDensity && Offset.Y == 0 && TryBuildNativeDensityMap(Noise, DensityMap, Width, Height,
                    HorizontalScale, VerticalScale, Offset, DiscardedTopLayers))
                return;
            base.BuildDensityMap(Noise, DensityMap, TypeMap, Width, Height, HorizontalScale, VerticalScale, Offset,
                DiscardedTopLayers);
        }

        private static bool TryBuildNativeDensityMap(FastNoiseSIMD Noise, float[][][] DensityMap, int Width, int Height,
            float HorizontalScale, float VerticalScale, Vector3 Offset, int DiscardedTopLayers)
        {
            var size = Width * Height * Width;
            var buffer = _densityBuffer;
            if (buffer == null || buffer.Length < size) _densityBuffer = buffer = new float[size];
            if (!Noise.TryFillNormalDensitySet(buffer, Offset.X, Offset.Z, Width, Height, HorizontalScale,
                    VerticalScale, DiscardedTopLayers))
                return false;
            var index = 0;
            for (var x = 0; x < Width; ++x)
            for (var y = 0; y < Height; ++y, index += Width)
                Array.Copy(buffer, index, DensityMap[x][y], 0, Width);
            return true;
        }

        protected override void DoBuildDensityMap(FastNoiseSIMD Noise, float[][][] DensityMap, BlockType[][][] TypeMap,
            int Width, int Height, float HorizontalScale, float VerticalScale, Vector3 Offset)
        {
            var offset = Offset;
            var size = new Vector3(Width, Height, Width);
            var scale = new Vector3(HorizontalScale, VerticalScale, HorizontalScale);

            /* Medium hangs and mountains, sparse. */
            var set1 = Noise.GetPerlinSetWithFrequency(offset, size, scale, 0.0025f);
            set1 = MultiplySets(
                set1,
                TransformSet(Noise.GetSimplexSetWithFrequency(Offset, size, scale, 0.00075f), F => F)
            );
            set1 = MultiplySetsDimensional(
                set1,
                TransformSet(Noise.GetSimplexSetWithFrequency(Offset.Xz(), size.Xz(), scale.Xz(), 0.001f),
                    F => (F - new Vector<float>(0.25f)).Clamp01() * 2),
                size
            );
            AddSet(DensityMap, set1, F => ((F - new Vector<float>(0.015f)) * 2.5f).Clamp01() * 32.0f * Chunk.BlockSize);

            var set = Noise.GetPerlinFractalSetWithFrequency(offset, size, scale, 0.00025f);
            set = MultiplySets(
                set,
                TransformSet(Noise.GetPerlinSetWithFrequency(offset, size, scale, 0.00175f), F => F)
            );
            set = MultiplySetsDimensional(
                set,
                TransformSet(Noise.GetSimplexSetWithFrequency(Offset.Xz(), size.Xz(), scale.Xz(), 0.0008f),
                    F => F.Clamp01() * 3f),
                size
            );
            AddSet(DensityMap, set, F => F.Clamp01() * 256.0f * Chunk.BlockSize);

            /* Small set, generate high frequency noise to avoid making the terrain smooth */
            var smallSet = MultiplySets(
                Noise.GetSimplexSetWithFrequency(offset, size, scale, 0.2f),
                Noise.GetSimplexSetWithFrequency(offset, size, scale, 0.075f)
            );
            AddSet(DensityMap, smallSet, F => F * -1.0f);
        }

        public override void BuildHeightMap(FastNoiseSIMD Noise, float[][] HeightMap, BlockType[][] TypeMap,
            int Width, float Scale, Vector2 Offset)
        {
            base.BuildHeightMap(Noise, HeightMap, TypeMap, Width, Scale, Offset);
            /* The start menu's backdrop keeps the plain hills. */
            if (GameManager.InStartMenu) return;
            for (var i = 0; i < Width; ++i)
            for (var j = 0; j < Width; ++j)
                HeightMap[i][j] = TerrainStyles.Shape(HeightMap[i][j], Offset.X + i * Scale, Offset.Y + j * Scale);
        }

        protected override void DoBuildHeightMap(FastNoiseSIMD Noise, float[][] HeightMap, BlockType[][] TypeMap,
            int Width, float Scale, Vector2 Offset)
        {
            var baseSet = Noise.GetPerlinSetWithFrequency(Offset, new Vector2(Width, Width), new Vector2(Scale, Scale),
                0.000025f);
            AddSet(HeightMap, baseSet, F => (F + 0.25f).Clamp01() * 32.0f);

            var bigMountain =
                Noise.GetPerlinSetWithFrequency(Offset, new Vector2(Width, Width), new Vector2(Scale, Scale), 0.0005f);
            AddSet(HeightMap, bigMountain, F => F.Clamp01() * 128.0f);

            var lakeSet = Noise.GetPerlinSetWithFrequency(Offset, new Vector2(Width, Width), new Vector2(Scale, Scale),
                0.00055f);
            AddSet(HeightMap, lakeSet, F => (F - 0.2f).Clamp01() * -80.0f);

            if (!GameManager.InStartMenu)
            {
                /* Sparse lakes */
                var sparseLakeSet = Noise.GetPerlinSetWithFrequency(Offset, new Vector2(Width, Width),
                    new Vector2(Scale, Scale), 0.0005f);
                sparseLakeSet = MultiplySets(
                    sparseLakeSet,
                    TransformSet(
                        Noise.GetSimplexSetWithFrequency(Offset, new Vector2(Width, Width), new Vector2(Scale, Scale),
                            0.00075f), F => F)
                );
                AddSet(HeightMap, sparseLakeSet, F => F.Clamp01() * -128.0f);
            }

            AddConstant(HeightMap, BiomePool.SeaLevel);
        }
        
    }
}