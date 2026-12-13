using System;
using System.Numerics;
using Hedra.Framework;

namespace Hedra.Engine.Rendering.Geometry
{
    internal static class NativeMeshBounds
    {
        private static bool CanScan(NativeVertexData Mesh) =>
            Mesh.Vertices.GetType() == typeof(NativeList<Vector3>) &&
            Mesh.Colors.GetType() == typeof(NativeList<Vector4>) &&
            (Mesh.Colors.Count == 0 || Mesh.Colors.Count == Mesh.Vertices.Count);

        internal static unsafe float MaximumY(NativeVertexData Mesh)
        {
            if (!CanScan(Mesh)) return Mesh.SupportPoint(Vector3.UnitY).Y;
            var highest = float.MinValue; var support = 0f;
            var points = (Vector3*)Mesh.Vertices.Pointer;
            for (var i = Mesh.Vertices.Count - 1; i >= 0; i--)
            {
                var p = points[i];
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                    return Mesh.SupportPoint(Vector3.UnitY).Y;
                if (p.Y > highest) { highest = p.Y; support = p.Y; }
            }
            return support;
        }

        internal static unsafe void Compute(NativeVertexData Mesh, out Vector3 Minimum, out Vector3 Maximum)
        {
            if (!CanScan(Mesh))
            {
                Reference(Mesh, out Minimum, out Maximum);
                return;
            }
            Minimum = Maximum = Vector3.Zero;
            var positive = new Vector3(float.MinValue);
            var negative = new Vector3(float.MinValue);
            var points = (Vector3*)Mesh.Vertices.Pointer;
            for (var i = Mesh.Vertices.Count - 1; i >= 0; i--)
            {
                var p = points[i];
                // For finite points, axis dot products compare exactly like the
                // component (or its negation). Preserve the selected component's
                // bits, strict ties, reverse order and float.MinValue sentinel.
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                {
                    // Axis dot products include 0 * other components. Infinities
                    // and NaNs therefore need the original six full dot scans.
                    Reference(Mesh, out Minimum, out Maximum);
                    return;
                }
                if (p.X > positive.X) { positive.X = p.X; Maximum.X = p.X; }
                if (p.Y > positive.Y) { positive.Y = p.Y; Maximum.Y = p.Y; }
                if (p.Z > positive.Z) { positive.Z = p.Z; Maximum.Z = p.Z; }
                if (-p.X > negative.X) { negative.X = -p.X; Minimum.X = p.X; }
                if (-p.Y > negative.Y) { negative.Y = -p.Y; Minimum.Y = p.Y; }
                if (-p.Z > negative.Z) { negative.Z = -p.Z; Minimum.Z = p.Z; }
            }
        }

        private static void Reference(NativeVertexData Mesh, out Vector3 Minimum, out Vector3 Maximum)
        {
            Minimum = new Vector3(Mesh.SupportPoint(-Vector3.UnitX).X, Mesh.SupportPoint(-Vector3.UnitY).Y,
                Mesh.SupportPoint(-Vector3.UnitZ).Z);
            Maximum = new Vector3(Mesh.SupportPoint(Vector3.UnitX).X, Mesh.SupportPoint(Vector3.UnitY).Y,
                Mesh.SupportPoint(Vector3.UnitZ).Z);
        }
    }
}
