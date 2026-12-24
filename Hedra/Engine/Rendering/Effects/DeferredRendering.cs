/*
 * Author: Zaphyk
 * Date: 03/04/2016
 * Time: 01:02 p.m.
 *
 */

using System;
using System.Numerics;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Engine.Windowing;
using Hedra.Game;
using SixLabors.ImageSharp;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     ONLY WORKS WITH SSAO
    /// </summary>
    public class DeferedRenderer
    {
        public int AOSampler;
        public int PresentUniform;
        public int ColorSampler;
        public int DepthSampler;
        public FBO FirstPass;
        public Shader FirstPassShader;
        public int NormalSampler;
        public int ProjectionUniform;
        public FBO DepthPass;
        public Shader DepthPassShader;
        public int DepthSourceSampler;
        public int KernelDepthSampler;
        public FBO SecondPass;
        public Shader SecondPassShader;
        public FBO ThirdPass;
        public Shader ThirdPassShader;
        public FBO WaterPass;
        private bool _directDepth = true;
        private bool _disposed;

        public bool UseDirectDepth
        {
            get => _directDepth;
            set { _directDepth = value; FirstPass.EnableSharedColor(value); }
        }

        public DeferedRenderer()
        {
            // Programs are shared by every instance: a new DeferedRenderer is created on
            // each resize/fullscreen toggle and recompiling the programs caused a hitch.
            Programs.EnsureBuilt();
            FirstPassShader = Programs.General;
            SecondPassShader = Programs.Second;
            DepthPassShader = Programs.Depth;
            //ThirdPassShader = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass3.frag");

            var attachments = new FramebufferAttachment[3];
            attachments[0] = FramebufferAttachment.ColorAttachment0;
            attachments[1] = FramebufferAttachment.ColorAttachment1;
            attachments[2] = FramebufferAttachment.ColorAttachment2;

            var formats = new PixelInternalFormat[3];
            // Colour and normals fit half floats. View-space position is rebuilt from the depth
            // target (DepthPass) wherever it is needed, so attachment 1 is only a minimal
            // placeholder that keeps the shaders' output locations unchanged.
            formats[0] = PixelInternalFormat.Rgba16f;
            formats[1] = PixelInternalFormat.R8;
            formats[2] = PixelInternalFormat.Rgba16f;

            FirstPass = new FBO(new Size(GameSettings.RenderWidth, GameSettings.RenderHeight), attachments, formats, false, false,
                0, true);
            //ThirdPass = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, FramebufferAttachment.ColorAttachment0, PixelInternalFormat.Rgb32f);
            // Occlusion is low frequency and the composition pass blurs it, so the
            // kernel runs at half resolution (a quarter of the pixels).
            SecondPass = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 2), System.Math.Max(1, GameSettings.RenderHeight / 2),
                FramebufferAttachment.ColorAttachment0, PixelInternalFormat.Rg16f);
            // Only the view-space depth (red) is read; source alpha still drives blending.
            DepthPass = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, FramebufferAttachment.ColorAttachment0, PixelInternalFormat.R32f);
            FirstPass.AttachSharedColor(DepthPass.TextureId[0], 2);
            WaterPass = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 4), System.Math.Max(1, GameSettings.RenderHeight / 4), Depth: false);

            #region SETUP UNIFORMS

            NormalSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Normal2");
            DepthSourceSampler = Renderer.GetUniformLocation(DepthPassShader.ShaderId, "Position");
            KernelDepthSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "SampleDepth");
            ProjectionUniform = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Projection");
            ColorSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "ColorInput");
            AOSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "SSAOInput");
            DepthSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "DepthInput");
            PresentUniform = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "PresentDirect");

            #endregion
        }

        private static class Programs
        {
            public static Shader General { get; private set; }
            public static Shader Second { get; private set; }
            public static Shader Depth { get; private set; }

            public static void EnsureBuilt()
            {
                if (General != null) return;
                General = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass1.frag");
                Second = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass3.frag");
                Depth = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Depth.frag");
            }
        }

        internal Shader BindKernel(ref Matrix4x4 Projection)
        {
            FirstPassShader.Bind();
            Renderer.Uniform1(NormalSampler, 1);
            Renderer.Uniform1(KernelDepthSampler, 3);
            Renderer.UniformMatrix4x4(ProjectionUniform, false, ref Projection);
            return FirstPassShader;
        }

        public void Dispose()
        {
            if (_disposed) return;
            FirstPass.Dispose();
            //ThirdPass.Dispose();
            SecondPass.Dispose();
            DepthPass.Dispose();
            WaterPass.Dispose();
            // Shaders belong to the shared Programs cache and outlive this instance.
            _disposed = true;
        }
    }
}
