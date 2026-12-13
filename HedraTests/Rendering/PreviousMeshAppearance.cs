using System;
using System.Collections.Generic;
using System.Numerics;
namespace HedraTests.Rendering
{
    // Frozen immediate pre-change appearance operations and support scans.
    internal static class PreviousMeshAppearance
    {
        public static void AddWindValues(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extradata,
            float Scalar = 1)
        {
            AddWindValues(Vertices, Colors, Extradata, -Vector4.One, Scalar);
        }

        public static void AddWindValues(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extradata,
            Vector4 ColorFilter, float Scalar = 1)
        {
            AddWindValues(
                Vertices,
                Colors,
                Extradata,
                ColorFilter,
                SupportPoint(Vertices, Colors, -Vector3.UnitY, ColorFilter),
                SupportPoint(Vertices, Colors, Vector3.UnitY, ColorFilter),
                Scalar
            );
        }

        public static void AddWindValues(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extradata,
            Vector4 ColorFilter, Vector3 Lowest, Vector3 Highest, float Scalar)
        {
            var values = new float[Vertices.Count];
            var all = ColorFilter == -Vector4.One;
            for (var i = 0; i < Extradata.Count; i++)
            {
                if (Colors[i] != ColorFilter && !all)
                {
                    values[i] = 0;
                    continue;
                }

                var shade = Vector3.Dot(Vertices[i] - Lowest, Vector3.UnitY) /
                            Vector3.Dot(Highest - Lowest, Vector3.UnitY);
                Extradata[i] = (shade + (float)Math.Pow(shade, 1.3)) * Scalar;
            }
        }

        public static void PaintMesh(IList<Vector4> Colors, Vector4 Color)
        {
            for (var i = 0; i < Colors.Count; i++) Colors[i] = Color;
        }

        public static void ColorMesh(IList<Vector4> Colors, Vector4 OriginalColor, Vector4 ReplacementColor)
        {
            for (var i = 0; i < Colors.Count; i++)
                if ((Colors[i] - OriginalColor).Length() < .01f)
                    Colors[i] = ReplacementColor;
        }

        public static Vector3 SupportPoint(IList<Vector3> Vertices, IList<Vector4> Colors, Vector3 Direction)
        {
            return SupportPoint(Vertices, Colors, Direction, -Vector4.One);
        }

        public static Vector3 SupportPoint(IList<Vector3> Vertices, IList<Vector4> Colors, Vector3 Direction,
            Vector4 Color)
        {
            var hasColors = Colors.Count != 0;
            var highest = float.MinValue;
            var support = Vector3.Zero;
            var all = Color == -Vector4.One;
            for (var i = Vertices.Count - 1; i > -1; i--)
            {
                if (hasColors)
                    if (Colors[i] != Color && !all)
                        continue;

                var v = Vertices[i];
                var dot = Vector3.Dot(Direction, v);

                if (!(dot > highest)) continue;
                highest = dot;
                support = v;
            }

            return support;
        }

        public static void GraduateColor(IList<Vector3> Vertices, IList<Vector4> Colors, Vector3 Direction)
        {
            GraduateColor(Vertices, Colors, Direction, .3f);
        }

        public static void GraduateColor(IList<Vector3> Vertices, IList<Vector4> Colors, Vector3 Direction,
            float Amount)
        {
            var highest = SupportPoint(Vertices, Colors, Direction);
            var lowest = SupportPoint(Vertices, Colors, -Direction);

            var dot = Vector3.Dot(highest - lowest, Direction);
            for (var i = 0; i < Vertices.Count; i++)
            {
                var shade = Vector3.Dot(Vertices[i] - lowest, Direction) / dot;
                Colors[i] += new Vector4(Amount, Amount, Amount, 0) * shade;
            }
        }

    }
}
