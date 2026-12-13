/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 02/08/2016
 * Time: 01:16 a.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     Description of BloomFilter.
    /// </summary>
    public class BlurFilter : Filter
    {
        private static readonly Shader HBlurShader;
        private static readonly Shader VBlurShader;
        private static readonly Shader VBlurCopyShader;
        private FBO _scratch;
        private FBO _copyScratch;
        public bool FlipVertically { get; set; } = true;

        static BlurFilter()
        {
            HBlurShader = Shader.Build("Shaders/HBlur.vert", "Shaders/Blur.frag");
            VBlurShader = Shader.Build("Shaders/VBlur.vert", "Shaders/BlurFinal.frag");
            VBlurCopyShader = Shader.Build("Shaders/VBlur.vert", "Shaders/Blur.frag");
        }

        public override void Pass(FBO Src, FBO Dst)
        {
            // Folding the copy costs more on the ordinary blur path. Keep its
            // simpler shader, but preserve the source for frozen backgrounds.
            if (FlipVertically)
            {
                PassWithCopy(Src, Dst, Src.Formats[0], false);
                return;
            }
            if (_scratch == null || _scratch.Size != Dst.Size || _scratch.Formats[0] != Dst.Formats[0])
            {
                _scratch?.Dispose();
                _scratch = new FBO(Dst.Size, Format: Dst.Formats[0], Depth: false);
            }
            _scratch.Bind();
            HBlurShader.Bind();
            HBlurShader["Flipped"] = 0;
            DrawQuad(HBlurShader, Src.TextureId[0]);
            HBlurShader.Unbind();
            _scratch.Unbind();

            Dst.Bind();
            VBlurShader.Bind();
            VBlurShader["Flipped"] = FlipVertically ? 1 : 0;
            VBlurShader["CopyClampPasses"] = FlipVertically ? 1 : 3;
            VBlurShader["CopyOutputUnorm8"] = Dst.Formats[0] == PixelInternalFormat.Rgba8 ? 1 : 0;
            DrawQuad(VBlurShader, _scratch.TextureId[0]);
            VBlurShader.Unbind();
            Dst.Unbind();
        }

        internal void PassFromCopy(FBO Src, FBO Dst, PixelInternalFormat IntermediateFormat)
        {
            PassWithCopy(Src, Dst, IntermediateFormat, true);
        }

        internal void PassMutable(FBO Src, FBO Dst)
        {
            PassWithCopy(Src, Dst, Src.Formats[0], false, Src);
        }

        private void PassWithCopy(FBO Src, FBO Dst, PixelInternalFormat IntermediateFormat, bool Copied, FBO Intermediate = null)
        {
            if (Intermediate == null)
            {
                if (_copyScratch == null || _copyScratch.Size != Src.Size || _copyScratch.Formats[0] != IntermediateFormat)
                {
                    _copyScratch?.Dispose();
                    _copyScratch = new FBO(Src.Size, Format: IntermediateFormat, Depth: false);
                }
                Intermediate = _copyScratch;
            }
            if (Copied)
            {
                // Preserve the original copy's quantization, clamp and flip,
                // without overwriting the captured scene used by frozen menus.
                Intermediate.Bind();
                MainFBO.DrawQuad(Src.TextureId[0]);
                Intermediate.Unbind();
            }
            Dst.Bind();
            HBlurShader.Bind();
            HBlurShader["Flipped"] = 0;
            DrawQuad(HBlurShader, Copied ? Intermediate.TextureId[0] : Src.TextureId[0]);
            HBlurShader.Unbind();
            Intermediate.Bind();
            VBlurCopyShader.Bind();
            DrawQuad(VBlurCopyShader, Dst.TextureId[0]);
            VBlurCopyShader.Unbind();
            Intermediate.Unbind();
            Dst.Bind();
            MainFBO.DrawQuad(Intermediate.TextureId[0]);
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
            _scratch?.Dispose();
            _copyScratch?.Dispose();
        }
    }
}
