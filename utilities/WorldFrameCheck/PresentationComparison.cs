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
        private static void ComparePresentation(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Action<bool, bool, bool> Draw, int Actors = 0)
        {
            GameSettings.SSAO = true; GameSettings.Bloom = GameSettings.FXAA = false;
            var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
            direct.Screen = Screen; Renderer.Provider = direct;
            var reports = new List<object>();
            void Select(bool Direct) => Frame.DirectPresentation = Direct;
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
                var actual = Read(Gl, Screen);
                var maxError = expected.Zip(actual, (a, b) => Math.Abs(a-b)).Max();
                var changed = expected.Zip(actual, (a,b) => a != b ? 1 : 0).Sum();
                double squared = 0, absolute = 0; var significant = 0;
                for (var i = 0; i < actual.Length; i++)
                {
                    Require(float.IsFinite(expected[i]) && float.IsFinite(actual[i]), "Nonfinite presentation output");
                    if (i % 4 == 3) Require(expected[i] == actual[i], "Presentation changed output alpha");
                    var error = Math.Abs(expected[i]-actual[i]); squared += error*error; absolute += error;
                    if (error > .000001f) significant++;
                }
                var rms = Math.Sqrt(squared / actual.Length); var mean = absolute / actual.Length;
                Console.WriteLine($"PRESENTATION_IMAGE maximum={maxError:R} changed={changed} significant={significant} rms={rms:R} mean={mean:R}");
                Require(maxError <= 1f/255+.000001f && rms <= 1.0/4096 && mean <= .00001, "Presentation exceeds existing frame quality bounds");
                SaveImage(expected, Path.Combine(Validation, $"present-reference-water-{water}.png"));
                SaveImage(actual, Path.Combine(Validation, $"present-current-water-{water}.png"));
                Require(expectedGBuffer.SequenceEqual(GBufferHashes()), "Direct presentation changed original G-buffer data");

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
                    var image = Read(Gl, Screen); var error = expected.Zip(image, (a,b) => Math.Abs(a-b)).Max();
                    double timedSquared = 0, timedAbsolute = 0;
                    for (var i = 0; i < image.Length; i++)
                    {
                        Require(float.IsFinite(image[i]), "Nonfinite timed presentation output");
                        if (i % 4 == 3) Require(expected[i] == image[i], "Timed presentation changed output alpha");
                        var delta = Math.Abs(expected[i] - image[i]);
                        timedSquared += delta * delta; timedAbsolute += delta;
                    }
                    Require(error <= 1f/255+.000001f && Math.Sqrt(timedSquared / image.Length) <= 1.0/4096 &&
                        timedAbsolute / image.Length <= .00001, "Timed presentation exceeds frame quality bounds");
                }
                Require(Gl.GetError() == GLEnum.NoError, "Direct presentation produced a GL error");
                var ratios = Enumerable.Range(0, 21).Select(i => gpu[0][i] / gpu[1][i]).OrderBy(v => v).ToArray();
                foreach (var times in gpu.Concat(completed)) Array.Sort(times);
                var report = new { water, includesSceneDraw = !water, previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10], pairedGpuSpeedup = ratios[10],
                    previousCompletedMs = completed[0][10], currentCompletedMs = completed[1][10], identicalImageFloats = changed == 0, maximumImageError = maxError, rmsImageError = rms, meanImageError = mean,
                    originalGBufferHashes = expectedGBuffer, samples = 21 };
                reports.Add(report); Console.WriteLine("WORLD_PRESENTATION " + JsonSerializer.Serialize(report)); Gl.DeleteQuery(query);
            }
            Select(true); Renderer.Provider = (IGLProvider)(object)Forwarding;
            File.WriteAllText(Path.Combine(Validation, "world-presentation-report.json"), JsonSerializer.Serialize(new {
                width = Width, height = Height, runtime = Environment.Version.ToString(), window = false, actors = Actors, reports,
                scope = "Fixed terrain/pines with SSAO and optional frozen walking actors. Direct mode composes to the output while folding the Rgba8 intermediate and GUI copy clamp/orientation; reference uses the intermediate and GUI copy. Water compares postprocessing on one captured G-buffer. No simulation, streaming, shadows, SSR, bloom, FXAA, UI or presentation pacing; not gameplay FPS."
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
