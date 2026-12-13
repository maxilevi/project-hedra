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
using EngineGl = Hedra.Engine.Windowing;
using Shader = Hedra.Engine.Rendering.Core.Shader;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private sealed class SkyTrialGl : GLProvider, IGLProvider
        {
            public uint Screen;
            public new void BindFramebuffer(EngineGl.FramebufferTarget Target, uint Framebuffer) => base.BindFramebuffer(Target, Framebuffer == 0 ? Screen : Framebuffer);
        }

        private static void CheckSkyFusionTrial(GL Gl, MainFBO Frame, string Validation, uint Screen, RedirectingGl Forwarding)
        {
            var provider = (SkyTrialGl)FormatterServices.GetUninitializedObject(typeof(SkyTrialGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, Gl);
            provider.Screen = Screen; Renderer.Provider = provider;
            typeof(DrawManager).GetProperty(nameof(DrawManager.MainBuffer)).SetValue(null, Frame);
            var cachedBuffersBefore = VBOCache.CachedVBOs;
            var shaderRegistry = (System.Collections.ICollection)typeof(ShaderManager).GetField("_shaders", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var shadersBefore = shaderRegistry.Count;
            var disposeResources = typeof(Sky).Assembly.GetType("Hedra.Engine.EnvironmentSystem.SkyResources")
                .GetMethod("Dispose", BindingFlags.Static | BindingFlags.NonPublic);
            disposeResources.Invoke(null, null); Executer.Update();
            Require(shaderRegistry.Count == shadersBefore && VBOCache.CachedVBOs == cachedBuffersBefore,
                "Empty sky shutdown initialized rendering assets");
            var sky = new Sky();
            var drawSky = (Action<Sky, float, float, float>)typeof(Sky).GetMethod("Draw", BindingFlags.NonPublic | BindingFlags.Instance,
                null, new[] { typeof(float), typeof(float), typeof(float) }, null).CreateDelegate(typeof(Action<Sky, float, float, float>));
            var stars = (SkyOverlay)typeof(Sky).GetField("_starsDome", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sky);
            var sun = (SkyOverlay)typeof(Sky).GetField("_sunDome", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sky);
            uint Cube(SkyOverlay Overlay) => (uint)typeof(SkyOverlay).GetProperty("TextureId", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Overlay);
            uint Array(SkyOverlay Overlay) => ((VAO<Vector3>)typeof(SkyOverlay).GetField("_buffer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Overlay)).Id;
            var cubeIds = new[] { Cube(stars), Cube(sun) }; var arrayIds = new[] { Array(stars), Array(sun) };
            var quality = new List<object>(); var timings = new List<object>(); var fallbackReports = new List<object>();
            var concurrentGamePids = Process.GetProcessesByName("Hedra").Select(process => process.Id).ToArray();
            var pitch = 0f; var day = .5f; var daytime = .5f;
            FBO alternate = null;
            GameSettings.SSAO = true; Renderer.BlendEquation(EngineGl.BlendEquationMode.FuncAdd);
            Renderer.BlendFunc(EngineGl.BlendingFactor.SrcAlpha, EngineGl.BlendingFactor.OneMinusSrcAlpha);
            sky.TopColor = new Vector4(.22f, .42f, .65f, 1); sky.BotColor = new Vector4(.55f, .68f, .78f, 1);

            void Seed()
            {
                Renderer.ActiveTexture(EngineGl.TextureUnit.Texture1); Renderer.BindTexture(EngineGl.TextureTarget.TextureCubeMap, cubeIds[0]);
                Renderer.ActiveTexture(EngineGl.TextureUnit.Texture0);
            }
            void Draw(int Variant, bool Clear = false)
            {
                if (alternate != null) alternate.Bind(); else Frame.CaptureData();
                Renderer.Viewport(0, 0, Width, Height);
                if (Clear)
                {
                    Renderer.ClearColor(new Vector4(.13f, .17f, .19f, .23f));
                    Renderer.Clear(EngineGl.ClearBufferMask.ColorBufferBit | EngineGl.ClearBufferMask.DepthBufferBit);
                }
                Renderer.Enable(EngineGl.EnableCap.CullFace);
                sky.UseComposite = Variant == 1; drawSky(sky, pitch, day, daytime);
                if (alternate != null) alternate.Unbind(); else Frame.UnCaptureData();
            }
            byte[] State()
            {
                using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
                foreach (var key in new[] { GetPName.CurrentProgram, GetPName.ActiveTexture, GetPName.VertexArrayBinding, GetPName.DrawFramebufferBinding })
                { Gl.GetInteger(key, out int value); writer.Write(value); }
                foreach (var cap in new[] { EnableCap.Blend, EnableCap.DepthTest, EnableCap.CullFace }) writer.Write(Gl.IsEnabled(cap));
                for (var i = 0; i < 2; i++)
                {
                    Gl.ActiveTexture((TextureUnit)((uint)TextureUnit.Texture0 + i));
                    Gl.GetInteger(GetPName.TextureBindingCubeMap, out int cube); writer.Write(cube);
                }
                Gl.ActiveTexture(TextureUnit.Texture0);
                return stream.ToArray();
            }
            uint Target() => alternate?.Id ?? (GameSettings.SSAO ? Frame.Ssao.FirstPass.Id : Frame.Default.Id);
            float[] Colors()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Target()); Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                var values = new float[Width * Height * 4];
                fixed (float* pointer = values) Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, pointer);
                return values;
            }
            string GeometryHash()
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var rows = new float[Width * Math.Min(64, Height) * 4];
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Frame.Ssao.FirstPass.Id);
                for (var attachment = 1; attachment <= (Frame.Ssao.UseDirectDepth ? 3 : 2); attachment++)
                {
                    Gl.ReadBuffer((ReadBufferMode)((uint)ReadBufferMode.ColorAttachment0 + attachment));
                    for (var y = 0; y < Height; y += 64)
                    {
                        var count = Math.Min(64, Height - y);
                        fixed (float* pointer = rows) Gl.ReadPixels(0, y, (uint)Width, (uint)count, PixelFormat.Rgba, PixelType.Float, pointer);
                        hash.AppendData(MemoryMarshal.AsBytes(rows.AsSpan(0, Width * count * 4)));
                    }
                }
                return Convert.ToHexString(hash.GetHashAndReset());
            }
            (float Maximum, double Rms, double Mean) Error(float[] Expected, float[] Actual)
            {
                double squares = 0, absolute = 0; var maximum = 0f;
                for (var i = 0; i < Actual.Length; i++)
                {
                    Require(float.IsFinite(Actual[i]) && float.IsFinite(Expected[i]), "Nonfinite sky image");
                    var error = Math.Abs(Expected[i] - Actual[i]); maximum = Math.Max(maximum, error); squares += error * error; absolute += error;
                }
                return (maximum, Math.Sqrt(squares / Actual.Length), absolute / Actual.Length);
            }
            void WithinBounds((float Maximum, double Rms, double Mean) Difference) => Require(
                Difference.Maximum <= 1f / 255 + .000001f && Difference.Rms <= 1.0 / 4096 && Difference.Mean <= .00001,
                $"Sky image exceeds quality bounds: {Difference}");
            object Check(string Name, int ExpectedDraws, bool Exact)
            {
                Renderer.Provider = (IGLProvider)(object)Forwarding;
                Seed(); var start = Forwarding.Draws; Draw(0, true); var previousDraws = Forwarding.Draws - start; var expectedState = State();
                var expected = Colors(); var hash = GameSettings.SSAO && alternate == null ? GeometryHash() : null;
                float[] expectedFinal = null;
                if (alternate == null) { Frame.Draw(); expectedFinal = Read(Gl, Screen); }
                Seed(); start = Forwarding.Draws; Draw(1, true); var currentDraws = Forwarding.Draws - start;
                Require(expectedState.SequenceEqual(State()), "Sky composition changed final driver state");
                var actual = Colors(); var difference = Error(expected, actual); WithinBounds(difference);
                Require(!Exact || expected.SequenceEqual(actual), "Sky fallback changed HDR pixels");
                if (hash != null) Require(hash == GeometryHash(), "Sky composition changed position, normal or direct-depth bits");
                if (expectedFinal != null)
                {
                    Frame.Draw(); var final = Read(Gl, Screen); WithinBounds(Error(expectedFinal, final));
                    Require(!Exact || expectedFinal.SequenceEqual(final), "Sky fallback changed presented pixels");
                }
                Require(currentDraws == ExpectedDraws && previousDraws == (sky.Enabled ? 3 : 0), $"Unexpected sky draw count {previousDraws}/{currentDraws} for {Name}");
                Renderer.Provider = provider;
                var report = new { name = Name, pitch, day, daytime, previousDraws, currentDraws,
                    maximum = difference.Maximum, rms = difference.Rms, mean = difference.Mean,
                    exactDriverState = true, exactGeometryAttachments = hash != null, presentedImageChecked = expectedFinal != null, exactFallback = Exact };
                Console.WriteLine("SKY_COMPOSITE_IMAGE " + JsonSerializer.Serialize(report)); return report;
            }
            void Camera(float Pitch, float Yaw, float Roll, float Fov)
            {
                pitch = Pitch;
                Culling.ModelViewMatrix = Matrix4x4.CreateRotationX(Pitch) * Matrix4x4.CreateRotationY(Yaw) * Matrix4x4.CreateRotationZ(Roll);
                Culling.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(Fov * MathF.PI / 180, Width / (float)Height, .1f, 4096);
            }
            try
            {
                foreach (var camera in new[] { (0f, 0f, 0f, 85f), (.6f, 1.2f, 0f, 85f), (-1.1f, -2f, .2f, 40f), (1.2f, 2.8f, -.5f, 130f), (-2f, .9f, .1f, 85f), (1.5f, -3f, -.4f, 85f) })
                foreach (var factor in new[] { 0f, .2f, .5f, 1f })
                foreach (var half in new[] { 0, 1 })
                {
                    Camera(camera.Item1, camera.Item2, camera.Item3, camera.Item4);
                    day = factor; daytime = half == 0 ? factor : 2 - factor;
                    quality.Add(Check($"camera-{camera}-day-{day}-time-{daytime}", 1, false));
                    if (factor != .5f || half != 0 || Environment.GetEnvironmentVariable("HEDRA_GL_SKY_QUALITY_ONLY") == "1") continue;
                    var cpu = new[] { new double[21], new double[21] }; var gpu = new[] { new double[21], new double[21] };
                    var completed = new[] { new double[21], new double[21] }; var query = Gl.GenQuery();
                    for (var sample = -8; sample < 21; sample++)
                    for (var order = 0; order < 2; order++)
                    {
                        var variant = (sample + 8 + order) % 2; Gl.Finish(); var start = Stopwatch.GetTimestamp();
                        Gl.BeginQuery(QueryTarget.TimeElapsed, query); for (var repeat = 0; repeat < 16; repeat++) Draw(variant); Gl.EndQuery(QueryTarget.TimeElapsed);
                        var submitted = Stopwatch.GetTimestamp(); Gl.Finish(); var end = Stopwatch.GetTimestamp();
                        Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                        if (sample >= 0)
                        {
                            cpu[variant][sample] = (submitted - start) * 1000.0 / Stopwatch.Frequency / 16;
                            gpu[variant][sample] = ns / 1_000_000.0 / 16;
                            completed[variant][sample] = (end - start) * 1000.0 / Stopwatch.Frequency / 16;
                        }
                    }
                    foreach (var values in cpu.Concat(gpu).Concat(completed)) System.Array.Sort(values);
                    var measurement = new { pitch, yaw = camera.Item2, fov = camera.Item4, samples = 21, drawsPerSample = 16,
                        previousCpuMs = cpu[0][10], currentCpuMs = cpu[1][10], previousGpuMs = gpu[0][10], currentGpuMs = gpu[1][10],
                        previousCompletedMs = completed[0][10], currentCompletedMs = completed[1][10] };
                    timings.Add(measurement); Console.WriteLine("SKY_COMPOSITE_TIMING " + JsonSerializer.Serialize(measurement)); Gl.DeleteQuery(query);
                }
                void Fallback(string Name, Action Setup, Action Restore)
                {
                    Camera(.3f, .8f, 0, 85); day = daytime = .5f;
                    Setup(); try { fallbackReports.Add(Check(Name, sky.Enabled ? 3 : 0, true)); } finally { Restore(); }
                }
                Fallback("orthographic", () => Culling.ProjectionMatrix = Matrix4x4.CreateOrthographic(12, 9, .1f, 100), () => { });
                Fallback("off-axis", () => Culling.ProjectionMatrix.M31 = .1f, () => { });
                Fallback("near-plane", () => Culling.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(1, Width / (float)Height, 20, 100), () => { });
                Fallback("far-plane", () => Culling.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(1, Width / (float)Height, .1f, 2), () => { });
                Fallback("scaled-view", () => Culling.ModelViewMatrix *= Matrix4x4.CreateScale(1.2f), () => { });
                Fallback("HDR-gradient", () => sky.TopColor = new Vector4(2, .3f, .4f, 1), () => sky.TopColor = new Vector4(.22f, .42f, .65f, 1));
                Fallback("extra-bright-day", () => day = 1.1f, () => { });
                Fallback("extended-daytime", () => daytime = 3, () => { });
                Fallback("negative-height", () => pitch = 5, () => { });
                Fallback("SSAO-off", () => GameSettings.SSAO = false, () => GameSettings.SSAO = true);
                Fallback("custom-blend", () => Gl.BlendEquation(GLEnum.FuncSubtract), () => Renderer.BlendEquation(EngineGl.BlendEquationMode.FuncAdd));
                Fallback("disabled", () => sky.Enabled = false, () => sky.Enabled = true);
                foreach (var format in new[] { EngineGl.PixelInternalFormat.Rgba8, EngineGl.PixelInternalFormat.Rgba16f, EngineGl.PixelInternalFormat.Rgba32f })
                {
                    using var target = new FBO(Width, Height, Format: format, Depth: false);
                    Fallback("custom-target-" + format, () => alternate = target, () => alternate = null);
                }
                var composite = typeof(Sky).GetField("_composite", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sky);
                Require(composite != null, "Production composite path was never selected");
                var shader = (Shader)composite.GetType().GetField("_shader", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(composite);
                var program = (uint)shader.ShaderId;
                Require(Gl.IsProgram(program) && cubeIds.All(Gl.IsTexture) && arrayIds.All(Gl.IsVertexArray), "Sky native resources missing");
                Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, 0);
                disposeResources.Invoke(null, null); sky.Dispose(); sky.Dispose(); Executer.Update(); Gl.Finish();
                Require(!Gl.IsProgram(program) && !cubeIds.Any(Gl.IsTexture) && !arrayIds.Any(Gl.IsVertexArray) && VBOCache.CachedVBOs == cachedBuffersBefore,
                    "Sky disposal retained owned native resources");
                Require(Gl.GetError() == GLEnum.NoError, "Sky composition check produced a GL error");
                File.WriteAllText(Path.Combine(Validation, "sky-fusion-trial.json"), JsonSerializer.Serialize(new {
                    width = Width, height = Height, runtime = Environment.Version.ToString(), concurrentGamePids,
                    quality, timings, fallbacks = fallbackReports,
                    resources = new { ownedPrograms = 1, ownedCubemaps = 2, ownedVertexArrays = 2, sharedBufferReferencesReleased = true, emptyShutdownCreatesNoAssets = true, shutdownRegistry = true, duplicateDispose = true, liveAfterDispose = 0 },
                    scope = "Actual production Sky renderer with fixed camera, pitch and time inputs. Native HDR/G-buffer and final postprocessing comparisons. Timings cover sky drawing only, using batches of sixteen draws per query to reduce timer noise; concurrent game processes share the GPU. No gameplay FPS or whole-game speedup is measured."
                }, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("SKY_COMPOSITE_PASS quality=" + quality.Count + " fallbacks=" + fallbackReports.Count + " liveOwnedResources=0");
            }
            finally
            {
                Renderer.Provider = provider; sky.Dispose(); Executer.Update();
                Renderer.Provider = (IGLProvider)(object)Forwarding;
            }
        }
    }
}
