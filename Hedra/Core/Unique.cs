using System;
using System.Numerics;

namespace Hedra.Core
{
    public static class Unique
    {
        /* Deterministic per-coordinate seed for the current world. */
        public static int GenerateSeed(Vector2 Offset)
        {
            return GenerateSeed(Offset, World.Provider?.Seed ?? 0);
        }

        /* Mixes the world seed with both coordinates. The previous version ignored the world seed (every world got
         * the same vegetation and structure layouts), mirrored across the axes through Math.Abs, and threw on
         * Math.Abs(int.MinValue). */
        public static int GenerateSeed(Vector2 Offset, int WorldSeed)
        {
            unchecked
            {
                var hash = (ulong)(uint)WorldSeed;
                hash = Mix(hash ^ ((ulong)(uint)(int)Offset.X * 0x9E3779B97F4A7C15UL));
                hash = Mix(hash ^ ((ulong)(uint)(int)Offset.Y * 0xC2B2AE3D27D4EB4FUL));
                return (int)(hash ^ (hash >> 32));
            }
        }

        /* SplitMix64 finalizer */
        private static ulong Mix(ulong Value)
        {
            unchecked
            {
                Value += 0x9E3779B97F4A7C15UL;
                Value = (Value ^ (Value >> 30)) * 0xBF58476D1CE4E5B9UL;
                Value = (Value ^ (Value >> 27)) * 0x94D049BB133111EBUL;
                return Value ^ (Value >> 31);
            }
        }

        public static int RandomSeed()
        {
            return RandomSeed(Utils.Rng);
        }

        public static int RandomSeed(Random Rng)
        {
            return Rng.Next(int.MinValue, int.MaxValue);
        }
        
        public static int GetSeed(Vector2 Position)
        {
            unchecked
            {
                var seed = 17;
                seed = seed * 31 + Position.X.GetHashCode();
                seed = seed * 31 + Position.Y.GetHashCode();
                seed = seed * 31 + World.Seed.GetHashCode();
                return seed;
            }
        }
    }
}
