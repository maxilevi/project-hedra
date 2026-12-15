/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 13/09/2016
 * Time: 08:23 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using Hedra.Engine.BiomeSystem;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.IO;
using Hedra.Engine.Steamworks;
using Hedra.Engine.WorldBuilding;
using Hedra.Framework;
using Hedra.Numerics;
using Hedra.Structures;

namespace Hedra.Engine.StructureSystem
{
    /// <summary>
    ///     Description of StructureGenerator.
    /// </summary>
    public class StructureHandler
    {
        private readonly List<StructureWatcher> _itemWatchers;
        private readonly object _lock = new ();
        /* Concurrent so lookups need no lock: GeneratePlant checks it for every plant on every worker */
        private readonly ConcurrentDictionary<Vector3, CollidableStructure> _registeredPositions;
        private readonly object _registerLock = new ();
        private bool _dirtyStructures;
        private bool _dirtyStructuresItems;
        private CollidableStructure[] _itemsCache;
        private BaseStructure[] _structureCache;
        private readonly Dictionary<Vector2, Landform> _registeredLandforms;
        private OffsetChecker _structureChecker;
        private OffsetChecker _landformChecker;
        private readonly object _landformLock = new ();

        public StructureHandler()
        {
            _registeredPositions = new ConcurrentDictionary<Vector3, CollidableStructure>();
            _itemWatchers = new List<StructureWatcher>();
            _registeredLandforms = new Dictionary<Vector2, Landform>();
            _landformChecker = new OffsetChecker();
            _structureChecker = new OffsetChecker();
            World.OnChunkDisposed += OnChunkDisposed;
        }

        public CollidableStructure[] StructureItems
        {
            get
            {
                lock (_lock)
                {
                    if (_dirtyStructuresItems || _itemsCache == null)
                    {
                        _itemsCache = _itemWatchers.Select(I => I.Structure).ToArray();
                        _dirtyStructuresItems = false;
                    }
                    return _itemsCache;
                }
            }
        }

        public StructureWatcher[] Watchers
        {
            get
            {
                lock (_lock)
                {
                    return _itemWatchers.ToArray();
                }
            }
        }

        public BaseStructure[] Structures
        {
            get
            {
                lock (_lock)
                {
                    if (_dirtyStructures || _structureCache == null)
                    {
                        _structureCache = _itemWatchers.SelectMany(
                            I => I.Structure.WorldObject.Children.Concat(new[] { I.Structure.WorldObject })
                        ).ToArray();
                        _dirtyStructures = false;
                    }
                    return _structureCache;
                }
            }
        }

        private void OnChunkDisposed(Chunk Chunk)
        {
            /* Release this chunk's discovery references first, so the removal pass sees the updated counts. */
            var offset = new Vector2(Chunk.OffsetX, Chunk.OffsetZ);
            _structureChecker.DeleteOffset(offset, (P) => {});
            ReleaseLandforms(offset);

            lock (_lock)
            {
                var removed = false;
                for (var i = _itemWatchers.Count - 1; i > -1; --i)
                {
                    var item = _itemWatchers[i];
                    if (ShouldRemove(item.Structure))
                    {
                        UnregisterStructure(item.Structure.Position.Xz().ToVector3(), item.Structure);
                        item.Dispose();
                        _itemWatchers.RemoveAt(i);
                        removed = true;
                    }
                }

                if (removed) Dirty();
            }
        }

        private void ReleaseLandforms(Vector2 Key)
        {
            _landformChecker.DeleteOffset(Key, (P) =>
            {
                lock (_landformLock)
                {
                    if (!_registeredLandforms.TryGetValue(P, out var value)) return;

                    World.WorldBuilding.RemoveLandform(value);
                    _registeredLandforms.Remove(P);
                }
            });
        }

        /* Used from MissionCore.py */
        public static List<Pair<StructureDesign, Vector3>> NearbyStructuresPositionDesigns(Vector3 Position, Type Type,
            float MaxDistance)
        {
            var radius = (int)(MaxDistance / Chunk.Width);
            var structs = new List<Pair<StructureDesign, Vector3>>();
            var chunkSpace = World.ToChunkSpace(Position);
            for (var x = -radius; x < radius; x++)
            for (var z = -radius; z < radius; z++)
            {
                var finalPosition = new Vector3(chunkSpace.X + x * Chunk.Width, 0, chunkSpace.Y + z * Chunk.Width);
                if ((finalPosition - Position).Xz().LengthSquared() > MaxDistance * MaxDistance)
                    continue;

                var region = World.BiomePool.GetRegion(finalPosition);
                var sample = MapBuilder.Sample(finalPosition, region);
                if (sample != null && sample.GetType() == Type)
                    structs.Add(new Pair<StructureDesign, Vector3>(sample, finalPosition));
            }

            return structs.OrderBy(S => (Position - S.Two).LengthFast()).ToList();
        }

        private bool ShouldRemove(CollidableStructure Structure)
        {
            /* A discovered structure must outlive every reference to its offset. Otherwise it is disposed while the
             * offset still counts as checked, and coming back never places it again. The reference check is O(1),
             * so it also skips the per-design chunk scan for most structures. */
            if (Structure.IsDiscovered && _structureChecker.IsReferenced(Structure.MapPosition)) return false;
            /* Offset is not used because this causes issues when chunks are deleted at chunk edges */
            return Structure.Design.ShouldRemove(Structure) && Structure.Built && Structure.ActiveQuests == 0;
        }

        public void CheckStructures(Vector2 ChunkOffset)
        {
            var underChunk = World.GetChunkAt(ChunkOffset.ToVector3());
            var region = underChunk != null
                ? underChunk.Biome
                : World.BiomePool.GetRegion(ChunkOffset.ToVector3());
            CheckStructures(ChunkOffset, region.Structures.Designs);
        }
 
        /* Used from MissionCore.py */
        public void CheckStructures(Vector2 ChunkOffset, StructureDesign[] Designs)
        {
            using var profile = GenerationMetrics.Measure("structure_discovery");
            if (!World.IsChunkOffset(ChunkOffset))
                throw new ArgumentException("Provided parameter does not represent a valid offset");

            var underChunk = World.GetChunkAt(ChunkOffset.ToVector3());
            var region = underChunk != null
                ? underChunk.Biome
                : World.BiomePool.GetRegion(ChunkOffset.ToVector3());
            var maxSearchRadius = Designs.Max(D => D.SearchRadius);
            /* Beware! This is created locally and we don't maintain a static instance because of multi-threading issues. */
            var distribution = new RandomDistribution(true);
            var checker = _structureChecker;
            void Process(Vector2 Offset)
            {
                try
                {
                    /* Sample with the offset's own region. Using the requesting chunk's region made the result depend
                     * on which neighbour got there first, and MapBuilder caches by position only. */
                    var offsetRegion = Offset == ChunkOffset ? region : World.BiomePool.GetRegion(Offset.ToVector3());
                    StructureDesign design;
                    using (GenerationMetrics.Measure("discovery_sample"))
                        design = MapBuilder.Sample(World.ToChunkSpace(Offset).ToVector3(), offsetRegion);
                    bool meets;
                    using (GenerationMetrics.Measure("discovery_requirements"))
                        meets = design != null && design.MeetsRequirements(Offset);
                    if (meets)
                        design.PlaceDesign(Offset, distribution, offsetRegion, World.StructureHandler.StructureItems, true);
                }
                catch (Exception e)
                {
                    /* Isolate the failure to this offset. Failing the whole range left the faulted positions
                     * registered forever, and every chunk that waited on them failed too. */
                    Log.WriteLine($"Failed to place structure at {Offset}: {e}");
                }
                finally
                {
                    checker.CompletePosition(Offset);
                }
            }
            List<Vector2> claimed;
            using (GenerationMetrics.Measure("discovery_register"))
                claimed = RegisterSearch(checker, ChunkOffset, maxSearchRadius);
            GenerationMetrics.Count("discovery_offsets_claimed", claimed.Count);
            foreach (var Offset in claimed)
                if (checker.TryBegin(Offset)) Process(Offset);
            /* Offsets other chunks registered but have not reached yet are processed here rather than waited on. */
            using (GenerationMetrics.Measure("discovery_wait"))
                checker.WaitForRange(ChunkOffset, Process);
        }

        public void CheckLandforms(Vector2 ChunkOffset)
        {
            CheckLandforms(ChunkOffset, ChunkOffset);
        }

        /* Runs Body with the landforms around ChunkOffset registered. Height queries for chunks that are not loaded
         * use a temporary key that is released afterwards: no chunk dispose would ever release references
         * registered under that offset, which leaked the landforms in WorldBuilding. */
        public void WithLandforms(Vector2 ChunkOffset, Action Body)
        {
            if (World.GetChunkByOffset(ChunkOffset) != null)
            {
                CheckLandforms(ChunkOffset);
                Body();
                return;
            }

            if (_landformLeases != null)
            {
                /* Inside a lease scope the temporary registration is kept until the scope ends, so repeated
                 * queries around the same chunk neither register the range again nor, when no loaded chunk
                 * references it, drop and resample every landform in it. */
                if (!_landformLeases.TryGetValue(ChunkOffset, out var leased))
                {
                    leased = new Vector2(float.MaxValue, Interlocked.Increment(ref _transientLandformKey));
                    _landformLeases.Add(ChunkOffset, leased);
                    CheckLandforms(leased, ChunkOffset);
                }
                Body();
                return;
            }

            var key = new Vector2(float.MaxValue, Interlocked.Increment(ref _transientLandformKey));
            try
            {
                CheckLandforms(key, ChunkOffset);
                Body();
            }
            finally
            {
                ReleaseLandforms(key);
            }
        }

        private int _transientLandformKey;
        [ThreadStatic] private static Dictionary<Vector2, Vector2> _landformLeases;

        /* Keeps the landform registrations made by WithLandforms on this thread until the returned scope is
         * disposed. Use around work that queries terrain heights many times in the same area. */
        public IDisposable LandformLeaseScope()
        {
            if (_landformLeases != null) return new LeaseScope(null);
            _landformLeases = new Dictionary<Vector2, Vector2>();
            return new LeaseScope(this);
        }

        private sealed class LeaseScope : IDisposable
        {
            private StructureHandler _owner;
            public LeaseScope(StructureHandler Owner) => _owner = Owner;

            public void Dispose()
            {
                if (_owner == null) return;
                var leases = _landformLeases;
                _landformLeases = null;
                foreach (var key in leases.Values) _owner.ReleaseLandforms(key);
                _owner = null;
            }
        }

        private void CheckLandforms(Vector2 Key, Vector2 ChunkOffset)
        {
            using var profile = GenerationMetrics.Measure("landform_discovery");
            const int maxSearchRadius = 1024;
            /* Beware! This is created locally and we don't maintain a static instance because of multi-threading issues. */
            var distribution = new RandomDistribution(true);
            var checker = _landformChecker;
            var radius = maxSearchRadius / Chunk.Width * 2;
            void Process(Vector2 Offset)
            {
                try
                {
                    SampleLandform(Offset, distribution);
                }
                catch (Exception e)
                {
                    /* Isolate the failure to this offset instead of faulting every waiter for good */
                    Log.WriteLine($"Failed to place landform at {Offset}: {e}");
                }
                finally
                {
                    checker.CompletePosition(Offset);
                }
            }
            List<Vector2> claimed;
            using (GenerationMetrics.Measure("landform_register"))
                claimed = checker.RegisterRange(Key, ChunkOffset, Math.Min(-2, -radius), Math.Max(2, radius));
            using (GenerationMetrics.Measure("landform_process"))
            foreach (var Offset in claimed)
                if (checker.TryBegin(Offset)) Process(Offset);
            using (GenerationMetrics.Measure("landform_wait"))
                checker.WaitForRange(Key, Process);
        }

        private void SampleLandform(Vector2 Offset, RandomDistribution Rng)
        {
            lock (_landformLock)
            {
                if (_registeredLandforms.ContainsKey(Offset)) return;
            }

            var landform = LandformPlacer.Sample(Offset, Rng);
            if (landform != null)
            {
                lock (_landformLock)
                {
                    /* A position can be resampled after its count dropped to zero; never register it twice.
                     * Sample already added it to WorldBuilding, so undo that for the duplicate. */
                    if (!_registeredLandforms.TryAdd(Offset, landform))
                    {
                        World.WorldBuilding.RemoveLandform(landform);
                        return;
                    }
                    if (_registeredLandforms.Count > 35)
                        Log.WriteLine($"Landforms memory leak {_registeredLandforms.Count}");
                }
            }
        }
        
        

        private static List<Vector2> RegisterSearch(OffsetChecker Checker, Vector2 Offset, int Radius) =>
            Checker.RegisterRange(Offset, Math.Min(-2, -Radius / Chunk.Width * 2), Math.Max(2, Radius / Chunk.Width * 2));

        private static bool IsWithinSearchRadius(StructureDesign Design, Vector2 Offset, Vector2 Center)
        {
            var chunkDistance = (Offset - Center).LengthFast() / Chunk.Width;
            var structureSearchDistance = Math.Max(2, Design.SearchRadius / Chunk.Width) * 2;
            return chunkDistance <= structureSearchDistance * 2;
        }

        public void Build(CollidableStructure Struct)
        {
            void DoBuild()
            {
                using var profile = GenerationMetrics.Measure($"structure_geometry_{Struct.Design.GetType().Name}");
                Struct.Design.Build(Struct);
                Struct.Built = true;
                lock (_lock) Dirty();
            }

            //if (Loader.Hedra.MainThreadId == Thread.CurrentThread.ManagedThreadId)
            //    TaskScheduler.Parallel(DoBuild);
            //else
            DoBuild();
        }

        public void RegisterStructure(Vector3 Position, CollidableStructure Structure)
        {
            lock (_registerLock)
            {
                if (_registeredPositions.ContainsKey(Position))
                {
#if DEBUG
                    if (_registeredPositions[Position] != Structure)
                    {
                        var a = 0;
                    }
#endif
                    return;
                }

                _registeredPositions.TryAdd(Position, Structure);
            }
        }

        /* Removes the key only if it still belongs to Structure: with a duplicate key, removing one structure
         * used to unregister the other one. */
        public void UnregisterStructure(Vector3 Position, CollidableStructure Structure)
        {
            lock (_registerLock)
            {
                if (_registeredPositions.TryGetValue(Position, out var registered) && registered == Structure)
                    _registeredPositions.TryRemove(Position, out _);
            }
        }

        public void UnregisterStructure(Vector3 Position)
        {
            lock (_registerLock)
            {
                /* This commented code fails when a structure setup method generates an exception, causing the structure to exist and dispose but not registeres */
#if DEBUG
                if (!_registeredPositions.ContainsKey(Position))
                    throw new ArgumentOutOfRangeException();
#endif
                _registeredPositions.TryRemove(Position, out _);
            }
        }

        public bool StructureExistsAtPosition(Vector3 Position)
        {
            return _registeredPositions.ContainsKey(Position);
        }

        public void AddStructure(CollidableStructure Structure)
        {
            lock (_lock)
            {
                _itemWatchers.Add(new StructureWatcher(Structure));
                RegisterStructure(Structure.Position.Xz().ToVector3(), Structure);
                Structure.Setup();
                Dirty();
            }
        }

        public CollidableStructure[] Find(Predicate<CollidableStructure> Match, Vector3 SortPosition)
        {
            var list = new List<CollidableStructure>();
            var items = StructureItems;
            for (var i = 0; i < items.Length; ++i)
                if (Match(items[i]))
                    list.Add(items[i]);
            return list.OrderBy(S => (S.Position - SortPosition).LengthFast()).ToArray();
        }

        public bool Has(CollidableStructure Structure)
        {
            lock (_lock)
            {
                return StructureItems.Any(S => S == Structure);
            }
        }

        public static CollidableStructure[] GetNearStructures(Vector3 Position)
        {
            return (from item in World.StructureHandler.StructureItems
                where (item.Position.Xz() - Position.Xz()).LengthSquared() < item.Radius * item.Radius
                select item).ToArray();
        }

        public void Discard()
        {
            lock (_lock)
            {
                _registeredPositions.Clear();
                for (var i = _itemWatchers.Count - 1; i > -1; i--)
                {
                    _itemWatchers[i].Dispose();
                    _itemWatchers.RemoveAt(i);
                }

                _itemWatchers.Clear();
                Dirty();
            }

            _landformChecker = new OffsetChecker();
            _structureChecker = new OffsetChecker();

            lock (_landformLock)
            {
                foreach (var pair in _registeredLandforms)
                {
                    World.WorldBuilding.RemoveLandform(pair.Value);
                }
                _registeredLandforms.Clear();
            }
        }

        private void Dirty()
        {
            _dirtyStructuresItems = true;
            _dirtyStructures = true;
        }

        public static Type[] GetTypes()
        {
            var types = Assembly.GetExecutingAssembly().GetLoadableTypes(typeof(StructureHandler).Namespace).ToArray();
            return types.Where(T => T.IsSubclassOf(typeof(StructureDesign)) && !T.IsAbstract).ToArray();
        }
    }
}
