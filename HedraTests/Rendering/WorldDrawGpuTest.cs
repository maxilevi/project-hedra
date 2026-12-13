using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra.Engine.Rendering.Core;
using NUnit.Framework;
using Silk.NET.OpenGL;
using EngineGl = Hedra.Engine.Windowing;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public unsafe class WorldDrawGpuTest
    {
        private sealed class Driver : IDisposable
        {
            private const uint Size = 64;
            private readonly HeadlessOpenGLContext _context;
            public readonly GL Gl;
            public readonly GLProvider Provider;
            private uint _vao, _indices, _fbo, _color, _depth, _program, _query;
            public Driver(int Chunks)
            {
                _context = new HeadlessOpenGLContext(); Gl = _context.Api;
                try
                {
                    Provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
                    typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Provider, Gl);
                    _vao = Gl.GenVertexArray(); Gl.BindVertexArray(_vao);
                    _indices = Gl.GenBuffer(); Gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _indices);
                    var indices = Enumerable.Range(0, Chunks * 3).Select(i => (uint)i).ToArray();
                    fixed (uint* ptr = indices) Gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
                    _color = Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, _color);
                    Gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, Size, Size, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
                    _depth = Gl.GenRenderbuffer(); Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
                    Gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, Size, Size);
                    _fbo = Gl.GenFramebuffer(); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
                    Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _color, 0);
                    Gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
                    Gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
                    Assert.AreEqual(GLEnum.FramebufferComplete, Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                    _program = Link(@"#version 410 core
flat out vec4 c;
void main() {
 vec2 p[3] = vec2[3](vec2(-1,-1),vec2(3,-1),vec2(-1,3));
 int id = gl_VertexID / 3;
 gl_Position = vec4(p[gl_VertexID % 3], float(id % 17) / 9.0 - .9, 1);
 c = vec4(float((id*13)%17)/16.0,float((id*7)%19)/18.0,float(id%11)/10.0,.25);
}", @"#version 410 core
flat in vec4 c;
layout(location=0) out vec4 color;
void main() { color = c; }");
                    Gl.UseProgram(_program); Gl.Viewport(0, 0, Size, Size);
                    Gl.Disable(EnableCap.CullFace); Gl.Disable(EnableCap.Dither);
                    Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                    _query = Gl.GenQuery(); Check();
                }
                catch { Dispose(); throw; }
            }
            public void Configure(int Mode)
            {
                if ((Mode & 1) != 0) Gl.Enable(EnableCap.DepthTest); else Gl.Disable(EnableCap.DepthTest);
                if ((Mode & 2) != 0) Gl.Enable(EnableCap.Blend); else Gl.Disable(EnableCap.Blend);
                Gl.DepthFunc(DepthFunction.Less); Gl.DepthMask(true);
                Gl.ClearColor(.13f, .27f, .39f, 1); Gl.ClearDepth(1);
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            }
            public void Draw(int Variant, uint[] Counts, IntPtr[] Offsets, int Count, bool Fallback)
            {
                if (Fallback)
                {
                    for (var i = 0; i < Count; i++) Provider.DrawElements(EngineGl.PrimitiveType.Triangles, (int)Counts[i], EngineGl.DrawElementsType.UnsignedInt, Offsets[i]);
                }
                else if (Variant == 0) LegacyDraw(Counts, Offsets, Count);
                else Provider.MultiDrawElements(EngineGl.PrimitiveType.Triangles, Counts, EngineGl.DrawElementsType.UnsignedInt, Offsets, Count);
            }
            private void LegacyDraw(uint[] Counts, IntPtr[] Offsets, int Count)
            {
                var pointers = stackalloc byte[IntPtr.Size * Offsets.Length];
                var array = (void**)pointers;
                for (var i = 0; i < Offsets.Length; i++) array[i] = Offsets[i].ToPointer();
                fixed (uint* counts = Counts) Gl.MultiDrawElements(PrimitiveType.Triangles, counts, DrawElementsType.UnsignedInt, array, (uint)Count);
            }
            public byte[] Read()
            {
                var result = new byte[Size * Size * 4];
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                fixed (byte* ptr = result) Gl.ReadPixels(0, 0, Size, Size, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
                Check(); return result;
            }
            public (double Cpu, double Gpu) Measure(int Variant, uint[] Counts, IntPtr[] Offsets, int Count, bool Fallback)
            {
                Configure(1); Gl.Finish();
                Gl.BeginQuery(QueryTarget.TimeElapsed, _query);
                var start = Stopwatch.GetTimestamp();
                for (var batch = 0; batch < 9; batch++) Draw(Variant, Counts, Offsets, Count, Fallback);
                var cpu = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                Gl.EndQuery(QueryTarget.TimeElapsed);
                Gl.GetQueryObject(_query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                return (cpu, nanoseconds / 1000000.0);
            }
            public void Check() => Assert.AreEqual(GLEnum.NoError, Gl.GetError());
            private uint Link(string Vertex, string Fragment)
            {
                uint Compile(ShaderType Type, string Source)
                {
                    var shader = Gl.CreateShader(Type); Gl.ShaderSource(shader, Source); Gl.CompileShader(shader);
                    Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var valid);
                    Assert.AreEqual(1, valid, Gl.GetShaderInfoLog(shader)); return shader;
                }
                var vertex = Compile(ShaderType.VertexShader, Vertex); var fragment = Compile(ShaderType.FragmentShader, Fragment);
                var program = Gl.CreateProgram(); Gl.AttachShader(program, vertex); Gl.AttachShader(program, fragment); Gl.LinkProgram(program);
                Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked); Assert.AreEqual(1, linked, Gl.GetProgramInfoLog(program));
                Gl.DeleteShader(vertex); Gl.DeleteShader(fragment); return program;
            }
            public void Dispose()
            {
                Gl.UseProgram(0); Gl.BindVertexArray(0); Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                Gl.DeleteProgram(_program); Gl.DeleteQuery(_query); Gl.DeleteTexture(_color); Gl.DeleteRenderbuffer(_depth);
                Gl.DeleteFramebuffer(_fbo); Gl.DeleteBuffer(_indices); Gl.DeleteVertexArray(_vao); _context.Dispose();
            }
        }
        private static void Require(string EnvironmentVariable)
        {
            if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1" || !OperatingSystem.IsMacOS())
                Assert.Ignore("Opt-in macOS windowless CGL check; creates no game or window");
        }
        [TestCase(false)]
        [TestCase(true)]
        public void PackedCommandsMatchGpuPixelsIncludingDepthBlendAndUnusedArrayTails(bool Fallback)
        {
            Require("HEDRA_GL_DRAW_CHECK");
            using var driver = new Driver(1024);
            var checks = 0;
            foreach (var percent in new[] { 0, 1, 5, 50, 100 })
            foreach (var mode in new[] { 0, 1, 2, 3 })
            {
                var (buffer, pairs, visible) = WorldDrawCommandsTest.Scene(1024, percent);
                pairs.Reverse();
                var oldCounts = new uint[1024]; var oldOffsets = new IntPtr[1024];
                var oldCount = WorldDrawCommandsTest.LegacyBuildCounts(pairs, visible, oldCounts, oldOffsets);
                var count = buffer.BuildCounts(visible);
                for (var i = count; i < buffer.Counts.Length; i++) { buffer.Counts[i] = 3; buffer.Offsets[i] = (IntPtr)(i * 12); }
                driver.Configure(mode); driver.Draw(0, oldCounts, oldOffsets, oldCount, Fallback); var expected = driver.Read();
                driver.Configure(mode); driver.Draw(1, buffer.Counts, buffer.Offsets, count, Fallback); var actual = driver.Read();
                CollectionAssert.AreEqual(expected, actual, $"percent={percent} mode={mode} fallback={Fallback}"); checks++;
            }
            TestContext.Progress.WriteLine($"GL_DRAW_COMMAND_CHECK fallback={Fallback} scenarios={checks} identical_pixels=true renderer={driver.Gl.GetStringS(StringName.Renderer)}");
        }
        [Test]
        public void NativeSubmissionPinsLargeOffsetCapacityWithoutUsingItAsTheDrawCount()
        {
            Require("HEDRA_GL_DRAW_CHECK");
            using var driver = new Driver(1);
            var counts = new[] { 3u }; var large = new IntPtr[1000000];
            driver.Configure(0); driver.Draw(0, counts, new[] { IntPtr.Zero }, 1, false); var expected = driver.Read();
            driver.Configure(0); driver.Draw(1, counts, large, 1, false);
            CollectionAssert.AreEqual(expected, driver.Read());
        }
        [TestCase(1024, 0, false)]
        [TestCase(1024, 1, false)]
        [TestCase(1024, 5, false)]
        [TestCase(1024, 50, false)]
        [TestCase(1024, 100, false)]
        [TestCase(1024, 5, true)]
        [TestCase(1024, 100, true)]
        public void MeasureNativeSubmission(int Chunks, int Percent, bool Fallback)
        {
            Require("HEDRA_GL_DRAW_BENCHMARK");
            using var driver = new Driver(Chunks);
            var (buffer, pairs, visible) = WorldDrawCommandsTest.Scene(Chunks, Percent);
            var oldCounts = new uint[Chunks]; var oldOffsets = new IntPtr[Chunks];
            var oldCount = WorldDrawCommandsTest.LegacyBuildCounts(pairs, visible, oldCounts, oldOffsets);
            var count = buffer.BuildCounts(visible);
            var cpu = new[] { new double[15], new double[15] }; var gpu = new[] { new double[15], new double[15] };
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (order + (sample & 1)) & 1;
                var value = variant == 0 ? driver.Measure(0, oldCounts, oldOffsets, oldCount, Fallback)
                    : driver.Measure(1, buffer.Counts, buffer.Offsets, count, Fallback);
                if (sample < 0) continue;
                cpu[variant][sample] = value.Cpu; gpu[variant][sample] = value.Gpu;
            }
            driver.Check();
            for (var variant = 0; variant < 2; variant++)
            {
                Array.Sort(cpu[variant]); Array.Sort(gpu[variant]);
                TestContext.Progress.WriteLine($"GL_DRAW_COMMAND_BENCH chunks={Chunks} visible_percent={Percent} fallback={Fallback} legacy={variant == 0} batches=9 cpu_median_ms={cpu[variant][7]:F6} gpu_elapsed_median_ms={gpu[variant][7]:F6} command_slots={(variant == 0 ? oldCount : count)} renderer={driver.Gl.GetStringS(StringName.Renderer)}");
            }
        }
    }
}
