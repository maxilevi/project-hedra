using Hedra.Core;
using System;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.CacheSystem;
using Hedra.Engine.EntitySystem;
using Hedra.Engine.EntitySystem.BossSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.ItemSystem;
using Hedra.Engine.Management;
using Hedra.Items;
using Hedra.Localization;
using Hedra.Numerics;
using Hedra.Rendering;

namespace Hedra.Engine.StructureSystem.Overworld
{
    public class GiantTreeDesign : CompletableStructureDesign<GiantTree>
    {
        private static readonly MobType[] AllowedMobTypes = new[]
        {
            MobType.GiantBeetle,
            MobType.GorillaWarrior,
            MobType.Troll,
            MobType.Golem
        };
        public override int StructureChance => StructureGrid.GiantTreeChance;
        public override int PlateauRadius { get; } = 700;
        public override VertexData Icon => CacheManager.GetModel(CacheItem.BossIcon);
        public override bool CanSpawnInside => false;

        public override string DisplayName => Translations.Get("structure_giant_tree");

        public override bool ShowsFromAfar => true;

        public override VertexData BuildFarModel(Vector3 Position)
        {
            var region = World.BiomePool.GetRegion(Position);
            var rng = BuildRng(Position);
            var model = CacheManager.GetModel(CacheItem.GiantTree).Clone();
            model.Transform(Matrix4x4.CreateScale(Vector3.One * 100f) *
                            Matrix4x4.CreateRotationY(rng.NextFloat() * 360 * Mathf.Radian) *
                            Matrix4x4.CreateTranslation(Position + Vector3.UnitY * 7f));
            model.Color(AssetManager.ColorCode0, region.Colors.WoodColor);
            model.Color(AssetManager.ColorCode1, region.Colors.LeavesColor);
            model.Color(AssetManager.ColorCode2, region.Colors.LeavesColor * .8f);
            return model;
        }

        public override void Build(CollidableStructure Structure)
        {
            var position = Structure.Position;
            var region = World.BiomePool.GetRegion(position);
            var rng = new Random(Unique.GenerateSeed(position.Xz()) ^ 0x5bd1e995); // was (x/11)*(z/13): zero on the axes and overflowing far out
            var originalModel = CacheManager.GetModel(CacheItem.GiantTree);
            var model = originalModel.ShallowClone();

            var scaleMatrix = Matrix4x4.CreateScale(Vector3.One * 100f);
            var transMatrix = Matrix4x4.CreateRotationY(rng.NextFloat() * 360 * Mathf.Radian);
            transMatrix *= Matrix4x4.CreateTranslation(position + Vector3.UnitY * 7f);
            model.Transform(scaleMatrix * transMatrix);

            model.Color(AssetManager.ColorCode0, region.Colors.WoodColor);
            model.Color(AssetManager.ColorCode1, region.Colors.LeavesColor);
            model.Color(AssetManager.ColorCode2, region.Colors.LeavesColor * .8f);

            model.AddWindValues();
            var treeRng = rng.NextFloat();
            for (var i = 0; i < model.Extradata.Count; i++)
                model.Extradata[i] = Mathf.Pack(new Vector2(model.Extradata[i] * 2.5f, treeRng), 2048);
            model.GraduateColor(Vector3.UnitY);

            var shapes = CacheManager.GetShape(originalModel).DeepClone();
            for (var i = 0; i < shapes.Count; i++) shapes[i].Transform(scaleMatrix * transMatrix);
            Structure.AddCollisionShape(shapes.ToArray());
            Structure.AddStaticElement(model);
            DoWhenChunkReady(position, P => PlaceBoss(P, region, Structure, transMatrix, rng), Structure);
        }

        private void PlaceBoss(Vector3 Position, Region Region, CollidableStructure Structure, Matrix4x4 TransMatrix,
            Random Rng)
        {
            var chestOffset = Vector3.UnitZ * 10f + Vector3.UnitX * -80f;
            var chestPosition = Vector3.Transform(chestOffset, TransMatrix);
            var treeBoss = BossGenerator.Generate(AllowedMobTypes,
                Vector3.Transform(chestOffset - Vector3.UnitZ * 50, TransMatrix),
                Rng);
            ((GiantTree)Structure.WorldObject).Boss = treeBoss;

            var chest = World.SpawnChest(
                new Vector3(chestPosition.X, Structure.Position.Y, chestPosition.Z),
                ItemPool.Grab(new ItemPoolSettings(ItemTier.Uncommon)
                {
                    RandomizeTier = false
                })
            );
            chest.Condition += () => treeBoss == null || treeBoss.IsDead;
            chest.Rotation = Vector3.UnitY * 90f;
            ((GiantTree)Structure.WorldObject).Chest = chest;
            Structure.WorldObject.AddChildren(chest);
        }

        protected override CollidableStructure Setup(Vector3 TargetPosition, Random Rng)
        {
            return base.Setup(TargetPosition, Rng, new GiantTree(TargetPosition));
        }

        protected override bool SetupRequirements(ref Vector3 TargetPosition, Vector2 ChunkOffset, Region Biome,
            IRandom Rng)
        {
            var height = Biome.Generation.GetMaxHeight(TargetPosition.X, TargetPosition.Z);
            return height > BiomePool.SeaLevel;
        }

        protected override string GetShortDescription(GiantTree Structure)
        {
            return Translations.Get("quest_complete_structure_short_giant_tree",
                Structure.Boss?.Name ?? Translations.Get("the_boss"));
        }

        protected override string GetDescription(GiantTree Structure)
        {
            return Translations.Get("quest_complete_structure_description_giant_tree",
                Structure.Boss?.Name ?? Translations.Get("the_boss"), DisplayName);
        }
    }
}