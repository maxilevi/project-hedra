using System;
using System.Linq;
using System.Numerics;
using Hedra.Game;
using Hedra.Numerics;

namespace Hedra.Engine.Rendering.Frustum
{
    public class BoundingFrustum
    {
        private static readonly Vector4[] UnitCube = new Vector4[8]
        {
            new Vector4(-1, -1, -1, 1),
            new Vector4(-1, -1, 1, 1),
            new Vector4(-1, 1, -1, 1),
            new Vector4(1, -1, -1, 1),
            new Vector4(1, -1, 1, 1),
            new Vector4(-1, 1, 1, 1),
            new Vector4(1, 1, -1, 1),
            new Vector4(1, 1, 1, 1)
        };

        private readonly Vector3[] _corners;
        private readonly Plane[] _planes;
        private PackedSupportPoints _support;
        private Matrix4x4 _modelView;

        private Matrix4x4 _projection;

        public BoundingFrustum()
        {
            _corners = new Vector3[8];
            _planes = new[]
            {
                new Plane(),
                new Plane(),
                new Plane(),
                new Plane(),
                new Plane(),
                new Plane()
            };
        }

        private Plane LeftPlane => _planes[0];
        private Plane RightPlane => _planes[1];
        private Plane BottomPlane => _planes[2];
        private Plane TopPlane => _planes[3];
        private Plane NearPlane => _planes[4];
        private Plane FarPlane => _planes[5];

        public bool Contains(ref Vector3 Min, ref Vector3 Max)
        {
            if (Vector.IsHardwareAccelerated)
            {
                var box = new PackedBoxSupport(Min, Max);
                return FrustumGJK.Collides(in _support, in box);
            }
            Span<Vector3> points = stackalloc Vector3[8];
            points[0] = Min;
            points[1] = new Vector3(Max.X, Min.Y, Max.Z);
            points[2] = new Vector3(Max.X, Min.Y, Min.Z);
            points[3] = new Vector3(Min.X, Min.Y, Max.Z);
            points[4] = new Vector3(Min.X, Max.Y, Min.Z);
            points[5] = new Vector3(Min.X, Max.Y, Max.Z);
            points[6] = new Vector3(Max.X, Max.Y, Min.Z);
            points[7] = Max;
            return FrustumGJK.Collides(_corners, points);
        }

        public void SetMatrices(Matrix4x4 Projection, Matrix4x4 ModelView)
        {
            _projection = Projection;
            _modelView = ModelView;
            CreateCorners();
            _support = new PackedSupportPoints(_corners);
            CreatePlanes();
        }

        private void CreatePlanes()
        {
            var view = _modelView.Transposed();
            var viewProjection = _projection * view;

            LeftPlane.Normal = (viewProjection.Column3() + viewProjection.Column0()).Xyz();
            RightPlane.Normal = (viewProjection.Column3() - viewProjection.Column0()).Xyz();
            BottomPlane.Normal = (viewProjection.Column3() + viewProjection.Column1()).Xyz();
            TopPlane.Normal = (viewProjection.Column3() - viewProjection.Column1()).Xyz();
            NearPlane.Normal = viewProjection.Column2().Xyz();
            FarPlane.Normal = (viewProjection.Column3() - viewProjection.Column2()).Xyz();

            LeftPlane.Distance = viewProjection.M44 + viewProjection.M41;
            RightPlane.Distance = viewProjection.M44 - viewProjection.M41;
            BottomPlane.Distance = viewProjection.M44 + viewProjection.M42;
            TopPlane.Distance = viewProjection.M44 - viewProjection.M42;
            NearPlane.Distance = -viewProjection.M43;
            FarPlane.Distance = viewProjection.M44 - viewProjection.M43;

            for (var i = 0; i < _planes.Length; ++i)
            {
                var invMagnitude = 1f / _planes[i].Normal.Length();
                _planes[i].Normal *= invMagnitude;
                _planes[i].Distance *= invMagnitude;
            }
        }

        private void CreateCorners()
        {
            var invProjection = _projection.Inverted();
            var invModelView = _modelView.Inverted();
            for (var i = 0; i < _corners.Length; ++i)
            {
                var transformed = Vector4.Transform(UnitCube[i], invProjection);
                _corners[i] = Vector3.Transform(transformed.Xyz() / transformed.W, invModelView);
            }
        }

        public void Draw(Matrix4x4 DrawingMatrix)
        {
            if (GameSettings.DebugFrustum)
            {
                var invProjection = Matrix4x4.CreatePerspectiveFieldOfView(50 * Mathf.Radian, 1.33f, 4, 64).Inverted();
                var position = Vector3.Zero;
                var newCorners = UnitCube.Select(V => Vector4.Transform(V, invProjection))
                    .Select(P => P.Xyz() / P.W + position).Select(P => Vector3.Transform(P, DrawingMatrix)).ToArray();
                for (var i = 0; i < newCorners.Length; ++i) BasicGeometry.DrawPoint(newCorners[i], Vector4.One, 10);

                for (var i = 0; i < _planes.Length; ++i)
                    BasicGeometry.DrawLine(DrawingMatrix.ExtractTranslation() + _planes[i].Normal * 32,
                        DrawingMatrix.ExtractTranslation() + _planes[i].Normal * 48, Vector4.One, 5);
            }
        }
    }
}
