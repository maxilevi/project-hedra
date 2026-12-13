using System;

namespace Hedra.Engine.Generation.ChunkSystem
{
    /// <summary>
    /// Per-chunk column extents used to build <see cref="ChunkSparsity"/> without rescanning blocks.
    /// Sparsity covers columns x, z in [0, 32] of a chunk: its own 32x32 columns plus the x = 0 row of the +X
    /// neighbour, the z = 0 row of the +Z neighbour and the (0, 0) column of the +X+Z neighbour. Each chunk stores the
    /// min/max for exactly those four groups, so the parent combines four values instead of scanning 33x33 columns.
    /// </summary>
    public readonly struct ChunkColumnExtents
    {
        /* Lowest: the y below the first air/water block from the bottom (0 if none). Highest: one above the top
         * non-air block (0 if none). Same definitions as the block scan in ChunkSparsity. */
        public readonly (int Lowest, int Highest) All;
        public readonly (int Lowest, int Highest) RowX0;
        public readonly (int Lowest, int Highest) RowZ0;
        public readonly (int Lowest, int Highest) Corner;

        private ChunkColumnExtents((int, int) All, (int, int) RowX0, (int, int) RowZ0, (int, int) Corner)
        {
            this.All = All;
            this.RowX0 = RowX0;
            this.RowZ0 = RowZ0;
            this.Corner = Corner;
        }

        public static ChunkColumnExtents Build(Block[] Blocks)
        {
            var all = (Lowest: int.MaxValue, Highest: int.MinValue);
            var rowX0 = all;
            var rowZ0 = all;
            var corner = all;
            for (var x = 0; x < Chunk.BoundsX; x++)
            for (var z = 0; z < Chunk.BoundsZ; z++)
            {
                var low = Lowest(Blocks, x, z);
                var high = Highest(Blocks, x, z);
                Include(ref all, low, high);
                if (x == 0) Include(ref rowX0, low, high);
                if (z == 0) Include(ref rowZ0, low, high);
                if (x == 0 && z == 0) Include(ref corner, low, high);
            }

            return new ChunkColumnExtents(all, rowX0, rowZ0, corner);
        }

        private static void Include(ref (int Lowest, int Highest) Range, int Low, int High)
        {
            if (Low < Range.Lowest) Range.Lowest = Low;
            if (High > Range.Highest) Range.Highest = High;
        }

        private static int Index(int X, int Y, int Z) => X * Chunk.BoundsZ * Chunk.BoundsY + Y * Chunk.BoundsZ + Z;

        private static int Highest(Block[] Blocks, int X, int Z)
        {
            for (var y = Chunk.BoundsY - 1; y > -1; y--)
                if (Blocks[Index(X, y, Z)].Type != BlockType.Air)
                    return y + 1;
            return 0;
        }

        private static int Lowest(Block[] Blocks, int X, int Z)
        {
            for (var y = 0; y < Chunk.BoundsY; y++)
            {
                var type = Blocks[Index(X, y, Z)].Type;
                if (type == BlockType.Air || type == BlockType.Water)
                    return y - 1;
            }

            return 0;
        }
    }
}
