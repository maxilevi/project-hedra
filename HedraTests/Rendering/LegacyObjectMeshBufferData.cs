using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HedraTests.Rendering
{
    [StructLayout(LayoutKind.Explicit)]
    public struct LegacyObjectMeshBufferData
    {
        [FieldOffset(0)] public Matrix4x4 RotationMatrix;
        [FieldOffset(64)] public Matrix4x4 LocalRotationMatrix;
        [FieldOffset(128)] public Matrix4x4 TransformationMatrix;
        [FieldOffset(192)] public float Alpha;
        [FieldOffset(208)] public Vector3 Scale;
        [FieldOffset(224)] public Vector3 Position;
        [FieldOffset(240)] public Vector3 RotationPoint;
        [FieldOffset(256)] public Vector3 LocalRotationPoint;
        [FieldOffset(272)] public Vector3 BeforeRotation;
        [FieldOffset(288)] public Vector4 Tint;
        [FieldOffset(304)] public Vector4 BaseTint;
        [FieldOffset(320)] public Vector3 PlayerPosition;
        [FieldOffset(332)] public int IgnoreSSAO;
        [FieldOffset(336)] public Vector4 DitherFogTextureShadows;

        public override bool Equals(object obj)
        {
            if (obj is LegacyObjectMeshBufferData other)
                return Alpha.Equals(other.Alpha) && Scale.Equals(other.Scale) && Position.Equals(other.Position) &&
                       LocalRotationMatrix.Equals(other.LocalRotationMatrix) &&
                       TransformationMatrix.Equals(other.TransformationMatrix) &&
                       RotationPoint.Equals(other.RotationPoint) && RotationMatrix.Equals(other.RotationMatrix) &&
                       LocalRotationPoint.Equals(other.LocalRotationPoint) &&
                       BeforeRotation.Equals(other.BeforeRotation) && Tint.Equals(other.Tint) &&
                       BaseTint.Equals(other.BaseTint) &&
                       PlayerPosition.Equals(other.PlayerPosition) && IgnoreSSAO.Equals(other.IgnoreSSAO) &&
                       DitherFogTextureShadows.Equals(other.DitherFogTextureShadows);
            return false;
        }
    }
}