using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using Hedra.Engine.Rendering.Core;
using NUnit.Framework;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class DeferredDepthTest
    {
        private static void RequireGl()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_SSAO_CHECK") != "1" || !OperatingSystem.IsMacOS())
                Assert.Ignore("Opt-in CGL deferred depth checks");
        }

        [TestCase("Static")] [TestCase("ObjectMesh")] [TestCase("AnimatedModel")] [TestCase("Water")]
        [TestCase("SkyGradient")] [TestCase("SkyOverlay")] [TestCase("Particle")]
        [TestCase("TrailRenderer")] [TestCase("Lines3D")] [TestCase("DropShadows")] [TestCase("Passthrough")] [TestCase("BlendStress")]
        public void EveryProducerPreservesExistingTargetsAndBlendedDepth(string Name)
        {
            RequireGl(); using var fixture = new Fixture(Name);
            foreach (var blend in new[] { false, true })
            for (var scenario = 0; scenario < 5; scenario++)
            {
                var expected = fixture.Draw(false, blend, scenario);
                var actual = fixture.Draw(true, blend, scenario);
                /* These have been given a new look since the reference; their positions and normals must still match. */
                var recolored = Name == "Static" || Name == "AnimatedModel" || Name == "ObjectMesh" || Name == "Water";
                for (var target = recolored ? 1 : 0; target < 3; target++)
                    AssertBits(expected[target], actual[target], Name + " original target " + target);
                var position = actual[1]; var depth = actual[3];
                for (var i = 0; i < depth.Length; i++)
                    Assert.AreEqual(BitConverter.SingleToInt32Bits(position[i * 4 + 2]), BitConverter.SingleToInt32Bits(depth[i]), $"{Name} blend={blend} scenario={scenario} pixel={i} position={position[i * 4 + 2]:R} depth={depth[i]:R}");
            }
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
        }

        private static void AssertBits(float[] Expected, float[] Actual, string Message)
        {
            Assert.AreEqual(Expected.Length, Actual.Length);
            for (var i = 0; i < Expected.Length; i++)
            {
                Assert.IsTrue(float.IsFinite(Expected[i]) && float.IsFinite(Actual[i]), Message + " must be finite");
                Assert.AreEqual(BitConverter.SingleToInt32Bits(Expected[i]), BitConverter.SingleToInt32Bits(Actual[i]), Message);
            }
        }

        private static string Root()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Hedra/Shaders/Static.frag"))) directory = directory.Parent;
            return directory?.FullName ?? throw new DirectoryNotFoundException("Shader sources");
        }

        private sealed class Provider : GLProvider, IGLProvider
        {
            public GL Api;
            public HashSet<uint> Existing;
            public List<uint> Allocated;
            public new uint GenTexture()
            {
                uint id;
                do { id = Api.GenTexture(); Allocated.Add(id); } while (Existing.Contains(id));
                return id;
            }
        }

        [TestCase(1, 1)] [TestCase(33, 17)] [TestCase(129, 73)] [TestCase(1920, 1080)]
        public void SharedTextureRetainsBlueClearsAndBorrowerDoesNotOwnIt(int Width, int Height)
        {
            RequireGl(); using var context = new HeadlessOpenGLContext(); var gl = context.Api;
            var previous = Renderer.Provider; var previousFbo = Renderer.FBOBound;
            var provider = (Provider)FormatterServices.GetUninitializedObject(typeof(Provider));
            provider.Api = gl; provider.Existing = TextureRegistry.All.ToHashSet(); provider.Allocated = new List<uint>();
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, gl);
            Renderer.Provider = provider; FBO owner = null, borrower = null;
            try
            {
                owner = new FBO(Width, Height, EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.PixelInternalFormat.Rg32f);
                borrower = new FBO(new SixLabors.ImageSharp.Size(Width, Height),
                    new[] { EngineGl.FramebufferAttachment.ColorAttachment0, EngineGl.FramebufferAttachment.ColorAttachment1, EngineGl.FramebufferAttachment.ColorAttachment2 },
                    new[] { EngineGl.PixelInternalFormat.Rgba32f, EngineGl.PixelInternalFormat.Rgba32f, EngineGl.PixelInternalFormat.Rgba32f }, false, false, 0, false);
                var attach = (Action<uint, int>)typeof(FBO).GetMethod("AttachSharedColor", BindingFlags.Instance | BindingFlags.NonPublic)
                    .CreateDelegate(typeof(Action<uint, int>), borrower);
                attach(owner.TextureId[0], 2);
                Assert.AreEqual(3, borrower.TextureId.Length);
                Assert.AreEqual(4, provider.Allocated.Count(id => !provider.Existing.Contains(id)), "Borrowing must not allocate another texture");
                gl.ClearColor(.8f, .7f, .6f, .5f); borrower.Unbind(); borrower.Bind();
                foreach (var color in new[] { Vector4.Zero, new Vector4(.13f, .37f, .79f, .41f), new Vector4(-5, -3, -7, .5f), new Vector4(4, 5, 6, 2) })
                {
                    borrower.Unbind(); Renderer.ClearColor(color); borrower.Bind();
                    var position = stackalloc float[4]; var depth = stackalloc float[4];
                    foreach (var point in new[] { (0, 0), (Width / 2, Height / 2), (Width - 1, Height - 1) })
                    {
                        gl.ReadBuffer(ReadBufferMode.ColorAttachment1); gl.ReadPixels(point.Item1, point.Item2, 1, 1, PixelFormat.Rgba, PixelType.Float, position);
                        gl.ReadBuffer(ReadBufferMode.ColorAttachment3); gl.ReadPixels(point.Item1, point.Item2, 1, 1, PixelFormat.Rgba, PixelType.Float, depth);
                        Assert.AreEqual(BitConverter.SingleToInt32Bits(position[2]), BitConverter.SingleToInt32Bits(depth[0]));
                    }
                    gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                }
                borrower.Unbind(); borrower.Dispose(); borrower = null;
                Assert.IsTrue(gl.IsTexture(owner.TextureId[0]), "Disposing the borrower must preserve the shared texture");
                owner.Bind(false); Assert.AreEqual(GLEnum.FramebufferComplete, gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer)); owner.Unbind();
                Assert.AreEqual(GLEnum.NoError, gl.GetError());
            }
            finally
            {
                borrower?.Dispose(); owner?.Dispose();
                foreach (var id in provider.Allocated) gl.DeleteTexture(id);
                Renderer.Provider = previous;
                if (previous != null) Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, previousFbo);
            }
        }

        private sealed class Fixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new();
            private readonly uint[] _programs = new uint[2], _targets = new uint[4];
            private readonly List<uint> _textures = new(), _buffers = new();
            private readonly List<(int Unit, TextureTarget Target, uint Texture)>[] _samplers = { new(), new() };
            private int _building;
            private readonly bool _stress;
            private readonly uint _fbo, _vao;
            private const int Width = 33, Height = 17;
            public GL Gl => _context.Api;

            public Fixture(string Name)
            {
                var root = Root(); var shaders = Path.Combine(root, "Hedra/Shaders");
                string Expand(string Source) => Regex.Replace(Source, "!include<\"([^\"]+)\">",
                    m => Expand(File.ReadAllText(Path.Combine(shaders, m.Groups[1].Value)))).TrimStart('\uFEFF').Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;");
                _stress = Name == "BlendStress";
                var current = _stress ? @"#version 330 core
uniform sampler2D Values; uniform int Pass;
layout(location=0) out vec4 Color;
layout(location=1) out vec4 Position;
layout(location=2) out vec4 Normal;
layout(location=3) out vec4 OutViewDepth;
void main() {
 ivec2 p=(ivec2(gl_FragCoord.xy)+ivec2(Pass*11,Pass*7))%textureSize(Values,0);
 vec4 v=texelFetch(Values,p,0); Color=v; Position=v; Normal=vec4(0.25,0.5,0.75,1);
 OutViewDepth=vec4(Position.zzz,Position.w);
}" : Expand(File.ReadAllText(Path.Combine(shaders, Name + ".frag")));
                var previous = _stress ? current.Replace("layout(location=3) out vec4 OutViewDepth;", "")
                    .Replace("OutViewDepth=vec4(Position.zzz,Position.w);", "")
                    : Expand(File.ReadAllText(Path.Combine(root, "HedraTests/Rendering/Fixtures/DepthBeforeMrt", Name + ".frag")));
                var inputs = Regex.Matches(current, @"(?m)^\s*((?:flat\s+|smooth\s+)?)in\s+(\w+)\s+(\w+)\s*;").Cast<Match>().ToArray();
                var vertex = new StringBuilder("#version 330 core\nuniform float TestOpacity; uniform float TestVisibility; uniform int TestIgnore;\n");
                foreach (var m in inputs) vertex.AppendLine(m.Groups[1].Value + "out " + m.Groups[2].Value + " " + m.Groups[3].Value + ";");
                vertex.AppendLine("void main() { vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2); gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);");
                foreach (var m in inputs)
                {
                    var type = m.Groups[2].Value; var name = m.Groups[3].Value;
                    var value = type switch { "float" => "0.75", "int" => "0", "ivec4" => "ivec4(0)", "vec2" => "vec2(0.25,0.75)",
                        "vec3" => "vec3(0.25,0.5,-6.0)", "vec4" => "vec4(0.25,0.5,-6.0,1.0)", _ => throw new InvalidOperationException(type) };
                    if (name.Contains("ormal") || name == "InNorm" || name == "base_normal") value = type == "vec4" ? "vec4(0,1,0,1)" : "vec3(0,1,0)";
                    if (name.Contains("color", StringComparison.OrdinalIgnoreCase) || name.Contains("tint", StringComparison.OrdinalIgnoreCase)) value = type + "(0.6)";
                    if (name == "pass_height") value = "17.0";
                    if (name == "pass_alpha") value = "TestOpacity";
                    if (name == "Visibility" || name == "pass_visibility") value = "TestVisibility";
                    if (name == "pass_ignoreSSAO") value = "TestIgnore";
                    if (name == "use_shadows" || name == "Config") value = "0.0";
                    vertex.AppendLine(name + " = " + value + ";");
                }
                vertex.AppendLine("}");
                _programs[0] = Link(vertex.ToString(), previous); _programs[1] = Link(vertex.ToString(), current);
                for (var variant = 0; variant < 2; variant++)
                {
                    _building = variant; var program = _programs[variant]; Gl.UseProgram(program);
                    Gl.GetProgram(program, ProgramPropertyARB.ActiveUniformBlocks, out var blockCount);
                    for (var block = 0; block < blockCount; block++)
                    {
                        var buffer = Gl.GenBuffer(); _buffers.Add(buffer); Gl.BindBuffer(BufferTargetARB.UniformBuffer, buffer);
                        var zeros = new byte[16384]; fixed (byte* p = zeros) Gl.BufferData(BufferTargetARB.UniformBuffer, (nuint)zeros.Length, p, BufferUsageARB.StaticDraw);
                        Gl.BindBufferBase(BufferTargetARB.UniformBuffer, (uint)block, buffer); Gl.UniformBlockBinding(program, (uint)block, (uint)block);
                    }
                    var unit = 0;
                    foreach (Match m in Regex.Matches(current, @"uniform\s+(\w+)\s+(\w+)\s*(?:=[^;]+)?;"))
                    {
                        var type = m.Groups[1].Value; var name = m.Groups[2].Value; var location = Gl.GetUniformLocation(program, name);
                        if (location < 0) continue;
                        if (type.StartsWith("sampler", StringComparison.Ordinal)) { Gl.Uniform1(location, unit); BindSampler(type, unit++); }
                        else if (type == "mat4") { var matrix = Matrix4x4.Identity; Gl.UniformMatrix4(location, 1, false, (float*)&matrix); }
                        else if (type == "vec4") Gl.Uniform4(location, 1f, 1f, 1f, 1f);
                        else if (type == "vec3") Gl.Uniform3(location, 1f, 1f, 1f);
                        else if (type == "float") Gl.Uniform1(location, 1f);
                        else if (type == "int" || type == "bool") Gl.Uniform1(location, 0);
                    }
                }
                _fbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
                for (var i = 0; i < 4; i++)
                {
                    _targets[i] = Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, _targets[i]);
                    Gl.TexImage2D(TextureTarget.Texture2D, 0, (int)(i == 3 ? InternalFormat.RG32f : InternalFormat.Rgba32f), Width, Height, 0, PixelFormat.Rgba, PixelType.Float, null);
                    Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0 + i, TextureTarget.Texture2D, _targets[i], 0);
                }
                Assert.AreEqual(GLEnum.FramebufferComplete, Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao);
            }

            private void BindSampler(string Type, int Unit)
            {
                var texture = Gl.GenTexture(); _textures.Add(texture); Gl.ActiveTexture(TextureUnit.Texture0 + Unit);
                var target = Type == "sampler3D" ? TextureTarget.Texture3D : Type == "samplerCube" ? TextureTarget.TextureCubeMap : TextureTarget.Texture2D;
                _samplers[_building].Add((Unit, target, texture));
                Gl.BindTexture(target, texture); var data = Enumerable.Repeat(.5f, _stress ? Width * Height * 4 : 32).ToArray();
                if (_stress)
                {
                    var rng = new Random(43);
                    for (var i = 0; i < data.Length; i += 4)
                    {
                        data[i] = rng.NextSingle(); data[i + 1] = rng.NextSingle();
                        data[i + 2] = (rng.NextSingle() * 2 - 1) * MathF.Pow(2, rng.Next(16));
                        data[i + 3] = rng.NextSingle();
                    }
                }
                fixed (float* p = data)
                {
                    if (target == TextureTarget.Texture3D) Gl.TexImage3D(target, 0, (int)InternalFormat.Rgba32f, 2, 2, 2, 0, PixelFormat.Rgba, PixelType.Float, p);
                    else if (target == TextureTarget.TextureCubeMap)
                        for (var face = 0; face < 6; face++) Gl.TexImage2D(TextureTarget.TextureCubeMapPositiveX + face, 0, (int)InternalFormat.Rgba32f, 2, 2, 0, PixelFormat.Rgba, PixelType.Float, p);
                    else Gl.TexImage2D(target, 0, (int)(Type == "sampler2DShadow" ? InternalFormat.DepthComponent32f : InternalFormat.Rgba32f), (uint)(_stress ? Width : 2), (uint)(_stress ? Height : 2), 0,
                        Type == "sampler2DShadow" ? PixelFormat.DepthComponent : PixelFormat.Rgba, PixelType.Float, p);
                }
                Gl.TexParameter(target, TextureParameterName.TextureMinFilter, (int)GLEnum.Nearest);
                Gl.TexParameter(target, TextureParameterName.TextureMagFilter, (int)GLEnum.Nearest);
                if (Type == "sampler2DShadow") Gl.TexParameter(target, TextureParameterName.TextureCompareMode, (int)GLEnum.CompareRefToTexture);
            }

            public float[][] Draw(bool Direct, bool Blend, int Scenario)
            {
                var program = _programs[Direct ? 1 : 0]; Gl.UseProgram(program);
                foreach (var sampler in _samplers[Direct ? 1 : 0]) { Gl.ActiveTexture(TextureUnit.Texture0 + sampler.Unit); Gl.BindTexture(sampler.Target, sampler.Texture); }
                Gl.Uniform1(Gl.GetUniformLocation(program, "TestOpacity"), Scenario == 1 ? .37f : Scenario == 4 ? 0 : 1);
                Gl.Uniform1(Gl.GetUniformLocation(program, "TestVisibility"), Scenario == 4 ? 0 : 1f);
                Gl.Uniform1(Gl.GetUniformLocation(program, "TestIgnore"), Scenario == 3 ? 1 : 0);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Outline"), Scenario == 2 ? 1 : 0);
                Gl.Uniform1(Gl.GetUniformLocation(program, "Alpha"), Scenario == 1 ? .37f : 1);
                Gl.Uniform1(Gl.GetUniformLocation(program, "useSSR"), Scenario == 3 ? 0 : 1f);
                Gl.Viewport(0, 0, Width, Height); Gl.Disable(EnableCap.DepthTest);
                var outputs = new[] { GLEnum.ColorAttachment0, GLEnum.ColorAttachment1, GLEnum.ColorAttachment2, GLEnum.ColorAttachment3 };
                fixed (GLEnum* p = outputs) Gl.DrawBuffers(Direct ? 4u : 3u, p);
                Gl.ClearColor(.2f, .3f, .4f, .65f); Gl.Clear(ClearBufferMask.ColorBufferBit);
                if (Direct) { var color = stackalloc float[4] { .4f, 0, 0, 0 }; Gl.ClearBuffer(BufferKind.Color, 3, color); }
                if (Blend) Gl.Enable(EnableCap.Blend); else Gl.Disable(EnableCap.Blend);
                Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                for (var pass = 0; pass < (_stress ? 8 : 2); pass++)
                {
                    Gl.Uniform1(Gl.GetUniformLocation(program, "Pass"), pass);
                    Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
                }
                var result = new float[4][];
                for (var i = 0; i < (Direct ? 4 : 3); i++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + i); result[i] = new float[Width * Height * (i == 3 ? 1 : 4)];
                    fixed (float* p = result[i]) Gl.ReadPixels(0, 0, Width, Height, i == 3 ? PixelFormat.Red : PixelFormat.Rgba, PixelType.Float, p);
                }
                return result;
            }

            private uint Link(string Vertex, string Fragment)
            {
                uint Compile(ShaderType Type, string Source)
                {
                    var shader = Gl.CreateShader(Type); Gl.ShaderSource(shader, Source); Gl.CompileShader(shader);
                    Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var status); Assert.AreEqual(1, status, Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vertex = Compile(ShaderType.VertexShader, Vertex); var fragment = Compile(ShaderType.FragmentShader, Fragment);
                var program = Gl.CreateProgram(); Gl.AttachShader(program, vertex); Gl.AttachShader(program, fragment); Gl.LinkProgram(program);
                Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var status); Assert.AreEqual(1, status, Gl.GetProgramInfoLog(program));
                Gl.DeleteShader(vertex); Gl.DeleteShader(fragment); return program;
            }

            public void Dispose()
            {
                Gl.UseProgram(0); foreach (var p in _programs) Gl.DeleteProgram(p);
                foreach (var p in _targets.Concat(_textures)) Gl.DeleteTexture(p);
                foreach (var p in _buffers) Gl.DeleteBuffer(p);
                Gl.DeleteFramebuffer(_fbo); Gl.DeleteVertexArray(_vao); _context.Dispose();
            }
        }
    }
}
