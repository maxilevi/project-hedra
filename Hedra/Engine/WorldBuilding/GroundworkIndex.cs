using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Generation.ChunkSystem;

namespace Hedra.Engine.WorldBuilding
{
    // Called under WorldBuilding's groundwork lock. Only the exact built-in
    // types have immutable bounds; extensible/custom shapes remain live queries.
    internal sealed class GroundworkIndex
    {
        private sealed class Entry
        {
            public IGroundwork Value;
            public long Order;
            public bool Indexed;
            public int MinX, MaxX, MinZ, MaxZ;
        }

        private readonly List<Entry> _entries = new();
        private readonly List<Entry> _unindexed = new();
        private readonly Dictionary<(int X, int Z), List<Entry>> _cells = new();
        private long _nextOrder;

        public void Add(IGroundwork Value)
        {
            var entry = new Entry { Value = Value, Order = _nextOrder++ };
            var type = Value?.GetType();
            if ((type == typeof(RoundedGroundwork) || type == typeof(SquaredGroundwork))
                && TryGetRange(Value.ToBoundingBox(), entry))
            {
                entry.Indexed = true;
                for (var x = entry.MinX; x <= entry.MaxX; x++)
                for (var z = entry.MinZ; z <= entry.MaxZ; z++)
                {
                    if (!_cells.TryGetValue((x, z), out var list)) _cells.Add((x, z), list = new List<Entry>());
                    list.Add(entry);
                }
            }
            else _unindexed.Add(entry);
            _entries.Add(entry);
        }

        public void RemoveAt(int Index)
        {
            // The owner resolves List.IndexOf once under the same lock. The two
            // registration lists have identical order, including duplicates.
            var entry = _entries[Index];
            if (entry.Indexed)
            {
                for (var x = entry.MinX; x <= entry.MaxX; x++)
                for (var z = entry.MinZ; z <= entry.MaxZ; z++)
                {
                    var list = _cells[(x, z)];
                    list.Remove(entry);
                    if (list.Count == 0) _cells.Remove((x, z));
                }
            }
            else _unindexed.Remove(entry);
            _entries.RemoveAt(Index);
        }

        public IGroundwork[] GetFor(Vector2 ChunkSpace)
        {
            List<IGroundwork> result = null;
            var x = ChunkSpace.X / Chunk.Width;
            var z = ChunkSpace.Y / Chunk.Width;
            if (World.Provider.GetType() != typeof(Hedra.Engine.Generation.WorldProvider)
                || !float.IsFinite(x) || !float.IsFinite(z) || x != MathF.Truncate(x) || z != MathF.Truncate(z)
                || x <= int.MinValue || x >= int.MaxValue || z <= int.MinValue || z >= int.MaxValue)
            {
                foreach (var entry in _entries) AddIfMatching(entry, ChunkSpace, ref result);
            }
            else
            {
                _cells.TryGetValue(((int)x, (int)z), out var local);
                var localIndex = 0;
                var unindexedIndex = 0;
                // Each list is already in registration order. Merge them so that
                // last-matching groundwork/material selection stays unchanged.
                while (localIndex < (local?.Count ?? 0) || unindexedIndex < _unindexed.Count)
                {
                    var useLocal = localIndex < (local?.Count ?? 0) && (unindexedIndex == _unindexed.Count
                        || local[localIndex].Order < _unindexed[unindexedIndex].Order);
                    AddIfMatching(useLocal ? local[localIndex++] : _unindexed[unindexedIndex++], ChunkSpace, ref result);
                }
            }
            return result?.ToArray() ?? Array.Empty<IGroundwork>();
        }

        private static void AddIfMatching(Entry Entry, Vector2 ChunkSpace, ref List<IGroundwork> Result)
        {
            var bounds = Entry.Value.ToBoundingBox();
            if (bounds.Collides(ChunkSpace) || bounds.Collides(ChunkSpace + new Vector2(Chunk.Width, 0))
                || bounds.Collides(ChunkSpace + new Vector2(0, Chunk.Width)) || bounds.Collides(ChunkSpace + new Vector2(Chunk.Width))
                || World.ToChunkSpace(bounds.BackCorner) == ChunkSpace || World.ToChunkSpace(bounds.FrontCorner) == ChunkSpace
                || World.ToChunkSpace(bounds.RightCorner) == ChunkSpace || World.ToChunkSpace(bounds.LeftCorner) == ChunkSpace)
                (Result ??= new List<IGroundwork>()).Add(Entry.Value);
        }

        private static bool TryGetRange(BoundingBox Bounds, Entry Entry)
        {
            if (!float.IsFinite(Bounds.Width)) return false;
            var min = Vector2.Min(Bounds.LeftCorner, Bounds.BackCorner);
            min = Vector2.Min(min, Vector2.Min(Bounds.RightCorner, Bounds.FrontCorner));
            var max = Vector2.Max(Bounds.LeftCorner, Bounds.BackCorner);
            max = Vector2.Max(max, Vector2.Max(Bounds.RightCorner, Bounds.FrontCorner));
            // Collides forms its upper edge by adding Width to the lower edge;
            // that can round differently from center + half-width.
            var collisionUpper = new Vector2(Bounds.LeftCorner.X, Bounds.BackCorner.Y) + new Vector2(Bounds.Width);
            min = Vector2.Min(min, collisionUpper);
            max = Vector2.Max(max, collisionUpper);
            if (!float.IsFinite(min.X) || !float.IsFinite(min.Y) || !float.IsFinite(max.X) || !float.IsFinite(max.Y)
                || min.X <= int.MinValue || min.Y <= int.MinValue || max.X >= int.MaxValue || max.Y >= int.MaxValue)
                return false;
            Entry.MinX = (int)Math.Floor((double)min.X / Chunk.Width);
            Entry.MinZ = (int)Math.Floor((double)min.Y / Chunk.Width);
            // The original predicate also maps bounding-box corners to chunks.
            // Its float-to-int truncation can put a negative fractional upper
            // corner one cell beyond the geometric floor; include both results.
            Entry.MaxX = Math.Max((int)Math.Floor((double)max.X / Chunk.Width),
                (int)Math.Floor((double)(int)max.X / Chunk.Width));
            Entry.MaxZ = Math.Max((int)Math.Floor((double)max.Y / Chunk.Width),
                (int)Math.Floor((double)(int)max.Y / Chunk.Width));
            // Very large shapes stay in the scan instead of consuming thousands
            // of grid entries; their exact current bounds are still checked.
            return ((long)Entry.MaxX - Entry.MinX + 1) * ((long)Entry.MaxZ - Entry.MinZ + 1) <= 256;
        }
    }
}
