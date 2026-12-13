using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Hedra.Engine.EnvironmentSystem;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.Generation.ChunkSystem;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Framework;
using Hedra.Game;
using Hedra.Rendering;
using HedraTests.Rendering;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    internal static class ToolDependencies
    {
        [ModuleInitializer]
        internal static void Initialize()
        {
            // The bundle's deps file owns the shipped runtime. Resolve only
            // additional fixture dependencies copied alongside the probe.
            AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                var path = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
        }
    }

    // Shares the existing windowless setup and real production renderer. This
    // is a fixed scene, not a replacement for measuring the complete game loop.
    public static unsafe partial class Program
    {
        static partial void RunScene(GL Gl, MainFBO Frame, string AssetsFolder, string Validation, uint Screen,
            RedirectingGl Forwarding, ref bool Handled)
        {
            Handled = true;
            Console.WriteLine($"WORLD_RUNTIME version={Environment.Version} corelib={typeof(object).Assembly.Location} game={typeof(WorldRenderer).Assembly.Location}");
            Hedra.Core.Time.RegisterThread();
            Hedra.Core.Time.IncrementFrame(2.5f);
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(AssetsFolder);
            using var owner = new ResizableHeapAllocator(Allocator.Megabyte * 128, Allocator.Megabyte * 4);
            using var scratch = new ResizableHeapAllocator(Allocator.Megabyte * 64, Allocator.Megabyte * 4);
            VertexData terrain, water;
            using (var fixture = new HeadlessTerrainFixture("water"))
            {
                var output = fixture.Builder.CreateTerrainMesh(owner, 1, fixture.Cache);
                output.StaticData.Optimize(scratch); output.WaterData.Optimize(scratch);
                terrain = output.StaticData.ToVertexData(); water = output.WaterData.ToVertexData();
                output.Dispose();
            }

            const int side = 7;
            var center = side * Chunk.Width * .5f;
            var eye = new Vector3(center, 395, center + 200);
            var view = Matrix4x4.CreateLookAt(eye, new Vector3(center, 282, center - 160), Vector3.UnitY);
            var camera = DirectFixtureStub.Create<ICamera>(new Dictionary<string, object> {
                ["get_CameraEyePosition"] = eye, ["get_ModelViewMatrix"] = view });
            var player = DirectFixtureStub.Create<IPlayer>(new Dictionary<string, object> { ["get_View"] = camera, ["get_Position"] = eye });
            GameManager.Provider = DirectFixtureStub.Create<IGameProvider>(new Dictionary<string, object> {
                ["get_Player"] = player, ["get_InStartMenu"] = false });
            Hedra.World.Provider = DirectFixtureStub.Create<IWorldProvider>(new Dictionary<string, object> {
                ["get_Highlighter"] = new AreaHighlighter(), ["GetChunkAt"] = null });
            Culling.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, 2, 4096);
            Renderer.LoadProjection(Culling.ProjectionMatrix);
            Renderer.LoadModelView(view);
            GameSettings.GlobalShadows = false;
            GameSettings.SmoothLod = false;
            GameSettings.Quality = true;
            GameSettings.HideWorld = false;
            WorldRenderer.Initialize();
            foreach (var texture in new[] { WorldRenderer.DuDvMap.Id, WorldRenderer.NormalMap.Id })
            {
                Gl.ActiveTexture(TextureUnit.Texture0); Gl.BindTexture(TextureTarget.Texture2D, texture);
                Gl.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureWidth, out int textureWidth);
                Gl.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureHeight, out int textureHeight);
                Require(textureWidth > 0 && textureHeight > 0, "Water texture has no uploaded image");
            }
            Hedra.Engine.CompatibilityManager.Load();
            var comparer = Comparer<KeyValuePair<Vector2, ChunkRenderCommand>>.Create((a, b) =>
                a.Key.X != b.Key.X ? a.Key.X.CompareTo(b.Key.X) : a.Key.Y.CompareTo(b.Key.Y));
            BufferBalancer Buffer(string Property)
            {
                var buffer = new BufferBalancer(new WorldBuffer(PoolSize.Normal)) { Comparer = comparer };
                typeof(WorldRenderer).GetProperty(Property).SetValue(null, buffer);
                return buffer;
            }
            var terrainBuffer = Buffer(nameof(WorldRenderer.StaticBuffer));
            var vegetationBuffer = Buffer(nameof(WorldRenderer.InstanceBuffer));
            var waterBuffer = Buffer(nameof(WorldRenderer.WaterBuffer));
            typeof(DrawManager).GetProperty(nameof(DrawManager.MainBuffer)).SetValue(null, Frame);
            ShaderManager.LightColor = new Vector3(.85f, .8f, .73f);
            ShaderManager.FogUBO.Update(new FogData(800, 1400, Height,
                new Vector4(.55f, .68f, .78f, 1), new Vector4(.22f, .42f, .65f, 1)));
            var sky = Hedra.Engine.Rendering.Core.Shader.Build("Shaders/SkyGradient.vert", "Shaders/SkyGradient.frag");
            var plant = new CompressedAssetProvider().PLYLoader(
                Path.Combine(RepositoryRoot, "project-hedra-assets/Environment/Pines/Pine0.ply"),
                Vector3.One, Vector3.Zero, Vector3.Zero);
            plant.AddWindValues(AssetManager.ColorCode1);
            plant.Color(AssetManager.ColorCode0, new Vector4(.31f, .2f, .12f, 1));
            plant.Color(AssetManager.ColorCode1, new Vector4(.12f, .39f, .19f, 1));
            plant.GraduateColor(Vector3.UnitY);
            var low = plant.Vertices.Min(v => v.Y); var high = plant.Vertices.Max(v => v.Y);
            plant.Translate(new Vector3(0, -low, 0)); plant.Scale(new Vector3(45 / (high - low)));
            // The world shader uses the same packed wind alpha as chunk assembly.
            for (var i = 0; i < plant.Colors.Count; i++)
            {
                var color = plant.Colors[i];
                color.W = Hedra.Numerics.Mathf.Pack(new Vector2(plant.Extradata[i], .37f), 2048);
                plant.Colors[i] = color;
            }
            var visible = new Dictionary<Vector2, Chunk>();
            long triangleCount = 0;
            for (var x = 0; x < side; x++)
            for (var z = 0; z < side; z++)
            {
                var offset = new Vector2(x * Chunk.Width, z * Chunk.Width);
                visible.Add(offset, null);
                void Upload(BufferBalancer buffer, VertexData source, Vector3 translation)
                {
                    var mesh = source.NativeClone(owner); mesh.Translate(translation);
                    buffer.Update(offset, mesh); triangleCount += mesh.Indices.Count / 3; mesh.Dispose();
                }
                Upload(terrainBuffer, terrain, new Vector3(offset.X, 0, offset.Y));
                Upload(waterBuffer, water, new Vector3(offset.X, 0, offset.Y));
                // Four actual pine models per tile, combined as the production
                // vegetation buffer expects; terrain placement is deterministic.
                var trees = new VertexData();
                for (var n = 0; n < 4; n++)
                {
                    var px = 18 + n % 2 * 65; var pz = 18 + n / 2 * 65;
                    var ground = (68.3f + 14 * MathF.Sin(px / 4f * .13f) * MathF.Cos(pz / 4f * .17f)) * 4;
                    trees += plant.Clone().Translate(new Vector3(px, ground, pz));
                }
                Upload(vegetationBuffer, trees, new Vector3(offset.X, 0, offset.Y));
            }
            Require(owner.IsEmpty && scratch.IsEmpty, "Scene upload retained native scratch memory");
            var pineCount = side * side * 4;
            Console.WriteLine($"WORLD_MESH terrain_vertices={terrain.Vertices.Count} terrain_indices={terrain.Indices.Count} water_vertices={water.Vertices.Count} water_indices={water.Indices.Count} pine_vertices={plant.Vertices.Count} pine_indices={plant.Indices.Count}");
            Console.WriteLine($"WORLD_SCENE tiles={visible.Count} pines={pineCount} triangles={triangleCount} renderer={Gl.GetStringS(StringName.Renderer)} window=false");
            Action drawActors = null;
            Action drawSky = null;
            void Draw(bool Vegetation, bool Water, bool Composite)
            {
                Frame.CaptureData();
                Gl.Viewport(0, 0, (uint)Width, (uint)Height);
                Renderer.ClearColor(new Vector4(.17f, .28f, .39f, 1)); Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                Renderer.Disable(EngineGl.EnableCap.DepthTest); Renderer.Disable(EngineGl.EnableCap.Blend);
                if (drawSky != null) drawSky();
                else
                {
                    sky.Bind();
                    sky.SetUniform("height", (float)Height);
                    sky.SetUniform("botColor", new Vector4(.55f, .68f, .78f, 1));
                    sky.SetUniform("topColor", new Vector4(.22f, .42f, .65f, 1));
                    DrawManager.UIRenderer.DrawQuad(); sky.Unbind();
                }
                Renderer.Enable(EngineGl.EnableCap.DepthTest); Renderer.Disable(EngineGl.EnableCap.CullFace);
                // Complete the inactive comparison sampler, as a normal game
                // frame following a shadow pass would. The shadow flag stays zero.
                Renderer.ActiveTexture(EngineGl.TextureUnit.Texture0);
                Renderer.BindTexture(EngineGl.TextureTarget.Texture2D, ShadowRenderer.ShadowFbo.TextureId[0]);
                WorldRenderer.Render(visible, visible, Vegetation ? WorldRenderType.StaticAndInstance : WorldRenderType.Static);
                drawActors?.Invoke();
                if (Water) WorldRenderer.Render(visible, visible, WorldRenderType.Water);
                Frame.UnCaptureData();
                if (Composite) Frame.Draw();
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_SKY_COMPOSITE") == "1")
            {
                CompareSkyComposite(Gl, Frame, Validation, Screen, Forwarding, view, action => drawSky = action, Draw);
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_PERSPECTIVE") == "1")
            {
                ComparePerspectiveKernel(Gl, Frame, Validation, Screen, Forwarding, Draw);
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_PRESENTATION") == "1")
            {
                ComparePresentation(Gl, Frame, Validation, Screen, Forwarding, Draw);
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_DEPTH_MRT") == "1")
            {
                CompareDirectDepth(Gl, Frame, Validation, Screen, Forwarding, Draw);
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_OPAQUE_BLEND") == "1")
            {
                CompareOpaqueBlend(Gl, Frame, Validation, Screen, Forwarding, () => Draw(true, false, true));
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_PROFILE_PASSES") == "1")
            {
                ProfilePasses(Gl, Frame, Validation, Screen, Forwarding, () => Draw(true, false, true));
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_ACTORS") == "1")
            {
                MeasureActors(Gl, Frame, Validation, Screen, Forwarding, view,
                    action => drawActors = action, () => Draw(true, false, true));
                return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_WORLD_COMPARE_SSAO_SKY") == "1")
            {
                CompareSkyKernel(Gl, Frame, Validation, Screen, Forwarding, Draw);
                return;
            }
            var reports = new List<object>();
            foreach (var ssao in new[] { false, true })
            foreach (var parts in new[] { 0, 1, 2, 3, 4 })
            {
                GameSettings.SSAO = ssao; GameSettings.Bloom = GameSettings.FXAA = false;
                var vegetation = parts >= 1; var includeWater = parts == 2 || parts == 3; var composite = parts >= 3;
                // WaterBind uses texture zero as its depth input without SSAO.
                // Exclude that incomplete-sampler path from measured workloads.
                if (includeWater && !ssao) continue;
                for (var i = 0; i < 5; i++) Draw(vegetation, includeWater, composite);
                Gl.Finish();
                float[] checkedImage = null;
                if (composite)
                {
                    var image = Read(Gl, Screen);
                    checkedImage = image;
                    Require(image.All(float.IsFinite), "Scene has nonfinite output");
                    Require(image.Where((v, i) => i % 4 != 3).Distinct().Count() > 100, "Scene lacks rendered geometry");
                    SaveImage(image, Path.Combine(Validation, $"world-ssao-{ssao}-water-{includeWater}.png"));
                }
                // Reimplement only framebuffer-zero redirection. All other calls
                // go directly to GLProvider, avoiding reflection/error checks in
                // the validation proxy during timed production CPU submissions.
                var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
                typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
                direct.Screen = Screen; Renderer.Provider = direct;
                for (var i = 0; i < 8; i++) Draw(vegetation, includeWater, composite);
                Gl.Finish();
                if (checkedImage != null)
                    Require(checkedImage.AsSpan().SequenceEqual(Read(Gl, Screen)), "Timed provider changed the checked scene image");
                var query = Gl.GenQuery(); var elapsed = new double[21]; var cpu = new double[21]; var gpu = new double[21];
                for (var sample = 0; sample < elapsed.Length; sample++)
                {
                    var start = Stopwatch.GetTimestamp();
                    Gl.BeginQuery(QueryTarget.TimeElapsed, query);
                    Draw(vegetation, includeWater, composite);
                    Gl.EndQuery(QueryTarget.TimeElapsed);
                    cpu[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    Gl.Finish(); elapsed[sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                    Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                    gpu[sample] = nanoseconds / 1_000_000.0;
                }
                Gl.DeleteQuery(query);
                Require(Gl.GetError() == GLEnum.NoError, "Timed scene produced a GL error");
                Array.Sort(elapsed); Array.Sort(cpu); Array.Sort(gpu);
                var report = new { ssao, vegetation, water = includeWater, composite,
                    cpuSubmissionMs = cpu[10], completedFrameMs = elapsed[10], gpuMs = gpu[10],
                    p95CompletedFrameMs = elapsed[19], samples = elapsed.Length };
                reports.Add(report); Console.WriteLine("WORLD_FRAME " + JsonSerializer.Serialize(report));
                Renderer.Provider = (IGLProvider)(object)Forwarding;
            }
            var result = new { width = Width, height = Height, tiles = visible.Count, pineCount,
                triangles = triangleCount, window = false, runtime = Environment.Version.ToString(),
                renderer = Gl.GetStringS(StringName.Renderer), reports,
                gameAssembly = typeof(WorldRenderer).Assembly.Location,
                limitations = "Fixed repeated terrain fixture and 196 real pine assets; shadows, SSR, bloom and FXAA disabled. Water is measured only with SSAO, preserving the production render path. Excludes world generation, culling, actors, physics, AI, menu UI and presentation. GPU timing and completed-frame timing are not gameplay FPS or a baseline speedup." };
            File.WriteAllText(Path.Combine(Validation, "world-frame-report.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("WORLD_FRAME_PASS scenarios=" + reports.Count);
        }

        private static void CompareSkyKernel(GL Gl, MainFBO Frame, string Validation, uint Screen,
            RedirectingGl Forwarding, Action<bool, bool, bool> Draw)
        {
            Require(AssetManager.ReadShader("Shaders/SSAO-Pass1.frag").Contains("positionSample.w < 0.0"),
                "Rebuild the selected asset bundle before comparing the sky guard");
            Frame.Ssao.UsePerspectiveKernel = false;
            var candidatePath = Environment.GetEnvironmentVariable("HEDRA_WORLD_SSAO_CANDIDATE");
            var referencePath = Environment.GetEnvironmentVariable("HEDRA_WORLD_SSAO_REFERENCE");
            var repeats = int.TryParse(Environment.GetEnvironmentVariable("HEDRA_WORLD_SSAO_REPEATS"), out var requestedRepeats)
                ? Math.Clamp(requestedRepeats, 1, 64) : 1;
            var current = candidatePath == null ? Frame.Ssao.FirstPassShader : Hedra.Engine.Rendering.Core.Shader.Build(
                new ShaderData { Name = "ssao-trial.vert", Source = AssetManager.ReadShader("Shaders/SSAO.vert") }, null,
                new ShaderData { Name = "ssao-trial.frag", Source = File.ReadAllText(candidatePath) });
            var previous = Hedra.Engine.Rendering.Core.Shader.Build(
                new ShaderData { Name = "sky-reference.vert", Source = AssetManager.ReadShader("Shaders/SSAO.vert") }, null,
                new ShaderData { Name = "sky-reference.frag", Source = File.ReadAllText(referencePath ?? Path.Combine(RepositoryRoot,
                    "HedraTests/Rendering/Fixtures/SSAO-Pass1-before-sky-guard.frag")) });
            var kernels = new[] { previous, current };
            var names = new[] { "Position1", "Normal2", "Random3", "SampleDepth", "Projection" };
            var locations = kernels.Select(shader => names.Select(name => Renderer.GetUniformLocation(shader.ShaderId, name)).ToArray()).ToArray();
            void Select(int Variant)
            {
                Frame.Ssao.FirstPassShader = kernels[Variant];
                var values = locations[Variant];
                Frame.Ssao.PositionSampler = values[0]; Frame.Ssao.NormalSampler = values[1];
                Frame.Ssao.RandomSampler = values[2]; Frame.Ssao.KernelDepthSampler = values[3];
                Frame.Ssao.ProjectionUniform = values[4];
            }
            GameSettings.SSAO = true;
            GameSettings.Bloom = GameSettings.FXAA = false;
            var reports = new List<object>();
            foreach (var water in new[] { false, true })
            {
                // Water samples the position attachment while the world pass
                // writes it. Capture that production pass once so shader
                // comparisons receive identical inputs; measure its completed
                // postprocessing separately from the dry full-scene workload.
                if (water) Draw(true, true, false);
                Action render = water ? Frame.Draw : () => Draw(true, false, true);
                Select(0); for (var i = 0; i < 5; i++) render();
                var expected = Read(Gl, Screen);
                Select(1); for (var i = 0; i < 5; i++) render();
                var actual = Read(Gl, Screen);
                Require(expected.All(float.IsFinite) && actual.All(float.IsFinite), "Nonfinite sky comparison image");
                Require(expected.AsSpan().SequenceEqual(actual), "Sky guard changed the scene image");
                SaveImage(actual, Path.Combine(Validation, $"world-sky-guard-water-{water}.png"));
                var direct = (OffscreenGl)FormatterServices.GetUninitializedObject(typeof(OffscreenGl));
                typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(direct, Gl);
                direct.Screen = Screen; Renderer.Provider = direct;
                var gpu = new[] { new double[21], new double[21] };
                var elapsed = new[] { new double[21], new double[21] };
                var cpu = new[] { new double[21], new double[21] };
                var query = Gl.GenQuery();
                for (var sample = -5; sample < 21; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + 5 + order) % 2;
                    Select(variant); Gl.Finish();
                    var start = Stopwatch.GetTimestamp();
                    Gl.BeginQuery(QueryTarget.TimeElapsed, query);
                    for (var repeat = 0; repeat < repeats; repeat++) render();
                    Gl.EndQuery(QueryTarget.TimeElapsed);
                    var submission = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / repeats;
                    Gl.Finish(); var completed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / repeats;
                    Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                    if (sample >= 0)
                    {
                        gpu[variant][sample] = nanoseconds / 1_000_000.0 / repeats;
                        elapsed[variant][sample] = completed; cpu[variant][sample] = submission;
                    }
                }
                Gl.DeleteQuery(query);
                Require(Gl.GetError() == GLEnum.NoError, "Sky comparison produced a GL error");
                // Validate the direct provider as well as both shader variants.
                for (var variant = 0; variant < 2; variant++)
                {
                    Select(variant); render();
                    Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Timed sky comparison changed the scene image");
                }
                var ratios = Enumerable.Range(0, 21).Select(i => gpu[0][i] / gpu[1][i]).OrderBy(value => value).ToArray();
                var pairedSamples = Enumerable.Range(0, 21).Select(i => new {
                    previousGpuMs = gpu[0][i], currentGpuMs = gpu[1][i],
                    previousCompletedMs = elapsed[0][i], currentCompletedMs = elapsed[1][i],
                    previousCpuMs = cpu[0][i], currentCpuMs = cpu[1][i] }).ToArray();
                foreach (var times in gpu.Concat(elapsed).Concat(cpu)) Array.Sort(times);
                var report = new { water, includesSceneDraw = !water, previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10], pairedGpuSpeedup = ratios[10],
                    previousCompletedMs = elapsed[0][10], currentCompletedMs = elapsed[1][10],
                    previousCpuMs = cpu[0][10], currentCpuMs = cpu[1][10], identicalSceneFloats = true,
                    samples = 21, passesPerSample = repeats, pairedSamples };
                reports.Add(report); Console.WriteLine("WORLD_SKY_GUARD " + JsonSerializer.Serialize(report));
                Renderer.Provider = (IGLProvider)(object)Forwarding;
            }
            Select(1);
            File.WriteAllText(Path.Combine(Validation, "world-sky-guard-report.json"), JsonSerializer.Serialize(new {
                width = Width, height = Height, runtime = Environment.Version.ToString(), window = false,
                renderer = Gl.GetStringS(StringName.Renderer), referencePath, candidatePath, reports,
                scope = "Reference SSAO kernel versus packaged current shader or the external candidate named above. Times are per render, averaged over passesPerSample; pairedSamples retain chronological measurements before sorting. Dry case measures full fixed-scene rendering and postprocessing; water case measures postprocessing on one captured production G-buffer, excluding scene draw because water samples an attached position texture. Excludes simulation, streaming, shadows, SSR, bloom, FXAA and presentation. Not gameplay FPS or a whole-game speedup."
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("WORLD_SKY_GUARD_PASS scenarios=" + reports.Count);
        }
    }

    public sealed class OffscreenGl : GLProvider, IGLProvider
    {
        public uint Screen;
        public bool ForceAoBlend;
        public int AoKernel, AoProjection;
        public int AoBlendCalls, ForcedAoBlendCalls;
        public GL ProbeGl;
        public bool ValidateAoState;
        public new void BindFramebuffer(EngineGl.FramebufferTarget Target, uint Id) => base.BindFramebuffer(Target, Id == 0 ? Screen : Id);
        public new void UniformMatrix4x4(int Location, bool Transpose, ref Matrix4x4 Uniform)
        {
            base.UniformMatrix4x4(Location, Transpose, ref Uniform);
            // The production capability cache elides an already-disabled blend
            // call. Restore the old state after the kernel's final uniform upload.
            if (AoKernel != 0 && Location == AoProjection && Renderer.ShaderBound == AoKernel)
            {
                AoBlendCalls++;
                if (ValidateAoState && ProbeGl.IsEnabled(EnableCap.Blend))
                    throw new InvalidOperationException("The packaged SSAO path must disable blending before the kernel");
                if (ForceAoBlend) { ForcedAoBlendCalls++; Renderer.Enable(EngineGl.EnableCap.Blend); }
            }
        }
    }
}
