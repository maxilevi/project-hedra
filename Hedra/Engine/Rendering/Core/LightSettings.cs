using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Rendering;

namespace Hedra.Engine.Rendering.Core
{
    [StructLayout(LayoutKind.Explicit)]
    public unsafe struct LightSettings : IEquatable<LightSettings>
    {
        [FieldOffset(0)] public fixed byte LightsData[1024];
        [FieldOffset(1024)] public int LightCount;
        [FieldOffset(1040)] public Vector3 LightPosition;
        [FieldOffset(1056)] public Vector3 LightColor;

        public LightSettings(AlignedPointLight[] Lights, Vector3 LightColor, Vector3 LightPosition, int LightCount)
            : this(new ReadOnlySpan<AlignedPointLight>(Lights, 0, Lights.Length), LightColor, LightPosition, LightCount)
        {
        }

        public LightSettings(ReadOnlySpan<AlignedPointLight> Lights, Vector3 LightColor, Vector3 LightPosition, int LightCount)
        {
            this = default;
            if (Lights.Length > 32) throw new ArgumentException("At most 32 lights fit in the uniform buffer.", nameof(Lights));
            this.LightColor = LightColor;
            this.LightPosition = LightPosition;
            this.LightCount = LightCount;
            fixed (byte* p = LightsData)
            {
                MemoryMarshal.AsBytes(Lights).CopyTo(new Span<byte>(p, 1024));
            }
        }

        public override bool Equals(object obj)
        {
            if (obj == null) return false;
            return Equals((LightSettings)obj);
        }

        public bool Equals(LightSettings Other)
        {
            if (LightCount != Other.LightCount || LightColor != Other.LightColor || LightPosition != Other.LightPosition)
                return false;
            fixed (byte* p = LightsData)
            {
                return new ReadOnlySpan<byte>(p, 1024).SequenceEqual(new ReadOnlySpan<byte>(Other.LightsData, 1024));
            }
        }
    }
}
