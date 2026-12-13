using System;
using System.Numerics;
using System.Reflection;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Game;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CheckWindowResizing(GL Gl, MainFBO Initial, uint ScreenFbo)
        {
            typeof(DrawManager).GetProperty(nameof(DrawManager.MainBuffer)).SetValue(null, Initial);
            var previousDesign = new Vector2(GameSettings.Width, GameSettings.Height);
            GameSettings.Width = 1024; GameSettings.Height = 768;
            try
            {
                foreach (var size in new[] { (800, 600), (1280, 720), (600, 900), (1600, 1200), (3, 2), (800, 600) })
                {
                    var old = DrawManager.MainBuffer;
                    var oldFbo = old.Default.Id;
                    old.Enabled = false;
                    GameSettings.SurfaceWidth = size.Item1 / 2f; GameSettings.SurfaceHeight = size.Item2 / 2f;
                    GameSettings.DeviceWidth = size.Item1; GameSettings.DeviceHeight = size.Item2;
                    DrawManager.Resize();
                    var frame = DrawManager.MainBuffer;
                    Require(!frame.Enabled, "Resize changed paused state");
                    Require(!Gl.IsFramebuffer(oldFbo), "Resize leaked the previous framebuffer");
                    Require(frame.Default.Size.Width == GameSettings.RenderWidth &&
                        frame.Default.Size.Height == GameSettings.RenderHeight, "Scene surface has stale dimensions");
                    foreach (var fbo in new[] { frame.Default, frame.FinalFbo, frame.AdditiveFbo, frame.SSRFBO,
                        frame.WaterFbo, frame.Ssao.FirstPass, frame.Ssao.SecondPass, frame.Ssao.DepthPass,
                        frame.Ssao.WaterPass, frame.Bloom.HBloomFbo, frame.Bloom.VBloomFbo })
                    {
                        fbo.Bind();
                        Require(Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete,
                            "Incomplete resized framebuffer");
                        Require(fbo.Size.Width > 0 && fbo.Size.Height > 0, "Zero-sized effect surface");
                        fbo.Unbind();
                    }
                    Culling.BuildFrustum(Matrix4x4.Identity);
                    Require(Math.Abs(Culling.ProjectionMatrix.M22 / Culling.ProjectionMatrix.M11 -
                        GameSettings.RenderWidth / (float)GameSettings.RenderHeight) < .0001f, "Stale camera aspect");
                    GameSettings.SSAO = GameSettings.Bloom = GameSettings.FXAA = false;
                    GameSettings.DarkEffect = GameSettings.UnderWaterEffect = GameSettings.BlurFilter = false;
                    frame.Default.Bind();
                    Gl.ClearColor(.2f, .4f, .6f, 1);
                    Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                    frame.Default.Unbind();
                    frame.Draw();
                    Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, ScreenFbo);
                    var pixel = new float[4];
                    fixed (float* p = pixel) Gl.ReadPixels(0, 0, 1, 1, PixelFormat.Rgba, PixelType.Float, p);
                    Require(Math.Abs(pixel[0] - .2f) < .01f && Math.Abs(pixel[2] - .6f) < .01f,
                        "Resized scene failed to present");
                    Require(Gl.GetError() == GLEnum.NoError, "OpenGL error after resize");
                    DrawManager.Resize();
                    Require(ReferenceEquals(frame, DrawManager.MainBuffer), "Unchanged dimensions reallocated buffers");
                    Console.WriteLine($"WINDOW_RESIZE pixels={size} render={GameSettings.RenderWidth}x{GameSettings.RenderHeight} complete=true presented=true");
                }
            }
            finally
            {
                DrawManager.MainBuffer.Dispose();
                GameSettings.Width = (int)previousDesign.X; GameSettings.Height = (int)previousDesign.Y;
            }
        }
    }
}
