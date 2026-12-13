using System;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Game;
using Silk.NET.OpenGL;
using Shader = Hedra.Engine.Rendering.Core.Shader;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CheckKernelProjectionFallbacks(GL Gl, MainFBO Frame, RedirectingGl Forwarding, uint Screen)
        {
            GameSettings.SSAO = true;
            GameSettings.Bloom = GameSettings.FXAA = GameSettings.EnableReflections = false;
            GameSettings.UnderWaterEffect = GameSettings.DarkEffect = GameSettings.BlurFilter = false;
            var original = Culling.ProjectionMatrix;
            var standard = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, .1f, 1000);
            var cases = new List<(string Name, Matrix4x4 Projection, bool Specialized)> {
                ("perspective", standard, true),
                ("orthographic", Matrix4x4.CreateOrthographic(30, 20, .1f, 1000), false)
            };
            var matrix = standard; matrix.M31 = .125f; cases.Add(("off-axis", matrix, false));
            matrix = standard; matrix.M21 = .1f; cases.Add(("skew", matrix, false));
            matrix = standard; matrix.M41 = .05f; cases.Add(("translated", matrix, false));
            matrix = standard; matrix.M34 = -.5f; cases.Add(("scaled-w", matrix, false));
            matrix = standard; matrix.M14 = .1f; cases.Add(("varying-w", matrix, false));
            void Draw() { FillScene(Gl, Frame); Frame.Draw(); }
            void Check(string Name, bool Specialized)
            {
                Frame.Ssao.UsePerspectiveKernel = false; Draw(); var expected = Read(Gl, Screen);
                Frame.Ssao.UsePerspectiveKernel = true;
                var calls = Forwarding.CaptureCommands(Draw); var actual = Read(Gl, Screen);
                Require(expected.AsSpan().SequenceEqual(actual), "Kernel selection changed the frame: " + Name);
                var selected = Specialized ? Frame.Ssao.PerspectivePassShader.ShaderId : Frame.Ssao.FirstPassShader.ShaderId;
                Require(calls.Exists(c => c.Method.Name == "UseProgram" && Convert.ToInt32(c.Args[0]) == selected), "Wrong kernel selected: " + Name);
                if (!Specialized) Require(!calls.Exists(c => c.Method.Name == "UseProgram" && Convert.ToInt32(c.Args[0]) == Frame.Ssao.PerspectivePassShader.ShaderId), "Unsupported projection selected specialized kernel: " + Name);
                Console.WriteLine($"FRAME_KERNEL_SELECTION case={Name} specialized={Specialized} identical_frames=true");
            }
            try
            {
                foreach (var entry in cases)
                {
                    Culling.ProjectionMatrix = entry.Projection; Check(entry.Name, entry.Specialized);
                }
                using var custom = Shader.Build("Shaders/SSAO.vert", "Shaders/SSAO-Pass1.frag");
                var ssao = Frame.Ssao; var previous = ssao.FirstPassShader;
                var positions = ssao.PositionSampler; var normals = ssao.NormalSampler; var random = ssao.RandomSampler;
                var depth = ssao.KernelDepthSampler; var projection = ssao.ProjectionUniform;
                try
                {
                    Culling.ProjectionMatrix = standard; ssao.FirstPassShader = custom;
                    ssao.PositionSampler = Renderer.GetUniformLocation(custom.ShaderId, "Position1");
                    ssao.NormalSampler = Renderer.GetUniformLocation(custom.ShaderId, "Normal2");
                    ssao.RandomSampler = Renderer.GetUniformLocation(custom.ShaderId, "Random3");
                    ssao.KernelDepthSampler = Renderer.GetUniformLocation(custom.ShaderId, "SampleDepth");
                    ssao.ProjectionUniform = Renderer.GetUniformLocation(custom.ShaderId, "Projection");
                    Check("custom-kernel", false);
                }
                finally
                {
                    ssao.FirstPassShader = previous; ssao.PositionSampler = positions; ssao.NormalSampler = normals;
                    ssao.RandomSampler = random; ssao.KernelDepthSampler = depth; ssao.ProjectionUniform = projection;
                }
            }
            finally { Culling.ProjectionMatrix = original; Frame.Ssao.UsePerspectiveKernel = true; }
            Require(Gl.GetError() == GLEnum.NoError, "Kernel selection GL error");
            Console.WriteLine("FRAME_KERNEL_SELECTION_PASS cases=8");
        }
    }
}
