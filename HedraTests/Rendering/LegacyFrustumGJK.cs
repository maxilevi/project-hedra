// Frozen frustum oracle before local GJK state optimization.
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine;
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

namespace HedraTests.Rendering
{
    public static class LegacyFrustumGJK
    {
        private static readonly Func<LegacySimplex, bool>[] SimplexUpdateFuncs;
        private static Vector3 _direction;

        static LegacyFrustumGJK()
        {
            SimplexUpdateFuncs = new Func<LegacySimplex, bool>[(int)LegacySimplexType.MaxCount];
            SimplexUpdateFuncs[(int)LegacySimplexType.Point] = LegacySimplex => false;
            SimplexUpdateFuncs[(int)LegacySimplexType.Edge] = SimplexEdgeUpdate;
            SimplexUpdateFuncs[(int)LegacySimplexType.Face] = SimplexFaceUpdate;
            SimplexUpdateFuncs[(int)LegacySimplexType.Tetrahedron] = SimplexTetrahedronUpdate;
        }

        private static Vector3 SupportPoint(Vector3[] Points, Vector3 Direction)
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

        private static LegacySimplexVertex SupportPoint(Vector3 Direction, Vector3[] Points1, Vector3[] Points2)
        {
            var a = SupportPoint(Points1, Direction);
            var b = SupportPoint(Points2, -Direction);
            return new LegacySimplexVertex
            {
                SupportA = a,
                SupportB = b,
                SupportPoint = a - b
            };
        }

        public static bool Collides(Vector3[] Points1, Vector3[] Points2)
        {
            var simplex = LegacySimplex.Cache;
            simplex.Lock();

            _direction = Vector3.One;
            simplex.A = SupportPoint(_direction, Points1, Points2);
            simplex.Type = LegacySimplexType.Point;
            _direction = -_direction;

            for (var i = 0; i < 10; ++i)
            {
                var newSimplexVertex = SupportPoint(_direction, Points1, Points2);

                if (newSimplexVertex.SupportPoint.Dot(_direction) <= 0)
                {
                    simplex.Unlock();
                    return false;
                }

                if (simplex.Type == LegacySimplexType.Point)
                {
                    simplex.B = simplex.A;
                    simplex.A = newSimplexVertex;
                    simplex.Type = LegacySimplexType.Edge;
                }

                else if (simplex.Type == LegacySimplexType.Edge)
                {
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = newSimplexVertex;
                    simplex.Type = LegacySimplexType.Face;
                }

                else if (simplex.Type == LegacySimplexType.Face)
                {
                    simplex.D = simplex.C;
                    simplex.C = simplex.B;
                    simplex.B = simplex.A;
                    simplex.A = newSimplexVertex;
                    simplex.Type = LegacySimplexType.Tetrahedron;
                }

                if (UpdateSimplex(simplex))
                {
                    simplex.Unlock();
                    return true;
                }
            }

            simplex.Unlock();
            return false;
        }

        private static bool UpdateSimplex(LegacySimplex LegacySimplex)
        {
            return SimplexUpdateFuncs[(int)LegacySimplex.Type](LegacySimplex);
        }

        private static bool SimplexEdgeUpdate(LegacySimplex LegacySimplex)
        {
            var AO = -LegacySimplex.A.SupportPoint;
            var AB = LegacySimplex.B.SupportPoint - LegacySimplex.A.SupportPoint;
            _direction = AB.Cross(AO).Cross(AB);
            return false;
        }

        private static bool SimplexFaceUpdate(LegacySimplex LegacySimplex)
        {
            var AO = -LegacySimplex.A.SupportPoint;
            var AB = LegacySimplex.B.SupportPoint - LegacySimplex.A.SupportPoint;
            var AC = LegacySimplex.C.SupportPoint - LegacySimplex.A.SupportPoint;
            var FaceNormal = AB.Cross(AC);

            if (AB.Cross(FaceNormal).Dot(AO) > 0)
            {
                LegacySimplex.Type = LegacySimplexType.Edge;
                //A and B makes the edge.
                _direction = AB.Cross(AO).Cross(AB); //Ab to Ao.
                return false;
            }

            if (FaceNormal.Cross(AC).Dot(AO) > 0)
            {
                //A and B makes the edge.
                LegacySimplex.B = LegacySimplex.C;
                LegacySimplex.Type = LegacySimplexType.Edge;
                _direction = AC.Cross(AO).Cross(AC); //Ac to Ao.
                return false;
            }

            if (FaceNormal.Dot(AO) > 0)
            {
                //Above face.
                _direction = FaceNormal;
                return false;
            }

            //Below face.
            //Do a swap
            var B0 = LegacySimplex.B;
            LegacySimplex.B = LegacySimplex.C;
            LegacySimplex.C = B0;

            _direction = -FaceNormal;
            return false;
        }

        private static bool SimplexTetrahedronUpdate(LegacySimplex LegacySimplex)
        {
            var AO = -LegacySimplex.A.SupportPoint;

            var AB = LegacySimplex.B.SupportPoint - LegacySimplex.A.SupportPoint;
            var AC = LegacySimplex.C.SupportPoint - LegacySimplex.A.SupportPoint;
            if (AB.Cross(AC).Dot(AO) > 0) return UpdateSimplexTetrahedronFace(AO, LegacySimplex);

            var AD = LegacySimplex.D.SupportPoint - LegacySimplex.A.SupportPoint;
            if (AC.Cross(AD).Dot(AO) > 0)
            {
                LegacySimplex.B = LegacySimplex.C;
                LegacySimplex.C = LegacySimplex.D;
                return UpdateSimplexTetrahedronFace(AO, LegacySimplex);
            }

            if (AD.Cross(AB).Dot(AO) > 0)
            {
                var OldB = LegacySimplex.B;
                LegacySimplex.B = LegacySimplex.D;
                LegacySimplex.C = OldB;
                return UpdateSimplexTetrahedronFace(AO, LegacySimplex);
            }

            return true;
        }

        private static bool UpdateSimplexTetrahedronFace(Vector3 AO, LegacySimplex LegacySimplex)
        {
            var AB = LegacySimplex.B.SupportPoint - LegacySimplex.A.SupportPoint;
            var AC = LegacySimplex.C.SupportPoint - LegacySimplex.A.SupportPoint;
            var FaceNormal = AB.Cross(AC);

            if (AB.Cross(FaceNormal).Dot(AO) > 0)
            {
                //Test if origin it is in the voronoi region of the AB edge.
                LegacySimplex.Type = LegacySimplexType.Edge;
                //Get the perpendicular direction of the edge towards the origin.
                _direction = AB.Cross(AO).Cross(AB);
                return false;
            }

            if (FaceNormal.Cross(AC).Dot(AO) > 0)
            {
                //Test if origin it is in the voronoi region of the AC edge.
                //Change to edge.
                LegacySimplex.B = LegacySimplex.C;
                LegacySimplex.Type = LegacySimplexType.Edge;
                //Get the perpendicular direction of the edge towards the origin.
                _direction = AC.Cross(AO).Cross(AC);
                return false;
            }

            LegacySimplex.Type = LegacySimplexType.Face;
            _direction = FaceNormal;

            return false;
        }
    }
}
