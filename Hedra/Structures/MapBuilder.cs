using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Threading;
using Hedra.BiomeSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.StructureSystem;
using Hedra.Numerics;

namespace Hedra.Structures
{
    public class MapBuilder
    {
        private static ConcurrentDictionary<Vector3, StructureDesign> _cache;
        private static readonly CollidableStructure[] EmptyItems = new CollidableStructure[0];
        private static readonly ThreadLocal<RandomDistribution> Distribution = new(() => new RandomDistribution());

        static MapBuilder()
        {
            _cache = new ConcurrentDictionary<Vector3, StructureDesign>();
        }

        public static StructureDesign Sample(Vector3 Position, Region Biome)
        {
            if (_cache.TryGetValue(Position, out var cachedDesign))
                return cachedDesign;

            //var designAtPosition = World.StructureHandler.StructureItems
            //    .FirstOrDefault(C => C.MapPosition == World.ToChunkSpace(Position))?.Design;
            //if (designAtPosition != null) return designAtPosition;

            var chunkOffset = World.ToChunkSpace(Position);
            var design = StructureGrid.Sample(chunkOffset, Biome.Structures.Designs);
            if (design != null && SampleDesign(design, chunkOffset, Biome, Distribution.Value, EmptyItems))
            {
                Remember(Position, design);
                return design;
            }
            
            Remember(Position, null);
            return null;
        }

        /* Sampling only depends on the position, so entries can be dropped safely. Without a bound the cache grew
         * with every chunk offset ever visited. */
        private const int MaxCachedPositions = 1 << 15;
        private static int _cachedCount;

        private static void Remember(Vector3 Position, StructureDesign Design)
        {
            if (!_cache.TryAdd(Position, Design)) return;
            if (Interlocked.Increment(ref _cachedCount) <= MaxCachedPositions) return;
            Interlocked.Exchange(ref _cachedCount, 0);
            _cache = new ConcurrentDictionary<Vector3, StructureDesign>();
        }
        
        private static bool SampleDesign(StructureDesign Design, Vector2 ChunkPosition, Region Biome,
            RandomDistribution Distribution, CollidableStructure[] Items)
        {
            Distribution.Seed = StructureDesign.BuildRngSeed(ChunkPosition);
            var targetPosition = StructureDesign.BuildTargetPosition(ChunkPosition, Distribution);
            return Design.ShouldSetup(ChunkPosition, ref targetPosition, Items, Biome, Distribution) &&
                   !StructureDesign.InterferesWithAnotherStructure(targetPosition);
        }

        public static void Discard()
        {
            Interlocked.Exchange(ref _cachedCount, 0);
            _cache = new ConcurrentDictionary<Vector3, StructureDesign>();
        }
    }
}
