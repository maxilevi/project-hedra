using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Silk.NET.OpenGL;

namespace HedraTests.Rendering
{
    // Frozen terrain fragment shaders isolate the accepted zero-fade change.
    // GroupedShadowShaderTest checks the current production filter. Three floating-point
    // render targets. No game, window, asset provider, or global Renderer state.
    [NonParallelizable]
    public unsafe class TerrainShadowShaderTest
    {
        private const string VertexSource = @"#version 330 core
uniform float Fade;
uniform float Quality;
uniform float Enabled;
uniform int Mixed;
out float Config;
out vec4 raw_color, InPos, InNorm, Coords;
out float Visibility, DitherVisibility, NoiseScaling, use_shadows, shadow_quality;
out vec3 base_vertex_position, worldColor, unitToLight;
out float pass_height;
out vec4 pass_botColor, pass_topColor;
void main() {
    vec2 corners[6] = vec2[](vec2(0,0),vec2(1,0),vec2(0,1),vec2(0,1),vec2(1,0),vec2(1,1));
    vec2 p = corners[gl_VertexID];
    float fade = Fade;
    if (Mixed != 0) {
        fade = gl_InstanceID < 4 ? 0.0 : gl_InstanceID < 6 ? p.x : 1.0;
    }
    p.x = (p.x + gl_InstanceID) / 8.0;
    if (Mixed != 0) p.x = pow(p.x, 1.13); // Put fade boundaries inside fragment quads.
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
    Config = 0.0; raw_color = vec4(0.25,0.5,0.75,1.0);
    InPos = vec4(p * 4.0,0.2,1.0); InNorm = vec4(0,1,0,1);
    Coords = vec4(p * 1.8 - 0.9, p.y * 0.6, fade);
    Visibility = 0.83; DitherVisibility = 0.7; NoiseScaling = 0.5;
    base_vertex_position = InPos.xyz; worldColor = vec3(0.15,0.25,0.3);
    unitToLight = normalize(vec3(0.3,0.7,0.2));
    use_shadows = Enabled; shadow_quality = Quality;
    pass_height = 512.0; pass_botColor = vec4(0.1,0.3,0.6,1); pass_topColor = vec4(0.6,0.7,0.9,1);
}";

        [Test]
        public void ShadowFadePreservesAllTerrainRenderTargets()
        {
            RequireGl("HEDRA_GL_SHADOW_CHECK");
            using var fixture = new DrawFixture(128);
            var unshadowed = fixture.Read(0, 0, 3, 1, false, false);
            var shadowed = fixture.Read(0, 1, 3, 1, false, false);
            Assert.IsTrue(unshadowed.All(float.IsFinite), "Reference output must be finite");
            Assert.IsTrue(unshadowed.Take(128 * 128 * 4).All(value => value >= 0), "All color pixels must be drawn");
            Assert.IsFalse(unshadowed.SequenceEqual(shadowed), "Reference shadows must affect the rendered image");
            var scenarios = 0;
            foreach (var quality in new[] { 1f, 2f, 3f })
            foreach (var enabled in new[] { 0f, 1f })
            foreach (var dither in new[] { false, true })
            foreach (var fade in new[] { 0f, float.Epsilon, 0.000001f, 0.25f, 0.5f, 1f, -1f })
            {
                var expected = fixture.Read(0, fade, quality, enabled, dither, false);
                var actual = fixture.Read(1, fade, quality, enabled, dither, false);
                AssertBits(expected, actual, $"q={quality} enabled={enabled} dither={dither} fade={fade}");
                scenarios++;
            }
            foreach (var quality in new[] { 1f, 2f, 3f })
            {
                var expected = fixture.Read(0, 0, quality, 1, false, true);
                var actual = fixture.Read(1, 0, quality, 1, false, true);
                AssertBits(expected, actual, $"mixed fade q={quality}");
                scenarios++;
            }
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"GL_SHADOW_CHECK scenarios={scenarios} attachments=3 identical_bits=true renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        [TestCase(1, 0, false)]
        [TestCase(3, 0, false)]
        [TestCase(3, 1, false)]
        [TestCase(3, 0, true)]
        public void MeasureTerrainShadowFragmentPass(int Quality, int Fade, bool Mixed)
        {
            RequireGl("HEDRA_GL_SHADOW_BENCHMARK");
            using var fixture = new DrawFixture(1024, Quality == 1 ? 1024 : 4096);
            var samples = new[] { new double[15], new double[15] };
            const int draws = 8;
            for (var iteration = -6; iteration < 15; iteration++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (iteration & 1) == 0 ? order : 1 - order;
                fixture.Configure(variant, Fade, Quality, 1, false, Mixed);
                fixture.Gl.Finish();
                var gpuMilliseconds = 0.0;
                for (var draw = 0; draw < draws; draw++) gpuMilliseconds += fixture.MeasureDraw();
                Assert.Greater(gpuMilliseconds, 0, "Driver must supply elapsed GPU time");
                if (iteration >= 0) samples[variant][iteration] = gpuMilliseconds / draws;
            }
            Array.Sort(samples[0]); Array.Sort(samples[1]);
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"GL_SHADOW_BENCH quality={Quality} fade={Fade} mixed={Mixed} pixels=1048576 attachments=3 completed_draws_per_sample={draws} original_gpu_ms={samples[0][7]:F4} optimized_gpu_ms={samples[1][7]:F4} renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        private static void RequireGl(string Variable)
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1") Assert.Ignore("Opt-in windowless terrain shader check/benchmark");
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("CGL requires macOS");
        }

        private static void AssertBits(float[] Expected, float[] Actual, string Scenario)
        {
            for (var i = 0; i < Expected.Length; i++)
                if (BitConverter.SingleToInt32Bits(Expected[i]) != BitConverter.SingleToInt32Bits(Actual[i]))
                    Assert.Fail($"{Scenario}: component {i}: expected {Expected[i]:R}, actual {Actual[i]:R}");
        }

        private sealed class DrawFixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new HeadlessOpenGLContext();
            private readonly uint[] _programs = new uint[2];
            private readonly uint[] _targets = new uint[3];
            private readonly uint _fbo, _vao, _lights, _shadow, _noise, _query;
            private readonly int _size;
            public GL Gl => _context.Api;

            public DrawFixture(int Size, int ShadowSize = 128)
            {
                _size = Size;
                var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
                while (root != null && !File.Exists(Path.Combine(root.FullName, "Hedra/Shaders/Static.frag"))) root = root.Parent;
                if (root == null) throw new DirectoryNotFoundException("Repository shader source directory");
                var shaders = Path.Combine(root.FullName, "Hedra/Shaders");
                string Expand(string source) => Regex.Replace(source, "!include<\"([^\"]+)\">", match =>
                    Expand(File.ReadAllText(Path.Combine(shaders, match.Groups[1].Value))));
                var sources = new[] {
                    File.ReadAllText(Path.Combine(root.FullName, "HedraTests/Rendering/Fixtures/Static-before-shadow-fade.frag")),
                    File.ReadAllText(Path.Combine(root.FullName, "HedraTests/Rendering/Fixtures/Static-before-grouped-shadows.frag")) };
                float* identity = stackalloc float[16] { 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1 };
                for (var i = 0; i < 2; i++)
                {
                    var fragment = Expand(sources[i]).Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;");
                    _programs[i] = Link(VertexSource, fragment);
                    if (i == 1)
                    {
                        var actualVertex = Expand(File.ReadAllText(Path.Combine(shaders, "Static.vert")))
                            .Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;\nuniform mat4 _modelViewProjectionMatrix;");
                        var actualProgram = Link(actualVertex, fragment);
                        Gl.DeleteProgram(actualProgram); // Also verify the production vertex/fragment interface.
                    }
                    Gl.UseProgram(_programs[i]);
                    Gl.Uniform1(Gl.GetUniformLocation(_programs[i], "ShadowTex"), 0);
                    Gl.Uniform1(Gl.GetUniformLocation(_programs[i], "noiseTexture"), 1);
                    Gl.UniformMatrix4(Gl.GetUniformLocation(_programs[i], "_modelViewMatrix"), 1, false, identity);
                    Gl.UniformBlockBinding(_programs[i], Gl.GetUniformBlockIndex(_programs[i], "LightSettings"), 0);
                }
                _lights = Gl.GenBuffer();
                Gl.BindBuffer(BufferTargetARB.UniformBuffer, _lights);
                var lights = new float[272];
                lights[0] = 1; lights[1] = 2; lights[2] = 1;
                lights[4] = .4f; lights[5] = .3f; lights[6] = .2f; lights[7] = 8;
                lights[256] = BitConverter.Int32BitsToSingle(1);
                lights[260] = 10; lights[261] = 20; lights[262] = 30;
                lights[264] = .8f; lights[265] = .9f; lights[266] = 1;
                fixed (float* data = lights) Gl.BufferData(BufferTargetARB.UniformBuffer, (nuint)(lights.Length * 4), data, BufferUsageARB.StaticDraw);
                Gl.BindBufferBase(BufferTargetARB.UniformBuffer, 0, _lights);

                _shadow = Gl.GenTexture(); Gl.ActiveTexture(TextureUnit.Texture0);
                Gl.BindTexture(TextureTarget.Texture2D, _shadow);
                var depths = Enumerable.Range(0, ShadowSize * ShadowSize).Select(i => ((i / ShadowSize / 7 + i % ShadowSize / 9) & 1) == 0 ? .25f : .75f).ToArray();
                fixed (float* data = depths) Gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent16, (uint)ShadowSize, (uint)ShadowSize, 0, PixelFormat.DepthComponent, PixelType.Float, data);
                Parameters(TextureTarget.Texture2D);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, (int)GLEnum.CompareRefToTexture);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareFunc, (int)GLEnum.Lequal);
                _noise = Gl.GenTexture(); Gl.ActiveTexture(TextureUnit.Texture1);
                Gl.BindTexture(TextureTarget.Texture3D, _noise);
                var noise = Enumerable.Range(0, 8 * 8 * 8).Select(i => (i % 17) / 17f).ToArray();
                fixed (float* data = noise) Gl.TexImage3D(TextureTarget.Texture3D, 0, InternalFormat.R32f, 8, 8, 8, 0, PixelFormat.Red, PixelType.Float, data);
                Parameters(TextureTarget.Texture3D);
                Gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, (int)GLEnum.Repeat);

                _fbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
                Gl.ActiveTexture(TextureUnit.Texture2);
                for (var i = 0; i < 3; i++)
                {
                    _targets[i] = Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, _targets[i]);
                    Gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba32f, (uint)Size, (uint)Size, 0, PixelFormat.Rgba, PixelType.Float, null);
                    Parameters(TextureTarget.Texture2D);
                    Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0 + i, TextureTarget.Texture2D, _targets[i], 0);
                }
                GLEnum* buffers = stackalloc GLEnum[3] { GLEnum.ColorAttachment0, GLEnum.ColorAttachment1, GLEnum.ColorAttachment2 };
                Gl.DrawBuffers(3, buffers);
                Assert.AreEqual(GLEnum.FramebufferComplete, Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao);
                _query = Gl.GenQuery();
                Gl.Viewport(0, 0, (uint)Size, (uint)Size);
                Assert.AreEqual(GLEnum.NoError, Gl.GetError());
            }

            private void Parameters(TextureTarget Target)
            {
                Gl.TexParameter(Target, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                Gl.TexParameter(Target, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
                Gl.TexParameter(Target, TextureParameterName.TextureWrapS, (int)GLEnum.Repeat);
                Gl.TexParameter(Target, TextureParameterName.TextureWrapT, (int)GLEnum.Repeat);
            }

            public void Configure(int Variant, float Fade, float Quality, float Enabled, bool Dither, bool Mixed)
            {
                var program = _programs[Variant]; Gl.UseProgram(program);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Fade"), Fade);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Quality"), Quality);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Enabled"), Enabled);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Dither"), Dither ? 1 : 0);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Mixed"), Mixed ? 1 : 0);
            }

            public void Draw() => Gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, 8);

            public double MeasureDraw()
            {
                Gl.BeginQuery(QueryTarget.TimeElapsed, _query);
                Draw();
                Gl.EndQuery(QueryTarget.TimeElapsed);
                // Read each completed draw before submitting the next; avoids
                // a tile renderer discarding overwritten draws within a batch.
                Gl.GetQueryObject(_query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                return nanoseconds / 1000000.0;
            }

            public float[] Read(int Variant, float Fade, float Quality, float Enabled, bool Dither, bool Mixed)
            {
                Configure(Variant, Fade, Quality, Enabled, Dither, Mixed);
                Gl.ClearColor(-1, -1, -1, -1); Gl.Clear(ClearBufferMask.ColorBufferBit); Draw();
                var values = new float[_size * _size * 4 * 3];
                fixed (float* data = values)
                for (var i = 0; i < 3; i++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + i);
                    Gl.ReadPixels(0, 0, (uint)_size, (uint)_size, PixelFormat.Rgba, PixelType.Float, data + i * _size * _size * 4);
                }
                return values;
            }

            private uint Link(string Vertex, string Fragment)
            {
                uint Compile(ShaderType type, string source)
                {
                    var shader = Gl.CreateShader(type); Gl.ShaderSource(shader, source); Gl.CompileShader(shader);
                    Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var status);
                    Assert.AreEqual(1, status, Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vert = Compile(ShaderType.VertexShader, Vertex);
                var frag = Compile(ShaderType.FragmentShader, Fragment);
                var program = Gl.CreateProgram(); Gl.AttachShader(program, vert); Gl.AttachShader(program, frag); Gl.LinkProgram(program);
                Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
                Assert.AreEqual(1, linked, Gl.GetProgramInfoLog(program));
                Gl.DeleteShader(vert); Gl.DeleteShader(frag); return program;
            }

            public void Dispose()
            {
                Gl.UseProgram(0);
                foreach (var program in _programs) Gl.DeleteProgram(program);
                foreach (var target in _targets) Gl.DeleteTexture(target);
                Gl.DeleteTexture(_shadow); Gl.DeleteTexture(_noise);
                Gl.DeleteFramebuffer(_fbo); Gl.DeleteVertexArray(_vao); Gl.DeleteBuffer(_lights);
                Gl.DeleteQuery(_query);
                _context.Dispose();
            }
        }
    }
}
