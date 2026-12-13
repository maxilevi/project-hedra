using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.Json;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void CompareSkyComposite(GL Gl, MainFBO Frame, string Validation, uint Screen, RedirectingGl Forwarding,
            Matrix4x4 View, Action<Action> SetSky, Action<bool, bool, bool> Draw)
        {
            GameSettings.SSAO = true; GameSettings.Bloom = GameSettings.FXAA = false;
            var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
            direct.Screen = Screen; Renderer.Provider = direct;
            Culling.ModelViewMatrix = View;
            Renderer.BlendEquation(Hedra.Engine.Windowing.BlendEquationMode.FuncAdd);
            using var sky = new Sky { TopColor = new Vector4(.22f, .42f, .65f, 1), BotColor = new Vector4(.55f, .68f, .78f, 1) };
            var drawSky = (Action<Sky, float, float, float>)typeof(Sky).GetMethod("Draw", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(float), typeof(float), typeof(float) }, null).CreateDelegate(typeof(Action<Sky, float, float, float>));
            var day = .5f; var daytime = .5f;
            SetSky(() => drawSky(sky, .1f, day, daytime));
            var reports = new List<object>();
            string GeometryHash()
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var values = new float[Width * Math.Min(64, Height) * 4];
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Frame.Ssao.FirstPass.Id);
                for (var attachment = 1; attachment <= 3; attachment++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + attachment);
                    for (var y = 0; y < Height; y += 64)
                    {
                        var rows = Math.Min(64, Height - y);
                        fixed (float* p = values) Gl.ReadPixels(0, y, (uint)Width, (uint)rows, PixelFormat.Rgba, PixelType.Float, p);
                        hash.AppendData(MemoryMarshal.AsBytes(values.AsSpan(0, Width * rows * 4)));
                    }
                }
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Screen);
                return Convert.ToHexString(hash.GetHashAndReset());
            }
            try
            {
                foreach (var factor in new[] { 0f, .5f, 1f })
                {
                    day = factor; daytime = 2 - factor;
                    sky.UseComposite = false; for (var warm = 0; warm < 8; warm++) Draw(true, false, true);
                    var expected = Read(Gl, Screen); var expectedGeometry = GeometryHash();
                    Draw(true, false, true); var repeatedGeometry = GeometryHash();
                    Require(expectedGeometry == repeatedGeometry, "Reference world geometry is not stable after warmup");
                    expected = Read(Gl, Screen);
                    sky.UseComposite = true; for (var warm = 0; warm < 8; warm++) Draw(true, false, true);
                    Require(typeof(Sky).GetField("_composite", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sky) != null,
                        "Fixed world scene did not select the production sky composite");
                    var actual = Read(Gl, Screen);
                    Require(expectedGeometry == GeometryHash(), "Scene sky fusion changed geometry attachment bits");
                    double squares = 0, absolute = 0; var maximum = 0f;
                    for (var i = 0; i < actual.Length; i++)
                    {
                        Require(float.IsFinite(expected[i]) && float.IsFinite(actual[i]), "Nonfinite world sky comparison");
                        var error = Math.Abs(expected[i] - actual[i]); maximum = Math.Max(maximum, error); squares += error * error; absolute += error;
                    }
                    var rms = Math.Sqrt(squares / actual.Length); var mean = absolute / actual.Length;
                    Require(maximum <= 1f / 255 + .000001f && rms <= 1.0 / 4096 && mean <= .00001, "World sky composition exceeds image quality bounds");
                    SaveImage(actual, Path.Combine(Validation, $"world-sky-composite-day-{day}.png"));
                    var gpu = new[] { new double[21], new double[21] }; var cpu = new[] { new double[21], new double[21] };
                    var complete = new[] { new double[21], new double[21] }; var query = Gl.GenQuery();
                    const int repeats = 4;
                    for (var sample = -8; sample < 21; sample++)
                    for (var order = 0; order < 2; order++)
                    {
                        var variant = (sample + 8 + order) % 2; sky.UseComposite = variant == 1; Gl.Finish(); var start = Stopwatch.GetTimestamp();
                        Gl.BeginQuery(QueryTarget.TimeElapsed, query);
                        for (var repeat = 0; repeat < repeats; repeat++) Draw(true, false, true);
                        Gl.EndQuery(QueryTarget.TimeElapsed);
                        var submitted = Stopwatch.GetTimestamp(); Gl.Finish(); var end = Stopwatch.GetTimestamp();
                        Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                        if (sample >= 0)
                        {
                            cpu[variant][sample] = (submitted - start) * 1000.0 / Stopwatch.Frequency / repeats;
                            gpu[variant][sample] = ns / 1_000_000.0 / repeats;
                            complete[variant][sample] = (end - start) * 1000.0 / Stopwatch.Frequency / repeats;
                        }
                    }
                    Gl.DeleteQuery(query); foreach (var values in cpu.Concat(gpu).Concat(complete)) Array.Sort(values);
                    var result = new { day, daytime, maximum, rms, mean, exactGeometryAttachments = true,
                        previousCpuMs = cpu[0][10], currentCpuMs = cpu[1][10], previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10],
                        previousCompletedMs = complete[0][10], currentCompletedMs = complete[1][10], samples = 21, drawsPerSample = repeats };
                    reports.Add(result); Console.WriteLine("WORLD_SKY_COMPOSITE " + JsonSerializer.Serialize(result));
                }
                Require(Gl.GetError() == GLEnum.NoError, "World sky comparison produced a GL error");
                File.WriteAllText(Path.Combine(Validation, "world-sky-composite-report.json"), JsonSerializer.Serialize(new {
                    width = Width, height = Height, runtime = Environment.Version.ToString(), reports,
                    concurrentGamePids = Process.GetProcessesByName("Hedra").Select(process => process.Id).ToArray(),
                    scope = "Fixed native production terrain/pine scene with actual sky rendering and SSAO/postprocessing, three lighting conditions. Excludes simulation, streaming, UI, shadows, SSR, bloom, FXAA and presentation. Concurrent game shares the GPU. Not gameplay FPS or whole-game speedup."
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            finally
            {
                SetSky(null); sky.Dispose(); Executer.Update(); Renderer.Provider = (IGLProvider)(object)Forwarding;
            }
        }
    }
}
