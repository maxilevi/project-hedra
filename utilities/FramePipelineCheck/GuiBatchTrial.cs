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
using Hedra.Engine.Rendering.UI;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace FramePipelineCheck
{
    public static unsafe partial class Program
    {
        private sealed class GuiTrialGl : GLProvider, IGLProvider
        {
            public uint Screen;
            public new void BindFramebuffer(EngineGl.FramebufferTarget Target, uint Framebuffer) => base.BindFramebuffer(Target, Framebuffer == 0 ? Screen : Framebuffer);
        }

        private sealed class GuiTrialRenderable : IRenderable
        {
            public Action Render;
            public void Draw() => Render();
        }

        private sealed class GuiTrialTexture : GUITexture
        {
            public GuiTrialTexture(uint Id, Vector2 Scale, Vector2 Position) : base(Id, Scale, Position) { }
        }

        private static void CheckGuiBatchTrial(GL Gl, uint Screen, string Validation, RedirectingGl Forwarding)
        {
            var filter = Environment.GetEnvironmentVariable("HEDRA_GL_GUI_FILTER");
            var images = new uint[48]; var data = new byte[64 * 64 * 4]; var random = new Random(613);
            for (var image = 0; image < images.Length; image++)
            {
                for (var i = 0; i < data.Length; i += 4)
                {
                    data[i] = (byte)random.Next(256); data[i + 1] = (byte)(i / 4 % 64 * 4);
                    data[i + 2] = (byte)(i / 256 * 4); data[i + 3] = (byte)(image % 4 == 0 ? random.Next(256) : 255);
                }
                images[image] = Gl.GenTexture(); Gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, images[image]);
                fixed (byte* p = data) Gl.TexImage2D(Silk.NET.OpenGL.TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 64, 64, 0, Silk.NET.OpenGL.PixelFormat.Rgba, Silk.NET.OpenGL.PixelType.UnsignedByte, p);
                var filtering = filter == "linear" ? 1 : filter == "nearest" ? 0 : filter == "mipmap" ? 2 : image % 3;
                Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMinFilter,
                    (int)(filtering == 0 ? GLEnum.Nearest : filtering == 1 ? GLEnum.Linear : GLEnum.LinearMipmapLinear));
                Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMagFilter,
                    (int)(filtering == 0 ? GLEnum.Nearest : GLEnum.Linear));
                Gl.GenerateMipmap(Silk.NET.OpenGL.TextureTarget.Texture2D);
                TextureRegistry.Add(images[image], "GuiBatchTrial/" + image,
                    filtering == 0 ? EngineGl.TextureMinFilter.Nearest : filtering == 1 ? EngineGl.TextureMinFilter.Linear : (EngineGl.TextureMinFilter)GLEnum.LinearMipmapLinear,
                    filtering == 0 ? EngineGl.TextureMagFilter.Nearest : EngineGl.TextureMagFilter.Linear,
                    EngineGl.TextureWrapMode.Repeat);
            }
            var nativeProvider = (GuiTrialGl)FormatterServices.GetUninitializedObject(typeof(GuiTrialGl));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(nativeProvider, Gl);
            nativeProvider.Screen = Screen; Renderer.Provider = nativeProvider;
            var sharedTexture = Gl.GenTexture(); Gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, sharedTexture);
            Gl.TexImage2D(Silk.NET.OpenGL.TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 64, 64, 0, Silk.NET.OpenGL.PixelFormat.Rgba, Silk.NET.OpenGL.PixelType.UnsignedByte, null);
            Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
            Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
            var sharedFbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(Silk.NET.OpenGL.FramebufferTarget.Framebuffer, sharedFbo);
            Gl.FramebufferTexture2D(Silk.NET.OpenGL.FramebufferTarget.Framebuffer, Silk.NET.OpenGL.FramebufferAttachment.ColorAttachment0, Silk.NET.OpenGL.TextureTarget.Texture2D, sharedTexture, 0);
            Gl.DrawBuffer(Silk.NET.OpenGL.DrawBufferMode.ColorAttachment0);
            Require(Gl.CheckFramebufferStatus(Silk.NET.OpenGL.FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete, "Shared preview framebuffer incomplete");
            var sprites = new List<GUITexture>(); var records = new List<object>(); var quality = new List<object>();
            var concurrentGamePids = Process.GetProcessesByName("Hedra").Select(process => process.Id).ToArray();
            var loadUniforms = (Action<GUITexture, Hedra.Engine.Rendering.Core.Shader>)typeof(GUIRenderer)
                .GetMethod("LoadTextureUniforms", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Action<GUITexture, Hedra.Engine.Rendering.Core.Shader>));
            var draws = 0;
            byte[] State()
            {
                using var bytes = new MemoryStream();
                using var writer = new BinaryWriter(bytes);
                Gl.GetInteger(Silk.NET.OpenGL.GetPName.ActiveTexture, out int active); writer.Write(active);
                Gl.GetInteger(Silk.NET.OpenGL.GetPName.CurrentProgram, out int program); writer.Write(program);
                Gl.GetInteger(Silk.NET.OpenGL.GetPName.VertexArrayBinding, out int array); writer.Write(array);
                writer.Write(Gl.IsEnabled(Silk.NET.OpenGL.EnableCap.Blend));
                writer.Write(Gl.IsEnabled(Silk.NET.OpenGL.EnableCap.DepthTest));
                writer.Write(Gl.IsEnabled(Silk.NET.OpenGL.EnableCap.CullFace));
                for (var i = 0; i < 8; i++)
                {
                    Gl.ActiveTexture((Silk.NET.OpenGL.TextureUnit)((uint)Silk.NET.OpenGL.TextureUnit.Texture0 + i));
                    Gl.GetInteger(Silk.NET.OpenGL.GetPName.TextureBinding2D, out int texture); writer.Write(texture);
                }
                Gl.ActiveTexture((Silk.NET.OpenGL.TextureUnit)active);
                foreach (var name in new[] { "Texture", "Background", "Mask", "Scale", "Position", "Flipped", "Opacity", "Grayscale", "Tint", "Rotation", "UseMask" })
                {
                    var count = name == "Rotation" ? 16 : name == "Tint" ? 4 : name == "Scale" || name == "Position" ? 2 : 1;
                    var values = new float[count];
                    fixed (float* p = values) Gl.GetUniform((uint)GUIRenderer.Shader.ShaderId,
                        Gl.GetUniformLocation((uint)GUIRenderer.Shader.ShaderId, name), p);
                    foreach (var value in values) writer.Write(value);
                }
                return bytes.ToArray();
            }
            void SeedState()
            {
                GUIRenderer.Shader.Bind(); GUIRenderer.Shader.SetUniform("Mask", 2);
                loadUniforms(sprites[0], GUIRenderer.Shader); GUIRenderer.Shader.Unbind();
                for (var i = 2; i < 8; i++)
                {
                    Renderer.ActiveTexture((EngineGl.TextureUnit)((uint)EngineGl.TextureUnit.Texture0 + i));
                    Renderer.BindTexture(EngineGl.TextureTarget.Texture2D, images[40 + i]);
                }
                Renderer.ActiveTexture(EngineGl.TextureUnit.Texture0);
            }
            var callbackStates = new List<byte[]>(); var checkState = false;
            void Draw(int Variant)
            {
                Gl.BindFramebuffer(Silk.NET.OpenGL.FramebufferTarget.Framebuffer, Screen);
                Gl.ClearColor(.1f, .15f, .2f, .25f); Gl.Clear(Silk.NET.OpenGL.ClearBufferMask.ColorBufferBit);
                DrawManager.UIRenderer.BatchTextures = Variant == 1;
                DrawManager.UIRenderer.Draw(); draws = DrawManager.UIRenderer.DrawCount;
            }
            try
            {
                var cases = new List<(int Population, int Pattern, bool Benchmark)>();
                foreach (var population in new[] { 32, 128, 512 })
                    for (var pattern = 0; pattern < 4; pattern++) cases.Add((population, pattern, true));
                cases.Add((128, 4, false)); // Repeated textures reach the 32-instance limit.
                cases.Add((128, 5, false)); // Signed scales, angle threshold, and a fitted interface.
                cases.Add((1, 0, false));
                foreach (var test in cases)
                {
                    var population = test.Population; var pattern = test.Pattern;
                    {
                        GameSettings.SurfaceWidth = pattern == 5 ? 1000 : Width;
                        GameSettings.SurfaceHeight = pattern == 5 ? 1000 : Height;
                        foreach (var sprite in sprites) { DrawManager.UIRenderer.Remove(sprite); sprite.Dispose(); } sprites.Clear();
                        for (var i = 0; i < population; i++)
                        {
                            var simple = pattern == 0 || pattern == 4;
                            var sprite = new GUITexture(images[pattern == 4 ? i % 2 * 3 + 1 : i % images.Length],
                                pattern == 2 ? new Vector2(.17f, .12f) : new Vector2(.045f, .035f),
                                new Vector2(-.9f + i % 16 * .12f, -.8f + i / 16 % 16 * .1f)) {
                                Enabled = true, Flipped = i % 2 == 0, Opacity = i % 3 == 0 ? .4f : 1f,
                                Angle = simple ? 0 : pattern == 5 ? new[] { -.05f, -.049f, .049f, .05f, 73f }[i % 5] : i % 4 * 13,
                                Grayscale = !simple && i % 3 == 0,
                                Tint = new Vector4(.2f, .5f, .7f, .8f),
                                BackGroundId = simple || i % 4 != 0 ? 0 : images[(i + 3) % images.Length],
                                MaskId = simple || i % 5 != 0 ? 0 : images[(i + 7) % images.Length]
                            };
                            if (pattern == 5) sprite.Scale *= new Vector2(i % 2 == 0 ? -1 : 1, i % 3 == 0 ? -1 : 1);
                            if (pattern == 3 && i % 11 == 0)
                            {
                                var index = i;
                                sprite.IdPointer = () => {
                                    Require(Renderer.ShaderBound == (uint)GUIRenderer.Shader.ShaderId, "Callback must see the legacy GUI program");
                                    if (checkState) callbackStates.Add(State());
                                    Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, sharedFbo);
                                    Renderer.ClearColor(new Vector4((index % 17) / 17f, .2f, .8f, .6f));
                                    Renderer.Clear(EngineGl.ClearBufferMask.ColorBufferBit);
                                    Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, 0);
                                    Renderer.Viewport(0, 0, Width, Height);
                                    return sharedTexture;
                                };
                            }
                            sprites.Add(sprite); DrawManager.UIRenderer.Add(sprite);
                        }
                        checkState = true; callbackStates.Clear(); SeedState(); Draw(0);
                        var expected = Read(Gl, Screen); var expectedState = State(); var expectedCallbacks = callbackStates.ToArray();
                        callbackStates.Clear(); SeedState(); Draw(1);
                        var actual = Read(Gl, Screen); var actualState = State(); checkState = false;
                        Require(expectedState.SequenceEqual(actualState), "GUI batching changed final driver state or legacy uniforms");
                        Require(expectedCallbacks.Length == callbackStates.Count && expectedCallbacks.Zip(callbackStates)
                            .All(pair => pair.First.SequenceEqual(pair.Second)), "GUI batching changed state visible to a preview callback");
                        double squared = 0, absolute = 0; var maximum = 0f; var changed = 0;
                        for (var i = 0; i < actual.Length; i++)
                        {
                            Require(float.IsFinite(actual[i]), "Nonfinite batched UI output");
                            var error = Math.Abs(expected[i] - actual[i]); maximum = Math.Max(maximum, error);
                            squared += error * error; absolute += error; if (error != 0) changed++;
                        }
                        var rms = Math.Sqrt(squared / actual.Length); var mean = absolute / actual.Length;
                        Console.WriteLine($"GUI_BATCH_IMAGE count={population} pattern={pattern} max={maximum:R} rms={rms:R} mean={mean:R} changed={changed} draws={draws}");
                        Require(maximum <= 1f/255+.000001f && rms <= 1.0/4096 && mean <= .00001, "Batched UI exceeds frame quality bounds");
                        if (pattern == 4) Require(draws == (filter == "nearest" || filter == "mipmap" ? 128 : 4),
                            "Repeated textures must exercise either the 32-instance boundary or the filtering fallback");
                        if (pattern == 2 && .17f * .12f * Width * Height > 16384)
                            Require(draws == population, "Large images must retain the original shader and draws");
                        quality.Add(new { population, pattern, maximum, rms, mean, changed, draws,
                            callbackStates = callbackStates.Count, exactFinalDriverState = true, exactCallbackState = true });
                        if (!test.Benchmark || Environment.GetEnvironmentVariable("HEDRA_GL_GUI_QUALITY_ONLY") == "1") continue;
                        Renderer.Provider = nativeProvider;
                        var cpu = new[] { new double[21], new double[21] }; var gpu = new[] { new double[21], new double[21] };
                        var complete = new[] { new double[21], new double[21] }; var query = Gl.GenQuery(); var calls = new int[2];
                        for (var sample = -8; sample < 21; sample++)
                        for (var order = 0; order < 2; order++)
                        {
                            var variant = (sample + 8 + order) % 2; Gl.Finish(); var start = Stopwatch.GetTimestamp();
                            Gl.BeginQuery(Silk.NET.OpenGL.QueryTarget.TimeElapsed, query); Draw(variant); Gl.EndQuery(Silk.NET.OpenGL.QueryTarget.TimeElapsed);
                            var submitted = Stopwatch.GetTimestamp(); Gl.Finish(); var end = Stopwatch.GetTimestamp();
                            Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong ns);
                            if (sample >= 0) { cpu[variant][sample] = (submitted-start)*1000.0/Stopwatch.Frequency; complete[variant][sample]=(end-start)*1000.0/Stopwatch.Frequency; gpu[variant][sample]=ns/1_000_000.0; calls[variant]=draws; }
                        }
                        Gl.DeleteQuery(query);
                        foreach (var a in cpu.Concat(gpu).Concat(complete)) Array.Sort(a);
                        var report = new { population, pattern, maximum, rms, mean, previousCpuMs=cpu[0][10], currentCpuMs=cpu[1][10], previousGpuMs=gpu[0][10], currentGpuMs=gpu[1][10], previousCompleteMs=complete[0][10], currentCompleteMs=complete[1][10], previousDraws=calls[0], currentDraws=calls[1] };
                        records.Add(report); Console.WriteLine("GUI_BATCH_RESULT " + JsonSerializer.Serialize(report));
                    }
                }
                foreach (var sprite in sprites) { DrawManager.UIRenderer.Remove(sprite); sprite.Dispose(); } sprites.Clear();
                // Ensure the fallback/state probe also creates real batches when
                // an individual filtering mode was selected for the image probe.
                Gl.BindTexture(Silk.NET.OpenGL.TextureTarget.Texture2D, images[1]);
                Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                Gl.TexParameter(Silk.NET.OpenGL.TextureTarget.Texture2D, Silk.NET.OpenGL.TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
                TextureRegistry.Unregister(images[1]);
                TextureRegistry.Add(images[1], "GuiBatchTrial/1", EngineGl.TextureMinFilter.Linear, EngineGl.TextureMagFilter.Linear, EngineGl.TextureWrapMode.Repeat);
                var callbackOrder = new List<int>();
                for (var i = 0; i < 128; i++)
                {
                    var scale = new Vector2(.04f, .03f); var position = new Vector2(-.9f + i % 16 * .12f, -.8f + i / 16 * .1f);
                    GUITexture sprite = i == 17 ? new GuiTrialTexture(images[1], scale, position) : new GUITexture(images[1], scale, position);
                    sprite.Enabled = true;
                    if (i == 64) sprite.IdPointer = () => { callbackOrder.Add(1); return images[1]; };
                    sprites.Add(sprite); DrawManager.UIRenderer.Add(sprite);
                }
                var before = new GuiTrialRenderable { Render = () => callbackOrder.Add(0) };
                var after = new GuiTrialRenderable { Render = () => callbackOrder.Add(2) };
                DrawManager.UIRenderer.Add(before, DrawOrder.Before); DrawManager.UIRenderer.Add(after, DrawOrder.After);
                try
                {
                    SeedState(); Draw(0); var expected = Read(Gl, Screen);
                    Require(callbackOrder.SequenceEqual(new[] { 0, 1, 2 }), "Legacy GUI callback order changed"); callbackOrder.Clear();
                    SeedState(); Draw(1); var actual = Read(Gl, Screen);
                    Require(callbackOrder.SequenceEqual(new[] { 0, 1, 2 }), "Batched GUI callback order changed");
                    Require(expected.SequenceEqual(actual), "GUI subclass/callback barriers changed pixels");
                    var originalShader = GUIRenderer.Shader;
                    using (var custom = Hedra.Engine.Rendering.Core.Shader.Build("Shaders/GUI.vert", "Shaders/GUI.frag"))
                    {
                        GUIRenderer.Shader = custom;
                        try
                        {
                            SeedState(); Draw(1);
                            Require(draws == 128 && expected.SequenceEqual(Read(Gl, Screen)), "Custom GUI shader must retain individual draws");
                        }
                        finally { GUIRenderer.Shader = originalShader; }
                    }
                    TextureRegistry.Unregister(images[1]);
                    SeedState(); Draw(1);
                    Require(draws == 128 && expected.SequenceEqual(Read(Gl, Screen)), "Unknown texture filtering must retain individual draws");
                    TextureRegistry.Add(images[1], "GuiBatchTrial/1", EngineGl.TextureMinFilter.Linear, EngineGl.TextureMagFilter.Linear, EngineGl.TextureWrapMode.Repeat);
                    Renderer.Provider = (IGLProvider)(object)Forwarding;
                    SeedState(); Draw(1);
                    Require(draws == 128 && expected.SequenceEqual(Read(Gl, Screen)), "Provider without matrix-array support must retain individual draws");
                    Renderer.Provider = nativeProvider;
                    Console.WriteLine("GUI_BATCH_FALLBACK_PASS customShader=true provider=true unknownTexture=true subclass=true renderableOrder=true");
                }
                finally
                {
                    Renderer.Provider = nativeProvider;
                    DrawManager.UIRenderer.Remove(before); DrawManager.UIRenderer.Remove(after);
                }
                var batch = typeof(GUIRenderer).GetField("_batch", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(DrawManager.UIRenderer);
                var batchType = batch.GetType();
                var batchShader = (Hedra.Engine.Rendering.Core.Shader)batchType.GetField("_shader", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(batch);
                var batchVao = (VAO)batchType.GetField("_vao", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(batch);
                var batchVbo = (VBO)batchType.GetField("_vertices", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(batch);
                var programId = (uint)batchShader.ShaderId; var vaoId = batchVao.Id; var vboId = batchVbo.Id;
                Require(Gl.IsProgram(programId) && Gl.IsVertexArray(vaoId) && Gl.IsBuffer(vboId), "GUI batch native resources were not allocated");
                DrawManager.UIRenderer.Dispose(); DrawManager.UIRenderer.Dispose(); Executer.Update(); Gl.Finish();
                Require(!Gl.IsProgram(programId) && !Gl.IsVertexArray(vaoId) && !Gl.IsBuffer(vboId), "Disposed GUI batch retained native resources");
                Console.WriteLine("GUI_BATCH_RESOURCE_PASS program=1 vao=1 vbo=1 duplicateDispose=true");
                Require(Gl.GetError() == GLEnum.NoError, "GUI batch trial GL error");
                File.WriteAllText(Path.Combine(Validation,"gui-batch-trial.json"),JsonSerializer.Serialize(new {
                    width = Width, height = Height, runtime = Environment.Version.ToString(), filtering = filter ?? "mixed",
                    concurrentGamePids, quality, measurements = records,
                    fallbacks = new { customShader = true, provider = true, unknownTexture = true, subclass = true, renderableOrder = true },
                    resources = new { programs = 1, vertexArrays = 1, sharedVertexBuffers = 1, duplicateDispose = true, liveAfterDispose = 0 },
                    scope = "Actual GUIRenderer in a windowless native CGL context. Paired submission/GPU/completion timings cover UI drawing only. Concurrent game processes, when listed, share the GPU and limit performance interpretation. Does not measure gameplay FPS or whole-game speedup."
                },new JsonSerializerOptions { WriteIndented=true }));
            }
            finally
            {
                Renderer.Provider = (IGLProvider)(object)Forwarding;
                foreach (var sprite in sprites) { DrawManager.UIRenderer.Remove(sprite); sprite.Dispose(); }
                foreach (var texture in images) { TextureRegistry.Unregister(texture); Gl.DeleteTexture(texture); }
                Gl.DeleteFramebuffer(sharedFbo); Gl.DeleteTexture(sharedTexture);
                DrawManager.UIRenderer.BatchTextures = true;
            }
        }
    }
}
