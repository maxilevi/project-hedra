using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using Hedra.Engine.Management;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Rendering.UI;
using Hedra.Rendering.UI;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Input;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using GameProgram = Hedra.Engine.Program;
using GameWindow = Hedra.Engine.Loader.Hedra;
using Monitor = Silk.NET.Windowing.Monitor;
using Button = Hedra.Engine.Rendering.UI.Button;
using PixelFormat = Hedra.Engine.Windowing.PixelFormat;
using PixelType = Hedra.Engine.Windowing.PixelType;

// Execute from a disposable copy of the packaged app, using its runtime/deps.
// The real game loop and native Cocoa/GLFW window drive these checks.
internal static class Program
{
    private static void Main(string[] args) => Environment.Exit(Run(args));

    private static int Run(string[] args)
    {
        var destination = Path.GetFullPath(args[0]); Directory.CreateDirectory(destination);
        var settings = GameSettings.SettingsPath;
        if (args.Length > 1 && !Path.GetFullPath(settings).StartsWith(Path.GetFullPath(args[1]) + Path.DirectorySeparatorChar))
            throw new InvalidOperationException("Native window check requires isolated application data");
        Console.WriteLine($"WINDOW_DATA {settings}");
        var backup = File.Exists(settings) ? File.ReadAllBytes(settings) : null;
        var watch = Stopwatch.StartNew();
        var phaseWatch = Stopwatch.StartNew();
        var phase = -1;
        Exception failure = null;
        var complete = false;
        try
        {
            typeof(GameProgram).GetMethod("LoadLibraries", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            typeof(GameProgram).GetMethod("InitializeResolutions", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            GameSettings.LoadSetupSettings(settings);
            GameSettings.Width = 1280; GameSettings.Height = 720;
            var monitor = Monitor.GetMainMonitor(null);
            var game = new GameWindow(800, 600, monitor, 3, 3, ContextProfile.Core, ContextFlags.ForwardCompatible);
            GameProgram.GameWindow = game;
            GameSettings.SurfaceWidth = game.Width; GameSettings.SurfaceHeight = game.Height;
            GameSettings.DeviceWidth = game.Window.FramebufferSize.X; GameSettings.DeviceHeight = game.Window.FramebufferSize.Y;
            game.Setup();
            GameSettings.LoadWindowSettings(settings);
            game.Fullscreen = false;
            game.Window.Update += _ =>
            {
                if (phase == 5 && phaseWatch.Elapsed.TotalSeconds >= 1.2)
                {
                    game.WindowState = WindowState.Normal;
                    phase = 6; phaseWatch.Restart();
                }
            };
            game.Window.Render += _ =>
            {
                try
                {
                    if (watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("Game startup/window check");
                    if (!game.FinishedLoadingSplashScreen) return;
                    if (phase == -1)
                    {
                        GameSettings.TrackpadMode = true;
                        Cursor.SetFocus(true);
                        Cursor.Show = false;
                        Cursor.ReadLookDelta(true, false);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Normal, "Trackpad captured without look key");
                        Cursor.ReadLookDelta(true, true);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Disabled, "Held look key did not capture");
                        Cursor.ReadLookDelta(true, false);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Normal, "Look key release retained capture");
                        GameSettings.TrackpadMode = false;
                        Cursor.ReadLookDelta(true, false);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Disabled, "Mouse look did not capture");
                        Cursor.Release(); Cursor.ReadLookDelta(true, false);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Normal, "Escape-style release recaptured");
                        Require(Cursor.TryResume(), "Click did not resume released mouse look");
                        Cursor.ReadLookDelta(true, false);
                        Cursor.SetFocus(false);
                        Require(Cursor.Mouse.Cursor.CursorMode == CursorMode.Normal, "Focus loss retained capture");
                        Cursor.SetFocus(true); Cursor.Show = true;
                        GameSettings.TrackpadMode = true;
                        Console.WriteLine("WINDOW_POINTER trackpad=true held-look=true key-release=true escape=true focus-release=true");
                        game.Window.Size = new Vector2D<int>(800, 600);
                        phase = 0; phaseWatch.Restart(); return;
                    }
                    if (phaseWatch.Elapsed.TotalSeconds < 1.2) return;
                    if (phase == 5)
                    {
                        game.WindowState = WindowState.Normal;
                        phase = 6; phaseWatch.Restart(); return;
                    }
                    Require(game.Window.IsVisible, "Game window is hidden");
                    Require(DrawManager.MainBuffer.Default.Size.Width == GameSettings.RenderWidth &&
                        DrawManager.MainBuffer.Default.Size.Height == GameSettings.RenderHeight, "Stale render surface");
                    var logical = game.Window.Size;
                    var pixels = game.Window.FramebufferSize;
                    Require(Math.Abs(Hedra.Engine.Rendering.Frustum.Culling.ProjectionMatrix.M22 /
                        Hedra.Engine.Rendering.Frustum.Culling.ProjectionMatrix.M11 -
                        GameSettings.RenderWidth / (float)GameSettings.RenderHeight) < .001f, "Stale camera aspect");
                    Console.WriteLine($"WINDOW_NATIVE phase={phase} state={game.WindowState} logical={logical} pixels={pixels} render={GameSettings.RenderWidth}x{GameSettings.RenderHeight}");
                    CheckHitTesting(game);
                    Capture(game, Path.Combine(destination, $"window-{phase}.png"));
                    switch (phase++)
                    {
                        case 0:
                            Require(game.WindowState == WindowState.Normal && logical.X == 800 && logical.Y == 600, "Windowed mode not resizable");
                            game.Window.Size = new Vector2D<int>(1100, 650); break;
                        case 1:
                            Require(logical.X == 1100 && logical.Y == 650, "Wide resize failed");
                            game.Window.Size = new Vector2D<int>(640, 850); break;
                        case 2:
                            Require(logical.X == 640 && logical.Y == 850, "Portrait resize failed");
                            game.Fullscreen = true; break;
                        case 3:
                            Require(game.Fullscreen, "Fullscreen transition failed");
                            game.Fullscreen = false; break;
                        case 4:
                            Require(!game.Fullscreen && logical.X == 640 && logical.Y == 850, "Fullscreen did not restore window bounds");
                            game.WindowState = WindowState.Minimized; break;
                        case 5:
                            game.WindowState = WindowState.Normal; break;
                        case 6:
                            Require(game.WindowState == WindowState.Normal, "Restore from minimize failed");
                            game.Window.Size = new Vector2D<int>(1100, 650);
                            var ui = GameManager.Player.UI;
                            ui.Menu.Disable();
                            var options = (OptionsUI)typeof(UserInterface).GetField("_optionsMenu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ui);
                            options.Enable();
                            ((Button)typeof(OptionsUI).GetField("_input", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(options)).ForceClick();
                            break;
                        case 7:
                            var currentOptions = (OptionsUI)typeof(UserInterface).GetField("_optionsMenu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(GameManager.Player.UI);
                            ((Button)typeof(OptionsUI).GetField("_controls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(currentOptions)).ForceClick();
                            break;
                        case 8:
                            complete = true; game.Close(); break;
                    }
                    phaseWatch.Restart();
                }
                catch (Exception e) { failure = e; game.Close(); }
            };
            game.Run();
            if (failure != null) throw failure;
            Require(complete, "Game closed before checks completed");
            Console.WriteLine("WINDOW_NATIVE_RESULT passed=true");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (backup != null) File.WriteAllBytes(settings, backup);
            else if (File.Exists(settings)) File.Delete(settings);
            Hedra.Engine.IO.Log.FlushAndClose();
        }
    }

    private static void CheckHitTesting(GameWindow game)
    {
        var position = new Vector2(.7f, .5f);
        var probe = new Button(position, Vector2.Zero, "Probe", Color.White, FontCache.GetNormal(13));
        var hits = 0;
        probe.Click += (_, _) => ++hits;
        probe.Enable();
        try
        {
            var point = (position * InterfaceViewport.Scale + Vector2.One) *
                new Vector2(game.Width, game.Height) / 2;
            point.Y = game.Height - point.Y;
            probe.OnMouseButtonDown(null, new MouseButtonEventArgs(MouseButton.Left, Silk.NET.GLFW.InputAction.Press, point));
            Require(hits == 1, "Rendered button and logical pointer disagree");
            point = new Vector2(-100, -100);
            probe.OnMouseButtonDown(null, new MouseButtonEventArgs(MouseButton.Left, Silk.NET.GLFW.InputAction.Press, point));
            Require(hits == 1, "Button accepted a click outside its bounds");
        }
        finally { probe.Dispose(); }
    }

    private static void Capture(GameWindow game, string path)
    {
        if (game.WindowState == WindowState.Minimized) return;
        var size = game.Window.FramebufferSize;
        var data = new byte[size.X * size.Y * 4];
        Renderer.ReadPixels(0, 0, size.X, size.Y, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        using var image = Image.LoadPixelData<Rgba32>(data, size.X, size.Y);
        image.Mutate(x => x.Flip(FlipMode.Vertical)); image.SaveAsPng(path);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
