using System;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Rendering;
using Hedra.Engine.Management;
using Hedra.Numerics;
using Hedra.Core;
using Hedra.Rendering;

namespace Hedra.Engine.PlantSystem.Ground
{
    /// <summary>Small bright flowers, the sunflower model shrunk and repainted.</summary>
    public class WildflowerDesign : WeedDesign
    {
        private static readonly Vector4[] Petals =
        {
            new Vector4(.98f, .84f, .2f, 1),
            new Vector4(.97f, .96f, .92f, 1),
            new Vector4(.95f, .45f, .62f, 1),
            new Vector4(.62f, .45f, .95f, 1),
            new Vector4(.98f, .55f, .2f, 1),
            new Vector4(.4f, .62f, .98f, 1)
        };

        /* The petal colour baked into the sunflower model; stem and leaves use colour codes 0 and 1. */
        private static readonly Vector4 SunflowerPetals = new Vector4(231 / 255f, 160 / 255f, 0, 1);

        public override CacheItem Type => CacheItem.Sunflower;

        public override Matrix4x4 TransMatrix(Vector3 Position, Random Rng)
        {
            var transformation = base.TransMatrix(Position, Rng);
            return transformation == default ? transformation : Matrix4x4.CreateScale(.75f + Rng.NextFloat() * .3f) * transformation;
        }

        protected override void ApplyPaint(NativeVertexData Data, Region Region, Random Rng)
        {
            /* One colour per patch spot, so meadows come in drifts of a colour rather than confetti. */
            Data.Color(SunflowerPetals, Petals[Rng.Next(0, Petals.Length)]);
            Data.Color(AssetManager.ColorCode0, new Vector4((Region.Colors.GrassColor * 1.1f).Xyz(), 1));
            Data.Color(AssetManager.ColorCode1, new Vector4((Region.Colors.GrassColor * .8f).Xyz(), 1));
        }
    }

    public class WildflowerPlacementDesign : PlacementDesign
    {
        private readonly PlantDesign _design = new WildflowerDesign();

        public override bool CanBeHidden => true;

        public override PlantDesign GetDesign(Vector3 Position, Chunk UnderChunk, Random Rng) => _design;

        public override bool ShouldPlace(Vector3 Position, Chunk UnderChunk)
        {
            var meadow = GroundPatches.Meadow(Position.X, Position.Z);
            if (meadow < .25f || World.MenuSeed == World.Seed) return false;
            if (World.GetHighestBlockAt(Position.X, Position.Z).Type != BlockType.Grass) return false;
            /* Thicker towards the middle of the meadow. */
            return UnderChunk.Landscape.RandomGen.Next(0, meadow > .5f ? 5 : 12) == 1;
        }
    }

    /// <summary>The usual rock, two to four times as big.</summary>
    public class BoulderDesign : RockDesign
    {
        public override Matrix4x4 TransMatrix(Vector3 Position, Random Rng)
        {
            var transformation = base.TransMatrix(Position, Rng);
            return transformation == default ? transformation : Matrix4x4.CreateScale(2f + Rng.NextFloat() * 2f) * transformation;
        }
    }

    public class BoulderFieldPlacementDesign : PlacementDesign
    {
        private readonly PlantDesign _design = new BoulderDesign();

        public override PlantDesign GetDesign(Vector3 Position, Chunk UnderChunk, Random Rng) => _design;

        public override bool ShouldPlace(Vector3 Position, Chunk UnderChunk)
        {
            if (GroundPatches.Rocky(Position.X, Position.Z) < .4f || World.MenuSeed == World.Seed) return false;
            var block = World.GetHighestBlockAt(Position.X, Position.Z).Type;
            return block != BlockType.Water && block != BlockType.Seafloor &&
                   UnderChunk.Landscape.RandomGen.Next(0, 110) == 1;
        }
    }

    public class MushroomPatchPlacementDesign : PlacementDesign
    {
        private readonly PlantDesign _design = new MushroomDesign();

        public override PlantDesign GetDesign(Vector3 Position, Chunk UnderChunk, Random Rng) => _design;

        public override bool ShouldPlace(Vector3 Position, Chunk UnderChunk)
        {
            if (GroundPatches.Damp(Position.X, Position.Z) < .45f || World.MenuSeed == World.Seed) return false;
            var block = World.GetHighestBlockAt(Position.X, Position.Z).Type;
            return (block == BlockType.Grass || block == BlockType.Dirt) &&
                   UnderChunk.Landscape.RandomGen.Next(0, 90) == 1;
        }
    }

    public class FallenLogPlacementDesign : PlacementDesign
    {
        private readonly PlantDesign _log = new WoodLogDesign();
        private readonly PlantDesign _stump = new TreeStumpDesign();

        public override PlantDesign GetDesign(Vector3 Position, Chunk UnderChunk, Random Rng) =>
            Rng.Next(0, 3) == 0 ? _stump : _log;

        public override bool ShouldPlace(Vector3 Position, Chunk UnderChunk)
        {
            if (GroundPatches.Deadwood(Position.X, Position.Z) < .45f || World.MenuSeed == World.Seed) return false;
            var block = World.GetHighestBlockAt(Position.X, Position.Z).Type;
            return (block == BlockType.Grass || block == BlockType.Dirt) &&
                   UnderChunk.Landscape.RandomGen.Next(0, 1400) == 1;
        }
    }
}
