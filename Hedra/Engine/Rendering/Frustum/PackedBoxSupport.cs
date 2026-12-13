using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace Hedra.Engine.Rendering.Frustum
{
    internal readonly struct PackedBoxSupport
    {
        private readonly Vector3 _min, _max;
        private readonly Vector4 _x, _y;
        private readonly bool _ordered;

        internal PackedBoxSupport(Vector3 Min, Vector3 Max)
        {
            _min = Min; _max = Max;
            _x = new Vector4(Min.X, Max.X, Min.X, Max.X);
            _y = new Vector4(Min.Y, Min.Y, Max.Y, Max.Y);
            _ordered = Min.X <= Max.X && Min.Y <= Max.Y && Min.Z <= Max.Z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector3 Support(Vector3 Direction)
        {
            // The first corner is already maximal in this octant. Its original
            // scalar expression also retains threshold/nonfinite behavior.
            if (_ordered && Direction.X <= 0 && Direction.Y <= 0 && Direction.Z <= 0 &&
                Direction.X * _min.X + Direction.Y * _min.Y + Direction.Z * _min.Z > float.MinValue) return _min;
            var xy = _x * new Vector4(Direction.X) + _y * new Vector4(Direction.Y);
            var low = xy + new Vector4(Direction.Z * _min.Z);
            var high = xy + new Vector4(Direction.Z * _max.Z);
            float maximum;
            if (AdvSimd.Arm64.IsSupported)
                maximum = AdvSimd.Arm64.MaxNumberAcross(AdvSimd.MaxNumber(low.AsVector128(), high.AsVector128())).ToScalar();
            else
            {
                maximum = float.MinValue;
                if (low.X > maximum) maximum = low.X;
                if (high.Y > maximum) maximum = high.Y;
                if (low.Y > maximum) maximum = low.Y;
                if (high.X > maximum) maximum = high.X;
                if (low.Z > maximum) maximum = low.Z;
                if (high.Z > maximum) maximum = high.Z;
                if (low.W > maximum) maximum = low.W;
                if (high.W > maximum) maximum = high.W;
            }
            if (!(maximum > float.MinValue)) return Vector3.Zero;
            // This is the existing box corner order, including ties.
            if (low.X == maximum) return _min;
            if (high.Y == maximum) return new Vector3(_max.X, _min.Y, _max.Z);
            if (low.Y == maximum) return new Vector3(_max.X, _min.Y, _min.Z);
            if (high.X == maximum) return new Vector3(_min.X, _min.Y, _max.Z);
            if (low.Z == maximum) return new Vector3(_min.X, _max.Y, _min.Z);
            if (high.Z == maximum) return new Vector3(_min.X, _max.Y, _max.Z);
            if (low.W == maximum) return new Vector3(_max.X, _max.Y, _min.Z);
            return _max;
        }
    }
}
