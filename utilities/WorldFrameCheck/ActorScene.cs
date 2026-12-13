using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using Hedra.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Animation;
using Hedra.Engine.Rendering.Animation.ColladaParser;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Game;
using Silk.NET.OpenGL;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private static void MeasureActors(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Matrix4x4 View, Action<Action> SetActorDraw, Action DrawWorld)
        {
            const string modelPath = "$DataFile$/Assets/Chr/Mob/Wolf/WolfIdle.dae";
            const string animationPath = "$DataFile$/Assets/Chr/Mob/Wolf/WolfWalk.dae";
            const int maximumActors = 128;
            var model = ColladaLoader.LoadColladaModel(Encoding.ASCII.GetString(AssetManager.ReadPath(modelPath)), LoadOptions.Default);
            var actors = new AnimatedModel[maximumActors];
            for (var i = 0; i < actors.Length; i++)
            {
                actors[i] = AnimationModelLoader.LoadEntity(model);
                actors[i].Scale = new Vector3(1.25f);
                actors[i].Position = new Vector3(370 + i % 16 * 10, 350, 420 + i / 16 * 12);
                actors[i].PlayAnimation(Hedra.Engine.Rendering.Animation.AnimationLoader.LoadAnimation(animationPath));
            }
            Executer.Update(); // Deferred VBO setup, excluded from frame timings.
            Time.Set(1f / 90, false);
            for (var frame = 0; frame < 45; frame++) foreach (var actor in actors) actor.Update();
            Console.WriteLine($"ACTOR_SCENE model={modelPath} animation={animationPath} maximum={maximumActors} vertices_per_actor={model.Mesh.Vertices.Length} indices_per_actor={model.Mesh.Indices.Length} joints_per_actor={model.Joints.JointCount} window=false");
            var active = 0;
            var projectionView = View * Culling.ProjectionMatrix;
            SetActorDraw(() => { for (var i = 0; i < active; i++) actors[i].DrawModel(projectionView, View); });
            var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
            direct.Screen = Screen;
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_PERSPECTIVE_ACTORS") == "1")
            {
                active = maximumActors; Time.Set(0, false);
                try { ComparePerspectiveKernel(Gl, Frame, Validation, Screen, Forwarding, (_, _, _) => DrawWorld(), active); }
                finally { SetActorDraw(null); foreach (var actor in actors) actor.Dispose(); }
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_PRESENTATION_ACTORS") == "1")
            {
                active = maximumActors; Time.Set(0, false);
                try { ComparePresentation(Gl, Frame, Validation, Screen, Forwarding, (_, _, _) => DrawWorld(), active); }
                finally { SetActorDraw(null); foreach (var actor in actors) actor.Dispose(); }
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_DEPTH_ACTORS") == "1")
            {
                active = maximumActors; Time.Set(0, false);
                try { CompareDirectDepth(Gl, Frame, Validation, Screen, Forwarding, (_, _, _) => DrawWorld(), active); }
                finally { SetActorDraw(null); foreach (var actor in actors) actor.Dispose(); }
                return;
            }
            var reports = new List<object>();
            foreach (var ssao in new[] { false, true })
            {
                GameSettings.SSAO = ssao; GameSettings.Bloom = GameSettings.FXAA = false;
                active = 0; Time.Set(0, false);
                DrawWorld(); var emptyImage = Read(Gl, Screen);
                foreach (var count in new[] { 0, 16, 64, 128 })
                {
                    active = count;
                    Renderer.Provider = (IGLProvider)(object)Forwarding;
                    for (var warm = 0; warm < 4; warm++) DrawWorld();
                    var expected = Read(Gl, Screen);
                    Require(expected.All(float.IsFinite), "Actor output must be finite");
                    if (count > 0) Require(!expected.AsSpan().SequenceEqual(emptyImage), "Actor models did not affect the scene image");
                    SaveImage(expected, Path.Combine(Validation, $"actors-{count}-ssao-{ssao}.png"));
                    Renderer.Provider = direct;
                    for (var warm = 0; warm < 4; warm++) DrawWorld();
                    Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Timed actor provider changed the checked image");
                    foreach (var animate in new[] { false, true })
                    {
                        Time.Set(animate ? 1f / 90 : 0, false);
                        var cpu = new double[21]; var animation = new double[21];
                        var gpu = new double[21]; var complete = new double[21]; var bytes = new long[21];
                        var query = Gl.GenQuery();
                        for (var sample = -8; sample < 21; sample++)
                        {
                            Gl.Finish(); var before = GC.GetAllocatedBytesForCurrentThread();
                            var start = Stopwatch.GetTimestamp();
                            if (animate) for (var i = 0; i < active; i++) actors[i].Update();
                            var animationEnd = Stopwatch.GetTimestamp();
                            Gl.BeginQuery(QueryTarget.TimeElapsed, query);
                            DrawWorld(); Gl.EndQuery(QueryTarget.TimeElapsed);
                            var submitted = Stopwatch.GetTimestamp();
                            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                            Gl.Finish(); var finished = Stopwatch.GetTimestamp();
                            Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                            if (sample >= 0)
                            {
                                animation[sample] = (animationEnd - start) * 1000.0 / Stopwatch.Frequency;
                                cpu[sample] = (submitted - animationEnd) * 1000.0 / Stopwatch.Frequency;
                                gpu[sample] = nanoseconds / 1_000_000.0;
                                complete[sample] = (finished - start) * 1000.0 / Stopwatch.Frequency;
                                bytes[sample] = allocated;
                            }
                        }
                        Gl.DeleteQuery(query);
                        Require(Gl.GetError() == GLEnum.NoError, "Actor workload produced an OpenGL error");
                        if (animate && active > 0)
                            Require(!expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Walk animation did not change the rendered image");
                        foreach (var values in new[] { cpu, animation, gpu, complete }) Array.Sort(values);
                        Array.Sort(bytes);
                        var report = new { count, ssao, animate, animationMs = animation[10], cpuSubmissionMs = cpu[10],
                            gpuMs = gpu[10], completedFrameMs = complete[10], p95CompletedFrameMs = complete[19],
                            managedBytes = bytes[10], samples = 21 };
                        reports.Add(report); Console.WriteLine("ACTOR_FRAME " + JsonSerializer.Serialize(report));
                    }
                }
            }
            Time.Set(0, false);
            SetActorDraw(null);
            foreach (var actor in actors) actor.Dispose();
            Renderer.Provider = (IGLProvider)(object)Forwarding;
            File.WriteAllText(Path.Combine(Validation, "actor-frame-report.json"), JsonSerializer.Serialize(new {
                width = Width, height = Height, runtime = Environment.Version.ToString(), window = false,
                modelPath, animationPath, verticesPerActor = model.Mesh.Vertices.Length, indicesPerActor = model.Mesh.Indices.Length,
                jointsPerActor = model.Joints.JointCount, reports,
                scope = "Real wolf model/animation through AnimatedModel.Update, joint palette, VBOs, shaders and DrawModel, combined with the fixed terrain/pine scene. Actors are on a fixed grid above the terrain. Excludes entity AI, physics, culling, streaming, UI, shadows, water, SSR, bloom, FXAA and presentation. No gameplay FPS or speedup claim."
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("ACTOR_FRAME_PASS scenarios=" + reports.Count);
        }
    }
}
