using System;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Core;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Player;
using Hedra.Engine.StructureSystem.Overworld;
using Hedra.Engine.StructureSystem.VillageSystem.Builders;
using Hedra.Engine.WorldBuilding;
using Hedra.Numerics;
using Hedra.Rendering;
using Hedra.Structures;

namespace Hedra.Engine.StructureSystem
{
    public abstract class StructureDesign
    {
        private static readonly object CheckLock = new object();
        /* Designs that opt out of deferred geometry were always built one at a time; keep that, but without
         * holding CheckLock, so placement on other workers is not blocked by a build. */
        private static readonly object ImmediateBuildLock = new object();
        public virtual int SearchRadius => PlateauRadius;
        public abstract int PlateauRadius { get; }
        public abstract VertexData Icon { get; }
        public abstract bool CanSpawnInside { get; }
        public abstract int StructureChance { get; }
        public virtual int[] AmbientSongs { get; } = new int[0];
        public abstract void Build(CollidableStructure Structure);
        public virtual bool IsFixed => false;

        /// <summary>
        ///     Small discoveries placed on the dense minor grid, about one every 512 units, so there is always
        ///     something to find nearby; they are left off the map.
        /// </summary>
        public virtual bool IsMinor => false;
        protected virtual bool AllowDeferredGeometry => false;

        protected abstract CollidableStructure Setup(Vector3 TargetPosition, Random Rng);

        protected CollidableStructure Setup(Vector3 TargetPosition, Random Rng, BaseStructure Structure)
        {
            var plateau = new RoundedPlateau(TargetPosition.Xz(), PlateauRadius);
            plateau.MaxHeight = World.WorldBuilding.ApplyMultiple(plateau.Position, plateau.MaxHeight);
            var collidable = new CollidableStructure(this,
                new Vector3(TargetPosition.X, plateau.MaxHeight, TargetPosition.Z), plateau, Structure);
            Structure.Position = collidable.Position;
            return collidable;
        }

        /// <summary>Whether far terrain draws a stand-in of this structure, for those big enough to be landmarks.</summary>
        public virtual bool ShowsFromAfar => false;

        /// <summary>
        ///     The structure's model as built at Position (its centre on the ground), in world space, for far terrain
        ///     to draw until the real one loads; null when it has none.
        /// </summary>
        public virtual VertexData BuildFarModel(Vector3 Position)
        {
            return null;
        }

        protected static Random BuildRng(Vector3 Position)
        {
            return new Random(Unique.GenerateSeed(Position.Xz()) ^ 0x5bd1e995);
        }

        protected static Random BuildRng(CollidableStructure Structure)
        {
            /* The old (x / 11) * (z / 13) seed was 0 on both axes, symmetric, and overflowed far from the origin. */
            return new Random(Unique.GenerateSeed(Structure.Position.Xz()) ^ 0x5bd1e995);
        }

        public bool PlaceDesign(Vector2 ChunkPosition, RandomDistribution Distribution, Region Biome, CollidableStructure[] Items,
            bool DeferGeometry = false)
        {
            using var profile = GenerationMetrics.Measure("structure_placement_total");
            CollidableStructure placed = null;
            var lockWait = GenerationMetrics.Measure("structure_check_lock_wait");
            lock (CheckLock)
            {
                lockWait.Dispose();
                Distribution.Seed = BuildRngSeed(ChunkPosition);
                var targetPosition = BuildTargetPosition(ChunkPosition, Distribution);
                if (ShouldSetup(ChunkPosition, ref targetPosition, Items, Biome, Distribution) &&
                    !InterferesWithAnotherStructure(targetPosition))
                {
                    CollidableStructure item;
                    using (GenerationMetrics.Measure($"structure_setup_{GetType().Name}"))
                    using (World.StructureHandler.LandformLeaseScope())
                        item = Setup(targetPosition, BuildRng(ChunkPosition));
                    item.MapPosition = ChunkPosition;
                    item.IsDiscovered = true;
                    World.StructureHandler.AddStructure(item);
                    placed = item;
                }
            }

            if (placed == null) return false;
            /* Geometry is built outside CheckLock: the lock only guards the check-and-register step, and holding it
             * for a full build serialized every generation worker behind one structure. Built stays false until the
             * build finishes, which already keeps the structure from being removed early. */
            var handler = World.StructureHandler;
            if (DeferGeometry)
            {
                /* Setup registers all plateaus and groundwork, so terrain never depends on the build; it only
                 * attaches models and instances, which chunk meshing waits for within this footprint. Designs
                 * that do not allow parallel builds still build one at a time, just off the discovery path that
                 * every chunk in search range waits on. */
                var footprint = Math.Max(Math.Max(PlateauRadius, SearchRadius), placed.Mountain?.Radius * 1.5f ?? 0);
                var parallel = AllowDeferredGeometry;
                World.Builder.ProcessStructure(() =>
                {
                    if (placed.Disposed) return;
                    if (parallel) handler.Build(placed);
                    else lock (ImmediateBuildLock) handler.Build(placed);
                }, placed.Position.Xz(), footprint);
            }
            else
                lock (ImmediateBuildLock)
                    handler.Build(placed);
            return true;
        }

        public static bool InterferesWithAnotherStructure(Vector3 TargetPosition)
        {
            return World.StructureHandler.StructureExistsAtPosition(TargetPosition);
        }

        public virtual bool ShouldRemove(CollidableStructure Structure)
        {
            var chunkOffset = World.ToChunkSpace(Structure.Position);
            /* Inclusive upper bound: discovery registers offsets in [-k, k), so the chunk k widths away still
             * references this structure's offset. */
            for (var x = Math.Min(-2, -SearchRadius / Chunk.Width * 2);
                x <= Math.Max(2, SearchRadius / Chunk.Width * 2);
                x++)
            for (var z = Math.Min(-2, -SearchRadius / Chunk.Width * 2);
                z <= Math.Max(2, SearchRadius / Chunk.Width * 2);
                z++)
            {
                var offset = new Vector2(chunkOffset.X + x * Chunk.Width, chunkOffset.Y + z * Chunk.Width);
                if (World.GetChunkByOffset(offset) != null)
                    return false;
            }

            return true;
        }

        public static Random BuildRng(Vector2 Offset)
        {
            return BiomeGenerator.GenerateRng(Offset);
        }

        public static int BuildRngSeed(Vector2 Offset)
        {
            return Unique.GenerateSeed(Offset);
        }

        public static Vector3 BuildTargetPosition(Vector2 ChunkOffset, IRandom Rng)
        {
            return new Vector3(ChunkOffset.X + Rng.NextFloat() * Chunk.Width, 0, ChunkOffset.Y + Rng.NextFloat() * Chunk.Width);
        }

        public virtual bool ShouldSetup(Vector2 ChunkOffset, ref Vector3 TargetPosition, CollidableStructure[] Items,
            Region Biome, IRandom Rng)
        {
            var shouldBe = SetupRequirements(ref TargetPosition, ChunkOffset, Biome, Rng);
            if (World.BiomePool.Type == WorldType.Overworld)
            {
                shouldBe &= (TargetPosition - World.SpawnPoint).Xz().LengthSquared() > 512 * 512;
                shouldBe &= (TargetPosition - World.SpawnVillagePoint).Xz().LengthSquared() >
                            VillageDesign.MaxVillageRadius * 1.5f * VillageDesign.MaxVillageRadius * 1.5f;
            }

            return shouldBe && ShouldBuild(TargetPosition, Items, Biome.Structures.Designs);
        }

        protected virtual bool ShouldBuild(Vector3 NewPosition, CollidableStructure[] Items, StructureDesign[] Designs)
        {
            return !AlreadySpawnedStructure(NewPosition, Items);
        }

        private bool AlreadySpawnedStructure(Vector3 NewPosition, CollidableStructure[] Items)
        {
            lock (Items)
            {
                for (var i = 0; i < Items.Length; i++)
                    if (Items[i].Design.GetType() == GetType() &&
                        (NewPosition.Xz() - Items[i].Position.Xz()).LengthFast() < .05f)
                        return true;
            }

            return false;
        }

        protected abstract bool SetupRequirements(ref Vector3 TargetPosition, Vector2 ChunkOffset, Region Biome,
            IRandom Rng);

        protected static void DoWhenChunkReady(Vector3 Position, Action<Vector3> Do, CollidableStructure Structure)
        {
            DecorationsPlacer.PlaceWhenWorldReady(Position, P => TaskScheduler.Parallel(() => Do(P)),
                () => Structure.Disposed);
        }

        public bool MeetsRequirements(Vector2 ChunkOffset)
        {
            return World.Seed != World.MenuSeed;
        }

        public virtual void OnEnter(IPlayer Player)
        {
        }

        protected static bool InWater(Vector3 TargetPosition, Region Biome)
        {
            return Biome.Generation.GetMaxHeight(TargetPosition.X, TargetPosition.Z) > BiomePool.SeaLevel &&
                   Biome.Generation.RiverAtPoint(TargetPosition.X, TargetPosition.Z) < 0.005f;
        }
    }
}
