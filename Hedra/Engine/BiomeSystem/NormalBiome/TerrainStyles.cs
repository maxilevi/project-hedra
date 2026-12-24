using System;
using Hedra.Engine.Generation;
using Hedra.Game;

namespace Hedra.Engine.BiomeSystem.NormalBiome
{
    /// <summary>
    ///     Reshapes the overworld height map into distinct landscapes a few kilometres across: terraced highlands,
    ///     flat lowlands with flat-topped buttes (mesas), sharp mountain ridges (peaks) and flat wetlands dotted with
    ///     ponds. Elsewhere the rolling hills are left as they are. Styles come from low-frequency noise of the world
    ///     position, not the region, so they blend smoothly and chunks, distant terrain and structure placement all
    ///     agree on the height of every column.
    /// </summary>
    public static class TerrainStyles
    {
        /* World units per style patch, roughly; each style covers about a fifth of the land. */
        private const float StyleScale = 1f / 3200f;

        /// <param name="Height">The surface height in blocks.</param>
        /// <param name="X">World X in units.</param>
        /// <param name="Z">World Z in units.</param>
        public static float Shape(float Height, float X, float Z)
        {
            var sea = BiomePool.SeaLevel;
            var relief = Height - sea;
            /* Lakes and the sea keep their shape. */
            if (relief <= 0) return Height;

            var highlands = Weight(Noise(X * StyleScale + 1700f, Z * StyleScale - 4100f));
            var mesas = Weight(Noise(X * StyleScale - 5300f, Z * StyleScale + 2900f));
            var peaks = Weight(Noise(X * StyleScale + 7700f, Z * StyleScale + 6100f));
            var wetlands = Weight(Noise(X * StyleScale - 900f, Z * StyleScale - 8300f));
            /* The land around the spawn point stays gentle hills. */
            var fromSpawn = MathF.Sqrt((X - GeneralSettings.SpawnPoint.X) * (X - GeneralSettings.SpawnPoint.X) +
                                       (Z - GeneralSettings.SpawnPoint.Z) * (Z - GeneralSettings.SpawnPoint.Z));
            var away = SmoothStep(1200f, 2500f, fromSpawn);
            highlands *= away;
            mesas *= away;
            peaks *= away;
            wetlands *= away;
            var total = highlands + mesas + peaks + wetlands;
            if (total < 1e-4f) return Height;
            if (total > 1)
            {
                highlands /= total;
                mesas /= total;
                peaks /= total;
                wetlands /= total;
            }

            /* Smooth the shore: styles fade out over the first blocks above the water. */
            var shore = SmoothStep(0f, 3f, relief);
            var shaped = relief;
            if (highlands > 0) shaped += highlands * shore * (Highlands(relief) - relief);
            if (mesas > 0) shaped += mesas * shore * (Mesas(relief, X, Z) - relief);
            if (peaks > 0) shaped += peaks * shore * (Peaks(relief, X, Z) - relief);
            if (wetlands > 0) shaped += wetlands * (Wetlands(relief, X, Z) - relief);
            return sea + shaped;
        }

        /* Raised land cut into steps: long flat treads and short steep risers. */
        private static float Highlands(float Relief)
        {
            const float step = 8f;
            var raised = Relief * 1.5f + 10f;
            var t = raised / step;
            var floor = MathF.Floor(t);
            return (floor + SmoothStep(.72f, 1f, t - floor)) * step;
        }

        /* Low flat ground with buttes: flat tops and near vertical walls. */
        private static float Mesas(float Relief, float X, float Z)
        {
            var shape = Noise(X / 380f, Z / 380f) + .35f * Noise(X / 130f + 40f, Z / 130f - 70f);
            var butte = SmoothStep(.38f, .46f, shape);
            /* A second, higher tier on the larger buttes. */
            var tier = SmoothStep(.62f, .68f, shape);
            return 3f + Relief * .3f + butte * 30f + tier * 18f;
        }

        /* Long sharp ridges along the zero lines of a noise field, tallest where a second ridge crosses. */
        private static float Peaks(float Relief, float X, float Z)
        {
            var ridge = 1f - MathF.Abs(Noise(X / 1400f + 11f, Z / 1400f - 23f));
            var detail = 1f - MathF.Abs(Noise(X / 480f - 31f, Z / 480f + 17f));
            ridge = ridge * ridge * ridge;
            return Relief + 130f * ridge * (.75f + .25f * detail * detail);
        }

        /* Almost flat ground just above the water, broken by shallow ponds. */
        private static float Wetlands(float Relief, float X, float Z)
        {
            /* Over 2 blocks above the water, so it is grass rather than sand. */
            var ground = 2.4f + MathF.Min(Relief, 40f) * .08f;
            var pond = SmoothStep(.25f, .38f, Noise(X / 110f + 5f, Z / 110f + 9f));
            return ground - pond * 4.5f;
        }

        private static float Weight(float Value)
        {
            return SmoothStep(.28f, .48f, Value);
        }

        private static float Noise(float X, float Z)
        {
            return (float)OpenSimplexNoise.Evaluate(X, Z);
        }

        private static float SmoothStep(float Edge0, float Edge1, float X)
        {
            var t = Math.Clamp((X - Edge0) / (Edge1 - Edge0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
