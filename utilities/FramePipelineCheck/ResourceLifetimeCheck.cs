using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CheckFrameResources(GL Gl, MainFBO Initial, string Validation)
        {
            var expectedLeak = Environment.GetEnvironmentVariable("HEDRA_EXPECT_FRAME_RESOURCE_LEAK") == "1";
            var reports = new List<object>(); var allTextures = new HashSet<uint>();
            var allFrames = new HashSet<uint>(); var allPrograms = new HashSet<uint>();
            var shaderRegistry = (System.Collections.ICollection)typeof(ShaderManager).GetField("_shaders", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var staticPrograms = -1;
            long totalBytes = 0;
            int Bytes(Hedra.Engine.Windowing.PixelInternalFormat Format) => Format switch {
                Hedra.Engine.Windowing.PixelInternalFormat.Rgba32f => 16,
                Hedra.Engine.Windowing.PixelInternalFormat.Rgb32f => 12,
                Hedra.Engine.Windowing.PixelInternalFormat.Rgba16f => 8,
                Hedra.Engine.Windowing.PixelInternalFormat.Rg32f => 8,
                Hedra.Engine.Windowing.PixelInternalFormat.DepthComponent16 => 2,
                _ => 4
            };
            GameSettings.SSAO = GameSettings.BlurFilter = true;
            GameSettings.Bloom = GameSettings.FXAA = GameSettings.EnableReflections = false;
            for (var cycle = 0; cycle < 4; cycle++)
            {
                var frame = cycle == 0 ? Initial : new MainFBO { Enabled = true };
                // Exercise both blur scratch paths before measuring ownership.
                FillScene(Gl, frame); frame.Draw();
                GameSettings.SSAO = false; frame.Enabled = false; FillScene(Gl, frame); frame.Draw();
                GameSettings.SSAO = true;
                if (staticPrograms < 0) staticPrograms = shaderRegistry.Count - 4;
                var framebuffers = new HashSet<FBO>();
                foreach (var component in new object[] { frame, frame.Ssao, frame.Bloom, frame.Blur })
                foreach (var field in component.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    if (field.GetValue(component) is FBO fbo) framebuffers.Add(fbo);
                var textures = new Dictionary<uint, long>(); var ids = new List<uint>();
                foreach (var fbo in framebuffers)
                {
                    ids.Add(fbo.Id); allFrames.Add(fbo.Id);
                    for (var i = 0; i < fbo.TextureId.Length; i++)
                        textures.Add(fbo.TextureId[i], (long)fbo.Size.Width * fbo.Size.Height * Bytes(fbo.Formats[i]));
                    if (fbo.DepthId != 0) textures.Add(fbo.DepthId, (long)fbo.Size.Width * fbo.Size.Height * 4);
                }
                var random = frame.Ssao.RandomTex;
                textures.Add(random, 4 * 4 * 4);
                var programs = new[] { frame.Ssao.FirstPassShader.ShaderId, frame.Ssao.SecondPassShader.ShaderId, frame.Ssao.DepthPassShader.ShaderId, frame.Ssao.PerspectivePassShader.ShaderId };
                foreach (var id in programs) allPrograms.Add((uint)id);
                foreach (var id in textures.Keys) allTextures.Add(id);
                var bytes = textures.Values.Sum(); totalBytes += bytes;
                Renderer.BindShader(0); Renderer.BindFramebuffer(Hedra.Engine.Windowing.FramebufferTarget.Framebuffer, 0);
                frame.Dispose(); if (!expectedLeak) frame.Dispose(); Gl.Finish();
                var textureAlive = textures.Keys.Count(Gl.IsTexture);
                var framebufferAlive = ids.Count(Gl.IsFramebuffer);
                var programAlive = programs.Count(id => Gl.IsProgram((uint)id));
                var liveBytes = textures.Where(p => Gl.IsTexture(p.Key)).Sum(p => p.Value);
                if (expectedLeak) Require(textureAlive > 0 && liveBytes > 0, "Reference must reproduce the live-texture leak");
                else Require(textureAlive == 0 && framebufferAlive == 0 && programAlive == 0, "Disposed frame retained native resources");
                if (!expectedLeak) Require(shaderRegistry.Count == staticPrograms, "Instance shader registry retained disposed programs");
                var report = new { cycle, allocatedTextures = textures.Count, allocatedFramebuffers = ids.Count, allocatedPrograms = programs.Length,
                    logicalImageBytes = bytes, liveTexturesAfterDispose = textureAlive, liveFramebuffersAfterDispose = framebufferAlive,
                    liveProgramsAfterDispose = programAlive, logicalLiveImageBytesAfterDispose = liveBytes, shaderRegistryCount = shaderRegistry.Count,
                    managedFramebuffersAlive = FBO.Alive };
                reports.Add(report); Console.WriteLine("FRAME_RESOURCE_CYCLE " + JsonSerializer.Serialize(report));
            }
            Require(Gl.GetError() == GLEnum.NoError, "Resource lifecycle produced a GL error");
            var result = new { width = Width, height = Height, runtime = Environment.Version.ToString(), expectedLeak,
                cycles = reports, cumulativeLogicalImageBytesAllocated = totalBytes,
                liveTexturesAtEnd = allTextures.Count(Gl.IsTexture), liveFramebuffersAtEnd = allFrames.Count(Gl.IsFramebuffer),
                liveProgramsAtEnd = allPrograms.Count(Gl.IsProgram),
                scope = "Windowless allocation/render/disposal of four actual MainFBO pipelines with both blur scratch paths, and duplicate Dispose calls on the fixed path (baseline uses one original disposal). Logical image capacity uses texture dimensions/formats, not measured resident VRAM. Excludes the normal game loop and does not measure gameplay FPS." };
            File.WriteAllText(Path.Combine(Validation, "frame-resource-report.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("FRAME_RESOURCE_PASS " + JsonSerializer.Serialize(result));
            // The baseline intentionally leaks. Clean its native objects before
            // ending the CGL probe; normal production disposal must do this itself.
            foreach (var id in allFrames) if (Gl.IsFramebuffer(id)) Gl.DeleteFramebuffer(id);
            foreach (var id in allTextures) if (Gl.IsTexture(id)) Gl.DeleteTexture(id);
            foreach (var id in allPrograms) if (Gl.IsProgram(id)) Gl.DeleteProgram(id);
        }
    }
}
