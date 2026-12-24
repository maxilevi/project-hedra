using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Rendering;
using Hedra.Core;
using Hedra.Engine.ItemSystem;
using Hedra.Engine.WorldBuilding;
using Hedra.Items;
using Hedra.Numerics;
using Hedra.Rendering;
using BulletSharp;

namespace Hedra.Engine.StructureSystem.Overworld
{
    /// <summary>
    ///     Base of the small discoveries placed on the dense minor grid: no icon on the map, a small plateau and
    ///     static models with their collision shapes.
    /// </summary>
    public abstract class DiscoveryDesign : StructureDesign
    {
        public override VertexData Icon => null;
        public override bool CanSpawnInside => false;
        public override bool IsMinor => true;

        protected override CollidableStructure Setup(Vector3 TargetPosition, Random Rng)
        {
            var structure = base.Setup(TargetPosition, Rng, new Discovery(TargetPosition));
            structure.Mountain.Radius = PlateauRadius * .6f;
            return structure;
        }

        protected override bool SetupRequirements(ref Vector3 TargetPosition, Vector2 ChunkOffset, Region Biome,
            IRandom Rng)
        {
            return InWater(TargetPosition, Biome);
        }

        protected static void AddModel(CollidableStructure Structure, CacheItem Item, Matrix4x4 Transformation,
            Func<VertexData, VertexData> Paint)
        {
            var original = CacheManager.GetModel(Item);
            var model = Paint(original.Clone());
            model.Transform(Transformation);
            Structure.AddStaticElement(model);
            Structure.AddCollisionShape(CacheManager.GetShape(original).DeepClone()
                .Select(S => S.Transform(Transformation)).ToArray());
        }

        protected static void AddChest(CollidableStructure Structure, Vector3 Position, Random Rng)
        {
            var chest = World.SpawnChest(Position, ItemPool.Grab(new ItemPoolSettings(ItemTier.Uncommon)));
            chest.Rotation = Vector3.UnitY * Rng.Next(0, 360);
            Structure.WorldObject.AddChildren(chest);
        }

        protected static Vector4 StoneColor(Random Rng)
        {
            var shade = .42f + Rng.NextFloat() * .14f;
            return new Vector4(shade, shade * .97f, shade * .92f, 1);
        }
    }

    /// <summary>A loot chest half hidden in a pile of boulders.</summary>
    public class TreasureDesign : DiscoveryDesign
    {
        public override int PlateauRadius => 64;
        public override int StructureChance => StructureGrid.TreasureChance;

        public override void Build(CollidableStructure Structure)
        {
            var rng = BuildRng(Structure);
            var center = Structure.Position;
            var boulders = 4 + rng.Next(0, 3);
            var start = rng.NextFloat() * MathF.PI * 2;
            for (var i = 0; i < boulders; ++i)
            {
                /* A crescent of boulders that leaves the chest visible from one side. */
                var angle = start + i / (float)boulders * MathF.PI * 1.5f;
                var distance = 20f + rng.NextFloat() * 8f;
                var position = center + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * distance;
                var scale = 13f + rng.NextFloat() * 9f;
                var color = StoneColor(rng);
                AddModel(Structure, CacheItem.Rock,
                    Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(rng.NextFloat() * MathF.PI * 2) *
                    Matrix4x4.CreateTranslation(position - Vector3.UnitY * scale * .4f),
                    M =>
                    {
                        M.Paint(color);
                        M.GraduateColor(Vector3.UnitY);
                        return M;
                    });
            }

            AddChest(Structure, center, rng);
        }
    }

    /// <summary>A ruined ring of standing stones, some fallen, sometimes guarding a chest.</summary>
    public class StandingStonesDesign : DiscoveryDesign
    {
        public override int PlateauRadius => 96;
        public override int StructureChance => StructureGrid.StandingStonesChance;

        public override void Build(CollidableStructure Structure)
        {
            var rng = BuildRng(Structure);
            var center = Structure.Position;
            var stones = 6 + rng.Next(0, 3);
            var radius = 34f + rng.NextFloat() * 10f;
            var start = rng.NextFloat() * MathF.PI * 2;
            for (var i = 0; i < stones; ++i)
            {
                /* A gap or two, where stones went missing. */
                if (rng.Next(0, 6) == 0) continue;
                var angle = start + i / (float)stones * MathF.PI * 2;
                var position = center + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * radius;
                var fallen = rng.Next(0, 4) == 0;
                var scale = new Vector3(3.2f, 5.5f + rng.NextFloat() * 3f, 3.2f);
                var tilt = fallen
                    ? Matrix4x4.CreateRotationZ(MathF.PI * .47f) * Matrix4x4.CreateTranslation(0, 3f, 0)
                    : Matrix4x4.CreateRotationZ((rng.NextFloat() - .5f) * .25f);
                var color = StoneColor(rng);
                var dark = color * .7f;
                dark.W = 1;
                AddModel(Structure, CacheItem.Obelisk,
                    Matrix4x4.CreateScale(scale) * tilt * Matrix4x4.CreateRotationY(-angle) *
                    Matrix4x4.CreateTranslation(position),
                    M =>
                    {
                        M.Color(new Vector4(.2f, .2f, .2f, 1f), dark);
                        M.Color(new Vector4(.6f, .6f, .6f, 1f), color);
                        M.Extradata.Clear();
                        M.FillExtraData(WorldRenderer.NoHighlightFlag);
                        return M;
                    });
            }

            if (rng.Next(0, 3) == 0) AddChest(Structure, center, rng);
        }
    }
}
