/*
 * Author: Zaphyk
 * Date: 22/02/2016
 * Time: 12:43 a.m.
 *
 */

using System.Numerics;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Rendering;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     Do Nothing.
    /// </summary>
    public class MainFBO
    {
        public FBO AdditiveFbo;
        public BloomFilter Bloom;
        public BlurFilter Blur;
        public FBO Default;
        public DistortionFilter Distortion;
        public FBO FinalFbo;
        public DeferedRenderer Ssao;
        public SSRFilter SSR;
        public FBO SSRFBO;
        public UnderWaterFilter UnderWater;
        public FBO WaterFbo;
        private bool _disposed;

        static MainFBO()
        {
            DefaultShader = Shader.Build("Shaders/GUI.vert", "Shaders/GUI.frag");
            FXAAShader = Shader.Build("Shaders/GUI.vert", "Shaders/FXAA.frag");
            SSRCompositeShader = Shader.Build("Shaders/GUI.vert", "Shaders/SSRComposite.frag");
        }

        public MainFBO()
        {
            Ssao = new DeferedRenderer();
            Default = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, false, 0, FramebufferAttachment.ColorAttachment0,
                PixelInternalFormat.Rgba32f);
            FinalFbo = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, Depth: false);
            AdditiveFbo = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, Depth: false);
            SSRFBO = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, Depth: false);
            WaterFbo = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, Depth: false);

            Bloom = new BloomFilter();
            UnderWater = new UnderWaterFilter();
            Distortion = new DistortionFilter();
            Blur = new BlurFilter();
            SSR = new SSRFilter();
        }

        public static Shader DefaultShader { get; }
        public static Shader FXAAShader { get; }
        private static Shader SSRCompositeShader { get; }
        public bool Enabled { get; set; }
        public bool DirectPresentation { get; set; } = true;

        public static MainFBO DefaultBuffer => DrawManager.MainBuffer;

        private static bool DefaultUniformZero(string Key)
        {
            return !DefaultShader.TryGetCachedUniform(Key, out var value) || value == null ||
                value is int i && i == 0 || value is float f && f == 0 || value is bool b && !b;
        }

        private static bool DefaultCopyState()
        {
            return DefaultUniformZero("Opacity") && DefaultUniformZero("Grayscale") && DefaultUniformZero("UseMask") &&
                (!DefaultShader.TryGetCachedUniform("Rotation", out var rotation) || rotation == null ||
                    rotation is Matrix4x4 matrix && matrix == Matrix4x4.Identity);
        }

        public void Draw()
        {
            FrameGpuProfiler.Mark("post-copy");
            var present = DirectPresentation && GameSettings.SSAO && !GameSettings.Bloom && !GameSettings.FXAA &&
                !GameSettings.UseSSR && !GameSettings.UnderWaterEffect && !GameSettings.DarkEffect && !GameSettings.BlurFilter &&
                GameSettings.RenderWidth == GameSettings.DeviceWidth && GameSettings.RenderHeight == GameSettings.DeviceHeight &&
                FinalFbo.Formats[0] == PixelInternalFormat.Rgba8 &&
                FinalFbo.Size.Width == GameSettings.RenderWidth && FinalFbo.Size.Height == GameSettings.RenderHeight &&
                FinalFbo.ViewportSize == new Vector2(GameSettings.RenderWidth, GameSettings.RenderHeight) &&
                Ssao.FirstPass.Size == FinalFbo.Size && DefaultCopyState();
            #region Normal

            //Just paste the contents without any effect
            if (!GameSettings.SSAO)
            {
                FinalFbo.Bind();
                DefaultShader.Bind();
                DrawQuad(Default.TextureId[0]);
                DefaultShader.Unbind();
                FinalFbo.Unbind();

                if (GameSettings.BlurFilter && Enabled)
                {
                    Default.Bind();
                    DrawQuad(FinalFbo.TextureId[0]);
                    Default.Unbind();
                }
            }

            #endregion

            #region SSAO

            if (GameSettings.SSAO)
            {
                var DrawFBO = GameSettings.UnderWaterEffect || GameSettings.BlurFilter || GameSettings.DarkEffect
                    ? Default
                    : FinalFbo;

                if (!Ssao.UseDirectDepth)
                {
                    Ssao.DepthPass.Bind();
                    Ssao.DepthPassShader.Bind();
                    Renderer.Disable(EnableCap.Blend);
                    Renderer.ActiveTexture(TextureUnit.Texture0);
                    Renderer.BindTexture(TextureTarget.Texture2D, Ssao.FirstPass.TextureId[1]);
                    Renderer.Uniform1(Ssao.DepthSourceSampler, 0);
                    DrawManager.UIRenderer.DrawQuad();
                    Ssao.DepthPassShader.Unbind();
                }

                FrameGpuProfiler.Mark("ssao-kernel");
                Ssao.SecondPass.Bind();

                var kernel = Ssao.BindKernel(ref Culling.ProjectionMatrix);

                // Both SSAO shaders write alpha one and replace their targets.
                Renderer.Disable(EnableCap.Blend);

                Renderer.ActiveTexture(TextureUnit.Texture1);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.FirstPass.TextureId[2]);

                Renderer.ActiveTexture(TextureUnit.Texture2);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.RandomTex);

                Renderer.ActiveTexture(TextureUnit.Texture3);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.DepthPass.TextureId[0]);

                DrawManager.UIRenderer.DrawQuad();

                kernel.Unbind();

                FrameGpuProfiler.Mark("ssao-composition");
                if (present) { DrawFBO.Unbind(); DrawManager.ClearScreenIfPending(); Culling.SetViewport(GameSettings.DeviceWidth, GameSettings.DeviceHeight); Renderer.Disable(EnableCap.DepthTest); }
                else DrawFBO.Bind();
                Ssao.SecondPassShader.Bind();
                Renderer.Uniform1(Ssao.PresentUniform, present ? 1 : 0);

                // Bound first so the active unit stays where the following code expects it.
                Renderer.ActiveTexture(TextureUnit.Texture2);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.DepthPass.TextureId[0]);

                //Firstpass output
                Renderer.ActiveTexture(TextureUnit.Texture0);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.SecondPass.TextureId[0]);
                
                Renderer.ActiveTexture(TextureUnit.Texture1);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.FirstPass.TextureId[0]);

                Renderer.Uniform1(Ssao.AOSampler, 0);
                Renderer.Uniform1(Ssao.ColorSampler, 1);
                Renderer.Uniform1(Ssao.DepthSampler, 2);
                
                DrawManager.UIRenderer.DrawQuad();
                
                Renderer.Uniform1(Ssao.PresentUniform, 0);
                Ssao.SecondPassShader.Unbind();
                if (present) Renderer.Enable(EnableCap.DepthTest);
                DrawFBO.Unbind();

                /*Ssao.ThirdPass.Unbind();
                DrawFBO.Bind();
                Ssao.ThirdPassShader.Bind();

                //Firstpass output
                Renderer.ActiveTexture(TextureUnit.Texture0);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.ThirdPass.TextureId[0]);
                //Color texture
                Renderer.ActiveTexture(TextureUnit.Texture1);
                Renderer.BindTexture(TextureTarget.Texture2D, Ssao.FirstPass.TextureId[0]);

                Renderer.Uniform1(Ssao.AOSampler, 0);
                Renderer.Uniform1(Ssao.ColorSampler, 1);

                DrawManager.UIRenderer.DrawQuad();

                Ssao.ThirdPassShader.Unbind();
                DrawFBO.Unbind(); //Unbind is the same*/

                Renderer.Enable(EnableCap.CullFace);
                Renderer.Disable(EnableCap.Blend);
            }

            #endregion

            #region Bloom

            var deferBloom = GameSettings.SSAO &&
                             (GameSettings.UnderWaterEffect || GameSettings.DarkEffect || GameSettings.BlurFilter);
            if (GameSettings.Bloom && !deferBloom)
            {
                FrameGpuProfiler.Mark("bloom");
                if (GameSettings.BlurFilter && !GameSettings.SSAO)
                {
                    // The old menu path fed bloom a cleared image.
                    AdditiveFbo.Bind();
                    Renderer.ClearColor(Colors.Transparent);
                    Renderer.Clear(ClearBufferMask.ColorBufferBit);
                    AdditiveFbo.Unbind();
                }
                else Bloom.Pass(FinalFbo, AdditiveFbo);
            }

            #endregion

            #region UnderWater

            if (GameSettings.UnderWaterEffect)
            {
                FrameGpuProfiler.Mark("underwater");
                var underChunk = World.GetChunkAt(LocalPlayer.Instance.View.CameraEyePosition);
                UnderWater.Multiplier =
                    underChunk?.Biome?.Colors.WaterColor * .7f + Vector4.One * .3f ?? Colors.DeepSkyBlue;
                UnderWater.FlipVertically = !GameSettings.SSAO;
                UnderWater.ClearAlpha = GameSettings.SSAO;
                UnderWater.CopyClampPasses = GameSettings.SSAO ? 2 : 0;
                UnderWater.Pass(Default, FinalFbo);
            }

            #endregion

            #region Distortion

            if (GameSettings.DistortEffect)
            {
                //    Distortion.Pass(Default, FinalFBO);
            }

            #endregion

            #region Dark

            if (GameSettings.DarkEffect)
            {
                FrameGpuProfiler.Mark("dark-effect");
                UnderWater.Multiplier = new Vector4(.4f, .4f, .4f, 1);
                UnderWater.FlipVertically = !GameSettings.SSAO;
                UnderWater.ClearAlpha = GameSettings.SSAO;
                UnderWater.CopyClampPasses = GameSettings.SSAO ? 2 : 0;
                UnderWater.Pass(Default, FinalFbo);
            }

            #endregion

            #region Blur

            if (GameSettings.BlurFilter)
            {
                FrameGpuProfiler.Mark("blur");
                Blur.FlipVertically = !GameSettings.SSAO;
                if (GameSettings.SSAO) Blur.Pass(Default, FinalFbo);
                else if (Enabled) Blur.PassMutable(Default, FinalFbo);
                else Blur.PassFromCopy(FinalFbo, FinalFbo, Default.Formats[0]);
            }

            #endregion

            // Effect shaders handle orientation directly; bloom must consume
            // this frame's completed effect rather than the previous final FBO.
            if (GameSettings.Bloom && deferBloom) Bloom.Pass(FinalFbo, AdditiveFbo);

            // Rebinding the G-buffer loads and stores every attachment; skip it without water.
            WorldRenderer.ResetWaterCommands();
            if (GameSettings.UseSSR && WorldRenderer.HasWaterToDraw(World.DrawingChunks))
            {
                FrameGpuProfiler.Mark("water-geometry");
                Ssao.FirstPass.Bind(false);
                World.Draw(WorldRenderType.Water);
                Ssao.FirstPass.Unbind();
            }

            // Only water marks pixels as reflective; without water the reflections are all zero.
            if (GameSettings.UseSSR && WorldRenderer.WaterCommandsDrawn != 0)
            {
                FrameGpuProfiler.Mark("reflections");
                SSR.Pass(WaterFbo, SSRFBO);
                FrameGpuProfiler.Mark("reflection-composition");
                // Add the reflections onto the final image in place instead of
                // composing into Default and copying back.
                FinalFbo.Bind(false);
                Renderer.Disable(EnableCap.DepthTest);
                Renderer.Enable(EnableCap.Blend);
                Renderer.BlendFunc(BlendingFactor.One, BlendingFactor.One);
                SSRCompositeShader.Bind();
                Renderer.ActiveTexture(TextureUnit.Texture0);
                Renderer.BindTexture(TextureTarget.Texture2D, SSRFBO.TextureId[0]);
                SSRCompositeShader["Reflections"] = 0;
                SSRCompositeShader["Scale"] = Vector2.One;
                SSRCompositeShader["Position"] = Vector2.Zero;
                DrawManager.UIRenderer.DrawQuad();
                SSRCompositeShader.Unbind();
                Renderer.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                Renderer.Disable(EnableCap.Blend);
                Renderer.Enable(EnableCap.DepthTest);
                FinalFbo.Unbind();
            }

            if (GameSettings.DepthEffect)
            {
            }

            FrameGpuProfiler.Mark("final-copy-fxaa");
            if (Renderer.FBOBound == 0) DrawManager.ClearScreenIfPending();
            Culling.SetViewport(GameSettings.DeviceWidth, GameSettings.DeviceHeight);
            if (!present && GameSettings.FXAA)
                DrawFXAAQuad(FinalFbo.TextureId[0], GameSettings.Bloom ? AdditiveFbo.TextureId[0] : 0);
            else if (!present)
                DrawQuad(FinalFbo.TextureId[0], GameSettings.Bloom ? AdditiveFbo.TextureId[0] : 0);
            //DrawQuad(Ssao.ThirdPass.TextureId[0], 0);

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
            if (GameSettings.SSAO)
            {
                Renderer.ActiveTexture(TextureUnit.Texture3);
                Renderer.BindTexture(TextureTarget.Texture2D, 0);
            }
            Renderer.ActiveTexture(TextureUnit.Texture2);
            Renderer.BindTexture(TextureTarget.Texture2D, 0);
        }

        private static void DrawFXAAQuad(uint Texture, uint AdditiveTexture)
        {
            Renderer.Disable(EnableCap.DepthTest);
            Renderer.Disable(EnableCap.Blend);

            FXAAShader.Bind();

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, Texture);
            FXAAShader["Texture"] = 0;

            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, AdditiveTexture);
            FXAAShader["Additive"] = 1;

            FXAAShader["Scale"] = Vector2.One;
            FXAAShader["Position"] = Vector2.Zero;
            FXAAShader["Resolution"] = new Vector2(1.0f / GameSettings.RenderWidth, 1.0f / GameSettings.RenderHeight);

            DrawManager.UIRenderer.DrawQuad();

            Renderer.Enable(EnableCap.DepthTest);
            FXAAShader.Unbind();
        }

        public static void DrawQuad(uint TexID, uint Additive = 0, bool Flipped = false)
        {
            Renderer.Disable(EnableCap.DepthTest);
            Renderer.Disable(EnableCap.Blend);

            DefaultShader.Bind();

            Renderer.ActiveTexture(TextureUnit.Texture0);
            Renderer.BindTexture(TextureTarget.Texture2D, TexID);
            DefaultShader["Texture"] = 0;

            Renderer.ActiveTexture(TextureUnit.Texture1);
            Renderer.BindTexture(TextureTarget.Texture2D, Additive);
            DefaultShader["Background"] = 1;

            DefaultShader["Scale"] = Vector2.One;
            DefaultShader["Position"] = Vector2.Zero;
            DefaultShader["Flipped"] = Flipped ? 1 : 0;

            DrawManager.UIRenderer.DrawQuad();

            Renderer.Enable(EnableCap.DepthTest);
            DefaultShader.Unbind();
        }

        public void Clear()
        {
        }

        public void CaptureData()
        {
            if (!GameSettings.SSAO)
                Default.Bind();
            else
                Ssao.FirstPass.Bind();
        }

        public void UnCaptureData()
        {
            if (!GameSettings.SSAO)
                Default.Unbind();
            else
                Ssao.FirstPass.Unbind(); //Unbind ids the same
        }

        public void Dispose()
        {
            if (_disposed) return;
            Default.Dispose();
            AdditiveFbo.Dispose();
            FinalFbo.Dispose();
            SSRFBO.Dispose();
            WaterFbo.Dispose();
            Ssao.Dispose();
            Bloom.Dispose();
            Blur.Dispose();
            UnderWater.Dispose();
            Distortion.Dispose();
            _disposed = true;
        }
    }
}
