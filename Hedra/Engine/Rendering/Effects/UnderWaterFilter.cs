/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 02/08/2016
 * Time: 01:17 a.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System.Numerics;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     Description of UnderWaterFilter.
    /// </summary>
    public class UnderWaterFilter : Filter
    {
        private static readonly Shader WaterEffect;

        static UnderWaterFilter()
        {
            WaterEffect = Shader.Build("Shaders/UnderWater.vert", "Shaders/UnderWater.frag");
        }

        public UnderWaterFilter()
        {
            Multiplier = new Vector4(1f, 1f, 1f, 1);
        }

        public Vector4 Multiplier { get; set; }
        public bool FlipVertically { get; set; } = true;
        public bool ClearAlpha { get; set; }
        public int CopyClampPasses { get; set; }

        public override void Pass(FBO Src, FBO Dst)
        {
            Dst.Bind();

            WaterEffect.Bind();
            //WaterEffect["Time"] = WaterMeshBuffer.WaveMovement;
            WaterEffect["Multiplier"] = Multiplier;
            WaterEffect["FlipVertically"] = FlipVertically ? 1 : 0;
            WaterEffect["ClearAlpha"] = ClearAlpha ? 1 : 0;
            WaterEffect["CopyClampPasses"] = CopyClampPasses;
            WaterEffect["CopyOutputUnorm8"] = Dst.Formats[0] == PixelInternalFormat.Rgba8 ? 1 : 0;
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
