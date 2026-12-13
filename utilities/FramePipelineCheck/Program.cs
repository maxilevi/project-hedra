using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Runtime.ExceptionServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using Hedra.Engine.Game;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.Effects;
using Hedra.Engine.Rendering.Frustum;
using Hedra.Engine.Rendering.Shaders;
using Hedra.Game;
using Hedra.Engine.Player;
using Hedra.Engine.Generation;
using Hedra.Rendering;
using HedraTests;
using HedraTests.Rendering;
using Silk.NET.OpenGL;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using GameProgram = Hedra.Engine.Program;
using EngineGl = Hedra.Engine.Windowing;
using GameWindow = Hedra.Engine.Loader.Hedra;
using Shader = Hedra.Engine.Rendering.Core.Shader;

namespace FramePipelineCheck
{
    // Run as a separate process: engine shader/UI singletons own this GL context.
    public static unsafe partial class Program
    {
        private static int Width = 256, Height = 144;
        private static float[] _color, _alternate, _position, _normal;
        public static string RepositoryRoot { get; private set; }

        public static int Main(string[] Args)
        {
            if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Windowless CGL check requires macOS");
            var directory = new DirectoryInfo(Path.GetFullPath(Args.Length == 0 ? Environment.CurrentDirectory : Args[0]));
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Hedra/Hedra.csproj"))) directory = directory.Parent;
            var root = directory?.FullName ?? throw new DirectoryNotFoundException("Repository root");
            RepositoryRoot = root;
            if (Args.Length >= 3) { Width = int.Parse(Args[1]); Height = int.Parse(Args[2]); }
            var assetsFolder = Args.Length >= 4 ? Path.GetFullPath(Args[3]) : Path.Combine(root, "Hedra/bin/Release/netcoreapp6.0");
            var validation = Path.Combine(root, $".macos-build/validation/frame-pipeline-{Width}x{Height}");
            Directory.CreateDirectory(validation);
            var originalLog = GameLoader.LogPath;
            var backup = Path.Combine(validation, "previous-log-" + DateTime.UtcNow.Ticks + ".txt");
            if (File.Exists(originalLog)) File.Copy(originalLog, backup);
            try
            {
                Run(root, assetsFolder, validation);
                return 0;
            }
            catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
            finally
            {
                Hedra.Engine.IO.Log.FlushAndClose();
                if (File.Exists(originalLog)) File.Copy(originalLog, Path.Combine(validation, "engine-log.txt"), true);
                if (File.Exists(backup)) File.Copy(backup, originalLog, true);
                // These are private extraction caches for this windowless
                // process. Preserve reports/images, release the large archives.
                var temporaryAssets = Path.Combine(validation, "Temp");
                try
                {
                    if (Directory.Exists(temporaryAssets)) Directory.Delete(temporaryAssets, true);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Failed to remove validation asset cache: {exception.Message}");
                }
            }
        }

        private static void Run(string Root, string AssetsFolder, string Validation)
        {
            using var context = new HeadlessOpenGLContext();
            var gl = context.Api;
            var screen = Texture(gl, InternalFormat.Rgba32f, null);
            var screenFbo = gl.GenFramebuffer(); gl.BindFramebuffer(FramebufferTarget.Framebuffer, screenFbo);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, screen, 0);
            gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
            Require(gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete, "Screen target incomplete");

            var native = (GLProvider)FormatterServices.GetUninitializedObject(typeof(GLProvider));
            typeof(GLProvider).GetField("_gl", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(native, gl);
            var forwarding = DispatchProxy.Create<IGLProvider, RedirectingGl>();
            ((RedirectingGl)(object)forwarding).Initialize(native, gl, screenFbo);
            Renderer.Provider = forwarding;
            GameSettings.TestingMode = true;
            GameProgram.GameWindow = new SimpleHedraWindowMock();
            var camera = Stub<ICamera>(new Dictionary<string, object> { ["get_CameraEyePosition"] = Vector3.Zero, ["get_ModelViewMatrix"] = Matrix4x4.Identity });
            var player = Stub<IPlayer>(new Dictionary<string, object> { ["get_View"] = camera });
            GameManager.Provider = Stub<IGameProvider>(new Dictionary<string, object> { ["get_Player"] = player });
            Hedra.World.Provider = Stub<IWorldProvider>(new Dictionary<string, object> { ["GetChunkAt"] = null });
            typeof(GameWindow).GetProperty(nameof(GameWindow.RenderingThreadId)).SetValue(null, Environment.CurrentManagedThreadId);
            GameSettings.Width = GameSettings.DeviceWidth = Width;
            GameSettings.Height = GameSettings.DeviceHeight = Height;
            GameSettings.EnableReflections = false;
            GameSettings.UnderWaterEffect = GameSettings.DarkEffect = GameSettings.BlurFilter = false;
            GameSettings.Bloom = GameSettings.FXAA = false;
            var assets = new CompressedAssetProvider();
            typeof(CompressedAssetProvider).GetField("_appPath", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(assets, AssetsFolder + Path.DirectorySeparatorChar);
            typeof(CompressedAssetProvider).GetField("_appData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(assets, Validation);
            assets.ReloadShaderSources(); AssetManager.Provider = assets;
            Graphics2D.Provider = new TextureProvider(gl);
            Renderer.BindFramebuffer(EngineGl.FramebufferTarget.Framebuffer, 0);
            Renderer.BlendFunc(EngineGl.BlendingFactor.SrcAlpha, EngineGl.BlendingFactor.OneMinusSrcAlpha);
            Culling.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(1.1f, Width / (float)Height, .1f, 1000);
            var frame = new MainFBO { Enabled = true };
            if (Environment.GetEnvironmentVariable("HEDRA_GL_SKY_FUSION_TRIAL") == "1")
            {
                CheckSkyFusionTrial(gl, frame, Validation, screenFbo, (RedirectingGl)(object)forwarding);
                assets.Dispose(); return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_GL_GUI_BATCH_TRIAL") == "1")
            {
                CheckGuiBatchTrial(gl, screenFbo, Validation, (RedirectingGl)(object)forwarding);
                assets.Dispose(); return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_GL_OCCLUSION_CHECK") == "1")
            {
                GameLoader.LoadArchitectureSpecificFilesIfNecessary(AssetsFolder + Path.DirectorySeparatorChar);
                CheckOcclusionBatch(gl, frame, (RedirectingGl)(object)forwarding, Validation);
                assets.Dispose(); return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_GL_WINDOW_RESIZE_CHECK") == "1")
            {
                CheckWindowResizing(gl, frame, screenFbo);
                assets.Dispose(); return;
            }
            if (Environment.GetEnvironmentVariable("HEDRA_GL_FRAME_RESOURCE_CHECK") == "1")
            {
                CheckFrameResources(gl, frame, Validation);
                assets.Dispose(); return;
            }
            var handled = false;
            RunScene(gl, frame, AssetsFolder, Validation, screenFbo, (RedirectingGl)(object)forwarding, ref handled);
            if (handled) { assets.Dispose(); return; }
            var legacy = new LegacyMainFBO { Enabled = true };
            Console.WriteLine($"FRAME_CONTEXT renderer={gl.GetStringS(StringName.Renderer)} window=false size={Width}x{Height}");
            var scenarios = 0;
            var effects = Environment.GetEnvironmentVariable("HEDRA_GL_FRAME_ONLY_BENCHMARK") == "1" ? Array.Empty<int>() : new[] { 0, 1, 2, 3 };
            foreach (var ssao in new[] { false, true })
            foreach (var bloom in new[] { false, true })
            foreach (var fxaa in new[] { false, true })
            foreach (var effect in effects)
            {
                GameSettings.SSAO = ssao; GameSettings.Bloom = bloom; GameSettings.FXAA = fxaa;
                GameSettings.DarkEffect = effect == 1; GameSettings.BlurFilter = effect == 2;
                GameSettings.UnderWaterEffect = effect == 3;
                for (var warm = 0; warm < 2; warm++) { FillScene(gl, legacy); legacy.Draw(); }
                var before = ((RedirectingGl)(object)forwarding).Draws;
                FillScene(gl, legacy); legacy.Draw(); var expected = Read(gl, screenFbo);
                var oldDraws = ((RedirectingGl)(object)forwarding).Draws - before;
                for (var warm = 0; warm < 2; warm++) { FillScene(gl, frame); frame.Draw(); }
                before = ((RedirectingGl)(object)forwarding).Draws;
                FillScene(gl, frame); frame.Draw(); var actual = Read(gl, screenFbo);
                var newDraws = ((RedirectingGl)(object)forwarding).Draws - before;
                var maximum = 0f; var maximumAlpha = 0f; var squareError = 0.0; var absoluteError = 0.0;
                var outsideBorder = 0f; var outliers = 0;
                for (var i = 0; i < actual.Length; i++)
                {
                    Require(float.IsFinite(actual[i]) && float.IsFinite(expected[i]), "Nonfinite screen output");
                    if (i % 4 == 3) maximumAlpha = Math.Max(maximumAlpha, Math.Abs(actual[i] - expected[i]));
                    else
                    {
                        var error = Math.Abs(actual[i] - expected[i]); maximum = Math.Max(maximum, error);
                        squareError += error * error; absoluteError += error;
                        if (error > 1f / 255 + .000001f) outliers++;
                        var x = i / 4 % Width; var y = i / 4 / Width;
                        var guardX = (int)Math.Ceiling(Width * .001) + 24; var guardY = (int)Math.Ceiling(Height * .001) + 24;
                        if (x >= guardX && x < Width - guardX && y >= guardY && y < Height - guardY) outsideBorder = Math.Max(outsideBorder, error);
                    }
                }
                Require(actual.Where((_, index) => index % 4 != 3).Any(value => value > .01f), "Screen is black");
                var rms = Math.Sqrt(squareError / (Width * Height * 3));
                var mean = absoluteError / (Width * Height * 3);
                if (!fxaa) Require(maximum <= 1f / 255 + .000001f, "Pre-FXAA color differs by more than one 8-bit step");
                // A one-step input change can cross an FXAA branch threshold.
                // Bound the visible error and confine amplification to borders.
                Require(rms <= 1.0 / 4096 && mean <= .00001 && outsideBorder <= 1f / 255 + .000001f,
                    $"Frame RGB error max={maximum} rms={rms} mean={mean} interior={outsideBorder}");
                if (!fxaa) Require(maximumAlpha == 0, "Non-FXAA output alpha changed");
                Console.WriteLine($"FRAME_CHECK ssao={ssao} bloom={bloom} fxaa={fxaa} effect={effect} original_draws={oldDraws} optimized_draws={newDraws} max_rgb_error={maximum:R} rgb_rms={rms:R} rgb_mean={mean:R} amplified_components={outliers} interior_max_error={outsideBorder:R} max_alpha_error={maximumAlpha:R} sha256={Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(actual.AsSpan())))}");
                scenarios++;
                if (ssao && bloom && fxaa && effect == 2)
                {
                    SaveImage(expected, Path.Combine(Validation, "legacy.png"));
                    SaveImage(actual, Path.Combine(Validation, "optimized.png"));
                }
            }
            var transitionCases = 0;
            foreach (var effect in new[] { 1, 2, 3 })
            {
                GameSettings.SSAO = GameSettings.Bloom = GameSettings.FXAA = true;
                GameSettings.UnderWaterEffect = GameSettings.DarkEffect = GameSettings.BlurFilter = false;
                for (var warm = 0; warm < 2; warm++) { FillScene(gl, frame); frame.Draw(); }
                GameSettings.DarkEffect = effect == 1; GameSettings.BlurFilter = effect == 2;
                GameSettings.UnderWaterEffect = effect == 3;
                FillScene(gl, frame, true); frame.Draw(); var first = Read(gl, screenFbo);
                FillScene(gl, frame, true); frame.Draw(); var second = Read(gl, screenFbo);
                Require(first.AsSpan().SequenceEqual(second), "Effect transition reads stale frame data");
                Console.WriteLine($"FRAME_TRANSITION_CHECK effect={effect} identical_first_and_second_frame=true"); transitionCases++;
            }
            GameSettings.SSAO = GameSettings.Bloom = GameSettings.FXAA = GameSettings.DarkEffect = false;
            GameSettings.UnderWaterEffect = false;
            GameSettings.BlurFilter = true;
            frame.Enabled = false;
            FillScene(gl, frame); frame.Draw(); var frozen = Read(gl, screenFbo);
            frame.Draw(); Require(frozen.AsSpan().SequenceEqual(Read(gl, screenFbo)), "Repeated blur mutates the frozen scene");
            Console.WriteLine("FRAME_FROZEN_BLUR_CHECK identical_frames=true");
            if (Environment.GetEnvironmentVariable("HEDRA_GL_FRAME_BENCHMARK") == "1")
            {
                frame.Enabled = true;
                MeasureReplays(gl, frame, legacy, (RedirectingGl)(object)forwarding, screenFbo);
            }
            CheckPresentationFallbacks(gl, frame, (RedirectingGl)(object)forwarding, screenFbo);
            CheckKernelProjectionFallbacks(gl, frame, (RedirectingGl)(object)forwarding, screenFbo);
            Console.WriteLine($"FRAME_CHECK_PASS scenarios={scenarios} gl_calls_checked={((RedirectingGl)(object)forwarding).Calls} draws={((RedirectingGl)(object)forwarding).Draws}");
            assets.Dispose();
            // Context teardown releases engine singletons as this process exits.
        }

        static partial void RunScene(GL Gl, MainFBO Frame, string AssetsFolder, string Validation, uint Screen, RedirectingGl Forwarding, ref bool Handled);

        private static void FillScene(GL Gl, MainFBO Frame, bool Alternate = false)
        {
            if (_color == null) CreateScene();
            var color = Alternate ? _alternate : _color; var position = _position; var normal = _normal;
            void Upload(uint texture, float[] data)
            {
                Gl.ActiveTexture(TextureUnit.Texture0); Gl.BindTexture(TextureTarget.Texture2D, texture);
                fixed (float* pointer = data) Gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, pointer);
            }
            Upload(Frame.Default.TextureId[0], color); Upload(Frame.Ssao.FirstPass.TextureId[0], color);
            Upload(Frame.Ssao.FirstPass.TextureId[1], position); Upload(Frame.Ssao.FirstPass.TextureId[2], normal);
            var depth = new float[position.Length];
            for (var i = 0; i < depth.Length; i += 4) depth[i] = position[i + 2];
            Upload(Frame.Ssao.DepthPass.TextureId[0], depth);
            var noise = Enumerable.Range(0, 64).Select(i => (byte)(i % 4 == 2 ? 0 : i % 4 == 3 ? 255 : (i * 37 + 13) % 256)).ToArray();
            Gl.BindTexture(TextureTarget.Texture2D, Frame.Ssao.RandomTex);
            fixed (byte* pointer = noise) Gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, 4, 4, PixelFormat.Rgba, PixelType.UnsignedByte, pointer);
            Require(Gl.GetError() == GLEnum.NoError, "Scene upload failed");
        }

        private static void CreateScene()
        {
            _color = new float[Width * Height * 4]; _alternate = new float[_color.Length];
            _position = new float[_color.Length]; _normal = new float[_color.Length];
            var color = _color; var position = _position; var normal = _normal;
            for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var i = (y * Width + x) * 4;
                color[i] = x / (float)Width; color[i + 1] = y / (float)Height;
                color[i + 2] = (x / 13 + y / 11) % 2 == 0 ? .15f : .85f; color[i + 3] = 1;
                _alternate[i] = 1 - color[i]; _alternate[i + 1] = 1 - color[i + 1]; _alternate[i + 2] = 1 - color[i + 2]; _alternate[i + 3] = 1;
                var z = -6f - (x < Width / 2 ? 0 : .6f) - .35f * MathF.Sin(x * .17f) * MathF.Cos(y * .13f);
                position[i] = (2 * (x + .5f) / Width - 1) * -z / Culling.ProjectionMatrix.M11;
                position[i + 1] = (2 * (y + .5f) / Height - 1) * -z / Culling.ProjectionMatrix.M22;
                position[i + 2] = z; position[i + 3] = 1;
                normal[i + 2] = 1; normal[i + 3] = x < Width / 5 ? 1 : 0;
            }
        }

        private static void MeasureReplays(GL Gl, MainFBO Current, LegacyMainFBO Legacy, RedirectingGl Forwarding, uint Screen)
        {
            var query = Gl.GenQuery();
            foreach (var ssao in new[] { false, true })
            foreach (var effect in new[] { 1, 2 })
            {
                if (!ssao && effect == 1) continue;
                GameSettings.SSAO = ssao; GameSettings.Bloom = !ssao; GameSettings.FXAA = GameSettings.DarkEffect = false;
                GameSettings.DarkEffect = effect == 1; GameSettings.BlurFilter = effect == 2;
                var frames = new MainFBO[] { Legacy, Current }; var replays = new Action[2];
                for (var variant = 0; variant < 2; variant++)
                {
                    var frame = frames[variant];
                    Action draw = variant == 0 ? Legacy.Draw : Current.Draw;
                    for (var warm = 0; warm < 2; warm++) { FillScene(Gl, frame); draw(); }
                    FillScene(Gl, frame); replays[variant] = Forwarding.Capture(draw);
                    var expected = Read(Gl, Screen);
                    ResetScene(frame); replays[variant]();
                    Require(expected.AsSpan().SequenceEqual(Read(Gl, Screen)), "Captured GPU commands differ from production Draw");
                }
                var samples = new[] { new double[15], new double[15] };
                for (var iteration = -6; iteration < 15; iteration++)
                for (var order = 0; order < 2; order++)
                {
                    var variant = (iteration & 1) == 0 ? order : 1 - order; var elapsed = 0.0;
                    for (var draw = 0; draw < 4; draw++)
                    {
                        ResetScene(frames[variant]);
                        Gl.BeginQuery(QueryTarget.TimeElapsed, query); replays[variant](); Gl.EndQuery(QueryTarget.TimeElapsed);
                        Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out ulong nanoseconds);
                        Require(nanoseconds > 0 && Gl.GetError() == GLEnum.NoError, "Invalid replay timing"); elapsed += nanoseconds / 1000000.0;
                    }
                    if (iteration >= 0) samples[variant][iteration] = elapsed / 4;
                }
                foreach (var values in samples) Array.Sort(values);
                Console.WriteLine($"FRAME_GPU_BENCH size={Width}x{Height} ssao={ssao} bloom={GameSettings.Bloom} effect={effect} original_gpu_ms={samples[0][7]:F4} optimized_gpu_ms={samples[1][7]:F4}");
            }
            Gl.DeleteQuery(query);

            void ResetScene(MainFBO frame)
            {
                // Restore a fresh scene before each replay. The old blur writes
                // its source; repeated replays must not progressively blur it.
                Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, frame.Ssao.FirstPass.Id); Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
                Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, frame.Default.Id); Gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
                Gl.BlitFramebuffer(0, 0, Width, Height, 0, 0, Width, Height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Screen); Gl.Finish();
            }
        }

        private static uint Texture(GL Gl, InternalFormat Format, float[] Data)
        {
            var texture = Gl.GenTexture(); Gl.BindTexture(TextureTarget.Texture2D, texture);
            fixed (float* values = Data) Gl.TexImage2D(TextureTarget.Texture2D, 0, Format, (uint)Width, (uint)Height, 0, PixelFormat.Rgba, PixelType.Float, values);
            Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
            Gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
            return texture;
        }

        private static float[] Read(GL Gl, uint Fbo)
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Fbo); Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
            var values = new float[Width * Height * 4];
            fixed (float* pointer = values) Gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.Float, pointer);
            Require(Gl.GetError() == GLEnum.NoError, "Readback failed");
            return values;
        }

        private static void Require(bool Condition, string Message) { if (!Condition) throw new InvalidOperationException(Message); }

        private static T Stub<T>(Dictionary<string, object> Values) where T : class
        {
            var result = DispatchProxy.Create<T, HostStub>(); ((HostStub)(object)result).Values = Values; return result;
        }

        public static Shader LegacyShader(string Vertex, string Fragment, bool FrozenVertex = false)
        {
            var fixtures = Path.Combine(RepositoryRoot, "HedraTests/Rendering/Fixtures");
            return Shader.Build(new ShaderData { Name = "legacy-" + Vertex,
                Source = FrozenVertex ? File.ReadAllText(Path.Combine(fixtures, Vertex)) : AssetManager.ReadShader("Shaders/" + Vertex) },
                null, new ShaderData { Name = "legacy-" + Fragment, Source = File.ReadAllText(Path.Combine(fixtures, Fragment)) });
        }

        private static void SaveImage(float[] Values, string Path)
        {
            using var image = new Image<Rgba32>(Width, Height);
            for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var i = (y * Width + x) * 4;
                image[x, Height - y - 1] = new Rgba32(Values[i], Values[i + 1], Values[i + 2], 1);
            }
            image.SaveAsPng(Path);
        }

        private sealed class TextureProvider : ITexture2DProvider
        {
            private readonly GL _gl;
            public TextureProvider(GL Gl) { _gl = Gl; }
            public uint LoadTexture(BitmapObject Bitmap, EngineGl.TextureMinFilter Min, EngineGl.TextureMagFilter Mag, EngineGl.TextureWrapMode Wrap)
            {
                var texture = _gl.GenTexture(); _gl.BindTexture(TextureTarget.Texture2D, texture);
                if (!Bitmap.Bitmap.TryGetSinglePixelSpan(out var pixels)) throw new InvalidOperationException("Noncontiguous bitmap");
                fixed (SixLabors.ImageSharp.PixelFormats.Rgba32* data = pixels)
                    _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)Bitmap.Bitmap.Width, (uint)Bitmap.Bitmap.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)Min);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)Mag);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)Wrap);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)Wrap);
                return texture;
            }
        }
    }

    public class HostStub : DispatchProxy
    {
        public Dictionary<string, object> Values;
        protected override object Invoke(MethodInfo Method, object[] Args)
        {
            if (!Values.TryGetValue(Method.Name, out var value)) throw new InvalidOperationException("Unexpected game call: " + Method.Name);
            return value;
        }
    }

    public class RedirectingGl : DispatchProxy
    {
        private IGLProvider _target;
        private GL _gl;
        private uint _screen;
        public long Calls { get; private set; }
        public long Draws { get; private set; }
        private List<(MethodInfo Method, object[] Args)> _capture;
        public void Initialize(IGLProvider Target, GL Gl, uint Screen) { _target = Target; _gl = Gl; _screen = Screen; }
        protected override object Invoke(MethodInfo Method, object[] Args)
        {
            if (Method.Name == nameof(IGLProvider.BindFramebuffer) && (uint)Args[1] == 0) Args[1] = _screen;
            object result;
            try { result = Method.Invoke(_target, Args); }
            catch (TargetInvocationException exception) { ExceptionDispatchInfo.Capture(exception.InnerException ?? exception).Throw(); throw; }
            Calls++;
            _capture?.Add((Method, (object[])Args.Clone()));
            if (Method.Name.StartsWith("DrawArrays", StringComparison.Ordinal) || Method.Name.StartsWith("DrawElements", StringComparison.Ordinal) || Method.Name == "MultiDrawElements") Draws++;
            if (Method.Name != nameof(IGLProvider.GetError))
            {
                var error = _gl.GetError();
                if (error != GLEnum.NoError) throw new InvalidOperationException($"OpenGL {error} after {Method.Name}({string.Join(",", Args)})");
            }
            return result;
        }

        public Action Capture(Action Draw)
        {
            return Replay(CaptureCommands(Draw));
        }

        public List<(MethodInfo Method, object[] Args)> CaptureCommands(Action Draw)
        {
            var commands = _capture = new List<(MethodInfo, object[])>();
            try { Draw(); }
            finally { _capture = null; }
            return commands;
        }

        public Action Replay(IEnumerable<(MethodInfo Method, object[] Args)> Commands)
        {
            var expressions = new List<Expression>(); var variables = new List<ParameterExpression>();
            foreach (var command in Commands)
            {
                if (command.Method.Name.StartsWith("Get", StringComparison.Ordinal) || command.Method.Name.StartsWith("Gen", StringComparison.Ordinal))
                    throw new InvalidOperationException("Warm renderer before capture: " + command.Method.Name);
                var parameters = command.Method.GetParameters(); var arguments = new Expression[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    var type = parameters[i].ParameterType;
                    if (type.IsByRef)
                    {
                        type = type.GetElementType(); var variable = Expression.Variable(type);
                        variables.Add(variable); expressions.Add(Expression.Assign(variable, Expression.Constant(command.Args[i], type))); arguments[i] = variable;
                    }
                    else arguments[i] = Expression.Constant(command.Args[i], type);
                }
                expressions.Add(Expression.Call(Expression.Constant(_target, typeof(IGLProvider)), command.Method, arguments));
            }
            expressions.Add(Expression.Empty());
            return Expression.Lambda<Action>(Expression.Block(variables, expressions)).Compile();
        }
    }
}
