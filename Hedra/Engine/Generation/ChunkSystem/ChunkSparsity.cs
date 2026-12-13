using System;
using System.Numerics;
using Hedra.Numerics;

namespace Hedra.Engine.Generation.ChunkSystem
{
    public class ChunkSparsity
    {
        private ChunkSparsity()
        {
        }

        public int MinimumHeight { get; set; }
        public int MaximumHeight { get; set; }

        /* False when a border neighbour was missing; the chunk recomputes it on the next build. */
        public bool IsComplete { get; private set; } = true;

        public static ChunkSparsity Default { get; } = new ChunkSparsity();

        private static Vector2 CalculateSparsity(Chunk Parent, out bool Complete)
        {
            Complete = true;
            var lowest = (float)Chunk.BoundsY;
            var highest = 0f;
            for (var x = 0; x < Chunk.BoundsX + 1; x++)
            for (var z = 0; z < Chunk.BoundsZ + 1; z++)
            {
                var position = Parent.Position + new Vector3(x, 0, z) * Chunk.BlockSize;
                var chunkSpace = World.ToChunkSpace(position);
                var chunk = World.GetChunkByOffset(chunkSpace);
                if (chunk == null || chunk.Disposed || !chunk.Landscape.BlocksSetted)
                {
                    /* Skipping the border would clip terrain at the seam forever, so mark the result incomplete. */
                    Complete = false;
                    continue;
                }
                var coordX = Mathf.Modulo(x, Chunk.BoundsX);
                var coordZ = Mathf.Modulo(z, Chunk.BoundsZ);
                var l = Lowest(coordX, coordZ, chunk);
                var h = Highest(coordX, coordZ, chunk);
                if (l < lowest) lowest = l;
                if (h > highest) highest = h;
            }

            return new Vector2(Math.Max(0, lowest - 2), Math.Min(highest + 2, Chunk.Height - 1));
        }

        private static float Highest(int X, int Z, Chunk Parent)
        {
            for (var y = Chunk.BoundsY - 1; y > -1; y--)
            {
                var type = Parent.GetBlockAt(X, y, Z).Type;
                if (type != BlockType.Air)
                    return y + 1;
            }

            return 0;
        }

        private static float Lowest(int X, int Z, Chunk Parent)
        {
            for (var y = 0; y < Chunk.BoundsY; y++)
            {
                var type = Parent.GetBlockAt(X, y, Z).Type;
                if (type == BlockType.Air || type == BlockType.Water)
                    return y - 1;
            }

            return 0;
        }

        public static ChunkSparsity From(Chunk Parent)
        {
            var sparsity = CalculateFromExtents(Parent, out var complete) ?? CalculateSparsity(Parent, out complete);
            return Create(sparsity, complete);
        }

        /* Reference implementation: scans every block column. Kept for tests and as the fallback. */
        public static ChunkSparsity FromBlockScan(Chunk Parent)
        {
            var sparsity = CalculateSparsity(Parent, out var complete);
            return Create(sparsity, complete);
        }

        /* Combines the four precomputed column groups; returns null when the parent has no extents yet. */
        private static Vector2? CalculateFromExtents(Chunk Parent, out bool Complete)
        {
            Complete = true;
            var own = Parent.ColumnExtents;
            if (own == null) return null;
            var lowest = own.Value.All.Lowest;
            var highest = own.Value.All.Highest;

            void Add(Chunk Neighbour, Func<ChunkColumnExtents, (int Lowest, int Highest)> Select, ref bool IsComplete)
            {
                var extents = Neighbour == null || !Neighbour.Landscape.BlocksSetted ? null : Neighbour.ColumnExtents;
                if (extents == null)
                {
                    IsComplete = false;
                    return;
                }

                var range = Select(extents.Value);
                if (range.Lowest < lowest) lowest = range.Lowest;
                if (range.Highest > highest) highest = range.Highest;
            }

            Add(World.GetChunkByOffset(Parent.OffsetX + Chunk.Width, Parent.OffsetZ), E => E.RowX0, ref Complete);
            Add(World.GetChunkByOffset(Parent.OffsetX, Parent.OffsetZ + Chunk.Width), E => E.RowZ0, ref Complete);
            Add(World.GetChunkByOffset(Parent.OffsetX + Chunk.Width, Parent.OffsetZ + Chunk.Width), E => E.Corner,
                ref Complete);
            return new Vector2(Math.Max(0, lowest - 2), Math.Min(highest + 2, Chunk.Height - 1));
        }

        private static ChunkSparsity Create(Vector2 sparsity, bool complete)
        {
            if (!complete)
                /* Without every neighbour, fall back to the full column range so nothing is clipped. */
                return new ChunkSparsity
                {
                    MinimumHeight = 0,
                    MaximumHeight = Chunk.Height - 1,
                    IsComplete = false
                };
            return new ChunkSparsity
            {
                MinimumHeight = (int)sparsity.X,
                MaximumHeight = (int)sparsity.Y
            };
        }
    }
}