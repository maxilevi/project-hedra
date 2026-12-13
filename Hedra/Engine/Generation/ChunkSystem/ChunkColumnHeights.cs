using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Hedra.Engine.Generation.ChunkSystem
{
    internal static class ChunkColumnHeights
    {
        internal static byte[] Build(Block[] Blocks, int Minimum, int Maximum)
        {
            var heights = new byte[Chunk.BoundsX * Chunk.BoundsZ];
            var packed = MemoryMarshal.Cast<Block, ushort>(Blocks.AsSpan());
            var typeMask = new Vector<ushort>(0xF000);
            var air = new Vector<ushort>((ushort)((int)BlockType.Air << 12));
            var water = new Vector<ushort>((ushort)((int)BlockType.Water << 12));
            var allEmpty = new Vector<ushort>(ushort.MaxValue);
            var lanes = Vector<ushort>.Count;
            var laneMask = uint.MaxValue >> (32 - lanes);
            for (var x = 0; x < Chunk.BoundsX; x++)
            {
                var pending = uint.MaxValue;
                for (var y = Maximum; y > Minimum && pending != 0; y--)
                {
                    var row = x * Chunk.BoundsY * Chunk.BoundsZ + y * Chunk.BoundsZ;
                    for (var z = 0; z < Chunk.BoundsZ; z += lanes)
                    {
                        var active = pending & (laneMask << z);
                        if (active == 0) continue;
                        var types = new Vector<ushort>(packed.Slice(row + z, lanes)) & typeMask;
                        var empty = Vector.Equals(types, air) | Vector.Equals(types, water);
                        if (Vector.EqualsAll(empty, allEmpty)) continue;
                        // Most high rows are entirely air/water. Only mixed rows
                        // need individual columns; preserve the first top hit.
                        while (active != 0)
                        {
                            var column = BitOperations.TrailingZeroCount(active);
                            var bit = 1u << column;
                            active &= active - 1;
                            var type = (BlockType)(packed[row + column] >> 12);
                            if (type == BlockType.Air || type == BlockType.Water) continue;
                            heights[x * Chunk.BoundsZ + column] = (byte)y;
                            pending &= ~bit;
                        }
                    }
                }
            }
            return heights;
        }
    }
}
