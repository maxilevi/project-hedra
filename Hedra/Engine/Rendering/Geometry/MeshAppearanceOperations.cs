using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Framework;

namespace Hedra.Engine.Rendering.Geometry
{
    internal static class MeshAppearanceOperations
    {
        private static bool Packed<T>(IList<T> Values) where T : unmanaged =>
            Values?.GetType() == typeof(List<T>) || Values?.GetType() == typeof(NativeList<T>);

        private static unsafe Span<T> View<T>(IList<T> Values) where T : unmanaged =>
            Values is List<T> list ? CollectionsMarshal.AsSpan(list) :
                new Span<T>((void*)((NativeList<T>)Values).Pointer, Values.Count);

        internal static bool Paint(IList<Vector4> Colors, Vector4 Color)
        {
            if (!Packed(Colors)) return false;
            // Managed setters retain the list's normal enumerator invalidation.
            if (Colors is List<Vector4> list)
                for (var i = 0; i < list.Count; i++) list[i] = Color;
            else View(Colors).Fill(Color);
            return true;
        }

        internal static bool ReplaceColor(IList<Vector4> Colors, Vector4 Original, Vector4 Replacement)
        {
            if (!Packed(Colors)) return false;
            if (Colors is List<Vector4> list)
            {
                for (var i = 0; i < list.Count; i++)
                    if ((list[i] - Original).Length() < .01f) list[i] = Replacement;
            }
            else
            {
                var colors = View(Colors);
                for (var i = 0; i < colors.Length; i++)
                    if ((colors[i] - Original).Length() < .01f) colors[i] = Replacement;
            }
            return true;
        }

        private static void Bounds(ReadOnlySpan<Vector3> Vertices, ReadOnlySpan<Vector4> Colors,
            Vector3 Direction, Vector4 Filter, out Vector3 Lowest, out Vector3 Highest)
        {
            Lowest = Highest = Vector3.Zero;
            var lowDot = float.MinValue; var highDot = float.MinValue;
            var negative = -Direction; var all = Filter == -Vector4.One;
            for (var i = Vertices.Length - 1; i >= 0; i--)
            {
                if (!all && Colors[i] != Filter) continue;
                var vertex = Vertices[i];
                var high = Vector3.Dot(Direction, vertex);
                var low = Vector3.Dot(negative, vertex);
                if (high > highDot) { highDot = high; Highest = vertex; }
                if (low > lowDot) { lowDot = low; Lowest = vertex; }
            }
        }

        internal static bool Graduate(IList<Vector3> Vertices, IList<Vector4> Colors, Vector3 Direction, float Amount)
        {
            if (!Packed(Vertices) || !Packed(Colors) || Vertices.Count != Colors.Count) return false;
            var vertices = View(Vertices); var colors = View(Colors);
            Bounds(vertices, colors, Direction, -Vector4.One, out var lowest, out var highest);
            var dot = Vector3.Dot(highest - lowest, Direction);
            var list = Colors as List<Vector4>;
            for (var i = 0; i < vertices.Length; i++)
            {
                var shade = Vector3.Dot(vertices[i] - lowest, Direction) / dot;
                var value = colors[i] + new Vector4(Amount, Amount, Amount, 0) * shade;
                if (list != null) list[i] = value;
                else colors[i] = value;
            }
            return true;
        }

        private static bool WindLists(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extra) =>
            Packed(Vertices) && Packed(Colors) && Packed(Extra) &&
            Vertices.Count == Colors.Count && Vertices.Count == Extra.Count;

        internal static bool Wind(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extra,
            Vector4 Filter, float Scalar)
        {
            if (!WindLists(Vertices, Colors, Extra)) return false;
            var vertices = View(Vertices); var colors = View(Colors);
            Bounds(vertices, colors, Vector3.UnitY, Filter, out var lowest, out var highest);
            Wind(vertices, colors, Extra, Filter, lowest, highest, Scalar);
            return true;
        }

        internal static bool Wind(IList<Vector3> Vertices, IList<Vector4> Colors, IList<float> Extra,
            Vector4 Filter, Vector3 Lowest, Vector3 Highest, float Scalar)
        {
            if (!WindLists(Vertices, Colors, Extra)) return false;
            Wind(View(Vertices), View(Colors), Extra, Filter, Lowest, Highest, Scalar);
            return true;
        }

        private static void Wind(ReadOnlySpan<Vector3> Vertices, ReadOnlySpan<Vector4> Colors, IList<float> Extra,
            Vector4 Filter, Vector3 Lowest, Vector3 Highest, float Scalar)
        {
            var extra = View(Extra); var list = Extra as List<float>; var all = Filter == -Vector4.One;
            var dot = Vector3.Dot(Highest - Lowest, Vector3.UnitY);
            for (var i = 0; i < extra.Length; i++)
            {
                if (!all && Colors[i] != Filter) continue;
                var shade = Vector3.Dot(Vertices[i] - Lowest, Vector3.UnitY) / dot;
                var value = (shade + (float)Math.Pow(shade, 1.3)) * Scalar;
                if (list != null) list[i] = value;
                else extra[i] = value;
            }
        }
    }
}
