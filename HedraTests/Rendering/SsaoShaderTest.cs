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

        private const int Width = 320, Height = 200;

        private static void RequireGl(string Variable)
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1") Assert.Ignore("Opt-in windowless SSAO shader check");
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("CGL requires macOS");
        }

        /* The floor seen by a camera four units above it that looks ahead. */
        private static Surface Floor(Fixture Target, int X, int Y)
        {
            var ray = Target.Ray(X, Y);
            return ray.Y < -.01f ? new Surface(4 / ray.Y, Vector3.UnitY) : Surface.Sky;
        }

        [TestCase(0f)] [TestCase(.4f)] [TestCase(1.2f)]
        public void FlatSurfacesStayClean(float Tilt)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            var normal = Vector3.Normalize(new Vector3(MathF.Sin(Tilt) * .6f, MathF.Sin(Tilt) * .8f, MathF.Cos(Tilt)));
            using var fixture = new Fixture(Width, Height, Target => (x, y) =>
            {
                /* A plane through (0, 0, -30). */
                var slope = Vector3.Dot(normal, Target.Ray(x, y));
                var distance = -30 * normal.Z / slope;
                return slope < -.05f && distance > 0 ? new Surface(-distance, normal) : Surface.Sky;
            });
            Assert.GreaterOrEqual(fixture.Occlusion().Min(), .995f);
        }

        [Test]
        public void SkyAndWaterStayClean()
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height, (x, y) => y > Height / 2 ? Surface.Sky :
                new Surface(-10 - (x / 20 % 2) * 1.5f, Vector3.UnitZ, true));
            Assert.AreEqual(1f, fixture.Occlusion().Min());
        }

        [Test]
        public void CornersGetSmoothlyDarker()
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            /* A wall that stands on the floor sixteen units ahead. */
            using var fixture = new Fixture(Width, Height, Target => (x, y) =>
            {
                var floor = Floor(Target, x, y);
                return floor.Depth < 0 && floor.Depth > -16 ? floor : new Surface(-16, Vector3.UnitZ);
            });
            var values = fixture.Occlusion();
            float At(int X, int Y) => values[Y * Width + X];
            var corner = Enumerable.Range(1, Height - 1).First(y => fixture.DepthAt(Width / 2, y) == -16);
            Assert.Less(At(Width / 2, corner), .85f, "The corner must be dark");
            Assert.Greater(At(Width / 2, Height - 8), .98f, "The wall far above it must not");
            /* Neighbours along the corner see the same, so any difference is noise. */
            for (var y = 0; y < Height; y++)
            for (var x = Width / 4; x < Width * 3 / 4; x++)
                Assert.AreEqual(At(x, y), At(x + 1, y), .03f, $"Noise at {x},{y}");
        }

        [Test]
        public void DistantBackgroundGetsNoHalo()
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height, (x, y) =>
                new Surface(Math.Abs(x - Width / 2) < 40 && Math.Abs(y - Height / 2) < 40 ? -10 : -60, Vector3.UnitZ));
            Assert.GreaterOrEqual(fixture.Occlusion().Min(), .995f);
        }

        [Test]
        public void ScreenBordersAreNotDarker()
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height, Target => (x, y) => Floor(Target, x, y));
            Assert.GreaterOrEqual(fixture.Occlusion().Min(), .995f);
        }

        [TestCase(1, 1)] [TestCase(3, 7)] [TestCase(128, 128)] [TestCase(129, 73)]
        [TestCase(512, 512)] [TestCase(1920, 1080)] [TestCase(1919, 1079)] [TestCase(3840, 2160)]
        public void DirectCompositionRetainsQuantizationOrientationAndCopyEdges(int Width, int Height)
        {
            RequireGl("HEDRA_GL_SSAO_CHECK");
            using var fixture = new Fixture(Width, Height, (x, y) => new Surface(-6 - (x > Width / 2 ? 3 : 0), Vector3.UnitZ));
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

        private readonly struct Surface
        {
            public static readonly Surface Sky = new Surface(0, Vector3.Zero);
            public readonly float Depth;
            public readonly Vector3 Normal;
            public readonly bool Water;

            public Surface(float Depth, Vector3 Normal, bool Water = false)
            {
                this.Depth = Depth; this.Normal = Normal; this.Water = Water;
            }
        }

        private sealed class Fixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new HeadlessOpenGLContext();
            private readonly int _width, _height, _halfWidth, _halfHeight;
            private readonly Matrix4x4 _projection;
            private readonly float[] _depths;
            private readonly uint _composite, _kernel, _copy;
            private readonly uint _depth, _normal, _color, _white, _ao, _aoFbo, _target, _fbo, _presentTexture, _presentFbo, _vao, _vbo;
            public GL Gl => _context.Api;

            public Fixture(int Width, int Height, Func<int, int, Surface> Scene) : this(Width, Height, _ => Scene)
            {
            }

            public Fixture(int Width, int Height, Func<Fixture, Func<int, int, Surface>> Scene)
            {
                _width = Width; _height = Height; _halfWidth = Math.Max(1, Width / 2); _halfHeight = Math.Max(1, Height / 2);
                _projection = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, .1f, 1000);
                var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
                while (root != null && !File.Exists(Path.Combine(root.FullName, "Hedra/Shaders/SSAO.vert"))) root = root.Parent;
                if (root == null) throw new DirectoryNotFoundException("Repository shader sources");
                var shaders = Path.Combine(root.FullName, "Hedra/Shaders");
                string Read(string Name) => System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(shaders, Name)),
                    "!include<\"([^\"]+)\">", m => Read(m.Groups[1].Value));
                _kernel = Link(Read("SSAO.vert"), Read("SSAO-Pass1.frag"));
                _composite = Link(Read("SSAO.vert"), Read("SSAO-Pass3.frag"));
                _copy = Link(Read("GUI.vert"), Read("GUI.frag"));

                var scene = Scene(this);
                _depths = new float[Width * Height]; var normals = new float[Width * Height * 4];
                for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    var surface = scene(x, y); var offset = (y * Width + x) * 4;
                    _depths[y * Width + x] = surface.Depth;
                    normals[offset] = surface.Normal.X; normals[offset + 1] = surface.Normal.Y; normals[offset + 2] = surface.Normal.Z;
                    normals[offset + 3] = surface.Water ? 1 : 0;
                }
                _depth = Texture(InternalFormat.R32f, Width, Height, PixelFormat.Red, _depths);
                _normal = Texture(InternalFormat.Rgba16f, Width, Height, PixelFormat.Rgba, normals);
                _color = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, Colors(Width, Height));
                _white = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, Enumerable.Repeat(1f, normals.Length).ToArray());
                _ao = Texture(InternalFormat.RG16f, _halfWidth, _halfHeight, PixelFormat.RG, null); _aoFbo = Framebuffer(_ao);
                _target = Texture(InternalFormat.Rgba32f, Width, Height, PixelFormat.Rgba, null); _fbo = Framebuffer(_target);
                _presentTexture = Texture(InternalFormat.Rgba8, Width, Height, PixelFormat.Rgba, null); _presentFbo = Framebuffer(_presentTexture);

                Gl.UseProgram(_kernel);
                Gl.Uniform1(Gl.GetUniformLocation(_kernel, "SampleDepth"), 0); Gl.Uniform1(Gl.GetUniformLocation(_kernel, "Normal2"), 1);
                var projection = _projection;
                Gl.UniformMatrix4(Gl.GetUniformLocation(_kernel, "Projection"), 1, false, (float*)&projection);
                Gl.UseProgram(_composite);
                Gl.Uniform1(Gl.GetUniformLocation(_composite, "SSAOInput"), 0); Gl.Uniform1(Gl.GetUniformLocation(_composite, "ColorInput"), 1);
                Gl.Uniform1(Gl.GetUniformLocation(_composite, "DepthInput"), 2);
                Gl.UseProgram(_copy);
                Gl.Uniform1(Gl.GetUniformLocation(_copy, "Texture"), 0); Gl.Uniform1(Gl.GetUniformLocation(_copy, "Background"), 1);
                Gl.Uniform2(Gl.GetUniformLocation(_copy, "Scale"), 1f, 1f); Gl.Uniform2(Gl.GetUniformLocation(_copy, "Position"), 0f, 0f);

                _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao);
                var vertices = new float[] { 1,1, -1,1, -1,-1, 1,-1, 1,1, -1,-1 };
                _vbo = Gl.GenBuffer(); Gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
                fixed (float* data = vertices) Gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * 4), data, BufferUsageARB.StaticDraw);
                Gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, null); Gl.EnableVertexAttribArray(0);
                Assert.AreEqual(GLEnum.NoError, Gl.GetError());
            }

            /* Direction through a pixel, one unit deep. */
            public Vector3 Ray(int X, int Y) => new Vector3((2 * (X + .5f) / _width - 1) / _projection.M11,
                (2 * (Y + .5f) / _height - 1) / _projection.M22, -1);

            public float DepthAt(int X, int Y) => _depths[Y * _width + X];

            /* What the composition makes of a white scene, with rows in the order of the scene. */
            public float[] Occlusion()
            {
                Compute();
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.UseProgram(_composite);
                Bind(0, _ao); Bind(1, _white); Bind(2, _depth); Draw();
                var pixels = ReadPixels(); var values = new float[_width * _height];
                for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                {
                    values[(_height - 1 - y) * _width + x] = pixels[(y * _width + x) * 4];
                    if (!float.IsFinite(pixels[(y * _width + x) * 4])) Assert.Fail("Occlusion must be finite");
                }
                Assert.AreEqual(GLEnum.NoError, Gl.GetError());
                return values;
            }

            private void Compute()
            {
                Gl.Viewport(0, 0, (uint)_halfWidth, (uint)_halfHeight);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _aoFbo); Gl.UseProgram(_kernel);
                Bind(0, _depth); Bind(1, _normal); Draw();
                Gl.Viewport(0, 0, (uint)_width, (uint)_height);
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
                var random = new Random(713); var values = new float[_halfWidth * _halfHeight * 2];
                for (var i = 0; i < values.Length; i += 2)
                {
                    var x = i / 2 % _halfWidth; var y = i / 2 / _halfWidth;
                    values[i] = Pattern == 0 ? .75f : Pattern == 1 ? (x + y) % 2 :
                        Pattern == 2 ? (x == _halfWidth / 2 && y == _halfHeight / 2 ? 0f : 1f) : (float)random.NextDouble();
                    values[i + 1] = -6;
                }
                Bind(0, _ao);
                fixed (float* data = values) Gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)_halfWidth, (uint)_halfHeight, PixelFormat.RG, PixelType.Float, data);
                Gl.Viewport(0, 0, (uint)_width, (uint)_height);
            }

            private void Bind(int Unit, uint Texture)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + Unit); Gl.BindTexture(TextureTarget.Texture2D, Texture);
            }

            private void Draw() => Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            public float[] ReadPresented(bool Direct)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Direct ? _fbo : _presentFbo);
                Gl.UseProgram(_composite);
                Gl.Uniform1(Gl.GetUniformLocation(_composite, "PresentDirect"), Direct ? 1 : 0);
                Bind(0, _ao); Bind(1, _color); Bind(2, _depth); Draw();
                Gl.Uniform1(Gl.GetUniformLocation(_composite, "PresentDirect"), 0);
                if (!Direct)
                {
                    Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo); Gl.UseProgram(_copy);
                    Bind(0, _presentTexture); Bind(1, 0); Draw();
                }
                return ReadPixels();
            }

            private float[] ReadPixels()
            {
                var values = new float[_width * _height * 4]; Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                fixed (float* data = values) Gl.ReadPixels(0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.Float, data);
                return values;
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
                Gl.UseProgram(0);
                foreach (var program in new[] { _kernel, _composite, _copy }) Gl.DeleteProgram(program);
                foreach (var texture in new[] { _depth, _normal, _color, _white, _ao, _target, _presentTexture }) Gl.DeleteTexture(texture);
                foreach (var fbo in new[] { _aoFbo, _fbo, _presentFbo }) Gl.DeleteFramebuffer(fbo);
                Gl.DeleteVertexArray(_vao); Gl.DeleteBuffer(_vbo); _context.Dispose();
            }
        }
    }
}
