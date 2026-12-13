/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 02/08/2016
 * Time: 01:17 a.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System.Numerics;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    /// <summary>
    ///     Description of LegacyUnderWaterFilter.
    /// </summary>
    public class LegacyUnderWaterFilter : UnderWaterFilter
    {
        private static readonly Shader WaterEffect;

        static LegacyUnderWaterFilter()
        {
            WaterEffect = Program.LegacyShader("UnderWater-before-pass-fusion.vert", "UnderWater-before-pass-fusion.frag", true);
        }

        public LegacyUnderWaterFilter()
        {
            Multiplier = new Vector4(1f, 1f, 1f, 1);
        }


        public override void Pass(FBO Src, FBO Dst)
        {
            Dst.Bind();

            WaterEffect.Bind();
            //WaterEffect["Time"] = WaterMeshBuffer.WaveMovement;
            WaterEffect["Multiplier"] = Multiplier;
            DrawQuad(WaterEffect, Src.TextureId[0]);
            WaterEffect.Unbind();

            Dst.Unbind();
        }

        public override void DrawQuad(Shader DrawingShader, uint TexID, uint Additive = 0, bool Flipped = false)
        {
            Renderer.Disable(EnableCap.DepthTest);

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, TexID);

            DrawManager.UIRenderer.DrawQuad();

            Renderer.Enable(EnableCap.DepthTest);
            Renderer.Enable(EnableCap.CullFace);
            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
        }

        public override void Dispose()
        {
        }
    }
}