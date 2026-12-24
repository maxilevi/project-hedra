using Hedra.Engine.Generation;

namespace Hedra.Engine.PlantSystem.Ground
{
    /// <summary>
    ///     Low-frequency masks that group ground details into patches a few hundred units wide, so walking
    ///     around passes from a flower meadow to a boulder field to a mushroom glade instead of the same even
    ///     sprinkle everywhere. Each returns about -1..1 from the world noise, deterministic for the seed.
    /// </summary>
    public static class GroundPatches
    {
        public static float Meadow(float X, float Z) => World.GetNoise(X * .0034f + 311f, Z * .0034f - 97f);
        public static float Rocky(float X, float Z) => World.GetNoise(X * .0026f - 733f, Z * .0026f + 419f);
        public static float Damp(float X, float Z) => World.GetNoise(X * .0041f + 157f, Z * .0041f + 883f);
        public static float Deadwood(float X, float Z) => World.GetNoise(X * .0022f - 271f, Z * .0022f - 641f);

        /// <summary>Small swirls of lighter and darker grass, shared by near and far terrain.</summary>
        public static float GrassTint(float X, float Z) => World.GetNoise(X * .0095f - 53f, Z * .0095f + 29f) * .22f;
    }
}
