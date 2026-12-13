/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 02/08/2016
 * Time: 01:16 a.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    /// <summary>
    ///     Description of BloomFilter.
    /// </summary>
    public class LegacyBlurFilter : BlurFilter
    {
        private static readonly Shader HBlurShader;
        private static readonly Shader VBlurShader;

        static LegacyBlurFilter()
        {
            HBlurShader = Program.LegacyShader("HBlur.vert", "Blur-before-pass-fusion.frag");
            VBlurShader = Program.LegacyShader("VBlur.vert", "Blur-before-pass-fusion.frag");
        }

        public override void Pass(FBO Src, FBO Dst)
        {
            Dst.Bind();
            HBlurShader.Bind();
            DrawQuad(HBlurShader, Src.TextureId[0]);
            HBlurShader.Unbind();
            Dst.Unbind();

            Src.Bind();

            VBlurShader.Bind();
            DrawQuad(VBlurShader, Dst.TextureId[0]);
            VBlurShader.Unbind();

            Src.Unbind();

            Dst.Bind();
            MainFBO.DrawQuad(Src.TextureId[0]);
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
        }

        public override void Dispose()
        {
        }
    }
}