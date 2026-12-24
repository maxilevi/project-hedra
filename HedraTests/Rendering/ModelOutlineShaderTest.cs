using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Hedra.Engine.Management;
using NUnit.Framework;
using Silk.NET.OpenGL;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class ModelOutlineShaderTest
    {
        private const string Vertex = @"#version 330 core
uniform mat4 _modelViewMatrix;
uniform int Grid;
uniform ivec4 Flags;
uniform int IgnoreSsao, VisibilityMode;
uniform float Opacity;
out vec4 raw_color, Color, IColor, Coords, pass_color, pass_coords;
out float Visibility, pass_visibility, pass_alpha, pass_height;
out vec3 InPos, InNorm, LightDir, vertex_position, base_vertex_position, base_normal, pass_normal, pass_position;
out vec4 pass_tint, pass_baseTint, pass_botColor, pass_topColor;
flat out ivec4 pass_ditherFogTextureShadows;
flat out int pass_ignoreSSAO;
void main() {
    vec2 corners[6] = vec2[](vec2(0,0),vec2(1,0),vec2(0,1),vec2(0,1),vec2(1,0),vec2(1,1));
    vec2 cell = vec2(gl_InstanceID % Grid, gl_InstanceID / Grid);
    vec2 p = (cell + corners[gl_VertexID]) / float(Grid);
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
    Color = vec4(.2 + p.x * .3, .4, .7, Opacity); pass_color = Color; raw_color = Color; IColor = Color;
    InPos = vec3(p * 4.0, -.3); pass_position = InPos; vertex_position = InPos; base_vertex_position = InPos;
    InNorm = normalize(vec3(.2 + p.x * .3, .7, p.y * .4)); base_normal = InNorm; pass_normal = InNorm;
    Coords = vec4(p * 1.8 - .9, p.y * .6, 1.0); pass_coords = Coords;
    Visibility = VisibilityMode == 0 ? .83 : p.x * .012 - .001;
    pass_visibility = Visibility; pass_alpha = Opacity; LightDir = vec3(0,1,0);
    pass_tint = vec4(1); pass_baseTint = vec4(.1); pass_ditherFogTextureShadows = Flags; pass_ignoreSSAO = IgnoreSsao;
    pass_height = 512.0; pass_botColor = vec4(.1,.3,.6,1); pass_topColor = vec4(.6,.7,.9,1);
}";

        [TestCase("ObjectMesh", 1, 1)]
        [TestCase("AnimatedModel", 1, 1)]
        [TestCase("ObjectMesh", 3, 7)]
        [TestCase("AnimatedModel", 3, 7)]
        [TestCase("ObjectMesh", 129, 73)]
        [TestCase("AnimatedModel", 129, 73)]
        [TestCase("ObjectMesh", 512, 512)]
        [TestCase("AnimatedModel", 512, 512)]
        [TestCase("ObjectMesh", 1920, 1080)]
        [TestCase("AnimatedModel", 1920, 1080)]
        [TestCase("ObjectMesh", 1919, 1079)]
        [TestCase("AnimatedModel", 1919, 1079)]
        public void OutlineBranchPreservesAllRenderTargets(string Kind, int Width, int Height)
        {
            Require("HEDRA_GL_MODEL_OUTLINE_CHECK");
            using var fixture = new Fixture(Kind, Width, Height);
            var cases = 0;
            var scenarios = Width > 512 ? 1 : 8;
            foreach (var view in new[] { Matrix4x4.Identity,
                Matrix4x4.CreateRotationY(.37f) * Matrix4x4.CreateTranslation(13,-17,23),
                Matrix4x4.CreateScale(.7f,1.3f,.9f) * Matrix4x4.CreateRotationX(.53f) * Matrix4x4.CreateRotationZ(.17f) })
            foreach (var outline in new[] { false, true })
            for (var scenario = 0; scenario < scenarios; scenario++)
            {
                fixture.Configure(view, outline, 1, scenario);
                var expected = fixture.Read(0); var actual = fixture.Read(1);
                for (var i = 0; i < expected.Length; i++)
                {
                    if (!float.IsFinite(expected[i]) || !float.IsFinite(actual[i])) Assert.Fail("Nonfinite output");
                    /* Creatures are shaded differently than the reference on purpose, so for their surface color
                       only check that the same pixels are drawn. */
                    if (Kind == "AnimatedModel" && !outline && i < expected.Length / 3)
                    {
                        if (expected[i] == -1 != (actual[i] == -1))
                            Assert.Fail($"{Kind}: scenario={scenario} component={i} is only drawn by one of the shaders");
                        continue;
                    }
                    if (BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(actual[i]))
                        Assert.Fail($"{Kind}: scenario={scenario} outline={outline} component={i} {expected[i]:R} vs {actual[i]:R}");
                }
                if (scenario == 0) Assert.IsTrue(actual.Take(actual.Length / 3).Any(value => value != -1), "Reference geometry must draw active pixels");
                if (scenario == 6 && Kind == "AnimatedModel") Assert.IsTrue(actual.All(value => value == -1), "Transparent animated geometry must stay discarded");
                cases++;
            }
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"MODEL_OUTLINE_CHECK kind={Kind} size={Width}x{Height} cases={cases} matches_reference=true");
        }

        private static string Root()
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName,"Hedra/Shaders/ObjectMesh.frag"))) root = root.Parent;
            return root?.FullName ?? throw new DirectoryNotFoundException("Model shader sources");
        }

        [Test]
        public void PackedModelShaderSourcesMatchProduction()
        {
            var assets = new CompressedAssetProvider(); assets.ReloadShaderSources();
            string Normalize(string Source) => string.Join("\n",Source.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
            foreach (var name in new[] { "ObjectMesh.vert", "ObjectMesh.frag", "AnimatedModel.vert", "AnimatedModel.frag" })
            {
                var source = File.ReadAllText(Path.Combine(Root(),"Hedra/Shaders",name));
                Assert.AreEqual(Normalize(source),Normalize(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory,"Shaders",name))),name+" copy");
                Assert.AreEqual(Normalize(source),Normalize(assets.ReadShader("Shaders/"+name)),name+" packed");
            }
        }

        [TestCase("ObjectMesh", 1, false)]
        [TestCase("ObjectMesh", 1, true)]
        [TestCase("AnimatedModel", 1, false)]
        [TestCase("AnimatedModel", 1, true)]
        [TestCase("ObjectMesh", 128, true)]
        [TestCase("ObjectMesh", 128, false)]
        [TestCase("AnimatedModel", 128, true)]
        [TestCase("AnimatedModel", 128, false)]
        public void MeasureOutlineFragmentPass(string Kind, int Grid, bool Outline)
        {
            Require("HEDRA_GL_MODEL_OUTLINE_BENCHMARK");
            using var fixture = new Fixture(Kind, 1024, 1024);
            fixture.Configure(Matrix4x4.CreateRotationY(.37f) * Matrix4x4.CreateTranslation(13,-17,23), Outline, Grid);
            var samples = new[] { new double[15], new double[15] };
            for (var sample = -6; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 6) % 2; var milliseconds = 0.0;
                for (var draw = 0; draw < 8; draw++) milliseconds += fixture.Measure(variant);
                if (sample >= 0) samples[variant][sample] = milliseconds / 8;
            }
            foreach (var row in samples) Array.Sort(row);
            Assert.AreEqual(GLEnum.NoError, fixture.Gl.GetError());
            TestContext.Progress.WriteLine($"MODEL_OUTLINE_BENCH kind={Kind} grid={Grid} outline={Outline} pixels=1048576 original_gpu_ms={samples[0][7]:F6} optimized_gpu_ms={samples[1][7]:F6} renderer={fixture.Gl.GetStringS(StringName.Renderer)}");
        }

        private static void Require(string Name)
        {
            if (Environment.GetEnvironmentVariable(Name) != "1" || !OperatingSystem.IsMacOS()) Assert.Ignore("Opt-in CGL model outline check/benchmark");
        }
        private sealed class Fixture : IDisposable
        {
            private readonly HeadlessOpenGLContext _context = new HeadlessOpenGLContext();
            private readonly uint[] _programs = new uint[2], _targets = new uint[3];
            private readonly uint _fbo, _vao, _shadow, _noise, _query;
            private readonly int _width, _height;
            private int _grid;
            public GL Gl => _context.Api;
            public Fixture(string Kind, int Width, int Height)
            {
                _width = Width; _height = Height;
                var root = Root();
                var shaders = Path.Combine(root,"Hedra/Shaders");
                string Expand(string Source) => Regex.Replace(Source, "!include<\"([^\"]+)\">", match => Expand(File.ReadAllText(Path.Combine(shaders,match.Groups[1].Value))));
                var source = Expand(File.ReadAllText(Path.Combine(root,"HedraTests/Rendering/Fixtures",Kind + "-before-outline-guard.frag")))
                    .Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;");
                /* The reference predates the color grading. */
                const string ungraded = "linear_to_srbg(Color.xyz * ShadowVisibility * (pass_tint.rgb + pass_baseTint.rgb) * (tex + 1.0))";
                if (Kind == "ObjectMesh")
                {
                    StringAssert.Contains(ungraded, source);
                    source = source.Replace(ungraded, "grade(" + ungraded + ")");
                }
                var candidate = Expand(File.ReadAllText(Path.Combine(shaders,Kind + ".frag")))
                    .Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;");
                _programs[0] = Link(Vertex,source); _programs[1] = Link(Vertex,candidate);
                var productionVertex = Expand(File.ReadAllText(Path.Combine(shaders,Kind + ".vert")))
                    .Replace("#version 330 core", "#version 330 core\nuniform mat4 _modelViewMatrix;\nuniform mat4 _modelViewProjectionMatrix;");
                var productionPair = Link(productionVertex,candidate); Gl.DeleteProgram(productionPair);
                foreach (var program in _programs)
                {
                    Gl.UseProgram(program); Set(program,"ShadowTex",0); Set(program,"noiseTexture",1);
                    Set(program,"UseFog",1); Set(program,"UseShadows",1); Set(program,"UseNoise",1);
                    Gl.Uniform4(Gl.GetUniformLocation(program,"Tint"),1f,1f,1f,1f);
                    Gl.Uniform4(Gl.GetUniformLocation(program,"OutlineColor"),.2f,.7f,.3f,.9f);
                    Gl.Uniform1(Gl.GetUniformLocation(program,"Alpha"),.7f); Gl.Uniform1(Gl.GetUniformLocation(program,"Time"),.137f);
                }
                _shadow = Gl.GenTexture(); Gl.ActiveTexture(TextureUnit.Texture0); Gl.BindTexture(TextureTarget.Texture2D,_shadow);
                var depths = Enumerable.Range(0,2048*2048).Select(i => ((i/2048/7+i%2048/9)&1)==0 ? .25f : .75f).ToArray();
                fixed (float* data=depths) Gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.DepthComponent16,2048,2048,0,PixelFormat.DepthComponent,PixelType.Float,data);
                Parameters(TextureTarget.Texture2D);
                Gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)GLEnum.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)GLEnum.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureCompareMode,(int)GLEnum.CompareRefToTexture);
                Gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureCompareFunc,(int)GLEnum.Lequal);
                _noise=Gl.GenTexture(); Gl.ActiveTexture(TextureUnit.Texture1); Gl.BindTexture(TextureTarget.Texture3D,_noise);
                var noise=Enumerable.Range(0,512).Select(i => (i%17)/17f).ToArray();
                fixed(float* data=noise) Gl.TexImage3D(TextureTarget.Texture3D,0,InternalFormat.R32f,8,8,8,0,PixelFormat.Red,PixelType.Float,data);
                Parameters(TextureTarget.Texture3D);
                _fbo=Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer,_fbo); Gl.ActiveTexture(TextureUnit.Texture2);
                for(var i=0;i<3;i++)
                {
                    _targets[i]=Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D,_targets[i]);
                    Gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba32f,(uint)Width,(uint)Height,0,PixelFormat.Rgba,PixelType.Float,null);
                    Parameters(TextureTarget.Texture2D);
                    Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,FramebufferAttachment.ColorAttachment0+i,TextureTarget.Texture2D,_targets[i],0);
                }
                GLEnum* buffers=stackalloc GLEnum[3] { GLEnum.ColorAttachment0,GLEnum.ColorAttachment1,GLEnum.ColorAttachment2 }; Gl.DrawBuffers(3,buffers);
                Assert.AreEqual(GLEnum.FramebufferComplete,Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                _vao=Gl.GenVertexArray(); Gl.BindVertexArray(_vao); _query=Gl.GenQuery();
                Gl.Viewport(0,0,(uint)Width,(uint)Height); Assert.AreEqual(GLEnum.NoError,Gl.GetError());
            }
            private void Set(uint Program,string Name,int Value) => Gl.Uniform1(Gl.GetUniformLocation(Program,Name),Value);
            private void Parameters(TextureTarget Target)
            {
                Gl.TexParameter(Target,TextureParameterName.TextureMinFilter,(int)GLEnum.Linear);
                Gl.TexParameter(Target,TextureParameterName.TextureMagFilter,(int)GLEnum.Linear);
                Gl.TexParameter(Target,TextureParameterName.TextureWrapS,(int)GLEnum.Repeat);
                Gl.TexParameter(Target,TextureParameterName.TextureWrapT,(int)GLEnum.Repeat);
            }
            public void Configure(Matrix4x4 View,bool Outline,int Grid,int Scenario = 0)
            {
                _grid=Grid;
                foreach(var program in _programs)
                {
                    Gl.UseProgram(program); Set(program,"Outline",Outline?1:0); Set(program,"Grid",Grid);
                    var fog = Scenario == 1 || Scenario == 7 ? 0 : 1;
                    var noise = Scenario == 3 || Scenario == 7 ? 0 : 1;
                    var shadows = Scenario == 4 || Scenario == 7 ? 0 : 1;
                    Set(program,"UseFog",fog); Set(program,"UseNoise",noise); Set(program,"UseShadows",shadows);
                    Set(program,"IgnoreSsao",Scenario == 3 ? 1 : 0); Set(program,"VisibilityMode",Scenario == 5 ? 1 : 0);
                    Gl.Uniform4(Gl.GetUniformLocation(program,"Flags"),Scenario == 2 ? 1 : 0,fog,noise,shadows);
                    var opacity = Scenario == 6 ? 0f : Scenario == 7 ? .17f : .7f;
                    Gl.Uniform1(Gl.GetUniformLocation(program,"Opacity"),opacity); Gl.Uniform1(Gl.GetUniformLocation(program,"Alpha"),opacity);
                    Gl.Uniform1(Gl.GetUniformLocation(program,"Time"),Scenario == 7 ? -3.7f : .137f);
                    Gl.UniformMatrix4(Gl.GetUniformLocation(program,"_modelViewMatrix"),1,false,(float*)&View);
                }
            }
            private void Draw(int Variant) { Gl.UseProgram(_programs[Variant]); Gl.DrawArraysInstanced(PrimitiveType.Triangles,0,6,(uint)(_grid*_grid)); }
            public double Measure(int Variant)
            {
                Gl.Finish(); Gl.BeginQuery(QueryTarget.TimeElapsed,_query); Draw(Variant); Gl.EndQuery(QueryTarget.TimeElapsed);
                Gl.GetQueryObject(_query,QueryObjectParameterName.QueryResult,out ulong ns); return ns/1000000.0;
            }
            public float[] Read(int Variant)
            {
                Gl.ClearColor(-1,-1,-1,-1); Gl.Clear(ClearBufferMask.ColorBufferBit); Draw(Variant);
                var result=new float[_width*_height*12];
                fixed(float* data=result) for(var i=0;i<3;i++)
                {
                    Gl.ReadBuffer(ReadBufferMode.ColorAttachment0+i);
                    Gl.ReadPixels(0,0,(uint)_width,(uint)_height,PixelFormat.Rgba,PixelType.Float,data+i*_width*_height*4);
                }
                return result;
            }
            private uint Link(string VertexSource,string FragmentSource)
            {
                uint Compile(ShaderType Type,string Source)
                {
                    var shader=Gl.CreateShader(Type); Gl.ShaderSource(shader,Source); Gl.CompileShader(shader);
                    Gl.GetShader(shader,ShaderParameterName.CompileStatus,out var status); Assert.AreEqual(1,status,Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vertex=Compile(ShaderType.VertexShader,VertexSource); var fragment=Compile(ShaderType.FragmentShader,FragmentSource);
                var program=Gl.CreateProgram(); Gl.AttachShader(program,vertex); Gl.AttachShader(program,fragment); Gl.LinkProgram(program);
                Gl.GetProgram(program,ProgramPropertyARB.LinkStatus,out var linked); Assert.AreEqual(1,linked,Gl.GetProgramInfoLog(program));
                Gl.DeleteShader(vertex); Gl.DeleteShader(fragment); return program;
            }
            public void Dispose()
            {
                Gl.UseProgram(0); foreach(var program in _programs) Gl.DeleteProgram(program); foreach(var target in _targets) Gl.DeleteTexture(target);
                Gl.DeleteTexture(_shadow); Gl.DeleteTexture(_noise); Gl.DeleteFramebuffer(_fbo); Gl.DeleteVertexArray(_vao); Gl.DeleteQuery(_query); _context.Dispose();
            }
        }
    }
}
