using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace Hedra.Engine.Rendering.Frustum
{
    // Coordinate columns let each SIMD lane perform the original dot expression
    // for one corner. Scalar comparisons retain its first-winner tie order and
    // NaN/float.MinValue handling.
    internal readonly struct PackedSupportPoints
    {
        private readonly Vector4 _x0, _y0, _z0, _x1, _y1, _z1;
        internal readonly Vector3 InitialPositive, InitialNegative;

        internal PackedSupportPoints(ReadOnlySpan<Vector3> Points)
        {
            _x0 = new Vector4(Points[0].X, Points[1].X, Points[2].X, Points[3].X);
            _y0 = new Vector4(Points[0].Y, Points[1].Y, Points[2].Y, Points[3].Y);
            _z0 = new Vector4(Points[0].Z, Points[1].Z, Points[2].Z, Points[3].Z);
            _x1 = new Vector4(Points[4].X, Points[5].X, Points[6].X, Points[7].X);
            _y1 = new Vector4(Points[4].Y, Points[5].Y, Points[6].Y, Points[7].Y);
            _z1 = new Vector4(Points[4].Z, Points[5].Z, Points[6].Z, Points[7].Z);
            InitialPositive = InitialNegative = default;
            InitialPositive = Support(Vector3.One);
            InitialNegative = Support(-Vector3.One);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector3 Support(Vector3 Direction)
        {
            var dx = new Vector4(Direction.X); var dy = new Vector4(Direction.Y); var dz = new Vector4(Direction.Z);
            var a = (_x0 * dx + _y0 * dy) + _z0 * dz;
            var b = (_x1 * dx + _y1 * dy) + _z1 * dz;
            if (AdvSimd.Arm64.IsSupported)
            {
                var highestDot = AdvSimd.Arm64.MaxNumberAcross(AdvSimd.MaxNumber(a.AsVector128(), b.AsVector128())).ToScalar();
                if (!(highestDot > float.MinValue)) return Vector3.Zero;
                if (a.X == highestDot) return new Vector3(_x0.X, _y0.X, _z0.X);
                if (a.Y == highestDot) return new Vector3(_x0.Y, _y0.Y, _z0.Y);
                if (a.Z == highestDot) return new Vector3(_x0.Z, _y0.Z, _z0.Z);
                if (a.W == highestDot) return new Vector3(_x0.W, _y0.W, _z0.W);
                if (b.X == highestDot) return new Vector3(_x1.X, _y1.X, _z1.X);
                if (b.Y == highestDot) return new Vector3(_x1.Y, _y1.Y, _z1.Y);
                if (b.Z == highestDot) return new Vector3(_x1.Z, _y1.Z, _z1.Z);
                return new Vector3(_x1.W, _y1.W, _z1.W);
            }
            var highest = float.MinValue; var index = -1;
            if (a.X > highest) { highest = a.X; index = 0; }
            if (a.Y > highest) { highest = a.Y; index = 1; }
            if (a.Z > highest) { highest = a.Z; index = 2; }
            if (a.W > highest) { highest = a.W; index = 3; }
            if (b.X > highest) { highest = b.X; index = 4; }
            if (b.Y > highest) { highest = b.Y; index = 5; }
            if (b.Z > highest) { highest = b.Z; index = 6; }
            if (b.W > highest) index = 7;
            return index switch {
                0 => new Vector3(_x0.X, _y0.X, _z0.X),
                1 => new Vector3(_x0.Y, _y0.Y, _z0.Y),
                2 => new Vector3(_x0.Z, _y0.Z, _z0.Z),
                3 => new Vector3(_x0.W, _y0.W, _z0.W),
                4 => new Vector3(_x1.X, _y1.X, _z1.X),
                5 => new Vector3(_x1.Y, _y1.Y, _z1.Y),
                6 => new Vector3(_x1.Z, _y1.Z, _z1.Z),
                7 => new Vector3(_x1.W, _y1.W, _z1.W),
                _ => Vector3.Zero
            };
        }
    }
}
