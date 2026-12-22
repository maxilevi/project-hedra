/*
 * Author: Zaphyk
 * Date: 17/02/2016
 * Time: 12:00 a.m.
 *
 */

using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.BiomeSystem;
using Hedra.Engine.BiomeSystem.GhostTown;
using Hedra.Engine.BiomeSystem.NormalBiome;
using Hedra.Engine.BiomeSystem.ShroomDimension;
using Hedra.Engine.BiomeSystem.UndeadBiome;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Numerics;

namespace Hedra.Engine.BiomeSystem
{
    /// <summary>
    ///     Description of BiomePool.
    /// </summary>
    public class BiomePool : IBiomePool
    {
        public const int SeaLevel = 8;
        public const float PathHeight = RiverWaterLevel;
        public const float RiverMaxHeight = RiverWaterLevel - .5f;
        public const float RiverMinHeight = SeaLevel - 2;
        public const float RiverMinClipDistance = RiverFloorLevel - 1;
        public const float RiverSeaFloorMax = RiverWaterLevel + 1;
        public const float RiverWaterLevel = 13.25f;
        public const float RiverFloorLevel = RiverWaterLevel - BaseBiomeGenerationDesign.RiverDepth;
        public const int MaxRegionsPerBiome = 8;
        public const float RiverSeaFloorMin = RiverFloorLevel - BaseBiomeGenerationDesign.RiverDepth - 2 - 100;
        private readonly Dictionary<int, Region> _regionCache;

        private readonly Voronoi _voronoi;
        /* VoronoiQuery keeps a mutable cell cache, so each thread gets its own. It used to be shared under the
         * region lock, which serialized every biome lookup from every generation worker. */
        [ThreadStatic] private static Voronoi _threadQueryOwner;
        [ThreadStatic] private static VoronoiQuery _threadQuery;
        private BiomeDesign[] _biomeDesigns;
        private Dictionary<WorldType, BiomeDesign[]> _designsMap;
        private Dictionary<WorldType, Type> _generatorMap;

        public BiomePool(WorldType Type)
        {
            this.Type = Type;
            _regionCache = new Dictionary<int, Region>();
            _voronoi = new Voronoi();
            BuildMappings();
        }

        public BiomeGenerator GetGenerator(Chunk Chunk)
        {
            return (BiomeGenerator)Activator.CreateInstance(_generatorMap[Type], Chunk);
        }

        public Region GetRegion(Vector3 Position)
        {
            /* Double precision: with seeds up to ~2e9 the float offset (~2e5) snapped lookups to a ~150 unit grid. */
            var wSeed = World.Seed * 0.0001;
            if (!ReferenceEquals(_threadQueryOwner, _voronoi))
            {
                _threadQuery = new VoronoiQuery(_voronoi);
                _threadQueryOwner = _voronoi;
            }
            var voronoiHeight = (float)_threadQuery.GetValue(Position.X * .0001 + wSeed,
                Position.Z * .0001 + wSeed) * 100f;

            var regionIndex = RandomDistribution.FirstIntForSeed((int)voronoiHeight, MaxRegionsPerBiome);
            var biomeIndex = RandomDistribution.FirstIntForSeed((int)voronoiHeight + 421, _biomeDesigns.Length);

            if ((Position - World.SpawnPoint).Xz().LengthFast() < 5000) biomeIndex = 0;

            var index = (regionIndex * 100 / 13 + biomeIndex * 100 / 11) * 100;

            /* Only the cache needs the lock; it is tiny and almost always a hit */
            lock (_regionCache)
            {
                if (_regionCache.TryGetValue(index, out var cached))
                    return cached;

                var regionColors = new RegionColor(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].ColorDesign);
                var regionTrees = new RegionTree(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].TreeDesign);
                var regionStructures = new RegionStructure(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].StructureDesign);
                var regionSky = new RegionSky(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].SkyDesign);
                var regionMob = new RegionMob(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].MobDesign);
                var regionGeneration = new RegionGeneration(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].GenerationDesign);
                var regionEnviroment = new RegionEnviroment(World.Seed + regionIndex + biomeIndex,
                    _biomeDesigns[biomeIndex].EnvironmentDesign);
                var region = new Region
                {
                    Colors = regionColors,
                    Trees = regionTrees,
                    Structures = regionStructures,
                    Sky = regionSky,
                    Mob = regionMob,
                    Generation = regionGeneration,
                    Environment = regionEnviroment
                };

                _regionCache.Add(index, region);

                return _regionCache[index];
            }
        }

        public RegionColor GetAverageRegionColor(Vector3 Offset)
        {
            var center = GetRegion(Offset).Colors;
            var origin = new Vector2(Offset.X, Offset.Z);
            var west = GetOffsetRegion(origin, -1, 0, 4f).Colors;
            var east = GetOffsetRegion(origin, 1, 0, 4f).Colors;
            var north = GetOffsetRegion(origin, 0, -1, 4f).Colors;
            var south = GetOffsetRegion(origin, 0, 1, 4f).Colors;
            // Preserve every lookup and its order. Only allocate interpolation
            // inputs when distinct regions actually need blending.
            if (center == west && center == east && center == north && center == south) return center;
            return RegionColor.Interpolate(center, west, east, north, south);
        }

        public Region GetPredominantBiome(Chunk Chunk)
        {
            return GetPredominantBiome(
                new Vector2(Chunk.OffsetX + Chunk.Width * .5f, Chunk.OffsetZ + Chunk.Width * .5f));
        }

        public WorldType Type { get; }

        public BiomeDesign GetBiomeDesign(Vector3 Offset)
        {
            var voronoiHeight = VoronoiFormula(Offset);
            return _biomeDesigns[new Random((int)voronoiHeight).Next(0, _biomeDesigns.Length)];
        }

        public Region GetAverageRegion(Vector3 Offset, float Spacing)
        {
            // Retain this API's existing X/Y sampling plane.
            var origin = new Vector2(Offset.X, Offset.Y);
            var west = GetOffsetRegion(origin, -1, 0, Spacing);
            var east = GetOffsetRegion(origin, 1, 0, Spacing);
            var north = GetOffsetRegion(origin, 0, -1, Spacing);
            var south = GetOffsetRegion(origin, 0, 1, Spacing);
            if (west == east && west == north && west == south) return west;
            return Region.Interpolate(west, east, north, south);
        }

        private Region GetOffsetRegion(Vector2 Origin, int X, int Z, float Spacing)
        {
            var offset = new Vector2(Origin.X + Chunk.BlockSize * X * Spacing,
                Origin.Y + Chunk.BlockSize * Z * Spacing);
            return GetRegion(offset.ToVector3());
        }

        public float VoronoiFormula(Vector3 Offset)
        {
            var wSeed = World.Seed * 0.0001;
            return (float)_voronoi.GetValue(Offset.X * .0001 + wSeed, Offset.Z * .0001 + wSeed) * 100f;
        }

        public Region GetPredominantBiome(Vector2 ChunkOffset)
        {
            return GetRegion(new Vector3(ChunkOffset.X, 0, ChunkOffset.Y));
        }

        private void BuildMappings()
        {
            _designsMap = new Dictionary<WorldType, BiomeDesign[]>
            {
                {
                    WorldType.Overworld, new[]
                    {
                        new BiomeDesign
                        {
                            ColorDesign = new NormalBiomeColors(),
                            StructureDesign = new NormalBiomeStructureDesign(),
                            TreeDesign = new NormalBiomeTreeDesign(),
                            SkyDesign = new NormalBiomeSkyDesign(),
                            MobDesign = new NormalBiomeMobDesign(),
                            GenerationDesign = new NormalBiomeGenerationDesign(),
                            EnvironmentDesign = new NormalBiomeEnvironmentDesign()
                        } /*,
                        
                        new BiomeDesign
                        {
                            ColorDesign = new SavannaBiomeColors(),
                            StructureDesign = new SavannaBiomeStructureDesign(),
                            TreeDesign = new SavannaBiomeTreeDesign(),
                            SkyDesign = new SavannaBiomeSkyDesign(),
                            MobDesign = new SavannaBiomeMobDesign(),
                            GenerationDesign = new SavannaBiomeGenerationDesign(),
                            EnvironmentDesign = new SavannaBiomeEnvironmentDesign()
                        }*/
                    }
                },
                {
                    WorldType.GhostTown, new[]
                    {
                        new BiomeDesign
                        {
                            ColorDesign = new GhostTownColorsDesign(),
                            StructureDesign = new GhostTownBiomeStructureDesign(),
                            TreeDesign = new GhostTownTreeDesign(),
                            SkyDesign = new GhostTownSkyDesign(),
                            MobDesign = new GhostTownMobDesign(),
                            GenerationDesign = new GhostTownGenerationDesign(),
                            EnvironmentDesign = new GhostTownEnvironmentDesign()
                        }
                    }
                },
                {
                    WorldType.ShroomDimension, new[]
                    {
                        new BiomeDesign
                        {
                            ColorDesign = new ShroomDimensionColorsDesign(),
                            StructureDesign = new ShroomDimensionBiomeStructureDesign(),
                            TreeDesign = new ShroomDimensionTreeDesign(),
                            SkyDesign = new ShroomDimensionSkyDesign(),
                            MobDesign = new ShroomDimensionMobDesign(),
                            GenerationDesign = new ShroomDimensionGenerationDesign(),
                            EnvironmentDesign = new ShroomDimensionEnvironmentDesign()
                        }
                    }
                }
            };
            _generatorMap = new Dictionary<WorldType, Type>
            {
                { WorldType.Overworld, typeof(LandscapeGenerator) },
                { WorldType.GhostTown, typeof(LandscapeGenerator) },
                { WorldType.ShroomDimension, typeof(LandscapeGenerator) }
            };
            _biomeDesigns = _designsMap[Type];
        }
    }
}
