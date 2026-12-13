using System;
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
        private static void CompareOpaqueBlend(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Action Draw)
        {
            GameSettings.SSAO = true;
            Frame.Ssao.UsePerspectiveKernel = false;
            GameSettings.Bloom = GameSettings.FXAA = false;
            OffscreenGl direct = null;
            void Choose(bool Variant)
            {
                if (direct != null) direct.ForceAoBlend = !Variant;
            }
            string[] GBufferHashes()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Frame.Ssao.FirstPass.Id);
                var hashes = new string[3];
                var values = new float[Width * Height * 4];
                fixed (float* data = values)
                for (var i = 0; i < 3; i++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + i);
                    Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, data);
                    hashes[i] = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values.AsSpan())));
                }
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Screen);
                return hashes;
            }
            for (var i = 0; i < 8; i++) Draw();
            var expected = Read(Gl, Screen); var expectedHashes = GBufferHashes();
            direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
            direct.Screen = Screen; Renderer.Provider = direct;
            direct.AoKernel = Frame.Ssao.FirstPassShader.ShaderId;
            direct.AoProjection = Frame.Ssao.ProjectionUniform;
            direct.ProbeGl = Gl; direct.ValidateAoState = true;
            foreach (var variant in new[] { false, true })
            {
                Choose(variant); for (var i = 0; i < 8; i++) Draw();
                Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Opaque blending changed the final image");
                Require(expectedHashes.SequenceEqual(GBufferHashes()), "Opaque blending changed a G-buffer attachment");
            }
            direct.ValidateAoState = false;
            var gpu = new[] { new double[21], new double[21] };
            var completed = new[] { new double[21], new double[21] };
            var cpu = new[] { new double[21], new double[21] };
            var query = Gl.GenQuery();
            for (var sample = -8; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 8 + order) % 2;
                Choose(variant == 1); Gl.Finish();
                var start = Stopwatch.GetTimestamp();
                Gl.BeginQuery(QueryTarget.TimeElapsed, query); Draw(); Gl.EndQuery(QueryTarget.TimeElapsed);
                var submitted = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                Gl.Finish(); var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                if (sample >= 0) { gpu[variant][sample] = ns / 1_000_000.0; completed[variant][sample] = elapsed; cpu[variant][sample] = submitted; }
            }
            foreach (var variant in new[] { false, true })
            {
                Choose(variant); Draw();
                Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Timed blend provider changed the image");
                Require(expectedHashes.SequenceEqual(GBufferHashes()), "Timed provider changed a G-buffer attachment");
            }
            Require(Gl.GetError() == GLEnum.NoError, "Opaque blend comparison produced a GL error");
            Require(direct.ForcedAoBlendCalls > 0 && direct.AoBlendCalls > direct.ForcedAoBlendCalls,
                "Comparison must execute both previous blending and current replacement state");
            var ratios = Enumerable.Range(0, 21).Select(i => gpu[0][i] / gpu[1][i]).OrderBy(v => v).ToArray();
            foreach (var values in gpu.Concat(completed).Concat(cpu)) Array.Sort(values);
            var report = new { width = Width, height = Height, runtime = Environment.Version.ToString(), samples = 21,
                previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10], pairedGpuSpeedup = ratios[10],
                previousCompletedMs = completed[0][10], currentCompletedMs = completed[1][10],
                previousCpuMs = cpu[0][10], currentCpuMs = cpu[1][10], identicalImageFloats = true, identicalGBufferHashes = expectedHashes,
                direct.AoBlendCalls, direct.ForcedAoBlendCalls,
                scope = "Full fixed dry terrain/pine render with SSAO. Immediate-prior blending is restored through the direct GL provider for the reference; current disables blending on the alpha-one kernel and composition. No simulation, actors, streaming, shadows, SSR, bloom, FXAA, UI or presentation." };
            Console.WriteLine("WORLD_OPAQUE_BLEND " + JsonSerializer.Serialize(report));
            File.WriteAllText(Path.Combine(Validation, "world-opaque-blend-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Gl.DeleteQuery(query);
            Renderer.Provider = (Hedra.Engine.Rendering.Core.IGLProvider)(object)Forwarding;
        }
    }
}
