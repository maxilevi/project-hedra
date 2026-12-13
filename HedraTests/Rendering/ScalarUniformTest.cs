using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Shaders;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    public partial class UniformUploadTest
    {
        private sealed class ScalarRecordingProvider : RecordingProvider
        {
            public readonly Dictionary<int, object> Uploaded = new Dictionary<int, object>();
            private readonly Dictionary<(uint, string), int> _locations = new Dictionary<(uint, string), int>();
            public int Calls;
            public bool FailNext;
            public override int GetUniformLocation(uint Program, string Name)
            {
                if (Name.StartsWith("_modelView", StringComparison.Ordinal)) return -1;
                if (!_locations.TryGetValue((Program, Name), out var location)) _locations.Add((Program, Name), location = _locations.Count + 1);
                return location;
            }
            private void Capture<T>(int Location, T Value) where T : unmanaged
            {
                Calls++;
                if (FailNext) { FailNext = false; throw new InvalidOperationException("Simulated value-uniform upload failure"); }
                if (RecordValues) Uploaded[Location] = Value;
            }
            public override void Uniform1(int Location, int Uniform) => Capture(Location, Uniform);
            public override void Uniform1(int Location, float Uniform) => Capture(Location, Uniform);
            public override void Uniform1(int Location, double Uniform) => Capture(Location, Uniform);
            public override void Uniform2(int Location, Vector2 Uniform) => Capture(Location, Uniform);
            public override void Uniform3(int Location, Vector3 Uniform) => Capture(Location, Uniform);
            public override void Uniform4(int Location, Vector4 Uniform) => Capture(Location, Uniform);
            public override void UniformMatrix4x4(int Location, bool Transpose, ref Matrix4x4 Uniform) => Capture(Location, Uniform);
            public override void UniformMatrix3(int Location, bool Transpose, ref Matrix4x4 Uniform) => Capture(Location, Uniform);
            public override void UniformMatrix2(int Location, bool Transpose, ref Matrix4x4 Uniform) => Capture(Location, Uniform);
        }

        private static Shader CreateValueShader(Func<string> Revision = null)
        {
            const string vertex = @"#version 410 core
uniform int Mode;
uniform bool Enabled;
uniform float Scalar;
uniform double Precision;
uniform vec2 Uv;
uniform vec3 Position;
uniform vec4 Tint;
uniform mat4 Transform;
uniform mat3 Normal;
uniform mat2 Warp;
out vec4 varyingColor;
void main() {
    gl_Position = vec4(float(gl_VertexID % 2),float(gl_VertexID / 2),0,1);
    varyingColor = Transform * vec4(Normal * Position, 1.0) + Tint
        + vec4(Warp * Uv, Scalar + float(Precision), float(Mode) + (Enabled ? 1.0 : 0.0));
}";
            const string fragment = "#version 410 core\nin vec4 varyingColor;\nout vec4 color;\nvoid main(){color=varyingColor;}";
            return Shader.Build(new ShaderData { Name = "value-uniform.vert", Source = vertex, SourceFinder = () => vertex + (Revision?.Invoke() ?? "") }, null,
                new ShaderData { Name = "value-uniform.frag", Source = fragment, SourceFinder = () => fragment });
        }

        private ScalarRecordingProvider UseScalarProvider()
        {
            var provider = new ScalarRecordingProvider();
            Renderer.Provider = _gl = provider;
            return provider;
        }

        [Test]
        public void TypedUniformsPreserveBitsAndOwnedDiagnosticSnapshotsForAllValueTypes()
        {
            var provider = UseScalarProvider();
            using var shader = CreateValueShader(); shader.Bind();
            void Check<T>(string Key, T Value) where T : unmanaged
            {
                var calls = provider.Calls;
                shader.SetUniform(Key, Value);
                Assert.AreEqual(calls + 1, provider.Calls);
                var snapshot = (T)shader[Key];
                for (var i = 0; i < 16; i++) shader.SetUniform(Key, Value);
                Assert.AreEqual(calls + 1, provider.Calls, Key);
                AssertValueBits(Value, snapshot);
                AssertValueBits(Value, (T)provider.Uploaded[provider.GetUniformLocation((uint)shader.ShaderId, Key)]);
                shader.SetUniform(Key, default(T));
                AssertValueBits(Value, snapshot);
                Assert.AreEqual(calls + 2, provider.Calls);
            }
            Check("Mode", 7);
            Check("Enabled", 1f); // The legacy bool path also accepts a float upload.
            Check("Scalar", BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)));
            Check("Scalar", BitConverter.Int32BitsToSingle(0x7fc01234));
            Check("Scalar", BitConverter.Int32BitsToSingle(0x7fc05678));
            Check("Precision", BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000)));
            Check("Precision", BitConverter.Int64BitsToDouble(0x7ff8123456789abc));
            Check("Uv", new Vector2(-0f, .25f));
            Check("Position", new Vector3(-7, 11, .5f));
            Check("Tint", new Vector4(.5f, -.5f, float.NaN, -0f));
            foreach (var key in new[] { "Transform", "Normal", "Warp" }) Check(key, Matrices(1)[0]);
        }

        [Test]
        public void TypedUniformsRetryFailuresAndTrackProvidersReloadsAndLegacyWrites()
        {
            var provider = UseScalarProvider(); var revision = "";
            using var shader = CreateValueShader(() => revision); shader.Bind();
            shader.SetUniform("Scalar", .25f);
            var snapshot = shader["Scalar"];
            shader["Scalar"] = .75f;
            shader.SetUniform("Scalar", .25f);
            Assert.AreEqual(3, provider.Calls);
            AssertValueBits(.25f, (float)snapshot);
            provider.FailNext = true;
            Assert.Throws<InvalidOperationException>(() => shader.SetUniform("Scalar", .5f));
            shader.SetUniform("Scalar", .5f); shader.SetUniform("Scalar", .5f);
            Assert.AreEqual(5, provider.Calls, "Failed uploads must retry, successful duplicates must skip");
            var replacement = UseScalarProvider(); shader.Bind();
            shader.SetUniform("Scalar", .5f); shader.SetUniform("Scalar", .5f);
            Assert.AreEqual(1, replacement.Calls);
            Renderer.Provider = _gl = provider; shader.Bind(); shader.SetUniform("Scalar", .5f);
            Assert.AreEqual(6, provider.Calls);
            revision = "\n// rebuilt program"; shader.Reload(); shader.Bind(); shader.SetUniform("Scalar", .5f);
            Assert.AreEqual(7, provider.Calls);
            shader.Unbind();
            Assert.Throws<ArgumentException>(() => shader.SetUniform("Scalar", .5f), "Cached values still require a bound shader");
            shader.Bind();
            Assert.Throws<ArgumentException>(() => shader.SetUniform("Scalar", (short)1));
            Assert.Throws<InvalidCastException>(() => shader.SetUniform("Scalar", 1));
            shader.SetUniform("Scalar", .5f);
            Assert.AreEqual(8, provider.Calls, "Invalid type attempts must not leave a valid cache entry");
            using var arrayShader = CreateShader(4); arrayShader.Bind();
            Assert.Throws<ArgumentException>(() => arrayShader.SetUniform("jointTransforms", Matrix4x4.Identity));
        }

        [Test]
        public void TypedDrawSequencesMatchLegacyValuesAcrossObjectsAndFrames()
        {
            var provider = UseScalarProvider();
            using var reference = CreateValueShader(); using var current = CreateValueShader();
            foreach (var pattern in new[] { 0, 1, 2 })
            for (var frame = 0; frame < 3; frame++)
            for (var actor = 0; actor < 16; actor++)
            {
                reference.Bind(); WriteValueSet(reference, false, actor, frame, pattern);
                current.Bind(); WriteValueSet(current, true, actor, frame, pattern);
                foreach (var key in new[] { "Mode", "Enabled", "Scalar", "Precision", "Uv", "Position", "Tint", "Transform", "Normal", "Warp" })
                {
                    var a = provider.Uploaded[provider.GetUniformLocation((uint)reference.ShaderId, key)];
                    var b = provider.Uploaded[provider.GetUniformLocation((uint)current.ShaderId, key)];
                    switch (a)
                    {
                        case int value: AssertValueBits(value, (int)b); break;
                        case float value: AssertValueBits(value, (float)b); break;
                        case double value: AssertValueBits(value, (double)b); break;
                        case Vector2 value: AssertValueBits(value, (Vector2)b); break;
                        case Vector3 value: AssertValueBits(value, (Vector3)b); break;
                        case Vector4 value: AssertValueBits(value, (Vector4)b); break;
                        case Matrix4x4 value: AssertValueBits(value, (Matrix4x4)b); break;
                        default: Assert.Fail(key); break;
                    }
                }
            }
        }

        [Test]
        public void TypedCameraOverridesStillRestoreRendererMatricesOnBind()
        {
            _gl.CameraUniforms = true;
            using var shader = CreateCameraShader();
            var matrix = Matrix4x4.CreateTranslation(1, 2, 3);
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), Matrix4x4.Identity);
            Renderer.LoadProjection(Matrix4x4.Identity); shader.Bind();
            shader.SetUniform(ShaderManager.ModelViewMatrixName, matrix);
            shader.Bind(); AssertMatrix(Matrix4x4.Identity, _gl.CameraValues[0]);
            shader.SetUniform(ShaderManager.ModelViewMatrixName, matrix);
            AssertMatrix(matrix, _gl.CameraValues[0]);
            shader.Bind(); AssertMatrix(Matrix4x4.Identity, _gl.CameraValues[0]);
        }

        private static void WriteValueSet(Shader Shader, bool Typed, int Actor, int Frame, int Pattern)
        {
            var changed = Pattern == 2 ? Actor : 0;
            var mode = Pattern == 2 ? Actor : Pattern == 1 ? Actor % 2 : 0;
            var enabled = Pattern == 2 ? Actor % 2 : 1;
            var scalar = Pattern == 2 ? Actor * .001f + Frame * .01f : Frame * .01f;
            var position = new Vector3(changed, 2, 3);
            var tint = new Vector4(changed * .001f, .5f, .75f, 1);
            var transform = Matrix4x4.CreateTranslation(changed, 2, 3);
            if (Typed)
            {
                Shader.SetUniform("Mode", mode); Shader.SetUniform("Enabled", enabled);
                Shader.SetUniform("Scalar", scalar); Shader.SetUniform("Precision", (double)scalar);
                Shader.SetUniform("Uv", new Vector2(changed, .5f)); Shader.SetUniform("Position", position);
                Shader.SetUniform("Tint", tint); Shader.SetUniform("Transform", transform);
                Shader.SetUniform("Normal", transform); Shader.SetUniform("Warp", transform);
            }
            else
            {
                Shader["Mode"] = mode; Shader["Enabled"] = enabled;
                Shader["Scalar"] = scalar; Shader["Precision"] = (double)scalar;
                Shader["Uv"] = new Vector2(changed, .5f); Shader["Position"] = position;
                Shader["Tint"] = tint; Shader["Transform"] = transform;
                Shader["Normal"] = transform; Shader["Warp"] = transform;
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MeasureValueUniformSubmission(int Pattern)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_VALUE_UNIFORM_BENCHMARK") != "1") Assert.Ignore("Opt-in value uniform CPU benchmark");
            var provider = UseScalarProvider(); provider.RecordValues = false;
            using var shader = CreateValueShader(); shader.Bind();
            MeasureValueSubmission(shader, provider, Pattern, "managed");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void MeasureNativeValueUniformSubmission(int Pattern)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_VALUE_UNIFORM_BENCHMARK") != "1") Assert.Ignore("Opt-in windowless value uniform CPU/driver benchmark, no draws");
            WithNativeGl(gl =>
            {
                using var shader = CreateValueShader(); shader.Bind();
                MeasureValueSubmission(shader, null, Pattern, "native");
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
            });
        }

        private static void MeasureValueSubmission(Shader Shader, ScalarRecordingProvider Provider, int Pattern, string Backend)
        {
            const int actors = 1024, frames = 16;
            var samples = new[] { new double[15], new double[15] };
            var allocations = new[] { new long[15], new long[15] };
            var calls = new double[2];
            for (var sample = -4; sample < 15; sample++)
            for (var order = 0; order < 2; order++)
            {
                var variant = (sample + order + 4) % 2;
                // Each variant starts with its own caches populated. Allocation
                // measurements cover steady draws, not switching API variants.
                WriteValueSet(Shader, variant == 1, 0, -1, Pattern);
                if (Provider != null) Provider.Calls = 0;
                var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++) WriteValueSet(Shader, variant == 1, actor, frame, Pattern);
                if (sample < 0) continue;
                samples[variant][sample] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                calls[variant] = Provider == null ? -1 : Provider.Calls / (double)frames;
            }
            for (var i = 0; i < 2; i++) Array.Sort(samples[i]);
            TestContext.Progress.WriteLine($"VALUE_UNIFORM_BENCH backend={Backend} pattern={Pattern} actors={actors} assignments_per_actor=10 original_ms={samples[0][7]:F6} typed_ms={samples[1][7]:F6} original_bytes={allocations[0].Average():F0} typed_bytes={allocations[1].Average():F0} original_calls={calls[0]:F3} typed_calls={calls[1]:F3} draws=0");
        }

        [Test]
        public unsafe void TypedUniformsMatchLegacyDriverBitsForEveryValueType()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_VALUE_UNIFORM_CHECK") != "1") Assert.Ignore("Opt-in windowless value uniform driver-state check");
            WithNativeGl(gl =>
            {
                using var shader = CreateValueShader(); shader.Bind();
                void Check<T>(string Key, T Value, int Components, bool Integer = false, bool Double = false) where T : unmanaged
                {
                    var location = gl.GetUniformLocation((uint)shader.ShaderId, Key);
                    Assert.GreaterOrEqual(location, 0, Key);
                    byte[] Read()
                    {
                        var bytes = new byte[Components * (Double ? 8 : 4)];
                        fixed (byte* data = bytes)
                        {
                            if (Integer) gl.GetUniform((uint)shader.ShaderId, location, (int*)data);
                            else if (Double) gl.GetUniform((uint)shader.ShaderId, location, (double*)data);
                            else gl.GetUniform((uint)shader.ShaderId, location, (float*)data);
                        }
                        return bytes;
                    }
                    shader[Key] = Value; var expected = Read();
                    shader[Key] = default(T);
                    shader.SetUniform(Key, Value); var actual = Read();
                    CollectionAssert.AreEqual(expected, actual, Key);
                    shader.SetUniform(Key, Value); CollectionAssert.AreEqual(expected, Read(), Key + " cached");
                }
                Check("Mode", 7, 1, true); Check("Enabled", 1f, 1, true);
                foreach (var bits in new[] { 0, unchecked((int)0x80000000), 0x7fc01234, 0x7fc05678, 0x3f123456 })
                    Check("Scalar", BitConverter.Int32BitsToSingle(bits), 1);
                Check("Precision", BitConverter.Int64BitsToDouble(0x3ff123456789abcd), 1, Double: true);
                Check("Uv", new Vector2(-0f, .5f), 2);
                Check("Position", new Vector3(-3, 5, 7), 3);
                Check("Tint", new Vector4(.1f, .3f, -.5f, -0f), 4);
                Check("Transform", Matrices(1)[0], 16);
                Check("Normal", Matrices(1)[0], 9); Check("Warp", Matrices(1)[0], 4);
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
                TestContext.Progress.WriteLine($"GL_VALUE_UNIFORM_CHECK types=int,bool,float,double,vec2,vec3,vec4,mat2,mat3,mat4 signed_zero_and_nan=true identical_bits=true renderer={gl.GetStringS(Silk.NET.OpenGL.StringName.Renderer)}");
            });
        }

        private static void AssertValueBits<T>(T Expected, T Actual) where T : unmanaged => Assert.IsTrue(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Expected, 1))
                .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Actual, 1))), typeof(T).Name);
    }
}
