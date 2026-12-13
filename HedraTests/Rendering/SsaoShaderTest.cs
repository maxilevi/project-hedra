using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Hedra.Engine.Management;
using NUnit.Framework;
using Silk.NET.OpenGL;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class SsaoShaderTest
    {
        [Test]
        public void BuiltAssetBundleContainsCurrentSsaoShaders()
        {
            var assets = new CompressedAssetProvider();
            assets.ReloadShaderSources();
            string Normalize(string source) => string.Join("\n", source.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
            foreach (var name in new[] { "SSAO-Depth.frag", "SSAO-Pass1.frag", "SSAO-Pass3.frag", "BlurFinal.frag",
                "UnderWater.vert", "UnderWater.frag", "Includes/CopyClamp.shader" })
            {
                var copied = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Shaders", name));
                Assert.AreEqual(Normalize(copied), Normalize(assets.ReadShader("Shaders/" + name)), name);
            }
        }

        [TestCase(1, 1)]
        [TestCase(3, 7)]
        [TestCase(128, 128)]
        [TestCase(129, 73)]
        [TestCase(1920, 1080)]
        [TestCase(1919, 1079)]
        public void GroupedFilterRetainsTheFourByFourFootprint(int Width, int Height)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height);
            var maximum = 0f; var scenarios = 0;
            foreach (var pattern in new[] { 0, 1, 2, 3 })
            {
                fixture.FillAo(pattern);
                var expected = fixture.ReadComposite(0);
                for (var variant = 1; variant < 3; variant++)
                {
                    var actual = fixture.ReadComposite(variant);
                    for (var i = 0; i < actual.Length; i++)
                    {
                        if (!float.IsFinite(actual[i])) Assert.Fail("Composite output must be finite");
                        maximum = Math.Max(maximum, Math.Abs(expected[i] - actual[i]));
                    }
                    scenarios++;
                }
            }
            Assert.LessOrEqual(maximum, 0.000001f, "Grouped linear filtering should differ only by floating-point rounding");
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"GL_SSAO_CHECK width={Width} height={Height} scenarios={scenarios} max_abs_error={maximum:R} renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        [TestCase(128, 128, 6)]
        [TestCase(129, 73, 6)]
        [TestCase(128, 128, 32)]
        [TestCase(128, 128, 128)]
        [TestCase(512, 512, 6)]
        public void SingleChannelAoRetainsEveryComputedValue(int Width, int Height, int Distance)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height, Distance);
            fixture.ComputeAo(0); fixture.ComputeAo(1);
            var expected = fixture.ReadAo(0); var actual = fixture.ReadAo(1);
            Assert.IsTrue(expected.All(float.IsFinite));
            Assert.IsTrue(expected.Any(value => value != expected[0]), "Fixture must exercise varying occlusion");
            for (var i = 0; i < expected.Length; i++)
                Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]));
            fixture.ComputeAo(2); actual = fixture.ReadAo(1);
            for (var i = 0; i < expected.Length; i++)
                Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]), "Depth sampling must preserve kernel results");
            fixture.ComputeAo(4); actual = fixture.ReadAo(1);
            for (var i = 0; i < expected.Length; i++)
                Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]), "Perspective specialization must preserve kernel values");
            TestContext.Progress.WriteLine($"GL_SSAO_CHANNEL_CHECK width={Width} height={Height} distance={Distance} identical_ao_bits=true renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        [Test]
        public void ScalarDepthFilteringMatchesPositionDepthAtSubpixelOffsets()
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(129, 73);
            foreach (var shift in new[] { Vector2.Zero, new Vector2(.5f), new Vector2(.13f, .77f),
                new Vector2(-1.5f, 2.25f), new Vector2(3.14159f, -1.732f), new Vector2(43, -91) })
            {
                var values = fixture.ProbeDepth(shift);
                for (var i = 0; i < values.Length; i += 4)
                    if (BitConverter.SingleToInt32Bits(values[i]) != BitConverter.SingleToInt32Bits(values[i + 1]))
                        Assert.Fail($"Scalar depth differs at pixel {i / 4}, phase {shift}: {values[i]:R} vs {values[i + 1]:R}");
            }
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
        }

        [TestCase(false, 6)]
        [TestCase(true, 6)]
        [TestCase(true, 32)]
        [TestCase(true, 128)]
        public void MeasureSsaoPasses(bool IncludeKernel, int Distance)
        {
            RequireGl("HEDRA_GL_SSAO_BENCHMARK");
            using var fixture = new Fixture(1920, 1080, Distance);
            fixture.FillAo(3);
            var elapsed = new[] { new double[15], new double[15], new double[15], new double[15] };
            var variants = IncludeKernel ? 4 : 3;
            for (var iteration = -6; iteration < 15; iteration++)
            for (var order = 0; order < variants; order++)
            {
                var variant = (order + iteration + 8) % variants;
                var total = 0.0;
                for (var draw = 0; draw < 4; draw++) total += fixture.Measure(variant, IncludeKernel);
                if (iteration >= 0) elapsed[variant][iteration] = total / 4;
            }
            foreach (var values in elapsed) Array.Sort(values);
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"GL_SSAO_BENCH pixels=2073600 include_kernel={IncludeKernel} distance={Distance} original_gpu_ms={elapsed[0][7]:F4} grouped_gpu_ms={elapsed[1][7]:F4} grouped_r32_gpu_ms={elapsed[2][7]:F4} grouped_r32_depth_gpu_ms={elapsed[3][7]:F4} renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        private static void RequireGl(string Variable)
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1") Assert.Ignore("Opt-in windowless SSAO shader check/benchmark");
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("CGL requires macOS");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MeasureSkyGuardAgainstImmediatePriorKernel(int SkyPattern)
        {
            RequireGl("HEDRA_GL_SSAO_SKY_BENCHMARK");
            using var fixture = new Fixture(1920, 1080, 6, SkyPattern);
            var elapsed = new[] { new double[21], new double[21] };
            for (var sample = -5; sample < 21; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + 5 + order) % 2;
                var time = fixture.MeasureKernel(variant == 0 ? 3 : 2);
                if (sample >= 0) elapsed[variant][sample] = time;
            }
            var ratios = Enumerable.Range(0, 21).Select(i => elapsed[0][i] / elapsed[1][i]).OrderBy(value => value).ToArray();
            foreach (var values in elapsed) Array.Sort(values);
            TestContext.Progress.WriteLine($"GL_SSAO_SKY_BENCH pattern={SkyPattern} width=1920 height=1080 previous_gpu_ms={elapsed[0][10]:F6} current_gpu_ms={elapsed[1][10]:F6} paired_speedup={ratios[10]:F4}");
        }

        [TestCase(1, 1)]
        [TestCase(3, 7)]
        [TestCase(129, 73)]
        [TestCase(512, 512)]
        public void SkyGuardRetainsFrozenKernelValuesAndWaterFlags(int Width, int Height)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            for (var pattern = 1; pattern <= 5; pattern++)
            {
                using var fixture = new Fixture(Width, Height, 6, pattern);
                fixture.ComputeAo(3); var expected = fixture.ReadAo(1);
                fixture.ComputeAo(2); var actual = fixture.ReadAo(1);
                Assert.IsTrue(expected.All(float.IsFinite));
                for (var i = 0; i < expected.Length; i++)
                    Assert.AreEqual(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]),
                        $"Sky pattern {pattern}, pixel {i}");
            }
            TestContext.Progress.WriteLine($"GL_SSAO_SKY_CHECK width={Width} height={Height} patterns=5 identical_ao_bits=true");
        }

        [TestCase(1, 1)] [TestCase(3, 7)] [TestCase(128, 128)] [TestCase(129, 73)]
        [TestCase(512, 512)] [TestCase(1920, 1080)] [TestCase(1919, 1079)] [TestCase(3840, 2160)]
        public void DirectCompositionRetainsQuantizationOrientationAndCopyEdges(int Width, int Height)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height);
            for (var pattern = 0; pattern < 4; pattern++)
            {
                fixture.FillAo(pattern);
                var expected = fixture.ReadPresented(false); var actual = fixture.ReadPresented(true);
                double squared = 0, absolute = 0; var maximum = 0f;
                for (var i = 0; i < actual.Length; i++)
                {
                    if (!float.IsFinite(actual[i]) || !float.IsFinite(expected[i])) Assert.Fail("Nonfinite presented image");
                    var error = Math.Abs(expected[i]-actual[i]);
                    if (i % 4 == 3) { if (error != 0) Assert.Fail("Copy alpha must remain unchanged"); }
                    else { maximum = Math.Max(maximum, error); squared += error*error; absolute += error; }
                }
                var rms = Math.Sqrt(squared/(Width*(double)Height*3)); var mean = absolute/(Width*(double)Height*3);
                Assert.LessOrEqual(maximum, 1f/255+.000001f);
                Assert.LessOrEqual(rms, 1.0/4096); Assert.LessOrEqual(mean, .00001);
                TestContext.Progress.WriteLine($"PRESENT_COMPOSITE_CHECK width={Width} height={Height} pattern={pattern} max={maximum:R} rms={rms:R} mean={mean:R}");
            }
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
        }

        private sealed class Fixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new HeadlessOpenGLContext();
            private readonly int _width, _height;
            private readonly uint[] _composite = new uint[2], _ao = new uint[2], _aoFbo = new uint[2];
            private readonly uint[] _kernel = new uint[4];
            private readonly uint _presentTexture, _presentFbo, _copy;
            private readonly uint _position, _normal, _random, _color, _target, _fbo, _vao, _vbo, _query, _depthCopy, _depth, _depthFbo, _depthProbe;
            public GL Gl => _context.Api;

            public Fixture(int Width, int Height, int Distance = 6, int SkyPattern = 0)
            {
                _width = Width; _height = Height;
                var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
                while (root != null && !File.Exists(Path.Combine(root.FullName, "Hedra/Shaders/SSAO.vert"))) root = root.Parent;
                if (root == null) throw new DirectoryNotFoundException("Repository shader sources");
                var shaders = Path.Combine(root.FullName, "Hedra/Shaders");
                var vertex = File.ReadAllText(Path.Combine(shaders, "SSAO.vert"));
                _composite[0] = Link(vertex, File.ReadAllText(Path.Combine(root.FullName, "HedraTests/Rendering/Fixtures/SSAO-Pass3-before-grouped-filter.frag")));
                string Expand(string Source) => System.Text.RegularExpressions.Regex.Replace(Source, "!include<\"([^\"]+)\">",
                    m => Expand(File.ReadAllText(Path.Combine(shaders, m.Groups[1].Value))));
                _composite[1] = Link(vertex, Expand(File.ReadAllText(Path.Combine(shaders, "SSAO-Pass3.frag"))));
                _kernel[0] = Link(vertex, File.ReadAllText(Path.Combine(root.FullName, "HedraTests/Rendering/Fixtures/SSAO-Pass1-before-depth-map.frag")));
                _kernel[1] = Link(vertex, File.ReadAllText(Path.Combine(shaders, "SSAO-Pass1.frag")));
                var perspective = File.ReadAllText(Path.Combine(shaders, "SSAO-Pass1.frag"));
                _kernel[3] = Link(vertex, perspective.Insert(perspective.IndexOf('\n') + 1, "#define SSAO_PERSPECTIVE\n"));
                _kernel[2] = Link(vertex, File.ReadAllText(Path.Combine(root.FullName, "HedraTests/Rendering/Fixtures/SSAO-Pass1-before-sky-guard.frag")));
                _copy = Link(File.ReadAllText(Path.Combine(shaders, "GUI.vert")), File.ReadAllText(Path.Combine(shaders, "GUI.frag")));
                Gl.UseProgram(_copy); Gl.Uniform1(Gl.GetUniformLocation(_copy, "Texture"), 0);
                Gl.Uniform1(Gl.GetUniformLocation(_copy, "Background"), 1);
                Gl.Uniform2(Gl.GetUniformLocation(_copy, "Scale"), 1f, 1f);
                Gl.Uniform2(Gl.GetUniformLocation(_copy, "Position"), 0f, 0f);
                _presentTexture = Texture(InternalFormat.Rgba8, Width, Height, PixelFormat.Rgba, null);
                _presentFbo = Framebuffer(_presentTexture);
                _depthCopy = Link(vertex, File.ReadAllText(Path.Combine(shaders, "SSAO-Depth.frag")));
                _depthProbe = Link(vertex, @"#version 330 core
in vec2 TexCoords;
uniform sampler2D Position;
uniform sampler2D SampleDepth;
uniform vec2 Shift;
out vec4 Result;
void main() {
    vec2 uv = TexCoords + Shift / vec2(textureSize(Position, 0));
    Result = vec4(texture(Position, uv).z, texture(SampleDepth, uv).r, 0.0, 1.0);
}");
                for (var i = 0; i < 2; i++)
                {
                    Gl.UseProgram(_composite[i]);
                    Gl.Uniform1(Gl.GetUniformLocation(_composite[i], "SSAOInput"), 0);
                    Gl.Uniform1(Gl.GetUniformLocation(_composite[i], "ColorInput"), 1);
                    _ao[i] = Texture(i == 0 ? InternalFormat.Rgb32f : InternalFormat.R32f, Width, Height, PixelFormat.Rgba, null);
                    _aoFbo[i] = Framebuffer(_ao[i]);
                }
                _color = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, Colors(Width, Height));
                _target = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, null); _fbo = Framebuffer(_target);
                _depth = Texture(InternalFormat.R32f, Width, Height, PixelFormat.Red, null); _depthFbo = Framebuffer(_depth);
                var position = new float[Width * Height * 4]; var normal = new float[position.Length];
                var projection = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, .1f, 1000);
                for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    var offset = (y * Width + x) * 4;
                    // View-space step and corrugated wall; reprojects to this pixel.
                    var depth = -Distance - (x < Width / 2 ? 0 : .6f) - .35f * MathF.Sin(x * .17f) * MathF.Cos(y * .13f);
                    position[offset] = (2 * (x + .5f) / Width - 1) * -depth / projection.M11;
                    position[offset + 1] = (2 * (y + .5f) / Height - 1) * -depth / projection.M22;
                    position[offset + 2] = depth; position[offset + 3] = 1;
                    normal[offset + 2] = 1; normal[offset + 3] = x < Width / 5 ? 1 : 0;
                    if (SkyPattern == 1 || SkyPattern == 2 && y < Height / 2 ||
                        SkyPattern == 3 && (x + y) % 2 == 0 || SkyPattern == 4 && x == Width / 2 ||
                        SkyPattern == 5 && y < Height / 2)
                    {
                        Array.Clear(position, offset, 4); position[offset + 3] = -1;
                        Array.Clear(normal, offset, 4);
                        if (SkyPattern == 5) normal[offset + 3] = 1;
                    }
                }
                _position = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, position);
                _normal = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, normal);
                var random = Colors(4, 4, 1);
                for (var i = 0; i < random.Length; i += 4) { random[i + 2] = 0; random[i + 3] = 1; }
                _random = Texture(InternalFormat.Rgba8, 4, 4, PixelFormat.Rgba, random, true);
                foreach (var kernel in _kernel)
                {
                    Gl.UseProgram(kernel);
                    Gl.Uniform1(Gl.GetUniformLocation(kernel, "Position1"), 0);
                    Gl.Uniform1(Gl.GetUniformLocation(kernel, "Normal2"), 1);
                    Gl.Uniform1(Gl.GetUniformLocation(kernel, "Random3"), 2);
                    Gl.Uniform1(Gl.GetUniformLocation(kernel, "SampleDepth"), 3);
                    Gl.UniformMatrix4(Gl.GetUniformLocation(kernel, "Projection"), 1, false, (float*)&projection);
                }
                Gl.UseProgram(_depthCopy); Gl.Uniform1(Gl.GetUniformLocation(_depthCopy, "Position"), 0);
                Gl.UseProgram(_depthProbe);
                Gl.Uniform1(Gl.GetUniformLocation(_depthProbe, "Position"), 0);
                Gl.Uniform1(Gl.GetUniformLocation(_depthProbe, "SampleDepth"), 1);

                _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao);
                var vertices = new float[] { 1,1, -1,1, -1,-1, 1,-1, 1,1, -1,-1 };
                _vbo = Gl.GenBuffer(); Gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
                fixed (float* data = vertices) Gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * 4), data, BufferUsageARB.StaticDraw);
                Gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, null); Gl.EnableVertexAttribArray(0);
                _query = Gl.GenQuery(); Gl.Viewport(0, 0, (uint)Width, (uint)Height);
                Assert.AreEqual(GLEnum.NoError, Gl.GetError());
            }

            private static float[] Colors(int Width, int Height, float Scale = 2)
            {
                var random = new Random(173); var values = new float[Width * Height * 4];
                for (var i = 0; i < values.Length; i++) values[i] = (float)random.NextDouble() * Scale;
                return values;
            }

            private uint Texture(InternalFormat Format, int Width, int Height, PixelFormat Channels, float[] Values, bool Nearest = false)
            {
                var texture = Gl.GenTexture(); Gl.ActiveTexture(TextureUnit.Texture0); Gl.BindTexture(TextureTarget.Texture2D, texture);
                fixed (float* data = Values) Gl.TexImage2D(TextureTarget.Texture2D, 0, Format, (uint)Width, (uint)Height, 0, Channels, PixelType.Float, data);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(Nearest ? GLEnum.Nearest : GLEnum.Linear));
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)(Nearest ? GLEnum.Nearest : GLEnum.Linear));
                // FBO color textures use OpenGL's default repeat wrap.
                return texture;
            }

            private uint Framebuffer(uint Texture)
            {
                var fbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, Texture, 0);
                Gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
                Assert.AreEqual(GLEnum.FramebufferComplete, Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                return fbo;
            }

            public void FillAo(int Pattern)
            {
                var random = new Random(713); var values = new float[_width * _height * 4];
                for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                {
                    var ao = Pattern == 0 ? .75f : Pattern == 1 ? ((x + y) % 2 == 0 ? -1f : 1f) :
                        Pattern == 2 ? (x == _width / 2 && y == _height / 2 ? 1f : 0f) : (float)random.NextDouble() * 2 - 1;
                    var offset = (y * _width + x) * 4;
                    values[offset] = values[offset + 1] = values[offset + 2] = ao; values[offset + 3] = 1;
                }
                foreach (var texture in _ao)
                {
                    Bind(0, texture);
                    fixed (float* data = values) Gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.Float, data);
                }
            }

            public void ComputeAo(int Variant)
            {
                if (Variant >= 2)
                {
                    CopyDepth();
                }
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _aoFbo[Variant == 0 ? 0 : 1]); Gl.UseProgram(_kernel[Variant >= 2 ? Variant - 1 : 0]);
                Bind(0, _position); Bind(1, _normal); Bind(2, _random); Bind(3, _depth); Draw();
            }

            private void CopyDepth()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _depthFbo); Gl.UseProgram(_depthCopy);
                Bind(0, _position); Draw();
            }

            public float[] ProbeDepth(Vector2 Shift)
            {
                CopyDepth();
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.UseProgram(_depthProbe);
                Bind(0, _position); Bind(1, _depth);
                Gl.Uniform2(Gl.GetUniformLocation(_depthProbe, "Shift"), Shift.X, Shift.Y); Draw();
                return Read(PixelFormat.Rgba, 4);
            }

            private void Composite(int Variant)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.UseProgram(_composite[Variant == 0 ? 0 : 1]);
                Bind(0, _ao[Variant >= 2 ? 1 : 0]); Bind(1, _color); Draw();
            }

            private void Bind(int Unit, uint Texture)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + Unit); Gl.BindTexture(TextureTarget.Texture2D, Texture);
            }

            private void Draw() => Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            public float[] ReadPresented(bool Direct)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Direct ? _fbo : _presentFbo);
                Gl.UseProgram(_composite[1]);
                Gl.Uniform1(Gl.GetUniformLocation(_composite[1], "PresentDirect"), Direct ? 1 : 0);
                Bind(0, _ao[1]); Bind(1, _color); Draw();
                Gl.Uniform1(Gl.GetUniformLocation(_composite[1], "PresentDirect"), 0);
                if (!Direct)
                {
                    Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.UseProgram(_copy);
                    Bind(0, _presentTexture); Bind(1, 0); Draw();
                }
                return Read(PixelFormat.Rgba, 4);
            }

            public float[] ReadComposite(int Variant) { Composite(Variant); return Read(PixelFormat.Rgba, 4); }
            public float[] ReadAo(int Variant) { Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _aoFbo[Variant]); return Read(PixelFormat.Red, 1); }
            private float[] Read(PixelFormat Format, int Channels)
            {
                var values = new float[_width * _height * Channels]; Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                fixed (float* data = values) Gl.ReadPixels(0, 0, (uint)_width, (uint)_height, Format, PixelType.Float, data);
                return values;
            }

            public double Measure(int Variant, bool IncludeKernel)
            {
                Gl.BeginQuery(QueryTarget.TimeElapsed, _query);
                if (IncludeKernel) ComputeAo(Variant >= 2 ? Variant - 1 : 0);
                Composite(Variant);
                Gl.EndQuery(QueryTarget.TimeElapsed);
                Gl.GetQueryObject(_query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                Assert.Greater(nanoseconds, 0);
                return nanoseconds / 1000000.0;
            }

            public double MeasureKernel(int Variant)
            {
                Gl.BeginQuery(QueryTarget.TimeElapsed, _query); ComputeAo(Variant);
                Gl.EndQuery(QueryTarget.TimeElapsed);
                Gl.GetQueryObject(_query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                Assert.Greater(nanoseconds, 0);
                return nanoseconds / 1_000_000.0;
            }

            private uint Link(string Vertex, string Fragment)
            {
                uint Compile(ShaderType Type, string Source)
                {
                    var shader = Gl.CreateShader(Type); Gl.ShaderSource(shader, Source); Gl.CompileShader(shader);
                    Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var ok);
                    Assert.AreEqual(1, ok, Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vertex = Compile(ShaderType.VertexShader, Vertex); var fragment = Compile(ShaderType.FragmentShader, Fragment);
                var program = Gl.CreateProgram(); Gl.AttachShader(program, vertex); Gl.AttachShader(program, fragment); Gl.LinkProgram(program);
                Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
                Assert.AreEqual(1, linked, Gl.GetProgramInfoLog(program)); Gl.DeleteShader(vertex); Gl.DeleteShader(fragment); return program;
            }

            public void Dispose()
            {
                Gl.UseProgram(0); foreach (var program in _kernel.Concat(_composite).Concat(new[] { _depthCopy, _depthProbe, _copy })) Gl.DeleteProgram(program);
                foreach (var texture in _ao.Concat(new[] { _position, _normal, _random, _color, _target, _depth, _presentTexture })) Gl.DeleteTexture(texture);
                foreach (var fbo in _aoFbo) Gl.DeleteFramebuffer(fbo); Gl.DeleteFramebuffer(_fbo); Gl.DeleteVertexArray(_vao); Gl.DeleteBuffer(_vbo); Gl.DeleteQuery(_query);
                Gl.DeleteFramebuffer(_depthFbo); Gl.DeleteFramebuffer(_presentFbo);
                _context.Dispose();
            }
        }
    }
}
