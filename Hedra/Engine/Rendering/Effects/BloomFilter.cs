/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 02/08/2016
 * Time: 01:16 a.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Game;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     Description of BloomFilter.
    /// </summary>
    public class BloomFilter : Filter
    {
        private static readonly Shader Bloom;
        private static readonly Shader HBlurShader;
        private static readonly Shader VBlurShader;
        public FBO HBloomFbo = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 4), System.Math.Max(1, GameSettings.RenderHeight / 4), Depth: false);
        public int TopColorUniform, BotColorUniform, HeightUniform;
        public FBO VBloomFbo = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 4), System.Math.Max(1, GameSettings.RenderHeight / 4), Depth: false);

        static BloomFilter()
        {
            Bloom = Shader.Build("Shaders/Bloom.vert", "Shaders/Bloom.frag");
            HBlurShader = Shader.Build("Shaders/HBlur.vert", "Shaders/Blur.frag");
            VBlurShader = Shader.Build("Shaders/VBlur.vert", "Shaders/Blur.frag");
        }


        public override void Pass(FBO Src, FBO Dst)
        {
            HBloomFbo.Bind();
            Bloom.Bind();
            Bloom["Modifier"] = GameSettings.BloomModifier;
            Renderer.Clear(ClearBufferMask.ColorBufferBit);
            DrawQuad(Bloom, Src.TextureId[0]);

            Bloom.Unbind();
            HBloomFbo.Unbind();

            VBloomFbo.Bind();
            HBlurShader.Bind();

            Renderer.Clear(ClearBufferMask.ColorBufferBit);
            DrawQuad(HBlurShader, HBloomFbo.TextureId[0]);

            HBlurShader.Unbind();
            VBloomFbo.Unbind();

            HBloomFbo.Bind();
            VBlurShader.Bind();

            Renderer.Clear(ClearBufferMask.ColorBufferBit);
            DrawQuad(VBlurShader, VBloomFbo.TextureId[0]);

            VBlurShader.Unbind();
            HBloomFbo.Unbind();

            Dst.Bind();
            MainFBO.DefaultShader.Bind();
            Renderer.Clear(ClearBufferMask.ColorBufferBit);
            MainFBO.DrawQuad(HBloomFbo.TextureId[0]);
            MainFBO.DefaultShader.Unbind();
            Dst.Unbind();
        }

        public override void Dispose()
        {
            HBloomFbo.Dispose();
            VBloomFbo.Dispose();
        }
    }
}
