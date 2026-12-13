using System;
using System.Linq;
using System.Numerics;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Game;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CheckPresentationFallbacks(GL Gl, MainFBO Frame, RedirectingGl Forwarding, uint Screen)
        {
            GameSettings.SSAO = true;
            GameSettings.Bloom = GameSettings.FXAA = GameSettings.EnableReflections = false;
            GameSettings.BlurFilter = GameSettings.DarkEffect = GameSettings.UnderWaterEffect = false;
            void Defaults()
            {
                MainFBO.DefaultShader.Bind();
                MainFBO.DefaultShader["Opacity"] = 0f;
                MainFBO.DefaultShader["Grayscale"] = 0;
                MainFBO.DefaultShader["UseMask"] = 0;
                MainFBO.DefaultShader["Rotation"] = Matrix4x4.Identity;
                MainFBO.DefaultShader.Unbind();
            }
            void Draw()
            {
                Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, 0);
                Renderer.ClearColor(Vector4.Zero); Renderer.Clear(EngineGl.ClearBufferMask.ColorBufferBit);
                FillScene(Gl, Frame); Frame.Draw();
            }
            var cases = 0;
            void Check(string Name, Action Setup, Action Cleanup)
            {
                Defaults(); Setup();
                try
                {
                    Frame.DirectPresentation = false; Draw(); var expected = Read(Gl, Screen);
                    Frame.DirectPresentation = true;
                    var calls = Forwarding.CaptureCommands(Draw); var actual = Read(Gl, Screen);
                    Require(expected.AsSpan().SequenceEqual(actual), "Presentation fallback changed image: " + Name);
                    uint program = 0; var used = false;
                    foreach (var call in calls)
                    {
                        if (call.Method.Name == "UseProgram") program = Convert.ToUInt32(call.Args[0]);
                        if (program == Frame.Ssao.SecondPassShader.ShaderId && call.Method.Name == "Uniform1" &&
                            call.Args[0] is int location && location == Frame.Ssao.PresentUniform && call.Args[1] is int value && value == 1) used = true;
                    }
                    Require(!used, "Unsupported presentation state did not fall back: " + Name);
                    cases++; Console.WriteLine("FRAME_PRESENT_FALLBACK case=" + Name + " identical_frames=true");
                }
                finally { Cleanup(); }
            }
            Check("scaled_output", () => GameSettings.DeviceWidth = Width + 7, () => GameSettings.DeviceWidth = Width);
            FBO hdr = null; var final = Frame.FinalFbo;
            Check("hdr_intermediate", () => Frame.FinalFbo = hdr = new FBO(Width, Height, EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.PixelInternalFormat.Rgba32f),
                () => { Frame.FinalFbo = final; hdr?.Dispose(); });
            Check("opacity", () => { MainFBO.DefaultShader.Bind(); MainFBO.DefaultShader["Opacity"] = .5f; MainFBO.DefaultShader.Unbind(); }, Defaults);
            Check("grayscale", () => { MainFBO.DefaultShader.Bind(); MainFBO.DefaultShader["Grayscale"] = 1; MainFBO.DefaultShader.Unbind(); }, Defaults);
            Check("mask", () => { MainFBO.DefaultShader.Bind(); MainFBO.DefaultShader["UseMask"] = 1; MainFBO.DefaultShader.Unbind(); }, Defaults);
            Check("rotation", () => { MainFBO.DefaultShader.Bind(); MainFBO.DefaultShader["Rotation"] = Matrix4x4.CreateRotationZ(.31f); MainFBO.DefaultShader.Unbind(); }, Defaults);
            Check("viewport", () => final.ViewportSize = new Vector2(Width / 2, Height / 2), () => final.ViewportSize = new Vector2(Width, Height));
            Defaults(); Frame.DirectPresentation = true;
            Require(Gl.GetError() == GLEnum.NoError, "Presentation fallback GL error");
            Console.WriteLine("FRAME_PRESENT_FALLBACK_PASS cases=" + cases);
        }
    }
}
