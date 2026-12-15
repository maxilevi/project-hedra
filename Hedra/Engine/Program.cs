using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.ExceptionServices;
using Hedra.Core;
using Hedra.Engine.Game;
using Hedra.Engine.Generation;
using Hedra.Engine.IO;
using Hedra.Engine.Loader;
using Hedra.Engine.Management;
using Hedra.Engine.Native;
using Hedra.Engine.Networking;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Scripting;
using Hedra.Engine.Steamworks;
using Hedra.Game;
using Silk.NET.Core;
using Silk.NET.GLFW;
using Silk.NET.Windowing;
using Monitor = Silk.NET.Windowing.Monitor;

namespace Hedra.Engine
{

    public static class Program
    {
        public static bool IsDebug { get; private set; }
        public static bool IsRelease => !IsDebug;
        public static bool IsServer { get; private set; }
        public static bool IsDummy { get; private set; }
        public static IHedra GameWindow { get; set; }
        
        private static void Main(string[] Args)
        {
            StartupMetrics.Start();
            GameLoader.CreateCrashesFolderIfNecessary();
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
 
            void ProcessException(object _, UnhandledExceptionEventArgs E)
            {
                var baseText =
                    $":{Environment.NewLine}{Environment.NewLine}----STACK TRACE----{Environment.NewLine}{Environment.NewLine}{E.ExceptionObject}{Environment.NewLine}{Environment.NewLine}----SCRIPT TRACE---{Environment.NewLine}{Environment.NewLine}{Interpreter.FormatException((Exception)E.ExceptionObject)}";
                if (E.IsTerminating)
                {
                    Log.WriteLine($"UNEXPECTED FATAL EXCEPTION {baseText}");
                    Log.FlushAndClose();
                    File.Copy(GameLoader.LogPath,
                        $"{GameLoader.CrashesFolder}/CRASH_{DateTime.UtcNow:dd-MM-yyyy_hh-mm-ss}.txt");
                }
                else
                {
                    Log.WriteLine($"UNEXPECTED EXCEPTION {baseText}");
                    Log.FlushAndClose();
                    File.Copy(GameLoader.LogPath,
                        $"{GameLoader.CrashesFolder}/CRASH_{DateTime.UtcNow:dd-MM-yyyy_hh-mm-ss}.txt");
                }
            }

            ;
            AppDomain.CurrentDomain.UnhandledException += ProcessException;

            var dummyMode = Args.Length == 1 && Args[0] == "--dummy-mode";
            try
            {
                if (Args.Length == 2 && Args[0] == "--bake-generation")
                {
                    GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
                    BakedGenerationAssets.Bake(Args[1]);
                    AssetManager.Provider.Dispose();
                    GameLoader.UnloadNativeLibs();
                }
                else RunNormalAndDummyMode(dummyMode);
            }
            catch (Exception e)
            {
                ProcessException(null, new UnhandledExceptionEventArgs(e, true));
                Environment.Exit(1);
            }
            Log.FlushAndClose();

            Environment.Exit(0);
        }


        private static void LoadLibraries()
        {
#if DEBUG
            IsDebug = true;
#endif
            GameLoader.LoadArchitectureSpecificFilesIfNecessary(GameLoader.AppPath);
            Steam.Instance.Load();
        }

        private static void DisposeLibraries()
        {
            Steam.Instance.Dispose();
            GameLoader.DisposeSoundEngine();
            GameLoader.UnloadNativeLibs();
        }

        private static unsafe void InitializeResolutions()
        {
            var glfw = GlfwProvider.GLFW.Value;
            // Monitor enumeration precedes window creation, so initialize GLFW explicitly.
            if (!glfw.Init()) throw new InvalidOperationException("GLFW could not initialize the display.");
            var primaryMonitor = glfw.GetPrimaryMonitor();
            if (primaryMonitor == null) throw new InvalidOperationException("No primary display monitor is available.");
            var mainMonitor = Monitor.GetMainMonitor(null);
            var videoModes = glfw.GetVideoModes(primaryMonitor, out var count);
            var resolutions = new List<Vector2>();
            for (var i = 0; i < count; ++i) resolutions.Add(new Vector2(videoModes[i].Width, videoModes[i].Height));

            resolutions = resolutions.Distinct().ToList();
            Log.WriteLine(resolutions.Select(R => $"{R.X},{R.Y}").Aggregate((S1, S2) => S1 + "  " + S2));
            if (GameSettings.ResolutionIndex == -1)
            {
                if (mainMonitor.VideoMode.Resolution.HasValue)
                {
                    var res = mainMonitor.VideoMode.Resolution.Value;
                    GameSettings.ResolutionIndex = resolutions.FindIndex(R => res.X == (int)R.X && res.Y == (int)R.Y);
                    if (GameSettings.ResolutionIndex < 0)
                    {
                        resolutions.Add(new Vector2(res.X, res.Y));
                        GameSettings.ResolutionIndex = resolutions.Count - 1;
                    }
                }
                else
                {
                    GameSettings.ResolutionIndex = resolutions.Count - 1;
                }
            }
            
            GameSettings.AvailableResolutions = resolutions.ToArray();
        }

        private static void RunNormalAndDummyMode(bool DummyMode)
        {
            if (DummyMode) EnableDummyMode();
            LoadLibraries();
            InitializeResolutions();

            var prev = GameSettings.ResolutionIndex;
            GameSettings.LoadSetupSettings(GameSettings.SettingsPath);
            if (GameSettings.ResolutionIndex < 0 || GameSettings.ResolutionIndex >= GameSettings.AvailableResolutions.Length)
                GameSettings.ResolutionIndex = prev;
            
            var maxMonitor = Monitor.GetMainMonitor(null);
            var monitorSize = maxMonitor.VideoMode.Resolution ?? maxMonitor.Bounds.Size;
            var maxSize = new Vector2(monitorSize.X, monitorSize.Y);
            
            
            var currentSize = GameSettings.AvailableResolutions[GameSettings.ResolutionIndex];
            Log.WriteLine(currentSize);
            GameSettings.DeviceWidth = (int)maxSize.X;
            GameSettings.DeviceHeight = (int)maxSize.Y;

            Log.WriteLine("Creating the window on the Primary Device at " + GameSettings.DeviceWidth + "x" +
                          GameSettings.DeviceHeight);

            GameSettings.Width = (int)currentSize.X;
            GameSettings.Height = (int)currentSize.Y;
            GameSettings.ScreenRatio = GameSettings.Width / (float)GameSettings.Height;
            var profile = ContextProfile.Core;
            var flags = ContextFlags.Default;
#if DEBUG
            profile = ContextProfile.Compatability;
            flags = ContextFlags.Debug;
#endif
            if (OSManager.RunningPlatform == Platform.Mac)
            {
                profile = ContextProfile.Core;
                flags = ContextFlags.ForwardCompatible;
            }
            // Window dimensions are logical points; the framebuffer may have a different pixel density.
            var windowWidth = GameSettings.WindowWidth > 0
                ? Math.Min(GameSettings.WindowWidth, Math.Max(1, maxMonitor.Bounds.Size.X - 80))
                : Math.Min((int)currentSize.X, (int)(maxMonitor.Bounds.Size.X * .8f));
            var windowHeight = GameSettings.WindowHeight > 0
                ? Math.Min(GameSettings.WindowHeight, Math.Max(1, maxMonitor.Bounds.Size.Y - 100))
                : Math.Min((int)currentSize.Y, (int)(maxMonitor.Bounds.Size.Y * .8f));
            /* The interface is laid out on a Width x Height canvas and scaled uniformly to the window, so a window
             * of another shape leaves part of it empty (a tall window got a short band of UI with the hotbar in the
             * middle). Keep the window, including a saved size, at the canvas aspect ratio. */
            var canvasAspect = GameSettings.Width / (float)GameSettings.Height;
            if (windowWidth / (float)windowHeight > canvasAspect)
                windowWidth = Math.Max(1, (int)Math.Round(windowHeight * canvasAspect));
            else
                windowHeight = Math.Max(1, (int)Math.Round(windowWidth / canvasAspect));
            GameWindow = new Loader.Hedra(windowWidth, windowHeight, maxMonitor, 3, 3, profile, flags);
            LockAspectRatio(GameSettings.Width, GameSettings.Height);
            GameSettings.DeviceWidth = GameWindow.Window.FramebufferSize.X;
            GameSettings.DeviceHeight = GameWindow.Window.FramebufferSize.Y;
            GameSettings.SurfaceWidth = GameWindow.Width;
            GameSettings.SurfaceHeight = GameWindow.Height;

            GameSettings.ScreenRatio = GameSettings.Width / (float)GameSettings.Height;
            GameWindow.Setup();

            if (OSManager.RunningPlatform == Platform.Windows)
            {
                Log.WriteLine("Loading Icon...");
                var pixels = AssetManager.LoadIcon("Assets/Icon.png", out var width, out var height);
                var raw = new RawImage(width, height, new Memory<byte>(pixels));
                GameWindow.Window.SetWindowIcon(ref raw);
            }

            GameSettings.LoadWindowSettings(GameSettings.SettingsPath);
            Log.WriteLine("Window settings loading was Successful");
            if (!IsDummy || IsDummy && IsServer) GameWindow.Run();

            DisposeLibraries();
        }

        private static unsafe void LockAspectRatio(int Width, int Height)
        {
            if (GameWindow.Window.Handle == IntPtr.Zero || Width <= 0 || Height <= 0) return;
            GlfwProvider.GLFW.Value.SetWindowAspectRatio((WindowHandle*)GameWindow.Window.Handle, Width, Height);
        }

        private static void EnableDummyMode()
        {
            IsDummy = true;
            Renderer.Provider = new DummyGLProvider();
            Log.WriteLine("Dummy Mode: ENABLED");
        }
    }
}
