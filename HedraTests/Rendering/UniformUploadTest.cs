using System;
using System.Diagnostics;
using System.Buffers;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Runtime.Serialization;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Game;
using Moq;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    [NonParallelizable]
    public partial class UniformUploadTest
    {
        private IGLProvider _previousGl;
        private IAssetProvider _previousAssets;
        private bool _testing;
        private uint _bound;
        private Matrix4x4 _view, _projection, _mvp, _cameraView;
        private RecordingProvider _gl;

        private class RecordingProvider : DummyGLProvider
        {
            private int _program = 100;
            public readonly Matrix4x4[] Values = new Matrix4x4[64];
            public int ScalarCalls;
            public int Matrix3Calls;
            public int BulkCalls;
            public bool LastTranspose;
            public bool RecordValues = true;
            public bool InactiveFirst;
            public bool CameraUniforms;
            public int CameraCalls;
            public bool ProjectionUniformInactive;
            public int FailCameraLocation;
            public readonly Matrix4x4[] CameraValues = new Matrix4x4[2];
            public int Stride = 1;
            public override int CreateProgram() => _program++;
            public override int GetUniformLocation(uint Program, string Name)
            {
                if (CameraUniforms && Name == ShaderManager.ModelViewMatrixName) return 501;
                if (CameraUniforms && Name == ShaderManager.ModelViewProjectionName) return ProjectionUniformInactive ? -1 : 502;
                var start = Name.IndexOf('[');
                if (start < 0 || !Name.EndsWith("]")) return -1;
                var index = int.Parse(Name.AsSpan(start + 1, Name.Length - start - 2));
                return InactiveFirst && index == 0 ? -1 : 10 + index * Stride;
            }
            public override void UniformMatrix4x4(int Location, bool Transpose, ref Matrix4x4 Uniform)
            {
                ScalarCalls++;
                LastTranspose = Transpose;
                if (Location == 501 || Location == 502)
                {
                    CameraCalls++;
                    if (FailCameraLocation == Location) { FailCameraLocation = 0; throw new InvalidOperationException("Simulated uniform upload failure"); }
                    if (RecordValues) CameraValues[Location - 501] = Uniform;
                    return;
                }
                if (RecordValues && Location >= 0) Values[(Location - 10) / Stride] = Uniform;
            }
            public override void UniformMatrix3(int Location, bool Transpose, ref Matrix4x4 Uniform)
            {
                Matrix3Calls++;
                if (RecordValues && Location >= 0) Values[(Location - 10) / Stride] = Uniform;
            }
        }

        private sealed class BulkProvider : RecordingProvider, IMatrixArrayGLProvider
        {
            public void UniformMatrix4x4Array(int Location, bool Transpose, ReadOnlySpan<Matrix4x4> Uniform)
            {
                BulkCalls++;
                LastTranspose = Transpose;
                if (RecordValues) Uniform.CopyTo(Values.AsSpan());
            }
        }

        [SetUp]
        public void Setup()
        {
            _previousGl = Renderer.Provider;
            _previousAssets = AssetManager.Provider;
            _testing = GameSettings.TestingMode;
            _bound = Renderer.ShaderBound;
            _view = Renderer.ModelViewMatrix; _projection = Renderer.ProjectionMatrix; _mvp = Renderer.ModelViewProjectionMatrix;
            _cameraView = Renderer.ViewMatrix;
            GameSettings.TestingMode = true;
            var assets = new Mock<IAssetProvider>();
            assets.Setup(provider => provider.ReadShader(It.IsAny<string>())).Returns(string.Empty);
            AssetManager.Provider = assets.Object;
            Renderer.Provider = _gl = new BulkProvider();
            Renderer.BindShader(0);
        }

        [TearDown]
        public void Cleanup()
        {
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), _view);
            SetRendererMatrix(nameof(Renderer.ProjectionMatrix), _projection);
            SetRendererMatrix(nameof(Renderer.ModelViewProjectionMatrix), _mvp);
            SetRendererMatrix(nameof(Renderer.ViewMatrix), _cameraView);
            if (_previousGl == null)
            {
                Renderer.BindShader(_bound);
                Renderer.Provider = null;
            }
            else
            {
                Renderer.Provider = _previousGl;
                Renderer.BindShader(_bound);
            }
            AssetManager.Provider = _previousAssets;
            GameSettings.TestingMode = _testing;
        }

        private static Shader CreateShader(int Size = 64, string Type = "mat4") => Shader.Build(
            new ShaderData { Name = "headless-uniform.vert", Source = $"#version 330 core\nuniform {Type} jointTransforms[{Size}];\nvoid main(){{gl_Position=vec4(1.0);}}" },
            null,
            new ShaderData { Name = "headless-uniform.frag", Source = "#version 330 core\nout vec4 color;\nvoid main(){color=vec4(1.0);}" });

        private static Shader CreateCameraShader(Func<string> Revision = null)
        {
            const string vertex = "#version 330 core\nvoid main(){gl_Position=_modelViewProjectionMatrix*_modelViewMatrix*vec4(float(gl_VertexID),1.0,1.0,1.0);}";
            const string fragment = "#version 330 core\nout vec4 color;\nvoid main(){color=vec4(1.0);}";
            return Shader.Build(new ShaderData { Name = "camera-uniform.vert", Source = vertex,
                SourceFinder = () => vertex + (Revision?.Invoke() ?? string.Empty) }, null,
                new ShaderData { Name = "camera-uniform.frag", Source = fragment, SourceFinder = () => fragment });
        }

        [Test]
        public void CameraUniformsTrackBitsOverridesProviderChangesAndShaderReloads()
        {
            _gl.CameraUniforms = true;
            var revision = "";
            using var shader = CreateCameraShader(() => revision);
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), Matrix4x4.Identity);
            Renderer.LoadProjection(Matrix4x4.Identity);
            shader.Bind(); Assert.AreEqual(2, _gl.CameraCalls);
            var snapshot = (Matrix4x4)shader[ShaderManager.ModelViewMatrixName];
            for (var i = 0; i < 32; i++) shader.Bind();
            Assert.AreEqual(2, _gl.CameraCalls);
            // A repeated renderer update still has exactly the same bits.
            Renderer.LoadProjection(Matrix4x4.Identity); shader.Bind(); Assert.AreEqual(2, _gl.CameraCalls);
            var changed = Matrix4x4.Identity; changed.M12 = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), changed); shader.Bind();
            Assert.AreEqual(3, _gl.CameraCalls); AssertMatrix(changed, _gl.CameraValues[0]);
            AssertMatrix(Matrix4x4.Identity, snapshot);
            changed.M31 = BitConverter.Int32BitsToSingle(0x7fc01234);
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), changed); shader.Bind();
            Assert.AreEqual(4, _gl.CameraCalls); AssertMatrix(changed, _gl.CameraValues[0]);
            shader.Bind(); Assert.AreEqual(4, _gl.CameraCalls, "Unchanged NaN payloads should not trigger an upload");
            changed.M31 = BitConverter.Int32BitsToSingle(0x7fc05678);
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), changed); shader.Bind();
            Assert.AreEqual(5, _gl.CameraCalls); AssertMatrix(changed, _gl.CameraValues[0]);
            shader[ShaderManager.ModelViewMatrixName] = Matrix4x4.Identity;
            shader.Bind(); Assert.AreEqual(7, _gl.CameraCalls); AssertMatrix(changed, _gl.CameraValues[0]);
            var replacement = new RecordingProvider { CameraUniforms = true };
            Renderer.Provider = replacement; shader.Bind(); Assert.AreEqual(2, replacement.CameraCalls);
            Renderer.Provider = _gl; shader.Bind(); Assert.AreEqual(9, _gl.CameraCalls);
            revision = "\n// changed program"; shader.Reload(); shader.Bind();
            Assert.AreEqual(11, _gl.CameraCalls, "A rebuilt program must initialize both uniforms");
            AssertMatrix(changed, _gl.CameraValues[0]);
        }

        [Test]
        public void PublicRendererCameraUpdatesInvalidateEachShaderIndependently()
        {
            var previousGame = GameManager.Provider;
            var view = new Mock<Hedra.Engine.Player.ICamera>();
            view.SetupGet(camera => camera.ModelViewMatrix).Returns(Matrix4x4.Identity);
            var player = new Mock<Hedra.Engine.Player.IPlayer>(); player.SetupGet(value => value.View).Returns(view.Object);
            var game = new Mock<Hedra.Engine.Game.IGameProvider>(); game.SetupGet(value => value.Player).Returns(player.Object);
            GameManager.Provider = game.Object;
            try
            {
                _gl.CameraUniforms = true;
                using var first = CreateCameraShader(); using var second = CreateCameraShader();
                Renderer.LoadModelView(Matrix4x4.Identity); Renderer.LoadProjection(Matrix4x4.Identity);
                first.Bind(); second.Bind(); Assert.AreEqual(4, _gl.CameraCalls);
                var model = Matrix4x4.CreateTranslation(3, 5, 7);
                Renderer.LoadModelView(model);
                first.Bind(); second.Bind(); Assert.AreEqual(8, _gl.CameraCalls);
                AssertMatrix(model, _gl.CameraValues[0]); AssertMatrix(model, _gl.CameraValues[1]);
                var projection = Matrix4x4.CreatePerspectiveFieldOfView(1, 1.5f, .1f, 1000);
                Renderer.LoadProjection(projection);
                second.Bind(); first.Bind(); Assert.AreEqual(10, _gl.CameraCalls);
                AssertMatrix(model * projection, _gl.CameraValues[1]);
                _gl.CameraUniforms = false;
                using var noCamera = CreateShader(); noCamera.Bind(); Assert.AreEqual(10, _gl.CameraCalls);
            }
            finally { GameManager.Provider = previousGame; }
        }

        [Test]
        public void InactiveCameraUniformsDoNotUploadAndFailedUploadsAreRetried()
        {
            _gl.CameraUniforms = true; _gl.ProjectionUniformInactive = true;
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), Matrix4x4.Identity);
            Renderer.LoadProjection(Matrix4x4.Identity);
            using (var shader = CreateCameraShader())
            {
                shader.Bind(); Assert.AreEqual(1, _gl.CameraCalls);
                Renderer.LoadProjection(Matrix4x4.CreateScale(2)); shader.Bind(); Assert.AreEqual(1, _gl.CameraCalls);
            }
            _gl.ProjectionUniformInactive = false; _gl.CameraCalls = 0; _gl.FailCameraLocation = 502;
            using (var shader = CreateCameraShader())
            {
                Assert.Throws<InvalidOperationException>(() => shader.Bind());
                shader.Bind(); Assert.AreEqual(4, _gl.CameraCalls, "Retry both uniforms after an incomplete first bind");
                shader.Bind(); Assert.AreEqual(4, _gl.CameraCalls);
            }
        }

        [Test]
        public unsafe void RealCameraUniformStateMatchesRendererBitsAcrossCachedBinds()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_UNIFORM_CHECK") != "1") Assert.Ignore("Opt-in windowless camera uniform driver check");
            WithNativeGl(gl =>
            {
                using var shader = CreateCameraShader();
                var matrices = Matrices(4); // Includes signed zero and a NaN payload.
                foreach (var matrix in matrices)
                {
                    SetRendererMatrix(nameof(Renderer.ModelViewMatrix), matrix);
                    SetRendererMatrix(nameof(Renderer.ModelViewProjectionMatrix), Matrix4x4.Identity);
                    for (var bind = 0; bind < 16; bind++) shader.Bind();
                    Matrix4x4 actual;
                    gl.GetUniform((uint)shader.ShaderId, gl.GetUniformLocation((uint)shader.ShaderId, ShaderManager.ModelViewMatrixName), (float*)&actual);
                    AssertMatrix(matrix, actual);
                    shader[ShaderManager.ModelViewMatrixName] = Matrix4x4.Identity; shader.Bind();
                    gl.GetUniform((uint)shader.ShaderId, gl.GetUniformLocation((uint)shader.ShaderId, ShaderManager.ModelViewMatrixName), (float*)&actual);
                    AssertMatrix(matrix, actual);
                }
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
                TestContext.Progress.WriteLine("GL_CAMERA_UNIFORM_CHECK matrices=4 binds_per_matrix=16 identical_bits=true overrides=true");
            });
        }

        private static void SetRendererMatrix(string Name, Matrix4x4 Value)
        {
            typeof(Renderer).GetProperty(Name).SetValue(null, Value);
            var version = typeof(Renderer).GetProperty("CameraMatrixVersion", BindingFlags.Static | BindingFlags.NonPublic);
            version.SetValue(null, (ulong)version.GetValue(null) + 1);
        }

        [TestCase(4, false, false)]
        [TestCase(4, true, false)]
        [TestCase(16, true, false)]
        [TestCase(4, true, true)]
        public void MeasureBuiltinCameraUniformBinds(int Programs, bool Moving, bool Interleaved)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_CAMERA_UNIFORM_BENCHMARK") != "1") Assert.Ignore("Opt-in camera uniform CPU benchmark; recording backend");
            MeasureCameraBinds(Programs, Moving, Interleaved, false);
        }

        [TestCase(4, false, false)]
        [TestCase(4, true, false)]
        [TestCase(16, true, false)]
        [TestCase(4, true, true)]
        public void MeasureNativeBuiltinCameraUniformBinds(int Programs, bool Moving, bool Interleaved)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_CAMERA_BENCHMARK") != "1") Assert.Ignore("Opt-in windowless native camera uniform benchmark; no draws");
            WithNativeGl(_ => MeasureCameraBinds(Programs, Moving, Interleaved, true));
        }

        private void MeasureCameraBinds(int Programs, bool Moving, bool Interleaved, bool Native)
        {
            _gl.CameraUniforms = true; _gl.RecordValues = false;
            SetRendererMatrix(nameof(Renderer.ModelViewMatrix), Matrix4x4.Identity);
            Renderer.LoadProjection(Matrix4x4.Identity);
            var shaders = Enumerable.Range(0, Programs).Select(_ => CreateCameraShader()).ToArray();
            try
            {
                var samples = new double[15]; var allocated = new long[15]; const int frames = 16, draws = 1024;
                for (var iteration = -6; iteration < 15; iteration++)
                {
                    _gl.CameraCalls = 0;
                    var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var frame = 0; frame < frames; frame++)
                    {
                        var projection = Matrix4x4.Identity;
                        projection.M11 = Moving ? 1 + (frame & 1) * .01f : 1;
                        Renderer.LoadProjection(projection);
                        for (var draw = 0; draw < draws; draw++) shaders[Interleaved ? draw % Programs : draw / (draws / Programs)].Bind();
                    }
                    if (iteration < 0) continue;
                    samples[iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                    allocated[iteration] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                }
                Array.Sort(samples);
                TestContext.Progress.WriteLine($"CAMERA_UNIFORM_BENCH programs={Programs} moving={Moving} interleaved={Interleaved} binds=1024 median_frame_ms={samples[7]:F6} allocated_per_frame={allocated.Average():F0} uploads_per_frame={(Native ? -1 : _gl.CameraCalls / frames)} backend={(Native ? "native" : "recording")}");
            }
            finally { foreach (var shader in shaders) shader.Dispose(); }
        }

        [Test]
        public void MatrixUploadsPreserveBitsAndGetterSnapshotsAcrossPartialAndRepeatedUpdates()
        {
            using var shader = CreateShader();
            shader.Bind();
            var source = Matrices(64);
            shader["jointTransforms"] = source;
            var snapshot = (object[])shader["jointTransforms"];
            for (var i = 0; i < source.Length; i++) AssertMatrix(source[i], _gl.Values[i]);
            Assert.IsFalse(_gl.LastTranspose);
            Assert.AreSame(snapshot[0], ((object[])shader["jointTransforms"])[0]);
            var first = source[0]; source[0] = Matrix4x4.Identity;
            AssertMatrix(first, (Matrix4x4)((object[])shader["jointTransforms"])[0]);
            snapshot[1] = null;
            AssertMatrix(source[1], (Matrix4x4)((object[])shader["jointTransforms"])[1]);
            shader["jointTransforms"] = new[] { Matrix4x4.Identity };
            var current = (object[])shader["jointTransforms"];
            AssertMatrix(Matrix4x4.Identity, (Matrix4x4)current[0]);
            AssertMatrix(source[1], (Matrix4x4)current[1]);
            source[3] = Matrix4x4.CreateTranslation(7, 9, -11);
            shader["jointTransforms"] = source;
            AssertMatrix(source[3], _gl.Values[3]);
            shader["jointTransforms"] = Array.Empty<Matrix4x4>();
            AssertMatrix(source[3], (Matrix4x4)((object[])shader["jointTransforms"])[3]);
        }

        [Test]
        public void BulkSubmissionUsesOneCallAndScalarProvidersKeepIndividualLocations()
        {
            using var shader = CreateShader();
            shader.Bind();
            var matrices = Matrices(64);
            shader["jointTransforms"] = matrices;
            Assert.AreEqual(1, _gl.BulkCalls); Assert.AreEqual(0, _gl.ScalarCalls);
            var fallback = new RecordingProvider();
            Renderer.Provider = fallback;
            shader["jointTransforms"] = matrices;
            Assert.AreEqual(64, fallback.ScalarCalls);
            for (var i = 0; i < 64; i++) AssertMatrix(matrices[i], fallback.Values[i]);
        }

        [Test]
        public void InactiveFirstElementRetainsLaterIndividualLocations()
        {
            _gl.InactiveFirst = true; _gl.Stride = 7;
            using var shader = CreateShader();
            shader.Bind();
            var matrices = Matrices(64);
            shader["jointTransforms"] = matrices;
            Assert.AreEqual(0, _gl.BulkCalls); Assert.AreEqual(64, _gl.ScalarCalls);
            for (var i = 1; i < 64; i++) AssertMatrix(matrices[i], _gl.Values[i]);
        }

        [Test]
        public void GenericAndMatrix3LoadsAndOversizedArrayErrorsRetainTheirBehavior()
        {
            using var shader = CreateShader(4);
            shader.Bind();
            var matrices = Matrices(4);
            shader["jointTransforms"] = matrices.Select(matrix => (object)matrix).ToArray();
            for (var i = 0; i < 4; i++) AssertMatrix(matrices[i], _gl.Values[i]);
            shader["jointTransforms"] = matrices;
            matrices[2] = Matrix4x4.CreateTranslation(-3, 5, 17);
            shader["jointTransforms"] = matrices.Select(matrix => (object)matrix).ToArray();
            AssertMatrix(matrices[2], (Matrix4x4)((object[])shader["jointTransforms"])[2]);
            var larger = Matrices(5);
            Assert.Throws<IndexOutOfRangeException>(() => shader["jointTransforms"] = larger);
            for (var i = 0; i < 4; i++) AssertMatrix(larger[i], _gl.Values[i]);
            using var small = CreateShader(4, "mat3");
            small.Bind(); small["jointTransforms"] = matrices;
            Assert.AreEqual(4, _gl.Matrix3Calls);
            for (var i = 0; i < 4; i++) AssertMatrix(matrices[i], _gl.Values[i]);
        }

        [TestCase(24)]
        [TestCase(64)]
        public void MeasureSkinningUniformSubmission(int Bones)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_UNIFORM_BENCHMARK") != "1") Assert.Ignore("Opt-in managed uniform-submission benchmark; recording backend, no driver or GPU work");
            using var shader = CreateShader();
            shader.Bind(); _gl.RecordValues = false;
            var matrices = Matrices(Bones);
            const int actors = 64;
            const int frames = 32;
            var elapsed = new double[15];
            var allocations = new long[15];
            for (var iteration = -4; iteration < elapsed.Length; iteration++)
            {
                _gl.ScalarCalls = _gl.BulkCalls = 0;
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var frame = 0; frame < frames; frame++)
                for (var actor = 0; actor < actors; actor++) shader["jointTransforms"] = matrices;
                if (iteration < 0) continue;
                elapsed[iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                allocations[iteration] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
            }
            Array.Sort(elapsed);
            TestContext.Progress.WriteLine($"UNIFORM_BENCH bones={Bones} actors={actors} median_frame_ms={elapsed[7]:F4} allocated_per_frame={allocations.Average():F0} scalar_calls_per_frame={_gl.ScalarCalls / frames} bulk_calls_per_frame={_gl.BulkCalls / frames} runtime={RuntimeInformation.FrameworkDescription}");
        }

        [Test]
        public void RealOpenGLUniformStateMatchesScalarUploadsWithoutStartingTheGame()
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_UNIFORM_CHECK") != "1") Assert.Ignore("Opt-in macOS windowless OpenGL driver check");
            WithNativeGl(gl =>
            {
                using var shader = CreateNativeShader(); shader.Bind();
                var matrices = Matrices(64);
                var mapping = MatrixMapping(shader);
                LegacyMatrixUpload(mapping, matrices);
                var expected = ReadUniforms(gl, shader);
                shader["jointTransforms"] = matrices;
                var actual = ReadUniforms(gl, shader);
                CollectionAssert.AreEqual(expected, actual, "Scalar and bulk driver state must retain every float bit");
                matrices[0] = Matrix4x4.CreateTranslation(-7, 11, .5f);
                var partial = matrices.Take(7).ToArray();
                LegacyMatrixUpload(mapping, partial); expected = ReadUniforms(gl, shader);
                LegacyMatrixUpload(mapping, Matrices(64));
                shader["jointTransforms"] = partial; actual = ReadUniforms(gl, shader);
                CollectionAssert.AreEqual(expected, actual, "Partial writes must leave the remainder of the array unchanged");
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
                TestContext.Progress.WriteLine($"GL_UNIFORM_CHECK matrices=64 float_values=1024 partial=7 identical_bits=true renderer={Renderer.GetString(Hedra.Engine.Windowing.StringName.Renderer)}");
            });
        }

        [TestCase(24)]
        [TestCase(64)]
        public void MeasureNativeSkinningUniformSubmission(int Bones)
        {
            if (Environment.GetEnvironmentVariable("HEDRA_GL_UNIFORM_BENCHMARK") != "1") Assert.Ignore("Opt-in macOS driver submission benchmark; no draw calls or game");
            WithNativeGl(gl =>
            {
                using var shader = CreateNativeShader(); shader.Bind();
                var mapping = MatrixMapping(shader);
                var matrices = Matrices(Bones);
                var samples = new[] { new double[15], new double[15] };
                const int actors = 64, frames = 32;
                for (var iteration = -4; iteration < 15; iteration++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (iteration & 1) == 0 ? order : 1 - order;
                    var start = Stopwatch.GetTimestamp();
                    for (var frame = 0; frame < frames; frame++)
                    for (var actor = 0; actor < actors; actor++)
                    {
                        if (variant == 0) LegacyMatrixUpload(mapping, matrices);
                        else shader["jointTransforms"] = matrices;
                    }
                    if (iteration >= 0) samples[variant][iteration] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                }
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
                Array.Sort(samples[0]); Array.Sort(samples[1]);
                TestContext.Progress.WriteLine($"NATIVE_UNIFORM_BENCH bones={Bones} actors={actors} scalar_ms={samples[0][7]:F4} bulk_ms={samples[1][7]:F4} draws=0 renderer={Renderer.GetString(Hedra.Engine.Windowing.StringName.Renderer)}");
            });
        }

        private void WithNativeGl(Action<Silk.NET.OpenGL.GL> Action)
        {
            if (!OperatingSystem.IsMacOS()) Assert.Ignore("CGL test requires macOS");
            _ = Shader.Passthrough; // Bootstrap global helpers under the recording provider.
            using var context = new HeadlessOpenGLContext();
            var provider = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, context.Api);
            Renderer.Provider = provider;
            try { Action(context.Api); }
            finally { Renderer.BindShader(0); Renderer.Provider = _gl; }
        }

        private static Shader CreateNativeShader() => Shader.Build(
            new ShaderData { Name = "native-uniform.vert", Source = "#version 330 core\nuniform mat4 jointTransforms[64];\nvoid main(){gl_Position=jointTransforms[gl_VertexID%64]*vec4(1.0);}" },
            null, new ShaderData { Name = "native-uniform.frag", Source = "#version 330 core\nout vec4 color;\nvoid main(){color=vec4(1.0);}" });

        private static UniformArray MatrixMapping(Shader Shader)
        {
            var mappings = (System.Collections.Generic.Dictionary<string, UniformArray>)typeof(Shader)
                .GetField("_arrayMappings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Shader);
            return mappings["jointTransforms"];
        }

        private static void LegacyMatrixUpload(UniformArray Mapping, Matrix4x4[] Matrices)
        {
            // Original object-enumeration and per-element mapping path, retained
            // solely as an independent submission/state oracle for this test.
            var temporary = ArrayPool<object>.Shared.Rent(Matrices.Length);
            try
            {
                var index = 0;
                foreach (var value in (Array)Matrices) temporary[index++] = value;
                Mapping.Load(temporary, Matrices.Length);
            }
            finally { ArrayPool<object>.Shared.Return(temporary); }
        }

        private static unsafe int[] ReadUniforms(Silk.NET.OpenGL.GL Gl, Shader Shader)
        {
            var values = new float[64 * 16];
            fixed (float* data = values)
                for (var i = 0; i < 64; i++)
                    Gl.GetUniform((uint)Shader.ShaderId, Gl.GetUniformLocation((uint)Shader.ShaderId, $"jointTransforms[{i}]"), data + i * 16);
            return MemoryMarshal.Cast<float, int>(values.AsSpan()).ToArray();
        }

        private static Matrix4x4[] Matrices(int Count)
        {
            var matrices = new Matrix4x4[Count];
            for (var i = 0; i < Count; i++)
            {
                matrices[i] = Matrix4x4.CreateRotationY(i * .13f) * Matrix4x4.CreateTranslation(i, -i, i * .2f);
                matrices[i].M12 = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
                matrices[i].M24 = BitConverter.Int32BitsToSingle(0x7fc01234);
            }
            return matrices;
        }

        private static void AssertMatrix(Matrix4x4 Expected, Matrix4x4 Actual)
        {
            var a = MemoryMarshal.Cast<Matrix4x4, int>(MemoryMarshal.CreateReadOnlySpan(ref Expected, 1));
            var b = MemoryMarshal.Cast<Matrix4x4, int>(MemoryMarshal.CreateReadOnlySpan(ref Actual, 1));
            for (var i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i]);
        }
    }
}
