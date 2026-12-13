using System;
using System.Numerics;
using System.Threading.Tasks;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Game;
using Hedra.Numerics;

namespace Hedra.Engine.Generation.ChunkSystem
{
    public delegate void OnChunkEvent(Chunk Object);

    public class ChunkWatcher : IDisposable
    {
        private Chunk _object;
        private bool _wasBuilt;
        private bool _wasKilled;
        private bool _generated;
        private bool _built;
        private bool _killRequested;

        public ChunkWatcher(Chunk Object)
        {
            _object = Object;
        }

        public bool Disposed { get; private set; }
        public bool IsHealthy { get; private set; }

        public void Dispose()
        {
            _wasKilled = true;
            Disposed = true;
        }

        public event OnChunkEvent OnChunkReady;

        public void Update()
        {
            var context = new UpdateContext();
            Update(ref context);
        }

        // One coherent chunk-space player position per watcher pass. Position
        // reads cross the native physics bridge; do not repeat them per chunk.
        internal struct UpdateContext
        {
            private IPlayer _player;
            private IWorldProvider _world;
            private Vector2 _offset;

            internal Vector2 OffsetFor(IPlayer Player)
            {
                if (!ReferenceEquals(Player, _player) || !ReferenceEquals(World.Provider, _world))
                {
                    var position = Player.Position;
                    _world = World.Provider;
                    _offset = _world.ToChunkSpace(position);
                    _player = Player;
                }
                return _offset;
            }
        }

        internal void Update(ref UpdateContext Context)
        {
            if (_wasKilled) _object = null;
            var player = GameManager.Player;
            if (player == null) return;
            IsHealthy = (_object?.BuildedWithStructures ?? false) && !Disposed;
            if (_object?.Disposed ?? true) Dispose();
            if (_object == null || Disposed) return;

            var distance = (_object.Position.Xz() - Context.OffsetFor(player)).LengthSquared();
            ManageLod(distance);
            var result = ManageState(distance);
            if (!result) return;
            if (WasChunkGenerated(_object) && ShouldWeRebuildChunk(_object))
            {
                World.AddChunkToQueue(_object, ChunkQueueType.Mesh);
            }

            if (!_wasBuilt && _object.BuildedWithStructures)
            {
                _wasBuilt = true;
                OnChunkReady?.Invoke(_object);
            }
        }

        private bool ManageState(float DistanceSquared)
        {
            if (_object == null) return false;
            if (_object.Disposed)
            {
                Kill();
                return false;
            }

            var radius = GameSettings.ChunkLoaderRadius * .5f * Chunk.Width;
            if (DistanceSquared > radius * radius)
            {
                Kill();
                return false;
            }

            if (!_generated)//!_object.IsGenerated || !_object.Landscape.StructuresPlaced)
            {
                World.AddChunkToQueue(_object, ChunkQueueType.Generation);
                _generated = true;
                return false;
            }

            return true;
        }

        private void ManageLod(float cameraDist)
        {
            var newLod = -1;
            if (cameraDist <= GeneralSettings.Lod1DistanceSquared)
                newLod = 1;
            else if (cameraDist <= GeneralSettings.Lod2DistanceSquared)
                newLod = 2;
            else if (cameraDist <= GeneralSettings.Lod3DistanceSquared)
                newLod = 4;
            else if (cameraDist > GeneralSettings.Lod3DistanceSquared)
                newLod = 8;
            else
                throw new ArgumentOutOfRangeException("Unsupported LOD.");
            _object.Lod = newLod;
        }

        private static bool WasChunkGenerated(Chunk Chunk)
        {
            return Chunk != null && Chunk.IsGenerated && Chunk.Landscape.StructuresPlaced;
        }

        private static bool ShouldWeRebuildChunk(Chunk Chunk)
        {
            /* Only wait for deferred structure geometry that overlaps this chunk, not for every pending build. */
            return !World.Builder.HasPendingStructureBuildNear(Chunk.Position.Xz()) &&
                (!Chunk.BuildedCompletely || Chunk.Lod != Chunk.BuildedLod || Chunk.NeedsRebuilding) && Chunk.NeighboursExist;
        }

        public void Kill()
        {
            /* Update keeps running until the main thread processes the removal; queue it only once. */
            if (_killRequested) return;
            _killRequested = true;
            var toDelete = _object;
            Executer.ExecuteOnMainThread(() =>
            {
                if (!toDelete.Disposed)
                    World.RemoveChunk(toDelete);
                Dispose();
            });
        }
    }
}
