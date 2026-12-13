using System;
using System.Numerics;
using Hedra.Framework;

namespace Hedra.Engine.Rendering
{
    internal static class NativeIndexOffsets
    {
        internal static unsafe void Apply(NativeArray<uint> Data, uint Offset)
        {
            if (Data.Length <= 0 || Offset == 0) return;
            var values = new Span<uint>((void*)Data.Pointer, Data.Length);
            var i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                var width = Vector<uint>.Count;
                var offset = new Vector<uint>(Offset);
                for (; i <= values.Length - width; i += width)
                    (new Vector<uint>(values.Slice(i)) + offset).CopyTo(values.Slice(i));
            }
            for (; i < values.Length; i++) values[i] = unchecked(values[i] + Offset);
        }
    }
}
