using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.Json;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CompareDirectDepth(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Action<bool, bool, bool> Draw, int Actors = 0)
        {
            GameSettings.SSAO = true; GameSettings.Bloom = GameSettings.FXAA = false;
            var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
            direct.Screen = Screen; Renderer.Provider = direct;
            var reports = new List<object>();
            var sharedOwner = Frame.Ssao.DepthPass;
            using var referenceOwner = new FBO(Width, Height, Hedra.Engine.Windowing.FramebufferAttachment.ColorAttachment0,
                Hedra.Engine.Windowing.PixelInternalFormat.R32f);
            void Select(bool Direct)
            {
                Frame.Ssao.DepthPass = Direct ? sharedOwner : referenceOwner;
                Frame.Ssao.UseDirectDepth = Direct;
            }
            float[] ReadChannel(bool Shared)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Shared ? Frame.Ssao.DepthPass.Id : Frame.Ssao.FirstPass.Id);
                Gl.ReadBuffer(Shared ? ReadBufferMode.ColorAttachment0 : ReadBufferMode.ColorAttachment1);
                var rgba = new float[Width * Height * 4];
                fixed (float* p = rgba) Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, p);
                var result = new float[Width * Height]; for (var i = 0; i < result.Length; i++) result[i] = rgba[i * 4 + (Shared ? 0 : 2)];
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment0); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Screen);
                return result;
            }
            string[] GBufferHashes()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Frame.Ssao.FirstPass.Id);
                var hashes = new string[3]; var values = new float[Width * Height * 4];
                fixed (float* p = values)
                for (var i = 0; i < 3; i++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + i);
                    Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, p);
                    hashes[i] = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values.AsSpan())));
                }
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment0); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Screen);
                return hashes;
            }
            foreach (var water in Actors == 0 ? new[] { false, true } : new[] { false })
            {
                // Water reads an attached position texture in the existing path.
                // Compare its postprocessing on one captured production input.
                Select(true);
                if (water) Draw(true, true, false);
                Action render = water ? Frame.Draw : () => Draw(true, false, true);
                Select(false); for (var i = 0; i < 8; i++) render();
                var expected = Read(Gl, Screen); var expectedGBuffer = GBufferHashes();
                Select(true); for (var i = 0; i < 8; i++) render();
                Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Direct depth changed the image");
                Require(expectedGBuffer.SequenceEqual(GBufferHashes()), "Direct depth changed original G-buffer data");
                Require(ReadChannel(false).AsSpan().SequenceEqual(ReadChannel(true)), "Shared depth must equal position Z");
                var gpu = new[] { new double[21], new double[21] }; var completed = new[] { new double[21], new double[21] };
                var query = Gl.GenQuery();
                for (var sample = -8; sample < 21; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 8 + order) % 2; Select(variant == 1);
                    Gl.Finish(); var start = Stopwatch.GetTimestamp();
                    Gl.BeginQuery(QueryTarget.TimeElapsed, query); render(); Gl.EndQuery(QueryTarget.TimeElapsed); Gl.Finish();
                    Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                    if (sample >= 0) { gpu[variant][sample] = ns / 1_000_000.0; completed[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; }
                }
                foreach (var variant in new[] { false, true })
                {
                    Select(variant); render();
                    Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Timed direct depth changed the image");
                }
                Require(Gl.GetError() == GLEnum.NoError, "Direct depth produced a GL error");
                var ratios = Enumerable.Range(0, 21).Select(i => gpu[0][i] / gpu[1][i]).OrderBy(v => v).ToArray();
                foreach (var times in gpu.Concat(completed)) Array.Sort(times);
                var report = new { water, includesSceneDraw = !water, previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10], pairedGpuSpeedup = ratios[10],
                    previousCompletedMs = completed[0][10], currentCompletedMs = completed[1][10], identicalImageFloats = true,
                    identicalDepthFloats = true, originalGBufferHashes = expectedGBuffer, samples = 21 };
                reports.Add(report); Console.WriteLine("WORLD_DIRECT_DEPTH " + JsonSerializer.Serialize(report)); Gl.DeleteQuery(query);
            }
            Select(true); Renderer.Provider = (IGLProvider)(object)Forwarding;
            File.WriteAllText(Path.Combine(Validation, "world-direct-depth-report.json"), JsonSerializer.Serialize(new {
                width = Width, height = Height, runtime = Environment.Version.ToString(), window = false, actors = Actors, reports,
                scope = "Packaged renderer on a fixed terrain/pine scene with SSAO. Direct mode shares an RG32F depth texture as a geometry output and skips extraction. Reference disables that output and executes extraction into the prior R32F format. RG32F retains the original vector blend rounding; it adds one float per pixel versus R32F. Water compares postprocessing on one captured production G-buffer. Optional actor count is reported explicitly and uses frozen walking poses. No entity simulation, streaming, shadows, SSR, bloom, FXAA, UI or presentation; not gameplay FPS."
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
