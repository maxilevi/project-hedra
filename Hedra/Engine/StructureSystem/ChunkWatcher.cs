using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Core;
using Hedra.Engine.Generation.ChunkSystem;

namespace Hedra.Engine.StructureSystem
{
    public abstract class ChunkWatcher<T1> : IDisposable where T1 : ISearchable
    {
        private readonly Dictionary<T1, Chunk> _added;
        /* Reverse index so a chunk dispose touches only that chunk's values instead of copying every entry. */
        private readonly Dictionary<Chunk, HashSet<T1>> _byChunk = new();
        private readonly object _lock = new object();
        private bool _addedAfterCreation;

        protected ChunkWatcher()
        {
            _added = new Dictionary<T1, Chunk>();
            World.OnChunkReady += OnChunkReady;
            World.OnChunkDisposed += OnChunkDisposed;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (var pair in _added)
                    if (pair.Value != null && !pair.Value.Disposed)
                        Delete(pair.Value, pair.Key);
                _added.Clear();
                _byChunk.Clear();
            }

            World.OnChunkReady -= OnChunkReady;
            World.OnChunkDisposed -= OnChunkDisposed;
        }

        protected abstract void Add(Chunk Object, T1 Value);

        protected abstract void Delete(Chunk Object, T1 Value);

        protected abstract T1[] Get();

        private void AddAfterCreationIfNecessary(T1[] Values)
        {
            if (_addedAfterCreation) return;
            _addedAfterCreation = true;
            for (var i = 0; i < Values.Length; ++i)
            {
                var chunk = World.GetChunkAt(Values[i].Position);
                if (chunk != null) AddIfNecessary(Values[i], chunk);
            }
        }

        private void AddIfNecessary(T1 Value, Chunk Object)
        {
            lock (_lock)
            {
                if (!Object.Disposed && (!_added.TryGetValue(Value, out var previous) || previous != Object))
                {
                    Add(Object, Value);
                    if (previous != null && _byChunk.TryGetValue(previous, out var previousValues))
                        previousValues.Remove(Value);
                    _added[Value] = Object;
                    if (!_byChunk.TryGetValue(Object, out var values))
                        _byChunk.Add(Object, values = new HashSet<T1>());
                    values.Add(Value);
                }
            }
        }

        private static bool IsInRange(Chunk Object, Vector3 Position)
        {
            var chunkSpace = World.ToChunkSpace(Position);
            return Object.OffsetX == (int)chunkSpace.X && Object.OffsetZ == (int)chunkSpace.Y;
        }

        public void OnChunkReady(Chunk Object)
        {
            var objects = Get();
            if (objects == null) return;
            if (!_addedAfterCreation) AddAfterCreationIfNecessary(objects);

            for (var i = 0; i < objects.Length; i++)
                if (IsInRange(Object, objects[i].Position))
                    AddIfNecessary(objects[i], Object);
        }

        public void OnValueAdded(Chunk Object, T1 Value)
        {
            // Import objects that predate the first available chunk once. Subsequent
            // notifications already identify the new object; do not rescan the structure.
            if (!_addedAfterCreation)
            {
                var objects = Get();
                if (objects != null) AddAfterCreationIfNecessary(objects);
            }
            AddIfNecessary(Value, Object);
        }

        private void OnChunkDisposed(Chunk Object)
        {
            lock (_lock)
            {
                if (!_byChunk.Remove(Object, out var values)) return;
                foreach (var value in values)
                    _added[value] = null;
            }
        }
    }
}
