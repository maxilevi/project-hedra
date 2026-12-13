/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 09/11/2016
 * Time: 09:22 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System;
using System.Numerics;

namespace Hedra.Engine.Rendering.Frustum
{
    public static class FrustumGJK
    {
        private struct LocalSimplex
        {
            public Vector3 A, B, C, D;
            public SimplexType Type;
        }

        private static Vector3 SupportPoint(ReadOnlySpan<Vector3> Points, Vector3 Direction)
        {
            var highest = float.MinValue;
            var support = Vector3.Zero;

            for (var i = 0; i < Points.Length; ++i)
            {
                var v = Points[i];
                var dot = Direction.X * v.X + Direction.Y * v.Y + Direction.Z * v.Z;

                if (!(dot > highest)) continue;
                highest = dot;
                support = v;
            }

            return support;
        }

        private static Vector3 SupportPoint(Vector3 Direction, ReadOnlySpan<Vector3> Points1, ReadOnlySpan<Vector3> Points2)
        {
            return SupportPoint(Points1, Direction) - SupportPoint(Points2, -Direction);
        }

        public static bool Collides(Vector3[] Points1, Vector3[] Points2)
        {
            return Collides(new ReadOnlySpan<Vector3>(Points1, 0, Points1.Length),
                new ReadOnlySpan<Vector3>(Points2, 0, Points2.Length));
        }

        internal static bool Collides(ReadOnlySpan<Vector3> Points1, ReadOnlySpan<Vector3> Points2)
        {
            var simplex = new LocalSimplex();
            var direction = Vector3.One;
            simplex.A = SupportPoint(direction, Points1, Points2);
            simplex.Type = SimplexType.Point;
            direction = -direction;
            for (var i = 0; i < 10; ++i)
            {
                var point = SupportPoint(direction, Points1, Points2);
                if (point.Dot(direction) <= 0) return false;
                if (simplex.Type == SimplexType.Point)
                {
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Edge;
                }
                else if (simplex.Type == SimplexType.Edge)
                {
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Face;
                }
                else if (simplex.Type == SimplexType.Face)
                {
                    simplex.D = simplex.C;
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Tetrahedron;
                }
                if (UpdateSimplex(ref simplex, ref direction)) return true;
            }
            return false;
        }

        internal static bool Collides(in PackedSupportPoints Points1, in PackedBoxSupport Points2)
        {
            var simplex = new LocalSimplex();
            var direction = Vector3.One;
            simplex.A = Points1.InitialPositive - Points2.Support(-direction);
            simplex.Type = SimplexType.Point;
            direction = -direction;
            for (var i = 0; i < 10; ++i)
            {
                // Every box starts with these same two frustum directions.
                // Their support points are computed once per camera matrix.
                var point = (i == 0 ? Points1.InitialNegative : Points1.Support(direction)) - Points2.Support(-direction);
                if (point.Dot(direction) <= 0) return false;
                if (simplex.Type == SimplexType.Point)
                {
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Edge;
                }
                else if (simplex.Type == SimplexType.Edge)
                {
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Face;
                }
                else if (simplex.Type == SimplexType.Face)
                {
                    simplex.D = simplex.C;
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = point;
                    simplex.Type = SimplexType.Tetrahedron;
                }
                if (UpdateSimplex(ref simplex, ref direction)) return true;
            }
            return false;
        }

        private static bool UpdateSimplex(ref LocalSimplex Simplex, ref Vector3 Direction)
        {
            return Simplex.Type switch
            {
                SimplexType.Edge => SimplexEdgeUpdate(ref Simplex, ref Direction),
                SimplexType.Face => SimplexFaceUpdate(ref Simplex, ref Direction),
                SimplexType.Tetrahedron => SimplexTetrahedronUpdate(ref Simplex, ref Direction),
                _ => false
            };
        }

        private static bool SimplexEdgeUpdate(ref LocalSimplex Simplex, ref Vector3 Direction)
        {
            var AO = -Simplex.A;
            var AB = Simplex.B - Simplex.A;
            Direction = AB.Cross(AO).Cross(AB);
            return false;
        }

        private static bool SimplexFaceUpdate(ref LocalSimplex Simplex, ref Vector3 Direction)
        {
            var AO = -Simplex.A;
            var AB = Simplex.B - Simplex.A;
            var AC = Simplex.C - Simplex.A;
            var FaceNormal = AB.Cross(AC);

            if (AB.Cross(FaceNormal).Dot(AO) > 0)
            {
                Simplex.Type = SimplexType.Edge;
                //A and B makes the edge.
                Direction = AB.Cross(AO).Cross(AB); //Ab to Ao.
                return false;
            }

            if (FaceNormal.Cross(AC).Dot(AO) > 0)
            {
                //A and B makes the edge.
                Simplex.B = Simplex.C;
                Simplex.Type = SimplexType.Edge;
                Direction = AC.Cross(AO).Cross(AC); //Ac to Ao.
                return false;
            }

            if (FaceNormal.Dot(AO) > 0)
            {
                //Above face.
                Direction = FaceNormal;
                return false;
            }

            //Below face.
            //Do a swap
            var B0 = Simplex.B;
            Simplex.B = Simplex.C;
            Simplex.C = B0;

            Direction = -FaceNormal;
            return false;
        }

        private static bool SimplexTetrahedronUpdate(ref LocalSimplex Simplex, ref Vector3 Direction)
        {
            var AO = -Simplex.A;

            var AB = Simplex.B - Simplex.A;
            var AC = Simplex.C - Simplex.A;
            if (AB.Cross(AC).Dot(AO) > 0) return UpdateSimplexTetrahedronFace(AO, ref Simplex, ref Direction);

            var AD = Simplex.D - Simplex.A;
            if (AC.Cross(AD).Dot(AO) > 0)
            {
                Simplex.B = Simplex.C;
                Simplex.C = Simplex.D;
                return UpdateSimplexTetrahedronFace(AO, ref Simplex, ref Direction);
            }

            if (AD.Cross(AB).Dot(AO) > 0)
            {
                var OldB = Simplex.B;
                Simplex.B = Simplex.D;
                Simplex.C = OldB;
                return UpdateSimplexTetrahedronFace(AO, ref Simplex, ref Direction);
            }

            return true;
        }

        private static bool UpdateSimplexTetrahedronFace(Vector3 AO, ref LocalSimplex Simplex, ref Vector3 Direction)
        {
            var AB = Simplex.B - Simplex.A;
            var AC = Simplex.C - Simplex.A;
            var FaceNormal = AB.Cross(AC);

            if (AB.Cross(FaceNormal).Dot(AO) > 0)
            {
                //Test if origin it is in the voronoi region of the AB edge.
                Simplex.Type = SimplexType.Edge;
                //Get the perpendicular direction of the edge towards the origin.
                Direction = AB.Cross(AO).Cross(AB);
                return false;
            }

            if (FaceNormal.Cross(AC).Dot(AO) > 0)
            {
                //Test if origin it is in the voronoi region of the AC edge.
                //Change to edge.
                Simplex.B = Simplex.C;
                Simplex.Type = SimplexType.Edge;
                //Get the perpendicular direction of the edge towards the origin.
                Direction = AC.Cross(AO).Cross(AC);
                return false;
            }

            Simplex.Type = SimplexType.Face;
            Direction = FaceNormal;

            return false;
        }
    }
}
