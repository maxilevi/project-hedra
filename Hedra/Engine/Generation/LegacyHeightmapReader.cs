using System;
using System.Collections.Generic;
using System.Formats.Nrbf;
using System.IO;

namespace Hedra.Engine.Generation
{
    // Read historical BinaryFormatter data without constructing serialized objects.
    internal static class LegacyHeightmapReader
    {
        internal static HeightmapData Read(Stream Stream)
        {
            var maximumLength = Stream.Length;
            if (!(NrbfDecoder.Decode(Stream) is ClassRecord root) ||
                root.TypeName.FullName != typeof(HeightmapData).FullName)
                throw new InvalidDataException("Expected a legacy heightmap record.");

            var heights = ReadRows<float>(root.GetArrayRecord(nameof(HeightmapData.Heightmap)), maximumLength,
                row => (float[])row.GetArray(typeof(float[])));
            var types = ReadRows<BlockType>(root.GetArrayRecord(nameof(HeightmapData.HeightmapType)), maximumLength,
                row =>
                {
                    var records = (SerializationRecord[])row.GetArray(typeof(BlockType[]), allowNulls: false);
                    var values = new BlockType[records.Length];
                    for (var i = 0; i < values.Length; i++)
                    {
                        if (!(records[i] is ClassRecord value) || !value.TypeNameMatches(typeof(BlockType)))
                            throw new InvalidDataException("Expected a legacy block type record.");
                        values[i] = (BlockType)value.GetByte("value__");
                    }
                    return values;
                });
            return new HeightmapData { Heightmap = heights, HeightmapType = types };
        }

        private static T[][] ReadRows<T>(ArrayRecord Record, long MaximumLength, Func<ArrayRecord, T[]> ReadRow)
        {
            if (Record == null) return null;
            CheckLength(Record, MaximumLength);
            var rows = (ArrayRecord[])Record.GetArray(typeof(T[][]));
            var result = new T[rows.Length][];
            var sharedRows = new Dictionary<ArrayRecord, T[]>();
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i] == null) continue;
                if (!sharedRows.TryGetValue(rows[i], out var values))
                {
                    CheckLength(rows[i], MaximumLength);
                    values = ReadRow(rows[i]);
                    sharedRows.Add(rows[i], values);
                }
                result[i] = values;
            }
            return result;
        }

        private static void CheckLength(ArrayRecord Record, long MaximumLength)
        {
            if (Record.Rank != 1 || Record.Lengths[0] > MaximumLength)
                throw new InvalidDataException("Invalid legacy heightmap dimensions.");
        }
    }
}
