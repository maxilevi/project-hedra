using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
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
        private sealed class CurrentQueryBox : Occludable
        {
            public Vector3 Low, High;
            protected override Vector3 OcclusionMin => Low + Vector3.One * 32;
            protected override Vector3 OcclusionMax => High - Vector3.One * 32;
        }
        private sealed class PreviousQueryBox : LegacyOccludable
        {
            public Vector3 Low, High;
            protected override Vector3 OcclusionMin => Low + Vector3.One * 32;
            protected override Vector3 OcclusionMax => High - Vector3.One * 32;
        }

        private static void CheckOcclusionBatch(GL Gl, MainFBO Frame, RedirectingGl Forwarding, string Validation)
        {
            const int count = 128;
            var previous = Enumerable.Range(0, count).Select(_ => new PreviousQueryBox()).ToArray();
            var current = Enumerable.Range(0, count).Select(_ => new CurrentQueryBox()).ToArray();
            Executer.Update();
            GameSettings.OcclusionCulling = true; GameSettings.LockFrustum = false;
            Renderer.LoadProjection(Matrix4x4.Identity); Renderer.LoadModelView(Matrix4x4.Identity);
            Frame.Default.Bind();
            Renderer.Enable(EngineGl.EnableCap.DepthTest); Gl.DepthFunc(DepthFunction.Less);
            Gl.ClearDepth(.5); Renderer.ClearColor(new Vector4(.13f, .27f, .41f, 1));
            Renderer.Clear(EngineGl.ClearBufferMask.ColorBufferBit | EngineGl.ClearBufferMask.DepthBufferBit);
            var color = Read(Gl, Frame.Default.Id);
            float[] Depth()
            {
                var values = new float[Width * Height];
                fixed (float* p = values) Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.DepthComponent, PixelType.Float, p);
                return values;
            }
            var depth = Depth();
            void Configure(int Pattern)
            {
                for (var i = 0; i < count; i++)
                {
                    var low = new Vector3(-.9f + i % 16 * .11f, -.9f + i / 16 * .21f,
                        Pattern == 1 || Pattern == 4 && i % 2 == 0 ? .3f : -.7f);
                    var high = low + new Vector3(.07f + i % 3 * .01f, .12f, .1f);
                    if (Pattern == 2) { low.X += 3; high.X += 3; }
                    if (Pattern == 3) { low = -Vector3.One * .1f; high = Vector3.One * .1f; }
                    if (Pattern == 5) high = low;
                    previous[i].Low = current[i].Low = low;
                    previous[i].High = current[i].High = high;
                }
            }
            void Draw(int Variant)
            {
                if (Variant == 0)
                {
                    LegacyOccludable.Bind(); foreach (var box in previous) box.DrawQuery(); LegacyOccludable.Unbind();
                }
                else
                {
                    Occludable.Bind(); foreach (var box in current) box.DrawQuery(); Occludable.Unbind();
                }
            }
            var totalCases = 0; var totalVisible = 0; var totalHidden = 0;
            try
            {
                for (var pattern = 0; pattern < 7; pattern++)
                {
                    Configure(pattern); GameSettings.LockFrustum = false;
                    for (var warm = 0; warm < 3; warm++) { Draw(0); Draw(1); Gl.Finish(); }
                    GameSettings.LockFrustum = pattern == 6;
                    var commands = new List<(MethodInfo Method, object[] Args)>[2];
                    for (var variant = 0; variant < 2; variant++)
                    {
                        commands[variant] = Forwarding.CaptureCommands(() => Draw(variant)); Gl.Finish();
                        Require(color.AsSpan().SequenceEqual(Read(Gl, Frame.Default.Id)), "Occlusion queries changed color");
                        Require(depth.AsSpan().SequenceEqual(Depth()), "Occlusion queries changed depth");
                        Require(Gl.IsEnabled(EnableCap.CullFace), "Occlusion batch did not restore face culling");
                    }
                    for (var i = 0; i < count; i++)
                    {
                        Require(previous[i].Occluded == current[i].Occluded, $"Occlusion differs pattern={pattern} box={i}");
                        if (current[i].Occluded) totalHidden++; else totalVisible++;
                    }
                    if (pattern == 0 || pattern == 3 || pattern == 6)
                        Require(current.All(box => !box.Occluded), "Front/inside-camera boxes must remain visible");
                    if (pattern == 1 || pattern == 2 || pattern == 5)
                        Require(current.All(box => box.Occluded), "Hidden/clipped/degenerate boxes must fail the query");
                    if (pattern == 4)
                        Require(current.Any(box => box.Occluded) && current.Any(box => !box.Occluded), "Mixed depth must produce both native query results");
                    int CullCalls(int Variant) => commands[Variant].Count(c =>
                        (c.Method.Name == "Enable" || c.Method.Name == "Disable") && c.Args[0] is EngineGl.EnableCap cap && cap == EngineGl.EnableCap.CullFace);
                    Require(CullCalls(1) == 2, "Current batch repeats cull state changes");
                    Console.WriteLine($"OCCLUSION_CHECK pattern={pattern} boxes={count} previous_cull_calls={CullCalls(0)} current_cull_calls={CullCalls(1)} identical_visibility_color_depth=true");
                    totalCases++;
                }
                Require(totalHidden > 0 && totalVisible > 0, "Occlusion fixture must exercise both results");
                GameSettings.LockFrustum = false; Configure(4);
                var native = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
                typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(native, Gl);
                Renderer.Provider = native;
                var times = new[] { new double[21], new double[21] };
                var cpu = new[] { new double[21], new double[21] }; var gpu = new[] { new double[21], new double[21] };
                var allocations = new[] { new long[21], new long[21] }; var query = Gl.GenQuery();
                for (var sample = -8; sample < 21; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 8 + order) % 2; Gl.Finish();
                    var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    Gl.BeginQuery(QueryTarget.TimeElapsed, query); Draw(variant); Gl.EndQuery(QueryTarget.TimeElapsed);
                    var submitted = Stopwatch.GetTimestamp(); var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    Gl.Finish(); var complete = Stopwatch.GetTimestamp();
                    Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                    if (sample >= 0)
                    {
                        times[variant][sample] = (complete - start) * 1000.0 / Stopwatch.Frequency;
                        cpu[variant][sample] = (submitted - start) * 1000.0 / Stopwatch.Frequency;
                        gpu[variant][sample] = ns / 1_000_000.0; allocations[variant][sample] = allocated;
                    }
                }
                Gl.DeleteQuery(query);
                foreach (var values in times.Concat(cpu).Concat(gpu)) Array.Sort(values);
                Require(color.AsSpan().SequenceEqual(Read(Gl, Frame.Default.Id)) && depth.AsSpan().SequenceEqual(Depth()), "Timed queries changed buffers");
                Require(Gl.GetError() == GLEnum.NoError, "Occlusion batch GL error");
                var report = new { runtime = Environment.Version.ToString(), boxes = count, cases = totalCases,
                    previousCpuMs = cpu[0][10], currentCpuMs = cpu[1][10], previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10],
                    previousCompletedMs = times[0][10], currentCompletedMs = times[1][10], previousBytes = allocations[0].Average(), currentBytes = allocations[1].Average(),
                    scope = "128 real bounding-box visibility queries in a native windowless CGL context. Frozen prior Occludable versus current. Seven visibility/degenerate/inside-camera/locked-frustum cases; unchanged color/depth and visibility results. 21 alternating paired samples with eight warmups. Excludes complete scene rendering, simulation and display presentation; not gameplay FPS." };
                File.WriteAllText(Path.Combine(Validation, "occlusion-batch-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("OCCLUSION_BATCH_PASS " + JsonSerializer.Serialize(report));
            }
            finally
            {
                Renderer.Provider = (IGLProvider)(object)Forwarding;
                GameSettings.LockFrustum = false;
                foreach (var box in previous) box.Dispose(); foreach (var box in current) box.Dispose();
                Executer.Update();
            }
        }
    }
}
