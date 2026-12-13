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
    public unsafe class SsrShaderTest
    {
        private static void Require(string Variable)
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1" || !OperatingSystem.IsMacOS()) Assert.Ignore("Opt-in windowless SSR GPU check");
        }
        private static string Root()
        {
            var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Hedra/Shaders/SSR.frag"))) folder = folder.Parent;
            return folder?.FullName ?? throw new DirectoryNotFoundException("Shader sources");
        }
        [Test]
        public void BuiltAssetBundleContainsCurrentReflectionShader()
        {
            var assets = new CompressedAssetProvider();
            assets.ReloadShaderSources();
            string Normalize(string Source) => string.Join("\n", Source.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
            foreach (var name in new[] { "SSR.vert", "SSR.frag" })
            {
                var source = File.ReadAllText(Path.Combine(Root(), "Hedra/Shaders", name));
                var copied = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Shaders", name));
                Assert.AreEqual(Normalize(source), Normalize(copied), name + " output copy");
                Assert.AreEqual(Normalize(source), Normalize(assets.ReadShader("Shaders/" + name)), name + " packed asset");
            }
        }
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MeasureReflectionPass(int Pattern)
        {
            Require("HEDRA_GL_SSR_BENCHMARK");
            using var fixture = new Fixture(1920, 1080);
            fixture.Fill(Pattern, 0);
            var samples = Enumerable.Range(0, 2).Select(_ => new double[15]).ToArray();
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + sample + 4) % 2;
                var milliseconds = 0.0;
                for (var frame = 0; frame < 4; frame++) milliseconds += fixture.Measure(variant);
                if (sample >= 0) samples[variant][sample] = milliseconds / 4;
            }
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(samples[variant]);
                TestContext.Progress.WriteLine($"GL_SSR_BENCH pattern={Pattern} variant={variant} pixels=2073600 median_gpu_ms={samples[variant][7]:F6} renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
            }
        }
        [TestCase(1, 1)]
        [TestCase(3, 7)]
        [TestCase(128, 128)]
        [TestCase(129, 73)]
        [TestCase(512, 512)]
        [TestCase(1920, 1080)]
        [TestCase(1919, 1079)]
        public void FresnelGuardPreservesReflectionOutput(int Width, int Height)
        {
            Require("HEDRA_GL_SSR_CHECK");
            using var fixture = new Fixture(Width, Height);
            var cases = 0;
            for (var pattern = 0; pattern < 9; pattern++)
            for (var view = 0; view < 3; view++)
            {
                fixture.Fill(pattern, view);
                var expected = fixture.Read(0);
                var actual = fixture.Read(1);
                if (!expected.AsSpan().SequenceEqual(actual))
                {
                    var differences = Enumerable.Range(0, expected.Length).Where(i => expected[i] != actual[i]).ToArray();
                    var first = differences[0];
                    Assert.Fail($"pattern={pattern} view={view}: {differences.Length} different components; first pixel {first / 4}, channel {first % 4}: {expected[first]} vs {actual[first]}");
                }
                if (pattern == 6) Assert.IsTrue(actual.All(value => value == 0), "Non-water pixels must remain discarded");
                else Assert.IsTrue(actual.Where((_, i) => i % 4 == 3).Any(value => value != 0), "Fixture must contain active water pixels");
                cases++;
            }
            TestContext.Progress.WriteLine($"GL_SSR_CHECK size={Width}x{Height} cases={cases} identical_rgba8=true");
        }
        private sealed class Fixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new HeadlessOpenGLContext();
            private readonly int _width, _height;
            private readonly uint[] _programs = new uint[2];
            private readonly uint _vao, _vbo, _position, _normal, _final, _color, _target, _fbo, _query;
            private readonly Matrix4x4 _projection;
            public GL Gl => _context.Api;
            public Fixture(int Width, int Height)
            {
                _width = Width; _height = Height;
                var root = Root(); var vertex = File.ReadAllText(Path.Combine(root, "Hedra/Shaders/SSR.vert"));
                var original = File.ReadAllText(Path.Combine(root, "HedraTests/Rendering/Fixtures/SSR-before-fresnel-guard.frag"));
                var sources = new[] { original, File.ReadAllText(Path.Combine(root, "Hedra/Shaders/SSR.frag")) };
                _projection = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, 2, 2048);
                var projection = _projection;
                for (var i = 0; i < _programs.Length; i++)
                {
                    _programs[i] = Link(vertex, sources[i]); Gl.UseProgram(_programs[i]);
                    foreach (var binding in new[] { ("gPosition", 0), ("gNormal", 1), ("gFinalImage", 2), ("gColor", 3) }) Gl.Uniform1(Gl.GetUniformLocation(_programs[i], binding.Item1), binding.Item2);
                    Gl.UniformMatrix4(Gl.GetUniformLocation(_programs[i], "projection"), 1, false, (float*)&projection);
                }
                _position = Texture(InternalFormat.Rgba32f); _normal = Texture(InternalFormat.Rgba32f);
                _final = Texture(InternalFormat.Rgba8); _color = Texture(InternalFormat.Rgba32f);
                _target = Texture(InternalFormat.Rgba8);
                _fbo = Fbo(_target);
                _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao); _vbo = Gl.GenBuffer(); Gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
                var quad = new float[] { -1,-1, 1,-1, -1,1, -1,1, 1,-1, 1,1 };
                fixed (float* ptr = quad) Gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(quad.Length * 4), ptr, BufferUsageARB.StaticDraw);
                Gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, null); Gl.EnableVertexAttribArray(0);
                Gl.Viewport(0, 0, (uint)Width, (uint)Height); Gl.Disable(EnableCap.DepthTest); Gl.Disable(EnableCap.Blend); Gl.Disable(EnableCap.Dither);
                _query = Gl.GenQuery();
            }
            private uint Texture(InternalFormat Format)
            {
                var texture = Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, texture);
                Gl.TexImage2D(TextureTarget.Texture2D, 0, Format, (uint)_width, (uint)_height, 0, PixelFormat.Rgba, PixelType.Float, null);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
                return texture;
            }
            private uint Fbo(uint Texture)
            {
                var fbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, Texture, 0);
                Gl.DrawBuffer(DrawBufferMode.ColorAttachment0); Assert.AreEqual(GLEnum.FramebufferComplete, Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer)); return fbo;
            }
            public void Fill(int Pattern, int View)
            {
                var positions = new float[_width * _height * 4]; var normals = new float[positions.Length]; var colors = new float[positions.Length]; var final = new float[positions.Length];
                for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                {
                    var i = (y * _width + x) * 4; var z = -6 - (x < _width / 2 ? 0 : 24) - .3f * MathF.Sin(x * .13f) * MathF.Cos(y * .07f);
                    positions[i] = (2f * (x + .5f) / _width - 1) * -z / _projection.M11;
                    positions[i + 1] = (2f * (y + .5f) / _height - 1) * -z / _projection.M22; positions[i + 2] = z; positions[i + 3] = .7f;
                    var facing = Pattern == 1 || Pattern == 2 && (x / 17 + y / 13) % 2 == 0;
                    var normal = facing ? Vector3.UnitZ : Vector3.UnitY;
                    if (Pattern == 3) normal = Vector3.Normalize(new Vector3(.05f * MathF.Sin(x * .11f), .7f, .7f));
                    if (Pattern == 4)
                    {
                        // Both sides of the clamp boundary, including sub-quad divergence.
                        var direction = Vector3.Normalize(new Vector3(positions[i], positions[i + 1], z));
                        var tangent = Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitX));
                        var cosine = -.5f + ((x + y) % 3 - 1) * .00001f;
                        normal = direction * cosine + tangent * MathF.Sqrt(1 - cosine * cosine);
                    }
                    if (Pattern == 5) normal = Vector3.Normalize(new Vector3(MathF.Sin(x * .31f + 1), MathF.Cos(y * .27f + 2), MathF.Sin((x + y) * .19f + 3)));
                    if (Pattern == 7) normal = -Vector3.UnitZ;
                    normals[i] = normal.X; normals[i + 1] = normal.Y; normals[i + 2] = normal.Z;
                    normals[i + 3] = Pattern == 6 || Pattern == 8 && (x + y) % 16 != 0 || (x + y + 1) % 17 == 0 ? 0 : Pattern == 8 ? .01f : 1;
                    colors[i] = (x % 29) / 29f; colors[i + 1] = .3f; colors[i + 2] = .7f; colors[i + 3] = .25f + .5f * y / _height;
                    final[i] = .2f + .8f * x / _width; final[i + 1] = y / (float)_height; final[i + 2] = (x + y) % 7 / 7f; final[i + 3] = 1;
                }
                Upload(_position, positions); Upload(_normal, normals); Upload(_color, colors); Upload(_final, final);
                var view = View == 0 ? Matrix4x4.Identity : Matrix4x4.CreateRotationY(View * .37f) * Matrix4x4.CreateTranslation(View * 19, -13, 7);
                foreach (var program in _programs) { Gl.UseProgram(program); Gl.UniformMatrix4(Gl.GetUniformLocation(program, "view"), 1, false, (float*)&view); }
                Assert.AreEqual(GLEnum.NoError, Gl.GetError());
            }
            private void Upload(uint Texture, float[] Data)
            {
                Bind(0, Texture); fixed (float* ptr = Data) Gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.Float, ptr);
            }
            private void Bind(int Unit, uint Texture) { Gl.ActiveTexture(TextureUnit.Texture0 + Unit); Gl.BindTexture(TextureTarget.Texture2D, Texture); }
            private void Draw(int Variant)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.ClearColor(0, 0, 0, 0); Gl.Clear(ClearBufferMask.ColorBufferBit);
                Gl.UseProgram(_programs[Variant]); Bind(0, _position); Bind(1, _normal); Bind(2, _final); Bind(3, _color);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            }
            public byte[] Read(int Variant)
            {
                Draw(Variant); var result = new byte[_width * _height * 4];
                fixed (byte* ptr = result) Gl.ReadPixels(0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
                Assert.AreEqual(GLEnum.NoError, Gl.GetError()); return result;
            }
            public double Measure(int Variant)
            {
                Gl.BeginQuery(QueryTarget.TimeElapsed, _query); Draw(Variant); Gl.EndQuery(QueryTarget.TimeElapsed);
                Gl.GetQueryObject(_query, QueryObjectParameterName.QueryResult, out ulong ns); return ns / 1000000.0;
            }
            private uint Link(string Vertex, string Fragment)
            {
                uint Compile(ShaderType Type, string Source)
                {
                    var shader = Gl.CreateShader(Type); Gl.ShaderSource(shader, Source); Gl.CompileShader(shader);
                    Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var valid); Assert.AreEqual(1, valid, Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vertex = Compile(ShaderType.VertexShader, Vertex); var fragment = Compile(ShaderType.FragmentShader, Fragment);
                var program = Gl.CreateProgram(); Gl.AttachShader(program, vertex); Gl.AttachShader(program, fragment); Gl.LinkProgram(program);
                Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked); Assert.AreEqual(1, linked, Gl.GetProgramInfoLog(program)); Gl.DeleteShader(vertex); Gl.DeleteShader(fragment); return program;
            }
            public void Dispose()
            {
                Gl.UseProgram(0); foreach (var program in _programs) Gl.DeleteProgram(program);
                foreach (var texture in new[] { _position, _normal, _final, _color, _target }) Gl.DeleteTexture(texture);
                Gl.DeleteFramebuffer(_fbo); Gl.DeleteBuffer(_vbo); Gl.DeleteVertexArray(_vao); Gl.DeleteQuery(_query); _context.Dispose();
            }
        }
    }
}
