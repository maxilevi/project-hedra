using System;
using System.Numerics;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Windowing;
using Hedra.Numerics;

namespace Hedra.Engine.EnvironmentSystem
{
    // Reuse the star cube's interpolation; reconstructing its rays from a
    // fullscreen quad can move the high-frequency stars at cubemap seams.
    internal sealed class SkyComposite : IDisposable
    {
        private readonly Shader _shader = Shader.Build("Shaders/SkyComposite.vert", "Shaders/SkyComposite.frag");

        internal static bool CanDraw(Vector4 Top, Vector4 Bottom, float Height, float DayFactor, float Daytime)
        {
            var target = DrawManager.MainBuffer?.Ssao?.FirstPass;
            if (target == null || Renderer.FBOBound != target.Id || target.Formats[0] != PixelInternalFormat.Rgba32f && target.Formats[0] != PixelInternalFormat.Rgba16f ||
                !InUnitRange(Top) || !InUnitRange(Bottom) || !float.IsFinite(Height) || Height <= 0 ||
                !(DayFactor >= 0 && DayFactor <= 1 && Daytime >= 0 && Daytime <= 2)) return false;
            var projection = Culling.ProjectionMatrix;
            if (!(projection.M11 > 0 && float.IsFinite(projection.M11) && projection.M22 > 0 && float.IsFinite(projection.M22)) ||
                !float.IsFinite(projection.M33) || !float.IsFinite(projection.M43) ||
                projection.M12 != 0 || projection.M13 != 0 || projection.M14 != 0 ||
                projection.M21 != 0 || projection.M23 != 0 || projection.M24 != 0 ||
                projection.M31 != 0 || projection.M32 != 0 || projection.M34 != -1 ||
                projection.M41 != 0 || projection.M42 != 0 || projection.M44 != 0) return false;
            // The cube must cover the whole viewport, including the near/far planes.
            var near = projection.M43 / (projection.M33 - 1);
            var far = projection.M43 / (projection.M33 + 1);
            if (!(near > 0 && near < 3.9f && far > 8)) return false;
            var view = Culling.ModelViewMatrix;
            var x = new Vector3(view.M11, view.M12, view.M13);
            var y = new Vector3(view.M21, view.M22, view.M23);
            var z = new Vector3(view.M31, view.M32, view.M33);
            if (view.M14 != 0 || view.M24 != 0 || view.M34 != 0 || view.M44 != 1 ||
                !(Math.Abs(x.LengthSquared() - 1) < .0001f && Math.Abs(y.LengthSquared() - 1) < .0001f &&
                  Math.Abs(z.LengthSquared() - 1) < .0001f && Math.Abs(Vector3.Dot(x, y)) < .0001f &&
                  Math.Abs(Vector3.Dot(x, z)) < .0001f && Math.Abs(Vector3.Dot(y, z)) < .0001f &&
                  Vector3.Dot(Vector3.Cross(x, y), z) > .9999f)) return false;
            // Floating-point attachments preserve the unclamped source-alpha
            // blends. Other targets and blend equations keep the original passes.
            return Renderer.GetInteger(GetPName.BlendSrcRgb) == (int)BlendingFactor.SrcAlpha &&
                Renderer.GetInteger(GetPName.BlendDstRgb) == (int)BlendingFactor.OneMinusSrcAlpha &&
                Renderer.GetInteger(GetPName.BlendSrcAlpha) == (int)BlendingFactor.SrcAlpha &&
                Renderer.GetInteger(GetPName.BlendDstAlpha) == (int)BlendingFactor.OneMinusSrcAlpha &&
                Renderer.GetInteger(GetPName.BlendEquationRgb) == (int)BlendEquationMode.FuncAdd &&
                Renderer.GetInteger(GetPName.BlendEquationAlpha) == (int)BlendEquationMode.FuncAdd;
        }

        private static bool InUnitRange(Vector4 Color) => Color.X >= 0 && Color.X <= 1 && Color.Y >= 0 && Color.Y <= 1 &&
            Color.Z >= 0 && Color.Z <= 1 && Color.W >= 0 && Color.W <= 1;

        internal void Draw(SkyOverlay Stars, SkyOverlay Sun, Vector4 Top, Vector4 Bottom, float Height, bool Behind = false)
        {
            Matrix4x4.Invert(Sun.TransformationMatrix, out var sunInverse);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            var previousCube = (uint)Renderer.GetInteger(GetPName.TextureBindingCubeMap);
            Renderer.Disable(EnableCap.Blend);
            if (Behind)
            {
                Renderer.Enable(EnableCap.DepthTest);
                Renderer.DepthFunc(DepthFunction.Lequal);
                Renderer.DepthMask(false);
            }
            else Renderer.Disable(EnableCap.DepthTest);
            _shader.Bind();
            _shader.SetUniform("Behind", Behind ? 1 : 0);
            _shader.SetUniform("mvp", Culling.ModelViewMatrix.ClearTranslation() * Culling.ProjectionMatrix);
            _shader.SetUniform("trans_matrix", Matrix4x4.CreateScale(4));
            _shader.SetUniform("SunInverseRotation", sunInverse);
            _shader.SetUniform("topColor", Top); _shader.SetUniform("botColor", Bottom); _shader.SetUniform("height", Height);
            _shader.SetUniform("StarsMap", 0); _shader.SetUniform("SunMap", 1);
            _shader.SetUniform("StarsFactor", Stars.ColorMultiplier); _shader.SetUniform("SunFactor", Sun.ColorMultiplier);
            Renderer.BindTexture(TextureTarget.TextureCubeMap, Sun.TextureId);
            Renderer.ActiveTexture(TextureUnit.Texture0); Renderer.BindTexture(TextureTarget.TextureCubeMap, Stars.TextureId);
            Stars.DrawGeometry();
            Renderer.BindTexture(TextureTarget.TextureCubeMap, 0);
            Renderer.ActiveTexture(TextureUnit.Texture1); Renderer.BindTexture(TextureTarget.TextureCubeMap, previousCube);
            Renderer.ActiveTexture(TextureUnit.Texture0);
            _shader.Unbind();
            if (Behind)
            {
                Renderer.DepthMask(true);
                Renderer.DepthFunc(DepthFunction.Less);
            }
            Renderer.Enable(EnableCap.DepthTest); Renderer.Enable(EnableCap.CullFace);
        }

        public void Dispose() => _shader.Dispose();
    }
}
