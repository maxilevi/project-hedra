/*
 * Author: Zaphyk
 * Date: 03/04/2016
 * Time: 01:02 p.m.
 *
 */

using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Hedra.Engine.Rendering.Effects
{
    /// <summary>
    ///     ONLY WORKS WITH SSAO
    /// </summary>
    public class DeferedRenderer
    {
        public const int SampleCount = 64;
        public int AOSampler;
        public int PresentUniform;
        public int ColorSampler;
        public int DepthSampler;
        public FBO FirstPass;
        public Shader FirstPassShader;
        private readonly Shader _generalKernel;
        public Shader PerspectivePassShader { get; }
        public bool UsePerspectiveKernel { get; set; } = true;
        public int Intensity;
        public int NormalSampler;
        public int PositionSampler;
        public int ProjectionUniform;
        public int RandomSampler;
        public FBO DepthPass;
        public Shader DepthPassShader;
        public int DepthSourceSampler;
        public int KernelDepthSampler;
        public uint RandomTex;
        public float[] Samples;
        private static readonly int SampleStride = int.TryParse(Environment.GetEnvironmentVariable("HEDRA_EXP_SSAO_STRIDE"), out var stride) ? stride : 1;
        public int SamplesUniform;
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
            // each resize/fullscreen toggle and recompiling four programs caused a hitch.
            Programs.EnsureBuilt();
            FirstPassShader = Programs.General;
            _generalKernel = FirstPassShader;
            PerspectivePassShader = Programs.Perspective;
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
            // 64-sample kernel runs at half resolution (a quarter of the pixels).
            SecondPass = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 2), System.Math.Max(1, GameSettings.RenderHeight / 2),
                FramebufferAttachment.ColorAttachment0, PixelInternalFormat.Rg16f);
            // Only the view-space depth (red) is read; source alpha still drives blending.
            DepthPass = new FBO(GameSettings.RenderWidth, GameSettings.RenderHeight, FramebufferAttachment.ColorAttachment0, PixelInternalFormat.R32f);
            FirstPass.AttachSharedColor(DepthPass.TextureId[0], 2);
            WaterPass = new FBO(System.Math.Max(1, GameSettings.RenderWidth / 4), System.Math.Max(1, GameSettings.RenderHeight / 4), Depth: false);

            #region SETUP UNIFORMS & TEXTURES

            SamplesUniform = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "samples");
            PositionSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Position1");
            NormalSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Normal2");
            RandomSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Random3");
            DepthSourceSampler = Renderer.GetUniformLocation(DepthPassShader.ShaderId, "Position");
            KernelDepthSampler = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "SampleDepth");
            ProjectionUniform = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Projection");
            ColorSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "ColorInput");
            AOSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "SSAOInput");
            DepthSampler = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "DepthInput");
            PresentUniform = Renderer.GetUniformLocation(SecondPassShader.ShaderId, "PresentDirect");
            Intensity = Renderer.GetUniformLocation(FirstPassShader.ShaderId, "Intensity");

            var gen = new Random();
            using var bmp = new Image<Rgba32>(4, 4);
            for (var x = 0; x < 4; x++)
            for (var y = 0; y < 4; y++)
            {
                // The shader decodes xy with *2-1, so store the [0,1] encoding directly.
                // Casting a negative float to byte is unspecified (wraps on x64,
                // saturates to 0 on ARM64) and biased the kernel rotation.
                var col = Color.FromRgba((byte)(gen.NextFloat() * 255), (byte)(gen.NextFloat() * 255), 0, 255);
                bmp[x, y] = col;
            }

            RandomTex = Renderer.GenTexture();

            Renderer.BindTexture(TextureTarget.Texture2D, RandomTex);

            if (!bmp.TryGetSinglePixelSpan(out var span))
                throw new ArgumentException("Image not continous");

            Renderer.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, bmp.Width, bmp.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, span.AsIntPtr());

            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
                (int)TextureMinFilter.Nearest);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter,
                (int)TextureMagFilter.Nearest);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS,
                (int)TextureWrapMode.Repeat);
            Renderer.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT,
                (int)TextureWrapMode.Repeat);

            var vecSamples = new Vector3[SampleCount];
            for (var i = 0; i < SampleCount; i++)
            {
                vecSamples[i] = new Vector3(Utils.Rng.NextFloat() * 2.0f - 1.0f, Utils.Rng.NextFloat() * 2.0f - 1.0f,
                    Utils.Rng.NextFloat()).Normalized();
                vecSamples[i] *= Utils.Rng.NextFloat();
                var scale = i / (float)SampleCount;
                scale = Mathf.Lerp(0.1f, 1.0f, scale * scale);
                vecSamples[i] *= scale;
            }

            var fsamples = new List<float>();
            for (var i = 0; i < vecSamples.Length; i++)
            {
                fsamples.Add(vecSamples[i].X);
                fsamples.Add(vecSamples[i].Y);
                fsamples.Add(vecSamples[i].Z);
            }

            Samples = fsamples.ToArray();

            #endregion
        }

        private static class Programs
        {
            public static Shader General { get; private set; }
            public static Shader Perspective { get; private set; }
            public static Shader Second { get; private set; }
            public static Shader Depth { get; private set; }

            public static void EnsureBuilt()
            {
                if (General != null) return;
                General = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass1.frag");
                Perspective = Shader.Build(new ShaderData {
                    Name = "SSAO.vert", Path = "Shaders/SSAO.vert", Source = AssetManager.ReadShader("Shaders/SSAO.vert")
                }, null, new ShaderData {
                    Name = "SSAO-Pass1-perspective.frag", Path = "Shaders/SSAO-Pass1.frag",
                    Source = PerspectiveSource(), SourceFinder = PerspectiveSource
                });
                Second = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass3.frag");
                Depth = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Depth.frag");
            }
        }

        private static string PerspectiveSource()
        {
            var source = AssetManager.ReadShader("Shaders/SSAO-Pass1.frag");
            return source.Insert(source.IndexOf('\n') + 1, "#define SSAO_PERSPECTIVE\n");
        }

        internal Shader BindKernel(ref Matrix4x4 Projection)
        {
            // The specialized shader omits only terms that are zero for this layout.
            // Keep caller-supplied kernels and asymmetric/orthographic cameras on the general path.
            var perspective = UsePerspectiveKernel && ReferenceEquals(FirstPassShader, _generalKernel) &&
                Projection.M21 == 0 && Projection.M31 == 0 && Projection.M41 == 0 &&
                Projection.M12 == 0 && Projection.M32 == 0 && Projection.M42 == 0 &&
                Projection.M14 == 0 && Projection.M24 == 0 && Projection.M34 == -1 && Projection.M44 == 0 &&
                float.IsFinite(Projection.M11) && float.IsFinite(Projection.M22) &&
                float.IsFinite(Projection.M33) && float.IsFinite(Projection.M43);
            var shader = perspective ? PerspectivePassShader : FirstPassShader;
            shader.Bind();
            shader.SetUniform("SampleStride", SampleStride);
            if (perspective)
            {
                shader.SetUniform("Normal2", 1);
                shader.SetUniform("Random3", 2); shader.SetUniform("SampleDepth", 3);
                shader.SetUniform("Projection", Projection);
            }
            else
            {
                Renderer.Uniform1(NormalSampler, 1);
                Renderer.Uniform1(RandomSampler, 2); Renderer.Uniform1(KernelDepthSampler, 3);
                Renderer.UniformMatrix4x4(ProjectionUniform, false, ref Projection);
            }
            return shader;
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
            if (RandomTex != 0)
            {
                Renderer.Provider.DeleteTexture(RandomTex);
                RandomTex = 0;
            }
            _disposed = true;
        }
    }
}
