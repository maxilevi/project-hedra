using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Engine.Rendering.UI;
using Hedra.Engine.Windowing;
using Hedra.Game;
using NUnit.Framework;

namespace HedraTests.Rendering
{
    public partial class UniformUploadTest
    {
        private static readonly Action<GUITexture, Shader> SubmitGui =
            (Action<GUITexture, Shader>)typeof(GUIRenderer).GetMethod("LoadTextureUniforms", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Action<GUITexture, Shader>));
        private static readonly string[] GuiKeys = {
            "Texture", "Background", "Mask", "Scale", "Position", "Flipped", "Opacity", "Grayscale", "Tint", "Rotation", "UseMask"
        };

        // Previous boxed assignments with the shared current viewport transform.
        private static void PreviousGui(GUITexture Texture, Shader CustomProgram)
        {
            CustomProgram["Texture"] = 0;
            CustomProgram["Background"] = 1;
            if (Texture.UseMask) CustomProgram["Mask"] = 2;
            CustomProgram["Scale"] = Texture.Scale * InterfaceViewport.Scale;
            CustomProgram["Position"] = GUITexture.Adjust(Texture.Position);
            CustomProgram["Flipped"] = Texture.IdPointer == null && !Texture.Flipped ? 0 : 1;
            CustomProgram["Opacity"] = Texture.Opacity;
            CustomProgram["Grayscale"] = Texture.Grayscale ? 1 : 0;
            CustomProgram["Tint"] = Texture.Tint;
            CustomProgram["Rotation"] = Math.Abs(Texture.Angle) < .05f ? Matrix4x4.Identity : Texture.RotationMatrix;
            CustomProgram["UseMask"] = Texture.UseMask ? 1 : 0;
        }

        private sealed class GuiTextureScope : IDisposable
        {
            private readonly uint[] _previous = GUIRenderer.ImmortalTextures;
            private readonly (int, int, float, float, int, int) _viewport = (GameSettings.Width, GameSettings.Height,
                GameSettings.SurfaceWidth, GameSettings.SurfaceHeight, GameSettings.DeviceWidth, GameSettings.DeviceHeight);
            public GuiTextureScope()
            {
                if (_previous == null) Set(Array.Empty<uint>());
                GameSettings.Width = 1920; GameSettings.Height = 1080;
                GameSettings.SurfaceWidth = 1600; GameSettings.SurfaceHeight = 1000;
                GameSettings.DeviceWidth = 3200; GameSettings.DeviceHeight = 2000;
            }
            private static void Set(uint[] Value) => typeof(GUIRenderer).GetProperty(nameof(GUIRenderer.ImmortalTextures))
                .SetValue(null, Value);
            public void Dispose()
            {
                Set(_previous);
                (GameSettings.Width, GameSettings.Height, GameSettings.SurfaceWidth, GameSettings.SurfaceHeight,
                    GameSettings.DeviceWidth, GameSettings.DeviceHeight) = _viewport;
            }
        }

        private static Shader GuiShader()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Hedra/Shaders/GUI.vert"))) directory = directory.Parent;
            if (directory == null) throw new DirectoryNotFoundException("GUI shader sources");
            ShaderData Source(string Name) => new ShaderData { Name = Name, Source = File.ReadAllText(Path.Combine(directory.FullName, "Hedra/Shaders", Name)) };
            return Shader.Build(Source("GUI.vert"), null, Source("GUI.frag"));
        }

        private static GUITexture GuiTexture(int Index) => new GUITexture(0,
            new Vector2(.04f + Index * .001f, .03f), new Vector2((Index % 16) * .1f - .8f, -.6f)) {
            Enabled = true, Opacity = Index % 2 == 0 ? 1f : .25f, Grayscale = Index % 3 == 0,
            Tint = new Vector4(.1f, .3f, .7f, 1), Angle = new[] { 0f, .049f, .05f, -45f }[Index % 4],
            Flipped = Index % 2 == 0, MaskId = Index % 3 == 0 ? 1u : 0u,
            IdPointer = Index % 5 == 0 ? () => 1u : null
        };

        [Test]
        public void GuiUniformsMatchFrozenAssignmentsAcrossTextureStates()
        {
            using var scope = new GuiTextureScope();
            var provider = UseScalarProvider();
            using var previous = GuiShader(); using var current = GuiShader();
            for (var index = 0; index < 64; index++)
            {
                using var texture = GuiTexture(index);
                previous.Bind(); PreviousGui(texture, previous);
                current.Bind(); SubmitGui(texture, current);
                foreach (var key in GuiKeys)
                {
                    if (key == "Mask" && index == 0 && !texture.UseMask) continue;
                    var a = provider.Uploaded[provider.GetUniformLocation((uint)previous.ShaderId, key)];
                    var b = provider.Uploaded[provider.GetUniformLocation((uint)current.ShaderId, key)];
                    Assert.AreEqual(a, b, key + " texture " + index);
                }
            }
        }

        [Test]
        public void RepeatedGuiStateAvoidsAllocationsAndDriverUploads()
        {
            using var scope = new GuiTextureScope();
            var provider = UseScalarProvider(); provider.RecordValues = false;
            using var shader = GuiShader(); using var texture = GuiTexture(0);
            shader.Bind(); for (var i = 0; i < 1000; i++) SubmitGui(texture, shader);
            provider.Calls = 0; var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) SubmitGui(texture, shader);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, provider.Calls); Assert.AreEqual(0, allocated);
        }

        [Test]
        public unsafe void GuiUniformsPreserveNativeDriverBits()
        {
            using var scope = new GuiTextureScope();
            if (Environment.GetEnvironmentVariable("HEDRA_GL_VALUE_UNIFORM_CHECK") != "1") Assert.Ignore("Opt-in native GUI uniform check");
            WithNativeGl(gl =>
            {
                using var shader = GuiShader(); shader.Bind();
                byte[] Read()
                {
                    using var bytes = new MemoryStream();
                    foreach (var key in GuiKeys)
                    {
                        var count = key == "Rotation" || key == "Tint" ? 4 : key == "Scale" || key == "Position" ? 2 : 1;
                        var data = new byte[count * 4];
                        fixed (byte* p = data)
                        {
                            var location = gl.GetUniformLocation((uint)shader.ShaderId, key);
                            Assert.GreaterOrEqual(location, 0, key);
                            if (key == "Texture" || key == "Background" || key == "Mask" || key == "Flipped" || key == "Grayscale" || key == "UseMask")
                                gl.GetUniform((uint)shader.ShaderId, location, (int*)p);
                            else gl.GetUniform((uint)shader.ShaderId, location, (float*)p);
                        }
                        bytes.Write(data);
                    }
                    return bytes.ToArray();
                }
                for (var index = 0; index < 64; index++)
                {
                    using var texture = GuiTexture(index);
                    PreviousGui(texture, shader); var expected = Read();
                    SubmitGui(texture, shader); CollectionAssert.AreEqual(expected, Read());
                    SubmitGui(texture, shader); CollectionAssert.AreEqual(expected, Read());
                }
                Assert.AreEqual(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError());
            });
        }

        [TestCase(128)]
        [TestCase(512)]
        public void MeasureGuiUniformSubmission(int Count)
        {
            using var scope = new GuiTextureScope();
            var provider = UseScalarProvider(); provider.RecordValues = false;
            using var shader = GuiShader(); shader.Bind();
            var textures = Enumerable.Range(0, Count).Select(GuiTexture).ToArray();
            try
            {
                var times = new[] { new double[15], new double[15] }; var bytes = new[] { new long[15], new long[15] };
                var calls = new[] { new long[15], new long[15] }; const int frames = 16;
                for (var sample = -4; sample < 15; sample++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (sample + order + 4) % 2;
                    var submit = variant == 0 ? (Action<GUITexture, Shader>)PreviousGui : SubmitGui;
                    foreach (var texture in textures) submit(texture, shader);
                    provider.Calls = 0; var before = GC.GetAllocatedBytesForCurrentThread(); var start = Stopwatch.GetTimestamp();
                    for (var frame = 0; frame < frames; frame++) foreach (var texture in textures) submit(texture, shader);
                    var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / frames;
                    if (sample < 0) continue;
                    times[variant][sample] = elapsed; bytes[variant][sample] = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                    calls[variant][sample] = provider.Calls / frames;
                }
                for (var variant = 0; variant < 2; variant++)
                {
                    Array.Sort(times[variant]);
                    TestContext.Progress.WriteLine($"GUI_UNIFORM_BENCH textures={Count} variant={variant} cpu_ms={times[variant][7]:F6} bytes={bytes[variant].Average():F0} driver_calls={calls[variant].Average():F0} draws=0");
                }
            }
            finally { foreach (var texture in textures) texture.Dispose(); }
        }
    }
}
